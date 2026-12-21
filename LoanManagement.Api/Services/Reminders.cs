using System.Globalization;
using LoanManagement.Api.Data;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services.Nca;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace LoanManagement.Api.Services;

public record ReminderRunResult(
    DateOnly AsOf, int LoansConsidered, int Sent, int AlreadySent, int Suppressed, int WeeklyLimitReached, int Blocked, int Failed);

public record MessageBlockView(int Id, int CustomerId, int? LoanId, string TemplateType, string Reason, string Excerpt, DateTime At, string By);

// ---- 10.11 Reminders before a due date and arrears messages after it ----
// Every message is made from an approved template, is checked for wording the law does not allow, respects the weekly
// contact limit and the pause during a debt review or court suspension, and is kept in the consumer's inbox.
public class ReminderService(
    AppDbContext db, ITemplates templates, IMessageSender sender, ILendingGate gate, IRegulatoryParameters parameters,
    IOptions<CompanyOptions> company, ICurrentUser user)
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    private async Task<int> IntAsync(string key, int fallback, DateOnly asOf, CancellationToken ct) =>
        int.TryParse((await parameters.GetAsync(key, asOf, ct))?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : fallback;

    // A run for today uses the real time; a run for another date (a catch-up or a test) is stamped at 08:00 on that date.
    private static DateTime StampFor(DateOnly asOf) => asOf == Today ? DateTime.UtcNow : asOf.ToDateTime(new TimeOnly(8, 0), DateTimeKind.Utc);

    public async Task<ReminderRunResult> RunAsync(DateOnly asOf, CancellationToken ct)
    {
        var daysBefore = await IntAsync(ParameterKeys.ReminderDaysBefore, 3, asOf, ct);
        var arrearsAfter = await IntAsync(ParameterKeys.ArrearsMessageAfterDays, 3, asOf, ct);

        var loans = await db.Loans.Include(l => l.Schedule).Include(l => l.Customer)
            .Where(l => l.Status != LoanStatus.Closed && l.Status != LoanStatus.Settled && l.Status != LoanStatus.WrittenOff && l.Status != LoanStatus.Terminated)
            .ToListAsync(ct);

        int considered = 0, sent = 0, already = 0, suppressed = 0, capped = 0, blocked = 0, failed = 0;
        foreach (var loan in loans)
        {
            var plan = ReminderPlanner.Plan(loan.Schedule, asOf, daysBefore, arrearsAfter);
            if (plan.Count == 0) continue;
            considered++;

            var review = loan.Customer.DebtReviewStatus is DebtReviewStatus.Applied or DebtReviewStatus.UnderReview or DebtReviewStatus.Rearranged
                || await db.DebtReviewCases.AnyAsync(c => c.CustomerId == loan.CustomerId && c.Status == DebtReviewCaseStatus.Open, ct);
            var court = await db.LegalOrders.AnyAsync(o => o.LoanId == loan.Id && o.Status == LegalOrderStatus.Applied && o.Type == LegalOrderType.SuspendedUntil
                && o.EffectiveFrom <= asOf && (o.EffectiveTo == null || o.EffectiveTo >= asOf), ct);
            var disputed = await db.Disputes.AnyAsync(d => d.LoanId == loan.Id && d.Status != DisputeStatus.Closed, ct);

            foreach (var item in plan)
            {
                if (ReminderPlanner.Suppression(loan.Status, review, court, disputed, item.Kind) is not null) { suppressed++; continue; }
                if (await db.InboxMessages.AnyAsync(m => m.CustomerId == loan.CustomerId && m.DedupeKey == item.Key && m.Status != InboxStatus.Failed, ct)) { already++; continue; }

                var outcome = await SendPlannedAsync(loan, item, asOf, ct);
                switch (outcome)
                {
                    case "sent": sent++; break;
                    case "cap": capped++; break;
                    case "failed": failed++; break;
                    default: blocked++; break;
                }
            }
        }

        db.AuditRequest("Reminders.Run", $"{asOf:yyyy-MM-dd}: {sent} sent, {blocked} blocked, {capped} held by the weekly limit, {suppressed} paused, {failed} failed", false);
        await db.SaveChangesAsync(ct);
        return new ReminderRunResult(asOf, considered, sent, already, suppressed, capped, blocked, failed);
    }

    private async Task<string> SendPlannedAsync(Loan loan, PlannedMessage item, DateOnly asOf, CancellationToken ct)
    {
        var customer = loan.Customer;
        var max = await IntAsync(ParameterKeys.MaxContactsPerWeek, 3, asOf, ct);
        var from = asOf.AddDays(-6).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var to = asOf.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var recent = await db.InboxMessages.AsNoTracking().Where(m => m.CustomerId == customer.Id && m.CreatedAt >= from && m.CreatedAt < to).ToListAsync(ct);
        if (ContactLimit.Reached(ContactLimit.Count(recent, asOf), max))
        {
            await BlockAsync(customer.Id, loan.Id, item.Key, item.Kind == PlannedKind.Reminder ? nameof(TemplateType.PaymentReminder) : nameof(TemplateType.ArrearsMessage),
                $"The weekly limit of {max} contact(s) was reached, so the message is held back.", "", asOf, ct);
            return "cap";
        }

        var type = item.Kind == PlannedKind.Reminder ? TemplateType.PaymentReminder : TemplateType.ArrearsMessage;
        var values = new Dictionary<string, string?>
        {
            ["ConsumerName"] = $"{customer.FirstName} {customer.LastName}".Trim(),
            ["LenderName"] = string.IsNullOrWhiteSpace(company.Value.Name) ? "your credit provider" : company.Value.Name,
            ["LoanNumber"] = loan.LoanNumber,
            ["DueDate"] = item.DueDate.ToString("d MMMM yyyy", CultureInfo.InvariantCulture),
            ["Amount"] = Money.Rand(item.Amount),
            ["ArrearsAmount"] = Money.Rand(item.Amount),
            ["DaysOverdue"] = item.DaysOverdue.ToString(CultureInfo.InvariantCulture)
        };
        var result = await TrySendAsync(customer, loan, type, values, null, item.Key, item.RowId, asOf, ct);
        return result.Ok ? "sent" : result.Status == 502 ? "failed" : "blocked";
    }

    // Sends one templated message. When overrideText is given it is checked against the template: wording that is not the
    // approved template's wording is blocked and logged. Used by the daily run and by tests of the guard.
    public async Task<ServiceResult<InboxMessage>> TrySendAsync(
        Customer customer, Loan? loan, TemplateType type, IReadOnlyDictionary<string, string?> values, string? overrideText, string key, int rowId, DateOnly asOf, CancellationToken ct)
    {
        var production = !(await gate.EvaluateAsync(ct)).IsTest;
        var template = await templates.ResolveAsync(type, customer.PreferredLanguage, production, ct)
                       ?? (customer.PreferredLanguage == "en" ? null : await templates.ResolveAsync(type, "en", production, ct));

        string? expected = null;
        if (template is not null)
        {
            try { expected = TemplateEngine.Render(type, template.Body, values); }
            catch (DocumentFieldMissingException ex)
            {
                await BlockAsync(customer.Id, loan?.Id, key, type.ToString(), $"A value for the template is missing: {string.Join(", ", ex.Fields)}.", "", asOf, ct);
                return ServiceResult<InboxMessage>.Fail("A value for the template is missing.", 422);
            }
        }

        var text = overrideText ?? expected ?? string.Empty;
        var reasons = MessageSafeguards.Check(text, template, production, expected);
        if (reasons.Count > 0)
        {
            await BlockAsync(customer.Id, loan?.Id, key, type.ToString(), string.Join(" ", reasons), text, asOf, ct);
            return ServiceResult<InboxMessage>.Fail(string.Join(" ", reasons), 422);
        }

        var subject = type == TemplateType.PaymentReminder ? $"Payment reminder for loan {loan?.LoanNumber}" : $"Your loan {loan?.LoanNumber} has an overdue amount";
        var when = StampFor(asOf);

        // Email and SMS alerts follow the consumer's saved choice. Anyone who chose post or to collect documents sees the
        // message in the inbox only.
        var channel = customer.PreferredDelivery is DeliveryChannel.Email or DeliveryChannel.Sms ? customer.PreferredDelivery : DeliveryChannel.WebPage;
        string? proof = null;
        var status = InboxStatus.Delivered;
        if (channel != DeliveryChannel.WebPage)
        {
            try { proof = await sender.SendAsync(channel, customer, subject, text, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                status = InboxStatus.Failed;
                proof = $"The {channel} provider failed: {ex.Message}";
            }
        }

        var message = InboxCapture.Add(db, customer, subject, text, channel, proof, type == TemplateType.PaymentReminder ? "Reminder" : "ArrearsMessage", rowId, Hashing.Sha(text),
            loan?.Id, type == TemplateType.PaymentReminder ? InboxKind.Reminder : InboxKind.ArrearsMessage, type.ToString(), template!.Version, key, null, when, status)!;
        db.Audit(type == TemplateType.PaymentReminder ? "Reminder.Sent" : "ArrearsMessage.Sent", message, $"{loan?.LoanNumber} via {channel}; template v{template.Version}");
        await db.SaveChangesAsync(ct);
        return status == InboxStatus.Failed
            ? new ServiceResult<InboxMessage>(message, "The message could not be sent.", 502)
            : ServiceResult<InboxMessage>.Success(message);
    }

    // The attempt is kept once for each message and reason, so a daily run does not repeat it.
    private async Task BlockAsync(int customerId, int? loanId, string key, string templateType, string reason, string text, DateOnly asOf, CancellationToken ct)
    {
        var shortReason = reason.Length > 500 ? reason[..500] : reason;
        if (await db.MessageBlocks.AnyAsync(b => b.CustomerId == customerId && b.Key == key && b.Reason == shortReason, ct)) return;
        var block = new MessageBlock
        {
            CustomerId = customerId, LoanId = loanId, Key = key.Length > 80 ? key[..80] : key, TemplateType = templateType, Reason = shortReason,
            Excerpt = text.Length > 300 ? text[..300] : text, At = StampFor(asOf), By = user.UserId is null ? "system" : user.Username
        };
        db.MessageBlocks.Add(block);
        db.Audit("Message.Blocked", block, $"{templateType} for customer {customerId}: {shortReason}");
        await db.SaveChangesAsync(ct);
    }

    public async Task<List<MessageBlockView>> BlockedAsync(int take, CancellationToken ct) =>
        (await db.MessageBlocks.AsNoTracking().OrderByDescending(b => b.At).ThenByDescending(b => b.Id).Take(Math.Clamp(take, 1, 500)).ToListAsync(ct))
        .Select(b => new MessageBlockView(b.Id, b.CustomerId, b.LoanId, b.TemplateType, b.Reason, b.Excerpt, b.At, b.By)).ToList();
}
