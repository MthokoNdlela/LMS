using LoanManagement.Api.Models;

namespace LoanManagement.Api.Services.Nca;

public record SettlementResult(
    decimal Value, decimal Principal, decimal InterestAndFeesDue, decimal UnearnedWaived,
    decimal AccruedInterest = 0m, decimal InitiationFeeOwed = 0m)
{
    public decimal Interest { get; init; }
    public decimal Fees { get; init; }
}

// Settlement as at any date (requirements 3.8 and 6.6): the unpaid principal, interest and fees up to that date, and
// the initiation fee that is owed from the day the agreement was made. Interest and the service fee on instalments
// that are not yet due are unearned and are not charged. Interest for the part of the current month that has already
// passed is accrued pro rata. (Regulation 40 on part months is an open point, Appendix E.)
public static class SettlementCalculator
{
    public static SettlementResult Calculate(IEnumerable<RepaymentSchedule> schedule, DateOnly asAt, DateOnly? loanStart = null)
    {
        var rows = schedule.OrderBy(s => s.InstallmentNumber).ToList();
        decimal principal = 0m, interest = 0m, fees = 0m, unearned = 0m, initiation = 0m;

        foreach (var s in rows)
        {
            principal += s.PrincipalDue - s.PrincipalPaid;
            if (s.DueDate <= asAt)
            {
                interest += s.InterestDue - s.InterestPaid;
                fees += s.FeesDue - s.FeesPaid;
            }
            else
            {
                var share = Math.Max(0m, s.InitiationFeeShare - s.FeesPaid);
                initiation += share;
                unearned += (s.InterestDue - s.InterestPaid) + (s.FeesDue - s.FeesPaid) - share;
            }
        }

        var accrued = AccruedInterest(rows, asAt, loanStart);
        var dueOnly = interest + fees;
        var value = principal + interest + fees + initiation + accrued;
        return new SettlementResult(Round(value), Round(principal), Round(dueOnly), Round(unearned - accrued), Round(accrued), Round(initiation))
        {
            Interest = Round(interest + accrued),
            Fees = Round(fees + initiation)
        };
    }

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    public static decimal AccruedInterest(IReadOnlyList<RepaymentSchedule> rows, DateOnly asAt, DateOnly? loanStart)
    {
        var next = rows.FirstOrDefault(r => r.DueDate > asAt && r.InterestPaid == 0m && r.InterestDue > 0m);
        if (next is null) return 0m;

        var previous = rows.LastOrDefault(r => r.InstallmentNumber < next.InstallmentNumber);
        var start = previous?.DueDate ?? loanStart ?? next.DueDate.AddMonths(-1);
        var periodDays = next.DueDate.DayNumber - start.DayNumber;
        var days = asAt.DayNumber - start.DayNumber;
        if (periodDays <= 0 || days <= 0) return 0m;
        return Math.Round(next.InterestDue * Math.Min(days, periodDays) / periodDays, 2, MidpointRounding.AwayFromZero);
    }

    // Prepares the schedule so a payment of exactly the settlement value clears it: unearned interest and service fees
    // are removed, and the interest accrued so far moves onto the first unpaid instalment.
    public static void Prepare(IList<RepaymentSchedule> schedule, DateOnly asAt, DateOnly? loanStart)
    {
        var rows = schedule.OrderBy(s => s.InstallmentNumber).ToList();
        var accrued = AccruedInterest(rows, asAt, loanStart);
        var first = true;
        foreach (var s in rows.Where(r => r.DueDate > asAt))
        {
            s.InterestDue = s.InterestPaid + (first && accrued > 0m && s.InterestPaid == 0m ? accrued : 0m);
            s.FeesDue = s.FeesPaid + Math.Max(0m, s.InitiationFeeShare - s.FeesPaid);
            if (s.InterestDue > s.InterestPaid) first = false;
        }
    }
}

public enum OverpaymentRule
{
    // A prepayment shortens the loan: the last instalments are reduced first.
    ReduceTerm = 1,
    // A prepayment lowers the next instalments and keeps the term.
    ReduceInstalment = 2
}

