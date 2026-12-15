using LoanManagement.Api.Models;

namespace LoanManagement.Api.Services.Nca;

public record ReasonText(string Code, string Dominance, IReadOnlyDictionary<string, string> Text, bool UsesBureau);

// Requirement 3.7: every adverse outcome maps to one dominant reason with plain language text in each language.
// Only English is loaded; add a language by adding its text here and an approved template for it.
public static class ReasonCatalogue
{
    private static ReasonText R(string code, string en, bool bureau = false) =>
        new(code, code, new Dictionary<string, string> { ["en"] = en }, bureau);

    public static readonly IReadOnlyList<ReasonText> All =
    [
        R("LENDING_BLOCKED", "We are not able to give new loans at the moment."),
        R("NOT_NATURAL_PERSON", "We only give loans to individuals."),
        R("UNDER_AGE", "We are not able to offer credit to this applicant."),
        R("DEBT_REVIEW_ACTIVE", "You are under debt review or have applied for it, so we may not give you a new loan until that ends."),
        R("COURT_ORDER_DECLARED", "Your answer about a court order means a staff member must look at your application first."),
        R("IDENTITY_FAILED", "We could not confirm your identity."),
        R("IDENTITY_NOT_VERIFIED", "We could not yet confirm your identity."),
        R("NO_ASSESSMENT", "We have not completed the check on whether you can afford the loan."),
        R("PRINCIPAL_ABOVE_LIMIT", "The amount you asked for is more than the most we lend."),
        R("TERM_ABOVE_LIMIT", "The repayment period you asked for is longer than the longest we offer."),
        R("AFFORDABILITY_FAIL", "After your income, necessary expenses and other debts, the loan payments would not be affordable for you."),
        R("AFFORDABILITY_REFER", "We could not be sure that the loan payments would be affordable for you."),
        R("OVER_INDEBTED", "Adding this loan would leave you unable to meet all of your debt payments on time."),
        R("INSUFFICIENT_DEBT_INFORMATION", "We did not have enough information about your other debts to be sure the loan is safe for you."),
        R("UNDERSTANDING_FAILED", "We were not sure that you understood the costs and risks of the loan."),
        R("UNDERSTANDING_NOT_CLEARED", "After speaking to you we were not satisfied that you understood the costs and risks of the loan."),
        R("DATA_INCOMPLETE", "We did not receive all the information and documents we need."),
        R("INCOME_INCONSISTENT", "The income you gave us does not match your documents."),
        R("NO_BUREAU_SCORE", "We could not obtain a credit report for you.", true),
        R("SCORE_BELOW_MINIMUM", "Your credit record did not meet our lending requirements.", true),
        R("SCORE_BORDERLINE", "Your credit record was close to our lending requirements, so it needed more review.", true),
        R("ADVERSE_LISTING", "Your credit record shows an adverse listing.", true),
        R("SCORE_MODEL_BELOW_CUTOFF", "Our assessment of your application did not meet our lending requirements."),
        R("ABOVE_AUTO_APPROVAL_LIMIT", "The amount needed a closer review by a credit officer."),
        R("TOO_MANY_LOANS", "You already have the most loans with us that we allow."),
        R("MANUAL_DECLINE", "A credit officer reviewed your application and decided not to offer the loan.")
    ];

    private static readonly Dictionary<string, ReasonText> ByCode = All.ToDictionary(r => r.Code);

    public static ReasonText? Find(string? code) => code is not null && ByCode.TryGetValue(code, out var r) ? r : null;

    public static string Plain(string? code, string language) =>
        Find(code) is { } r ? (r.Text.TryGetValue(language, out var t) ? t : r.Text["en"]) : "We could not offer you the loan.";

    // The explicit priority rule: a legal hard stop outranks everything, then a decline outranks a referral, and
    // within each the earliest stage wins. The decision engine already returns the winner as DominantReasonCode.
    public const string PriorityRule = "Legal hard stops first, then declines before referrals, then the earliest stage.";
}

public record SettlementResult(decimal Value, decimal Principal, decimal InterestAndFeesDue, decimal UnearnedWaived);

// Settlement value of a loan that is being replaced (requirement 3.8). Principal still owed, plus interest and fees on
// instalments already due. Interest and fees on instalments not yet due are unearned and are not charged.
public static class SettlementCalculator
{
    public static SettlementResult Calculate(IEnumerable<RepaymentSchedule> schedule, DateOnly today)
    {
        decimal principal = 0m, due = 0m, waived = 0m;
        foreach (var s in schedule)
        {
            principal += s.PrincipalDue - s.PrincipalPaid;
            if (s.DueDate <= today) due += (s.InterestDue - s.InterestPaid) + (s.FeesDue - s.FeesPaid);
            else waived += (s.InterestDue - s.InterestPaid) + (s.FeesDue - s.FeesPaid);
        }
        return new(Math.Round(principal + due, 2), Math.Round(principal, 2), Math.Round(due, 2), Math.Round(waived, 2));
    }

    // Removes the unearned interest and fees so the settlement payment can clear the loan.
    public static void WaiveUnearned(IEnumerable<RepaymentSchedule> schedule, DateOnly today)
    {
        foreach (var s in schedule.Where(s => s.DueDate > today))
        {
            s.InterestDue = s.InterestPaid;
            s.FeesDue = s.FeesPaid;
        }
    }
}
