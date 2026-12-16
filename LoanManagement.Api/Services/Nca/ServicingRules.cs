using System.Text.RegularExpressions;
using LoanManagement.Api.Models;

namespace LoanManagement.Api.Services.Nca;

// ---- 6.4 Statements ----

public static class StatementRules
{
    public const int MaxIntervalMonths = 3;

    // The agreed interval may be lower than monthly only up to three months, and only when the agreement is recorded.
    public static string? ValidateInterval(int months, DateOnly? agreedOn, int maxMonths = MaxIntervalMonths)
    {
        if (months < 1) return "A statement must be sent at least every three months, so the interval must be 1 or more.";
        if (months > maxMonths) return $"Statements cannot be more than {maxMonths} months apart.";
        if (months > 1 && agreedOn is null) return "A longer interval needs the date the consumer agreed to it in writing.";
        return null;
    }

    public static DateOnly NextDue(DateOnly lastPeriodEnd, int intervalMonths) => lastPeriodEnd.AddMonths(intervalMonths);

    // A statement is not needed for a period in which nothing was debited or credited (section 108(3)).
    public static bool Required(int entriesInPeriod, long openingCents) => entriesInPeriod > 0 || openingCents != 0;
}

// ---- 6.8 Changes to the agreement ----

public record ChangeAssessment(bool Allowed, ChangeKind Kind, string? BlockedReason, int NoticeBusinessDays, bool NeedsSignature);

public static class ChangeRules
{
    // Classifies a requested change and blocks what the Act does not allow (sections 104 and 116, Regulation 36).
    public static ChangeAssessment Assess(ChangeSubject subject, decimal? oldValue, decimal? newValue, bool agreedByConsumer, bool variableRate, int noticeDays)
    {
        var increase = newValue is not null && oldValue is not null && newValue > oldValue;
        var favourable = subject switch
        {
            ChangeSubject.InterestRate or ChangeSubject.ServiceFee => newValue is not null && oldValue is not null && newValue < oldValue,
            ChangeSubject.ExtendTerm or ChangeSubject.ReduceInstalment => true,
            _ => false
        };

        if (favourable) return new(true, ChangeKind.ConsumerFavourable, null, 0, false);
        if (agreedByConsumer) return new(true, ChangeKind.Agreed, null, 0, true);

        if (subject == ChangeSubject.InterestRate && increase && !variableRate)
            return new(false, ChangeKind.Unilateral, "A fixed interest rate cannot be increased without the consumer's agreement.", 0, false);
        if (subject is ChangeSubject.ServiceFee && increase)
            return new(false, ChangeKind.Unilateral, "Fees cannot be increased without the consumer's agreement.", 0, false);
        if (subject == ChangeSubject.FeeMethod)
            return new(false, ChangeKind.Unilateral, "The way fees are calculated cannot be changed without the consumer's agreement.", 0, false);
        if (subject == ChangeSubject.ShortenTerm)
            return new(false, ChangeKind.Unilateral, "The repayment period cannot be shortened without the consumer's agreement.", 0, false);
        if (subject == ChangeSubject.Other)
            return new(false, ChangeKind.Unilateral, "This change needs the consumer's agreement.", 0, false);

        // A permitted unilateral change: a validly variable rate, with written notice first.
        return new(true, ChangeKind.Unilateral, null, noticeDays, false);
    }

    // The earliest day a permitted unilateral change can apply: the notice is counted from delivery.
    public static DateOnly EarliestEffective(DateOnly delivered, int noticeDays, BusinessDayCalendar calendar) =>
        calendar.AddBusinessDays(delivered, noticeDays);

    // A variable rate change needs its notice no later than 30 business days after the change takes effect.
    public static DateOnly VariableNoticeDeadline(DateOnly effective, BusinessDayCalendar calendar) => calendar.AddBusinessDays(effective, 30);
}

// ---- 7.1 Default aging ----

public static class DefaultAging
{
    public static string Bucket(int calendarDays) => calendarDays switch
    {
        <= 0 => "Current",
        <= 30 => "1-30",
        <= 60 => "31-60",
        <= 90 => "61-90",
        <= 120 => "91-120",
        _ => "120+"
    };

    public static readonly string[] Buckets = ["Current", "1-30", "31-60", "61-90", "91-120", "120+"];
}

// ---- 7.2 Enforcement eligibility and reinstatement ----

public record EligibilityInput(
    DateOnly Today,
    DateOnly? DefaultStart,
    Section129Delivery Preference,
    bool NoticeExists,
    Section129Delivery NoticeMethod,
    DateOnly? NoticeDeliveredOn,
    bool ProofComplete,
    NoticeResponse Response,
    bool PlanKept,
    bool ArrearsCleared,
    bool OpenDispute,
    bool DebtReviewActive,
    bool AdrOrTribunalPending,
    bool Prescribed,
    int MinBusinessDaysInDefault = 20,
    int MinBusinessDaysAfterNotice = 10);

