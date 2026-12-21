using LoanManagement.Api.Data;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services.Nca;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using static LoanManagement.Api.Services.ParameterKeys;

namespace LoanManagement.Api.Services;

public record ServiceResult<T>(T? Value, string? Error, int Status)
{
    public bool Ok => Error is null;
    public static ServiceResult<T> Success(T value) => new(value, null, 200);
    public static ServiceResult<T> Fail(string error, int status = 409) => new(default, error, status);
}

public record QuestionView(int Id, string Text, IReadOnlyList<string> Options);

public record SignRequest(
    string Method, string? Location, string? Device, string? IpAddress, bool IsStaff, string SignerName,
    SigningPlace? Place = null, string? PrivateDwellingException = null, int? UserId = null, string? StepUpToken = null, ApplicationChannel? Channel = null);

public interface IContracting
{
    Task<ServiceResult<Quotation>> CreateQuotationAsync(LoanApplication app, InsuranceCover insurance, CancellationToken ct);
    Task<ServiceResult<UnderstandingCheck>> StartUnderstandingAsync(LoanApplication app, CancellationToken ct);
    Task<ServiceResult<UnderstandingCheck>> SubmitAnswersAsync(LoanApplication app, IReadOnlyList<int> answers, CancellationToken ct);
    Task<ServiceResult<UnderstandingCheck>> ReviewUnderstandingAsync(LoanApplication app, bool clear, string note, CancellationToken ct);
    Task<ServiceResult<CreditAgreement>> CreateAgreementAsync(LoanApplication app, CancellationToken ct);
    Task<ServiceResult<Loan>> SignAsync(CreditAgreement agreement, SignRequest request, CancellationToken ct);
}

