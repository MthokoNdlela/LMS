namespace LoanManagement.Api.Models;

// ---- 10.11 The consumer's inbox ----

public enum InboxKind
{
    Document = 1,
    Statement = 2,
    Receipt = 3,
    Notice = 4,
    Reminder = 5,
    ArrearsMessage = 6,
    Marketing = 7,
    Confirmation = 8,
    Alert = 9
}

public enum InboxStatus
{
    Queued = 1,
    Sent = 2,
    Delivered = 3,
    Failed = 4
}

// Every document or message that goes to a consumer is kept here with when it was sent, delivered and read. The subject
// and body are fixed once stored; only the read time and the delivery status move on. One-time codes are never kept here.
public class InboxMessage
{
    public int Id { get; set; }
    public int CustomerId { get; set; }
    public Customer Customer { get; set; } = null!;
    public int? LoanId { get; set; }
    public InboxKind Kind { get; set; }
    public string Subject { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public string BodyHash { get; set; } = string.Empty;

    // True when the legally required copy goes another way (for example a section 129 notice by registered mail or
    // personal delivery). This copy is a courtesy and is never proof of delivery.
    public bool IsCourtesyCopy { get; set; }

    // True for a notice the law requires the company to deliver in a particular way.
    public bool IsRequiredNotice { get; set; }
    public string? RouteNote { get; set; }

    public string? DocumentType { get; set; }
    public int? DocumentId { get; set; }
    public string? DocumentHash { get; set; }

    public string? TemplateKey { get; set; }
    public int? TemplateVersion { get; set; }

    // Stops the same reminder being sent twice, for example when the daily job runs again.
    public string? DedupeKey { get; set; }

    public DeliveryChannel Channel { get; set; }
    public InboxStatus Status { get; set; } = InboxStatus.Queued;
    public string? Proof { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? SentAt { get; set; }
    public DateTime? DeliveredAt { get; set; }
    public DateTime? ReadAt { get; set; }
}

// A message that was stopped before it was sent, and why. Kept so a blocked attempt can be reviewed.
public class MessageBlock
{
    public int Id { get; set; }
    public int CustomerId { get; set; }
    public int? LoanId { get; set; }
    public string Key { get; set; } = string.Empty;
    public string TemplateType { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
    public string Excerpt { get; set; } = string.Empty;
    public DateTime At { get; set; } = DateTime.UtcNow;
    public string By { get; set; } = "system";
}
