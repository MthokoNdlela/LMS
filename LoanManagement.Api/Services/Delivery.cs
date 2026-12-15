using LoanManagement.Api.Data;
using LoanManagement.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace LoanManagement.Api.Services;

// The channel adapter that actually sends a message. Only a mock exists for now; a real email or SMS provider
// replaces it without changing the delivery register.
public interface IMessageSender
{
    bool IsMock { get; }
    Task<string> SendAsync(DeliveryChannel channel, Customer customer, string subject, string body, CancellationToken ct);
}

public class MockMessageSender : IMessageSender
{
    public bool IsMock => true;

    public Task<string> SendAsync(DeliveryChannel channel, Customer customer, string subject, string body, CancellationToken ct) =>
        Task.FromResult($"MOCK-{channel.ToString().ToUpperInvariant()}-{Guid.NewGuid():N}"[..28] + $" (not really sent: {subject})");
}

public record CopyOutcome(bool Allowed, string? Reason, DeliveryRecord? Record);

public interface IDelivery
{
    // Sends a document through the consumer's chosen channel and adds the proof of delivery to the register.
    // The caller saves the changes.
    Task<DeliveryRecord> SendAsync(
        Customer customer, int? applicationId, string documentType, int documentId, string documentHash, string subject, string text,
        bool replacementCopy, CancellationToken ct);

    // One free replacement copy within a year of the original delivery; the original is always free.
    Task<CopyOutcome> SendReplacementAgreementCopyAsync(CreditAgreement agreement, CancellationToken ct);

    Task<NoticeAddress?> CurrentNoticeAddressAsync(int customerId, CancellationToken ct);
}

public class Delivery(AppDbContext db, IMessageSender sender, ICurrentUser user) : IDelivery
{
    public const string AgreementCopy = "AgreementCopy";
    public const int FreeReplacementWindowDays = 365;

    public async Task<DeliveryRecord> SendAsync(
        Customer customer, int? applicationId, string documentType, int documentId, string documentHash, string subject, string text,
        bool replacementCopy, CancellationToken ct)
    {
        var channel = customer.PreferredDelivery;
        var proof = channel switch
        {
            DeliveryChannel.WebPage => "Shown on a printable web page; the download is logged with its time.",
            DeliveryChannel.InPerson => $"Handed over in person by {user.Username}.",
            _ => await sender.SendAsync(channel, customer, subject, text, ct)
        };

        var record = new DeliveryRecord
        {
            Customer = customer,
            LoanApplicationId = applicationId,
            DocumentType = documentType,
            DocumentId = documentId,
            DocumentHash = documentHash,
            Channel = channel,
            Proof = proof,
            SentBy = user.UserId is null ? "system" : user.Username,
            IsReplacementCopy = replacementCopy
        };
        db.DeliveryRecords.Add(record);
        return record;
    }

    public async Task<CopyOutcome> SendReplacementAgreementCopyAsync(CreditAgreement agreement, CancellationToken ct)
    {
        if (agreement.Status != AgreementStatus.Signed) return new(false, "Only a signed agreement can be copied.", null);

        var records = await db.DeliveryRecords.AsNoTracking()
            .Where(d => d.DocumentType == AgreementCopy && d.DocumentId == agreement.Id).OrderBy(d => d.SentAt).ToListAsync(ct);
        var original = records.FirstOrDefault(r => !r.IsReplacementCopy);
        var firstSent = original?.SentAt ?? agreement.SignedAt ?? agreement.CreatedAt;

        var replacements = records.Count(r => r.IsReplacementCopy && r.SentAt <= firstSent.AddDays(FreeReplacementWindowDays));
        if (DateTime.UtcNow <= firstSent.AddDays(FreeReplacementWindowDays) && replacements >= 1)
            return new(false, "The free replacement copy for this year has been sent. A further copy may only carry a fee the regulations permit, and none is configured.", null);

        var customer = agreement.LoanApplication.Customer;
        var record = await SendAsync(customer, agreement.LoanApplicationId, AgreementCopy, agreement.Id, agreement.DocumentHash,
            $"Copy of agreement {agreement.AgreementNumber}", agreement.DocumentText, true, ct);
        db.Audit("Delivery.ReplacementCopy", record, $"{agreement.AgreementNumber} via {record.Channel}");
        return new(true, null, record);
    }

    public Task<NoticeAddress?> CurrentNoticeAddressAsync(int customerId, CancellationToken ct) =>
        db.NoticeAddresses.AsNoTracking().Where(a => a.CustomerId == customerId)
            .OrderByDescending(a => a.RecordedAt).ThenByDescending(a => a.Id).FirstOrDefaultAsync(ct)!;
}
