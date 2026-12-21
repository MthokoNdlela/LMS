using System.Security.Cryptography;
using System.Text;
using System.Globalization;
using LoanManagement.Api.Data;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services.Nca;
using Microsoft.EntityFrameworkCore;

namespace LoanManagement.Api.Services;

public static class Hashing
{
    public static string Sha(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}

// Numbers for documents that are issued in sequence. A fake replaces this in tests.
public interface ISequences
{
    Task<string> NextAsync(string sequence, string prefix, CancellationToken ct);
}

public class SqlSequences(AppDbContext db) : ISequences
{
    public async Task<string> NextAsync(string sequence, string prefix, CancellationToken ct)
    {
        var values = await db.Database.SqlQueryRaw<int>($"SELECT NEXT VALUE FOR dbo.{sequence} AS [Value]").ToListAsync(ct);
        return $"{prefix}-{values[0]:D6}";
    }
}

public static class Money
{
    public static string Rand(long cents) => (cents / 100m).ToString("0.00", CultureInfo.InvariantCulture);
    public static string Rand(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);
}

// ---- 6.4 to 6.6 Statements, balance requests and settlement quotes ----

public class StatementService(
    AppDbContext db, LedgerService ledger, ISequences numbers, IDelivery delivery, IBusinessDays days,
    IRegulatoryParameters parameters, ICurrentUser user)
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    public static string BuildText(
        string title, string number, Loan loan, IReadOnlyList<LedgerEntry> entries, DateOnly start, DateOnly end, long opening, long closing,
        decimal arrears, bool duplicate)
    {
        var sb = new StringBuilder();
        if (loan.IsTest) sb.AppendLine("*** TEST DOCUMENT - sandbox mode, not a real account ***");
        sb.AppendLine(title);
        sb.AppendLine($"Reference: {number}{(duplicate ? " (DUPLICATE for the other consumer on the account)" : "")}");
        sb.AppendLine($"Consumer: {loan.Customer.FirstName} {loan.Customer.LastName}");
        sb.AppendLine($"Account: {loan.LoanNumber}");
        sb.AppendLine($"Period: {start:yyyy-MM-dd} to {end:yyyy-MM-dd}");
        sb.AppendLine($"Opening balance: R{Money.Rand(opening)}");
        foreach (var e in entries.Where(e => e.ValueDate >= start && e.ValueDate <= end).OrderBy(e => e.ValueDate).ThenBy(e => e.Id))
            sb.AppendLine($"{e.ValueDate:yyyy-MM-dd}  {e.Type,-18} {(e.Direction == LedgerDirection.Debit ? "Dr" : "Cr")}  R{Money.Rand(e.AmountCents)}  {e.Reference}");
        sb.AppendLine($"Closing balance: R{Money.Rand(closing)}");
        sb.AppendLine($"Arrears: R{Money.Rand(arrears)}");
        sb.AppendLine($"Interest rate: {loan.MonthlyInterestRatePercent:0.####}% a month");
        sb.AppendLine("If you dispute any entry, tell us and we will answer in writing.");
        return sb.ToString();
    }

    public static decimal Arrears(Loan loan, DateOnly asAt) =>
        loan.Schedule.Where(r => r.DueDate <= asAt).Sum(r => Math.Max(0m, r.Outstanding));

    private async Task<Loan?> LoadAsync(int loanId, CancellationToken ct) =>
        await db.Loans.Include(l => l.Customer).Include(l => l.Schedule).FirstOrDefaultAsync(l => l.Id == loanId, ct);