public record EligibilityResult(bool Eligible, IReadOnlyList<string> Reasons, int BusinessDaysInDefault, int? BusinessDaysSinceNotice);

public static class EnforcementEligibility
{
    public static EligibilityResult Evaluate(EligibilityInput i, BusinessDayCalendar calendar)
    {
        var reasons = new List<string>();
        var inDefault = i.DefaultStart is null ? 0 : calendar.CountBusinessDays(i.DefaultStart.Value, i.Today);
        int? sinceNotice = i.NoticeDeliveredOn is null ? null : calendar.CountBusinessDays(i.NoticeDeliveredOn.Value, i.Today);

        if (i.DefaultStart is null) reasons.Add("The consumer is not in default.");
        else if (inDefault < i.MinBusinessDaysInDefault)
            reasons.Add($"In default for {inDefault} business days; at least {i.MinBusinessDaysInDefault} are needed.");

        if (i.Preference == Section129Delivery.NotSet)
            reasons.Add("The consumer has not stated in writing how a section 129 notice must be delivered.");
        if (!i.NoticeExists) reasons.Add("No default notice has been created.");
        else if (i.NoticeMethod != i.Preference && i.Preference != Section129Delivery.NotSet)
            reasons.Add("The notice was not sent the way the consumer chose.");

        if (i.NoticeExists && (!i.ProofComplete || i.NoticeDeliveredOn is null))
            reasons.Add("There is no proof of delivery that meets section 129(7).");
        else if (sinceNotice is { } s && s < i.MinBusinessDaysAfterNotice)
            reasons.Add($"Only {s} business days have passed since delivery; at least {i.MinBusinessDaysAfterNotice} are needed.");

        if (i.Response == NoticeResponse.AcceptedPlan && i.PlanKept) reasons.Add("The consumer agreed a plan and is keeping to it.");
        if (i.ArrearsCleared) reasons.Add("The payments have been brought up to date.");
        if (i.OpenDispute) reasons.Add("The arrears arise from a disputed entry that is not closed.");
        if (i.DebtReviewActive) reasons.Add("A debt review is in progress.");
        if (i.AdrOrTribunalPending) reasons.Add("An ombud, alternative dispute resolution or Tribunal matter is pending.");
        if (i.Prescribed) reasons.Add("The debt has prescribed.");

        return new EligibilityResult(reasons.Count == 0, reasons, inDefault, sinceNotice);
    }

    // What the consumer pays to reinstate before the agreement is cancelled: everything overdue plus the permitted costs.
    public static decimal Reinstatement(decimal overdue, decimal permittedDefaultCharges, decimal enforcementCosts) =>
        Math.Round(overdue + permittedDefaultCharges + enforcementCosts, 2);
}

// ---- 7.6 Loan states ----

public record TransitionContext(
    bool EligibleForEnforcement, bool DebtReviewHold, bool CourtSuspension, bool HasDefaultNotice, bool ArrearsCleared,
    bool BalanceZero, bool ComplianceApproved, bool Disputed);

public record TransitionResult(bool Allowed, string? Reason, string[] Roles);

public static class LoanStateMachine
{
    private static readonly string[] Everyone = [Roles.Administrator, Roles.CollectionsAgent, Roles.CreditOfficer, Roles.Finance, Roles.ComplianceOfficer];
    private static readonly string[] Collections = [Roles.Administrator, Roles.CollectionsAgent];
    private static readonly string[] Legal = [Roles.Administrator, Roles.ComplianceOfficer];

