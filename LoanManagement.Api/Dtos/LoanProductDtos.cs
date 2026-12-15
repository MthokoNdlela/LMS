using System.ComponentModel.DataAnnotations;
using LoanManagement.Api.Models;

namespace LoanManagement.Api.Dtos;

public class LoanProductRequest : IValidatableObject
{
    [Required, StringLength(100)] public string Name { get; set; } = string.Empty;
    [StringLength(500)] public string? Description { get; set; }
    [Range(0d, 100d)] public decimal FirstLoanMonthlyRatePercent { get; set; } = 5m;
    [Range(0d, 100d)] public decimal SubsequentLoanMonthlyRatePercent { get; set; } = 3m;
    [Range(0d, 1_000_000d)] public decimal MonthlyServiceFee { get; set; } = 60m;
    public bool CreditLifeOffered { get; set; }
    [Range(0.01d, 1_000_000_000d)] public decimal MinAmount { get; set; }
    [Range(0.01d, 1_000_000_000d)] public decimal MaxAmount { get; set; }
    [Range(1, 600)] public int MinTermMonths { get; set; } = 1;
    [Range(1, 600)] public int MaxTermMonths { get; set; }
    [Range(0d, 100d)] public decimal StressMarginPercent { get; set; } = 10m;
    [Range(300, 850)] public int BureauMinScore { get; set; } = 600;
    [Range(300, 850)] public int BureauReferScore { get; set; } = 650;
    public bool IsActive { get; set; } = true;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (MinAmount > MaxAmount)
            yield return new ValidationResult("MinAmount cannot exceed MaxAmount.", [nameof(MinAmount)]);
        if (MinTermMonths > MaxTermMonths)
            yield return new ValidationResult("MinTermMonths cannot exceed MaxTermMonths.", [nameof(MinTermMonths)]);
        if (BureauMinScore > BureauReferScore)
            yield return new ValidationResult("BureauMinScore cannot exceed BureauReferScore.", [nameof(BureauMinScore)]);
    }
}

public record LoanProductResponse(
    int Id, string Name, string? Description, decimal FirstLoanMonthlyRatePercent, decimal SubsequentLoanMonthlyRatePercent,
    decimal MonthlyServiceFee, bool CreditLifeOffered, decimal MinAmount, decimal MaxAmount, int MinTermMonths,
    int MaxTermMonths, decimal StressMarginPercent, int BureauMinScore, int BureauReferScore, bool IsActive,
    DateTime CreatedAt)
{
    public static LoanProductResponse From(LoanProduct p) =>
        new(p.Id, p.Name, p.Description, p.FirstLoanMonthlyRatePercent, p.SubsequentLoanMonthlyRatePercent,
            p.MonthlyServiceFee, p.CreditLifeOffered, p.MinAmount, p.MaxAmount, p.MinTermMonths, p.MaxTermMonths,
            p.StressMarginPercent, p.BureauMinScore, p.BureauReferScore, p.IsActive, p.CreatedAt);

    // Applicants see the terms they are offered, not the internal affordability policy.
    public LoanProductResponse ForApplicant() => this with { StressMarginPercent = 0, BureauMinScore = 0, BureauReferScore = 0 };
}
