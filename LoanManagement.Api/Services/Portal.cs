using System.Net;
using System.Text;
using LoanManagement.Api.Data;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services.Nca;
using Microsoft.EntityFrameworkCore;

namespace LoanManagement.Api.Services;

public record LoanSummaryView(
    int LoanId, string LoanNumber, LoanStatus Status, bool IsTest, decimal Principal, decimal TotalInterest, decimal TotalFees, decimal TotalInsurance,
    decimal TotalRepayable, decimal Balance, decimal Arrears, int DaysInArrears, decimal? NextInstalment, DateOnly? NextDueDate, decimal SettlementToday,
    int TermMonths, decimal MonthlyRatePercent, decimal MonthlyInstalment, bool CanPay, string? ArrearsMessage, bool HasDebitOrder, DateOnly AsOf);

public record ScheduleRowView(
    int Number, DateOnly DueDate, decimal Principal, decimal Interest, decimal Fees, decimal TotalDue, decimal Paid, decimal Outstanding, string Status, bool Overdue);

public record LibraryItemView(string Key, string Category, string Title, string Reference, DateTime Date, string? LoanNumber, bool IsCourtesyCopy, string? Note);

public record LibraryFile(string FileName, string ContentType, byte[] Content);

public record PortalRequestView(
    string Kind, int Id, string Reference, string Title, string Status, DateTime RequestedAt, DateOnly? DueOn, bool Overdue, string? LoanNumber, string Detail);

// What a library document is, whatever table it lives in.
public record LibraryDocument(
    string Key, string Category, string Title, string Reference, DateTime Date, string? LoanNumber, string DocumentType, int DocumentId, int? ApplicationId,
    string Text, string Hash, bool IsCourtesyCopy);

// ---- 10.9 The consumer's own account: loans, schedule, payments and documents. Everything is scoped to one customer. ----
public class PortalService(AppDbContext db, OnlinePaymentService online, ICurrentUser user)
{
    public const string FormatNote = "Downloads are print-friendly web pages (HTML), not PDF files. Open the file and use your browser to print it or save it as a PDF. They are free of charge.";

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    private Task<Loan?> LoadOwnAsync(int customerId, int loanId, CancellationToken ct) =>
        db.Loans.AsNoTracking().Include(l => l.Schedule).FirstOrDefaultAsync(l => l.Id == loanId && l.CustomerId == customerId, ct);

    // ---- Loans ----

    public async Task<List<LoanSummaryView>> LoansAsync(int customerId, CancellationToken ct)
    {
        var loans = await db.Loans.AsNoTracking().Include(l => l.Schedule).Where(l => l.CustomerId == customerId).OrderBy(l => l.Status == LoanStatus.Closed).ThenByDescending(l => l.CreatedAt).ToListAsync(ct);
        var authorised = (await db.PaymentAuthorisations.AsNoTracking().Where(a => a.CustomerId == customerId && a.Status == AuthorisationStatus.Active).Select(a => a.LoanId).ToListAsync(ct)).ToHashSet();
        return loans.Select(l => Summarise(l, authorised.Contains(l.Id), Today)).ToList();
    }

    public async Task<ServiceResult<LoanSummaryView>> LoanAsync(int customerId, int loanId, CancellationToken ct)
    {
        var loan = await LoadOwnAsync(customerId, loanId, ct);
        if (loan is null) return ServiceResult<LoanSummaryView>.Fail("Loan not found.", 404);
        var debit = await db.PaymentAuthorisations.AsNoTracking().AnyAsync(a => a.LoanId == loanId && a.Status == AuthorisationStatus.Active, ct);
        return ServiceResult<LoanSummaryView>.Success(Summarise(loan, debit, Today));
    }

    public static LoanSummaryView Summarise(Loan loan, bool hasDebitOrder, DateOnly asOf)
    {
        var insurance = loan.InsurancePremium * loan.Schedule.Count;
        var closed = LoanStates.IsClosed(loan.Status);
        var (arrears, days) = closed ? (0m, 0) : ArrearsCalculator.Calculate(loan.Schedule, asOf);
        var next = closed ? null : loan.Schedule.Where(r => r.Outstanding > 0m && r.DueDate >= asOf).OrderBy(r => r.DueDate).FirstOrDefault();
        var settlement = closed ? 0m : SettlementCalculator.Calculate(loan.Schedule, asOf, loan.DisbursementDate).Value;

        string? warning = arrears > 0m
            ? $"You are R{Money.Rand(arrears)} behind on your payments. Please pay as soon as you can. You can pay any amount, at any time, with no extra cost. " +
              "If you are struggling, contact us and we will talk about your options."
            : null;
        return new LoanSummaryView(
            loan.Id, loan.LoanNumber, loan.Status, loan.IsTest, loan.PrincipalAmount, loan.Schedule.Sum(r => r.InterestDue), loan.Schedule.Sum(r => r.FeesDue) - insurance,
            insurance, loan.Schedule.Sum(r => r.TotalDue), closed ? 0m : loan.TotalOutstanding, arrears, days, next?.Outstanding, next?.DueDate, settlement,
            loan.TermMonths, loan.MonthlyInterestRatePercent, loan.MonthlyInstallment, LoanStates.AcceptsPayments(loan.Status), warning, hasDebitOrder, asOf);
    }

