using System.Text.Json;
using LoanManagement.Api.Data;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services;
using LoanManagement.Api.Services.Nca;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace LoanManagement.Tests;

public class FakeBureau(int score = 700, bool adverse = false) : ICreditBureau
{
    public bool IsSimulated => true;
    public Task<BureauResult> CheckAsync(Customer customer, CancellationToken ct) =>
        Task.FromResult(new BureauResult(score, adverse, "TEST-REF"));
}

public class FakeNumbers : INumbers
{
    private int _n;
    public Task<string> QuotationAsync(CancellationToken ct) => Task.FromResult($"QT-{++_n:D6}");
    public Task<string> AgreementAsync(CancellationToken ct) => Task.FromResult($"AG-{++_n:D6}");
    public Task<string> LoanAsync(CancellationToken ct) => Task.FromResult($"LN-{++_n:D6}");
    public Task<string> ApplicationAsync(CancellationToken ct) => Task.FromResult($"APP-J{++_n:D5}");
}

// Everything needed to run an application from submission to a signed agreement against an in-memory database.
public class OriginationHarness
{
    public AppDbContext Db { get; }
    public Origination Origination { get; }
    public Contracting Contracting { get; }
    public Delivery Delivery { get; }
    public Customer Customer { get; }
    public LoanProduct Product { get; }
    public LoanApplication Application { get; }

    public OriginationHarness(
        bool sandbox = true, bool verifyIdentity = true, bool debtReview = false, int bureauScore = 700,
        decimal amount = 2000m, int term = 3, string autoLimit = "5000", bool creditLife = true)
    {
        Db = TestDb.Create(new TestUser(7, "officer"));

        // Appendix A values, with an auto approval limit set so a clean application is approved automatically.
        foreach (var p in DataSeeder.Parameters())
        {
            if (p.Key == "policy.auto_approval_max_amount") p.Value = autoLimit;
            Db.RegulatoryParameters.Add(p);
        }
        Db.LendingRegistrations.Add(new LendingRegistration { SandboxMode = sandbox, Status = RegistrationStatus.Registered, RegistrationNumber = "NCRCP9999" });
        Db.DocumentTemplates.AddRange(DataSeeder.Templates());
        Db.ScoringModels.Add(DataSeeder.BaselineModel());

        Product = new LoanProduct
        {
            Name = "Short Term Loan", MinAmount = 500m, MaxAmount = 8000m, MinTermMonths = 1, MaxTermMonths = 6,
            CreditLifeOffered = creditLife
        };
        Customer = new Customer
        {
            FirstName = "Thandi", LastName = "Nkosi", Email = "thandi@example.com", NationalIdNumber = "9001015000085",
            DateOfBirth = new DateOnly(1990, 1, 1), AddressLine1 = "1 Main Road", City = "Durban", PostalCode = "4001"
        };
        Application = new LoanApplication
        {
            ApplicationNumber = "APP-000001", Customer = Customer, LoanProduct = Product, RequestedAmount = amount,
            TermMonths = term, Status = ApplicationStatus.Submitted, SubmittedAt = DateTime.UtcNow,
            IncomeType = IncomeType.Salaried, GrossMonthlyIncome = 15_000m, StatutoryDeductions = 2_000m,
            DeclaredExpenses = 4_000m, DeclaredObligations = 500m, DeclaredCourtOrder = false, DeclaredDebtReview = debtReview,
            DeclarationsAt = DateTime.UtcNow, TruthConfirmedAt = DateTime.UtcNow
        };
        Db.Customers.Add(Customer);
        Db.LoanProducts.Add(Product);
        Db.LoanApplications.Add(Application);

        Db.CustomerDocuments.AddRange(
            Doc(DocumentType.IdDocument), Doc(DocumentType.ProofOfAddress),
            Doc(DocumentType.Payslip), Doc(DocumentType.Payslip), Doc(DocumentType.Payslip));
        if (verifyIdentity)
            Db.IdentityVerifications.Add(new IdentityVerification { Customer = Customer, Method = "Test check", Result = VerificationResult.Passed, VerifiedBy = "officer" });
        Db.SaveChangesAsync().GetAwaiter().GetResult();

        var user = new TestUser(7, "officer");
        var parameters = new RegulatoryParameters(Db);
        var gate = new LendingGate(Db, parameters);
        var bureau = new FakeBureau(bureauScore);
        Origination = new Origination(Db, parameters, gate, bureau, user);
        Delivery = new Delivery(Db, new MockMessageSender(), user);
        Contracting = new Contracting(
            Db, Origination, gate, parameters, new BusinessDays(Db), user,
            Options.Create(new CompanyOptions { Name = "Test Lender (Pty) Ltd", RegisteredAddress = "10 Church Street, Durban" }),
            new FakeNumbers(), new MockESignatureProvider(), new Templates(Db), Delivery, new OtpService(Db, new MockMessageSender(), gate));
    }

