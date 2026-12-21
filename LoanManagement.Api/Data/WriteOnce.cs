using LoanManagement.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace LoanManagement.Api.Data;

// Requirement 9.1: records that must stand as written. Nothing in the application can edit or delete them, so the
// only way to tamper is directly in the database, and the stored hashes then show it (see RecordIntegrity).
public static class WriteOnce
{
    // Whole rows that are never edited or deleted once saved.
    private static readonly HashSet<Type> Immutable =
    [
        typeof(CommunicationSend), typeof(DecisionRecord), typeof(ExportRecord), typeof(LoanStateChange),
        typeof(Disclosure), typeof(ConsentRecord), typeof(MarketingPreference), typeof(RegistrationCertificate), typeof(PreferenceRecord),
        typeof(OutcomeView), typeof(InsuranceChoice), typeof(JourneyStepRecord),         typeof(DocumentUploadAttempt), typeof(RepaymentChoiceRecord),
                typeof(MessageBlock), typeof(SupportNote)
            ];

    // Rows whose state moves on, but whose document text and hash are fixed once they are stored.
    private static readonly Dictionary<Type, string[]> Frozen = new()
    {
        [typeof(Quotation)] = [nameof(Quotation.DocumentText), nameof(Quotation.DocumentHash), nameof(Quotation.PriceHash)],
        [typeof(CreditAgreement)] = [nameof(CreditAgreement.DocumentText), nameof(CreditAgreement.DocumentHash)],
        [typeof(Statement)] = [nameof(Statement.Text), nameof(Statement.Hash), nameof(Statement.OpeningCents), nameof(Statement.ClosingCents)],
        [typeof(DefaultNotice)] = [nameof(DefaultNotice.Text), nameof(DefaultNotice.Hash)],
        [typeof(SettlementQuote)] = [nameof(SettlementQuote.Text), nameof(SettlementQuote.Hash)],
        [typeof(InboxMessage)] = [nameof(InboxMessage.Subject), nameof(InboxMessage.Body), nameof(InboxMessage.BodyHash), nameof(InboxMessage.IsCourtesyCopy)],
        [typeof(SitePageVersion)] = [nameof(SitePageVersion.Title), nameof(SitePageVersion.Body), nameof(SitePageVersion.ContentHash)]
    };

    public static bool IsProtected(Type type) => Immutable.Contains(type) || Frozen.ContainsKey(type);

    public static void Enforce(IEnumerable<EntityEntry> entries)
    {
        foreach (var entry in entries)
        {
            if (entry.State is not (EntityState.Modified or EntityState.Deleted)) continue;
            var type = entry.Entity.GetType();

            if (Immutable.Contains(type))
                throw new InvalidOperationException($"{type.Name} records are write-once and cannot be changed or deleted.");

            if (Frozen.TryGetValue(type, out var names))
            {
                if (entry.State == EntityState.Deleted)
                    throw new InvalidOperationException($"{type.Name} records cannot be deleted.");
                foreach (var name in names)
                {
                    var property = entry.Property(name);
                    if (property.IsModified && !IsBlank(property.OriginalValue) && !Equals(property.OriginalValue, property.CurrentValue))
                        throw new InvalidOperationException($"{type.Name}.{name} cannot be changed once it is stored.");
                }
            }

            // An approved advertisement or solicitation is the text that was approved. Changes start a new item.
            if (entry.Entity is CommunicationItem && entry.Property(nameof(CommunicationItem.Status)).OriginalValue is not CommunicationStatus.Draft)
            {
                foreach (var name in new[] { nameof(CommunicationItem.Title), nameof(CommunicationItem.Body), nameof(CommunicationItem.LoanProductId) })
                {
                    var property = entry.Property(name);
                    if (property.IsModified && !Equals(property.OriginalValue, property.CurrentValue))
                        throw new InvalidOperationException("An approved advertisement cannot be edited. Create a new one.");
                }
            }
        }
    }

    // A value that was not yet set (an empty string or zero) may still be filled in once.
    private static bool IsBlank(object? value) => value is null or "" or 0L;
}
