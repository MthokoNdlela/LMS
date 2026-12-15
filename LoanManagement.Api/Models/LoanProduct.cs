namespace LoanManagement.Api.Models;

// A short term credit product. The legal caps live in the regulatory parameter store; the product may only set
// its own rates, fees and limits at or below them, and every change is checked against the caps.
public class LoanProduct
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }

    public decimal FirstLoanMonthlyRatePercent { get; set; } = 5m;
    public decimal SubsequentLoanMonthlyRatePercent { get; set; } = 3m;
    public decimal MonthlyServiceFee { get; set; } = 60m;
    public bool CreditLifeOffered { get; set; }

    public decimal MinAmount { get; set; }
    public decimal MaxAmount { get; set; }
    public int MinTermMonths { get; set; } = 1;
    public int MaxTermMonths { get; set; }

    // The instalment is re-tested at this much more as a stress case.
    public decimal StressMarginPercent { get; set; } = 10m;
    public int BureauMinScore { get; set; } = 600;
    public int BureauReferScore { get; set; } = 650;

    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
