namespace LoanManagement.Api.Services.Nca;

public enum DecisionOutcome
{
    Approved = 1,
    Declined = 2,
    Referred = 3
}

public enum RuleResult
{
    Pass = 1,
    Refer = 2,
    Decline = 3
}

public enum IdentityStatus
{
    NotVerified = 1,
    Verified = 2,
    Failed = 3
}

public enum UnderstandingState
{
    NotYet = 1,
    Passed = 2,
    Failed = 3
}

public record DecisionInput(
    // Stage 1: hard legal stops
    bool GateOpen,
    string GateReason,
    bool IsNaturalPerson,
    int AgeYears,
    bool CourtOrderDeclared,
    bool DebtReviewActive,
    IdentityStatus Identity,
    bool AssessmentExists,
    decimal Principal,
    int TermMonths,
    decimal MaxPrincipal,
    int MaxTermMonths,
    // Stage 2: Regulation 23A, over-indebtedness, understanding, business viability, data completeness
    AffordabilityResult? Affordability,
    TestResult? OverIndebtedness,
    UnderstandingState Understanding,
    bool DataComplete,
    string DataMessage,
    bool IncomeInconsistent,
    // Stage 3: score and policy
    int? BureauScore,
    int BureauMinScore,
    int BureauReferScore,
    bool BureauAdverseListing,
    decimal? AutoApprovalMaxAmount,
    int ConcurrentLoans,
    int? MaxConcurrentLoans,
    // The champion scorecard's result. Both stay null until an approved champion model exists.
    decimal? ModelScore = null,
    decimal? ModelCutOff = null);

public record RuleOutcome(string Rule, int Stage, RuleResult Result, string ReasonCode, string Message, bool HardStop);

public record DecisionResult(
    DecisionOutcome Outcome,
    string RuleVersion,
    string? DominantReasonCode,
    string? DominantReason,
    bool CanOfficerOverride,
    IReadOnlyList<RuleOutcome> Rules);

// Requirement 3.6: an ordered rule pipeline. Every rule is evaluated and reported, so the explain view shows
// the full picture. The result is a pure function of the input, so a decision can always be replayed.
public static class DecisionEngine
{
    public const string RuleVersion = "DE-1.0";
    private const string Ok = "OK";