    public async Task<ServiceResult<Statement>> GenerateAsync(int loanId, DateOnly start, DateOnly end, bool duplicate, CancellationToken ct)
    {
        var loan = await LoadAsync(loanId, ct);
        if (loan is null) return ServiceResult<Statement>.Fail("Loan does not exist.", 404);
        if (end < start) return ServiceResult<Statement>.Fail("The period end cannot be before the start.", 422);

        await ledger.SyncAsync(loan, Today, ct);
        await db.SaveChangesAsync(ct);
        var entries = await ledger.EntriesAsync(loanId, ct);
        var opening = entries.Where(e => e.ValueDate < start).Sum(e => e.SignedCents);
        var closing = entries.Where(e => e.ValueDate <= end).Sum(e => e.SignedCents);

        // The opening balance must equal the closing balance of the statement before it, or the account has moved unexplained.
        var previous = await db.Statements.AsNoTracking().Where(s => s.LoanId == loanId && !s.IsDuplicate && s.PeriodEnd < start)
            .OrderByDescending(s => s.PeriodEnd).FirstOrDefaultAsync(ct);
        if (!duplicate && previous is not null && previous.ClosingCents != opening)
            return ServiceResult<Statement>.Fail(
                $"The opening balance R{Money.Rand(opening)} does not match the previous statement's closing balance R{Money.Rand(previous.ClosingCents)}. Investigate the ledger before issuing.");

        var number = await numbers.NextAsync(AppDbContext.StatementNumberSequence, "ST", ct);
        var text = BuildText("FORM 26 - STATEMENT OF ACCOUNT", number, loan, entries, start, end, opening, closing, Arrears(loan, end), duplicate);
        var statement = new Statement
        {
            StatementNumber = number, LoanId = loanId, PeriodStart = start, PeriodEnd = end, OpeningCents = opening, ClosingCents = closing,
            ArrearsAmount = Arrears(loan, end), Text = text, Hash = Hashing.Sha(text), TemplateVersion = "form26-v1", IsDuplicate = duplicate
        };
        db.Statements.Add(statement);
        db.Audit("Statement.Generated", statement, $"{number} for {loan.LoanNumber}, {start:yyyy-MM-dd} to {end:yyyy-MM-dd}");
        await db.SaveChangesAsync(ct);

        var record = await delivery.SendAsync(loan.Customer, null, "Statement", statement.Id, statement.Hash, $"Statement {number}", text, false, ct);
        statement.DeliveredAt = DateTime.UtcNow;
        statement.DeliveredVia = record.Channel;
        statement.DeliveryProof = record.Proof;
        await db.SaveChangesAsync(ct);
        return ServiceResult<Statement>.Success(statement);
    }

    // The statements that should have been issued by the date, including the period after the last one.
    public async Task<List<(Loan Loan, DateOnly Start, DateOnly End)>> DuePeriodsAsync(DateOnly asOf, CancellationToken ct)
    {
        var loans = await db.Loans.Include(l => l.Schedule).ToListAsync(ct);
        var result = new List<(Loan, DateOnly, DateOnly)>();
        foreach (var loan in loans.Where(l => l.Status != LoanStatus.Closed && l.DisbursementDate <= asOf))
        {
            var last = await db.Statements.AsNoTracking().Where(s => s.LoanId == loan.Id && !s.IsDuplicate)
                .OrderByDescending(s => s.PeriodEnd).Select(s => (DateOnly?)s.PeriodEnd).FirstOrDefaultAsync(ct);
            var start = last?.AddDays(1) ?? loan.DisbursementDate;
            var end = start.AddMonths(Math.Max(1, loan.StatementIntervalMonths)).AddDays(-1);
            if (end <= asOf) result.Add((loan, start, end));
        }
        return result;
    }

    // Issues every statement that is due. A period with no activity needs none (section 108).
    public async Task<(int Issued, int Skipped, List<string> Problems)> RunDueAsync(DateOnly asOf, CancellationToken ct)
    {
        int issued = 0, skipped = 0;
        var problems = new List<string>();
        foreach (var (loan, start, end) in await DuePeriodsAsync(asOf, ct))
        {
            var entries = await ledger.EntriesAsync(loan.Id, ct);
            var opening = entries.Where(e => e.ValueDate < start).Sum(e => e.SignedCents);
            if (!StatementRules.Required(entries.Count(e => e.ValueDate >= start && e.ValueDate <= end), opening)) { skipped++; continue; }
            var r = await GenerateAsync(loan.Id, start, end, false, ct);
            if (r.Ok) issued++; else problems.Add($"{loan.LoanNumber}: {r.Error}");
        }
        return (issued, skipped, problems);
    }

