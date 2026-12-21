using LoanManagement.Api.Models;

namespace LoanManagement.Api.Services.Nca;

// ---- 10.15 What each channel may do ----
//
// A USSD session cannot show a prescribed form or carry an advanced electronic signature, and a WhatsApp chat cannot carry
// one either. The services ask this table before they act, so a channel can never be used to weaken a legal rule.
public record ChannelCapabilities(
    ApplicationChannel Channel, string Name, bool FullForms, bool AdvancedSignature, bool InPersonSignature, bool DocumentUpload,
    bool Declarations, bool ReceiveNotices, bool StepUp, bool DocumentByLink, int? MaxMessageLength);

public static class ChannelPolicy
{
    private static readonly ChannelCapabilities[] Table =
    [
        new(ApplicationChannel.Website, "Website", true, true, false, true, true, true, true, false, null),
        new(ApplicationChannel.Mobile, "Mobile app", true, true, false, true, true, true, true, false, null),
        new(ApplicationChannel.Ussd, "USSD", false, false, false, false, true, true, true, true, 182),
        new(ApplicationChannel.WhatsApp, "WhatsApp", false, false, false, true, true, true, true, true, 4096),
        new(ApplicationChannel.Staff, "Staff assisted", true, true, true, true, true, true, true, false, null),
        new(ApplicationChannel.Telephone, "Telephone (staff assisted)", false, true, true, false, true, true, true, true, null)
    ];

    public static IReadOnlyList<ChannelCapabilities> All => Table;

    public static ChannelCapabilities For(ApplicationChannel channel) => Table.First(c => c.Channel == channel);

    // Channels where the consumer works alone, so the consumer's own choices, the full agreement review and the one-time PIN
    // are all required before signing.
    public static readonly ApplicationChannel[] SelfService =
        [ApplicationChannel.Website, ApplicationChannel.Mobile, ApplicationChannel.Ussd, ApplicationChannel.WhatsApp];

    public static bool IsSelfService(ApplicationChannel channel) => SelfService.Contains(channel);

    public static bool IsStaffChannel(ApplicationChannel channel) => channel is ApplicationChannel.Staff or ApplicationChannel.Telephone;

    // The value of an X-Channel header. Null when the text is not a channel name; numbers are not accepted.
    public static ApplicationChannel? Parse(string? text) =>
        !string.IsNullOrWhiteSpace(text) && !text.Trim().All(char.IsDigit) && Enum.TryParse<ApplicationChannel>(text.Trim(), true, out var channel) && Enum.IsDefined(channel)
            ? channel : null;

    public static string? CheckSigning(ApplicationChannel channel, SignatureMethod method)
    {
        var c = For(channel);
        if (method == SignatureMethod.AdvancedElectronic && !c.AdvancedSignature)
            return $"This agreement cannot be signed on {c.Name}. {c.Name} cannot carry an advanced electronic signature. Continue on the website or the mobile app, or sign in person with a member of staff.";
        if (method != SignatureMethod.AdvancedElectronic && !c.InPersonSignature)
            return $"An in person signature cannot be recorded on {c.Name}.";
        return null;
    }

    public static string? CheckUpload(ApplicationChannel channel)
    {
        var c = For(channel);
        return c.DocumentUpload
            ? null
            : $"Documents cannot be uploaded on {c.Name}. Use the secure link we send you, on the website or the mobile app.";
    }

    public static string? CheckStepUp(ApplicationChannel channel)
    {
        var c = For(channel);
        return c.StepUp ? null : $"{c.Name} cannot be used for this check.";
    }
}
