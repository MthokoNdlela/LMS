using LoanManagement.Api.Data;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services.Nca;
using Microsoft.EntityFrameworkCore;

namespace LoanManagement.Api.Services;

public record ScheduleRowSnapshot(
    int Number, DateOnly DueDate, decimal Principal, decimal Interest, decimal Fees, decimal InitiationShare);

// The schedule as it was signed. Payments are replayed against it whenever one is reversed or back dated.
public static class ScheduleSnapshot
{
    public static string Write(IEnumerable<RepaymentSchedule> rows) => EvidenceJson.Write(
        rows.OrderBy(r => r.InstallmentNumber)
            .Select(r => new ScheduleRowSnapshot(r.InstallmentNumber, r.DueDate, r.PrincipalDue, r.InterestDue, r.FeesDue, r.InitiationFeeShare)));

    public static void Restore(IEnumerable<RepaymentSchedule> rows, string json)
    {
        var snapshot = EvidenceJson.Read<List<ScheduleRowSnapshot>>(json) ?? [];
        foreach (var row in rows)
        {
            var s = snapshot.First(x => x.Number == row.InstallmentNumber);
            row.DueDate = s.DueDate; row.PrincipalDue = s.Principal; row.InterestDue = s.Interest; row.FeesDue = s.Fees;
            row.InitiationFeeShare = s.InitiationShare;
            row.PrincipalPaid = row.InterestPaid = row.FeesPaid = 0m;
            row.LastPaidDate = null;
            row.Status = InstallmentStatus.Pending;
        }
    }
}

public interface IPaymentService
{
    Task<ServiceResult<Payment>> RecordAsync(
        int loanId, decimal amount, DateOnly date, PaymentMethod method, string? reference, CancellationToken ct);

    Task<ServiceResult<Payment>> ReverseAsync(int paymentId, string reason, CancellationToken ct);
}

