namespace LoanManagement.Api.Services.Nca;

public enum InsuranceCover
{
    None = 0,
    Life = 1,
    LifeAndDisability = 2
}

// Every legal limit that pricing needs, read from the regulatory parameter store as at the pricing date.
public record PricingRules(
    decimal FirstLoanMonthlyCapPercent,
    decimal SubsequentLoanMonthlyCapPercent,
    decimal InitiationBase,
    decimal InitiationRatePercent,
    decimal InitiationThreshold,
    decimal InitiationAbsoluteCap,
    decimal InitiationRelativeCapPercent,
    decimal ServiceFeeMonthlyMax,
    bool ChargeVat,
    decimal VatRatePercent,
    decimal CreditLifePer1000,
    decimal DisabilityPer1000,
    decimal ShortTermMaxPrincipal,
    int ShortTermMaxTermMonths,
    decimal ProductMaxPrincipal,
    int ProductMaxTermMonths);

public record PricingRequest(
    decimal Principal,
    int TermMonths,
    bool IsFirstLoanOfYear,
    decimal MonthlyRatePercent,
    decimal ServiceFeePerMonth,
    DateOnly StartDate,
    decimal? InitiationFee = null,
    bool IsReplacement = false,
    InsuranceCover Insurance = InsuranceCover.None,
    decimal? InsurancePremiumPerMonth = null);

public record PricingBreach(string Code, string Message);

public record PricingLine(
    int Number, DateOnly DueDate, decimal Principal, decimal Interest, decimal ServiceFee, decimal Insurance,
    decimal InitiationFee, decimal Vat)
{
    public decimal Fees => ServiceFee + Insurance + InitiationFee + Vat;
    public decimal Total => Principal + Interest + Fees;
}

public record PricingResult(
    bool IsCompliant,
    IReadOnlyList<PricingBreach> Breaches,
    decimal Principal,
    int TermMonths,
    decimal MonthlyRatePercent,
    decimal MaxMonthlyRatePercent,
    decimal AnnualEquivalentPercent,
    decimal TotalInterest,
    decimal InitiationFee,
    decimal MaxInitiationFee,
    decimal ServiceFeeTotal,
    decimal InsurancePremiumPerMonth,
    decimal InsuranceTotal,
    decimal VatOnFees,
    decimal TotalCostOfCredit,
    decimal TotalRepayable,
    decimal FirstInstalment,
    IReadOnlyList<PricingLine> Schedule);

// Requirement 4.6: every configured product is checked against the legal caps whenever it or a parameter changes.
public static class ProductCompliance
{
    public static List<string> Check(
        decimal firstRate, decimal subsequentRate, decimal serviceFee, decimal maxAmount, int maxTerm, PricingRules rules)
    {
        var problems = new List<string>();
        if (firstRate > rules.FirstLoanMonthlyCapPercent)
            problems.Add($"The first loan rate of {firstRate:0.##}% a month is above the maximum of {rules.FirstLoanMonthlyCapPercent:0.##}%.");
        if (subsequentRate > rules.SubsequentLoanMonthlyCapPercent)
            problems.Add($"The later loan rate of {subsequentRate:0.##}% a month is above the maximum of {rules.SubsequentLoanMonthlyCapPercent:0.##}%.");
        if (serviceFee > rules.ServiceFeeMonthlyMax)
            problems.Add($"The service fee of {serviceFee:0.00} a month is above the maximum of {rules.ServiceFeeMonthlyMax:0.00}.");
        if (maxAmount > rules.ShortTermMaxPrincipal)
            problems.Add($"The maximum amount of {maxAmount:0.00} is above the short term credit limit of {rules.ShortTermMaxPrincipal:0.00}.");
        if (maxTerm > rules.ShortTermMaxTermMonths)
            problems.Add($"The maximum term of {maxTerm} months is above the short term credit limit of {rules.ShortTermMaxTermMonths} months.");
        return problems;
    }
}

// The pricing compliance check (requirement 4.6) and the instalment and total cost calculation, as one pure
// function so that the quotation, the agreement and the product test all use exactly the same arithmetic.
public static class PricingEngine
{
    public const string RuleVersion = "PRICE-1.0";

    public static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    // The lowest of: base + rate on the amount above the threshold, the absolute cap, and the share of the principal.
    public static decimal MaxInitiationFee(decimal principal, PricingRules rules)
    {
        if (principal <= 0m) return 0m;
        var formula = rules.InitiationBase + rules.InitiationRatePercent / 100m * Math.Max(0m, principal - rules.InitiationThreshold);
        var relative = principal * rules.InitiationRelativeCapPercent / 100m;
        return Round(Math.Min(formula, Math.Min(rules.InitiationAbsoluteCap, relative)));
    }

    public static decimal MaxInsurancePerMonth(decimal principal, InsuranceCover cover, PricingRules rules) => cover switch
    {
        InsuranceCover.Life => Round(principal / 1000m * rules.CreditLifePer1000),
        InsuranceCover.LifeAndDisability => Round(principal / 1000m * (rules.CreditLifePer1000 + rules.DisabilityPer1000)),
        _ => 0m
    };

    public static decimal MaxMonthlyRate(bool isFirstLoanOfYear, PricingRules rules) =>
        isFirstLoanOfYear ? rules.FirstLoanMonthlyCapPercent : rules.SubsequentLoanMonthlyCapPercent;

