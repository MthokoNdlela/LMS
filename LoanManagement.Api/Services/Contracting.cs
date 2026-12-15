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

public record SignRequest(string Method, string? Location, string? Device, string? IpAddress, bool IsStaff, string SignerName);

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
    ICurrentUser user, IOptions<CompanyOptions> company, INumbers numbers, IESignatureProvider signatures) : IContracting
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
        if (!DocumentGenerator.SupportedLanguages.Contains(customer.PreferredLanguage))
            return ServiceResult<Quotation>.Fail($"Documents are not yet available in '{customer.PreferredLanguage}'.", 422);
        if (insurance != InsuranceCover.None && !product.CreditLifeOffered)
            return ServiceResult<Quotation>.Fail("This product does not offer credit life insurance.", 422);

        var today = Today;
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
            new PricingRequest(app.RequestedAmount, app.TermMonths, first, rate, product.MonthlyServiceFee, today, Insurance: insurance), rules);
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
            CreatedBy = user.Username
        };

        try
        {
            var document = DocumentGenerator.Quotation(quotation, customer, company.Value, quotation.RegistrationNumber, quotation.IsTest, !quotation.IsTest);
            quotation.DocumentText = document.Text;
            quotation.DocumentHash = document.Hash;
        }
        catch (DocumentFieldMissingException ex)
        {
            return ServiceResult<Quotation>.Fail(ex.Message, 422);
        }

        // Presented on the application page; proof of delivery through the consumer's chosen channel arrives with the delivery service.
        quotation.DeliveredAt = quotation.PresentedAt;
        quotation.DeliveredVia = DeliveryChannel.WebPage;
        quotation.DeliveryProof = "Presented on the application page.";

        db.Quotations.Add(quotation);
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
                ["Nothing happens. The payment is simply cancelled.", "The loan is cancelled and I owe nothing more."])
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
        GeneratedDocument document;
        try
        {
            document = DocumentGenerator.Agreement(quotation, app.Customer, company.Value, quotation.RegistrationNumber, quotation.IsTest, !quotation.IsTest, number);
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

        object evidence;
        string reference;
        var signedAt = DateTime.UtcNow;
        var customer = app.Customer;
        var maskedId = customer.NationalIdNumber.Length > 4
            ? new string('*', customer.NationalIdNumber.Length - 4) + customer.NationalIdNumber[^4..]
            : "****";

        if (signatureMethod == SignatureMethod.AdvancedElectronic)
        {
            if (signatures.IsMock && !gateResult.IsTest)
                return ServiceResult<Loan>.Fail("No qualifying advanced electronic signature provider is connected, so the agreement cannot be signed in production.");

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

            reference = $"INPERSON-{Guid.NewGuid():N}"[..21];
            evidence = new
            {
                method = "InPersonSimple", documentHash = agreement.DocumentHash, signer = request.SignerName,
                signerReference = maskedId, staffMember = user.Username, location = request.Location,
                device = request.Device, ipAddress = request.IpAddress, reference, signedAt
            };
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
        await db.SaveChangesAsync(ct);
        return ServiceResult<Loan>.Success(loan);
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
            FeesDue = l.Fees
        }).ToList();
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