    public async Task<ServiceResult<List<ScheduleRowView>>> ScheduleAsync(int customerId, int loanId, CancellationToken ct)
    {
        var loan = await LoadOwnAsync(customerId, loanId, ct);
        if (loan is null) return ServiceResult<List<ScheduleRowView>>.Fail("Loan not found.", 404);
        var today = Today;
        return ServiceResult<List<ScheduleRowView>>.Success(loan.Schedule.OrderBy(r => r.InstallmentNumber).Select(r => new ScheduleRowView(
            r.InstallmentNumber, r.DueDate, r.PrincipalDue, r.InterestDue, r.FeesDue, r.TotalDue, r.TotalPaid, r.Outstanding,
            r.Outstanding <= 0m ? "Paid" : r.TotalPaid > 0m ? "Part paid" : "Not paid yet", r.Outstanding > 0m && r.DueDate < today)).ToList());
    }

    // Each payment with how it was applied: interest first, then fees, then the amount borrowed.
    public Task<ServiceResult<List<PaymentHistoryRow>>> PaymentsAsync(int customerId, int loanId, CancellationToken ct) => online.HistoryAsync(customerId, loanId, ct);

    // ---- The document library ----

    public async Task<List<LibraryItemView>> DocumentsAsync(int customerId, CancellationToken ct) =>
        (await ListAsync(customerId, ct)).OrderByDescending(d => d.Date).Select(d => new LibraryItemView(
            d.Key, d.Category, d.Title, d.Reference, d.Date, d.LoanNumber, d.IsCourtesyCopy,
            d.IsCourtesyCopy ? InboxClassifier.CourtesyNote : null)).ToList();

    private async Task<List<LibraryDocument>> ListAsync(int customerId, CancellationToken ct) => await BuildAsync(customerId, null, ct);

    public async Task<LibraryDocument?> ResolveAsync(int customerId, string key, CancellationToken ct) => (await BuildAsync(customerId, key, ct)).FirstOrDefault();