    public async Task<ServiceResult<Statement>> DuplicateAsync(int statementId, CancellationToken ct)
    {
        var original = await db.Statements.AsNoTracking().FirstOrDefaultAsync(s => s.Id == statementId, ct);
        if (original is null) return ServiceResult<Statement>.Fail("Statement does not exist.", 404);
        return await GenerateAsync(original.LoanId, original.PeriodStart, original.PeriodEnd, true, ct);
    }

    public async Task<ServiceResult<Loan>> SetIntervalAsync(int loanId, int months, DateOnly? agreedOn, CancellationToken ct)
    {
        var loan = await db.Loans.FirstOrDefaultAsync(l => l.Id == loanId, ct);
        if (loan is null) return ServiceResult<Loan>.Fail("Loan does not exist.", 404);
        var max = await parameters.GetIntAsync(ParameterKeys.StatementMaxIntervalMonths, Today, ct);
        var error = StatementRules.ValidateInterval(months, agreedOn, max <= 0 ? StatementRules.MaxIntervalMonths : max);
        if (error is not null) return ServiceResult<Loan>.Fail(error, 422);
        loan.StatementIntervalMonths = months;
        loan.StatementFrequencyAgreedOn = months > 1 ? agreedOn : null;
        db.Audit("Loan.StatementInterval", loan, $"Every {months} month(s)");
        await db.SaveChangesAsync(ct);
        return ServiceResult<Loan>.Success(loan);
    }

    // ---- 6.5 Balance and arrears statements on request ----

    public async Task<ServiceResult<BalanceRequest>> RequestBalanceAsync(
        int loanId, RequestChannel channel, DateOnly? from, DateOnly? to, bool oral, string? callNote, bool staffOverride, string? note, CancellationToken ct)
    {
        var loan = await LoadAsync(loanId, ct);
        if (loan is null) return ServiceResult<BalanceRequest>.Fail("Loan does not exist.", 404);
        if (oral && string.IsNullOrWhiteSpace(callNote)) return ServiceResult<BalanceRequest>.Fail("A call note is needed for a request made by phone.", 422);

        var today = Today;
        var f = from ?? loan.DisbursementDate;
        var t = to ?? today;
        var span = t.DayNumber - f.DayNumber;
        var business = await parameters.GetIntAsync(span > 365 ? ParameterKeys.BalanceStatementBusinessDaysLong : ParameterKeys.BalanceStatementBusinessDaysShort, today, ct);
        var repeatMonths = await parameters.GetIntAsync(ParameterKeys.RepeatStatementMonths, today, ct);

        var request = new BalanceRequest
        {
            LoanId = loanId, Channel = channel, PeriodFrom = f, PeriodTo = t, Oral = oral, CallNote = callNote?.Trim(), StaffOverride = staffOverride,
            Note = note?.Trim(), HandledBy = user.Username, DueOn = await days.AddAsync(today, business <= 0 ? 10 : business, ct)
        };

        var recent = await db.BalanceRequests.AsNoTracking()
            .AnyAsync(r => r.LoanId == loanId && r.Status == BalanceRequestStatus.Delivered && r.RequestedAt > DateTime.UtcNow.AddMonths(-Math.Max(1, repeatMonths)), ct);
        if (recent && !staffOverride)
        {
            request.Status = BalanceRequestStatus.NotRequired;
            request.Note = "A written balance was already sent within the repeat period. A fee may apply, or a staff member can override.";
        }
        db.BalanceRequests.Add(request);
        db.Audit("BalanceRequest.Received", request, $"{loan.LoanNumber} via {channel}{(oral ? " (oral)" : "")}");
        await db.SaveChangesAsync(ct);
        return ServiceResult<BalanceRequest>.Success(request);
    }

