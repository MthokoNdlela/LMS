using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LoanManagement.Api.Migrations
{
    /// <inheritdoc />
    public partial class InspectionAndEvidence : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "LateFeeCharged",
                table: "RepaymentSchedules");

            migrationBuilder.DropColumn(
                name: "AnnualInterestRate",
                table: "LoanProducts");

            migrationBuilder.DropColumn(
                name: "ArrearsGraceDays",
                table: "LoanProducts");

            migrationBuilder.DropColumn(
                name: "InterestMethod",
                table: "LoanProducts");

            migrationBuilder.DropColumn(
                name: "OriginationFeePercent",
                table: "LoanProducts");

            migrationBuilder.DropColumn(
                name: "StressTestRatePoints",
                table: "LoanProducts");

            migrationBuilder.DropColumn(
                name: "BureauHasAdverseListing",
                table: "AffordabilityAssessments");

            migrationBuilder.DropColumn(
                name: "BureauOutcome",
                table: "AffordabilityAssessments");

            migrationBuilder.DropColumn(
                name: "DebtToIncomeRatio",
                table: "AffordabilityAssessments");

            migrationBuilder.RenameColumn(
                name: "LateFeeAmount",
                table: "Loans",
                newName: "MonthlyInterestRatePercent");

            migrationBuilder.RenameColumn(
                name: "ArrearsGraceDays",
                table: "Loans",
                newName: "StatementIntervalMonths");

            migrationBuilder.RenameColumn(
                name: "LateFeeAmount",
                table: "LoanProducts",
                newName: "SubsequentLoanMonthlyRatePercent");

            migrationBuilder.RenameColumn(
                name: "StressedInstallment",
                table: "AffordabilityAssessments",
                newName: "StressedInstalment");

            migrationBuilder.RenameColumn(
                name: "StressedDisposableAfterLoan",
                table: "AffordabilityAssessments",
                newName: "StressedDiscretionaryAfterLoan");

            migrationBuilder.RenameColumn(
                name: "StressTestPassed",
                table: "AffordabilityAssessments",
                newName: "BureauAdverseListing");

            migrationBuilder.RenameColumn(
                name: "ProposedInstallment",
                table: "AffordabilityAssessments",
                newName: "StressMarginPercent");

            migrationBuilder.RenameColumn(
                name: "OutcomeReasons",
                table: "AffordabilityAssessments",
                newName: "Messages");

            migrationBuilder.RenameColumn(
                name: "Outcome",
                table: "AffordabilityAssessments",
                newName: "RuleVersion");

            migrationBuilder.RenameColumn(
                name: "NetMonthlyIncome",
                table: "AffordabilityAssessments",
                newName: "StatutoryDeductions");

            migrationBuilder.RenameColumn(
                name: "MonthlyExpenses",
                table: "AffordabilityAssessments",
                newName: "ProposedInstalment");

            migrationBuilder.RenameColumn(
                name: "MonthlyDebtObligations",
                table: "AffordabilityAssessments",
                newName: "MinimumExpenses");

            migrationBuilder.RenameColumn(
                name: "MaxAffordableInstallment",
                table: "AffordabilityAssessments",
                newName: "GrossIncomeUsed");

            migrationBuilder.RenameColumn(
                name: "GrossMonthlyIncome",
                table: "AffordabilityAssessments",
                newName: "ExpensesUsed");

            migrationBuilder.RenameColumn(
                name: "DisposableIncome",
                table: "AffordabilityAssessments",
                newName: "ExistingObligations");

            migrationBuilder.RenameColumn(
                name: "DisposableAfterLoan",
                table: "AffordabilityAssessments",
                newName: "DiscretionaryIncome");

            migrationBuilder.CreateSequence<int>(
                name: "AgreementNumberSeq");

            migrationBuilder.CreateSequence<int>(
                name: "ComplaintNumberSeq");

            migrationBuilder.CreateSequence<int>(
                name: "DisputeNumberSeq");

            migrationBuilder.CreateSequence<int>(
                name: "QuotationNumberSeq");

            migrationBuilder.CreateSequence<int>(
                name: "SettlementQuoteNumberSeq");

            migrationBuilder.CreateSequence<int>(
                name: "StatementNumberSeq");

            migrationBuilder.AddColumn<DateTime>(
                name: "AccessExpiresAt",
                table: "Users",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AccessGrantedBy",
                table: "Users",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AccessReason",
                table: "Users",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CustomerId",
                table: "Users",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Role",
                table: "Users",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: false,
                defaultValue: "Administrator");

            migrationBuilder.AddColumn<decimal>(
                name: "InitiationFeeShare",
                table: "RepaymentSchedules",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<bool>(
                name: "IsSettlement",
                table: "Payments",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "ReversalReason",
                table: "Payments",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ReversedAt",
                table: "Payments",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "AnnualInterestRate",
                table: "Loans",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "decimal(5,2)",
                oldPrecision: 5,
                oldScale: 2);

            migrationBuilder.AddColumn<int>(
                name: "AgreementId",
                table: "Loans",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "ClosedOn",
                table: "Loans",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "FirstDefaultDate",
                table: "Loans",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "InsurancePremium",
                table: "Loans",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<bool>(
                name: "IsTest",
                table: "Loans",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "QuotationId",
                table: "Loans",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ReplacesLoanId",
                table: "Loans",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ScheduleBaseJson",
                table: "Loans",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<DateOnly>(
                name: "StatementFrequencyAgreedOn",
                table: "Loans",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "CreditLifeOffered",
                table: "LoanProducts",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "FirstLoanMonthlyRatePercent",
                table: "LoanProducts",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "StressMarginPercent",
                table: "LoanProducts",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "BusinessBasis",
                table: "LoanApplications",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "BusinessPurpose",
                table: "LoanApplications",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "BusinessRevenueEstimate",
                table: "LoanApplications",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Channel",
                table: "LoanApplications",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "DecisionReasonCode",
                table: "LoanApplications",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DeclarationVersion",
                table: "LoanApplications",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "DeclarationsAt",
                table: "LoanApplications",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "DeclaredCourtOrder",
                table: "LoanApplications",
                type: "bit",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "DeclaredDebtReview",
                table: "LoanApplications",
                type: "bit",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "DeclaredExpenses",
                table: "LoanApplications",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "DeclaredObligations",
                table: "LoanApplications",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "GrossMonthlyIncome",
                table: "LoanApplications",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<bool>(
                name: "HouseholdShared",
                table: "LoanApplications",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "IncomeInconsistent",
                table: "LoanApplications",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "IncomeType",
                table: "LoanApplications",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "PayPeriodIncomesJson",
                table: "LoanApplications",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReplacementKind",
                table: "LoanApplications",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ReplacesLoanId",
                table: "LoanApplications",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "StatutoryDeductions",
                table: "LoanApplications",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<DateTime>(
                name: "TruthConfirmedAt",
                table: "LoanApplications",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "DebtReviewDate",
                table: "Customers",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DebtReviewReference",
                table: "Customers",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DebtReviewSource",
                table: "Customers",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DebtReviewStatus",
                table: "Customers",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "EmployerName",
                table: "Customers",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Employment",
                table: "Customers",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<bool>(
                name: "IsNaturalPerson",
                table: "Customers",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "PreferredDelivery",
                table: "Customers",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "PreferredLanguage",
                table: "Customers",
                type: "nvarchar(10)",
                maxLength: 10,
                nullable: false,
                defaultValue: "en");

            migrationBuilder.AddColumn<string>(
                name: "Section129Delivery",
                table: "Customers",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "Section129Location",
                table: "Customers",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "Section129PreferenceOn",
                table: "Customers",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "DocumentedMonthlyIncome",
                table: "CustomerDocuments",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Hash",
                table: "AuditLogs",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<bool>(
                name: "IsRead",
                table: "AuditLogs",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "PreviousHash",
                table: "AuditLogs",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "Reason",
                table: "AuditLogs",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "AssessedBy",
                table: "AffordabilityAssessments",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "nvarchar(100)",
                oldMaxLength: 100,
                oldNullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "AcceptedLowerExpenses",
                table: "AffordabilityAssessments",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "AnnexureACompleted",
                table: "AffordabilityAssessments",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "BureauIsSimulated",
                table: "AffordabilityAssessments",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "DeclaredExpenses",
                table: "AffordabilityAssessments",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "DiscretionaryAfterLoan",
                table: "AffordabilityAssessments",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "IncomeType",
                table: "AffordabilityAssessments",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "InputJson",
                table: "AffordabilityAssessments",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<int>(
                name: "LatePayments",
                table: "AffordabilityAssessments",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "LowerExpensesReason",
                table: "AffordabilityAssessments",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "MaxDaysInArrears",
                table: "AffordabilityAssessments",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "ObligationsSource",
                table: "AffordabilityAssessments",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "OverIndebtedness",
                table: "AffordabilityAssessments",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<bool>(
                name: "PriorDefaultOrEnforcement",
                table: "AffordabilityAssessments",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "ReasonCodes",
                table: "AffordabilityAssessments",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Result",
                table: "AffordabilityAssessments",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "StepsJson",
                table: "AffordabilityAssessments",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<bool>(
                name: "StressPassed",
                table: "AffordabilityAssessments",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "AccessRequests",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CustomerId = table.Column<int>(type: "int", nullable: false),
                    RequestedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    DueOn = table.Column<DateOnly>(type: "date", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    AnsweredAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    BundleHash = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    HandledBy = table.Column<string>(type: "nvarchar(max)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AccessRequests", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AdverseActionRequests",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    LoanId = table.Column<int>(type: "int", nullable: false),
                    Action = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    RequestedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    RequestedByUserId = table.Column<int>(type: "int", nullable: true),
                    RequestedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    IndependentReason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    DecidedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    DecidedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    TargetStatus = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AdverseActionRequests", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AdverseActionRequests_Loans_LoanId",
                        column: x => x.LoanId,
                        principalTable: "Loans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "BalanceRequests",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    LoanId = table.Column<int>(type: "int", nullable: false),
                    RequestedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Channel = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    PeriodFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    PeriodTo = table.Column<DateOnly>(type: "date", nullable: false),
                    Oral = table.Column<bool>(type: "bit", nullable: false),
                    CallNote = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    DueOn = table.Column<DateOnly>(type: "date", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Text = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    DeliveredAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    DeliveryProof = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    StaffOverride = table.Column<bool>(type: "bit", nullable: false),
                    Note = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    HandledBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BalanceRequests", x => x.Id);
                    table.ForeignKey(
                        name: "FK_BalanceRequests_Loans_LoanId",
                        column: x => x.LoanId,
                        principalTable: "Loans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "BureauChallenges",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CustomerId = table.Column<int>(type: "int", nullable: false),
                    LoanId = table.Column<int>(type: "int", nullable: false),
                    Description = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    RaisedOn = table.Column<DateOnly>(type: "date", nullable: false),
                    DoNotReport = table.Column<bool>(type: "bit", nullable: false),
                    EvidenceSearch = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Outcome = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    ClosedOn = table.Column<DateOnly>(type: "date", nullable: true),
                    HandledBy = table.Column<string>(type: "nvarchar(max)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BureauChallenges", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "BureauEvents",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    LoanId = table.Column<int>(type: "int", nullable: false),
                    CustomerId = table.Column<int>(type: "int", nullable: false),
                    Type = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    OccurredOn = table.Column<DateOnly>(type: "date", nullable: false),
                    PayloadJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Immediate = table.Column<bool>(type: "bit", nullable: false),
                    MustBeSentBy = table.Column<DateOnly>(type: "date", nullable: true),
                    HeldUntil = table.Column<DateOnly>(type: "date", nullable: true),
                    HeldReason = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    QueuedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    SubmittedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    Reference = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BureauEvents", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ChangeRequests",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    LoanId = table.Column<int>(type: "int", nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Subject = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    OldValue = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    NewValue = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    VariableRateLoan = table.Column<bool>(type: "bit", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    BlockedReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    RequestedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    RequestedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    NoticeDeliveredAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    EarliestEffective = table.Column<DateOnly>(type: "date", nullable: true),
                    EffectiveOn = table.Column<DateOnly>(type: "date", nullable: true),
                    AmendedAgreementDueBy = table.Column<DateOnly>(type: "date", nullable: true),
                    AmendedAgreementDeliveredAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    NoticeText = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    TermVersionId = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChangeRequests", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ChangeRequests_Loans_LoanId",
                        column: x => x.LoanId,
                        principalTable: "Loans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CommunicationItems",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Kind = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Title = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Body = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    LoanProductId = table.Column<int>(type: "int", nullable: false),
                    Channel = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    PricingHashAtApproval = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Author = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    AuthorUserId = table.Column<int>(type: "int", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ApprovedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    ApprovedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CommunicationItems", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CommunicationSends",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CommunicationItemId = table.Column<int>(type: "int", nullable: false),
                    CustomerId = table.Column<int>(type: "int", nullable: false),
                    Channel = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Audience = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    RenderedText = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    TextHash = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    SentAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Blocked = table.Column<bool>(type: "bit", nullable: false),
                    BlockedReason = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    SentBy = table.Column<string>(type: "nvarchar(max)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CommunicationSends", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Complaints",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Reference = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    CustomerId = table.Column<int>(type: "int", nullable: false),
                    LoanIdsJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    DisputeId = table.Column<int>(type: "int", nullable: true),
                    Category = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Description = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Channel = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ReceivedOn = table.Column<DateOnly>(type: "date", nullable: false),
                    Owner = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Route = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    RouteReference = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    RouteDate = table.Column<DateOnly>(type: "date", nullable: true),
                    ObjectionDueOn = table.Column<DateOnly>(type: "date", nullable: true),
                    ResponseDue = table.Column<DateOnly>(type: "date", nullable: false),
                    Escalated = table.Column<bool>(type: "bit", nullable: false),
                    Outcome = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Compensation = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    RootCause = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    ClosedOn = table.Column<DateOnly>(type: "date", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Complaints", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ComplianceExceptions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TestId = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Key = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    LoanId = table.Column<int>(type: "int", nullable: true),
                    Severity = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    NcaSection = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Description = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    RecommendedAction = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Owner = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    DetectedOn = table.Column<DateOnly>(type: "date", nullable: false),
                    DueOn = table.Column<DateOnly>(type: "date", nullable: false),
                    LastSeenOn = table.Column<DateOnly>(type: "date", nullable: false),
                    Escalated = table.Column<bool>(type: "bit", nullable: false),
                    ResolvedOn = table.Column<DateOnly>(type: "date", nullable: true),
                    ResolutionNotes = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ComplianceExceptions", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ComplianceObligations",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    LegalSource = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    Frequency = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    DueDateRule = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    NextDueDate = table.Column<DateOnly>(type: "date", nullable: true),
                    Owner = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Status = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    ReminderDaysBefore = table.Column<int>(type: "int", nullable: false),
                    EvidenceReference = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    LastSubmittedOn = table.Column<DateOnly>(type: "date", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ComplianceObligations", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ComplianceRuns",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    RunAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    RunBy = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    TestsRun = table.Column<int>(type: "int", nullable: false),
                    Findings = table.Column<int>(type: "int", nullable: false),
                    Critical = table.Column<int>(type: "int", nullable: false),
                    High = table.Column<int>(type: "int", nullable: false),
                    Medium = table.Column<int>(type: "int", nullable: false),
                    Low = table.Column<int>(type: "int", nullable: false),
                    OpenExceptions = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ComplianceRuns", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ConsentRecords",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CustomerId = table.Column<int>(type: "int", nullable: false),
                    Purpose = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Granted = table.Column<bool>(type: "bit", nullable: false),
                    TextVersion = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    RecordedBy = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    At = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ConsentRecords", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "DebtReviewCases",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CustomerId = table.Column<int>(type: "int", nullable: false),
                    ApplicationDate = table.Column<DateOnly>(type: "date", nullable: false),
                    CounsellorName = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CounsellorContact = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    LoanIdsJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Outcome = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    TerminationDecisionDue = table.Column<DateOnly>(type: "date", nullable: false),
                    TerminationNoticeOn = table.Column<DateOnly>(type: "date", nullable: true),
                    ResumedOn = table.Column<DateOnly>(type: "date", nullable: true),
                    OutcomeOn = table.Column<DateOnly>(type: "date", nullable: true),
                    ClearedOn = table.Column<DateOnly>(type: "date", nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DebtReviewCases", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "DecisionRecords",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    LoanApplicationId = table.Column<int>(type: "int", nullable: false),
                    DecidedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    DecidedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    IsManual = table.Column<bool>(type: "bit", nullable: false),
                    Outcome = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    RuleVersion = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    DominantReasonCode = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    DominantReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CanOfficerOverride = table.Column<bool>(type: "bit", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    ModelVersion = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    ModelScore = table.Column<decimal>(type: "decimal(9,2)", precision: 9, scale: 2, nullable: true),
                    RulesJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    InputJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    AffordabilityAssessmentId = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DecisionRecords", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DecisionRecords_LoanApplications_LoanApplicationId",
                        column: x => x.LoanApplicationId,
                        principalTable: "LoanApplications",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "DefaultEpisodes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    LoanId = table.Column<int>(type: "int", nullable: false),
                    StartDate = table.Column<DateOnly>(type: "date", nullable: false),
                    ArrearsAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    PrincipalAtDefault = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    BusinessDaysInDefault = table.Column<int>(type: "int", nullable: false),
                    CalendarDaysInDefault = table.Column<int>(type: "int", nullable: false),
                    Bucket = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    UnderRearrangement = table.Column<bool>(type: "bit", nullable: false),
                    InDuplumReached = table.Column<bool>(type: "bit", nullable: false),
                    ClosedOn = table.Column<DateOnly>(type: "date", nullable: true),
                    LastUpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DefaultEpisodes", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "DefaultNotices",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    LoanId = table.Column<int>(type: "int", nullable: false),
                    EpisodeId = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Text = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Hash = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Method = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Address = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    TrackingReference = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    PostalConfirmation = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    RecipientName = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    RecipientMark = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    DeliveredOn = table.Column<DateOnly>(type: "date", nullable: true),
                    CourtesyEmailAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    Response = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    ResponseOn = table.Column<DateOnly>(type: "date", nullable: true),
                    PlanKept = table.Column<bool>(type: "bit", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DefaultNotices", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "DeletionRequests",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    RecordType = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    RecordId = table.Column<int>(type: "int", nullable: false),
                    CustomerId = table.Column<int>(type: "int", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    RetentionEndsOn = table.Column<DateOnly>(type: "date", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    RequestedBy = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    RequestedByUserId = table.Column<int>(type: "int", nullable: true),
                    RequestedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ApprovedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    DecidedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    Certificate = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    CertificateHash = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    ExecutedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DeletionRequests", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "DeliveryRecords",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CustomerId = table.Column<int>(type: "int", nullable: false),
                    LoanApplicationId = table.Column<int>(type: "int", nullable: true),
                    DocumentType = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    DocumentId = table.Column<int>(type: "int", nullable: false),
                    DocumentHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Channel = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    SentAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Proof = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    SentBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    IsReplacementCopy = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DeliveryRecords", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DeliveryRecords_Customers_CustomerId",
                        column: x => x.CustomerId,
                        principalTable: "Customers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Disclosures",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CustomerId = table.Column<int>(type: "int", nullable: false),
                    Recipient = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    LegalBasis = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Purpose = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Details = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    RecordedBy = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    At = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Disclosures", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Disputes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    DisputeNumber = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    LoanId = table.Column<int>(type: "int", nullable: false),
                    ReceivedOn = table.Column<DateOnly>(type: "date", nullable: false),
                    Channel = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Reasons = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                    Attachments = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    EntryIdsJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    DisputedAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    ResponseDue = table.Column<DateOnly>(type: "date", nullable: false),
                    AnsweredAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    EntryWasWrong = table.Column<bool>(type: "bit", nullable: true),
                    ResponseText = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Outcome = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    ReferenceNumber = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    ClosedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    HandledBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Disputes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Disputes_Loans_LoanId",
                        column: x => x.LoanId,
                        principalTable: "Loans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "DocumentTemplates",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Type = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Language = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Body = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    EffectiveFrom = table.Column<DateOnly>(type: "date", nullable: true),
                    ClauseScanJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    PlainLanguageJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    CreatedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ReviewedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    ReviewedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ReviewNote = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DocumentTemplates", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "EnforcementRecords",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    LoanId = table.Column<int>(type: "int", nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    EligibilityJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Notes = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EnforcementRecords", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ExportRecords",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Kind = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    Purpose = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Scope = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    RowCount = table.Column<int>(type: "int", nullable: false),
                    ContentHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    ExportedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    ExportedByUserId = table.Column<int>(type: "int", nullable: true),
                    At = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExportRecords", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "IdentityVerifications",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CustomerId = table.Column<int>(type: "int", nullable: false),
                    Method = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Result = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    VerifiedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    VerifiedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Notes = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_IdentityVerifications", x => x.Id);
                    table.ForeignKey(
                        name: "FK_IdentityVerifications_Customers_CustomerId",
                        column: x => x.CustomerId,
                        principalTable: "Customers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "LedgerEntries",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    LoanId = table.Column<int>(type: "int", nullable: false),
                    Type = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Component = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Direction = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    AmountCents = table.Column<long>(type: "bigint", nullable: false),
                    ValueDate = table.Column<DateOnly>(type: "date", nullable: false),
                    PostingDate = table.Column<DateTime>(type: "datetime2", nullable: false),
                    PostedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Reference = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    ReversesEntryId = table.Column<long>(type: "bigint", nullable: true),
                    PaymentId = table.Column<int>(type: "int", nullable: true),
                    InstallmentNumber = table.Column<int>(type: "int", nullable: true),
                    PreviousHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Hash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LedgerEntries", x => x.Id);
                    table.ForeignKey(
                        name: "FK_LedgerEntries_Loans_LoanId",
                        column: x => x.LoanId,
                        principalTable: "Loans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "LegalHolds",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CustomerId = table.Column<int>(type: "int", nullable: true),
                    LoanId = table.Column<int>(type: "int", nullable: true),
                    Reason = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    PlacedBy = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    PlacedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ReleasedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ReleasedBy = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LegalHolds", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "LegalOrders",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    LoanId = table.Column<int>(type: "int", nullable: false),
                    Type = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    OrderDate = table.Column<DateOnly>(type: "date", nullable: false),
                    EffectiveFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    EffectiveTo = table.Column<DateOnly>(type: "date", nullable: true),
                    CopyReference = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Notes = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    RestructureMonths = table.Column<int>(type: "int", nullable: true),
                    RestructureRatePercent = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    RestructureServiceFee = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    Status = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    RecordedBy = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    RecordedByUserId = table.Column<int>(type: "int", nullable: true),
                    RecordedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ApprovedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    DecidedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    EffectJson = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LegalOrders", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "LendingRegistrations",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    RegistrationNumber = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    CertificateIssueDate = table.Column<DateOnly>(type: "date", nullable: true),
                    RegisteredActivities = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    Conditions = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    SandboxMode = table.Column<bool>(type: "bit", nullable: false),
                    EmergencyStop = table.Column<bool>(type: "bit", nullable: false),
                    EmergencyStopReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    EmergencyStopAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    AppliedOverride = table.Column<bool>(type: "bit", nullable: false),
                    AppliedOverrideLegalAdvice = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    AppliedOverrideBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    AppliedOverrideAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LendingRegistrations", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "LoanStateChanges",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    LoanId = table.Column<int>(type: "int", nullable: false),
                    From = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    To = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Actor = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Evidence = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    ApprovalRequestId = table.Column<int>(type: "int", nullable: true),
                    At = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LoanStateChanges", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "LoanTermVersions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    LoanId = table.Column<int>(type: "int", nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false),
                    EffectiveFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    Source = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    ScheduleJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    MonthlyRatePercent = table.Column<decimal>(type: "decimal(9,4)", precision: 9, scale: 4, nullable: false),
                    MonthlyServiceFee = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    TermMonths = table.Column<int>(type: "int", nullable: false),
                    Note = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LoanTermVersions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_LoanTermVersions_Loans_LoanId",
                        column: x => x.LoanId,
                        principalTable: "Loans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MarketingPreferences",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CustomerId = table.Column<int>(type: "int", nullable: false),
                    OptOutTelemarketing = table.Column<bool>(type: "bit", nullable: false),
                    OptOutListSharing = table.Column<bool>(type: "bit", nullable: false),
                    OptOutMassMessages = table.Column<bool>(type: "bit", nullable: false),
                    DeclineLimitIncreases = table.Column<bool>(type: "bit", nullable: false),
                    TextVersion = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ChosenAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Channel = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ChosenBy = table.Column<string>(type: "nvarchar(max)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MarketingPreferences", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "NoticeAddresses",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CustomerId = table.Column<int>(type: "int", nullable: false),
                    Address = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    Source = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    RecordedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    RecordedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_NoticeAddresses", x => x.Id);
                    table.ForeignKey(
                        name: "FK_NoticeAddresses_Customers_CustomerId",
                        column: x => x.CustomerId,
                        principalTable: "Customers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PaymentAuthorisations",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CustomerId = table.Column<int>(type: "int", nullable: false),
                    LoanId = table.Column<int>(type: "int", nullable: false),
                    BankName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    AccountHolder = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    AccountMasked = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    AccountToken = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    MaxAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    FormulaIsAmountDue = table.Column<bool>(type: "bit", nullable: false),
                    PermittedDays = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ConsentEvidence = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    ReducedToWritingOn = table.Column<DateOnly>(type: "date", nullable: true),
                    Form27SentAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    Form27Proof = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    Status = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    EndedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    EndedReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PaymentAuthorisations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PaymentAuthorisations_Customers_CustomerId",
                        column: x => x.CustomerId,
                        principalTable: "Customers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PaymentAuthorisations_Loans_LoanId",
                        column: x => x.LoanId,
                        principalTable: "Loans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PreListingNotices",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CustomerId = table.Column<int>(type: "int", nullable: false),
                    LoanId = table.Column<int>(type: "int", nullable: false),
                    BureauEventId = table.Column<int>(type: "int", nullable: true),
                    AdverseInformation = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    SentAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    HoldUntil = table.Column<DateOnly>(type: "date", nullable: false),
                    CopyRequestedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CopySentAt = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PreListingNotices", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Premises",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Address = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    DisplayConfirmedOn = table.Column<DateOnly>(type: "date", nullable: true),
                    DisplayConfirmedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    CertificateId = table.Column<int>(type: "int", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Premises", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PrescriptionEvents",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    LoanId = table.Column<int>(type: "int", nullable: false),
                    Type = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    Note = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    RecordedBy = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    RecordedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PrescriptionEvents", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PublicHolidays",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    AddedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    AddedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PublicHolidays", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Quotations",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    QuotationNumber = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    LoanApplicationId = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    PresentedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ExpiresOn = table.Column<DateOnly>(type: "date", nullable: false),
                    StartDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Principal = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    TermMonths = table.Column<int>(type: "int", nullable: false),
                    SizeCategory = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    SubSector = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    IsFirstLoanOfYear = table.Column<bool>(type: "bit", nullable: false),
                    MonthlyRatePercent = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    AnnualEquivalentPercent = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    InitiationFee = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    ServiceFeePerMonth = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Insurance = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    InsurancePremiumPerMonth = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    VatOnFees = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    TotalInterest = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    TotalCostOfCredit = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    TotalRepayable = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    FirstInstalment = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    ScheduleJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    PricingRuleVersion = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    RulesSnapshotJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    TemplateVersion = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    ReplacedLoanId = table.Column<int>(type: "int", nullable: true),
                    SettlementValue = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    NetProceeds = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Language = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    RegistrationNumber = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    IsTest = table.Column<bool>(type: "bit", nullable: false),
                    DeliveredAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    DeliveredVia = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    DeliveryProof = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    AcceptedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    DocumentText = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    DocumentHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Quotations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Quotations_LoanApplications_LoanApplicationId",
                        column: x => x.LoanApplicationId,
                        principalTable: "LoanApplications",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ReasonRequests",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    LoanApplicationId = table.Column<int>(type: "int", nullable: false),
                    RequestedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    RequestedVia = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    DueOn = table.Column<DateOnly>(type: "date", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    DominantReasonCode = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    LetterText = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    LetterHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    TemplateVersion = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    LetterAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    DeliveredAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    DeliveredVia = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    DeliveryProof = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    HandledBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReasonRequests", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ReasonRequests_LoanApplications_LoanApplicationId",
                        column: x => x.LoanApplicationId,
                        principalTable: "LoanApplications",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "RegistrationCertificates",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    RegistrationNumber = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    FileName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    ContentType = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Content = table.Column<byte[]>(type: "varbinary(max)", nullable: false),
                    SizeBytes = table.Column<long>(type: "bigint", nullable: false),
                    ContentHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    UploadedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    UploadedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RegistrationCertificates", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "RegulatoryParameters",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Key = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Category = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    ValueType = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Value = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: true),
                    Unit = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    LegalSource = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    Verification = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    IsMandatory = table.Column<bool>(type: "bit", nullable: false),
                    EffectiveFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    EffectiveTo = table.Column<DateOnly>(type: "date", nullable: true),
                    Status = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    ProposedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    ProposedByUserId = table.Column<int>(type: "int", nullable: true),
                    ProposedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ChangeReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    ReviewedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    ReviewedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ReviewNote = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RegulatoryParameters", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "RightsFlags",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CustomerId = table.Column<int>(type: "int", nullable: false),
                    LoanId = table.Column<int>(type: "int", nullable: true),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    SourceType = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    SourceId = table.Column<int>(type: "int", nullable: true),
                    SetOn = table.Column<DateOnly>(type: "date", nullable: false),
                    ActiveUntil = table.Column<DateOnly>(type: "date", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RightsFlags", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RightsFlags_Customers_CustomerId",
                        column: x => x.CustomerId,
                        principalTable: "Customers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ScoringModels",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Role = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    VariablesJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    BaseScore = table.Column<decimal>(type: "decimal(9,2)", precision: 9, scale: 2, nullable: false),
                    CutOff = table.Column<decimal>(type: "decimal(9,2)", precision: 9, scale: 2, nullable: false),
                    Notes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    TestResultsJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Author = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    AuthorUserId = table.Column<int>(type: "int", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Approver = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    ApprovedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    EffectiveFrom = table.Column<DateOnly>(type: "date", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ScoringModels", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SettlementQuotes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    QuoteNumber = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    LoanId = table.Column<int>(type: "int", nullable: false),
                    RequestedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    DueBy = table.Column<DateOnly>(type: "date", nullable: false),
                    SettlementDate = table.Column<DateOnly>(type: "date", nullable: false),
                    PrincipalCents = table.Column<long>(type: "bigint", nullable: false),
                    InterestCents = table.Column<long>(type: "bigint", nullable: false),
                    FeesCents = table.Column<long>(type: "bigint", nullable: false),
                    TotalCents = table.Column<long>(type: "bigint", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    DeliveredAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    DeliveryProof = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    ValidUntil = table.Column<DateOnly>(type: "date", nullable: true),
                    Text = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Hash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SettlementQuotes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SettlementQuotes_Loans_LoanId",
                        column: x => x.LoanId,
                        principalTable: "Loans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "StaffTasks",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Kind = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    LoanId = table.Column<int>(type: "int", nullable: true),
                    Title = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Details = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    DueOn = table.Column<DateOnly>(type: "date", nullable: false),
                    Done = table.Column<bool>(type: "bit", nullable: false),
                    DoneBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    DoneAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ApprovedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StaffTasks", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Statements",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    StatementNumber = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    LoanId = table.Column<int>(type: "int", nullable: false),
                    PeriodStart = table.Column<DateOnly>(type: "date", nullable: false),
                    PeriodEnd = table.Column<DateOnly>(type: "date", nullable: false),
                    OpeningCents = table.Column<long>(type: "bigint", nullable: false),
                    ClosingCents = table.Column<long>(type: "bigint", nullable: false),
                    ArrearsAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Text = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Hash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    TemplateVersion = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    IsDuplicate = table.Column<bool>(type: "bit", nullable: false),
                    GeneratedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    DeliveredAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    DeliveredVia = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    DeliveryProof = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Statements", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Statements_Loans_LoanId",
                        column: x => x.LoanId,
                        principalTable: "Loans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CollectionItems",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CollectionDate = table.Column<DateOnly>(type: "date", nullable: false),
                    AuthorisationId = table.Column<int>(type: "int", nullable: false),
                    LoanId = table.Column<int>(type: "int", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    AccountToken = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Allowed = table.Column<bool>(type: "bit", nullable: false),
                    BlockedReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    FileName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CollectionItems", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CollectionItems_PaymentAuthorisations_AuthorisationId",
                        column: x => x.AuthorisationId,
                        principalTable: "PaymentAuthorisations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CreditAgreements",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    AgreementNumber = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    LoanApplicationId = table.Column<int>(type: "int", nullable: false),
                    QuotationId = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Language = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    TemplateVersion = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    DocumentText = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    DocumentHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    ClauseScanJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    IsTest = table.Column<bool>(type: "bit", nullable: false),
                    SignatureMethod = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    SignedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    SignedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    SignatureReference = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    EvidenceJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    SigningPlace = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    SigningLocation = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    OriginationChannel = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    SigningExceptionReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    SigningExceptionBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CreditAgreements", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CreditAgreements_LoanApplications_LoanApplicationId",
                        column: x => x.LoanApplicationId,
                        principalTable: "LoanApplications",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CreditAgreements_Quotations_QuotationId",
                        column: x => x.QuotationId,
                        principalTable: "Quotations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "UnderstandingChecks",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    LoanApplicationId = table.Column<int>(type: "int", nullable: false),
                    QuotationId = table.Column<int>(type: "int", nullable: false),
                    StartedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CompletedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    QuestionsJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    AnswersJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    QuestionCount = table.Column<int>(type: "int", nullable: false),
                    CorrectCount = table.Column<int>(type: "int", nullable: false),
                    TimeTakenSeconds = table.Column<int>(type: "int", nullable: true),
                    Passed = table.Column<bool>(type: "bit", nullable: true),
                    StaffCleared = table.Column<bool>(type: "bit", nullable: true),
                    ReviewedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    ReviewedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ReviewNote = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UnderstandingChecks", x => x.Id);
                    table.ForeignKey(
                        name: "FK_UnderstandingChecks_LoanApplications_LoanApplicationId",
                        column: x => x.LoanApplicationId,
                        principalTable: "LoanApplications",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_UnderstandingChecks_Quotations_QuotationId",
                        column: x => x.QuotationId,
                        principalTable: "Quotations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ChallengerRuns",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    LoanApplicationId = table.Column<int>(type: "int", nullable: false),
                    ScoringModelId = table.Column<int>(type: "int", nullable: false),
                    Score = table.Column<decimal>(type: "decimal(9,2)", precision: 9, scale: 2, nullable: false),
                    WouldApprove = table.Column<bool>(type: "bit", nullable: false),
                    LiveOutcome = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    RunAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChallengerRuns", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ChallengerRuns_LoanApplications_LoanApplicationId",
                        column: x => x.LoanApplicationId,
                        principalTable: "LoanApplications",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ChallengerRuns_ScoringModels_ScoringModelId",
                        column: x => x.ScoringModelId,
                        principalTable: "ScoringModels",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.UpdateData(
                table: "LoanProducts",
                keyColumn: "Id",
                keyValue: 1,
                columns: new[] { "CreditLifeOffered", "Description", "FirstLoanMonthlyRatePercent", "MaxAmount", "MaxTermMonths", "MinAmount", "MinTermMonths", "Name", "StressMarginPercent", "SubsequentLoanMonthlyRatePercent" },
                values: new object[] { false, "Short term credit of up to R8 000 over at most six months.", 5m, 8000m, 6, 500m, 1, "Short Term Loan", 10m, 3m });

            migrationBuilder.CreateIndex(
                name: "IX_Users_CustomerId",
                table: "Users",
                column: "CustomerId",
                unique: true,
                filter: "[CustomerId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AdverseActionRequests_LoanId",
                table: "AdverseActionRequests",
                column: "LoanId");

            migrationBuilder.CreateIndex(
                name: "IX_AdverseActionRequests_Status_RequestedAt",
                table: "AdverseActionRequests",
                columns: new[] { "Status", "RequestedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_BalanceRequests_LoanId_RequestedAt",
                table: "BalanceRequests",
                columns: new[] { "LoanId", "RequestedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_BureauEvents_Status_LoanId",
                table: "BureauEvents",
                columns: new[] { "Status", "LoanId" });

            migrationBuilder.CreateIndex(
                name: "IX_ChallengerRuns_LoanApplicationId",
                table: "ChallengerRuns",
                column: "LoanApplicationId");

            migrationBuilder.CreateIndex(
                name: "IX_ChallengerRuns_ScoringModelId_RunAt",
                table: "ChallengerRuns",
                columns: new[] { "ScoringModelId", "RunAt" });

            migrationBuilder.CreateIndex(
                name: "IX_ChangeRequests_LoanId_Status",
                table: "ChangeRequests",
                columns: new[] { "LoanId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_CollectionItems_AuthorisationId",
                table: "CollectionItems",
                column: "AuthorisationId");

            migrationBuilder.CreateIndex(
                name: "IX_CollectionItems_CollectionDate",
                table: "CollectionItems",
                column: "CollectionDate");

            migrationBuilder.CreateIndex(
                name: "IX_Complaints_Reference",
                table: "Complaints",
                column: "Reference",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ComplianceExceptions_TestId_Key",
                table: "ComplianceExceptions",
                columns: new[] { "TestId", "Key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CreditAgreements_AgreementNumber",
                table: "CreditAgreements",
                column: "AgreementNumber",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CreditAgreements_LoanApplicationId",
                table: "CreditAgreements",
                column: "LoanApplicationId");

            migrationBuilder.CreateIndex(
                name: "IX_CreditAgreements_QuotationId",
                table: "CreditAgreements",
                column: "QuotationId");

            migrationBuilder.CreateIndex(
                name: "IX_DecisionRecords_LoanApplicationId_DecidedAt",
                table: "DecisionRecords",
                columns: new[] { "LoanApplicationId", "DecidedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_DefaultEpisodes_LoanId_ClosedOn",
                table: "DefaultEpisodes",
                columns: new[] { "LoanId", "ClosedOn" });

            migrationBuilder.CreateIndex(
                name: "IX_DefaultNotices_LoanId",
                table: "DefaultNotices",
                column: "LoanId");

            migrationBuilder.CreateIndex(
                name: "IX_DeliveryRecords_CustomerId_SentAt",
                table: "DeliveryRecords",
                columns: new[] { "CustomerId", "SentAt" });

            migrationBuilder.CreateIndex(
                name: "IX_DeliveryRecords_DocumentType_DocumentId",
                table: "DeliveryRecords",
                columns: new[] { "DocumentType", "DocumentId" });

            migrationBuilder.CreateIndex(
                name: "IX_Disputes_DisputeNumber",
                table: "Disputes",
                column: "DisputeNumber",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Disputes_LoanId_Status",
                table: "Disputes",
                columns: new[] { "LoanId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_DocumentTemplates_Type_Language_Version",
                table: "DocumentTemplates",
                columns: new[] { "Type", "Language", "Version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ExportRecords_At",
                table: "ExportRecords",
                column: "At");

            migrationBuilder.CreateIndex(
                name: "IX_IdentityVerifications_CustomerId_VerifiedAt",
                table: "IdentityVerifications",
                columns: new[] { "CustomerId", "VerifiedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_LedgerEntries_LoanId_Id",
                table: "LedgerEntries",
                columns: new[] { "LoanId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_LoanStateChanges_LoanId",
                table: "LoanStateChanges",
                column: "LoanId");

            migrationBuilder.CreateIndex(
                name: "IX_LoanTermVersions_LoanId_Version",
                table: "LoanTermVersions",
                columns: new[] { "LoanId", "Version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MarketingPreferences_CustomerId_ChosenAt",
                table: "MarketingPreferences",
                columns: new[] { "CustomerId", "ChosenAt" });

            migrationBuilder.CreateIndex(
                name: "IX_NoticeAddresses_CustomerId_RecordedAt",
                table: "NoticeAddresses",
                columns: new[] { "CustomerId", "RecordedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_PaymentAuthorisations_CustomerId",
                table: "PaymentAuthorisations",
                column: "CustomerId");

            migrationBuilder.CreateIndex(
                name: "IX_PaymentAuthorisations_LoanId_Status",
                table: "PaymentAuthorisations",
                columns: new[] { "LoanId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_PublicHolidays_Date",
                table: "PublicHolidays",
                column: "Date",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Quotations_LoanApplicationId_Status",
                table: "Quotations",
                columns: new[] { "LoanApplicationId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_Quotations_QuotationNumber",
                table: "Quotations",
                column: "QuotationNumber",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ReasonRequests_LoanApplicationId",
                table: "ReasonRequests",
                column: "LoanApplicationId");

            migrationBuilder.CreateIndex(
                name: "IX_ReasonRequests_Status_DueOn",
                table: "ReasonRequests",
                columns: new[] { "Status", "DueOn" });

            migrationBuilder.CreateIndex(
                name: "IX_RegulatoryParameters_Key_EffectiveFrom",
                table: "RegulatoryParameters",
                columns: new[] { "Key", "EffectiveFrom" });

            migrationBuilder.CreateIndex(
                name: "IX_RegulatoryParameters_Status",
                table: "RegulatoryParameters",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_RightsFlags_CustomerId_ActiveUntil",
                table: "RightsFlags",
                columns: new[] { "CustomerId", "ActiveUntil" });

            migrationBuilder.CreateIndex(
                name: "IX_ScoringModels_Name_Version",
                table: "ScoringModels",
                columns: new[] { "Name", "Version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SettlementQuotes_LoanId_RequestedAt",
                table: "SettlementQuotes",
                columns: new[] { "LoanId", "RequestedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_SettlementQuotes_QuoteNumber",
                table: "SettlementQuotes",
                column: "QuoteNumber",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_StaffTasks_Done_DueOn",
                table: "StaffTasks",
                columns: new[] { "Done", "DueOn" });

            migrationBuilder.CreateIndex(
                name: "IX_Statements_LoanId_PeriodEnd",
                table: "Statements",
                columns: new[] { "LoanId", "PeriodEnd" });

            migrationBuilder.CreateIndex(
                name: "IX_Statements_StatementNumber",
                table: "Statements",
                column: "StatementNumber",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_UnderstandingChecks_LoanApplicationId",
                table: "UnderstandingChecks",
                column: "LoanApplicationId");

            migrationBuilder.CreateIndex(
                name: "IX_UnderstandingChecks_QuotationId",
                table: "UnderstandingChecks",
                column: "QuotationId");

            migrationBuilder.AddForeignKey(
                name: "FK_Users_Customers_CustomerId",
                table: "Users",
                column: "CustomerId",
                principalTable: "Customers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Users_Customers_CustomerId",
                table: "Users");

            migrationBuilder.DropTable(
                name: "AccessRequests");

            migrationBuilder.DropTable(
                name: "AdverseActionRequests");

            migrationBuilder.DropTable(
                name: "BalanceRequests");

            migrationBuilder.DropTable(
                name: "BureauChallenges");

            migrationBuilder.DropTable(
                name: "BureauEvents");

            migrationBuilder.DropTable(
                name: "ChallengerRuns");

            migrationBuilder.DropTable(
                name: "ChangeRequests");

            migrationBuilder.DropTable(
                name: "CollectionItems");

            migrationBuilder.DropTable(
                name: "CommunicationItems");

            migrationBuilder.DropTable(
                name: "CommunicationSends");

            migrationBuilder.DropTable(
                name: "Complaints");

            migrationBuilder.DropTable(
                name: "ComplianceExceptions");

            migrationBuilder.DropTable(
                name: "ComplianceObligations");

            migrationBuilder.DropTable(
                name: "ComplianceRuns");

            migrationBuilder.DropTable(
                name: "ConsentRecords");

            migrationBuilder.DropTable(
                name: "CreditAgreements");

            migrationBuilder.DropTable(
                name: "DebtReviewCases");

            migrationBuilder.DropTable(
                name: "DecisionRecords");

            migrationBuilder.DropTable(
                name: "DefaultEpisodes");

            migrationBuilder.DropTable(
                name: "DefaultNotices");

            migrationBuilder.DropTable(
                name: "DeletionRequests");

            migrationBuilder.DropTable(
                name: "DeliveryRecords");

            migrationBuilder.DropTable(
                name: "Disclosures");

            migrationBuilder.DropTable(
                name: "Disputes");

            migrationBuilder.DropTable(
                name: "DocumentTemplates");

            migrationBuilder.DropTable(
                name: "EnforcementRecords");

            migrationBuilder.DropTable(
                name: "ExportRecords");

            migrationBuilder.DropTable(
                name: "IdentityVerifications");

            migrationBuilder.DropTable(
                name: "LedgerEntries");

            migrationBuilder.DropTable(
                name: "LegalHolds");

            migrationBuilder.DropTable(
                name: "LegalOrders");

            migrationBuilder.DropTable(
                name: "LendingRegistrations");

            migrationBuilder.DropTable(
                name: "LoanStateChanges");

            migrationBuilder.DropTable(
                name: "LoanTermVersions");

            migrationBuilder.DropTable(
                name: "MarketingPreferences");

            migrationBuilder.DropTable(
                name: "NoticeAddresses");

            migrationBuilder.DropTable(
                name: "PreListingNotices");

            migrationBuilder.DropTable(
                name: "Premises");

            migrationBuilder.DropTable(
                name: "PrescriptionEvents");

            migrationBuilder.DropTable(
                name: "PublicHolidays");

            migrationBuilder.DropTable(
                name: "ReasonRequests");

            migrationBuilder.DropTable(
                name: "RegistrationCertificates");

            migrationBuilder.DropTable(
                name: "RegulatoryParameters");

            migrationBuilder.DropTable(
                name: "RightsFlags");

            migrationBuilder.DropTable(
                name: "SettlementQuotes");

            migrationBuilder.DropTable(
                name: "StaffTasks");

            migrationBuilder.DropTable(
                name: "Statements");

            migrationBuilder.DropTable(
                name: "UnderstandingChecks");

            migrationBuilder.DropTable(
                name: "ScoringModels");

            migrationBuilder.DropTable(
                name: "PaymentAuthorisations");

            migrationBuilder.DropTable(
                name: "Quotations");

            migrationBuilder.DropIndex(
                name: "IX_Users_CustomerId",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "AccessExpiresAt",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "AccessGrantedBy",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "AccessReason",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "CustomerId",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "Role",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "InitiationFeeShare",
                table: "RepaymentSchedules");

            migrationBuilder.DropColumn(
                name: "IsSettlement",
                table: "Payments");

            migrationBuilder.DropColumn(
                name: "ReversalReason",
                table: "Payments");

            migrationBuilder.DropColumn(
                name: "ReversedAt",
                table: "Payments");

            migrationBuilder.DropColumn(
                name: "AgreementId",
                table: "Loans");

            migrationBuilder.DropColumn(
                name: "ClosedOn",
                table: "Loans");

            migrationBuilder.DropColumn(
                name: "FirstDefaultDate",
                table: "Loans");

            migrationBuilder.DropColumn(
                name: "InsurancePremium",
                table: "Loans");

            migrationBuilder.DropColumn(
                name: "IsTest",
                table: "Loans");

            migrationBuilder.DropColumn(
                name: "QuotationId",
                table: "Loans");

            migrationBuilder.DropColumn(
                name: "ReplacesLoanId",
                table: "Loans");

            migrationBuilder.DropColumn(
                name: "ScheduleBaseJson",
                table: "Loans");

            migrationBuilder.DropColumn(
                name: "StatementFrequencyAgreedOn",
                table: "Loans");

            migrationBuilder.DropColumn(
                name: "CreditLifeOffered",
                table: "LoanProducts");

            migrationBuilder.DropColumn(
                name: "FirstLoanMonthlyRatePercent",
                table: "LoanProducts");

            migrationBuilder.DropColumn(
                name: "StressMarginPercent",
                table: "LoanProducts");

            migrationBuilder.DropColumn(
                name: "BusinessBasis",
                table: "LoanApplications");

            migrationBuilder.DropColumn(
                name: "BusinessPurpose",
                table: "LoanApplications");

            migrationBuilder.DropColumn(
                name: "BusinessRevenueEstimate",
                table: "LoanApplications");

            migrationBuilder.DropColumn(
                name: "Channel",
                table: "LoanApplications");

            migrationBuilder.DropColumn(
                name: "DecisionReasonCode",
                table: "LoanApplications");

            migrationBuilder.DropColumn(
                name: "DeclarationVersion",
                table: "LoanApplications");

            migrationBuilder.DropColumn(
                name: "DeclarationsAt",
                table: "LoanApplications");

            migrationBuilder.DropColumn(
                name: "DeclaredCourtOrder",
                table: "LoanApplications");

            migrationBuilder.DropColumn(
                name: "DeclaredDebtReview",
                table: "LoanApplications");

            migrationBuilder.DropColumn(
                name: "DeclaredExpenses",
                table: "LoanApplications");

            migrationBuilder.DropColumn(
                name: "DeclaredObligations",
                table: "LoanApplications");

            migrationBuilder.DropColumn(
                name: "GrossMonthlyIncome",
                table: "LoanApplications");

            migrationBuilder.DropColumn(
                name: "HouseholdShared",
                table: "LoanApplications");

            migrationBuilder.DropColumn(
                name: "IncomeInconsistent",
                table: "LoanApplications");

            migrationBuilder.DropColumn(
                name: "IncomeType",
                table: "LoanApplications");

            migrationBuilder.DropColumn(
                name: "PayPeriodIncomesJson",
                table: "LoanApplications");

            migrationBuilder.DropColumn(
                name: "ReplacementKind",
                table: "LoanApplications");

            migrationBuilder.DropColumn(
                name: "ReplacesLoanId",
                table: "LoanApplications");

            migrationBuilder.DropColumn(
                name: "StatutoryDeductions",
                table: "LoanApplications");

            migrationBuilder.DropColumn(
                name: "TruthConfirmedAt",
                table: "LoanApplications");

            migrationBuilder.DropColumn(
                name: "DebtReviewDate",
                table: "Customers");

            migrationBuilder.DropColumn(
                name: "DebtReviewReference",
                table: "Customers");

            migrationBuilder.DropColumn(
                name: "DebtReviewSource",
                table: "Customers");

            migrationBuilder.DropColumn(
                name: "DebtReviewStatus",
                table: "Customers");

            migrationBuilder.DropColumn(
                name: "EmployerName",
                table: "Customers");

            migrationBuilder.DropColumn(
                name: "Employment",
                table: "Customers");

            migrationBuilder.DropColumn(
                name: "IsNaturalPerson",
                table: "Customers");

            migrationBuilder.DropColumn(
                name: "PreferredDelivery",
                table: "Customers");

            migrationBuilder.DropColumn(
                name: "PreferredLanguage",
                table: "Customers");

            migrationBuilder.DropColumn(
                name: "Section129Delivery",
                table: "Customers");

            migrationBuilder.DropColumn(
                name: "Section129Location",
                table: "Customers");

            migrationBuilder.DropColumn(
                name: "Section129PreferenceOn",
                table: "Customers");

            migrationBuilder.DropColumn(
                name: "DocumentedMonthlyIncome",
                table: "CustomerDocuments");

            migrationBuilder.DropColumn(
                name: "Hash",
                table: "AuditLogs");

            migrationBuilder.DropColumn(
                name: "IsRead",
                table: "AuditLogs");

            migrationBuilder.DropColumn(
                name: "PreviousHash",
                table: "AuditLogs");

            migrationBuilder.DropColumn(
                name: "Reason",
                table: "AuditLogs");

            migrationBuilder.DropColumn(
                name: "AcceptedLowerExpenses",
                table: "AffordabilityAssessments");

            migrationBuilder.DropColumn(
                name: "AnnexureACompleted",
                table: "AffordabilityAssessments");

            migrationBuilder.DropColumn(
                name: "BureauIsSimulated",
                table: "AffordabilityAssessments");

            migrationBuilder.DropColumn(
                name: "DeclaredExpenses",
                table: "AffordabilityAssessments");

            migrationBuilder.DropColumn(
                name: "DiscretionaryAfterLoan",
                table: "AffordabilityAssessments");

            migrationBuilder.DropColumn(
                name: "IncomeType",
                table: "AffordabilityAssessments");

            migrationBuilder.DropColumn(
                name: "InputJson",
                table: "AffordabilityAssessments");

            migrationBuilder.DropColumn(
                name: "LatePayments",
                table: "AffordabilityAssessments");

            migrationBuilder.DropColumn(
                name: "LowerExpensesReason",
                table: "AffordabilityAssessments");

            migrationBuilder.DropColumn(
                name: "MaxDaysInArrears",
                table: "AffordabilityAssessments");

            migrationBuilder.DropColumn(
                name: "ObligationsSource",
                table: "AffordabilityAssessments");

            migrationBuilder.DropColumn(
                name: "OverIndebtedness",
                table: "AffordabilityAssessments");

            migrationBuilder.DropColumn(
                name: "PriorDefaultOrEnforcement",
                table: "AffordabilityAssessments");

            migrationBuilder.DropColumn(
                name: "ReasonCodes",
                table: "AffordabilityAssessments");

            migrationBuilder.DropColumn(
                name: "Result",
                table: "AffordabilityAssessments");

            migrationBuilder.DropColumn(
                name: "StepsJson",
                table: "AffordabilityAssessments");

            migrationBuilder.DropColumn(
                name: "StressPassed",
                table: "AffordabilityAssessments");

            migrationBuilder.DropSequence(
                name: "AgreementNumberSeq");

            migrationBuilder.DropSequence(
                name: "ComplaintNumberSeq");

            migrationBuilder.DropSequence(
                name: "DisputeNumberSeq");

            migrationBuilder.DropSequence(
                name: "QuotationNumberSeq");

            migrationBuilder.DropSequence(
                name: "SettlementQuoteNumberSeq");

            migrationBuilder.DropSequence(
                name: "StatementNumberSeq");

            migrationBuilder.RenameColumn(
                name: "StatementIntervalMonths",
                table: "Loans",
                newName: "ArrearsGraceDays");

            migrationBuilder.RenameColumn(
                name: "MonthlyInterestRatePercent",
                table: "Loans",
                newName: "LateFeeAmount");

            migrationBuilder.RenameColumn(
                name: "SubsequentLoanMonthlyRatePercent",
                table: "LoanProducts",
                newName: "LateFeeAmount");

            migrationBuilder.RenameColumn(
                name: "StressedInstalment",
                table: "AffordabilityAssessments",
                newName: "StressedInstallment");

            migrationBuilder.RenameColumn(
                name: "StressedDiscretionaryAfterLoan",
                table: "AffordabilityAssessments",
                newName: "StressedDisposableAfterLoan");

            migrationBuilder.RenameColumn(
                name: "StressMarginPercent",
                table: "AffordabilityAssessments",
                newName: "ProposedInstallment");

            migrationBuilder.RenameColumn(
                name: "StatutoryDeductions",
                table: "AffordabilityAssessments",
                newName: "NetMonthlyIncome");

            migrationBuilder.RenameColumn(
                name: "RuleVersion",
                table: "AffordabilityAssessments",
                newName: "Outcome");

            migrationBuilder.RenameColumn(
                name: "ProposedInstalment",
                table: "AffordabilityAssessments",
                newName: "MonthlyExpenses");

            migrationBuilder.RenameColumn(
                name: "MinimumExpenses",
                table: "AffordabilityAssessments",
                newName: "MonthlyDebtObligations");

            migrationBuilder.RenameColumn(
                name: "Messages",
                table: "AffordabilityAssessments",
                newName: "OutcomeReasons");

            migrationBuilder.RenameColumn(
                name: "GrossIncomeUsed",
                table: "AffordabilityAssessments",
                newName: "MaxAffordableInstallment");

            migrationBuilder.RenameColumn(
                name: "ExpensesUsed",
                table: "AffordabilityAssessments",
                newName: "GrossMonthlyIncome");

            migrationBuilder.RenameColumn(
                name: "ExistingObligations",
                table: "AffordabilityAssessments",
                newName: "DisposableIncome");

            migrationBuilder.RenameColumn(
                name: "DiscretionaryIncome",
                table: "AffordabilityAssessments",
                newName: "DisposableAfterLoan");

            migrationBuilder.RenameColumn(
                name: "BureauAdverseListing",
                table: "AffordabilityAssessments",
                newName: "StressTestPassed");

            migrationBuilder.AddColumn<bool>(
                name: "LateFeeCharged",
                table: "RepaymentSchedules",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AlterColumn<decimal>(
                name: "AnnualInterestRate",
                table: "Loans",
                type: "decimal(5,2)",
                precision: 5,
                scale: 2,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,2)",
                oldPrecision: 18,
                oldScale: 2);

            migrationBuilder.AddColumn<decimal>(
                name: "AnnualInterestRate",
                table: "LoanProducts",
                type: "decimal(5,2)",
                precision: 5,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<int>(
                name: "ArrearsGraceDays",
                table: "LoanProducts",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "InterestMethod",
                table: "LoanProducts",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<decimal>(
                name: "OriginationFeePercent",
                table: "LoanProducts",
                type: "decimal(5,2)",
                precision: 5,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "StressTestRatePoints",
                table: "LoanProducts",
                type: "decimal(5,2)",
                precision: 5,
                scale: 2,
                nullable: false,
                defaultValue: 3m);

            migrationBuilder.AlterColumn<string>(
                name: "AssessedBy",
                table: "AffordabilityAssessments",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(100)",
                oldMaxLength: 100);

            migrationBuilder.AddColumn<bool>(
                name: "BureauHasAdverseListing",
                table: "AffordabilityAssessments",
                type: "bit",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "BureauOutcome",
                table: "AffordabilityAssessments",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "DebtToIncomeRatio",
                table: "AffordabilityAssessments",
                type: "decimal(7,2)",
                precision: 7,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.UpdateData(
                table: "LoanProducts",
                keyColumn: "Id",
                keyValue: 1,
                columns: new[] { "AnnualInterestRate", "ArrearsGraceDays", "Description", "InterestMethod", "LateFeeAmount", "MaxAmount", "MaxTermMonths", "MinAmount", "MinTermMonths", "Name", "OriginationFeePercent", "StressTestRatePoints" },
                values: new object[] { 18.5m, 5, "Unsecured personal loan with reducing-balance interest.", "ReducingBalance", 150m, 100000m, 60, 1000m, 6, "Personal Loan", 2.5m, 3m });
        }
    }
}
