using LoanManagement.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace LoanManagement.Api.Services;

// Lets the origination services be tested without a SQL Server sequence.
public interface INumbers
{
    Task<string> QuotationAsync(CancellationToken ct);
    Task<string> AgreementAsync(CancellationToken ct);
    Task<string> LoanAsync(CancellationToken ct);
    Task<string> ApplicationAsync(CancellationToken ct);
}

public class SqlNumbers(AppDbContext db) : INumbers
{
    public Task<string> ApplicationAsync(CancellationToken ct) => NumberGenerator.NextApplicationNumber(db, ct);
    public Task<string> QuotationAsync(CancellationToken ct) => NumberGenerator.NextQuotationNumber(db, ct);
    public Task<string> AgreementAsync(CancellationToken ct) => NumberGenerator.NextAgreementNumber(db, ct);
    public Task<string> LoanAsync(CancellationToken ct) => NumberGenerator.NextLoanNumber(db, ct);
}

public static class NumberGenerator
{
    private const string ApplicationSql = "SELECT NEXT VALUE FOR dbo.ApplicationNumberSeq AS [Value]";
    private const string LoanSql = "SELECT NEXT VALUE FOR dbo.LoanNumberSeq AS [Value]";
    private const string QuotationSql = "SELECT NEXT VALUE FOR dbo.QuotationNumberSeq AS [Value]";
    private const string AgreementSql = "SELECT NEXT VALUE FOR dbo.AgreementNumberSeq AS [Value]";

    public static Task<string> NextQuotationNumber(AppDbContext db, CancellationToken ct) =>
        Next(db, QuotationSql, "QT", ct);

    public static Task<string> NextAgreementNumber(AppDbContext db, CancellationToken ct) =>
        Next(db, AgreementSql, "AG", ct);

    public static Task<string> NextApplicationNumber(AppDbContext db, CancellationToken ct) =>
        Next(db, ApplicationSql, "APP", ct);

    public static Task<string> NextLoanNumber(AppDbContext db, CancellationToken ct) =>
        Next(db, LoanSql, "LN", ct);

    private static async Task<string> Next(AppDbContext db, string sql, string prefix, CancellationToken ct)
    {
        var values = await db.Database.SqlQueryRaw<int>(sql).ToListAsync(ct);
        return $"{prefix}-{values[0]:D6}";
    }
}

