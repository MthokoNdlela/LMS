using LoanManagement.Api.Data;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services.Nca;
using Microsoft.EntityFrameworkCore;

namespace LoanManagement.Api.Services;

public record IntegrityFailure(string Record, int Id, string Detail);

// Requirement 9.1: stored documents and communications are hashed when written. This recomputes each hash, so a
// change made outside the application (directly in the database) is found.
public class RecordIntegrityService(AppDbContext db)
{
    public async Task<List<IntegrityFailure>> VerifyAsync(CancellationToken ct)
    {
        var failures = new List<IntegrityFailure>();

        void Check(string record, int id, string label, string? text, string? hash)
        {
            if (string.IsNullOrEmpty(hash) || text is null) return;
            if (!string.Equals(Hashing.Sha(text), hash, StringComparison.OrdinalIgnoreCase))
                failures.Add(new IntegrityFailure(record, id, $"{label} no longer matches the hash stored when it was written."));
        }

        foreach (var x in await db.Quotations.AsNoTracking().Select(x => new { x.Id, x.QuotationNumber, x.DocumentText, x.DocumentHash }).ToListAsync(ct))
            Check("Quotation", x.Id, $"Quotation {x.QuotationNumber}", x.DocumentText, x.DocumentHash);
        foreach (var x in await db.CreditAgreements.AsNoTracking().Select(x => new { x.Id, x.AgreementNumber, x.DocumentText, x.DocumentHash }).ToListAsync(ct))
            Check("Agreement", x.Id, $"Agreement {x.AgreementNumber}", x.DocumentText, x.DocumentHash);
        foreach (var x in await db.Statements.AsNoTracking().Select(x => new { x.Id, x.StatementNumber, x.Text, x.Hash }).ToListAsync(ct))
            Check("Statement", x.Id, $"Statement {x.StatementNumber}", x.Text, x.Hash);
        foreach (var x in await db.DefaultNotices.AsNoTracking().Select(x => new { x.Id, x.Text, x.Hash }).ToListAsync(ct))
            Check("DefaultNotice", x.Id, $"Default notice {x.Id}", x.Text, x.Hash);
        foreach (var x in await db.SettlementQuotes.AsNoTracking().Select(x => new { x.Id, x.QuoteNumber, x.Text, x.Hash }).ToListAsync(ct))
            Check("SettlementQuote", x.Id, $"Settlement statement {x.QuoteNumber}", x.Text, x.Hash);
        foreach (var x in await db.ReasonRequests.AsNoTracking().Where(r => r.LetterHash != null).Select(x => new { x.Id, x.LetterText, x.LetterHash }).ToListAsync(ct))
            Check("ReasonLetter", x.Id, $"Reasons letter {x.Id}", x.LetterText, x.LetterHash);
        foreach (var x in await db.CommunicationSends.AsNoTracking().Select(x => new { x.Id, x.RenderedText, x.TextHash }).ToListAsync(ct))
            Check("Communication", x.Id, $"Message {x.Id}", x.RenderedText, x.TextHash);
        foreach (var x in await db.InboxMessages.AsNoTracking().Select(x => new { x.Id, x.Body, x.BodyHash }).ToListAsync(ct))
            Check("InboxMessage", x.Id, $"Inbox message {x.Id}", x.Body, x.BodyHash);

        return failures;
    }
}

public record PremisesView(Premises Premises, bool ReminderDue, string? Reminder);

// ---- 9.7 The registration certificate and the duty to display it ----

public class CertificateService(AppDbContext db, IRegulatoryParameters parameters, ICurrentUser user)
{
    public const long MaxBytes = 5_000_000;
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    // Checks the file's own signature as well as the name the sender gave it.
    public static string? FileError(string contentType, byte[] content)
    {
        if (content.Length == 0) return "The file is empty.";
        if (content.Length > MaxBytes) return $"The file is larger than {MaxBytes / 1_000_000} MB.";
        var isPdf = content.Length > 4 && content[0] == 0x25 && content[1] == 0x50 && content[2] == 0x44 && content[3] == 0x46;
        var isPng = content.Length > 8 && content[0] == 0x89 && content[1] == 0x50 && content[2] == 0x4E && content[3] == 0x47;
        var isJpeg = content.Length > 3 && content[0] == 0xFF && content[1] == 0xD8 && content[2] == 0xFF;
        var ok = contentType switch { "application/pdf" => isPdf, "image/png" => isPng, "image/jpeg" => isJpeg, _ => false };
        return ok ? null : "Upload the certificate as a PDF, PNG or JPEG file.";
    }

