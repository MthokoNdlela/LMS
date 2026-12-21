using System.Security.Cryptography;
using System.Text;

namespace LoanManagement.Api.Services.Nca;

// Requirements 10.10 and 4.1: a consumer pays exactly what they chose. Section 101 lists the only charges that may be
// made on a credit agreement, and a payment processing charge is not one of them, so the company absorbs gateway costs.
public static class ConsumerPaymentRules
{
    public const string NoChargeStatement = "We add no fee or charge when you pay. Any cost of the payment service is ours.";

    // Rejects anything that would make the consumer pay more than the amount they chose, or any charge that is not
    // a section 101 charge. Contract charges are handled by the ChargeCatalogue like any other posting.
    public static ChargeDecision Check(decimal paymentAmount, decimal amountSentToGateway, IReadOnlyList<ChargeRequest>? extraCharges = null)
    {
        foreach (var charge in extraCharges ?? [])
        {
            if (!ChargeCatalogue.Types.ContainsKey(charge.Type))
                return new(false, "PAYMENT_CHARGE_NOT_ALLOWED",
                    $"A '{charge.Type}' cannot be added to a consumer payment. The Act allows only the listed charges, and the company pays the cost of the payment service.");
            var decision = ChargeCatalogue.Check(charge);
            if (!decision.Allowed) return decision;
        }
        if (amountSentToGateway != paymentAmount)
            return new(false, "GATEWAY_AMOUNT_DIFFERS",
                $"The amount of {amountSentToGateway:0.00} does not equal the {paymentAmount:0.00} the consumer chose. Nothing may be added to a consumer payment.");
        return new(true, null, null);
    }

    // A consumer may always pay, even when new lending is blocked. A mock can never take a real payment, so it is
    // available only in test mode, and a live provider is never used for a test loan or while the system is in test mode.
    public static string? GatewayRefusal(LendingMode mode, bool gatewayIsMock, bool loanIsTest) =>
        gatewayIsMock && mode != LendingMode.Sandbox ? "Online payment is not available yet because no payment provider is connected. Please pay by EFT to the account on your statement."
        : !gatewayIsMock && mode == LendingMode.Sandbox ? "A live payment provider cannot be used while the system is in test mode."
        : !gatewayIsMock && loanIsTest ? "This loan was made in test mode, so it cannot take a real payment."
        : null;
}

// The payment provider tells us the result of a payment with a message that carries a signature made with a shared
// secret, so a forged message cannot post a payment.
public static class GatewaySignature
{
    public static string Sign(string secret, string body) =>
        Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(body))).ToLowerInvariant();

    public static bool IsValid(string? secret, string body, string? signature)
    {
        if (string.IsNullOrWhiteSpace(secret) || string.IsNullOrWhiteSpace(signature)) return false;
        var expected = Encoding.ASCII.GetBytes(Sign(secret, body));
        var given = Encoding.ASCII.GetBytes(signature.Trim().ToLowerInvariant());
        return CryptographicOperations.FixedTimeEquals(expected, given);
    }
}

public static class SettlementDateRules
{
    public const int MaxDaysAhead = 30;

    public static string? Validate(DateOnly date, DateOnly today) =>
        date < today ? "Choose today or a later date."
        : date > today.AddDays(MaxDaysAhead) ? $"Choose a date within the next {MaxDaysAhead} days."
        : null;
}
