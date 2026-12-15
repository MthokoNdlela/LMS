using LoanManagement.Api.Models;
using LoanManagement.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace LoanManagement.Api.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options, ICurrentUser currentUser) : DbContext(options)
{
    public const string ApplicationNumberSequence = "ApplicationNumberSeq";
    public const string LoanNumberSequence = "LoanNumberSeq";

    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<CustomerDocument> CustomerDocuments => Set<CustomerDocument>();
    public DbSet<LoanProduct> LoanProducts => Set<LoanProduct>();
    public DbSet<LoanApplication> LoanApplications => Set<LoanApplication>();
    public DbSet<AffordabilityAssessment> AffordabilityAssessments => Set<AffordabilityAssessment>();
    public DbSet<Loan> Loans => Set<Loan>();
    public DbSet<RepaymentSchedule> RepaymentSchedules => Set<RepaymentSchedule>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<PaymentAllocation> PaymentAllocations => Set<PaymentAllocation>();
    public DbSet<CollectionActivity> CollectionActivities => Set<CollectionActivity>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<LendingRegistration> LendingRegistrations => Set<LendingRegistration>();
    public DbSet<RegulatoryParameter> RegulatoryParameters => Set<RegulatoryParameter>();
    public DbSet<PublicHoliday> PublicHolidays => Set<PublicHoliday>();
    public DbSet<ComplianceObligation> ComplianceObligations => Set<ComplianceObligation>();
    public DbSet<IdentityVerification> IdentityVerifications => Set<IdentityVerification>();
    public DbSet<DecisionRecord> DecisionRecords => Set<DecisionRecord>();
    public DbSet<Quotation> Quotations => Set<Quotation>();
    public DbSet<UnderstandingCheck> UnderstandingChecks => Set<UnderstandingCheck>();
    public DbSet<CreditAgreement> CreditAgreements => Set<CreditAgreement>();
    public DbSet<ScoringModel> ScoringModels => Set<ScoringModel>();
    public DbSet<ChallengerRun> ChallengerRuns => Set<ChallengerRun>();
    public DbSet<DocumentTemplate> DocumentTemplates => Set<DocumentTemplate>();
    public DbSet<DeliveryRecord> DeliveryRecords => Set<DeliveryRecord>();
    public DbSet<NoticeAddress> NoticeAddresses => Set<NoticeAddress>();
    public DbSet<ReasonRequest> ReasonRequests => Set<ReasonRequest>();
    public const string QuotationNumberSequence = "QuotationNumberSeq";
    public const string AgreementNumberSequence = "AgreementNumberSeq";

    // The hash chain is built one writer at a time. This only covers a single API instance; running several
    // instances needs a database-level lock (for example sp_getapplock) around the chain insert.
    private static readonly SemaphoreSlim AuditChainLock = new(1, 1);

    private readonly List<(AuditLog Log, object? Entity)> _pendingAudit = [];

    // Queues an audit entry that is written in the same transaction as the next SaveChangesAsync,
    // after the entity has its database-generated Id.
    public void Audit(string action, object entity, string? details = null, string? reason = null)
    {
        _pendingAudit.Add((new AuditLog
        {
            Action = action,
            EntityType = entity.GetType().Name,
            Details = Truncate(details, 2000),
            Reason = Truncate(reason, 500)
        }, entity));
    }

    // Records that a sensitive record was viewed, with the purpose where one was given.
    public void AuditRead(string entityType, int entityId, string? reason = null)
    {
        _pendingAudit.Add((new AuditLog
        {
            Action = $"{entityType}.Viewed",
            EntityType = entityType,
            EntityId = entityId,
            IsRead = true,
            Reason = Truncate(reason, 500)
        }, null));
    }

    private static string? Truncate(string? value, int max) => value is not null && value.Length > max ? value[..max] : value;

    // Requirement 3.8: no code path may raise the principal of an existing loan. A top up or increase is a new
    // application that goes through the full assessment and decision pipeline.
    private void EnsureNoPrincipalIncrease()
    {
        foreach (var entry in ChangeTracker.Entries<Loan>().Where(e => e.State == EntityState.Modified))
        {
            var property = entry.Property(l => l.PrincipalAmount);
            if (property.IsModified && property.CurrentValue > property.OriginalValue)
                throw new InvalidOperationException(
                    "The principal of an existing loan cannot be increased. Create a replacement application so it is assessed again.");
        }
    }

    // Requirement 3.1: a loan can only exist for an application that has a completed affordability assessment.
    // This is enforced here, at the data layer, so no code path can skip it.
    private async Task EnsureLoansHaveAssessmentsAsync(CancellationToken ct)
    {
        foreach (var entry in ChangeTracker.Entries<Loan>().Where(e => e.State == EntityState.Added))
        {
            var application = entry.Entity.LoanApplication;
            var applicationId = entry.Entity.LoanApplicationId != 0 ? entry.Entity.LoanApplicationId : application?.Id ?? 0;

            var pending = ChangeTracker.Entries<AffordabilityAssessment>()
                .Any(e => e.State == EntityState.Added && (e.Entity.LoanApplication == application || (applicationId != 0 && e.Entity.LoanApplicationId == applicationId)));
            var stored = applicationId != 0 && await AffordabilityAssessments.AsNoTracking().AnyAsync(a => a.LoanApplicationId == applicationId, ct);

            if (!pending && !stored)
                throw new InvalidOperationException("A loan cannot be created without a completed affordability assessment.");
        }
    }

    public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        // Audit entries are append-only: nothing may edit or delete one.
        if (ChangeTracker.Entries<AuditLog>().Any(e => e.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Audit log entries cannot be changed or deleted.");

        await EnsureLoansHaveAssessmentsAsync(cancellationToken);
        EnsureNoPrincipalIncrease();

        if (_pendingAudit.Count == 0) return await base.SaveChangesAsync(cancellationToken);

        var pending = _pendingAudit.ToList();
        _pendingAudit.Clear();

        await AuditChainLock.WaitAsync(cancellationToken);
        try
        {
            await using var transaction = Database.CurrentTransaction is null
                ? await Database.BeginTransactionAsync(cancellationToken)
                : null;

            var result = await base.SaveChangesAsync(cancellationToken);

            var previousHash = await AuditLogs.AsNoTracking().OrderByDescending(a => a.Id)
                .Select(a => a.Hash).FirstOrDefaultAsync(cancellationToken) ?? string.Empty;

            foreach (var (log, entity) in pending)
            {
                log.Timestamp = DateTime.UtcNow;
                log.UserId = currentUser.UserId;
                log.Username = currentUser.Username;
                if (entity is not null) log.EntityId = Entry(entity).Property("Id").CurrentValue as int?;
                log.PreviousHash = previousHash;
                log.Hash = AuditHasher.Compute(log);
                previousHash = log.Hash;
                AuditLogs.Add(log);
            }
            await base.SaveChangesAsync(cancellationToken);

            if (transaction is not null) await transaction.CommitAsync(cancellationToken);
            return result;
        }
        finally
        {
            AuditChainLock.Release();
        }
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<Enum>().HaveConversion<string>().HaveMaxLength(30);
        configurationBuilder.Properties<decimal>().HavePrecision(18, 2);
        configurationBuilder.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();
        configurationBuilder.Properties<DateTime?>().HaveConversion<UtcDateTimeConverter>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasSequence<int>(ApplicationNumberSequence);
        modelBuilder.HasSequence<int>(LoanNumberSequence);
        modelBuilder.HasSequence<int>(QuotationNumberSequence);
        modelBuilder.HasSequence<int>(AgreementNumberSequence);

        modelBuilder.Entity<Customer>(e =>
        {
            e.Property(x => x.FirstName).HasMaxLength(100);
            e.Property(x => x.LastName).HasMaxLength(100);
            e.Property(x => x.Email).HasMaxLength(256);
            e.Property(x => x.Phone).HasMaxLength(30);
            e.Property(x => x.NationalIdNumber).HasMaxLength(30);
            e.Property(x => x.AddressLine1).HasMaxLength(200);
            e.Property(x => x.AddressLine2).HasMaxLength(200);
            e.Property(x => x.City).HasMaxLength(100);
            e.Property(x => x.PostalCode).HasMaxLength(20);
            e.Property(x => x.EmployerName).HasMaxLength(200);
            e.Property(x => x.PreferredLanguage).HasMaxLength(10).HasDefaultValue("en");
            e.Property(x => x.DebtReviewReference).HasMaxLength(100);
            e.HasIndex(x => x.Email).IsUnique();
            e.HasIndex(x => x.NationalIdNumber).IsUnique();
        });

        modelBuilder.Entity<IdentityVerification>(e =>
        {
            e.Property(x => x.Method).HasMaxLength(100);
            e.Property(x => x.VerifiedBy).HasMaxLength(100);
            e.Property(x => x.Notes).HasMaxLength(500);
            e.HasOne(x => x.Customer).WithMany(c => c.IdentityVerifications)
                .HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.CustomerId, x.VerifiedAt });
        });

        modelBuilder.Entity<CustomerDocument>(e =>
        {
            e.Property(x => x.FileName).HasMaxLength(260);
            e.Property(x => x.ContentType).HasMaxLength(100);
            e.Property(x => x.StorageReference).HasMaxLength(500);
            e.Property(x => x.ReviewNotes).HasMaxLength(500);
            e.Property(x => x.ReviewedBy).HasMaxLength(100);
            e.HasOne(x => x.Customer).WithMany(c => c.Documents)
                .HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.CustomerId, x.Type });
        });

        modelBuilder.Entity<LoanProduct>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.Description).HasMaxLength(500);
            e.Property(x => x.BureauMinScore).HasDefaultValue(600);
            e.Property(x => x.BureauReferScore).HasDefaultValue(650);
            e.HasIndex(x => x.Name).IsUnique();
            e.HasData(new LoanProduct
            {
                Id = 1,
                Name = "Short Term Loan",
                Description = "Short term credit of up to R8 000 over at most six months.",
                FirstLoanMonthlyRatePercent = 5m,
                SubsequentLoanMonthlyRatePercent = 3m,
                MonthlyServiceFee = 60m,
                CreditLifeOffered = false,
                MinAmount = 500m,
                MaxAmount = 8000m,
                MinTermMonths = 1,
                MaxTermMonths = 6,
                StressMarginPercent = 10m,
                IsActive = true,
                CreatedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)
            });
        });

        modelBuilder.Entity<LoanApplication>(e =>
        {
            e.Property(x => x.ApplicationNumber).HasMaxLength(30);
            e.Property(x => x.Purpose).HasMaxLength(500);
            e.Property(x => x.DecidedBy).HasMaxLength(100);
            e.Property(x => x.DecisionReason).HasMaxLength(1000);
            e.Property(x => x.DecisionReasonCode).HasMaxLength(50);
            e.Property(x => x.DeclarationVersion).HasMaxLength(30);
            e.Property(x => x.PayPeriodIncomesJson).HasMaxLength(500);
            e.Property(x => x.BusinessBasis).HasMaxLength(1000);
            e.HasIndex(x => x.ApplicationNumber).IsUnique();
            e.HasIndex(x => new { x.CustomerId, x.Status });
            e.HasOne(x => x.Customer).WithMany(c => c.Applications)
                .HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.LoanProduct).WithMany()
                .HasForeignKey(x => x.LoanProductId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<AffordabilityAssessment>(e =>
        {
            e.Property(x => x.Notes).HasMaxLength(1000);
            e.Property(x => x.AssessedBy).HasMaxLength(100);
            e.Property(x => x.RuleVersion).HasMaxLength(30);
            e.Property(x => x.ObligationsSource).HasMaxLength(100);
            e.Property(x => x.LowerExpensesReason).HasMaxLength(500);
            e.Property(x => x.BureauReference).HasMaxLength(30);
            e.Property(x => x.ReasonCodes).HasMaxLength(500);
            e.Property(x => x.Messages).HasMaxLength(2000);
            e.HasOne(x => x.LoanApplication).WithMany(a => a.Assessments)
                .HasForeignKey(x => x.LoanApplicationId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<DecisionRecord>(e =>
        {
            e.Property(x => x.DecidedBy).HasMaxLength(100);
            e.Property(x => x.RuleVersion).HasMaxLength(30);
            e.Property(x => x.DominantReasonCode).HasMaxLength(50);
            e.Property(x => x.DominantReason).HasMaxLength(500);
            e.Property(x => x.ModelVersion).HasMaxLength(100);
            e.Property(x => x.ModelScore).HasPrecision(9, 2);
            e.Property(x => x.Reason).HasMaxLength(1000);
            e.HasIndex(x => new { x.LoanApplicationId, x.DecidedAt });
            e.HasOne(x => x.LoanApplication).WithMany(a => a.Decisions)
                .HasForeignKey(x => x.LoanApplicationId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Quotation>(e =>
        {
            e.Property(x => x.QuotationNumber).HasMaxLength(30);
            e.Property(x => x.PricingRuleVersion).HasMaxLength(30);
            e.Property(x => x.Language).HasMaxLength(10);
            e.Property(x => x.RegistrationNumber).HasMaxLength(50);
            e.Property(x => x.DeliveryProof).HasMaxLength(500);
            e.Property(x => x.DocumentHash).HasMaxLength(64);
            e.Property(x => x.CreatedBy).HasMaxLength(100);
            e.Property(x => x.TemplateVersion).HasMaxLength(100);
            e.HasIndex(x => x.QuotationNumber).IsUnique();
            e.HasIndex(x => new { x.LoanApplicationId, x.Status });
            e.HasOne(x => x.LoanApplication).WithMany(a => a.Quotations)
                .HasForeignKey(x => x.LoanApplicationId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<UnderstandingCheck>(e =>
        {
            e.Property(x => x.ReviewedBy).HasMaxLength(100);
            e.Property(x => x.ReviewNote).HasMaxLength(1000);
            e.HasOne(x => x.LoanApplication).WithMany()
                .HasForeignKey(x => x.LoanApplicationId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Quotation).WithMany()
                .HasForeignKey(x => x.QuotationId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => x.QuotationId);
        });

        modelBuilder.Entity<ScoringModel>(e =>
        {
            e.Ignore(x => x.Label);
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.Notes).HasMaxLength(1000);
            e.Property(x => x.Author).HasMaxLength(100);
            e.Property(x => x.Approver).HasMaxLength(100);
            e.Property(x => x.BaseScore).HasPrecision(9, 2);
            e.Property(x => x.CutOff).HasPrecision(9, 2);
            e.HasIndex(x => new { x.Name, x.Version }).IsUnique();
        });

        modelBuilder.Entity<ChallengerRun>(e =>
        {
            e.Property(x => x.Score).HasPrecision(9, 2);
            e.HasIndex(x => new { x.ScoringModelId, x.RunAt });
            e.HasOne(x => x.LoanApplication).WithMany()
                .HasForeignKey(x => x.LoanApplicationId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.ScoringModel).WithMany()
                .HasForeignKey(x => x.ScoringModelId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<DocumentTemplate>(e =>
        {
            e.Property(x => x.Language).HasMaxLength(10);
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.CreatedBy).HasMaxLength(100);
            e.Property(x => x.ReviewedBy).HasMaxLength(100);
            e.Property(x => x.ReviewNote).HasMaxLength(1000);
            e.HasIndex(x => new { x.Type, x.Language, x.Version }).IsUnique();
        });

        modelBuilder.Entity<DeliveryRecord>(e =>
        {
            e.Property(x => x.DocumentType).HasMaxLength(50);
            e.Property(x => x.DocumentHash).HasMaxLength(64);
            e.Property(x => x.Proof).HasMaxLength(500);
            e.Property(x => x.SentBy).HasMaxLength(100);
            e.HasIndex(x => new { x.CustomerId, x.SentAt });
            e.HasIndex(x => new { x.DocumentType, x.DocumentId });
            e.HasOne(x => x.Customer).WithMany()
                .HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<NoticeAddress>(e =>
        {
            e.Property(x => x.Address).HasMaxLength(500);
            e.Property(x => x.RecordedBy).HasMaxLength(100);
            e.HasIndex(x => new { x.CustomerId, x.RecordedAt });
            e.HasOne(x => x.Customer).WithMany()
                .HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ReasonRequest>(e =>
        {
            e.Property(x => x.RequestedVia).HasMaxLength(100);
            e.Property(x => x.DominantReasonCode).HasMaxLength(50);
            e.Property(x => x.LetterHash).HasMaxLength(64);
            e.Property(x => x.TemplateVersion).HasMaxLength(100);
            e.Property(x => x.DeliveryProof).HasMaxLength(500);
            e.Property(x => x.HandledBy).HasMaxLength(100);
            e.HasIndex(x => new { x.Status, x.DueOn });
            e.HasOne(x => x.LoanApplication).WithMany()
                .HasForeignKey(x => x.LoanApplicationId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<CreditAgreement>(e =>
        {
            e.Property(x => x.AgreementNumber).HasMaxLength(30);
            e.Property(x => x.Language).HasMaxLength(10);
            e.Property(x => x.TemplateVersion).HasMaxLength(100);
            e.Property(x => x.DocumentHash).HasMaxLength(64);
            e.Property(x => x.SignedBy).HasMaxLength(100);
            e.Property(x => x.SignatureReference).HasMaxLength(100);
            e.Property(x => x.CreatedBy).HasMaxLength(100);
            e.HasIndex(x => x.AgreementNumber).IsUnique();
            e.HasIndex(x => x.QuotationId);
            e.HasOne(x => x.LoanApplication).WithMany()
                .HasForeignKey(x => x.LoanApplicationId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Quotation).WithMany()
                .HasForeignKey(x => x.QuotationId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Loan>(e =>
        {
            e.Property(x => x.LoanNumber).HasMaxLength(30);
            e.Property(x => x.RowVersion).IsRowVersion();
            e.Ignore(x => x.TotalOutstanding);
            e.HasIndex(x => x.LoanNumber).IsUnique();
            e.HasIndex(x => new { x.CustomerId, x.Status });
            e.HasOne(x => x.LoanApplication).WithOne(a => a.Loan)
                .HasForeignKey<Loan>(x => x.LoanApplicationId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Customer).WithMany(c => c.Loans)
                .HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.LoanProduct).WithMany()
                .HasForeignKey(x => x.LoanProductId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<RepaymentSchedule>(e =>
        {
            e.Ignore(x => x.TotalDue);
            e.Ignore(x => x.TotalPaid);
            e.Ignore(x => x.Outstanding);
            e.HasIndex(x => new { x.LoanId, x.InstallmentNumber }).IsUnique();
            e.HasIndex(x => new { x.DueDate, x.Status });
            e.HasOne(x => x.Loan).WithMany(l => l.Schedule)
                .HasForeignKey(x => x.LoanId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Payment>(e =>
        {
            e.Property(x => x.Reference).HasMaxLength(100);
            e.Property(x => x.ReceivedBy).HasMaxLength(100);
            e.HasIndex(x => new { x.LoanId, x.PaymentDate });
            e.HasOne(x => x.Loan).WithMany(l => l.Payments)
                .HasForeignKey(x => x.LoanId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<PaymentAllocation>(e =>
        {
            e.HasOne(x => x.Payment).WithMany(p => p.Allocations)
                .HasForeignKey(x => x.PaymentId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.RepaymentSchedule).WithMany()
                .HasForeignKey(x => x.RepaymentScheduleId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<CollectionActivity>(e =>
        {
            e.Property(x => x.Outcome).HasMaxLength(200);
            e.Property(x => x.Notes).HasMaxLength(1000);
            e.Property(x => x.CreatedBy).HasMaxLength(100);
            e.HasIndex(x => new { x.LoanId, x.ActivityDate });
            e.HasOne(x => x.Loan).WithMany(l => l.CollectionActivities)
                .HasForeignKey(x => x.LoanId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<AuditLog>(e =>
        {
            e.Property(x => x.Username).HasMaxLength(100);
            e.Property(x => x.Action).HasMaxLength(100);
            e.Property(x => x.EntityType).HasMaxLength(100);
            e.Property(x => x.Details).HasMaxLength(2000);
            e.Property(x => x.Reason).HasMaxLength(500);
            e.Property(x => x.PreviousHash).HasMaxLength(64);
            e.Property(x => x.Hash).HasMaxLength(64);
            e.HasIndex(x => new { x.EntityType, x.EntityId });
            e.HasIndex(x => x.Timestamp);
        });

        modelBuilder.Entity<LendingRegistration>(e =>
        {
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.RegistrationNumber).HasMaxLength(50);
            e.Property(x => x.RegisteredActivities).HasMaxLength(500);
            e.Property(x => x.Conditions).HasMaxLength(2000);
            e.Property(x => x.EmergencyStopReason).HasMaxLength(500);
            e.Property(x => x.AppliedOverrideLegalAdvice).HasMaxLength(2000);
            e.Property(x => x.AppliedOverrideBy).HasMaxLength(100);
            e.Property(x => x.UpdatedBy).HasMaxLength(100);
        });

        modelBuilder.Entity<RegulatoryParameter>(e =>
        {
            e.Property(x => x.Key).HasMaxLength(100);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Category).HasMaxLength(50);
            e.Property(x => x.Value).HasMaxLength(4000);
            e.Property(x => x.Unit).HasMaxLength(30);
            e.Property(x => x.LegalSource).HasMaxLength(300);
            e.Property(x => x.ProposedBy).HasMaxLength(100);
            e.Property(x => x.ChangeReason).HasMaxLength(500);
            e.Property(x => x.ReviewedBy).HasMaxLength(100);
            e.Property(x => x.ReviewNote).HasMaxLength(500);
            e.HasIndex(x => new { x.Key, x.EffectiveFrom });
            e.HasIndex(x => x.Status);
        });

        modelBuilder.Entity<PublicHoliday>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.AddedBy).HasMaxLength(100);
            e.HasIndex(x => x.Date).IsUnique();
        });

        modelBuilder.Entity<ComplianceObligation>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.LegalSource).HasMaxLength(300);
            e.Property(x => x.DueDateRule).HasMaxLength(500);
            e.Property(x => x.Owner).HasMaxLength(100);
            e.Property(x => x.EvidenceReference).HasMaxLength(500);
            e.Property(x => x.Notes).HasMaxLength(1000);
            e.Property(x => x.UpdatedBy).HasMaxLength(100);
        });

        modelBuilder.Entity<AppUser>(e =>
        {
            e.Property(x => x.Username).HasMaxLength(100);
            // Accounts that existed before roles were introduced become Administrators when the migration runs.
            e.Property(x => x.Role).HasDefaultValue(UserRole.Administrator);
            e.HasIndex(x => x.Username).IsUnique();
            e.HasIndex(x => x.CustomerId).IsUnique();
            e.HasOne(x => x.Customer).WithMany()
                .HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