    public Task<RegistrationCertificate?> CurrentAsync(CancellationToken ct) =>
        db.RegistrationCertificates.AsNoTracking().OrderByDescending(c => c.Id).FirstOrDefaultAsync(ct);

    public async Task<ServiceResult<RegistrationCertificate>> UploadAsync(string fileName, string contentType, byte[] content, CancellationToken ct)
    {
        if (FileError(contentType, content) is { } error) return ServiceResult<RegistrationCertificate>.Fail(error, 422);
        var registration = await db.LendingRegistrations.AsNoTracking().FirstOrDefaultAsync(ct);
        if (string.IsNullOrWhiteSpace(registration?.RegistrationNumber))
            return ServiceResult<RegistrationCertificate>.Fail("Record the registration number first.", 422);

        var certificate = new RegistrationCertificate
        {
            RegistrationNumber = registration.RegistrationNumber, FileName = Path.GetFileName(fileName), ContentType = contentType, Content = content,
            SizeBytes = content.Length, ContentHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(content)), UploadedBy = user.Username
        };
        db.RegistrationCertificates.Add(certificate);
        db.Audit("Registration.CertificateStored", certificate, $"{certificate.FileName}; {certificate.RegistrationNumber}; {certificate.ContentHash[..12]}");
        await db.SaveChangesAsync(ct);
        return ServiceResult<RegistrationCertificate>.Success(certificate);
    }

    private async Task<int> CheckDaysAsync(CancellationToken ct) =>
        int.TryParse((await parameters.GetAsync(ParameterKeys.CertificateDisplayCheckDays, Today, ct))?.Value, out var days) && days > 0 ? days : 90;

    public async Task<List<PremisesView>> PremisesAsync(CancellationToken ct)
    {
        var current = await db.RegistrationCertificates.AsNoTracking().OrderByDescending(c => c.Id).Select(c => (int?)c.Id).FirstOrDefaultAsync(ct);
        var days = await CheckDaysAsync(ct);
        var number = (await db.LendingRegistrations.AsNoTracking().FirstOrDefaultAsync(ct))?.RegistrationNumber ?? "the registration certificate";

        return (await db.Premises.AsNoTracking().OrderBy(p => p.Name).ToListAsync(ct)).Select(p =>
        {
            var due = CertificateDisplay.ReminderDue(p, current, Today, days);
            return new PremisesView(p, due, due
                ? $"Display the certificate of registration ({number}) where customers can see it at {p.Name}. {(p.DisplayConfirmedOn is null ? "It has not been confirmed yet." : $"Last confirmed {p.DisplayConfirmedOn:yyyy-MM-dd}.")}"
                : null);
        }).ToList();
    }

    public async Task<ServiceResult<Premises>> AddPremisesAsync(string name, string address, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(address)) return ServiceResult<Premises>.Fail("Give the name and address of the premises.", 422);
        var premises = new Premises { Name = name.Trim(), Address = address.Trim() };
        db.Premises.Add(premises);
        db.Audit("Premises.Added", premises, premises.Name);
        await db.SaveChangesAsync(ct);
        return ServiceResult<Premises>.Success(premises);
    }

    public async Task<ServiceResult<Premises>> CloseAsync(int id, CancellationToken ct)
    {
        var premises = await db.Premises.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (premises is null) return ServiceResult<Premises>.Fail("Premises do not exist.", 404);
        premises.IsActive = false;
        db.Audit("Premises.Closed", premises, premises.Name);
        await db.SaveChangesAsync(ct);
        return ServiceResult<Premises>.Success(premises);
    }

    // Someone at the premises confirms the certificate is on display. The confirmation names the stored certificate.
    public async Task<ServiceResult<Premises>> ConfirmDisplayAsync(int id, CancellationToken ct)
    {
        var premises = await db.Premises.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (premises is null) return ServiceResult<Premises>.Fail("Premises do not exist.", 404);
        if (!premises.IsActive) return ServiceResult<Premises>.Fail("These premises are closed.");
        var certificate = await CurrentAsync(ct);
        if (certificate is null) return ServiceResult<Premises>.Fail("Store the certificate in the system first.", 422);

        premises.DisplayConfirmedOn = Today;
        premises.DisplayConfirmedBy = user.Username;
        premises.CertificateId = certificate.Id;
        db.Audit("Premises.DisplayConfirmed", premises, $"{premises.Name}; certificate {certificate.RegistrationNumber}");
        await db.SaveChangesAsync(ct);
        return ServiceResult<Premises>.Success(premises);
    }
}