    public async Task<ServiceResult<BalanceRequest>> DeliverBalanceAsync(int requestId, CancellationToken ct)
    {
        var request = await db.BalanceRequests.Include(r => r.Loan).ThenInclude(l => l.Customer).Include(r => r.Loan.Schedule)
            .FirstOrDefaultAsync(r => r.Id == requestId, ct);
        if (request is null) return ServiceResult<BalanceRequest>.Fail("Request does not exist.", 404);
        if (request.Status != BalanceRequestStatus.Open) return ServiceResult<BalanceRequest>.Fail("This request is not open.");

        var loan = request.Loan;
        await ledger.SyncAsync(loan, Today, ct);
        await db.SaveChangesAsync(ct);
        var entries = await ledger.EntriesAsync(loan.Id, ct);
        var opening = entries.Where(e => e.ValueDate < request.PeriodFrom).Sum(e => e.SignedCents);
        var closing = entries.Where(e => e.ValueDate <= request.PeriodTo).Sum(e => e.SignedCents);
        request.Text = BuildText("BALANCE AND ARREARS STATEMENT", $"BR-{request.Id:D6}", loan, entries, request.PeriodFrom, request.PeriodTo,
            opening, closing, Arrears(loan, request.PeriodTo), false);

        var record = await delivery.SendAsync(loan.Customer, null, "BalanceStatement", request.Id, Hashing.Sha(request.Text), "Balance statement", request.Text, false, ct);
        request.Status = BalanceRequestStatus.Delivered;
        request.DeliveredAt = DateTime.UtcNow;
        request.DeliveryProof = record.Proof;
        db.Audit("BalanceRequest.Delivered", request, loan.LoanNumber);
        await db.SaveChangesAsync(ct);
        return ServiceResult<BalanceRequest>.Success(request);
    }

    // ---- 6.6 Settlement quotes: locked for the validity period once delivered ----

    public async Task<ServiceResult<SettlementQuote>> QuoteSettlementAsync(int loanId, CancellationToken ct, DateOnly? settlementDate = null)
    {
        var loan = await LoadAsync(loanId, ct);
        if (loan is null) return ServiceResult<SettlementQuote>.Fail("Loan does not exist.", 404);
        if (LoanStates.IsClosed(loan.Status)) return ServiceResult<SettlementQuote>.Fail("This loan is already closed.");

        var today = Today;
        var figuresAt = settlementDate ?? today;
        if (figuresAt < today) return ServiceResult<SettlementQuote>.Fail("The settlement date cannot be in the past.", 422);
        var s = SettlementCalculator.Calculate(loan.Schedule, figuresAt, loan.DisbursementDate);
        var issueDays = await parameters.GetIntAsync(ParameterKeys.SettlementIssueBusinessDays, today, ct);

        var open = await db.SettlementQuotes.Where(q => q.LoanId == loanId && q.Status == QuoteStatus.Open).ToListAsync(ct);
        foreach (var o in open.Where(o => o.DeliveredAt is null)) o.Status = QuoteStatus.Superseded;

        var number = await numbers.NextAsync(AppDbContext.SettlementQuoteNumberSequence, "SQ", ct);
        var quote = new SettlementQuote
        {
            QuoteNumber = number, LoanId = loanId, SettlementDate = figuresAt, DueBy = await days.AddAsync(today, issueDays <= 0 ? 5 : issueDays, ct),
            PrincipalCents = LedgerService.Cents(s.Principal), InterestCents = LedgerService.Cents(s.Interest), FeesCents = LedgerService.Cents(s.Fees),
            TotalCents = LedgerService.Cents(s.Value)
        };
        quote.Text = $"{(loan.IsTest ? "*** TEST DOCUMENT ***\n" : "")}SETTLEMENT STATEMENT {number}\nAccount: {loan.LoanNumber}\nConsumer: {loan.Customer.FirstName} {loan.Customer.LastName}\n" +
                     $"Figures as at: {figuresAt:yyyy-MM-dd}\nPrincipal: R{Money.Rand(quote.PrincipalCents)}\nInterest: R{Money.Rand(quote.InterestCents)}\nFees: R{Money.Rand(quote.FeesCents)}\n" +
                     $"Total to settle: R{Money.Rand(quote.TotalCents)}\nUnearned interest and fees waived: R{Money.Rand(s.UnearnedWaived)}\n";
        quote.Hash = Hashing.Sha(quote.Text);
        db.SettlementQuotes.Add(quote);
        db.Audit("SettlementQuote.Created", quote, $"{number} for {loan.LoanNumber}: R{Money.Rand(quote.TotalCents)}");
        await db.SaveChangesAsync(ct);
        return ServiceResult<SettlementQuote>.Success(quote);
    }

