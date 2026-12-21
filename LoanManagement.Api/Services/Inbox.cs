using LoanManagement.Api.Data;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services.Nca;
using Microsoft.EntityFrameworkCore;

namespace LoanManagement.Api.Services;

// The one place a message to a consumer is added to the inbox. Delivery, marketing sends and reminders all use it, so
// every outbound document and message lands in the consumer's inbox. The caller saves the changes.
public static class InboxCapture
{
    public static InboxStatus StatusFor(DeliveryChannel channel) => channel == DeliveryChannel.Post ? InboxStatus.Sent : InboxStatus.Delivered;

    public static InboxMessage? Add(
        AppDbContext db, Customer customer, string subject, string body, DeliveryChannel channel, string? proof,
        string? documentType, int? documentId, string? documentHash, int? loanId = null, InboxKind? kind = null, string? templateKey = null,
        int? templateVersion = null, string? dedupeKey = null, string? routeNote = null, DateTime? at = null, InboxStatus? status = null)
    {
        // A one-time code is never kept.
        if (InboxClassifier.ContainsOneTimeCode(subject, body)) return null;

        var when = at ?? DateTime.UtcNow;
        var courtesy = InboxClassifier.IsCourtesyCopy(documentType);
        var final = status ?? StatusFor(channel);
        var message = new InboxMessage
        {
            Customer = customer, CustomerId = customer.Id, LoanId = loanId, Kind = kind ?? InboxClassifier.KindFor(documentType),
            Subject = subject.Length > 200 ? subject[..200] : subject, Body = body, BodyHash = Hashing.Sha(body),
            IsCourtesyCopy = courtesy, IsRequiredNotice = InboxClassifier.IsLegalNotice(documentType),
            RouteNote = courtesy ? InboxClassifier.CourtesyNote : routeNote, DocumentType = documentType, DocumentId = documentId, DocumentHash = documentHash,
            TemplateKey = templateKey, TemplateVersion = templateVersion, DedupeKey = dedupeKey, Channel = channel, Status = final, Proof = proof is { Length: > 500 } ? proof[..500] : proof,
            CreatedAt = when, SentAt = final == InboxStatus.Failed ? null : when,
            DeliveredAt = final == InboxStatus.Delivered ? when : null
        };
        db.InboxMessages.Add(message);
        return message;
    }
}

public record InboxItemView(
    int Id, InboxKind Kind, string Subject, string Preview, bool IsCourtesyCopy, bool IsRequiredNotice, DeliveryChannel Channel, InboxStatus Status,
    DateTime CreatedAt, DateTime? SentAt, DateTime? DeliveredAt, DateTime? ReadAt);

public record InboxMessageView(
    int Id, InboxKind Kind, string Subject, string Body, bool IsCourtesyCopy, bool IsRequiredNotice, string? RouteNote, DeliveryChannel Channel, InboxStatus Status,
    DateTime CreatedAt, DateTime? SentAt, DateTime? DeliveredAt, DateTime? ReadAt, string? DocumentType, int? DocumentId);

public record InboxPage(int Total, int Unread, IReadOnlyList<InboxItemView> Items);

// The consumer's view of their own inbox. Every method is scoped to one customer.
public class InboxService(AppDbContext db, ICurrentUser user)
{
    public async Task<int> UnreadCountAsync(int customerId, CancellationToken ct) =>
        await db.InboxMessages.AsNoTracking().CountAsync(m => m.CustomerId == customerId && m.ReadAt == null && m.Status != InboxStatus.Failed, ct);

    public async Task<InboxPage> ListAsync(int customerId, bool unreadOnly, InboxKind? kind, int skip, int take, CancellationToken ct)
    {
        var query = db.InboxMessages.AsNoTracking().Where(m => m.CustomerId == customerId && m.Status != InboxStatus.Failed);
        if (unreadOnly) query = query.Where(m => m.ReadAt == null);
        if (kind is not null) query = query.Where(m => m.Kind == kind);

        var total = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(m => m.CreatedAt).ThenByDescending(m => m.Id).Skip(Math.Max(0, skip)).Take(Math.Clamp(take, 1, 200)).ToListAsync(ct);
        return new InboxPage(total, await UnreadCountAsync(customerId, ct), rows.Select(m => new InboxItemView(
            m.Id, m.Kind, m.Subject, Preview(m.Body), m.IsCourtesyCopy, m.IsRequiredNotice, m.Channel, m.Status, m.CreatedAt, m.SentAt, m.DeliveredAt, m.ReadAt)).ToList());
    }

    private static string Preview(string body)
    {
        var flat = string.Join(' ', body.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        return flat.Length > 140 ? flat[..140] + "..." : flat;
    }

    // Opening a message marks it read. The time of the first reading is kept.
    public async Task<ServiceResult<InboxMessageView>> OpenAsync(int customerId, int id, CancellationToken ct)
    {
        var m = await db.InboxMessages.FirstOrDefaultAsync(x => x.Id == id && x.CustomerId == customerId, ct);
        if (m is null) return ServiceResult<InboxMessageView>.Fail("Message not found.", 404);
        if (m.ReadAt is null)
        {
            m.ReadAt = DateTime.UtcNow;
            db.Audit("Inbox.Read", m, $"{m.Kind}: {m.Subject}");
            await db.SaveChangesAsync(ct);
        }
        return ServiceResult<InboxMessageView>.Success(View(m));
    }

    public async Task<ServiceResult<InboxMessageView>> MarkAsync(int customerId, int id, bool read, CancellationToken ct)
    {
        var m = await db.InboxMessages.FirstOrDefaultAsync(x => x.Id == id && x.CustomerId == customerId, ct);
        if (m is null) return ServiceResult<InboxMessageView>.Fail("Message not found.", 404);
        if (read && m.ReadAt is null) m.ReadAt = DateTime.UtcNow;
        if (!read) m.ReadAt = null;
        db.Audit(read ? "Inbox.MarkedRead" : "Inbox.MarkedUnread", m, m.Subject);
        await db.SaveChangesAsync(ct);
        return ServiceResult<InboxMessageView>.Success(View(m));
    }

    public async Task<int> MarkAllReadAsync(int customerId, CancellationToken ct)
    {
        var unread = await db.InboxMessages.Where(m => m.CustomerId == customerId && m.ReadAt == null && m.Status != InboxStatus.Failed).ToListAsync(ct);
        foreach (var m in unread) m.ReadAt = DateTime.UtcNow;
        if (unread.Count > 0)
        {
            db.Audit("Inbox.MarkedAllRead", unread[0], $"{unread.Count} message(s) marked read by {user.Username}");
            await db.SaveChangesAsync(ct);
        }
        return unread.Count;
    }

    private static InboxMessageView View(InboxMessage m) => new(
        m.Id, m.Kind, m.Subject, m.Body, m.IsCourtesyCopy, m.IsRequiredNotice, m.RouteNote, m.Channel, m.Status, m.CreatedAt, m.SentAt, m.DeliveredAt, m.ReadAt,
        m.DocumentType, m.DocumentId);
}