    private static readonly Dictionary<(LoanStatus From, LoanStatus To), string[]> Allowed = new()
    {
        [(LoanStatus.Active, LoanStatus.InArrears)] = Everyone,
        [(LoanStatus.InArrears, LoanStatus.Active)] = Everyone,
        [(LoanStatus.Defaulted, LoanStatus.InArrears)] = Everyone,
        [(LoanStatus.Active, LoanStatus.Defaulted)] = Collections,
        [(LoanStatus.Defaulted, LoanStatus.Active)] = Collections,
        [(LoanStatus.InArrears, LoanStatus.DefaultNoticeSent)] = Collections,
        [(LoanStatus.Defaulted, LoanStatus.DefaultNoticeSent)] = Collections,
        [(LoanStatus.DefaultNoticeSent, LoanStatus.InArrears)] = Collections,
        [(LoanStatus.DefaultNoticeSent, LoanStatus.Active)] = Everyone,
        [(LoanStatus.DefaultNoticeSent, LoanStatus.InEnforcement)] = Collections,
        [(LoanStatus.InEnforcement, LoanStatus.InArrears)] = Collections,
        [(LoanStatus.InEnforcement, LoanStatus.WrittenOff)] = Legal,
        [(LoanStatus.InEnforcement, LoanStatus.Terminated)] = Legal,
        [(LoanStatus.Defaulted, LoanStatus.WrittenOff)] = Legal,
        [(LoanStatus.InArrears, LoanStatus.WrittenOff)] = Legal,
        [(LoanStatus.UnderDebtReview, LoanStatus.Restructured)] = Legal,
        [(LoanStatus.UnderDebtReview, LoanStatus.InArrears)] = Legal,
        [(LoanStatus.UnderDebtReview, LoanStatus.Active)] = Legal,
        [(LoanStatus.Restructured, LoanStatus.Active)] = Legal,
        [(LoanStatus.Restructured, LoanStatus.InArrears)] = Legal,
        [(LoanStatus.SuspendedByCourt, LoanStatus.Active)] = Legal,
        [(LoanStatus.SuspendedByCourt, LoanStatus.InArrears)] = Legal,
        [(LoanStatus.WrittenOff, LoanStatus.Closed)] = Legal,
        [(LoanStatus.Terminated, LoanStatus.Closed)] = Legal,
        [(LoanStatus.Settled, LoanStatus.Closed)] = Everyone
    };

    // States entered by a debt review notice or a court order from almost anywhere open.
    private static readonly LoanStatus[] Open =
        [LoanStatus.Active, LoanStatus.Defaulted, LoanStatus.InArrears, LoanStatus.DefaultNoticeSent, LoanStatus.Restructured, LoanStatus.InEnforcement];

    public static TransitionResult Check(LoanStatus from, LoanStatus to, TransitionContext c)
    {
        if (from == to) return new(false, "The loan is already in that state.", []);

        string[]? roles = null;
        if (to == LoanStatus.UnderDebtReview && Open.Contains(from)) roles = Legal;
        else if (to == LoanStatus.SuspendedByCourt && (Open.Contains(from) || from == LoanStatus.UnderDebtReview)) roles = Legal;
        else if (Allowed.TryGetValue((from, to), out var r)) roles = r;
        if (roles is null) return new(false, $"A loan cannot move from {from} to {to}.", []);

        if (to == LoanStatus.InEnforcement && !c.EligibleForEnforcement)
            return new(false, "Moving to enforcement needs an eligible result from the enforcement eligibility check.", roles);
        if (to == LoanStatus.DefaultNoticeSent && !c.HasDefaultNotice)
            return new(false, "A default notice must be created first.", roles);
        if (to == LoanStatus.Active && from is LoanStatus.InArrears or LoanStatus.DefaultNoticeSent or LoanStatus.Defaulted && !c.ArrearsCleared)
            return new(false, "The arrears must be cleared first.", roles);
        if (to is LoanStatus.InEnforcement or LoanStatus.DefaultNoticeSent && (c.DebtReviewHold || c.CourtSuspension))
            return new(false, "A debt review or court suspension is in force.", roles);
        if (to is LoanStatus.Terminated or LoanStatus.WrittenOff && !c.ComplianceApproved)
            return new(false, "This needs the compliance officer's approval.", roles);
        if (to == LoanStatus.Closed && !c.BalanceZero && from != LoanStatus.WrittenOff && from != LoanStatus.Terminated)
            return new(false, "A loan can only be closed when nothing is owed.", roles);
        return new(true, null, roles);
    }

    // After the loan ends the consumer is still served: statements, settlement figures, balance requests and disputes.
    public static bool StillServesConsumer(LoanStatus status) =>
        status is LoanStatus.Terminated or LoanStatus.WrittenOff or LoanStatus.Closed or LoanStatus.Settled;
}

// ---- 7.7 Prescription ----

public static class Prescription
{
    // The period runs from the date the debt became due and restarts at each interrupting event.
    public static DateOnly Date(DateOnly debtDue, IEnumerable<DateOnly> interruptions, int years)
    {
        var start = interruptions.Where(d => d >= debtDue).DefaultIfEmpty(debtDue).Max();
        return start.AddYears(years);
    }

    public static bool HasPrescribed(DateOnly prescriptionDate, DateOnly today) => today >= prescriptionDate;

    public static string Status(DateOnly prescriptionDate, DateOnly today, int warnDays = 180) =>
        HasPrescribed(prescriptionDate, today) ? "Prescribed"
        : prescriptionDate.DayNumber - today.DayNumber <= warnDays ? "Approaching" : "Running";
}

// ---- 6.3 Debit orders ----

public record CollectionCheck(bool Allowed, string? Reason);