    public async Task<ServiceResult<SettlementQuote>> DeliverQuoteAsync(int quoteId, CancellationToken ct)
    {
        var quote = await db.SettlementQuotes.Include(q => q.Loan).ThenInclude(l => l.Customer).FirstOrDefaultAsync(q => q.Id == quoteId, ct);
        if (quote is null) return ServiceResult<SettlementQuote>.Fail("Quote does not exist.", 404);
        if (quote.Status != QuoteStatus.Open) return ServiceResult<SettlementQuote>.Fail("This quote is no longer open.");
        if (quote.DeliveredAt is not null) return ServiceResult<SettlementQuote>.Fail("This quote has already been delivered.");

        var validity = await parameters.GetIntAsync(ParameterKeys.SettlementValidityBusinessDays, Today, ct);
        var record = await delivery.SendAsync(quote.Loan.Customer, null, "SettlementQuote", quote.Id, quote.Hash, $"Settlement statement {quote.QuoteNumber}", quote.Text, false, ct);
        quote.DeliveredAt = DateTime.UtcNow;
        quote.DeliveryProof = record.Proof;
        quote.ValidUntil = await days.AddAsync(Today, validity <= 0 ? 5 : validity, ct);
        db.Audit("SettlementQuote.Delivered", quote, $"Locked until {quote.ValidUntil:yyyy-MM-dd}");
        await db.SaveChangesAsync(ct);
        return ServiceResult<SettlementQuote>.Success(quote);
    }

    // Paying the locked figure inside its window settles the loan, even if interest has accrued since. The payment is
    // dated on the day the figure was calculated, so the settlement value at that date is exactly what was quoted.
    public async Task<ServiceResult<SettlementQuote>> PayQuoteAsync(int quoteId, IPaymentService payments, CancellationToken ct)
    {
        var quote = await db.SettlementQuotes.FirstOrDefaultAsync(q => q.Id == quoteId, ct);
        if (quote is null) return ServiceResult<SettlementQuote>.Fail("Quote does not exist.", 404);
        if (quote.Status != QuoteStatus.Open || quote.DeliveredAt is null) return ServiceResult<SettlementQuote>.Fail("Only a delivered, open quote can be paid.");
        if (quote.ValidUntil is null || Today > quote.ValidUntil)
        {
            quote.Status = QuoteStatus.Expired;
            await db.SaveChangesAsync(ct);
            return ServiceResult<SettlementQuote>.Fail("The quote has expired. Ask for a new settlement statement.");
        }

        var paid = await payments.RecordAsync(quote.LoanId, quote.TotalCents / 100m, quote.SettlementDate, PaymentMethod.Eft, quote.QuoteNumber, ct);
        if (!paid.Ok) return ServiceResult<SettlementQuote>.Fail(paid.Error!, paid.Status);
        quote.Status = QuoteStatus.Honoured;
        db.Audit("SettlementQuote.Honoured", quote, quote.QuoteNumber);
        await db.SaveChangesAsync(ct);
        return ServiceResult<SettlementQuote>.Success(quote);
    }

    // The paid-up letter after a loan is settled (section 125).
    public async Task<ServiceResult<string>> PaidUpLetterAsync(int loanId, CancellationToken ct)
    {
        var loan = await db.Loans.Include(l => l.Customer).FirstOrDefaultAsync(l => l.Id == loanId, ct);
        if (loan is null) return ServiceResult<string>.Fail("Loan does not exist.", 404);
        if (loan.Status != LoanStatus.Settled && loan.Status != LoanStatus.Closed) return ServiceResult<string>.Fail("The loan is not paid up.");
        var text = $"PAID-UP LETTER\nAccount {loan.LoanNumber} for {loan.Customer.FirstName} {loan.Customer.LastName} was settled on {loan.ClosedOn:yyyy-MM-dd}. Nothing further is owed.";
        db.Audit("Loan.PaidUpLetter", loan, loan.LoanNumber);
        await db.SaveChangesAsync(ct);
        return ServiceResult<string>.Success(text);
    }
}