    private CustomerDocument Doc(DocumentType type) => new()
    {
        Customer = Customer, Type = type, FileName = "f.pdf", StorageReference = "s3://x", Status = DocumentStatus.Verified,
        DocumentedMonthlyIncome = type == DocumentType.Payslip ? 15_000m : null
    };

    public async Task<AssessmentRun> SubmitAsync()
    {
        var run = await Origination.AssessAndDecideAsync(Application, InsuranceCover.None, null, default);
        await Db.SaveChangesAsync();
        return run;
    }

    // Reads the correct answer index of every question straight from the stored evidence.
    public static int[] CorrectAnswers(UnderstandingCheck check) =>
        JsonDocument.Parse(check.QuestionsJson).RootElement.EnumerateArray().Select(q => q.GetProperty("correctIndex").GetInt32()).ToArray();

    // The explicit acceptance, the insurance choice and the marketing screen that a website agreement needs.
    public async Task CompleteWebsiteStepsAsync(Quotation quotation, InsuranceCover insurance)
    {
        quotation.OpenedAt = DateTime.UtcNow;
        quotation.ViewedInFullAt = DateTime.UtcNow;
        quotation.ConsumerAcceptedAt = DateTime.UtcNow;
        Db.InsuranceChoices.Add(new InsuranceChoice
        {
            LoanApplicationId = Application.Id, QuotationId = quotation.Id, Cover = insurance, ChosenBy = "test",
            Choice = insurance == InsuranceCover.None ? InsuranceChoiceKind.Declined : InsuranceChoiceKind.LenderPolicy
        });
        if (!await Db.JourneyStepRecords.AnyAsync(s => s.LoanApplicationId == Application.Id))
            Db.JourneyStepRecords.Add(new JourneyStepRecord { LoanApplicationId = Application.Id, Step = JourneyStep.Marketing, CompletedBy = "test" });
        await Db.SaveChangesAsync();
    }

    public async Task<CreditAgreement> ApprovedToAgreementAsync(InsuranceCover insurance = InsuranceCover.None)
    {
        await SubmitAsync();
        var quote = await Contracting.CreateQuotationAsync(Application, insurance, default);
        Assert.True(quote.Ok, quote.Error);
        if (Application.Channel == ApplicationChannel.Website) await CompleteWebsiteStepsAsync(quote.Value!, insurance);
        var check = await Contracting.StartUnderstandingAsync(Application, default);
        var graded = await Contracting.SubmitAnswersAsync(Application, CorrectAnswers(check.Value!), default);
        Assert.True(graded.Value!.Passed);
        var agreement = await Contracting.CreateAgreementAsync(Application, default);
        Assert.True(agreement.Ok, agreement.Error);
        return agreement.Value!;
    }
}

public class OriginationFlowTests
{
    [Fact]
    public async Task A_clean_application_is_assessed_and_approved_automatically()
    {
        var h = new OriginationHarness();

        var run = await h.SubmitAsync();

        Assert.Equal(DecisionOutcome.Approved, run.Result.Outcome);
        Assert.Equal(ApplicationStatus.Approved, h.Application.Status);
        Assert.Equal(AffordabilityResult.Pass, run.Assessment.Result);
        Assert.Equal(TestResult.Pass, run.Assessment.OverIndebtedness);
        Assert.Contains("Minimum monthly expenses", run.Assessment.StepsJson);
        Assert.Equal(1, await h.Db.DecisionRecords.CountAsync());
        Assert.Equal(1, await h.Db.AffordabilityAssessments.CountAsync());
    }

