namespace LoanManagement.Api.Models;

public class Customer
{
    public int Id { get; set; }
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string? Phone { get; set; }
    public DateOnly DateOfBirth { get; set; }
    public string NationalIdNumber { get; set; } = string.Empty;
    public string AddressLine1 { get; set; } = string.Empty;
    public string? AddressLine2 { get; set; }
    public string City { get; set; } = string.Empty;
    public string PostalCode { get; set; } = string.Empty;

    // First release: natural persons only.
    public bool IsNaturalPerson { get; set; } = true;
    public EmploymentStatus Employment { get; set; } = EmploymentStatus.Employed;
    public string? EmployerName { get; set; }

    // Chosen at sign-up and used for every document sent to the consumer.
    public string PreferredLanguage { get; set; } = "en";
    public DeliveryChannel PreferredDelivery { get; set; } = DeliveryChannel.Email;

    // Staff set these from Form 17.1, 17.2 and 19 notices; the customer's own declaration is kept on the application.
    // How a section 129 default notice must be delivered, as the consumer stated in writing (section 129(6)).
    public Section129Delivery Section129Delivery { get; set; } = Section129Delivery.NotSet;
    public DateOnly? Section129PreferenceOn { get; set; }
    public string? Section129Location { get; set; }

    // The email the consumer chose for notices. When empty, notices go to Email.
    public string? NoticeEmail { get; set; }

    public DebtReviewStatus DebtReviewStatus { get; set; } = DebtReviewStatus.None;
    public DateOnly? DebtReviewDate { get; set; }
    public DebtReviewSource? DebtReviewSource { get; set; }
    public string? DebtReviewReference { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAt { get; set; }

    public List<CustomerDocument> Documents { get; set; } = [];
    public List<IdentityVerification> IdentityVerifications { get; set; } = [];
    public List<LoanApplication> Applications { get; set; } = [];
    public List<Loan> Loans { get; set; } = [];
}
