namespace LoanManagement.Api.Models;

// ---- 10.1 The public website: pages with an approval workflow and a versioned archive ----

public enum SitePageKind
{
    // Advertising or solicitation. Hidden while the site is in holding mode.
    Marketing = 1,

    // Terms of use and the privacy notice. Plain language is encouraged but not enforced by a reading score.
    Legal = 2,

    // Who the company is and how to contact or complain to it. Shown in holding mode.
    CompanyInfo = 3
}

public enum PageVersionStatus
{
    Draft = 1,
    PendingApproval = 2,
    Published = 3,
    Superseded = 4,
    Rejected = 5
}

public class SitePage
{
    public int Id { get; set; }
    public string Slug { get; set; } = string.Empty;
    public SitePageKind Kind { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

// Each edit is a new version. The text of a version never changes; only its status moves on.
public class SitePageVersion
{
    public int Id { get; set; }
    public int SitePageId { get; set; }
    public int Version { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public string ContentHash { get; set; } = string.Empty;
    public PageVersionStatus Status { get; set; } = PageVersionStatus.Draft;

    // What the content check found when the version was saved, and the reading grade of the text.
    public string CheckJson { get; set; } = "[]";
    public decimal ReadingGrade { get; set; }

    public string Author { get; set; } = string.Empty;
    public int? AuthorUserId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? SubmittedAt { get; set; }
    public string? ReviewedBy { get; set; }
    public DateTime? ReviewedAt { get; set; }
    public string? ReviewNote { get; set; }
    public DateTime? PublishedAt { get; set; }
    public DateTime? SupersededAt { get; set; }
}
