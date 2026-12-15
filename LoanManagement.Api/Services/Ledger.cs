using System.Security.Cryptography;
using System.Text;
using LoanManagement.Api.Data;
using LoanManagement.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace LoanManagement.Api.Services;

// An append-only account for each loan (requirement 6.1). It is kept in step with the schedule and the payments:
// anything that differs is corrected by a reversing entry or an adjustment, never by editing or deleting an entry.
public class LedgerService(AppDbContext db, ICurrentUser user)
{
    public static long Cents(decimal value) => (long)Math.Round(value * 100m, 0, MidpointRounding.AwayFromZero);

    public record Expected(
        string Key, LedgerType Type, LedgerComponent Component, LedgerDirection Direction, long Cents,
        DateOnly ValueDate, int? Installment, int? PaymentId, string Reference)
    {
        public long Signed => Direction == LedgerDirection.Debit ? Cents : -Cents;
    }

    // Debits are what the consumer owes (the amount lent, and interest and fees as they fall due). Credits are payments.
    public static List<Expected> Plan(Loan loan, IEnumerable<Payment> payments, DateOnly asOf)
    {
        var plan = new List<Expected>
        {
            new("DISB", LedgerType.Disbursement, LedgerComponent.Principal, LedgerDirection.Debit, Cents(loan.PrincipalAmount),
                loan.DisbursementDate, null, null, $"Loan {loan.LoanNumber} paid out")
        };

        foreach (var row in loan.Schedule.OrderBy(r => r.InstallmentNumber))
        {
            var interest = row.DueDate <= asOf ? row.InterestDue : row.InterestPaid;
            var fees = row.DueDate <= asOf ? row.FeesDue : row.FeesPaid;
            if (interest > 0m)
                plan.Add(new($"CHG:{row.InstallmentNumber}:I", LedgerType.Interest, LedgerComponent.Interest, LedgerDirection.Debit,
                    Cents(interest), row.DueDate, row.InstallmentNumber, null, $"Interest, instalment {row.InstallmentNumber}"));
            if (fees > 0m)
                plan.Add(new($"CHG:{row.InstallmentNumber}:F", LedgerType.ServiceFee, LedgerComponent.Fees, LedgerDirection.Debit,
                    Cents(fees), row.DueDate, row.InstallmentNumber, null, $"Fees, instalment {row.InstallmentNumber}"));
        }

        foreach (var p in payments.Where(p => !p.IsReversed))
        foreach (var a in p.Allocations)
        {
            var n = a.RepaymentSchedule.InstallmentNumber;
            void Add(string part, LedgerType type, LedgerComponent component, decimal amount)
            {
                if (amount > 0m)
                    plan.Add(new($"PAY:{p.Id}:{n}:{part}", type, component, LedgerDirection.Credit, Cents(amount),
                        p.PaymentDate, n, p.Id, $"Payment {p.Id}{(string.IsNullOrWhiteSpace(p.Reference) ? "" : " " + p.Reference)}"));
            }
            Add("I", LedgerType.PaymentInterest, LedgerComponent.Interest, a.InterestAmount);
            Add("F", LedgerType.PaymentFees, LedgerComponent.Fees, a.FeesAmount);
            Add("P", LedgerType.PaymentPrincipal, LedgerComponent.Principal, a.PrincipalAmount);
        }
        return plan;
    }

    public static string KeyOf(LedgerEntry e)
    {
        if (e.Type == LedgerType.Disbursement) return "DISB";
        var part = e.Component switch { LedgerComponent.Interest => "I", LedgerComponent.Fees => "F", _ => "P" };
        return e.PaymentId is not null ? $"PAY:{e.PaymentId}:{e.InstallmentNumber}:{part}" : $"CHG:{e.InstallmentNumber}:{part}";
    }