// Requirement 6.2. A payment is applied in the order the Act fixes: interest, then fees, then principal. A payment that
// is returned or reversed is taken out and the loan is recalculated from the schedule that was signed.
public class PaymentService(AppDbContext db, ICurrentUser user, IRegulatoryParameters parameters, LedgerService ledger) : IPaymentService
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    public async Task<ServiceResult<Payment>> RecordAsync(
        int loanId, decimal amount, DateOnly date, PaymentMethod method, string? reference, CancellationToken ct)
    {
        var loan = await db.Loans.Include(l => l.Schedule).FirstOrDefaultAsync(l => l.Id == loanId, ct);
        if (loan is null) return ServiceResult<Payment>.Fail("Loan does not exist.", 422);
        if (!LoanStates.AcceptsPayments(loan.Status)) return ServiceResult<Payment>.Fail($"Payments cannot be made on a {loan.Status} loan.");
        if (amount <= 0m || decimal.Round(amount, 2) != amount) return ServiceResult<Payment>.Fail("Amount must be positive with at most two decimal places.", 422);
        if (date > Today) return ServiceResult<Payment>.Fail("Payment date cannot be in the future.", 422);
        if (date < loan.DisbursementDate) return ServiceResult<Payment>.Fail("Payment date cannot be before the loan was disbursed.", 422);

        var settlement = SettlementCalculator.Calculate(loan.Schedule, date, loan.DisbursementDate);
        if (amount > settlement.Value)
            return ServiceResult<Payment>.Fail($"Amount exceeds the settlement value of {settlement.Value:0.00} on {date:yyyy-MM-dd}.", 422);

        var futureRows = loan.Schedule.Count(r => r.DueDate > date && r.PrincipalDue > r.PrincipalPaid);
        var settles = amount == settlement.Value;
        List<PaymentAllocation> allocations;
        if (settles)
        {
            SettlementCalculator.Prepare(loan.Schedule, date, loan.DisbursementDate);
            allocations = AllocationEngine.Settle(loan.Schedule, date);
        }
        else
        {
            allocations = AllocationEngine.Allocate(loan.Schedule, amount, date, loan.MonthlyInterestRatePercent, await RuleAsync(ct));
        }

        var payment = new Payment
        {
            Loan = loan, Amount = amount, PaymentDate = date, Method = method, Reference = reference?.Trim(), IsSettlement = settles,
            ReceivedBy = user.Username, Allocations = allocations
        };
        Totals(payment);
        db.Payments.Add(payment);
        LoanBalances.Refresh(loan);
        db.Audit("Payment.Received", payment,
            $"Loan {loan.LoanNumber}: {amount:0.00} (interest {payment.InterestAllocated:0.00}, fees {payment.FeesAllocated:0.00}, principal {payment.PrincipalAllocated:0.00})");

        if (loan.TotalOutstanding == 0m) Close(loan, date, payment, settles ? futureRows : 0);
        await db.SaveChangesAsync(ct);

        await ledger.SyncAsync(loan, Today, ct);
        await db.SaveChangesAsync(ct);
        return ServiceResult<Payment>.Success(payment);
    }

    public async Task<ServiceResult<Payment>> ReverseAsync(int paymentId, string reason, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(reason)) return ServiceResult<Payment>.Fail("A reason is required to reverse a payment.", 422);
        var payment = await db.Payments.Include(p => p.Loan).FirstOrDefaultAsync(p => p.Id == paymentId, ct);
        if (payment is null) return ServiceResult<Payment>.Fail("Payment does not exist.", 404);
        if (payment.IsReversed) return ServiceResult<Payment>.Fail("The payment has already been reversed.");

        var loan = await db.Loans.Include(l => l.Schedule).FirstAsync(l => l.Id == payment.LoanId, ct);
        if (await db.LoanTermVersions.AnyAsync(v => v.LoanId == loan.Id && v.Version > 1, ct))
            return ServiceResult<Payment>.Fail("This loan has been re-arranged. A payment on it needs a manual review before it can be reversed.");

        payment.ReversedAt = DateTime.UtcNow;
        payment.ReversalReason = reason.Trim();
        await ReplayAsync(loan, ct);
        db.Audit("Payment.Reversed", payment, $"Loan {loan.LoanNumber}: {payment.Amount:0.00} reversed", reason);
        await db.SaveChangesAsync(ct);

        await ledger.SyncAsync(loan, Today, ct);
        await db.SaveChangesAsync(ct);
        return ServiceResult<Payment>.Success(payment);
    }

    // Rebuilds every allocation from the signed schedule, applying the payments that stand in date order.
    public async Task ReplayAsync(Loan loan, CancellationToken ct)
    {
        var payments = await db.Payments.Include(p => p.Allocations).Where(p => p.LoanId == loan.Id).ToListAsync(ct);
        db.PaymentAllocations.RemoveRange(payments.SelectMany(p => p.Allocations));
        ScheduleSnapshot.Restore(loan.Schedule, loan.ScheduleBaseJson);
        var rule = await RuleAsync(ct);

        foreach (var p in payments.OrderBy(p => p.PaymentDate).ThenBy(p => p.Id))
        {
            p.Allocations = [];
            if (p.IsReversed) { Totals(p); continue; }

            if (p.IsSettlement)
            {
                SettlementCalculator.Prepare(loan.Schedule, p.PaymentDate, loan.DisbursementDate);
                p.Allocations = AllocationEngine.Settle(loan.Schedule, p.PaymentDate);
            }
            else
            {
                p.Allocations = AllocationEngine.Allocate(loan.Schedule, p.Amount, p.PaymentDate, loan.MonthlyInterestRatePercent, rule);
            }
            foreach (var a in p.Allocations) a.Payment = p;
            Totals(p);
        }

        LoanBalances.Refresh(loan);
        if (loan.Status == LoanStatus.Settled && loan.TotalOutstanding > 0m)
        {
            loan.Status = LoanStatus.Active;
            loan.ClosedOn = null;
            db.Audit("Loan.Reopened", loan, "A payment was reversed, so the loan is no longer settled.");
        }
        else if (loan.Status is LoanStatus.Active && loan.TotalOutstanding == 0m)
        {
            loan.Status = LoanStatus.Settled;
        }
    }

    private async Task<OverpaymentRule> RuleAsync(CancellationToken ct)
    {
        var value = (await parameters.GetAsync(ParameterKeys.OverpaymentRule, Today, ct))?.Value;
        return Enum.TryParse<OverpaymentRule>(value, true, out var rule) ? rule : OverpaymentRule.ReduceTerm;
    }

    private static void Totals(Payment p)
    {
        p.InterestAllocated = p.Allocations.Sum(a => a.InterestAmount);
        p.FeesAllocated = p.Allocations.Sum(a => a.FeesAmount);
        p.PrincipalAllocated = p.Allocations.Sum(a => a.PrincipalAmount);
    }

    // A loan that is fully paid is closed. When it was settled early, any premium for the months not run is owed back.
    private void Close(Loan loan, DateOnly date, Payment payment, int unusedMonths)
    {
        loan.Status = LoanStatus.Settled;
        loan.ClosedOn = date;
        db.Audit("Loan.Settled", loan, $"Fully repaid by payment of {payment.Amount:0.00}");

        var refund = Math.Round(unusedMonths * loan.InsurancePremium, 2);
        if (refund > 0m)
            db.StaffTasks.Add(new StaffTask
            {
                Kind = TaskKind.Refund, LoanId = loan.Id, Amount = refund, DueOn = date,
                Title = $"Refund unused credit life premium on {loan.LoanNumber}",
                Details = $"{unusedMonths} months of premium at {loan.InsurancePremium:0.00} were not used because the loan was settled early."
            });
    }
}