    public static DecisionResult Decide(DecisionInput i)
    {
        var rules = new List<RuleOutcome>();

        void Add(string rule, int stage, RuleResult result, string code, string message, bool hardStop = false) =>
            rules.Add(new RuleOutcome(rule, stage, result, result == RuleResult.Pass ? Ok : code, result == RuleResult.Pass ? "Passed." : message, hardStop));

        // Stage 1: legal hard stops. No user can override these.
        Add("Registration gate", 1, i.GateOpen ? RuleResult.Pass : RuleResult.Decline, "LENDING_BLOCKED", i.GateReason, true);
        Add("Natural person", 1, i.IsNaturalPerson ? RuleResult.Pass : RuleResult.Decline, "NOT_NATURAL_PERSON",
            "Only natural persons can apply.", true);
        Add("Legal capacity (age)", 1, i.AgeYears >= 18 ? RuleResult.Pass : RuleResult.Decline, "UNDER_AGE",
            "We are unable to offer credit to this applicant.", true);
        Add("Court order declaration", 1, i.CourtOrderDeclared ? RuleResult.Refer : RuleResult.Pass, "COURT_ORDER_DECLARED",
            "The applicant declared a court order affecting their capacity to contract.", true);
        Add("Debt review status", 1, i.DebtReviewActive ? RuleResult.Decline : RuleResult.Pass, "DEBT_REVIEW_ACTIVE",
            "The applicant is under debt review or has applied for it.", true);
        Add("Identity verification", 1,
            i.Identity switch { IdentityStatus.Verified => RuleResult.Pass, IdentityStatus.Failed => RuleResult.Decline, _ => RuleResult.Refer },
            i.Identity == IdentityStatus.Failed ? "IDENTITY_FAILED" : "IDENTITY_NOT_VERIFIED",
            i.Identity == IdentityStatus.Failed ? "Identity verification failed." : "Identity has not been verified yet.", true);
        Add("Affordability assessment exists", 1, i.AssessmentExists ? RuleResult.Pass : RuleResult.Refer, "NO_ASSESSMENT",
            "A completed affordability assessment is required.", true);
        Add("Principal limit", 1, i.Principal <= i.MaxPrincipal ? RuleResult.Pass : RuleResult.Decline, "PRINCIPAL_ABOVE_LIMIT",
            $"The principal is above {i.MaxPrincipal:0.00}.", true);
        Add("Term limit", 1, i.TermMonths <= i.MaxTermMonths ? RuleResult.Pass : RuleResult.Decline, "TERM_ABOVE_LIMIT",
            $"The term is above {i.MaxTermMonths} months.", true);

        // Stage 2: Regulation 23A and related rules.
        Add("Affordability (Regulation 23A)", 2,
            i.Affordability switch { AffordabilityResult.Pass => RuleResult.Pass, AffordabilityResult.Fail => RuleResult.Decline, _ => RuleResult.Refer },
            i.Affordability == AffordabilityResult.Fail ? "AFFORDABILITY_FAIL" : "AFFORDABILITY_REFER",
            i.Affordability == AffordabilityResult.Fail ? "The loan is not affordable." : "The affordability assessment needs a credit officer.",
            i.Affordability == AffordabilityResult.Fail);
        Add("Over-indebtedness", 2,
            i.OverIndebtedness switch { TestResult.Pass => RuleResult.Pass, TestResult.Fail => RuleResult.Decline, _ => RuleResult.Refer },
            i.OverIndebtedness == TestResult.Fail ? "OVER_INDEBTED" : "INSUFFICIENT_DEBT_INFORMATION",
            i.OverIndebtedness == TestResult.Fail ? "The consumer would be over-indebted." : "There is not enough information about existing debt.",
            i.OverIndebtedness == TestResult.Fail);
        Add("Understanding of the loan", 2, i.Understanding == UnderstandingState.Failed ? RuleResult.Refer : RuleResult.Pass,
            "UNDERSTANDING_FAILED", "The applicant did not show that they understand the loan.");
        Add("Data completeness", 2, i.DataComplete ? RuleResult.Pass : RuleResult.Refer, "DATA_INCOMPLETE", i.DataMessage);
        Add("Declared and documented income agree", 2, i.IncomeInconsistent ? RuleResult.Refer : RuleResult.Pass,
            "INCOME_INCONSISTENT", "Declared income and documented income differ by more than the tolerance.");

        // Stage 3: score and company policy.
        var bureauRule = (i.BureauScore, i.BureauAdverseListing) switch
        {
            (null, _) => (RuleResult.Refer, "NO_BUREAU_SCORE", "No credit bureau score is available."),
            (var s, _) when s < i.BureauMinScore => (RuleResult.Decline, "SCORE_BELOW_MINIMUM", $"The credit score {s} is below {i.BureauMinScore}."),
            (var s, var adverse) when s < i.BureauReferScore || adverse =>
                (RuleResult.Refer, adverse ? "ADVERSE_LISTING" : "SCORE_BORDERLINE", adverse ? "The bureau shows an adverse listing." : $"The credit score {s} is borderline."),
            _ => (RuleResult.Pass, Ok, "")
        };
        Add("Credit score", 3, bureauRule.Item1, bureauRule.Item2, bureauRule.Item3);

        // The scorecard only adds a rule once an approved champion model exists. It can refer an application, never approve one.
        if (i.ModelScore is { } modelScore && i.ModelCutOff is { } cutOff)
            Add("Scorecard", 3, modelScore >= cutOff ? RuleResult.Pass : RuleResult.Refer, "SCORE_MODEL_BELOW_CUTOFF",
                $"The scorecard result of {modelScore:0.##} is below the cut-off of {cutOff:0.##}.");

        var autoLimit = i.AutoApprovalMaxAmount ?? 0m;
        Add("Auto approval limit", 3, i.Principal <= autoLimit ? RuleResult.Pass : RuleResult.Refer, "ABOVE_AUTO_APPROVAL_LIMIT",
            i.AutoApprovalMaxAmount is null ? "No auto approval limit is set, so every application is reviewed." : $"The amount is above the auto approval limit of {autoLimit:0.00}.");
        Add("Concurrent loans", 3,
            i.MaxConcurrentLoans is null || i.ConcurrentLoans < i.MaxConcurrentLoans ? RuleResult.Pass : RuleResult.Refer,
            "TOO_MANY_LOANS", $"The consumer already has {i.ConcurrentLoans} active loans.");

        var failed = rules.Where(r => r.Result != RuleResult.Pass).ToList();
        var declined = failed.Where(r => r.Result == RuleResult.Decline).ToList();
        var outcome = declined.Count > 0 ? DecisionOutcome.Declined : failed.Count > 0 ? DecisionOutcome.Referred : DecisionOutcome.Approved;

        // Decline reasons outrank referral reasons; within each, the earliest stage wins.
        var dominant = declined.Count > 0 ? declined[0] : failed.FirstOrDefault();
        var canOverride = !failed.Any(r => r.HardStop);

        return new DecisionResult(outcome, RuleVersion, dominant?.ReasonCode, dominant?.Message, canOverride, rules);
    }
}
