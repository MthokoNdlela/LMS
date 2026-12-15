using System.ComponentModel.DataAnnotations;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services;
using LoanManagement.Api.Services.Nca;

namespace LoanManagement.Api.Dtos;

// ---- Model governance ----

public class ModelRequest
{
    [Required, StringLength(100)] public string Name { get; set; } = string.Empty;
    [Required] public List<ModelVariable> Variables { get; set; } = [];
    [Range(0d, 1000d)] public decimal BaseScore { get; set; }
    [Range(0d, 1000d)] public decimal CutOff { get; set; }
    [StringLength(1000)] public string? Notes { get; set; }
}

public class ModelApprovalRequest
{
    [Required] public ModelRole? Role { get; set; }
    [StringLength(500)] public string? Note { get; set; }
}

public record ModelResponse(
    int Id, string Name, int Version, string Label, ModelStatus Status, ModelRole Role, IReadOnlyList<ModelVariable> Variables,
    decimal BaseScore, decimal CutOff, string? Notes, string TestResultsJson, string Author, DateTime CreatedAt, string? Approver,
    DateTime? ApprovedAt, DateOnly? EffectiveFrom)
{
    public static ModelResponse From(ScoringModel m) =>
        new(m.Id, m.Name, m.Version, m.Label, m.Status, m.Role, ScoringEngine.ParseVariables(m.VariablesJson), m.BaseScore, m.CutOff,
            m.Notes, m.TestResultsJson, m.Author, m.CreatedAt, m.Approver, m.ApprovedAt, m.EffectiveFrom);
}

public record ModelCheckResponse(
    bool IsAcceptable, IReadOnlyList<string> Prohibited, IReadOnlyList<string> Proxies, IReadOnlyList<string> Unknown,
    IReadOnlyList<string> Duplicates)
{
    public static ModelCheckResponse From(VariableCheck c) => new(c.IsAcceptable, c.Prohibited, c.Proxies, c.Unknown, c.Duplicates);
}

public record FeatureResponse(string Name, string Description);

public record ChallengerSummary(
    int ModelId, string Model, int Applications, int WouldApprove, int LiveApproved, int Disagreements, decimal AverageScore);

public record MonitoringResponse(
    DateTime From, DateTime To, int Decisions, IReadOnlyList<GroupStat> Groups, IReadOnlyList<ChallengerSummary> Challengers,
    string Method);

// ---- Templates ----

public class TemplateRequest
{
    [Required] public TemplateType? Type { get; set; }
    [Required, StringLength(10)] public string Language { get; set; } = "en";
    [Required, StringLength(100)] public string Name { get; set; } = string.Empty;
    [Required] public string Body { get; set; } = string.Empty;
}

public class TemplateApprovalRequest
{
    // One entry for each item of the plain language checklist, all of which must be true.
    [Required] public bool[] PlainLanguage { get; set; } = [];
    [Required] public DateOnly? EffectiveFrom { get; set; }
    [StringLength(1000)] public string? Note { get; set; }
}

public record TemplateResponse(
    int Id, TemplateType Type, string Language, int Version, string Name, string Body, TemplateStatus Status, DateOnly? EffectiveFrom,
    IReadOnlyList<ClauseHit> ClauseHits, string CreatedBy, DateTime CreatedAt, string? ReviewedBy, DateTime? ReviewedAt,
    string? ReviewNote, DateOnly? ReviewDue, bool ReviewOverdue)
{
    public static TemplateResponse From(DocumentTemplate t, int reviewIntervalDays, DateOnly today)
    {
        DateOnly? due = t.ReviewedAt is { } r ? DateOnly.FromDateTime(r).AddDays(reviewIntervalDays) : null;
        return new(t.Id, t.Type, t.Language, t.Version, t.Name, t.Body, t.Status, t.EffectiveFrom,
            EvidenceJson.Read<List<ClauseHit>>(t.ClauseScanJson) ?? [], t.CreatedBy, t.CreatedAt, t.ReviewedBy, t.ReviewedAt,
            t.ReviewNote, due, t.Status == TemplateStatus.Approved && due is { } d && d < today);
    }
}

public record TemplateFieldsResponse(TemplateType Type, IReadOnlyList<string> Required, IReadOnlyList<string> Optional);

public class ScreenRequest
{
    [Required] public string Text { get; set; } = string.Empty;
}

// ---- Reasons for refusal ----

public class ReasonRequestRequest
{
    [StringLength(100)] public string? Via { get; set; }
}

public class DeliverReasonRequest
{
    // Leave empty to send through the consumer's chosen channel; give a proof to record a delivery made another way.
    [StringLength(500)] public string? Proof { get; set; }
    public DeliveryChannel? Channel { get; set; }
}

public record ReasonRequestResponse(
    int Id, int LoanApplicationId, string ApplicationNumber, string CustomerName, DateTime RequestedAt, string RequestedVia, DateOnly DueOn,
    ReasonRequestStatus Status, string? DominantReasonCode, string? PlainReason, string? LetterText, DateTime? LetterAt,
    DateTime? DeliveredAt, DeliveryChannel? DeliveredVia, string? DeliveryProof, string? HandledBy, bool Overdue, bool DueSoon,
    double? DaysTaken)
{
    public static ReasonRequestResponse From(ReasonRequest r, bool includeLetter, DateOnly today, string language = "en")
    {
        var app = r.LoanApplication;
        return new(r.Id, r.LoanApplicationId, app.ApplicationNumber, $"{app.Customer.FirstName} {app.Customer.LastName}", r.RequestedAt,
            r.RequestedVia, r.DueOn, r.Status, r.DominantReasonCode, ReasonCatalogue.Plain(r.DominantReasonCode, language),
            includeLetter || r.Status == ReasonRequestStatus.Delivered ? r.LetterText : null, r.LetterAt, r.DeliveredAt, r.DeliveredVia,
            r.DeliveryProof, r.HandledBy, r.Status != ReasonRequestStatus.Delivered && r.DueOn < today,
            r.Status != ReasonRequestStatus.Delivered && r.DueOn >= today && r.DueOn.DayNumber - today.DayNumber <= 2,
            r.DeliveredAt is { } d ? Math.Round((d - r.RequestedAt).TotalDays, 1) : null);
    }
}

public record ReasonReportResponse(int Total, int Delivered, int Open, int Overdue, double? AverageDaysTaken, double? MaxDaysTaken);

// ---- Delivery ----

public record DeliveryResponse(
    int Id, int CustomerId, int? LoanApplicationId, string DocumentType, int DocumentId, string DocumentHash, DeliveryChannel Channel,
    DateTime SentAt, string Proof, string SentBy, bool IsReplacementCopy)
{
    public static DeliveryResponse From(DeliveryRecord d) =>
        new(d.Id, d.CustomerId, d.LoanApplicationId, d.DocumentType, d.DocumentId, d.DocumentHash, d.Channel, d.SentAt, d.Proof, d.SentBy,
            d.IsReplacementCopy);
}

public class NoticeAddressRequest
{
    [Required, StringLength(500)] public string Address { get; set; } = string.Empty;
    [Required] public AddressSource? Source { get; set; }
}

public record NoticeAddressResponse(int Id, int CustomerId, string Address, AddressSource Source, DateTime RecordedAt, string RecordedBy)
{
    public static NoticeAddressResponse From(NoticeAddress a) => new(a.Id, a.CustomerId, a.Address, a.Source, a.RecordedAt, a.RecordedBy);
}

public record SettlementResponse(int LoanId, string LoanNumber, decimal Value, decimal Principal, decimal InterestAndFeesDue, decimal UnearnedWaived);