    // Effective annual equivalent of a monthly rate, stored for reporting only; the monthly rate is what is disclosed.
    public static decimal AnnualEquivalent(decimal monthlyRatePercent) =>
        Round(((decimal)Math.Pow(1d + (double)monthlyRatePercent / 100d, 12d) - 1m) * 100m);

    public static decimal Instalment(decimal principal, decimal monthlyRatePercent, int termMonths)
    {
        if (termMonths <= 0) return 0m;
        if (monthlyRatePercent == 0m) return Round(principal / termMonths);
        var r = (double)monthlyRatePercent / 100d;
        return Round((decimal)((double)principal * r / (1d - Math.Pow(1d + r, -termMonths))));
    }

    public static PricingResult Compute(PricingRequest request, PricingRules rules)
    {
        var breaches = new List<PricingBreach>();
        var principal = request.Principal;
        var term = request.TermMonths;

        var maxPrincipal = Math.Min(rules.ShortTermMaxPrincipal, rules.ProductMaxPrincipal);
        var maxTerm = Math.Min(rules.ShortTermMaxTermMonths, rules.ProductMaxTermMonths);
        if (principal <= 0m) breaches.Add(new("INVALID_PRINCIPAL", "The principal debt must be more than zero."));
        if (principal > maxPrincipal)
            breaches.Add(new("PRINCIPAL_ABOVE_LIMIT", $"The principal debt of {principal:0.00} is above the limit of {maxPrincipal:0.00}."));
        if (term < 1) breaches.Add(new("INVALID_TERM", "The term must be at least one month."));
        if (term > maxTerm)
            breaches.Add(new("TERM_ABOVE_LIMIT", $"The term of {term} months is above the limit of {maxTerm} months."));

        var maxRate = MaxMonthlyRate(request.IsFirstLoanOfYear, rules);
        if (request.MonthlyRatePercent > maxRate)
            breaches.Add(new("RATE_ABOVE_CAP", $"The interest rate of {request.MonthlyRatePercent:0.##}% a month is above the maximum of {maxRate:0.##}% a month."));
        if (request.MonthlyRatePercent < 0m) breaches.Add(new("INVALID_RATE", "The interest rate cannot be negative."));

        var maxInitiation = MaxInitiationFee(principal, rules);
        var initiation = request.IsReplacement ? 0m : Round(request.InitiationFee ?? maxInitiation);
        if (request.IsReplacement && request.InitiationFee is > 0m)
            breaches.Add(new("INITIATION_ON_REPLACEMENT", "No initiation fee may be charged on a replacement agreement."));
        else if (initiation > maxInitiation)
            breaches.Add(new("INITIATION_FEE_ABOVE_CAP", $"The initiation fee of {initiation:0.00} is above the maximum of {maxInitiation:0.00}."));

        var service = Round(request.ServiceFeePerMonth);
        if (service > rules.ServiceFeeMonthlyMax)
            breaches.Add(new("SERVICE_FEE_ABOVE_CAP", $"The service fee of {service:0.00} a month is above the maximum of {rules.ServiceFeeMonthlyMax:0.00}."));

        var maxInsurance = MaxInsurancePerMonth(principal, request.Insurance, rules);
        var insurance = request.Insurance == InsuranceCover.None ? 0m : Round(request.InsurancePremiumPerMonth ?? maxInsurance);
        if (insurance > maxInsurance)
            breaches.Add(new("INSURANCE_ABOVE_CAP", $"The insurance premium of {insurance:0.00} a month is above the maximum of {maxInsurance:0.00}."));

        var lines = BuildSchedule(request, rules, term, initiation, service, insurance);

        var interest = lines.Sum(l => l.Interest);
        var serviceTotal = lines.Sum(l => l.ServiceFee);
        var insuranceTotal = lines.Sum(l => l.Insurance);
        var vat = lines.Sum(l => l.Vat);
        var cost = interest + initiation + serviceTotal + insuranceTotal + vat;

        return new PricingResult(
            breaches.Count == 0, breaches, principal, term, request.MonthlyRatePercent, maxRate,
            AnnualEquivalent(request.MonthlyRatePercent), interest, initiation, maxInitiation, serviceTotal,
            insurance, insuranceTotal, vat, cost, principal + cost, lines.Count > 0 ? lines[0].Total : 0m, lines);
    }

    private static List<PricingLine> BuildSchedule(
        PricingRequest request, PricingRules rules, int term, decimal initiation, decimal service, decimal insurance)
    {
        var lines = new List<PricingLine>();
        if (term < 1 || request.Principal <= 0m) return lines;

        var balance = request.Principal;
        var payment = Instalment(request.Principal, request.MonthlyRatePercent, term);
        var rate = request.MonthlyRatePercent / 100m;

        // The initiation fee is not financed (it carries no interest); it is spread evenly over the instalments.
        var initiationShare = Math.Floor(initiation / term * 100m) / 100m;
        var initiationLeft = initiation;

        for (var n = 1; n <= term; n++)
        {
            var interest = Round(balance * rate);
            var principalPart = n == term ? balance : Math.Min(balance, payment - interest);
            balance -= principalPart;

            var initiationPart = n == term ? initiationLeft : initiationShare;
            initiationLeft -= initiationPart;

            var vat = rules.ChargeVat ? Round((service + initiationPart) * rules.VatRatePercent / 100m) : 0m;
            lines.Add(new PricingLine(n, request.StartDate.AddMonths(n), principalPart, interest, service, insurance, initiationPart, vat));
        }
        return lines;
    }
}
