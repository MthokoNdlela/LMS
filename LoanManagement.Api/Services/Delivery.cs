using LoanManagement.Api.Data;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services.Nca;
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

    // One free replacement copy of any other document in a year.
    Task<CopyOutcome> SendReplacementCopyAsync(
        Customer customer, int? applicationId, string documentType, int documentId, string documentHash, string subject, string text, CancellationToken ct);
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
        var legal = InboxClassifier.IsLegalNotice(documentType);

        // A legal notice goes to the address for notices: the email the consumer chose for notices, or the postal address on record.
        var recipient = legal ? LegalRecipient(customer) : customer;
        var proof = string.Empty;
        try
        {
            proof = channel switch
            {
                DeliveryChannel.WebPage => "Shown on a printable web page; the download is logged with its time.",
                DeliveryChannel.InPerson => $"Handed over in person by {user.Username}.",
                _ => await sender.SendAsync(channel, recipient, subject, text, ct)
            };
        }
        catch (Exception ex) when (legal && ex is not OperationCanceledException)
        {
            // A required notice that could not be sent is kept as failed so the daily compliance test raises it. The failure
            // still reaches the caller, so nothing is recorded as delivered.
            InboxCapture.Add(db, customer, subject, text, channel, $"The {channel} provider failed: {ex.Message}", documentType, documentId, documentHash,
                routeNote: await NoticeRouteAsync(customer, channel, ct), status: InboxStatus.Failed);
            db.Audit("Delivery.RequiredNoticeFailed", customer, $"{documentType} {documentId} by {channel}: {ex.Message}");
            await db.SaveChangesAsync(ct);
            throw;
        }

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

        // Every document that goes to the consumer is also kept in their inbox.
        InboxCapture.Add(db, customer, subject, text, channel, proof, documentType, documentId, documentHash,
            routeNote: legal ? await NoticeRouteAsync(customer, channel, ct) : null);
        return record;
    }

    private static Customer LegalRecipient(Customer c) => string.IsNullOrWhiteSpace(c.NoticeEmail)
        ? c
        : new Customer
        {
            Id = c.Id, FirstName = c.FirstName, LastName = c.LastName, Email = c.NoticeEmail, Phone = c.Phone, AddressLine1 = c.AddressLine1,
            AddressLine2 = c.AddressLine2, City = c.City, PostalCode = c.PostalCode, PreferredDelivery = c.PreferredDelivery, PreferredLanguage = c.PreferredLanguage
        };

    private async Task<string> NoticeRouteAsync(Customer customer, DeliveryChannel channel, CancellationToken ct)
    {
        var address = (await CurrentNoticeAddressAsync(customer.Id, ct))?.Address ?? $"{customer.AddressLine1}, {customer.City}, {customer.PostalCode}";
        return channel switch
        {
            DeliveryChannel.Email => $"Legal notice sent to the notice email {(string.IsNullOrWhiteSpace(customer.NoticeEmail) ? customer.Email : customer.NoticeEmail)}. Address for notices: {address}.",
            DeliveryChannel.Post => $"Legal notice posted to the address for notices: {address}.",
            _ => $"Legal notice. Address for notices: {address}."
        };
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

    // One free replacement copy of any document in a year, counted back from today. The original is always free.
    public async Task<CopyOutcome> SendReplacementCopyAsync(
        Customer customer, int? applicationId, string documentType, int documentId, string documentHash, string subject, string text, CancellationToken ct)
    {
        var since = DateTime.UtcNow.AddDays(-FreeReplacementWindowDays);
        var usedThisYear = await db.DeliveryRecords.AsNoTracking()
            .AnyAsync(d => d.CustomerId == customer.Id && d.DocumentType == documentType && d.DocumentId == documentId && d.IsReplacementCopy && d.SentAt > since, ct);
        if (usedThisYear)
            return new(false, "You have already had your free replacement copy of this document in the last year. A further copy may only carry a fee the regulations permit, and none is configured.", null);

        var record = await SendAsync(customer, applicationId, documentType, documentId, documentHash, subject, text, true, ct);
        db.Audit("Delivery.ReplacementCopy", record, $"{documentType} {documentId} via {record.Channel}");
        return new(true, null, record);
    }
}
