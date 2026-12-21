using System.Text;
using LoanManagement.Api.Models;

namespace LoanManagement.Api.Services.Nca;

public record TamperFinding(string Code, string Detail);

// ---- 10.13 Checks on an uploaded document for signs that it was changed or is not what it claims to be ----
//
// A finding never declines anyone. It raises a flag for a credit officer, who looks at the document and decides.
public static class DocumentTamperRules
{
    public const string ActiveContent = "ACTIVE_CONTENT";
    public const string EditingSoftware = "EDITING_SOFTWARE";
    public const string TypeMismatch = "TYPE_MISMATCH";
    public const string SizeAbnormal = "SIZE_ABNORMAL";

    // A PDF with these inside can run something when it is opened or can hide another file.
    private static readonly string[] PdfActive = ["/JavaScript", "/JS", "/Launch", "/OpenAction", "/EmbeddedFile", "/AA", "/RichMedia", "/SubmitForm"];

    // Programs for editing pictures. A payslip or bank statement made by one of these was probably altered.
    private static readonly string[] Editors =
        ["Photoshop", "GIMP", "Paint.NET", "Pixelmator", "Canva", "Affinity Photo", "PicsArt", "Snapseed", "Lightroom", "Corel PaintShop", "Acrobat Pro", "Foxit PhantomPDF", "PDFescape", "Sejda", "iLovePDF", "Smallpdf"];

    public static readonly DocumentType[] IncomeTypes =
        [DocumentType.Payslip, DocumentType.BankStatement, DocumentType.ProofOfIncome, DocumentType.FinancialStatement];

    public const int MinPdfBytes = 1000;
    public const int MinImageBytes = 2000;

    public static IReadOnlyList<TamperFinding> Check(byte[] content, string? sniffedType, string fileName, DocumentType type)
    {
        var findings = new List<TamperFinding>();
        var text = Encoding.Latin1.GetString(content);

        if (sniffedType is null || !UploadedFiles.ExtensionMatches(fileName, sniffedType))
            findings.Add(new(TypeMismatch, "The file name or type does not match what the file really is."));

        if (sniffedType == "application/pdf")
        {
            var found = PdfActive.Where(m => ContainsName(text, m)).ToList();
            if (found.Count > 0) findings.Add(new(ActiveContent, $"The PDF contains active content ({string.Join(", ", found)})."));
            if (content.Length < MinPdfBytes) findings.Add(new(SizeAbnormal, $"The PDF is only {content.Length} bytes, which is unusually small for a document."));
        }
        else if (sniffedType is "image/png" or "image/jpeg" && content.Length < MinImageBytes)
            findings.Add(new(SizeAbnormal, $"The picture is only {content.Length} bytes, which is unusually small for a photo or scan."));

        if (IncomeTypes.Contains(type) && Editors.FirstOrDefault(e => text.Contains(e, StringComparison.OrdinalIgnoreCase)) is { } editor)
            findings.Add(new(EditingSoftware, $"The file's metadata names an editing program ({editor}). Income documents normally come from a payroll or banking system."));

        return findings;
    }

    // "/JS" must not match "/JSON", and "/AA" must not match "/AAA"; a PDF name ends at a delimiter or space.
    private static bool ContainsName(string text, string name)
    {
        var from = 0;
        while (text.IndexOf(name, from, StringComparison.Ordinal) is var i and >= 0)
        {
            var end = i + name.Length;
            if (end >= text.Length || !char.IsLetterOrDigit(text[end])) return true;
            from = end;
        }
        return false;
    }
}
