using System.Security.Cryptography;
using System.Text;
using LoanManagement.Api.Data;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services.Nca;
using Microsoft.EntityFrameworkCore;

namespace LoanManagement.Api.Services;

public enum ScanVerdict
{
    Clean = 1,
    Infected = 2,
    Unscannable = 3
}

public record ScanResult(ScanVerdict Verdict, string? Detail, string Provider);

// The malware check on every uploaded file (requirement 10.3). A mock stands in until a real scanner is connected.
public interface IMalwareScanner
{
    string Name { get; }
    bool IsMock { get; }
    Task<ScanResult> ScanAsync(byte[] content, string fileName, CancellationToken ct);
}

// Rejects the standard EICAR test string and anything with embedded script markers. It is a stand-in and is never
// accepted as a real scan in production (see DocumentUploadService).
public class MockMalwareScanner : IMalwareScanner
{
    public const string Eicar = @"X5O!P%@AP[4\PZX54(P^)7CC)7}$EICAR-STANDARD-ANTIVIRUS-TEST-FILE!$H+H*";

    private static readonly string[] ScriptMarkers =
        ["<script", "javascript:", "vbscript:", "<?php", "<iframe", "onerror=", "/JavaScript", "/Launch"];

    public string Name => "Mock malware scanner";
    public bool IsMock => true;

    public Task<ScanResult> ScanAsync(byte[] content, string fileName, CancellationToken ct)
    {
        var text = Encoding.Latin1.GetString(content);
        if (text.Contains(Eicar, StringComparison.Ordinal)) return Task.FromResult(new ScanResult(ScanVerdict.Infected, "EICAR test signature", Name));
        var marker = ScriptMarkers.FirstOrDefault(m => text.Contains(m, StringComparison.OrdinalIgnoreCase));
        return Task.FromResult(marker is null
            ? new ScanResult(ScanVerdict.Clean, null, Name)
            : new ScanResult(ScanVerdict.Infected, $"Embedded script marker {marker}", Name));
    }
}

public record DocumentContentResult(CustomerDocument Document, byte[] Content);

// Real file upload for income evidence and other documents (requirement 10.3). Every attempt is recorded; a file
// that is the wrong type, too big, infected or could not be scanned is never stored.
public class DocumentUploadService(AppDbContext db, IMalwareScanner scanner, ILendingGate gate, ICurrentUser user, IChannelContext? channel = null)
{
    public const int MaxDocumentsPerCustomer = 50;

