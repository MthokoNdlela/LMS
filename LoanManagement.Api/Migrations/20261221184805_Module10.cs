using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LoanManagement.Api.Migrations
{
    /// <inheritdoc />
    public partial class Module10 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "LastSignInAt",
                table: "Users",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "UiLanguage",
                table: "Users",
                type: "nvarchar(10)",
                maxLength: 10,
                nullable: false,
                defaultValue: "en");

            migrationBuilder.AddColumn<DateTime>(
                name: "ConsumerAcceptedAt",
                table: "Quotations",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "OpenedAt",
                table: "Quotations",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PriceHash",
                table: "Quotations",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<DateTime>(
                name: "ViewedInFullAt",
                table: "Quotations",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "BankAccountId",
                table: "PaymentAuthorisations",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ConsentWordingText",
                table: "PaymentAuthorisations",
                type: "nvarchar(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ConsentWordingVersion",
                table: "PaymentAuthorisations",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ConsentedAt",
                table: "PaymentAuthorisations",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "InsuranceReleasedOn",
                table: "Loans",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "DeclaredAdultCapacity",
                table: "LoanApplications",
                type: "bit",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DeviceHash",
                table: "LoanApplications",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "IpAddress",
                table: "LoanApplications",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "LastSavedAt",
                table: "LoanApplications",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "LastStep",
                table: "LoanApplications",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "SubmissionKey",
                table: "LoanApplications",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "UserAgent",
                table: "LoanApplications",
                type: "nvarchar(512)",
                maxLength: 512,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "WithdrawnAt",
                table: "LoanApplications",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ContentHash",
                table: "CustomerDocuments",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "HasContent",
                table: "CustomerDocuments",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "LoanApplicationId",
                table: "CustomerDocuments",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ScanProvider",
                table: "CustomerDocuments",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ScannedAt",
                table: "CustomerDocuments",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "SizeBytes",
                table: "CustomerDocuments",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<int>(
                name: "SectionsViewed",
                table: "CreditAgreements",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "ViewedInFullAt",
                table: "CreditAgreements",
                type: "datetime2",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "BankAccounts",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CustomerId = table.Column<int>(type: "int", nullable: false),
                    BankName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    BranchCode = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    AccountType = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    HolderName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    AccountMasked = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    AccountToken = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    VerifiedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    AdapterName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    AdapterReference = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    VerifiedInTestMode = table.Column<bool>(type: "bit", nullable: false),
                    FailureReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    IsCurrent = table.Column<bool>(type: "bit", nullable: false),
                    SupersededAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    SubmittedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BankAccounts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_BankAccounts_Customers_CustomerId",
                        column: x => x.CustomerId,
                        principalTable: "Customers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CustomerDocumentContents",
                columns: table => new
                {
                    CustomerDocumentId = table.Column<int>(type: "int", nullable: false),
                    Content = table.Column<byte[]>(type: "varbinary(max)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CustomerDocumentContents", x => x.CustomerDocumentId);
                    table.ForeignKey(
                        name: "FK_CustomerDocumentContents_CustomerDocuments_CustomerDocumentId",
                        column: x => x.CustomerDocumentId,
                        principalTable: "CustomerDocuments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "DocumentFlags",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CustomerId = table.Column<int>(type: "int", nullable: false),
                    CustomerDocumentId = table.Column<int>(type: "int", nullable: false),
                    LoanApplicationId = table.Column<int>(type: "int", nullable: true),
                    Code = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Detail = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ReviewedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    ReviewedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ReviewNote = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DocumentFlags", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "DocumentUploadAttempts",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CustomerId = table.Column<int>(type: "int", nullable: false),
                    LoanApplicationId = table.Column<int>(type: "int", nullable: true),
                    FileName = table.Column<string>(type: "nvarchar(260)", maxLength: 260, nullable: false),
                    ClaimedContentType = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    SizeBytes = table.Column<long>(type: "bigint", nullable: false),
                    Sha256 = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    Outcome = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Detail = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    ScanProvider = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    CustomerDocumentId = table.Column<int>(type: "int", nullable: true),
                    UploadedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    At = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DocumentUploadAttempts", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "FraudFlags",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CustomerId = table.Column<int>(type: "int", nullable: false),
                    LoanApplicationId = table.Column<int>(type: "int", nullable: true),
                    OtherCustomerId = table.Column<int>(type: "int", nullable: true),
                    Trigger = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Code = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Signal = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    Detail = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CorrectionNote = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    CorrectionAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ReviewedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    ReviewedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ReviewNote = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FraudFlags", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "InboxMessages",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CustomerId = table.Column<int>(type: "int", nullable: false),
                    LoanId = table.Column<int>(type: "int", nullable: true),
                    Kind = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Subject = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Body = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    BodyHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    IsCourtesyCopy = table.Column<bool>(type: "bit", nullable: false),
                    IsRequiredNotice = table.Column<bool>(type: "bit", nullable: false),
                    RouteNote = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    DocumentType = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    DocumentId = table.Column<int>(type: "int", nullable: true),
                    DocumentHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    TemplateKey = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: true),
                    TemplateVersion = table.Column<int>(type: "int", nullable: true),
                    DedupeKey = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
                    Channel = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Proof = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    SentAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    DeliveredAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ReadAt = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InboxMessages", x => x.Id);
                    table.ForeignKey(
                        name: "FK_InboxMessages_Customers_CustomerId",
                        column: x => x.CustomerId,
                        principalTable: "Customers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "InsuranceChoices",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    LoanApplicationId = table.Column<int>(type: "int", nullable: false),
                    QuotationId = table.Column<int>(type: "int", nullable: false),
                    Choice = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Cover = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    PremiumPerMonth = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    CommissionPerMonth = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    WordingVersion = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Form21Text = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Form21Hash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    OwnInsurer = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    OwnPolicyNumber = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    OwnCoverAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    OwnMonthlyPremium = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    Form22Text = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Form23Text = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    FormsHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    ChosenAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ChosenBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InsuranceChoices", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "JourneyStepRecords",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    LoanApplicationId = table.Column<int>(type: "int", nullable: false),
                    Step = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Detail = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CompletedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CompletedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Channel = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_JourneyStepRecords", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "LowerAmountOffers",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    LoanApplicationId = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    OriginalAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    OfferedAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    TermMonths = table.Column<int>(type: "int", nullable: false),
                    MaxAffordableInstalment = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    MonthlyRatePercent = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    IsFirstLoanOfYear = table.Column<bool>(type: "bit", nullable: false),
                    InitiationFee = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    ServiceFeePerMonth = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    VatOnFees = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    TotalInterest = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    TotalCostOfCredit = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    TotalRepayable = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    FirstInstalment = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Basis = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ExpiresOn = table.Column<DateOnly>(type: "date", nullable: false),
                    RespondedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LowerAmountOffers", x => x.Id);
                    table.ForeignKey(
                        name: "FK_LowerAmountOffers_LoanApplications_LoanApplicationId",
                        column: x => x.LoanApplicationId,
                        principalTable: "LoanApplications",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MessageBlocks",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CustomerId = table.Column<int>(type: "int", nullable: false),
                    LoanId = table.Column<int>(type: "int", nullable: true),
                    Key = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    TemplateType = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    Excerpt = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    At = table.Column<DateTime>(type: "datetime2", nullable: false),
                    By = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MessageBlocks", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "OnlinePayments",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    LoanId = table.Column<int>(type: "int", nullable: false),
                    CustomerId = table.Column<int>(type: "int", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Method = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    GatewayReference = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    IdempotencyKey = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    IsSettlement = table.Column<bool>(type: "bit", nullable: false),
                    SettlementQuoteId = table.Column<int>(type: "int", nullable: true),
                    PaymentId = table.Column<int>(type: "int", nullable: true),
                    InterestAllocated = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    FeesAllocated = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    PrincipalAllocated = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    FailureReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    IsTest = table.Column<bool>(type: "bit", nullable: false),
                    InitiatedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CompletedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ReversedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OnlinePayments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OnlinePayments_Loans_LoanId",
                        column: x => x.LoanId,
                        principalTable: "Loans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "OutcomeViews",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    LoanApplicationId = table.Column<int>(type: "int", nullable: false),
                    State = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    MessageText = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    UserId = table.Column<int>(type: "int", nullable: true),
                    Channel = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    ViewedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OutcomeViews", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Payouts",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    LoanId = table.Column<int>(type: "int", nullable: false),
                    CustomerId = table.Column<int>(type: "int", nullable: false),
                    BankAccountId = table.Column<int>(type: "int", nullable: false),
                    AccountMasked = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    AttemptCount = table.Column<int>(type: "int", nullable: false),
                    Reference = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    GatewayReference = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    FailureReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    IsTest = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    LastAttemptAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    NextAttemptAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    PaidAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ConfirmationSentAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CreatedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Payouts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Payouts_Loans_LoanId",
                        column: x => x.LoanId,
                        principalTable: "Loans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ReapplicationWaivers",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CustomerId = table.Column<int>(type: "int", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    WaivedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UsedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UsedApplicationId = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReapplicationWaivers", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "RepaymentChoices",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    LoanId = table.Column<int>(type: "int", nullable: false),
                    CustomerId = table.Column<int>(type: "int", nullable: false),
                    Choice = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    WordingVersion = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    WordingText = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    RecordedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    RecordedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RepaymentChoices", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SupportNotes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CustomerId = table.Column<int>(type: "int", nullable: false),
                    Text = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    Author = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupportNotes", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_LoanApplications_DeviceHash",
                table: "LoanApplications",
                column: "DeviceHash");

            migrationBuilder.CreateIndex(
                name: "IX_BankAccounts_AccountToken",
                table: "BankAccounts",
                column: "AccountToken");

            migrationBuilder.CreateIndex(
                name: "IX_BankAccounts_CustomerId_IsCurrent",
                table: "BankAccounts",
                columns: new[] { "CustomerId", "IsCurrent" });

            migrationBuilder.CreateIndex(
                name: "IX_DocumentFlags_CustomerDocumentId",
                table: "DocumentFlags",
                column: "CustomerDocumentId");

            migrationBuilder.CreateIndex(
                name: "IX_DocumentFlags_Status_CreatedAt",
                table: "DocumentFlags",
                columns: new[] { "Status", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_DocumentUploadAttempts_CustomerId_At",
                table: "DocumentUploadAttempts",
                columns: new[] { "CustomerId", "At" });

            migrationBuilder.CreateIndex(
                name: "IX_FraudFlags_CustomerId_Code",
                table: "FraudFlags",
                columns: new[] { "CustomerId", "Code" });

            migrationBuilder.CreateIndex(
                name: "IX_FraudFlags_Status_CreatedAt",
                table: "FraudFlags",
                columns: new[] { "Status", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_InboxMessages_CustomerId_CreatedAt",
                table: "InboxMessages",
                columns: new[] { "CustomerId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_InboxMessages_CustomerId_DedupeKey",
                table: "InboxMessages",
                columns: new[] { "CustomerId", "DedupeKey" });

            migrationBuilder.CreateIndex(
                name: "IX_InboxMessages_CustomerId_ReadAt",
                table: "InboxMessages",
                columns: new[] { "CustomerId", "ReadAt" });

            migrationBuilder.CreateIndex(
                name: "IX_InboxMessages_LoanId_TemplateKey_DocumentId",
                table: "InboxMessages",
                columns: new[] { "LoanId", "TemplateKey", "DocumentId" });

            migrationBuilder.CreateIndex(
                name: "IX_InsuranceChoices_LoanApplicationId_QuotationId",
                table: "InsuranceChoices",
                columns: new[] { "LoanApplicationId", "QuotationId" });

            migrationBuilder.CreateIndex(
                name: "IX_JourneyStepRecords_LoanApplicationId_Step",
                table: "JourneyStepRecords",
                columns: new[] { "LoanApplicationId", "Step" });

            migrationBuilder.CreateIndex(
                name: "IX_LowerAmountOffers_LoanApplicationId_Status",
                table: "LowerAmountOffers",
                columns: new[] { "LoanApplicationId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_MessageBlocks_CustomerId_At",
                table: "MessageBlocks",
                columns: new[] { "CustomerId", "At" });

            migrationBuilder.CreateIndex(
                name: "IX_MessageBlocks_CustomerId_Key_Reason",
                table: "MessageBlocks",
                columns: new[] { "CustomerId", "Key", "Reason" });

            migrationBuilder.CreateIndex(
                name: "IX_OnlinePayments_CustomerId_IdempotencyKey",
                table: "OnlinePayments",
                columns: new[] { "CustomerId", "IdempotencyKey" });

            migrationBuilder.CreateIndex(
                name: "IX_OnlinePayments_GatewayReference",
                table: "OnlinePayments",
                column: "GatewayReference",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OnlinePayments_LoanId_CreatedAt",
                table: "OnlinePayments",
                columns: new[] { "LoanId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_OutcomeViews_LoanApplicationId_ViewedAt",
                table: "OutcomeViews",
                columns: new[] { "LoanApplicationId", "ViewedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_Payouts_LoanId",
                table: "Payouts",
                column: "LoanId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Payouts_Status_NextAttemptAt",
                table: "Payouts",
                columns: new[] { "Status", "NextAttemptAt" });

            migrationBuilder.CreateIndex(
                name: "IX_ReapplicationWaivers_CustomerId_UsedAt",
                table: "ReapplicationWaivers",
                columns: new[] { "CustomerId", "UsedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_RepaymentChoices_LoanId_RecordedAt",
                table: "RepaymentChoices",
                columns: new[] { "LoanId", "RecordedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_SupportNotes_CustomerId_CreatedAt",
                table: "SupportNotes",
                columns: new[] { "CustomerId", "CreatedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "BankAccounts");

            migrationBuilder.DropTable(
                name: "CustomerDocumentContents");

            migrationBuilder.DropTable(
                name: "DocumentFlags");

            migrationBuilder.DropTable(
                name: "DocumentUploadAttempts");

            migrationBuilder.DropTable(
                name: "FraudFlags");

            migrationBuilder.DropTable(
                name: "InboxMessages");

            migrationBuilder.DropTable(
                name: "InsuranceChoices");

            migrationBuilder.DropTable(
                name: "JourneyStepRecords");

            migrationBuilder.DropTable(
                name: "LowerAmountOffers");

            migrationBuilder.DropTable(
                name: "MessageBlocks");

            migrationBuilder.DropTable(
                name: "OnlinePayments");

            migrationBuilder.DropTable(
                name: "OutcomeViews");

            migrationBuilder.DropTable(
                name: "Payouts");

            migrationBuilder.DropTable(
                name: "ReapplicationWaivers");

            migrationBuilder.DropTable(
                name: "RepaymentChoices");

            migrationBuilder.DropTable(
                name: "SupportNotes");

            migrationBuilder.DropIndex(
                name: "IX_LoanApplications_DeviceHash",
                table: "LoanApplications");

            migrationBuilder.DropColumn(
                name: "LastSignInAt",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "UiLanguage",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "ConsumerAcceptedAt",
                table: "Quotations");

            migrationBuilder.DropColumn(
                name: "OpenedAt",
                table: "Quotations");

            migrationBuilder.DropColumn(
                name: "PriceHash",
                table: "Quotations");

            migrationBuilder.DropColumn(
                name: "ViewedInFullAt",
                table: "Quotations");

            migrationBuilder.DropColumn(
                name: "BankAccountId",
                table: "PaymentAuthorisations");

            migrationBuilder.DropColumn(
                name: "ConsentWordingText",
                table: "PaymentAuthorisations");

            migrationBuilder.DropColumn(
                name: "ConsentWordingVersion",
                table: "PaymentAuthorisations");

            migrationBuilder.DropColumn(
                name: "ConsentedAt",
                table: "PaymentAuthorisations");

            migrationBuilder.DropColumn(
                name: "InsuranceReleasedOn",
                table: "Loans");

            migrationBuilder.DropColumn(
                name: "DeclaredAdultCapacity",
                table: "LoanApplications");

            migrationBuilder.DropColumn(
                name: "DeviceHash",
                table: "LoanApplications");

            migrationBuilder.DropColumn(
                name: "IpAddress",
                table: "LoanApplications");

            migrationBuilder.DropColumn(
                name: "LastSavedAt",
                table: "LoanApplications");

            migrationBuilder.DropColumn(
                name: "LastStep",
                table: "LoanApplications");

            migrationBuilder.DropColumn(
                name: "SubmissionKey",
                table: "LoanApplications");

            migrationBuilder.DropColumn(
                name: "UserAgent",
                table: "LoanApplications");

            migrationBuilder.DropColumn(
                name: "WithdrawnAt",
                table: "LoanApplications");

            migrationBuilder.DropColumn(
                name: "ContentHash",
                table: "CustomerDocuments");

            migrationBuilder.DropColumn(
                name: "HasContent",
                table: "CustomerDocuments");

            migrationBuilder.DropColumn(
                name: "LoanApplicationId",
                table: "CustomerDocuments");

            migrationBuilder.DropColumn(
                name: "ScanProvider",
                table: "CustomerDocuments");

            migrationBuilder.DropColumn(
                name: "ScannedAt",
                table: "CustomerDocuments");

            migrationBuilder.DropColumn(
                name: "SizeBytes",
                table: "CustomerDocuments");

            migrationBuilder.DropColumn(
                name: "SectionsViewed",
                table: "CreditAgreements");

            migrationBuilder.DropColumn(
                name: "ViewedInFullAt",
                table: "CreditAgreements");
        }
    }
}