public static class DebitOrderRules
{
    public static CollectionCheck Check(
        PaymentAuthorisation auth, int loanId, decimal amount, DateOnly date, string accountToken, decimal amountDueOnDate,
        bool loanOnHold, string? holdReason)
    {
        if (auth.Status != AuthorisationStatus.Active) return new(false, "The authorisation has been cancelled or stopped.");
        if (auth.LoanId != loanId) return new(false, "The authorisation does not cover this loan.");
        if (auth.Form27SentAt is null) return new(false, "The Form 27 notice has not been sent before the first charge.");
        if (auth.ReducedToWritingOn is null) return new(false, "The authorisation has not yet been reduced to writing.");
        if (!string.Equals(auth.AccountToken, accountToken, StringComparison.Ordinal)) return new(false, "This is not the account the consumer named.");
        if (amount <= 0m) return new(false, "The amount must be more than zero.");
        if (amount > auth.MaxAmount) return new(false, $"The amount is above the authorised maximum of {auth.MaxAmount:0.00}.");
        if (auth.FormulaIsAmountDue && amount > amountDueOnDate)
            return new(false, $"The amount is more than the {amountDueOnDate:0.00} due on that date.");
        if (!DateAllowed(auth.PermittedDays, date)) return new(false, "The date is not one the consumer authorised.");
        if (loanOnHold) return new(false, holdReason ?? "The loan is on hold.");
        return new(true, null);
    }

    // PermittedDays is a comma list of days of the month, for example "25,26,27", or "due" for on or after the due date.
    public static bool DateAllowed(string permitted, DateOnly date)
    {
        if (string.IsNullOrWhiteSpace(permitted) || permitted.Trim().Equals("due", StringComparison.OrdinalIgnoreCase)) return true;
        return permitted.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(p => int.TryParse(p, out var d) ? d : -1).Contains(date.Day);
    }
}

// ---- 7.4 Collection safeguards ----

public static partial class CollectionSafeguards
{
    [GeneratedRegex(@"(?<![\d])(?:\d[ -]?){13,19}(?![\d])")]
    private static partial Regex LongNumber();

    [GeneratedRegex(@"\b(pin|password|passcode|cvv|cvc|otp)\b\s*(is|:|=)?\s*\S{3,}", RegexOptions.IgnoreCase)]
    private static partial Regex Secret();

    [GeneratedRegex(@"\b(holding|hold|kept|keep|took|taken|have)\b.{0,30}\b(id (book|card|document)|bank card|identity document)\b", RegexOptions.IgnoreCase)]
    private static partial Regex HoldingItems();

    // Returns a reason when a note looks like it holds a card number, a PIN or a password, or records holding an ID or card.
    public static string? Scan(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        foreach (System.Text.RegularExpressions.Match m in LongNumber().Matches(text))
        {
            var digits = new string(m.Value.Where(char.IsDigit).ToArray());
            if (digits.Length is >= 13 and <= 19 && Luhn(digits)) return "The note looks like it holds a card number. Card numbers cannot be stored.";
        }
        if (Secret().IsMatch(text)) return "The note looks like it holds a PIN or password. These cannot be stored.";
        if (HoldingItems().IsMatch(text)) return "A note cannot record that the company holds an identity document or bank card.";
        return null;
    }

    private static bool Luhn(string digits)
    {
        var sum = 0;
        var alt = false;
        for (var i = digits.Length - 1; i >= 0; i--)
        {
            var n = digits[i] - '0';
            if (alt) { n *= 2; if (n > 9) n -= 9; }
            sum += n;
            alt = !alt;
        }
        return sum % 10 == 0;
    }
}

// ---- 9.1 Retention ----

public static class RetentionRules
{
    // The period runs from the earliest of creation, signature or receipt, and is never shorter than the legal floor.
    public static DateOnly EndsOn(IEnumerable<DateOnly?> dates, int years, int floorYears)
    {
        var start = dates.Where(d => d is not null).Select(d => d!.Value).DefaultIfEmpty(DateOnly.FromDateTime(DateTime.UtcNow)).Min();
        return start.AddYears(Math.Max(years, floorYears));
    }
}

// ---- 7.5 Legal orders ----

public static class LegalOrderRules
{
    // An agreement declared unlawful is void: every amount paid is refunded with interest at the agreement rate from the
    // date of each payment to the refund date (simple interest, monthly rate x months as a fraction of days).
    public static decimal Refund(IEnumerable<(DateOnly Date, decimal Amount)> payments, decimal monthlyRatePercent, DateOnly refundDate)
    {
        decimal total = 0m;
        foreach (var (date, amount) in payments)
        {
            var days = Math.Max(0, refundDate.DayNumber - date.DayNumber);
            var interest = amount * (monthlyRatePercent / 100m) * 12m * days / 365m;
            total += amount + interest;
        }
        return Math.Round(total, 2, MidpointRounding.AwayFromZero);
    }
}