    public async Task<ServiceResult<CustomerDocument>> UploadAsync(
        int customerId, int? applicationId, DocumentType type, string fileName, string? claimedContentType, byte[] content, CancellationToken ct)
    {
        var safeName = UploadedFiles.SafeName(fileName);
        var sha = Convert.ToHexString(SHA256.HashData(content));

        async Task<ServiceResult<CustomerDocument>> Reject(UploadOutcome outcome, string message, int status, string? detail = null, string? provider = null)
        {
            var attempt = new DocumentUploadAttempt
            {
                CustomerId = customerId, LoanApplicationId = applicationId, FileName = safeName, ClaimedContentType = claimedContentType?[..Math.Min(100, claimedContentType.Length)],
                SizeBytes = content.Length, Sha256 = sha, Outcome = outcome, Detail = detail ?? message, ScanProvider = provider, UploadedBy = user.Username
            };
            db.DocumentUploadAttempts.Add(attempt);
            db.Audit("CustomerDocument.UploadRejected", attempt, $"{safeName}: {outcome}");
            await db.SaveChangesAsync(ct);
            return ServiceResult<CustomerDocument>.Fail(message, status);
        }

        if (channel is not null && ChannelPolicy.CheckUpload(channel.Channel) is { } channelError) return await Reject(UploadOutcome.NotAllowed, channelError, 422);
        if (type == DocumentType.SignedAgreement) return await Reject(UploadOutcome.NotAllowed, "That kind of document cannot be uploaded.", 422);
        if (content.Length == 0) return await Reject(UploadOutcome.Empty, "The file is empty.", 422);
        if (content.Length > UploadedFiles.MaxBytes)
            return await Reject(UploadOutcome.TooLarge, $"The file is larger than {UploadedFiles.MaxBytes / (1024 * 1024)} MB. Please send a smaller file.", 422);

        var sniffed = UploadedFiles.Sniff(content);
        if (sniffed is null || !UploadedFiles.ExtensionMatches(safeName, sniffed))
            return await Reject(UploadOutcome.WrongType, "We can only accept PDF, PNG or JPEG files, and the file name must match the file type.", 422);

        if (await db.CustomerDocuments.CountAsync(d => d.CustomerId == customerId && d.HasContent, ct) >= MaxDocumentsPerCustomer)
            return await Reject(UploadOutcome.NotAllowed, "There are too many documents on this profile. Please contact us.", 409);

        // A mock scan is not a real check. In production the upload is refused until a real scanner is connected.
        if (scanner.IsMock && !(await gate.EvaluateAsync(ct)).IsTest)
            return await Reject(UploadOutcome.Unscannable, "We cannot accept uploads at the moment. Please try again later or contact us.", 503,
                "No qualifying malware scanner is connected.", scanner.Name);

        ScanResult scan;
        try
        {
            scan = await scanner.ScanAsync(content, safeName, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            scan = new ScanResult(ScanVerdict.Unscannable, ex.GetType().Name, scanner.Name);
        }

        if (scan.Verdict == ScanVerdict.Infected)
            return await Reject(UploadOutcome.Infected, "We could not accept this file because it did not pass our safety check.", 422, scan.Detail, scan.Provider);
        if (scan.Verdict != ScanVerdict.Clean)
            return await Reject(UploadOutcome.Unscannable, "We could not check this file. Please try again, or send a different file.", 422, scan.Detail, scan.Provider);

        var document = new CustomerDocument
        {
            CustomerId = customerId, Type = type, FileName = safeName, ContentType = sniffed, StorageReference = "db:pending", HasContent = true,
            SizeBytes = content.Length, ContentHash = sha, ScanProvider = scan.Provider, ScannedAt = DateTime.UtcNow, LoanApplicationId = applicationId
        };
        db.CustomerDocuments.Add(document);
        await db.SaveChangesAsync(ct);

        document.StorageReference = $"db:customer-documents/{document.Id}";
        db.CustomerDocumentContents.Add(new CustomerDocumentContent { CustomerDocumentId = document.Id, Content = content });
        db.DocumentUploadAttempts.Add(new DocumentUploadAttempt
        {
            CustomerId = customerId, LoanApplicationId = applicationId, FileName = safeName, ClaimedContentType = claimedContentType?[..Math.Min(100, claimedContentType.Length)],
            SizeBytes = content.Length, Sha256 = sha, Outcome = UploadOutcome.Accepted, ScanProvider = scan.Provider, CustomerDocumentId = document.Id, UploadedBy = user.Username
        });
        db.Audit("CustomerDocument.Uploaded", document, $"{type}: {safeName}, {content.Length} bytes, sha256 {sha[..12]}, scanned by {scan.Provider}");

        // A finding is a question for a credit officer. The document is kept and nothing is declined.
        foreach (var finding in DocumentTamperRules.Check(content, sniffed, safeName, type))
        {
            var flag = new DocumentFlag { CustomerId = customerId, CustomerDocumentId = document.Id, LoanApplicationId = applicationId, Code = finding.Code, Detail = finding.Detail };
            db.DocumentFlags.Add(flag);
            db.Audit("DocumentFlag.Raised", flag, $"{finding.Code} on document {document.Id}");
        }
        await db.SaveChangesAsync(ct);
        return ServiceResult<CustomerDocument>.Success(document);
    }

    // The caller has already checked that the user may see this customer. Every download is logged.
    public async Task<ServiceResult<DocumentContentResult>> GetContentAsync(int customerId, int documentId, CancellationToken ct)
    {
        var document = await db.CustomerDocuments.AsNoTracking().FirstOrDefaultAsync(d => d.Id == documentId && d.CustomerId == customerId, ct);
        if (document is null || !document.HasContent) return ServiceResult<DocumentContentResult>.Fail("Document not found.", 404);
        var content = await db.CustomerDocumentContents.AsNoTracking().FirstOrDefaultAsync(c => c.CustomerDocumentId == documentId, ct);
        if (content is null) return ServiceResult<DocumentContentResult>.Fail("Document not found.", 404);

        db.AuditRead("CustomerDocument", document.Id, $"Downloaded by {user.Username}");
        await db.SaveChangesAsync(ct);
        return ServiceResult<DocumentContentResult>.Success(new DocumentContentResult(document, content.Content));
    }
}
