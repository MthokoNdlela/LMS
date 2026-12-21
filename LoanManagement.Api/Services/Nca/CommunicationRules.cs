using System.Text.RegularExpressions;
using LoanManagement.Api.Models;

namespace LoanManagement.Api.Services.Nca;

// ---- 10.11 What goes to the inbox, how often a consumer may be contacted, and what a message may say ----

public static class InboxClassifier
{
    // Notices the law requires to be delivered in a particular way. The inbox copy is never the delivery.
    private static readonly HashSet<string> LegalNotices = ["Form27", "ChangeNotice", "DefaultNoticeCopy", "LegalNotice"];

    public const string DefaultNoticeCopy = "DefaultNoticeCopy";

    public static InboxKind KindFor(string? documentType) => documentType switch
    {
        "Statement" or "BalanceStatement" => InboxKind.Statement,
        "SettlementQuote" or "PaidUpLetter" or "PaymentNotice" => InboxKind.Receipt,
        "Form27" or "ChangeNotice" or "DefaultNoticeCopy" or "LegalNotice" => InboxKind.Notice,
        "RequestConfirmation" => InboxKind.Confirmation,
        "PayoutConfirmation" => InboxKind.Alert,
        "Reminder" => InboxKind.Reminder,
        "ArrearsMessage" => InboxKind.ArrearsMessage,
        _ => InboxKind.Document
    };

    public static bool IsLegalNotice(string? documentType) => documentType is not null && LegalNotices.Contains(documentType);

    // A section 129 notice is delivered by registered mail or to an adult at the place the consumer named. An email or
    // an inbox copy is a courtesy only.
    public static bool IsCourtesyCopy(string? documentType) => documentType == DefaultNoticeCopy;

    public const string CourtesyNote =
        "This is a courtesy copy. Your notice is delivered by registered mail or by hand to an adult at the place you named, as the law requires. This copy does not replace it.";

    // What the discretionary contacts count for the weekly limit.
    public static bool CountsAsContact(InboxKind kind) => kind is InboxKind.Reminder or InboxKind.ArrearsMessage or InboxKind.Marketing;

    private static readonly Regex OneTimeCode = new(
        @"\b(?:your|security|verification|one[- ]time|recovery)\s+(?:code|pin|otp)\b[^\d]{0,25}\d{4,8}", RegexOptions.IgnoreCase | RegexOptions.Compiled, TimeSpan.FromSeconds(1));

    // One-time codes are never kept in the inbox.
    public static bool ContainsOneTimeCode(string? subject, string? body) =>
        (subject is not null && OneTimeCode.IsMatch(subject)) || (body is not null && OneTimeCode.IsMatch(body));
}

public static class ContactLimit
{
    // The number of reminder, arrears and marketing contacts in the seven days ending on the date (the date included).
    public static int Count(IEnumerable<InboxMessage> messages, DateOnly asOf) =>
        messages.Count(m => m.Status != InboxStatus.Failed && InboxClassifier.CountsAsContact(m.Kind)
            && DateOnly.FromDateTime(m.CreatedAt) >= asOf.AddDays(-6) && DateOnly.FromDateTime(m.CreatedAt) <= asOf);

    public static bool Reached(int contacts, int maxPerWeek) => maxPerWeek > 0 && contacts >= maxPerWeek;
}

public enum PlannedKind
{
    Reminder = 1,
    Arrears = 2
}

public record PlannedMessage(PlannedKind Kind, int RowId, int InstalmentNumber, DateOnly DueDate, decimal Amount, int DaysOverdue, string Key);

public static class ReminderPlanner
{
    // A reminder for each unpaid instalment due within the next N days, and one arrears message once the oldest unpaid
    // instalment is more than N days overdue, repeated about once a month while the arrears last.
    public static IReadOnlyList<PlannedMessage> Plan(IEnumerable<RepaymentSchedule> schedule, DateOnly asOf, int daysBefore, int arrearsAfterDays)
    {
        var rows = schedule.Where(r => r.Outstanding > 0m).OrderBy(r => r.DueDate).ToList();
        var planned = new List<PlannedMessage>();

        foreach (var r in rows.Where(r => r.DueDate >= asOf && r.DueDate <= asOf.AddDays(Math.Max(0, daysBefore))))
            planned.Add(new(PlannedKind.Reminder, r.Id, r.InstallmentNumber, r.DueDate, r.Outstanding, 0, $"reminder:{r.Id}"));

        var overdue = rows.Where(r => r.DueDate < asOf).ToList();
        if (overdue.Count > 0)
        {
            var oldest = overdue[0];
            var days = asOf.DayNumber - oldest.DueDate.DayNumber;
            if (days >= Math.Max(1, arrearsAfterDays))
                planned.Add(new(PlannedKind.Arrears, oldest.Id, oldest.InstallmentNumber, oldest.DueDate, overdue.Sum(r => r.Outstanding), days, $"arrears:{oldest.Id}:{days / 30}"));
        }
        return planned;
    }