    public static string HashOf(LedgerEntry e, string previous) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
        $"{previous}|{e.LoanId}|{(int)e.Type}|{(int)e.Component}|{(int)e.Direction}|{e.AmountCents}|{e.ValueDate:yyyy-MM-dd}|" +
        $"{e.Reference}|{e.PaymentId}|{e.InstallmentNumber}|{e.ReversesEntryId}")));

    // Brings the ledger in line with the schedule and payments. Returns the number of entries posted.
    // The caller saves the changes.
    public async Task<int> SyncAsync(Loan loan, DateOnly asOf, CancellationToken ct)
    {
        var payments = await db.Payments.Include(p => p.Allocations).ThenInclude(a => a.RepaymentSchedule)
            .Where(p => p.LoanId == loan.Id).ToListAsync(ct);
        foreach (var p in db.ChangeTracker.Entries<Payment>().Where(e => e.Entity.LoanId == loan.Id && e.State == EntityState.Added))
            if (!payments.Contains(p.Entity)) payments.Add(p.Entity);
        if (loan.Id != 0 && loan.Schedule.Count == 0)
            loan.Schedule = await db.RepaymentSchedules.Where(r => r.LoanId == loan.Id).ToListAsync(ct);

        var existing = await db.LedgerEntries.Where(e => e.LoanId == loan.Id).OrderBy(e => e.Id).ToListAsync(ct);
        var reversed = existing.Where(e => e.ReversesEntryId is not null).Select(e => e.ReversesEntryId!.Value).ToHashSet();
        var net = existing.GroupBy(KeyOf).ToDictionary(g => g.Key, g => g.Sum(e => e.SignedCents));
        var expected = Plan(loan, payments, asOf).ToDictionary(x => x.Key);
        var previous = existing.LastOrDefault()?.Hash ?? string.Empty;
        var posted = 0;

        void Post(LedgerEntry entry)
        {
            entry.LoanId = loan.Id;
            entry.PostedBy = user.Username;
            entry.PostingDate = DateTime.UtcNow;
            entry.PreviousHash = previous;
            entry.Hash = HashOf(entry, previous);
            previous = entry.Hash;
            db.LedgerEntries.Add(entry);
            posted++;
        }

        foreach (var key in expected.Keys.Union(net.Keys).Order(StringComparer.Ordinal))
        {
            var want = expected.TryGetValue(key, out var x) ? x.Signed : 0L;
            var have = net.GetValueOrDefault(key);
            if (want == have) continue;

            if (want == 0L)
            {
                foreach (var original in existing.Where(e => KeyOf(e) == key && e.ReversesEntryId is null && !reversed.Contains(e.Id)))
                    Post(new LedgerEntry
                    {
                        Type = original.Type, Component = original.Component,
                        Direction = original.Direction == LedgerDirection.Debit ? LedgerDirection.Credit : LedgerDirection.Debit,
                        AmountCents = original.AmountCents, ValueDate = original.ValueDate, PaymentId = original.PaymentId,
                        InstallmentNumber = original.InstallmentNumber, ReversesEntryId = original.Id,
                        Reference = $"Reversal of entry {original.Id}: {original.Reference}"
                    });
                continue;
            }

            var difference = want - have;
            var template = x!;
            Post(new LedgerEntry
            {
                Type = template.Type, Component = template.Component,
                Direction = difference > 0 ? LedgerDirection.Debit : LedgerDirection.Credit,
                AmountCents = Math.Abs(difference), ValueDate = template.ValueDate, PaymentId = template.PaymentId,
                InstallmentNumber = template.Installment,
                Reference = have == 0L ? template.Reference : $"Adjustment: {template.Reference}"
            });
        }
        return posted;
    }

    public async Task<List<LedgerEntry>> EntriesAsync(int loanId, CancellationToken ct) =>
        await db.LedgerEntries.AsNoTracking().Where(e => e.LoanId == loanId).OrderBy(e => e.Id).ToListAsync(ct);

    public static long Balance(IEnumerable<LedgerEntry> entries) => entries.Sum(e => e.SignedCents);

    // Recomputes the hash chain; returns the first entry whose hash does not match, or null when the chain is intact.
    public static long? FirstBrokenEntry(IEnumerable<LedgerEntry> entries)
    {
        var previous = string.Empty;
        foreach (var e in entries.OrderBy(e => e.Id))
        {
            if (e.PreviousHash != previous || e.Hash != HashOf(e, previous)) return e.Id;
            previous = e.Hash;
        }
        return null;
    }
}