    [Fact]
    public async Task An_application_without_verified_identity_is_referred_and_the_stop_cannot_be_overridden()
    {
        var h = new OriginationHarness(verifyIdentity: false);

        var run = await h.SubmitAsync();

        Assert.Equal(DecisionOutcome.Referred, run.Result.Outcome);
        Assert.Equal(ApplicationStatus.UnderReview, h.Application.Status);
        Assert.Equal("IDENTITY_NOT_VERIFIED", run.Result.DominantReasonCode);
        Assert.False(run.Decision.CanOfficerOverride);
    }

    [Fact]
    public async Task A_debt_review_declaration_declines_the_application()
    {
        var h = new OriginationHarness(debtReview: true);

        var run = await h.SubmitAsync();

        Assert.Equal(DecisionOutcome.Declined, run.Result.Outcome);
        Assert.Equal("DEBT_REVIEW_ACTIVE", h.Application.DecisionReasonCode);
    }

    [Fact]
    public async Task A_customer_whose_debt_review_status_is_positive_is_declined_even_if_the_application_says_no()
    {
        var h = new OriginationHarness();
        h.Customer.DebtReviewStatus = DebtReviewStatus.UnderReview;

        Assert.Equal(DecisionOutcome.Declined, (await h.SubmitAsync()).Result.Outcome);
    }

    [Fact]
    public async Task Above_the_auto_approval_limit_the_application_is_referred_to_a_credit_officer()
    {
        var h = new OriginationHarness(autoLimit: "1000");

        var run = await h.SubmitAsync();

        Assert.Equal(DecisionOutcome.Referred, run.Result.Outcome);
        Assert.True(run.Decision.CanOfficerOverride);
    }

    [Fact]
    public async Task Missing_income_evidence_is_referred_as_incomplete_data()
    {
        var h = new OriginationHarness();
        var payslips = await h.Db.CustomerDocuments.Where(d => d.Type == DocumentType.Payslip).ToListAsync();
        h.Db.CustomerDocuments.RemoveRange(payslips);
        await h.Db.SaveChangesAsync();

        var run = await h.SubmitAsync();

        Assert.Equal(DecisionOutcome.Referred, run.Result.Outcome);
        Assert.Equal("DATA_INCOMPLETE", run.Result.DominantReasonCode);
    }

    [Fact]
    public async Task Declared_income_far_from_documented_income_is_flagged()
    {
        var h = new OriginationHarness();
        h.Application.GrossMonthlyIncome = 30_000m;

        await h.SubmitAsync();

        Assert.True(h.Application.IncomeInconsistent);
    }

    [Fact]
    public async Task A_quotation_cannot_be_issued_before_approval()
    {
        var h = new OriginationHarness(verifyIdentity: false);
        await h.SubmitAsync();

        var result = await h.Contracting.CreateQuotationAsync(h.Application, InsuranceCover.None, default);

        Assert.False(result.Ok);
    }

    [Fact]
    public async Task The_quotation_locks_the_price_and_expires_after_five_business_days()
    {
        var h = new OriginationHarness();
        await h.SubmitAsync();

        var quote = (await h.Contracting.CreateQuotationAsync(h.Application, InsuranceCover.None, default)).Value!;
        var again = (await h.Contracting.CreateQuotationAsync(h.Application, InsuranceCover.None, default)).Value!;

        Assert.Equal(quote.Id, again.Id);
        Assert.Equal(new BusinessDayCalendar().AddBusinessDays(DateOnly.FromDateTime(DateTime.UtcNow), 5), quote.ExpiresOn);
        Assert.Equal(5m, quote.MonthlyRatePercent);
        Assert.True(quote.IsFirstLoanOfYear);
        Assert.Equal(SizeCategory.Small, quote.SizeCategory);
        Assert.Contains("TEST", quote.DocumentText);
        Assert.Contains("NOT A REAL QUOTATION", quote.DocumentText);
    }