// Requirement 6.2. A payment is applied in the order the Act fixes (section 126): first due or unpaid interest, then
// due or unpaid fees and charges, then principal. Nothing in here lets a caller choose another order.
public static class AllocationEngine
{
    public static List<PaymentAllocation> Allocate(
        IEnumerable<RepaymentSchedule> schedule, decimal amount, DateOnly paymentDate, decimal monthlyRatePercent, OverpaymentRule rule)
    {
        var rows = schedule.OrderBy(s => s.InstallmentNumber).ToList();
        var dueRows = rows.Where(r => r.DueDate <= paymentDate).ToList();
        var futureRows = rows.Where(r => r.DueDate > paymentDate).ToList();
        var lines = rows.ToDictionary(r => r.InstallmentNumber, r => new PaymentAllocation { RepaymentSchedule = r });
        var remaining = amount;

        foreach (var r in dueRows)
        {
            var take = Math.Min(remaining, r.InterestDue - r.InterestPaid);
            if (take <= 0m) continue;
            r.InterestPaid += take; lines[r.InstallmentNumber].InterestAmount += take; remaining -= take;
        }
        foreach (var r in dueRows)
        {
            var take = Math.Min(remaining, r.FeesDue - r.FeesPaid);
            if (take <= 0m) continue;
            r.FeesPaid += take; lines[r.InstallmentNumber].FeesAmount += take; remaining -= take;
        }
        foreach (var r in dueRows)
        {
            var take = Math.Min(remaining, r.PrincipalDue - r.PrincipalPaid);
            if (take <= 0m) continue;
            r.PrincipalPaid += take; lines[r.InstallmentNumber].PrincipalAmount += take; remaining -= take;
        }

        // What is left is a prepayment of principal. It reduces the principal still to come, and the interest and
        // service fees that follow are recalculated on what is now owed.
        if (remaining > 0m && futureRows.Count > 0)
        {
            foreach (var r in rule == OverpaymentRule.ReduceTerm ? futureRows.AsEnumerable().Reverse() : futureRows)
            {
                var take = Math.Min(remaining, r.PrincipalDue - r.PrincipalPaid);
                if (take <= 0m) continue;
                r.PrincipalPaid += take; lines[r.InstallmentNumber].PrincipalAmount += take; remaining -= take;
            }
            Recalculate(rows, paymentDate, monthlyRatePercent);
        }

        foreach (var r in rows) UpdateStatus(r, paymentDate, lines[r.InstallmentNumber]);
        return lines.Values.Where(l => l.InterestAmount + l.FeesAmount + l.PrincipalAmount > 0m).ToList();
    }

    // Clears everything that is left on a schedule that was prepared for settlement.
    public static List<PaymentAllocation> Settle(IEnumerable<RepaymentSchedule> schedule, DateOnly paymentDate)
    {
        var allocations = new List<PaymentAllocation>();
        foreach (var r in schedule.OrderBy(s => s.InstallmentNumber))
        {
            var line = new PaymentAllocation
            {
                RepaymentSchedule = r, InterestAmount = r.InterestDue - r.InterestPaid, FeesAmount = r.FeesDue - r.FeesPaid,
                PrincipalAmount = r.PrincipalDue - r.PrincipalPaid
            };
            if (line.InterestAmount + line.FeesAmount + line.PrincipalAmount <= 0m) continue;
            r.InterestPaid = r.InterestDue; r.FeesPaid = r.FeesDue; r.PrincipalPaid = r.PrincipalDue;
            UpdateStatus(r, paymentDate, line);
            allocations.Add(line);
        }
        return allocations;
    }

    // Interest on each future instalment is the monthly rate on the principal still owed at that point. Once nothing is
    // owed, no further interest or service fee is charged (an unpaid initiation fee share is still owed).
    public static void Recalculate(IReadOnlyList<RepaymentSchedule> rows, DateOnly asAt, decimal monthlyRatePercent)
    {
        var arrearsPrincipal = rows.Where(r => r.DueDate <= asAt).Sum(r => r.PrincipalDue - r.PrincipalPaid);
        foreach (var r in rows.Where(r => r.DueDate > asAt))
        {
            if (r.InterestPaid > 0m) continue;
            var balance = arrearsPrincipal + rows.Where(x => x.InstallmentNumber >= r.InstallmentNumber).Sum(x => x.PrincipalDue - x.PrincipalPaid);
            if (balance <= 0m)
            {
                r.InterestDue = 0m;
                r.FeesDue = Math.Max(r.FeesPaid, r.InitiationFeeShare);
            }
            else
            {
                r.InterestDue = Math.Round(balance * monthlyRatePercent / 100m, 2, MidpointRounding.AwayFromZero);
            }
        }
    }

    private static void UpdateStatus(RepaymentSchedule r, DateOnly date, PaymentAllocation line)
    {
        if (line.InterestAmount + line.FeesAmount + line.PrincipalAmount > 0m) r.LastPaidDate = date;
        r.Status = r.Outstanding <= 0m ? InstallmentStatus.Paid
            : r.TotalPaid > 0m ? InstallmentStatus.PartiallyPaid : InstallmentStatus.Pending;
    }
}
