using LoanManagement.Api.Data;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services.Nca;
using Microsoft.EntityFrameworkCore;
using static LoanManagement.Api.Services.ParameterKeys;

namespace LoanManagement.Api.Services;

public record AssessOptions(
    bool AcceptLowerExpenses = false, string? LowerExpensesReason = null, bool AnnexureACompleted = false, string? Notes = null);

public record AssessmentRun(
    AffordabilityAssessment Assessment, DecisionRecord Decision, DecisionResult Result, PricingResult Pricing);

public interface IOrigination
{
    Task<PricingRules> LoadPricingRulesAsync(DateOnly asAt, CancellationToken ct);
    Task<ClassificationRules> LoadClassificationRulesAsync(DateOnly asAt, CancellationToken ct);
    Task<bool> IsFirstLoanOfYearAsync(int customerId, DateOnly date, CancellationToken ct);

    // True when the application replaces a loan of a kind that carries no initiation fee (Regulation 43(2)).
    Task<bool> IsFeeFreeReplacementAsync(LoanApplication application, DateOnly date, CancellationToken ct);

    // Runs the Regulation 23A assessment, the over-indebtedness test and the decision pipeline, stores the evidence
    // and moves the application to Approved, Declined or UnderReview (referred). The caller saves the changes.
    Task<AssessmentRun> AssessAndDecideAsync(
        LoanApplication application, InsuranceCover insurance, AssessOptions? options, CancellationToken ct);
}