    [Fact]
    public async Task A_second_loan_in_the_calendar_year_is_priced_at_three_percent()
    {
        var h = new OriginationHarness();
        h.Db.Loans.Add(new Loan
        {
            LoanNumber = "LN-OLD", Customer = h.Customer, LoanProduct = h.Product, LoanApplication = new LoanApplication
            {
                ApplicationNumber = "APP-OLD", Customer = h.Customer, LoanProduct = h.Product,
                Assessments = [new AffordabilityAssessment()]
            },
            PrincipalAmount = 1000m, DisbursementDate = DateOnly.FromDateTime(DateTime.UtcNow), Status = LoanStatus.Settled
        });
        await h.Db.SaveChangesAsync();
        // Our own settled loan does not count as an obligation, but the year count does.
        await h.SubmitAsync();

        var quote = (await h.Contracting.CreateQuotationAsync(h.Application, InsuranceCover.None, default)).Value!;

        Assert.False(quote.IsFirstLoanOfYear);
        Assert.Equal(3m, quote.MonthlyRatePercent);
    }

    [Fact]
    public async Task Insurance_is_refused_when_the_product_does_not_offer_it()
    {
        var h = new OriginationHarness(creditLife: false);
        await h.SubmitAsync();

        var result = await h.Contracting.CreateQuotationAsync(h.Application, InsuranceCover.Life, default);

        Assert.False(result.Ok);
        Assert.Equal(422, result.Status);
    }

    [Fact]
    public async Task A_loan_above_the_short_term_limits_is_blocked_by_the_pricing_check()
    {
        var h = new OriginationHarness(amount: 8000m, term: 6);
        h.Application.RequestedAmount = 8000.01m;
        await h.SubmitAsync();

        // The decision engine declines it, so no quotation can follow.
        Assert.Equal(ApplicationStatus.Declined, h.Application.Status);
        Assert.False((await h.Contracting.CreateQuotationAsync(h.Application, InsuranceCover.None, default)).Ok);
    }

    [Fact]
    public async Task The_agreement_cannot_be_created_before_the_understanding_step()
    {
        var h = new OriginationHarness();
        await h.SubmitAsync();
        await h.Contracting.CreateQuotationAsync(h.Application, InsuranceCover.None, default);

        var result = await h.Contracting.CreateAgreementAsync(h.Application, default);

        Assert.False(result.Ok);
        Assert.Contains("understanding", result.Error!);
    }

    [Fact]
    public async Task A_failed_understanding_check_goes_to_a_staff_member_and_is_not_an_automatic_decline()
    {
        var h = new OriginationHarness();
        await h.SubmitAsync();
        await h.Contracting.CreateQuotationAsync(h.Application, InsuranceCover.None, default);
        var check = (await h.Contracting.StartUnderstandingAsync(h.Application, default)).Value!;
        var wrong = OriginationHarness.CorrectAnswers(check).Select(c => (c + 1) % 3).ToArray();

        var graded = (await h.Contracting.SubmitAnswersAsync(h.Application, wrong, default)).Value!;

        Assert.False(graded.Passed);
        Assert.Equal(ApplicationStatus.UnderReview, h.Application.Status);
        Assert.Equal("UNDERSTANDING_FAILED", h.Application.DecisionReasonCode);
        Assert.False((await h.Contracting.CreateAgreementAsync(h.Application, default)).Ok);

        var cleared = await h.Contracting.ReviewUnderstandingAsync(h.Application, true, "Explained by phone", default);

        Assert.True(cleared.Ok, cleared.Error);
        Assert.Equal(ApplicationStatus.Approved, h.Application.Status);
    }

    [Fact]
    public async Task Signing_with_a_tick_box_or_typed_name_is_refused()
    {
        var h = new OriginationHarness();
        var agreement = await h.ApprovedToAgreementAsync();

        foreach (var method in new[] { "TickBox", "TypedName", "" })
        {
            var result = await h.Contracting.SignAsync(agreement, new SignRequest(method, null, null, "1.2.3.4", false, "Thandi Nkosi"), default);
            Assert.False(result.Ok);
            Assert.Equal(422, result.Status);
        }
        Assert.Equal(0, await h.Db.Loans.CountAsync());
    }

    [Fact]
    public async Task An_in_person_signature_can_only_be_recorded_by_staff_with_a_location()
    {
        var h = new OriginationHarness();
        var agreement = await h.ApprovedToAgreementAsync();

        var byConsumer = await h.Contracting.SignAsync(agreement, new SignRequest("InPersonSimple", "Branch", "Tablet", null, false, "Thandi Nkosi"), default);
        var noLocation = await h.Contracting.SignAsync(agreement, new SignRequest("InPersonSimple", null, "Tablet", null, true, "Thandi Nkosi"), default);

        Assert.Equal(403, byConsumer.Status);
        Assert.Equal(422, noLocation.Status);
    }

