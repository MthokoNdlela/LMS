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
    public DbSet<LedgerEntry> LedgerEntries => Set<LedgerEntry>();
    public DbSet<Statement> Statements => Set<Statement>();
    public DbSet<BalanceRequest> BalanceRequests => Set<BalanceRequest>();
    public DbSet<SettlementQuote> SettlementQuotes => Set<SettlementQuote>();
    public DbSet<Dispute> Disputes => Set<Dispute>();
    public DbSet<ChangeRequest> ChangeRequests => Set<ChangeRequest>();
    public DbSet<LoanTermVersion> LoanTermVersions => Set<LoanTermVersion>();
    public DbSet<RightsFlag> RightsFlags => Set<RightsFlag>();
    public DbSet<AdverseActionRequest> AdverseActionRequests => Set<AdverseActionRequest>();
    public DbSet<PaymentAuthorisation> PaymentAuthorisations => Set<PaymentAuthorisation>();
    public DbSet<CollectionItem> CollectionItems => Set<CollectionItem>();
    public DbSet<StaffTask> StaffTasks => Set<StaffTask>();
    public DbSet<DefaultEpisode> DefaultEpisodes => Set<DefaultEpisode>();
    public DbSet<DefaultNotice> DefaultNotices => Set<DefaultNotice>();
    public DbSet<EnforcementRecord> EnforcementRecords => Set<EnforcementRecord>();
    public DbSet<DebtReviewCase> DebtReviewCases => Set<DebtReviewCase>();
    public DbSet<LegalOrder> LegalOrders => Set<LegalOrder>();
    public DbSet<LoanStateChange> LoanStateChanges => Set<LoanStateChange>();
    public DbSet<PrescriptionEvent> PrescriptionEvents => Set<PrescriptionEvent>();
    public DbSet<MarketingPreference> MarketingPreferences => Set<MarketingPreference>();
    public DbSet<CommunicationItem> CommunicationItems => Set<CommunicationItem>();
    public DbSet<CommunicationSend> CommunicationSends => Set<CommunicationSend>();
    public DbSet<LegalHold> LegalHolds => Set<LegalHold>();
    public DbSet<DeletionRequest> DeletionRequests => Set<DeletionRequest>();
    public DbSet<Disclosure> Disclosures => Set<Disclosure>();
    public DbSet<ConsentRecord> ConsentRecords => Set<ConsentRecord>();
    public DbSet<AccessRequest> AccessRequests => Set<AccessRequest>();
    public DbSet<BureauEvent> BureauEvents => Set<BureauEvent>();
    public DbSet<PreListingNotice> PreListingNotices => Set<PreListingNotice>();
    public DbSet<BureauChallenge> BureauChallenges => Set<BureauChallenge>();
    public DbSet<Complaint> Complaints => Set<Complaint>();
    public DbSet<ComplianceException> ComplianceExceptions => Set<ComplianceException>();
    public DbSet<ComplianceRun> ComplianceRuns => Set<ComplianceRun>();
    public DbSet<ExportRecord> ExportRecords => Set<ExportRecord>();
    public DbSet<RegistrationCertificate> RegistrationCertificates => Set<RegistrationCertificate>();
    public DbSet<Premises> Premises => Set<Premises>();
    public DbSet<SitePage> SitePages => Set<SitePage>();
    public DbSet<SitePageVersion> SitePageVersions => Set<SitePageVersion>();
    public DbSet<OneTimePin> OneTimePins => Set<OneTimePin>();
    public DbSet<PreferenceRecord> PreferenceRecords => Set<PreferenceRecord>();
    public DbSet<DuplicateCandidate> DuplicateCandidates => Set<DuplicateCandidate>();
    public DbSet<CustomerDocumentContent> CustomerDocumentContents => Set<CustomerDocumentContent>();
    public DbSet<DocumentUploadAttempt> DocumentUploadAttempts => Set<DocumentUploadAttempt>();
    public DbSet<ReapplicationWaiver> ReapplicationWaivers => Set<ReapplicationWaiver>();
    public DbSet<OutcomeView> OutcomeViews => Set<OutcomeView>();
    public DbSet<LowerAmountOffer> LowerAmountOffers => Set<LowerAmountOffer>();
    public DbSet<InsuranceChoice> InsuranceChoices => Set<InsuranceChoice>();
    public DbSet<JourneyStepRecord> JourneyStepRecords => Set<JourneyStepRecord>();
    public DbSet<BankAccount> BankAccounts => Set<BankAccount>();
    public DbSet<Payout> Payouts => Set<Payout>();
    public DbSet<RepaymentChoiceRecord> RepaymentChoices => Set<RepaymentChoiceRecord>();
    public DbSet<OnlinePayment> OnlinePayments => Set<OnlinePayment>();
    public DbSet<InboxMessage> InboxMessages => Set<InboxMessage>();
    public DbSet<MessageBlock> MessageBlocks => Set<MessageBlock>();
    public DbSet<DocumentFlag> DocumentFlags => Set<DocumentFlag>();
    public DbSet<FraudFlag> FraudFlags => Set<FraudFlag>();
    public DbSet<SupportNote> SupportNotes => Set<SupportNote>();
    public const string StatementNumberSequence = "StatementNumberSeq";
    public const string SettlementQuoteNumberSequence = "SettlementQuoteNumberSeq";
    public const string DisputeNumberSequence = "DisputeNumberSeq";
    public const string ComplaintNumberSequence = "ComplaintNumberSeq";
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

    // Records every request an auditor makes, and every attempt to change something.
    public void AuditRequest(string action, string request, bool isRead)
    {
        _pendingAudit.Add((new AuditLog { Action = action, EntityType = "Request", Details = Truncate(request, 2000), IsRead = isRead }, null));
    }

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

        // The ledger is append-only: a mistake is corrected by a reversing entry, never by editing or deleting.
        if (ChangeTracker.Entries<LedgerEntry>().Any(e => e.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Ledger entries cannot be changed or deleted. Post a reversing entry instead.");

        WriteOnce.Enforce(ChangeTracker.Entries());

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
        modelBuilder.HasSequence<int>(StatementNumberSequence);
        modelBuilder.HasSequence<int>(SettlementQuoteNumberSequence);
        modelBuilder.HasSequence<int>(DisputeNumberSequence);
        modelBuilder.HasSequence<int>(ComplaintNumberSequence);

        modelBuilder.Entity<DefaultEpisode>().HasIndex(x => new { x.LoanId, x.ClosedOn });
        modelBuilder.Entity<DefaultNotice>().HasIndex(x => x.LoanId);
        modelBuilder.Entity<LoanStateChange>().HasIndex(x => x.LoanId);
        modelBuilder.Entity<MarketingPreference>().HasIndex(x => new { x.CustomerId, x.ChosenAt });
        modelBuilder.Entity<BureauEvent>().HasIndex(x => new { x.Status, x.LoanId });
        modelBuilder.Entity<Complaint>().HasIndex(x => x.Reference).IsUnique();
        modelBuilder.Entity<ComplianceException>().HasIndex(x => new { x.TestId, x.Key }).IsUnique();
        modelBuilder.Entity<ComplianceException>().Property(x => x.TestId).HasMaxLength(20);
        modelBuilder.Entity<ComplianceException>().Property(x => x.Key).HasMaxLength(100);
        modelBuilder.Entity<Complaint>().Property(x => x.Reference).HasMaxLength(30);

        modelBuilder.Entity<LedgerEntry>(e =>
        {
            e.Property(x => x.PostedBy).HasMaxLength(100);
            e.Property(x => x.Reference).HasMaxLength(200);
            e.Property(x => x.PreviousHash).HasMaxLength(64);
            e.Property(x => x.Hash).HasMaxLength(64);
            e.Ignore(x => x.SignedCents);
            e.HasIndex(x => new { x.LoanId, x.Id });
            e.HasOne(x => x.Loan).WithMany().HasForeignKey(x => x.LoanId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Statement>(e =>
        {
            e.Property(x => x.StatementNumber).HasMaxLength(30);
            e.Property(x => x.Hash).HasMaxLength(64);
            e.Property(x => x.TemplateVersion).HasMaxLength(50);
            e.Property(x => x.DeliveryProof).HasMaxLength(500);
            e.HasIndex(x => x.StatementNumber).IsUnique();
            e.HasIndex(x => new { x.LoanId, x.PeriodEnd });
            e.HasOne(x => x.Loan).WithMany().HasForeignKey(x => x.LoanId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<BalanceRequest>(e =>
        {
            e.Property(x => x.CallNote).HasMaxLength(1000);
            e.Property(x => x.DeliveryProof).HasMaxLength(500);
            e.Property(x => x.Note).HasMaxLength(500);
            e.Property(x => x.HandledBy).HasMaxLength(100);
            e.HasIndex(x => new { x.LoanId, x.RequestedAt });
            e.HasOne(x => x.Loan).WithMany().HasForeignKey(x => x.LoanId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<SettlementQuote>(e =>
        {
            e.Property(x => x.QuoteNumber).HasMaxLength(30);
            e.Property(x => x.DeliveryProof).HasMaxLength(500);
            e.Property(x => x.Hash).HasMaxLength(64);
            e.HasIndex(x => x.QuoteNumber).IsUnique();
            e.HasIndex(x => new { x.LoanId, x.RequestedAt });
            e.HasOne(x => x.Loan).WithMany().HasForeignKey(x => x.LoanId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Dispute>(e =>
        {
            e.Property(x => x.DisputeNumber).HasMaxLength(30);
            e.Property(x => x.Reasons).HasMaxLength(2000);
            e.Property(x => x.Attachments).HasMaxLength(1000);
            e.Property(x => x.Outcome).HasMaxLength(500);
            e.Property(x => x.ReferenceNumber).HasMaxLength(100);
            e.Property(x => x.HandledBy).HasMaxLength(100);
            e.Ignore(x => x.BlocksEnforcement);
            e.HasIndex(x => x.DisputeNumber).IsUnique();
            e.HasIndex(x => new { x.LoanId, x.Status });
            e.HasOne(x => x.Loan).WithMany().HasForeignKey(x => x.LoanId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ChangeRequest>(e =>
        {
            e.Property(x => x.Description).HasMaxLength(1000);
            e.Property(x => x.BlockedReason).HasMaxLength(500);
            e.Property(x => x.RequestedBy).HasMaxLength(100);
            e.HasIndex(x => new { x.LoanId, x.Status });
            e.HasOne(x => x.Loan).WithMany().HasForeignKey(x => x.LoanId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<LoanTermVersion>(e =>
        {
            e.Property(x => x.Source).HasMaxLength(100);
            e.Property(x => x.Note).HasMaxLength(500);
            e.Property(x => x.CreatedBy).HasMaxLength(100);
            e.Property(x => x.MonthlyRatePercent).HasPrecision(9, 4);
            e.HasIndex(x => new { x.LoanId, x.Version }).IsUnique();
            e.HasOne(x => x.Loan).WithMany().HasForeignKey(x => x.LoanId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<RightsFlag>(e =>
        {
            e.Property(x => x.Reason).HasMaxLength(500);
            e.Property(x => x.SourceType).HasMaxLength(50);
            e.HasIndex(x => new { x.CustomerId, x.ActiveUntil });
            e.HasOne(x => x.Customer).WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<AdverseActionRequest>(e =>
        {
            e.Property(x => x.Description).HasMaxLength(1000);
            e.Property(x => x.RequestedBy).HasMaxLength(100);
            e.Property(x => x.IndependentReason).HasMaxLength(1000);
            e.Property(x => x.DecidedBy).HasMaxLength(100);
            e.Property(x => x.TargetStatus).HasMaxLength(30);
            e.HasIndex(x => new { x.Status, x.RequestedAt });
            e.HasOne(x => x.Loan).WithMany().HasForeignKey(x => x.LoanId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<PaymentAuthorisation>(e =>
        {
            e.Property(x => x.BankName).HasMaxLength(100);
            e.Property(x => x.AccountHolder).HasMaxLength(200);
            e.Property(x => x.AccountMasked).HasMaxLength(30);
            e.Property(x => x.AccountToken).HasMaxLength(100);
            e.Property(x => x.ConsentEvidence).HasMaxLength(500);
            e.Property(x => x.Form27Proof).HasMaxLength(500);
            e.Property(x => x.EndedReason).HasMaxLength(500);
            e.Property(x => x.ConsentWordingVersion).HasMaxLength(30);
            e.Property(x => x.ConsentWordingText).HasMaxLength(2000);
            e.HasIndex(x => new { x.LoanId, x.Status });
            e.HasOne(x => x.Customer).WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Loan).WithMany().HasForeignKey(x => x.LoanId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<CollectionItem>(e =>
        {
            e.Property(x => x.AccountToken).HasMaxLength(100);
            e.Property(x => x.BlockedReason).HasMaxLength(500);
            e.Property(x => x.FileName).HasMaxLength(200);
            e.HasIndex(x => x.CollectionDate);
            e.HasOne(x => x.Authorisation).WithMany().HasForeignKey(x => x.AuthorisationId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<StaffTask>(e =>
        {
            e.Property(x => x.Title).HasMaxLength(200);
            e.Property(x => x.Details).HasMaxLength(2000);
            e.Property(x => x.DoneBy).HasMaxLength(100);
            e.Property(x => x.ApprovedBy).HasMaxLength(100);
            e.HasIndex(x => new { x.Done, x.DueOn });
        });

        modelBuilder.Entity<Customer>(e =>
        {
            e.Property(x => x.FirstName).HasMaxLength(100);
            e.Property(x => x.LastName).HasMaxLength(100);
            e.Property(x => x.Email).HasMaxLength(256);
            e.Property(x => x.Phone).HasMaxLength(30);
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
            e.Property(x => x.ContentHash).HasMaxLength(64);
            e.Property(x => x.ScanProvider).HasMaxLength(100);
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
            e.Property(x => x.IpAddress).HasMaxLength(64);
            e.Property(x => x.UserAgent).HasMaxLength(512);
            e.Property(x => x.SubmissionKey).HasMaxLength(64);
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
            e.Property(x => x.PriceHash).HasMaxLength(64);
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
            e.Property(x => x.SigningLocation).HasMaxLength(200);
            e.Property(x => x.SigningExceptionReason).HasMaxLength(500);
            e.Property(x => x.SigningExceptionBy).HasMaxLength(100);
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

        modelBuilder.Entity<OneTimePin>(e =>
        {
            e.Property(x => x.Destination).HasMaxLength(256);
            e.Property(x => x.Salt).HasMaxLength(64);
            e.Property(x => x.CodeHash).HasMaxLength(64);
            e.Property(x => x.TokenHash).HasMaxLength(64);
            e.HasIndex(x => new { x.UserId, x.Purpose, x.CreatedAt });
        });

        modelBuilder.Entity<PreferenceRecord>(e =>
        {
            e.Property(x => x.Value).HasMaxLength(500);
            e.Property(x => x.Detail).HasMaxLength(500);
            e.Property(x => x.WordingVersion).HasMaxLength(20);
            e.Property(x => x.WordingText).HasMaxLength(1000);
            e.Property(x => x.Channel).HasMaxLength(30);
            e.Property(x => x.RecordedBy).HasMaxLength(100);
            e.HasIndex(x => new { x.CustomerId, x.Kind, x.RecordedAt });
        });

        modelBuilder.Entity<DuplicateCandidate>(e =>
        {
            e.Property(x => x.Detail).HasMaxLength(300);
            e.Property(x => x.ReviewedBy).HasMaxLength(100);
            e.Property(x => x.Note).HasMaxLength(500);
            e.HasIndex(x => new { x.CustomerId, x.OtherCustomerId, x.Reason });
        });

        modelBuilder.Entity<CustomerDocumentContent>(e =>
        {
            e.HasKey(x => x.CustomerDocumentId);
            e.Property(x => x.Content).HasColumnType("varbinary(max)");
            e.HasOne<CustomerDocument>().WithOne().HasForeignKey<CustomerDocumentContent>(x => x.CustomerDocumentId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<DocumentUploadAttempt>(e =>
        {
            e.Property(x => x.FileName).HasMaxLength(260);
            e.Property(x => x.ClaimedContentType).HasMaxLength(100);
            e.Property(x => x.Sha256).HasMaxLength(64);
            e.Property(x => x.Detail).HasMaxLength(500);
            e.Property(x => x.ScanProvider).HasMaxLength(100);
            e.Property(x => x.UploadedBy).HasMaxLength(100);
            e.HasIndex(x => new { x.CustomerId, x.At });
        });

        modelBuilder.Entity<ReapplicationWaiver>(e =>
        {
            e.Property(x => x.Reason).HasMaxLength(500);
            e.Property(x => x.WaivedBy).HasMaxLength(100);
            e.HasIndex(x => new { x.CustomerId, x.UsedAt });
        });

        modelBuilder.Entity<OutcomeView>(e =>
        {
            e.Property(x => x.State).HasMaxLength(30);
            e.Property(x => x.MessageText).HasMaxLength(1000);
            e.HasIndex(x => new { x.LoanApplicationId, x.ViewedAt });
        });

        modelBuilder.Entity<LowerAmountOffer>(e =>
        {
            e.Property(x => x.Basis).HasMaxLength(500);
            e.HasIndex(x => new { x.LoanApplicationId, x.Status });
            e.HasOne(x => x.LoanApplication).WithMany().HasForeignKey(x => x.LoanApplicationId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<InsuranceChoice>(e =>
        {
            e.Property(x => x.WordingVersion).HasMaxLength(30);
            e.Property(x => x.Form21Hash).HasMaxLength(64);
            e.Property(x => x.OwnInsurer).HasMaxLength(200);
            e.Property(x => x.OwnPolicyNumber).HasMaxLength(100);
            e.Property(x => x.FormsHash).HasMaxLength(64);
            e.Property(x => x.ChosenBy).HasMaxLength(100);
            e.HasIndex(x => new { x.LoanApplicationId, x.QuotationId });
        });

        modelBuilder.Entity<JourneyStepRecord>(e =>
        {
            e.Property(x => x.Detail).HasMaxLength(500);
            e.Property(x => x.CompletedBy).HasMaxLength(100);
            e.HasIndex(x => new { x.LoanApplicationId, x.Step });
        });

        modelBuilder.Entity<DocumentFlag>(e =>
        {
            e.Property(x => x.Code).HasMaxLength(40);
            e.Property(x => x.Detail).HasMaxLength(500);
            e.Property(x => x.ReviewedBy).HasMaxLength(100);
            e.Property(x => x.ReviewNote).HasMaxLength(500);
            e.HasIndex(x => new { x.Status, x.CreatedAt });
            e.HasIndex(x => x.CustomerDocumentId);
        });

        modelBuilder.Entity<FraudFlag>(e =>
        {
            e.Property(x => x.Trigger).HasMaxLength(30);
            e.Property(x => x.Code).HasMaxLength(40);
            e.Property(x => x.Signal).HasMaxLength(60);
            e.Property(x => x.Detail).HasMaxLength(500);
            e.Property(x => x.CorrectionNote).HasMaxLength(1000);
            e.Property(x => x.ReviewedBy).HasMaxLength(100);
            e.Property(x => x.ReviewNote).HasMaxLength(500);
            e.HasIndex(x => new { x.Status, x.CreatedAt });
            e.HasIndex(x => new { x.CustomerId, x.Code });
        });

        modelBuilder.Entity<SupportNote>(e =>
        {
            e.Property(x => x.Text).HasMaxLength(2000);
            e.Property(x => x.Reason).HasMaxLength(500);
            e.Property(x => x.Author).HasMaxLength(100);
            e.HasIndex(x => new { x.CustomerId, x.CreatedAt });
        });

        modelBuilder.Entity<LoanApplication>().Property(x => x.DeviceHash).HasMaxLength(64);
        modelBuilder.Entity<LoanApplication>().HasIndex(x => x.DeviceHash);
        modelBuilder.Entity<AppUser>().Property(x => x.UiLanguage).HasMaxLength(10).HasDefaultValue("en");
        modelBuilder.Entity<JourneyStepRecord>().Property(x => x.Channel).HasMaxLength(30);
        modelBuilder.Entity<OutcomeView>().Property(x => x.Channel).HasMaxLength(30);

        modelBuilder.Entity<BankAccount>(e =>
        {
            e.Property(x => x.BankName).HasMaxLength(100);
            e.Property(x => x.BranchCode).HasMaxLength(10);
            e.Property(x => x.HolderName).HasMaxLength(200);
            e.Property(x => x.AccountMasked).HasMaxLength(30);
            e.Property(x => x.AccountToken).HasMaxLength(100);
            e.Property(x => x.AdapterName).HasMaxLength(100);
            e.Property(x => x.AdapterReference).HasMaxLength(200);
            e.Property(x => x.FailureReason).HasMaxLength(500);
            e.Property(x => x.SubmittedBy).HasMaxLength(100);
            e.HasIndex(x => x.AccountToken);
            e.HasIndex(x => new { x.CustomerId, x.IsCurrent });
            e.HasOne(x => x.Customer).WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        });

        // One payout per loan: the unique index is what stops a loan being paid out twice.
        modelBuilder.Entity<Payout>(e =>
        {
            e.Property(x => x.Amount).HasPrecision(18, 2);
            e.Property(x => x.AccountMasked).HasMaxLength(30);
            e.Property(x => x.Reference).HasMaxLength(100);
            e.Property(x => x.GatewayReference).HasMaxLength(200);
            e.Property(x => x.FailureReason).HasMaxLength(500);
            e.Property(x => x.CreatedBy).HasMaxLength(100);
            e.HasIndex(x => x.LoanId).IsUnique();
            e.HasIndex(x => new { x.Status, x.NextAttemptAt });
            e.HasOne(x => x.Loan).WithMany().HasForeignKey(x => x.LoanId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<RepaymentChoiceRecord>(e =>
        {
            e.Property(x => x.WordingVersion).HasMaxLength(30);
            e.Property(x => x.WordingText).HasMaxLength(1000);
            e.Property(x => x.RecordedBy).HasMaxLength(100);
            e.HasIndex(x => new { x.LoanId, x.RecordedAt });
        });

        // The gateway reference is unique, so a result that arrives twice cannot be posted twice.
        modelBuilder.Entity<OnlinePayment>(e =>
        {
            e.Property(x => x.Amount).HasPrecision(18, 2);
            e.Property(x => x.InterestAllocated).HasPrecision(18, 2);
            e.Property(x => x.FeesAllocated).HasPrecision(18, 2);
            e.Property(x => x.PrincipalAllocated).HasPrecision(18, 2);
            e.Property(x => x.GatewayReference).HasMaxLength(100);
            e.Property(x => x.IdempotencyKey).HasMaxLength(64);
            e.Property(x => x.FailureReason).HasMaxLength(500);
            e.Property(x => x.InitiatedBy).HasMaxLength(100);
            e.HasIndex(x => x.GatewayReference).IsUnique();
            e.HasIndex(x => new { x.CustomerId, x.IdempotencyKey });
            e.HasIndex(x => new { x.LoanId, x.CreatedAt });
            e.HasOne(x => x.Loan).WithMany().HasForeignKey(x => x.LoanId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<InboxMessage>(e =>
        {
            e.Property(x => x.Subject).HasMaxLength(200);
            e.Property(x => x.BodyHash).HasMaxLength(64);
            e.Property(x => x.RouteNote).HasMaxLength(500);
            e.Property(x => x.DocumentType).HasMaxLength(50);
            e.Property(x => x.DocumentHash).HasMaxLength(64);
            e.Property(x => x.TemplateKey).HasMaxLength(60);
            e.Property(x => x.DedupeKey).HasMaxLength(80);
            e.Property(x => x.Proof).HasMaxLength(500);
            e.HasIndex(x => new { x.CustomerId, x.CreatedAt });
            e.HasIndex(x => new { x.CustomerId, x.ReadAt });
            e.HasIndex(x => new { x.LoanId, x.TemplateKey, x.DocumentId });
            e.HasIndex(x => new { x.CustomerId, x.DedupeKey });
            e.HasOne(x => x.Customer).WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<MessageBlock>(e =>
        {
            e.Property(x => x.Key).HasMaxLength(80);
            e.Property(x => x.TemplateType).HasMaxLength(40);
            e.Property(x => x.Reason).HasMaxLength(500);
            e.Property(x => x.Excerpt).HasMaxLength(300);
            e.Property(x => x.By).HasMaxLength(100);
            e.HasIndex(x => new { x.CustomerId, x.At });
            e.HasIndex(x => new { x.CustomerId, x.Key, x.Reason });
        });

        modelBuilder.Entity<SitePage>(e =>
        {
            e.Property(x => x.Slug).HasMaxLength(80);
            e.HasIndex(x => x.Slug).IsUnique();
        });

        modelBuilder.Entity<SitePageVersion>(e =>
        {
            e.Property(x => x.Title).HasMaxLength(200);
            e.Property(x => x.ContentHash).HasMaxLength(64);
            e.Property(x => x.Author).HasMaxLength(100);
            e.Property(x => x.ReviewedBy).HasMaxLength(100);
            e.Property(x => x.ReviewNote).HasMaxLength(500);
            e.Property(x => x.ReadingGrade).HasPrecision(5, 1);
            e.HasIndex(x => new { x.SitePageId, x.Version }).IsUnique();
            e.HasOne<SitePage>().WithMany().HasForeignKey(x => x.SitePageId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ExportRecord>(e =>
        {
            e.Property(x => x.Kind).HasMaxLength(60);
            e.Property(x => x.Purpose).HasMaxLength(100);
            e.Property(x => x.Scope).HasMaxLength(500);
            e.Property(x => x.ContentHash).HasMaxLength(64);
            e.Property(x => x.ExportedBy).HasMaxLength(100);
            e.HasIndex(x => x.At);
        });

        modelBuilder.Entity<RegistrationCertificate>(e =>
        {
            e.Property(x => x.RegistrationNumber).HasMaxLength(50);
            e.Property(x => x.FileName).HasMaxLength(200);
            e.Property(x => x.ContentType).HasMaxLength(100);
            e.Property(x => x.ContentHash).HasMaxLength(64);
            e.Property(x => x.UploadedBy).HasMaxLength(100);
        });

        modelBuilder.Entity<Premises>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Address).HasMaxLength(500);
            e.Property(x => x.DisplayConfirmedBy).HasMaxLength(100);
        });

        modelBuilder.Entity<AppUser>(e =>
        {
            e.Property(x => x.Username).HasMaxLength(100);
            e.Property(x => x.AccessReason).HasMaxLength(500);
            e.Property(x => x.Email).HasMaxLength(256);
            e.Property(x => x.Phone).HasMaxLength(30);
            e.HasIndex(x => x.Email);
            e.Property(x => x.AccessGrantedBy).HasMaxLength(100);
            // Accounts that existed before roles were introduced become Administrators when the migration runs.
            e.Property(x => x.Role).HasDefaultValue(UserRole.Administrator);
            e.HasIndex(x => x.Username).IsUnique();
            e.HasIndex(x => x.CustomerId).IsUnique();
            e.HasOne(x => x.Customer).WithMany()
                .HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