    // Why a loan gets no reminder or arrears message. During a debt review or a court suspension the consumer is not
    // chased at all; the consumer can still pay and see the account on the website.
    public static string? Suppression(LoanStatus status, bool debtReviewDeclared, bool courtSuspension, bool openDispute, PlannedKind kind)
    {
        if (LoanStates.IsClosed(status)) return "The loan is closed.";
        if (status == LoanStatus.UnderDebtReview || debtReviewDeclared) return "The consumer is under debt review, so no reminders are sent.";
        if (status == LoanStatus.SuspendedByCourt || courtSuspension) return "A court has suspended the agreement, so no reminders are sent.";
        if (status == LoanStatus.InEnforcement) return "The loan is in enforcement, which follows the legal process.";
        if (kind == PlannedKind.Arrears && openDispute) return "An entry on the account is disputed, so no arrears message is sent.";
        return null;
    }
}

public static class MessageSafeguards
{
    private record Rule(string Reason, Regex Pattern);

    private static Rule R(string reason, string pattern) =>
        new(reason, new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled, TimeSpan.FromSeconds(1)));

    private static readonly Rule[] Threats =
    [
        R("It threatens arrest or a criminal case, which the law does not allow for a debt.", @"\b(arrest\w*|jail\w*|prison|imprison\w*|criminal\w*|police|warrant)\b"),
        R("It threatens to take or sell the consumer's goods or money.", @"\b(seiz\w+|repossess\w*|sheriff|garnish\w*|auction\w*)\b|attach(ing|ment of)?\s+(of\s+)?your\b|sell\s+your\b|take\s+your\s+(car|house|home|furniture|goods|salary)"),
        R("It threatens legal action, which a reminder must not do.", @"\b(legal action|legal steps|summons|lawyers?|attorneys?|court|judgment|debt collectors?|hand(ed)? (it )?over)\b"),
        R("It threatens to blacklist or damage the consumer's credit record.", @"\b(blacklist\w*|black-list\w*|ruin\w* your credit|credit bureau|bureau)\b"),
        R("It threatens to tell the consumer's employer, family or neighbours.", @"\b(your employer|your boss|your family|your neighbou?rs?|your friends|your colleagues)\b"),
        R("It uses pressure the law does not allow, such as a final warning.", @"\b(final (warning|demand|notice)|last warning|or else|pay (today|now|immediately) or)\b")
    ];

    // The reasons a message may not be sent. An empty list means nothing was found.
    public static IReadOnlyList<string> Scan(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return ["The message is empty."];
        var reasons = Threats.Where(t => t.Pattern.IsMatch(text)).Select(t => t.Reason).ToList();
        if (CollectionSafeguards.Scan(text) is { } secret) reasons.Add(secret);
        reasons.AddRange(ProhibitedClauses.Scan(text).Select(h => $"It contains wording that may be unlawful: {h.Description}."));
        return reasons;
    }

    // A message may leave only when it is the rendered text of an approved template and nothing in it is blocked.
    public static IReadOnlyList<string> Check(string text, DocumentTemplate? template, bool templateMustBeApproved, string? expectedRender)
    {
        if (template is null) return ["There is no approved template for this message."];
        if (templateMustBeApproved && (template.Status != TemplateStatus.Approved || template.EffectiveFrom is null || template.EffectiveFrom > DateOnly.FromDateTime(DateTime.UtcNow)))
            return ["The template for this message has not been approved yet."];

        var reasons = new List<string>();
        if (expectedRender is null || !string.Equals(text, expectedRender, StringComparison.Ordinal))
            reasons.Add("The wording is not the wording of the approved template.");
        reasons.AddRange(Scan(text));
        return reasons;
    }
}