// Quotation (Form 20), understanding step, agreement and signing (requirements 3.4, 4.6, 5.1 to 5.4). Each step
// checks the previous one again on the server, so no step can be skipped by calling the API directly.
public class Contracting(
    AppDbContext db, IOrigination origination, ILendingGate gate, IRegulatoryParameters parameters, IBusinessDays businessDays,
    ICurrentUser user, IOptions<CompanyOptions> company, INumbers numbers, IESignatureProvider signatures,
    ITemplates templates, IDelivery delivery, OtpService otp) : IContracting
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    private record StoredQuestion(int Id, string Text, List<string> Options, int CorrectIndex);

    // ---- Quotation ----

    public async Task<ServiceResult<Quotation>> CreateQuotationAsync(LoanApplication app, InsuranceCover insurance, CancellationToken ct)
    {
        if (app.Status != ApplicationStatus.Approved)
            return ServiceResult<Quotation>.Fail("A quotation can only be issued for an approved application.");
        if (app.Loan is not null) return ServiceResult<Quotation>.Fail("This application already has a loan.");

        var gateResult = await gate.EvaluateAsync(ct);
        if (!gateResult.CanOriginate) return ServiceResult<Quotation>.Fail($"New lending is blocked. {gateResult.Summary}");

        var customer = app.Customer;
        var product = app.LoanProduct;
        var template = await templates.ResolveAsync(TemplateType.Quotation, customer.PreferredLanguage, !gateResult.IsTest, ct);
        if (template is null)
            return ServiceResult<Quotation>.Fail(
                $"There is no approved quotation template in '{customer.PreferredLanguage}'. The compliance officer must approve one.", 422);
        if (insurance != InsuranceCover.None && !product.CreditLifeOffered)
            return ServiceResult<Quotation>.Fail("This product does not offer credit life insurance.", 422);

        // A replacement agreement: the settlement of the old loan is shown on its own, and no initiation fee is charged.
        Loan? replaced = null;
        SettlementResult? settlement = null;
        var today = Today;
        if (app.ReplacesLoanId is { } replacedId)
        {
            replaced = await db.Loans.Include(l => l.Schedule).FirstOrDefaultAsync(l => l.Id == replacedId, ct);
            if (replaced is null || replaced.CustomerId != customer.Id || replaced.Status != LoanStatus.Active)
                return ServiceResult<Quotation>.Fail("The loan being replaced is no longer active.", 422);
            settlement = SettlementCalculator.Calculate(replaced.Schedule, today, replaced.DisbursementDate);
            if (app.RequestedAmount < settlement.Value)
                return ServiceResult<Quotation>.Fail(
                    $"The new loan of R{app.RequestedAmount:0.00} is less than the R{settlement.Value:0.00} needed to settle the loan it replaces.", 422);
        }
        var feeFree = await origination.IsFeeFreeReplacementAsync(app, today, ct);

        var rules = await origination.LoadPricingRulesAsync(today, ct);
        var classification = AgreementClassifier.Classify(app.RequestedAmount, app.TermMonths, await origination.LoadClassificationRulesAsync(today, ct));
        if (!classification.IsOffered) return ServiceResult<Quotation>.Fail(classification.Message!, 422);

        // An open, still valid quotation for the same choice is returned as it is, so the price stays locked.
        var open = await db.Quotations.Where(q => q.LoanApplicationId == app.Id && q.Status == QuotationStatus.Open).ToListAsync(ct);
        var valid = open.FirstOrDefault(q => q.ExpiresOn >= today && q.Insurance == insurance);
        if (valid is not null) return ServiceResult<Quotation>.Success(valid);
        foreach (var old in open) old.Status = old.ExpiresOn < today ? QuotationStatus.Expired : QuotationStatus.Superseded;

        var first = await origination.IsFirstLoanOfYearAsync(customer.Id, today, ct);
        var rate = first ? product.FirstLoanMonthlyRatePercent : product.SubsequentLoanMonthlyRatePercent;
        var pricing = PricingEngine.Compute(
            new PricingRequest(app.RequestedAmount, app.TermMonths, first, rate, product.MonthlyServiceFee, today, Insurance: insurance,
                IsReplacement: feeFree), rules);
        if (!pricing.IsCompliant)
            return ServiceResult<Quotation>.Fail($"The pricing check failed: {string.Join(" ", pricing.Breaches.Select(b => b.Message))}", 422);

        // The assessment is repeated on the quoted instalment; the quotation is only issued if the loan is still approved.
        var run = await origination.AssessAndDecideAsync(app, insurance, null, ct);
        if (run.Result.Outcome != DecisionOutcome.Approved)
        {
            await db.SaveChangesAsync(ct);
            return ServiceResult<Quotation>.Fail(
                $"The application can no longer be approved on these terms: {run.Result.DominantReason}");
        }

        var validityDays = await parameters.GetIntAsync(QuotationValidityBusinessDays, today, ct);
        var registration = await db.LendingRegistrations.AsNoTracking().FirstOrDefaultAsync(r => r.Id == LendingRegistration.SingletonId, ct);

        var quotation = new Quotation
        {
            LoanApplication = app,
            QuotationNumber = await numbers.QuotationAsync(ct),
            PresentedAt = DateTime.UtcNow,
            StartDate = today,
            ExpiresOn = await businessDays.AddAsync(today, validityDays, ct),
            Principal = app.RequestedAmount,
            TermMonths = app.TermMonths,
            SizeCategory = classification.Size,
            SubSector = classification.SubSector,
            IsFirstLoanOfYear = first,
            MonthlyRatePercent = pricing.MonthlyRatePercent,
            AnnualEquivalentPercent = pricing.AnnualEquivalentPercent,
            InitiationFee = pricing.InitiationFee,
            ServiceFeePerMonth = product.MonthlyServiceFee,
            Insurance = insurance,
            InsurancePremiumPerMonth = pricing.InsurancePremiumPerMonth,
            VatOnFees = pricing.VatOnFees,
            TotalInterest = pricing.TotalInterest,
            TotalCostOfCredit = pricing.TotalCostOfCredit,
            TotalRepayable = pricing.TotalRepayable,
            FirstInstalment = pricing.FirstInstalment,
            ScheduleJson = EvidenceJson.Write(pricing.Schedule),
            PricingRuleVersion = PricingEngine.RuleVersion,
            RulesSnapshotJson = EvidenceJson.Write(rules),
            Language = customer.PreferredLanguage,
            RegistrationNumber = registration?.RegistrationNumber,
            IsTest = gateResult.IsTest,
            ReplacedLoanId = replaced?.Id,
            SettlementValue = settlement?.Value ?? 0m,
            NetProceeds = settlement is null ? 0m : Math.Round(app.RequestedAmount - settlement.Value, 2),
            CreatedBy = user.Username
        };

        try
        {
            var document = DocumentGenerator.Quotation(quotation, customer, company.Value, quotation.RegistrationNumber, quotation.IsTest, !quotation.IsTest, template);
            quotation.DocumentText = document.Text;
            quotation.DocumentHash = document.Hash;
            quotation.TemplateVersion = document.TemplateVersion;
            quotation.PriceHash = QuotationPrice.Hash(quotation);
        }
        catch (DocumentFieldMissingException ex)
        {
            return ServiceResult<Quotation>.Fail(ex.Message, 422);
        }

        // Delivery goes through the consumer's chosen channel and the proof is kept in the delivery register.
        db.Quotations.Add(quotation);
        await db.SaveChangesAsync(ct);
        var record = await delivery.SendAsync(customer, app.Id, "Quotation", quotation.Id, quotation.DocumentHash,
            $"Quotation {quotation.QuotationNumber}", quotation.DocumentText, false, ct);
        quotation.DeliveredAt = record.SentAt;
        quotation.DeliveredVia = record.Channel;
        quotation.DeliveryProof = record.Proof;
        db.Audit("Quotation.Issued", quotation,
            $"{quotation.QuotationNumber}: R{quotation.Principal:0.00} over {quotation.TermMonths} months, total R{quotation.TotalRepayable:0.00}, valid to {quotation.ExpiresOn:yyyy-MM-dd}");
        await db.SaveChangesAsync(ct);
        return ServiceResult<Quotation>.Success(quotation);
    }

    // ---- Understanding of the loan ----

    public async Task<ServiceResult<UnderstandingCheck>> StartUnderstandingAsync(LoanApplication app, CancellationToken ct)
    {
        var quotation = await OpenQuotationAsync(app.Id, ct);
        if (quotation is null) return ServiceResult<UnderstandingCheck>.Fail("There is no valid quotation. Request a quotation first.");

        var existing = await db.UnderstandingChecks.FirstOrDefaultAsync(u => u.QuotationId == quotation.Id, ct);
        if (existing is not null) return ServiceResult<UnderstandingCheck>.Success(existing);

        var questions = BuildQuestions(quotation);
        var count = Math.Clamp(
            (await parameters.GetAsync(PolicyComprehensionQuestionCount, Today, ct))?.Value is { } v && int.TryParse(v, out var n) ? n : 4, 3, 5);
        questions = questions.Take(count).ToList();
        var check = new UnderstandingCheck
        {
            LoanApplication = app,
            Quotation = quotation,
            QuestionCount = questions.Count,
            QuestionsJson = EvidenceJson.Write(questions)
        };
        db.UnderstandingChecks.Add(check);
        await db.SaveChangesAsync(ct);
        return ServiceResult<UnderstandingCheck>.Success(check);
    }

    public static IReadOnlyList<QuestionView> QuestionsFor(UnderstandingCheck check) =>
        (EvidenceJson.Read<List<StoredQuestion>>(check.QuestionsJson) ?? [])
        .Select(q => new QuestionView(q.Id, q.Text, q.Options)).ToList();

    public async Task<ServiceResult<UnderstandingCheck>> SubmitAnswersAsync(
        LoanApplication app, IReadOnlyList<int> answers, CancellationToken ct)
    {
        var quotation = await OpenQuotationAsync(app.Id, ct);
        if (quotation is null) return ServiceResult<UnderstandingCheck>.Fail("There is no valid quotation. Request a quotation first.");

        var check = await db.UnderstandingChecks.FirstOrDefaultAsync(u => u.QuotationId == quotation.Id, ct);
        if (check is null) return ServiceResult<UnderstandingCheck>.Fail("Open the questions first.");
        if (check.CompletedAt is not null) return ServiceResult<UnderstandingCheck>.Fail("The questions have already been answered.");

        var questions = EvidenceJson.Read<List<StoredQuestion>>(check.QuestionsJson) ?? [];
        if (answers.Count != questions.Count) return ServiceResult<UnderstandingCheck>.Fail("Answer every question.", 422);

        var correct = questions.Where((q, i) => answers[i] == q.CorrectIndex).Count();
        var passMark = await parameters.GetAsync(PolicyComprehensionPassMark, Today, ct);
        var requiredPercent = passMark?.Value is { } v && decimal.TryParse(v, System.Globalization.CultureInfo.InvariantCulture, out var p) ? p : 100m;

        check.AnswersJson = EvidenceJson.Write(answers);
        check.CorrectCount = correct;
        check.CompletedAt = DateTime.UtcNow;
        check.TimeTakenSeconds = (int)(check.CompletedAt.Value - check.StartedAt).TotalSeconds;
        check.Passed = questions.Count > 0 && correct * 100m / questions.Count >= requiredPercent;

        db.Audit("UnderstandingCheck.Completed", check, $"{correct} of {questions.Count} correct; {(check.Passed == true ? "passed" : "failed")}");

        // A failed check is not an automatic decline: it goes to a staff member for a conversation.
        if (check.Passed != true)
        {
            app.Status = ApplicationStatus.UnderReview;
            app.DecidedAt = null;
            app.DecidedBy = null;
            app.DecisionReasonCode = "UNDERSTANDING_FAILED";
            app.DecisionReason = "The applicant did not show that they understand the loan. A staff member must explain it.";
            db.DecisionRecords.Add(new DecisionRecord
            {
                LoanApplication = app,
                Outcome = DecisionOutcome.Referred,
                RuleVersion = DecisionEngine.RuleVersion,
                DominantReasonCode = "UNDERSTANDING_FAILED",
                DominantReason = app.DecisionReason,
                CanOfficerOverride = true,
                InputJson = EvidenceJson.Write(new { correct, total = questions.Count, requiredPercent })
            });
        }
        await db.SaveChangesAsync(ct);
        return ServiceResult<UnderstandingCheck>.Success(check);
    }

    public async Task<ServiceResult<UnderstandingCheck>> ReviewUnderstandingAsync(
        LoanApplication app, bool clear, string note, CancellationToken ct)
    {
        var check = await db.UnderstandingChecks.Include(u => u.Quotation).Where(u => u.LoanApplicationId == app.Id)
            .OrderByDescending(u => u.StartedAt).ThenByDescending(u => u.Id).FirstOrDefaultAsync(ct);
        if (check is null || check.Passed != false || check.StaffCleared is not null)
            return ServiceResult<UnderstandingCheck>.Fail("There is no failed understanding check waiting for staff.");

        check.StaffCleared = clear;
        check.ReviewedBy = user.Username;
        check.ReviewedAt = DateTime.UtcNow;
        check.ReviewNote = note;
        db.Audit(clear ? "UnderstandingCheck.Cleared" : "UnderstandingCheck.NotCleared", check, null, note);
        await db.SaveChangesAsync(ct);

        if (clear)
        {
            // The other rules are run again with the understanding step now cleared.
            var run = await origination.AssessAndDecideAsync(app, check.Quotation.Insurance, null, ct);
            await db.SaveChangesAsync(ct);
            if (run.Result.Outcome != DecisionOutcome.Approved)
                return ServiceResult<UnderstandingCheck>.Fail($"The step is cleared, but the application still needs attention: {run.Result.DominantReason}");
        }
        else
        {
            app.Status = ApplicationStatus.Declined;
            app.DecidedAt = DateTime.UtcNow;
            app.DecidedBy = user.Username;
            app.DecisionReasonCode = "UNDERSTANDING_NOT_CLEARED";
            app.DecisionReason = note;
            db.DecisionRecords.Add(new DecisionRecord
            {
                LoanApplication = app, DecidedBy = user.Username, IsManual = true, Outcome = DecisionOutcome.Declined,
                RuleVersion = DecisionEngine.RuleVersion, DominantReasonCode = "UNDERSTANDING_NOT_CLEARED",
                DominantReason = note, Reason = note
            });
            await db.SaveChangesAsync(ct);
        }
        return ServiceResult<UnderstandingCheck>.Success(check);
    }

    private static List<StoredQuestion> BuildQuestions(Quotation q)
    {
        var first = q.FirstInstalment;
        var questions = new List<(string Text, string Correct, string[] Wrong)>
        {
            ("How much is your first monthly payment?", Rand(first), [Rand(Math.Round(first * 0.75m, 2)), Rand(Math.Round(first * 1.3m, 2))]),
            ("How much will you pay back in total?", Rand(q.TotalRepayable), [Rand(q.Principal), Rand(q.Principal + q.TotalInterest)]),
            ("How many monthly payments will you make?", q.TermMonths.ToString(),
                [(q.TermMonths + 1).ToString(), (q.TermMonths > 1 ? q.TermMonths - 1 : q.TermMonths + 2).ToString()]),
            ("What happens if you miss a payment?",
                "I am in default. Only charges allowed by law can be added, and they can never be more than the unpaid loan amount.",
                ["Nothing happens. The payment is simply cancelled.", "The loan is cancelled and I owe nothing more."]),
            ("What is the interest rate on your loan each month?", string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{q.MonthlyRatePercent:0.##}%"),
                [string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{q.MonthlyRatePercent + 2m:0.##}%"),
                 string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{Math.Max(0.5m, q.MonthlyRatePercent - 1m):0.##}%")])
        };

        var result = new List<StoredQuestion>();
        for (var i = 0; i < questions.Count; i++)
        {
            var (text, correct, wrong) = questions[i];
            var options = wrong.Where(w => w != correct).Distinct().Take(2).ToList();
            var position = (q.Id + i) % 3;
            options.Insert(Math.Min(position, options.Count), correct);
            result.Add(new StoredQuestion(i + 1, text, options, options.IndexOf(correct)));
        }
        return result;
    }

    private static string Rand(decimal value) => $"R{value:0.00}";

    // ---- Agreement and signing ----

    public async Task<ServiceResult<CreditAgreement>> CreateAgreementAsync(LoanApplication app, CancellationToken ct)
    {
        if (app.Status != ApplicationStatus.Approved)
            return ServiceResult<CreditAgreement>.Fail("An agreement can only be created for an approved application.");
        if (app.Loan is not null) return ServiceResult<CreditAgreement>.Fail("This application already has a loan.");

        var gateResult = await gate.EvaluateAsync(ct);
        if (!gateResult.CanOriginate) return ServiceResult<CreditAgreement>.Fail($"New lending is blocked. {gateResult.Summary}");

        var quotation = await OpenQuotationAsync(app.Id, ct);
        if (quotation is null)
            return ServiceResult<CreditAgreement>.Fail("The quotation has expired or does not exist. Request a new quotation.");

        var check = await db.UnderstandingChecks.AsNoTracking().FirstOrDefaultAsync(u => u.QuotationId == quotation.Id, ct);
        if (check is null || !(check.Passed == true || check.StaffCleared == true))
            return ServiceResult<CreditAgreement>.Fail("The understanding step must be completed before the agreement is created.");

        // On the website the three screens and the explicit acceptance are enforced here, so calling this endpoint
        // directly cannot skip any of them.
        if (ChannelPolicy.IsSelfService(app.Channel) && await WebsiteStepsMissingAsync(app, quotation, ct) is { Count: > 0 } missingSteps)
            return ServiceResult<CreditAgreement>.Fail($"Before the agreement can be made: {string.Join(" ", missingSteps)}", 422);

        // The pricing check runs again against today's limits, using the locked quoted price.
        var today = Today;
        var rules = await origination.LoadPricingRulesAsync(today, ct);
        var recheck = PricingEngine.Compute(new PricingRequest(
            quotation.Principal, quotation.TermMonths, quotation.IsFirstLoanOfYear, quotation.MonthlyRatePercent,
            quotation.ServiceFeePerMonth, quotation.StartDate, quotation.InitiationFee, false, quotation.Insurance,
            quotation.InsurancePremiumPerMonth), rules);
        if (!recheck.IsCompliant)
            return ServiceResult<CreditAgreement>.Fail($"The pricing check failed: {string.Join(" ", recheck.Breaches.Select(b => b.Message))}", 422);

        var existing = await db.CreditAgreements
            .FirstOrDefaultAsync(a => a.QuotationId == quotation.Id && a.Status == AgreementStatus.AwaitingSignature, ct);
        if (existing is not null) return ServiceResult<CreditAgreement>.Success(existing);

        var number = await numbers.AgreementAsync(ct);
        var template = await templates.ResolveAsync(TemplateType.Agreement, quotation.Language, !quotation.IsTest, ct);
        if (template is null)
            return ServiceResult<CreditAgreement>.Fail(
                $"There is no approved agreement template in '{quotation.Language}'. The compliance officer must approve one.", 422);
        GeneratedDocument document;
        try
        {
            document = DocumentGenerator.Agreement(quotation, app.Customer, company.Value, quotation.RegistrationNumber, quotation.IsTest, !quotation.IsTest, number, template);
        }
        catch (DocumentFieldMissingException ex)
        {
            return ServiceResult<CreditAgreement>.Fail(ex.Message, 422);
        }

        var hits = ProhibitedClauses.Scan(document.Text);
        if (hits.Count > 0)
            return ServiceResult<CreditAgreement>.Fail(
                $"The agreement template contains wording that may be unlawful: {string.Join(", ", hits.Select(h => h.Description))}.", 422);

        var agreement = new CreditAgreement
        {
            AgreementNumber = number,
            LoanApplication = app,
            Quotation = quotation,
            Language = quotation.Language,
            TemplateVersion = document.TemplateVersion,
            DocumentText = document.Text,
            DocumentHash = document.Hash,
            ClauseScanJson = EvidenceJson.Write(hits),
            OriginationChannel = app.Channel,
            IsTest = quotation.IsTest,
            CreatedBy = user.Username
        };
        db.CreditAgreements.Add(agreement);
        db.Audit("CreditAgreement.Created", agreement, $"{number} from {quotation.QuotationNumber}; hash {document.Hash[..12]}");
        await db.SaveChangesAsync(ct);
        return ServiceResult<CreditAgreement>.Success(agreement);
    }

    public async Task<ServiceResult<Loan>> SignAsync(CreditAgreement agreement, SignRequest request, CancellationToken ct)
    {
        if (agreement.Status != AgreementStatus.AwaitingSignature)
            return ServiceResult<Loan>.Fail("This agreement is not waiting for a signature.");

        var method = request.Method.Trim();
        if (!Enum.TryParse<SignatureMethod>(method, true, out var signatureMethod) || !Enum.IsDefined(signatureMethod))
            return ServiceResult<Loan>.Fail(
                "A tick box or a typed name cannot sign the credit agreement. Use an advanced electronic signature, or sign in person with a member of staff.", 422);

        var quotation = agreement.Quotation;
        var app = agreement.LoanApplication;

        // The channel the signature is made on decides whether it can be made at all (requirement 10.15).
        var signingChannel = request.Channel ?? app.Channel;
        if (ChannelPolicy.CheckSigning(signingChannel, signatureMethod) is { } channelError && (signatureMethod == SignatureMethod.AdvancedElectronic || request.IsStaff))
            return ServiceResult<Loan>.Fail(channelError, 422);
        var today = Today;
        if (quotation.ExpiresOn < today)
        {
            quotation.Status = QuotationStatus.Expired;
            await db.SaveChangesAsync(ct);
            return ServiceResult<Loan>.Fail("The quotation has expired. Request a new quotation.");
        }

        var gateResult = await gate.EvaluateAsync(ct);
        if (!gateResult.CanOriginate) return ServiceResult<Loan>.Fail($"New lending is blocked. {gateResult.Summary}");
        if (app.Status != ApplicationStatus.Approved) return ServiceResult<Loan>.Fail("The application is no longer approved.");

        // An application made on the website needs the consumer's own choices on record: where notices go and how a
        // default notice must be delivered. Staff-made applications are covered by the staff checklist.
        if (ChannelPolicy.IsSelfService(app.Channel))
        {
            var owner = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.CustomerId == app.CustomerId, ct);
            if (ConsumerService.MissingBeforeSigning(app.Customer, owner) is { Count: > 0 } missing)
                return ServiceResult<Loan>.Fail($"Before you can sign: {string.Join(" ", missing)}", 422);

            // The terms to be signed must be exactly the terms that were quoted.
            if (AgreementConsistency.Check(quotation, agreement) is { Count: > 0 } changed)
                return ServiceResult<Loan>.Fail($"This agreement cannot be signed because it no longer matches your quotation. {changed[0]}", 409);
        }

        object evidence;
        string reference;
        var signedAt = DateTime.UtcNow;
        var customer = app.Customer;
        var maskedId = customer.NationalIdNumber.Length > 4
            ? new string('*', customer.NationalIdNumber.Length - 4) + customer.NationalIdNumber[^4..]
            : "****";
        SigningPlaceResult placeResult;

        if (signatureMethod == SignatureMethod.AdvancedElectronic)
        {
            placeResult = SigningPlaceRules.Evaluate(request.Place, request.Location, request.PrivateDwellingException, request.IsStaff, true);
            if (placeResult.Error is not null) return ServiceResult<Loan>.Fail(placeResult.Error, placeResult.Status);

            if (signatures.IsMock && !gateResult.IsTest)
                return ServiceResult<Loan>.Fail("No qualifying advanced electronic signature provider is connected, so the agreement cannot be signed in production.");

            // On the website the whole agreement must have been opened, and a fresh one-time code proves it is the
            // consumer signing. The code is used only after every other check has passed.
            if (ChannelPolicy.IsSelfService(app.Channel))
            {
                if (agreement.ViewedInFullAt is null)
                    return ServiceResult<Loan>.Fail("Open and read every section of the agreement before you sign.", 422);
                if (request.UserId is null || !await otp.ConsumeStepUpAsync(request.UserId.Value, request.StepUpToken, ct))
                    return ServiceResult<Loan>.Fail("Confirm it is you with a security code before you sign.", 403);
            }

            var outcome = await signatures.SignAsync(
                new SignatureRequest(agreement.DocumentHash, request.SignerName, maskedId, request.IpAddress, request.Device), ct);
            if (!outcome.Success) return ServiceResult<Loan>.Fail($"The signature failed: {outcome.Error}", 422);

            reference = outcome.Reference;
            signedAt = outcome.SignedAt;
            evidence = new
            {
                method = "AdvancedElectronic", provider = signatures.Name, providerIsMock = signatures.IsMock,
                documentHash = agreement.DocumentHash, signer = request.SignerName, signerReference = maskedId,
                ipAddress = request.IpAddress, device = request.Device, reference, signedAt
            };
        }
        else
        {
            // A simple signature is only valid when the consumer and the lender's agent are physically together.
            if (!request.IsStaff) return ServiceResult<Loan>.Fail("An in person signature can only be recorded by a staff member.", 403);
            if (string.IsNullOrWhiteSpace(request.Location))
                return ServiceResult<Loan>.Fail("Record where the consumer signed.", 422);
            placeResult = SigningPlaceRules.Evaluate(request.Place, request.Location, request.PrivateDwellingException, true, false);
            if (placeResult.Error is not null) return ServiceResult<Loan>.Fail(placeResult.Error, placeResult.Status);

            reference = $"INPERSON-{Guid.NewGuid():N}"[..21];
            evidence = new
            {
                method = "InPersonSimple", documentHash = agreement.DocumentHash, signer = request.SignerName,
                signerReference = maskedId, staffMember = user.Username, location = request.Location, place = placeResult.Place?.ToString(),
                exception = placeResult.ExceptionUsed ? request.PrivateDwellingException?.Trim() : null,
                device = request.Device, ipAddress = request.IpAddress, reference, signedAt
            };
        }

        agreement.SigningPlace = placeResult.Place;
        agreement.SigningLocation = request.Location?.Trim();
        if (placeResult.ExceptionUsed)
        {
            agreement.SigningExceptionReason = request.PrivateDwellingException!.Trim();
            agreement.SigningExceptionBy = user.Username;
        }
        agreement.Status = AgreementStatus.Signed;
        agreement.SignatureMethod = signatureMethod;
        agreement.SignedAt = signedAt;
        agreement.SignedBy = request.SignerName;
        agreement.SignatureReference = reference;
        agreement.EvidenceJson = EvidenceJson.Write(evidence);
        quotation.Status = QuotationStatus.Accepted;
        quotation.AcceptedAt = signedAt;

        var loan = await BuildLoanAsync(agreement, today, ct);
        db.Loans.Add(loan);
        db.Audit("CreditAgreement.Signed", agreement, $"{agreement.AgreementNumber} signed by {signatureMethod}; reference {reference}");
        db.Audit("Loan.Created", loan,
            $"{loan.LoanNumber}: R{loan.PrincipalAmount:0.00} over {loan.TermMonths} months from {agreement.AgreementNumber}{(loan.IsTest ? " (TEST)" : "")}");

        // The old loan is closed only now that the new loan exists, in the same transaction.
        if (quotation.ReplacedLoanId is { } replacedId)
        {
            var replaced = await db.Loans.Include(l => l.Schedule).FirstOrDefaultAsync(l => l.Id == replacedId, ct);
            if (replaced is null || replaced.Status != LoanStatus.Active)
                return ServiceResult<Loan>.Fail("The loan being replaced is no longer active.");
            CloseReplacedLoan(replaced, loan, quotation.SettlementValue, today);
        }

        // The address in the agreement is the address for legal notices until the consumer gives another in writing.
        var consumer = app.Customer;
        db.NoticeAddresses.Add(new NoticeAddress
        {
            Customer = consumer, Source = AddressSource.Agreement, RecordedBy = user.Username,
            Address = $"{consumer.AddressLine1}, {consumer.City}, {consumer.PostalCode}"
        });

        await db.SaveChangesAsync(ct);
        await delivery.SendAsync(consumer, app.Id, Delivery.AgreementCopy, agreement.Id, agreement.DocumentHash,
            $"Your agreement {agreement.AgreementNumber}", agreement.DocumentText, false, ct);
        await db.SaveChangesAsync(ct);
        if (ChannelPolicy.IsSelfService(app.Channel)) await AddToDocumentLibraryAsync(agreement, consumer, ct);
        return ServiceResult<Loan>.Success(loan);
    }

    // The signed agreement goes into the consumer's own document library, as a copy they can download at any time.
    private async Task AddToDocumentLibraryAsync(CreditAgreement agreement, Customer customer, CancellationToken ct)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(agreement.DocumentText);
        var document = new CustomerDocument
        {
            CustomerId = customer.Id, Type = DocumentType.SignedAgreement, FileName = $"{agreement.AgreementNumber}.txt", ContentType = "text/plain",
            StorageReference = $"agreement:{agreement.Id}", Status = DocumentStatus.Verified, HasContent = true, SizeBytes = bytes.Length,
            ContentHash = agreement.DocumentHash, ReviewedBy = "system", ReviewedAt = DateTime.UtcNow, LoanApplicationId = agreement.LoanApplicationId
        };
        db.CustomerDocuments.Add(document);
        await db.SaveChangesAsync(ct);
        db.CustomerDocumentContents.Add(new CustomerDocumentContent { CustomerDocumentId = document.Id, Content = bytes });
        db.Audit("CustomerDocument.AgreementFiled", document, $"{agreement.AgreementNumber} added to the document library");
        await db.SaveChangesAsync(ct);
    }

    // What a website application still has to do before an agreement may be made (requirements 10.5 and 10.6).
    private async Task<List<string>> WebsiteStepsMissingAsync(LoanApplication app, Quotation quotation, CancellationToken ct)
    {
        var missing = new List<string>();
        if (quotation.ConsumerAcceptedAt is null) missing.Add("Accept the quotation.");

        var choice = await db.InsuranceChoices.AsNoTracking().Where(c => c.QuotationId == quotation.Id)
            .OrderByDescending(c => c.ChosenAt).ThenByDescending(c => c.Id).FirstOrDefaultAsync(ct);
        if (choice is null) missing.Add("Choose your insurance option.");
        else if ((choice.Choice == InsuranceChoiceKind.LenderPolicy) != (quotation.Insurance != InsuranceCover.None))
            missing.Add("Your insurance choice does not match the quotation. Choose again.");

        if (!await db.JourneyStepRecords.AnyAsync(s => s.LoanApplicationId == app.Id && s.Step == JourneyStep.Marketing, ct))
            missing.Add("Choose your marketing options.");
        return missing;
    }

    // Pays off the replaced loan with a settlement payment. Interest and fees that are not yet earned are not charged.
    private void CloseReplacedLoan(Loan replaced, Loan replacement, decimal settlementValue, DateOnly today)
    {
        SettlementCalculator.Prepare(replaced.Schedule, today, replaced.DisbursementDate);
        var allocations = AllocationEngine.Settle(replaced.Schedule, today);
        var amount = Math.Round(allocations.Sum(a => a.InterestAmount + a.FeesAmount + a.PrincipalAmount), 2);
        if (amount > 0m)
        {
            db.Payments.Add(new Payment
            {
                Loan = replaced, Amount = amount, PaymentDate = today, Method = PaymentMethod.Refinance, IsSettlement = true,
                Reference = $"Settled by {replacement.LoanNumber}", ReceivedBy = user.Username,
                FeesAllocated = allocations.Sum(a => a.FeesAmount), InterestAllocated = allocations.Sum(a => a.InterestAmount),
                PrincipalAllocated = allocations.Sum(a => a.PrincipalAmount), Allocations = allocations
            });
        }
        LoanBalances.Refresh(replaced);
        replaced.Status = LoanStatus.Settled;
        replaced.ClosedOn = today;
        replacement.ReplacesLoanId = replaced.Id;
        db.Audit("Loan.SettledByReplacement", replaced, $"Settled with {amount:0.00} by new loan {replacement.LoanNumber}");
    }

    private async Task<Loan> BuildLoanAsync(CreditAgreement agreement, DateOnly today, CancellationToken ct)
    {
        var q = agreement.Quotation;
        var lines = EvidenceJson.Read<List<PricingLine>>(q.ScheduleJson) ?? [];
        var loan = new Loan
        {
            LoanNumber = await numbers.LoanAsync(ct),
            LoanApplication = agreement.LoanApplication,
            CustomerId = agreement.LoanApplication.CustomerId,
            LoanProductId = agreement.LoanApplication.LoanProductId,
            PrincipalAmount = q.Principal,
            MonthlyInterestRatePercent = q.MonthlyRatePercent,
            AnnualInterestRate = q.AnnualEquivalentPercent,
            TermMonths = q.TermMonths,
            InitiationFee = q.InitiationFee,
            MonthlyServiceFee = q.ServiceFeePerMonth,
            InsurancePremium = q.InsurancePremiumPerMonth,
            MonthlyInstallment = PricingEngine.Instalment(q.Principal, q.MonthlyRatePercent, q.TermMonths),
            QuotationId = q.Id,
            AgreementId = agreement.Id,
            IsTest = agreement.IsTest,
            ReplacesLoanId = q.ReplacedLoanId,
            DisbursementDate = today,
            FirstDueDate = today.AddMonths(1),
            MaturityDate = today.AddMonths(q.TermMonths)
        };
        loan.Schedule = lines.Select(l => new RepaymentSchedule
        {
            InstallmentNumber = l.Number,
            DueDate = today.AddMonths(l.Number),
            PrincipalDue = l.Principal,
            InterestDue = l.Interest,
            FeesDue = l.Fees,
            InitiationFeeShare = l.InitiationFee
        }).ToList();
        loan.ScheduleBaseJson = ScheduleSnapshot.Write(loan.Schedule);
        LoanBalances.Refresh(loan);
        return loan;
    }

    private async Task<Quotation?> OpenQuotationAsync(int applicationId, CancellationToken ct)
    {
        var today = Today;
        var quotation = await db.Quotations
            .Where(q => q.LoanApplicationId == applicationId && q.Status == QuotationStatus.Open)
            .OrderByDescending(q => q.PresentedAt).FirstOrDefaultAsync(ct);
        if (quotation is null) return null;
        if (quotation.ExpiresOn >= today) return quotation;

        quotation.Status = QuotationStatus.Expired;
        await db.SaveChangesAsync(ct);
        return null;
    }
}