public class Origination(
    AppDbContext db, IRegulatoryParameters parameters, ILendingGate gate, ICreditBureau bureau, ICurrentUser user)
    : IOrigination
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    public async Task<PricingRules> LoadPricingRulesAsync(DateOnly asAt, CancellationToken ct) => new(
        FirstLoanMonthlyCapPercent: await parameters.GetDecimalAsync(InterestFirstLoanMonthly, asAt, ct),
        SubsequentLoanMonthlyCapPercent: await parameters.GetDecimalAsync(InterestSubsequentMonthly, asAt, ct),
        InitiationBase: await parameters.GetDecimalAsync(InitiationBase, asAt, ct),
        InitiationRatePercent: await parameters.GetDecimalAsync(InitiationRateAbove, asAt, ct),
        InitiationThreshold: await parameters.GetDecimalAsync(InitiationThreshold, asAt, ct),
        InitiationAbsoluteCap: await parameters.GetDecimalAsync(InitiationAbsoluteCap, asAt, ct),
        InitiationRelativeCapPercent: await parameters.GetDecimalAsync(InitiationRelativeCapPercent, asAt, ct),
        ServiceFeeMonthlyMax: await parameters.GetDecimalAsync(ServiceFeeMonthlyMax, asAt, ct),
        ChargeVat: await parameters.GetBoolAsync(VatChargeOnFees, asAt, ct),
        VatRatePercent: await parameters.GetDecimalAsync(VatRatePercent, asAt, ct),
        CreditLifePer1000: await parameters.GetDecimalAsync(CreditLifePer1000, asAt, ct),
        DisabilityPer1000: await parameters.GetDecimalAsync(CreditLifeDisabilityPer1000, asAt, ct),
        ShortTermMaxPrincipal: await parameters.GetDecimalAsync(ShortTermMaxPrincipal, asAt, ct),
        ShortTermMaxTermMonths: await parameters.GetIntAsync(ShortTermMaxTermMonths, asAt, ct),
        ProductMaxPrincipal: await parameters.GetDecimalAsync(ProductMaxPrincipal, asAt, ct),
        ProductMaxTermMonths: await parameters.GetIntAsync(ProductMaxTermMonths, asAt, ct));

    public async Task<ClassificationRules> LoadClassificationRulesAsync(DateOnly asAt, CancellationToken ct) => new(
        await parameters.GetDecimalAsync(SizeSmallMax, asAt, ct),
        await parameters.GetDecimalAsync(SizeLargeMin, asAt, ct),
        await parameters.GetDecimalAsync(ShortTermMaxPrincipal, asAt, ct),
        await parameters.GetIntAsync(ShortTermMaxTermMonths, asAt, ct));

    // Counts the short term loans this company made to the consumer in the calendar year. Whether loans from other
    // credit providers also count is an open point (Appendix E); until a bureau can tell us, the cautious reading
    // is that the loan is a later loan, which carries the lower cap.
    public async Task<bool> IsFirstLoanOfYearAsync(int customerId, DateOnly date, CancellationToken ct)
    {
        var basis = (await parameters.GetAsync(InterestLoanCountingBasis, date, ct))?.Value;
        if (string.Equals(basis, "AllProviders", StringComparison.OrdinalIgnoreCase) && bureau.IsSimulated) return false;

        var start = new DateOnly(date.Year, 1, 1);
        var end = new DateOnly(date.Year, 12, 31);
        return !await db.Loans.AnyAsync(l => l.CustomerId == customerId && l.DisbursementDate >= start && l.DisbursementDate <= end, ct);
    }

    public async Task<bool> IsFeeFreeReplacementAsync(LoanApplication application, DateOnly date, CancellationToken ct)
    {
        if (application.ReplacesLoanId is null || application.ReplacementKind is null) return false;

        var free = (await parameters.GetAsync(ReplacementNoInitiationFee, date, ct))?.Value;
        if (free is not null && bool.TryParse(free, out var enabled) && !enabled) return false;

        // The kinds that are caught are configurable by the compliance officer pending legal confirmation.
        var kinds = (await parameters.GetAsync(ReplacementKindsCaught, date, ct))?.Value ?? "TopUp,Increase,Refinance,Consolidation";
        return kinds.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Contains(application.ReplacementKind.ToString(), StringComparer.OrdinalIgnoreCase);
    }

    public async Task<AssessmentRun> AssessAndDecideAsync(
        LoanApplication app, InsuranceCover insurance, AssessOptions? options, CancellationToken ct)
    {
        var today = Today;
        var customer = app.Customer;
        var product = app.LoanProduct;
        var rules = await LoadPricingRulesAsync(today, ct);

        var first = await IsFirstLoanOfYearAsync(customer.Id, today, ct);
        var rate = first ? product.FirstLoanMonthlyRatePercent : product.SubsequentLoanMonthlyRatePercent;
        var feeFree = await IsFeeFreeReplacementAsync(app, today, ct);
        var pricing = PricingEngine.Compute(
            new PricingRequest(app.RequestedAmount, app.TermMonths, first, rate, product.MonthlyServiceFee, today, Insurance: insurance,
                IsReplacement: feeFree), rules);
        // The assessment uses the largest monthly outflow in the schedule, which is the most the consumer must find.
        var instalment = pricing.Schedule.Count > 0 ? pricing.Schedule.Max(l => l.Total) : 0m;

        // Evidence on file
        var documents = await db.CustomerDocuments.AsNoTracking()
            .Where(d => d.CustomerId == customer.Id && d.Status == DocumentStatus.Verified).ToListAsync(ct);
        var evidence = new IncomeEvidence(
            documents.Count(d => d.Type == DocumentType.Payslip),
            documents.Count(d => d.Type == DocumentType.BankStatement),
            documents.Count(d => d.Type == DocumentType.ProofOfIncome),
            documents.Count(d => d.Type == DocumentType.FinancialStatement));
        var minPayslips = (int)await parameters.GetDecimalAsync(AffordabilityMinPayslips, today, ct);
        var incomeEvidence = IncomeEvidenceRules.Check(app.IncomeType, evidence, minPayslips);

        var missing = new List<string>();
        if (app.DeclarationsAt is null || app.DeclaredCourtOrder is null || app.DeclaredDebtReview is null)
            missing.Add("The court order and debt review declarations have not been answered.");
        if (app.TruthConfirmedAt is null) missing.Add("The applicant has not confirmed that the information is true and complete.");
        if (!documents.Any(d => d.Type == DocumentType.IdDocument)) missing.Add("There is no verified copy of the identity document.");
        if (!documents.Any(d => d.Type == DocumentType.ProofOfAddress)) missing.Add("There is no verified proof of address.");
        if (!incomeEvidence.Complete) missing.Add(incomeEvidence.Message);

        // Income as declared against income shown by the documents (requirement 2.2).
        var periods = EvidenceJson.Read<List<decimal>>(app.PayPeriodIncomesJson);
        var declaredGross = periods is { Count: >= 3 } ? Math.Round(periods.Average(), 2) : app.GrossMonthlyIncome;
        var documented = documents.Where(d => d.DocumentedMonthlyIncome > 0m).Select(d => d.DocumentedMonthlyIncome!.Value).ToList();
        var tolerance = await OptionalDecimalAsync(IncomeTolerancePercent, today, ct) ?? 10m;
        app.IncomeInconsistent = documented.Count > 0 && documented.Average() > 0m
            && Math.Abs(declaredGross - documented.Average()) / documented.Average() * 100m > tolerance;

        // Existing obligations and history: declaration, bureau and our own ledger.
        var bureauResult = await bureau.CheckAsync(customer, ct);
        var loans = await db.Loans.AsNoTracking().Include(l => l.Schedule).Where(l => l.CustomerId == customer.Id).ToListAsync(ct);
        // The loan being replaced is settled by the new one, so it is not an existing obligation or a concurrent loan.
        var ledger = loans.Where(l => l.Status == LoanStatus.Active && l.Id != app.ReplacesLoanId)
            .Sum(l => l.MonthlyInstallment + l.MonthlyServiceFee + l.InsurancePremium);
        var obligations = OverIndebtednessTest.ResolveObligations(app.DeclaredObligations, bureauResult.MonthlyObligations, ledger);
        var history = BuildHistory(loans, today);

        // Lower declared expenses are carried forward when an officer accepted them on an earlier run.
        var previous = await db.AffordabilityAssessments.AsNoTracking().Where(a => a.LoanApplicationId == app.Id)
            .OrderByDescending(a => a.AssessedAt).ThenByDescending(a => a.Id).FirstOrDefaultAsync(ct);
        var accept = options?.AcceptLowerExpenses ?? previous?.AcceptedLowerExpenses ?? false;
        var reason = options?.LowerExpensesReason ?? previous?.LowerExpensesReason;
        var annexure = options?.AnnexureACompleted ?? previous?.AnnexureACompleted ?? false;

        var bands = MinimumExpenses.Parse((await parameters.GetAsync(MinimumExpensesTable, today, ct))?.Value
            ?? throw new ParameterMissingException(MinimumExpensesTable, today));

        var affordabilityInput = new AffordabilityInput(
            app.IncomeType, app.GrossMonthlyIncome, periods, app.StatutoryDeductions, app.DeclaredExpenses,
            obligations.Amount, instalment, product.StressMarginPercent, accept, reason, annexure,
            app.BusinessPurpose, app.BusinessRevenueEstimate, app.BusinessBasis);
        var affordability = AffordabilityEngine.Assess(affordabilityInput, bands);
        var overIndebtedness = OverIndebtednessTest.Test(new OverIndebtednessInput(obligations, affordability.DiscretionaryAfterLoan, history));

        var assessment = new AffordabilityAssessment
        {
            LoanApplication = app,
            AssessedBy = user.UserId is null ? "system" : user.Username,
            RuleVersion = $"{AffordabilityEngine.RuleVersion}/{OverIndebtednessTest.RuleVersion}",
            IncomeType = app.IncomeType,
            GrossIncomeUsed = affordability.GrossIncomeUsed,
            StatutoryDeductions = app.StatutoryDeductions,
            DeclaredExpenses = app.DeclaredExpenses,
            MinimumExpenses = affordability.MinimumExpenses,
            ExpensesUsed = affordability.ExpensesUsed,
            ExistingObligations = obligations.Amount,
            ObligationsSource = obligations.Source,
            ProposedInstalment = instalment,
            DiscretionaryIncome = affordability.DiscretionaryIncome,
            DiscretionaryAfterLoan = affordability.DiscretionaryAfterLoan,
            StressMarginPercent = product.StressMarginPercent,
            StressedInstalment = affordability.StressedInstalment,
            StressedDiscretionaryAfterLoan = affordability.StressedDiscretionaryAfterLoan,
            StressPassed = affordability.StressPassed,
            AcceptedLowerExpenses = accept,
            LowerExpensesReason = reason,
            AnnexureACompleted = annexure,
            Result = affordability.Result,
            OverIndebtedness = overIndebtedness.Result,
            ReasonCodes = string.Join(";", affordability.ReasonCodes.Concat(overIndebtedness.ReasonCodes)),
            Messages = string.Join(" ", affordability.Messages.Concat(overIndebtedness.Messages)),
            LatePayments = history.LatePayments,
            MaxDaysInArrears = history.MaxDaysInArrears,
            PriorDefaultOrEnforcement = history.PriorDefaultOrEnforcement,
            BureauScore = bureauResult.Score,
            BureauAdverseListing = bureauResult.HasAdverseListing,
            BureauReference = bureauResult.Reference,
            BureauIsSimulated = bureau.IsSimulated,
            StepsJson = EvidenceJson.Write(affordability.Steps),
            InputJson = EvidenceJson.Write(new { affordabilityInput, pricing = new { first, rate, instalment }, history }),
            Notes = options?.Notes
        };
        db.AffordabilityAssessments.Add(assessment);

        // Scorecards: the approved champion is used in the decision; challengers run alongside without affecting it.
        var scoreInputs = new ScoreInputs(bureauResult.Score, affordability.GrossIncomeUsed, affordability.DiscretionaryAfterLoan,
            history.LatePayments, history.MaxDaysInArrears, obligations.Amount);
        var models = await db.ScoringModels.AsNoTracking()
            .Where(m => m.Status == ModelStatus.Approved && m.EffectiveFrom != null && m.EffectiveFrom <= today).ToListAsync(ct);
        var championModel = models.Where(m => m.Role == ModelRole.Champion).OrderByDescending(m => m.Version).FirstOrDefault();
        (ScoringModel Model, ScoreResult Score)? champion = championModel is null ? null
            : (championModel, ScoringEngine.Score(ScoringEngine.ParseVariables(championModel.VariablesJson), championModel.BaseScore, championModel.CutOff, scoreInputs));

        // Decision
        var gateResult = await gate.EvaluateAsync(ct);
        var understanding = await UnderstandingStateAsync(app.Id, ct);
        var identity = await IdentityStatusAsync(customer.Id, ct);
        var autoLimit = await OptionalDecimalAsync(PolicyAutoApprovalMax, today, ct);
        var maxConcurrent = await OptionalDecimalAsync(PolicyMaxConcurrentLoans, today, ct);
        var maxPrincipal = Math.Min(Math.Min(rules.ShortTermMaxPrincipal, rules.ProductMaxPrincipal), product.MaxAmount);
        var maxTerm = Math.Min(Math.Min(rules.ShortTermMaxTermMonths, rules.ProductMaxTermMonths), product.MaxTermMonths);

        var decisionInput = new DecisionInput(
            GateOpen: gateResult.CanOriginate, GateReason: gateResult.Summary, IsNaturalPerson: customer.IsNaturalPerson,
            AgeYears: SaIdNumber.AgeOn(customer.DateOfBirth, today), CourtOrderDeclared: app.DeclaredCourtOrder == true,
            DebtReviewActive: app.DeclaredDebtReview == true || customer.DebtReviewStatus is DebtReviewStatus.Applied
                or DebtReviewStatus.UnderReview or DebtReviewStatus.Rearranged,
            Identity: identity, AssessmentExists: true, Principal: app.RequestedAmount, TermMonths: app.TermMonths,
            MaxPrincipal: maxPrincipal, MaxTermMonths: maxTerm, Affordability: affordability.Result,
            OverIndebtedness: overIndebtedness.Result, Understanding: understanding, DataComplete: missing.Count == 0,
            DataMessage: string.Join(" ", missing), IncomeInconsistent: app.IncomeInconsistent,
            BureauScore: bureauResult.Score, BureauMinScore: product.BureauMinScore, BureauReferScore: product.BureauReferScore,
            BureauAdverseListing: bureauResult.HasAdverseListing, AutoApprovalMaxAmount: autoLimit,
            ConcurrentLoans: loans.Count(l => l.Status == LoanStatus.Active && l.Id != app.ReplacesLoanId),
            MaxConcurrentLoans: (int?)maxConcurrent, ModelScore: champion?.Score.Score, ModelCutOff: champion?.Model.CutOff);
        var result = DecisionEngine.Decide(decisionInput);

        var decision = new DecisionRecord
        {
            LoanApplication = app,
            DecidedBy = "system",
            Outcome = result.Outcome,
            RuleVersion = result.RuleVersion,
            DominantReasonCode = result.DominantReasonCode,
            DominantReason = result.DominantReason,
            CanOfficerOverride = result.CanOfficerOverride,
            RulesJson = EvidenceJson.Write(result.Rules),
            InputJson = EvidenceJson.Write(decisionInput),
            ModelVersion = champion?.Model.Label,
            ModelScore = champion?.Score.Score
        };
        db.DecisionRecords.Add(decision);

        foreach (var challenger in models.Where(m => m.Role == ModelRole.Challenger))
        {
            var s = ScoringEngine.Score(ScoringEngine.ParseVariables(challenger.VariablesJson), challenger.BaseScore, challenger.CutOff, scoreInputs);
            db.ChallengerRuns.Add(new ChallengerRun
            {
                LoanApplication = app, ScoringModelId = challenger.Id, Score = s.Score, WouldApprove = s.Approved, LiveOutcome = result.Outcome
            });
        }

        app.Status = result.Outcome switch
        {
            DecisionOutcome.Approved => ApplicationStatus.Approved,
            DecisionOutcome.Declined => ApplicationStatus.Declined,
            _ => ApplicationStatus.UnderReview
        };
        app.DecidedAt = result.Outcome == DecisionOutcome.Referred ? null : DateTime.UtcNow;
        app.DecidedBy = result.Outcome == DecisionOutcome.Referred ? null : "system";
        app.DecisionReasonCode = result.DominantReasonCode;
        app.DecisionReason = result.DominantReason;

        db.Audit("LoanApplication.Assessed", app,
            $"Regulation 23A: {affordability.Result}; over-indebtedness: {overIndebtedness.Result}; instalment {instalment:0.00}");
        db.Audit($"LoanApplication.{result.Outcome}", app,
            $"{result.RuleVersion}: {result.DominantReasonCode ?? "all rules passed"}");

        return new AssessmentRun(assessment, decision, result, pricing);
    }

    // The consumer's own repayment record with us (requirement 3.3).
    public static RepaymentHistory BuildHistory(IReadOnlyCollection<Loan> loans, DateOnly today)
    {
        var late = 0;
        var maxDays = 0;
        foreach (var row in loans.SelectMany(l => l.Schedule))
        {
            if (row.Status == InstallmentStatus.Paid && row.LastPaidDate is { } paid && paid > row.DueDate)
            {
                late++;
                maxDays = Math.Max(maxDays, paid.DayNumber - row.DueDate.DayNumber);
            }
            else if (row.Outstanding > 0m && row.DueDate < today)
            {
                late++;
                maxDays = Math.Max(maxDays, today.DayNumber - row.DueDate.DayNumber);
            }
        }
        var prior = loans.Any(l => l.Status is LoanStatus.Defaulted or LoanStatus.WrittenOff);
        return new RepaymentHistory(late, maxDays, prior);
    }

    private async Task<decimal?> OptionalDecimalAsync(string key, DateOnly date, CancellationToken ct) =>
        (await parameters.GetAsync(key, date, ct))?.Value is { } v
        && decimal.TryParse(v, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var d)
            ? d : null;

    private async Task<IdentityStatus> IdentityStatusAsync(int customerId, CancellationToken ct)
    {
        var latest = await db.IdentityVerifications.AsNoTracking().Where(v => v.CustomerId == customerId)
            .OrderByDescending(v => v.VerifiedAt).ThenByDescending(v => v.Id).FirstOrDefaultAsync(ct);
        return latest is null ? IdentityStatus.NotVerified
            : latest.Result == VerificationResult.Passed ? IdentityStatus.Verified : IdentityStatus.Failed;
    }

    private async Task<UnderstandingState> UnderstandingStateAsync(int applicationId, CancellationToken ct)
    {
        var latest = await db.UnderstandingChecks.AsNoTracking().Where(u => u.LoanApplicationId == applicationId)
            .OrderByDescending(u => u.StartedAt).ThenByDescending(u => u.Id).FirstOrDefaultAsync(ct);
        if (latest?.Passed is null) return UnderstandingState.NotYet;
        return latest.Passed == true || latest.StaffCleared == true ? UnderstandingState.Passed : UnderstandingState.Failed;
    }
}