    // Reads the library from the tables that hold each document. When a key is given only that one document is loaded in full.
    private async Task<List<LibraryDocument>> BuildAsync(int customerId, string? only, CancellationToken ct)
    {
        bool Wanted(string prefix) => only is null || only.StartsWith(prefix + "-", StringComparison.Ordinal);
        var wantedId = only is not null && int.TryParse(only[(only.IndexOf('-') + 1)..], out var parsedId) ? parsedId : -1;

        var loans = await db.Loans.AsNoTracking().Where(l => l.CustomerId == customerId).Select(l => new { l.Id, l.LoanNumber }).ToListAsync(ct);
        var numbers = loans.ToDictionary(l => l.Id, l => l.LoanNumber);
        var loanIds = numbers.Keys.ToList();
        var docs = new List<LibraryDocument>();

        if (Wanted("quotation"))
            foreach (var q in await db.Quotations.AsNoTracking().Where(q => q.LoanApplication.CustomerId == customerId && (only == null || q.Id == wantedId)).ToListAsync(ct))
                docs.Add(new($"quotation-{q.Id}", "Pre-agreement statement and quotation", $"Quotation {q.QuotationNumber}", q.QuotationNumber, q.PresentedAt, null,
                    "Quotation", q.Id, q.LoanApplicationId, q.DocumentText, q.DocumentHash, false));

        if (Wanted("agreement"))
            foreach (var a in await db.CreditAgreements.AsNoTracking().Where(a => a.LoanApplication.CustomerId == customerId && a.Status == AgreementStatus.Signed && (only == null || a.Id == wantedId)).ToListAsync(ct))
                docs.Add(new($"agreement-{a.Id}", "Credit agreement", $"Agreement {a.AgreementNumber}", a.AgreementNumber, a.SignedAt ?? a.CreatedAt, null,
                    Delivery.AgreementCopy, a.Id, a.LoanApplicationId, a.DocumentText, a.DocumentHash, false));

        if (Wanted("statement"))
            foreach (var s in await db.Statements.AsNoTracking().Where(s => loanIds.Contains(s.LoanId) && (only == null || s.Id == wantedId)).ToListAsync(ct))
                docs.Add(new($"statement-{s.Id}", "Statement of account (Form 26)", $"Statement {s.StatementNumber}{(s.IsDuplicate ? " (duplicate)" : "")}", s.StatementNumber, s.GeneratedAt,
                    numbers[s.LoanId], "Statement", s.Id, null, s.Text, s.Hash, false));

        if (Wanted("balance"))
            foreach (var b in await db.BalanceRequests.AsNoTracking().Where(b => loanIds.Contains(b.LoanId) && b.Status == BalanceRequestStatus.Delivered && b.Text != null && (only == null || b.Id == wantedId)).ToListAsync(ct))
                docs.Add(new($"balance-{b.Id}", "Balance statement", $"Balance statement {b.PeriodFrom:yyyy-MM-dd} to {b.PeriodTo:yyyy-MM-dd}", $"BR-{b.Id:D6}", b.DeliveredAt ?? b.RequestedAt,
                    numbers[b.LoanId], "BalanceStatement", b.Id, null, b.Text!, Hashing.Sha(b.Text!), false));

        if (Wanted("settlement"))
            foreach (var q in await db.SettlementQuotes.AsNoTracking().Where(q => loanIds.Contains(q.LoanId) && q.DeliveredAt != null && (only == null || q.Id == wantedId)).ToListAsync(ct))
                docs.Add(new($"settlement-{q.Id}", "Settlement statement", $"Settlement statement {q.QuoteNumber}", q.QuoteNumber, q.DeliveredAt!.Value, numbers[q.LoanId],
                    "SettlementQuote", q.Id, null, q.Text, q.Hash, false));

        if (Wanted("notice"))
            foreach (var n in await db.DefaultNotices.AsNoTracking().Where(n => loanIds.Contains(n.LoanId) && (only == null || n.Id == wantedId)).ToListAsync(ct))
                docs.Add(new($"notice-{n.Id}", "Notice (courtesy copy)", "Notice of default (courtesy copy)", $"NOTICE-{n.Id:D6}", n.CreatedAt, numbers[n.LoanId],
                    InboxClassifier.DefaultNoticeCopy, n.Id, null, n.Text, n.Hash, true));

        if (Wanted("change"))
            foreach (var c in await db.ChangeRequests.AsNoTracking().Where(c => loanIds.Contains(c.LoanId) && c.NoticeText != null && c.NoticeDeliveredAt != null && (only == null || c.Id == wantedId)).ToListAsync(ct))
                docs.Add(new($"change-{c.Id}", "Notice", "Notice of change", $"CHANGE-{c.Id:D6}", c.NoticeDeliveredAt!.Value, numbers[c.LoanId], "ChangeNotice", c.Id, null,
                    c.NoticeText!, Hashing.Sha(c.NoticeText!), false));

        // Other letters that were sent to the consumer and are in the inbox: paid-up letters, Form 27, reasons and payment notices.
        if (Wanted("message"))
        {
            var kinds = new[] { "PaidUpLetter", "Form27", "ReasonLetter", "PaymentNotice", "PayoutConfirmation" };
            foreach (var m in await db.InboxMessages.AsNoTracking().Where(m => m.CustomerId == customerId && m.DocumentType != null && kinds.Contains(m.DocumentType) && (only == null || m.Id == wantedId)).ToListAsync(ct))
            {
                var category = m.DocumentType switch
                {
                    "PaidUpLetter" => "Paid-up letter",
                    "Form27" => "Notice",
                    "ReasonLetter" => "Letter giving reasons",
                    "PayoutConfirmation" => "Confirmation",
                    _ => "Receipt"
                };
                docs.Add(new($"message-{m.Id}", category, m.Subject, $"MSG-{m.Id:D6}", m.CreatedAt, m.LoanId is { } id && numbers.TryGetValue(id, out var no) ? no : null,
                    m.DocumentType!, m.DocumentId ?? m.Id, null, m.Body, m.BodyHash, false));
            }
        }
        return docs;
    }

    // A free, print-friendly page for the document. Every download is written to the audit log.
    public async Task<ServiceResult<LibraryFile>> DownloadAsync(int customerId, string key, CancellationToken ct)
    {
        var doc = await ResolveAsync(customerId, key, ct);
        if (doc is null) return ServiceResult<LibraryFile>.Fail("Document not found.", 404);

        db.AuditRead("LibraryDocument", doc.DocumentId, $"{doc.DocumentType} {doc.Reference} downloaded by {user.Username}, free of charge");
        await db.SaveChangesAsync(ct);
        return ServiceResult<LibraryFile>.Success(new LibraryFile($"{doc.Reference}.html".Replace(' ', '-'), "text/html; charset=utf-8", Encoding.UTF8.GetBytes(PrintPage(doc))));
    }

    public static string PrintPage(LibraryDocument doc)
    {
        static string E(string s) => WebUtility.HtmlEncode(s);
        var banner = doc.IsCourtesyCopy
            ? $"<p><strong>COURTESY COPY.</strong> {E(InboxClassifier.CourtesyNote)}</p>"
            : string.Empty;
        return "<!doctype html><html lang=\"en\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">" +
               $"<title>{E(doc.Title)}</title><style>body{{font-family:Arial,Helvetica,sans-serif;max-width:46rem;margin:1.5rem auto;padding:0 1rem;line-height:1.5}}" +
               "pre{white-space:pre-wrap;font-family:inherit}footer{margin-top:2rem;font-size:.85rem;color:#444}</style></head><body>" +
               $"<h1>{E(doc.Title)}</h1>{banner}<pre>{E(doc.Text)}</pre>" +
               $"<footer>Reference {E(doc.Reference)}. Fingerprint (SHA-256) {E(doc.Hash)}. This copy is free of charge. It is a web page, not a PDF.</footer></body></html>";
    }
}