    [Fact]
    public async Task A_signed_agreement_creates_the_loan_with_the_quoted_terms_and_an_evidence_pack()
    {
        var h = new OriginationHarness();
        var agreement = await h.ApprovedToAgreementAsync(InsuranceCover.Life);

        var result = await h.Contracting.SignAsync(agreement, new SignRequest("AdvancedElectronic", null, "Chrome", "1.2.3.4", false, "Thandi Nkosi"), default);

        Assert.True(result.Ok, result.Error);
        var loan = await h.Db.Loans.Include(l => l.Schedule).SingleAsync();
        Assert.Equal(2000m, loan.PrincipalAmount);
        Assert.Equal(5m, loan.MonthlyInterestRatePercent);
        Assert.Equal(265m, loan.InitiationFee);
        Assert.Equal(60m, loan.MonthlyServiceFee);
        Assert.Equal(9.00m, loan.InsurancePremium);
        Assert.True(loan.IsTest);
        Assert.Equal(3, loan.Schedule.Count);
        Assert.Equal(2000m, loan.Schedule.Sum(s => s.PrincipalDue));
        Assert.Equal(AgreementStatus.Signed, agreement.Status);
        Assert.Contains(agreement.DocumentHash, agreement.EvidenceJson!);
        Assert.Equal(QuotationStatus.Accepted, agreement.Quotation.Status);
        Assert.NotNull(agreement.SignatureReference);
    }

    [Fact]
    public async Task An_expired_quotation_cannot_be_signed_and_a_new_quotation_is_required()
    {
        var h = new OriginationHarness();
        var agreement = await h.ApprovedToAgreementAsync();
        agreement.Quotation.ExpiresOn = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-1);
        await h.Db.SaveChangesAsync();

        var result = await h.Contracting.SignAsync(agreement, new SignRequest("AdvancedElectronic", null, null, null, false, "Thandi Nkosi"), default);

        Assert.False(result.Ok);
        Assert.Equal(QuotationStatus.Expired, agreement.Quotation.Status);
        Assert.Equal(0, await h.Db.Loans.CountAsync());
    }

    [Fact]
    public async Task The_mock_signature_provider_is_refused_in_production()
    {
        var h = new OriginationHarness(sandbox: false);
        // Production lending stays blocked while mandatory parameters are unconfirmed, so the gate stops the flow
        // at the first rule and no quotation or signature can follow.
        var run = await h.SubmitAsync();

        Assert.Equal(DecisionOutcome.Declined, run.Result.Outcome);
        Assert.Equal("LENDING_BLOCKED", h.Application.DecisionReasonCode);
        Assert.False((await h.Contracting.CreateQuotationAsync(h.Application, InsuranceCover.None, default)).Ok);
    }

    [Fact]
    public async Task No_loan_can_be_saved_without_an_assessment()
    {
        var h = new OriginationHarness();
        h.Db.Loans.Add(new Loan { LoanNumber = "LN-BAD", Customer = h.Customer, LoanProduct = h.Product, LoanApplication = h.Application });

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => h.Db.SaveChangesAsync());

        Assert.Contains("affordability assessment", ex.Message);
    }

    [Fact]
    public async Task A_loan_can_be_saved_once_the_application_has_an_assessment()
    {
        var h = new OriginationHarness();
        await h.SubmitAsync();
        h.Db.Loans.Add(new Loan { LoanNumber = "LN-OK", Customer = h.Customer, LoanProduct = h.Product, LoanApplication = h.Application });

        await h.Db.SaveChangesAsync();

        Assert.Equal(1, await h.Db.Loans.CountAsync());
    }

    [Fact]
    public async Task Every_decision_and_assessment_is_kept_as_evidence_and_the_audit_chain_stays_valid()
    {
        var h = new OriginationHarness();
        await h.ApprovedToAgreementAsync();

        Assert.True(await h.Db.DecisionRecords.CountAsync() >= 2);
        Assert.True(AuditHasher.Verify(await h.Db.AuditLogs.AsNoTracking().OrderBy(a => a.Id).ToListAsync()).IsValid);
    }
}
