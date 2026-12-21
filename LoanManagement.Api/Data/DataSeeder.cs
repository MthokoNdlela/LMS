using LoanManagement.Api.Models;
using LoanManagement.Api.Services;
using LoanManagement.Api.Services.Nca;
using Microsoft.EntityFrameworkCore;
using static LoanManagement.Api.Services.ParameterKeys;

namespace LoanManagement.Api.Data;

// Loads the starting values from Appendix A of the requirements into the parameter store, the registration record
// and the compliance calendar. It only adds what is missing, so it is safe to run on every start-up and it never
// overwrites a value that a compliance officer has changed.
public static class DataSeeder
{
    private const string Seed = "system seed";
    private static readonly DateOnly Baseline = new(2000, 1, 1);

    public static async Task EnsureAsync(IServiceProvider services, ILogger logger)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        if (!await db.LendingRegistrations.AnyAsync())
            db.LendingRegistrations.Add(new LendingRegistration { UpdatedBy = Seed });

        var existingKeys = (await db.RegulatoryParameters.Select(p => p.Key).Distinct().ToListAsync()).ToHashSet();
        var added = 0;
        foreach (var parameter in Parameters().Where(p => !existingKeys.Contains(p.Key)))
        {
            db.RegulatoryParameters.Add(parameter);
            added++;
        }

        if (!await db.ComplianceObligations.AnyAsync())
            db.ComplianceObligations.AddRange(Obligations(DateOnly.FromDateTime(DateTime.UtcNow)));

        // A template type added later is seeded as a draft without touching the templates already in use.
        var templateTypes = await db.DocumentTemplates.Select(t => t.Type).Distinct().ToListAsync();
        db.DocumentTemplates.AddRange(Templates().Where(t => !templateTypes.Contains(t.Type)));
        if (!await db.ScoringModels.AnyAsync()) db.ScoringModels.Add(BaselineModel());

        if (!await db.SitePages.AnyAsync())
        {
            var seeded = WebsiteSeed.Pages().ToList();
            var pages = seeded.Select(s => new SitePage { Slug = s.Slug, Kind = s.Kind, SortOrder = s.Order }).ToList();
            db.SitePages.AddRange(pages);
            await db.SaveChangesAsync();
            for (var i = 0; i < seeded.Count; i++)
                db.SitePageVersions.Add(new SitePageVersion
                {
                    SitePageId = pages[i].Id, Version = 1, Title = seeded[i].Title, Body = seeded[i].Body,
                    ContentHash = Services.Hashing.Sha($"{seeded[i].Title}\n{seeded[i].Body}"),
                    ReadingGrade = Services.Nca.WebsiteContent.ReadingGrade(seeded[i].Body), Author = Seed
                });
        }
        await db.SaveChangesAsync();
        if (added > 0) logger.LogInformation("Seeded {Count} regulatory parameters.", added);
    }

    private static RegulatoryParameter P(
        string key, string name, string category, ParameterValueType type, string? value, string? unit,
        string source, VerificationStatus verification, bool mandatory = true) => new()
    {
        Key = key, Name = name, Category = category, ValueType = type, Value = value, Unit = unit,
        LegalSource = source, Verification = verification, IsMandatory = mandatory,
        EffectiveFrom = Baseline, Status = ParameterStatus.Approved,
        ProposedBy = Seed, ProposedAt = DateTime.UtcNow, ReviewedBy = Seed, ReviewedAt = DateTime.UtcNow,
        ChangeReason = "Initial value from Appendix A of the requirements."
    };

    public static IEnumerable<RegulatoryParameter> Parameters()
    {
        const ParameterValueType dec = ParameterValueType.Decimal;
        const ParameterValueType num = ParameterValueType.Integer;
        const ParameterValueType flag = ParameterValueType.Boolean;
        const ParameterValueType text = ParameterValueType.Text;
        const VerificationStatus verified = VerificationStatus.Verified;
        const VerificationStatus reported = VerificationStatus.Reported;
        const VerificationStatus confirm = VerificationStatus.Confirm;
        const VerificationStatus toSet = VerificationStatus.ToBeSet;

        // Registration and classification
        yield return P(RegistrationThresholdPrincipal, "Registration threshold, total principal debt", "Registration", dec, "0", "ZAR", "Section 42(1); Notice 513 of 2016", verified);
        yield return P(RegistrationThresholdAgreements, "Registration threshold, number of agreements", "Registration", num, "100", "agreements", "Section 40(1)(a)", verified, false);
        yield return P(SizeSmallMax, "Small agreement, maximum principal debt", "Classification", dec, "15000", "ZAR", "Section 7(1)(b); Notice 713 of 2006", verified);
        yield return P(SizeLargeMin, "Large agreement, minimum principal debt", "Classification", dec, "250000", "ZAR", "Section 7(1)(b); Notice 713 of 2006", verified);
        yield return P(ShortTermMaxPrincipal, "Short term credit, maximum principal debt", "Classification", dec, "8000", "ZAR", "Regulation 39(2)", reported);
        yield return P(ShortTermMaxTermMonths, "Short term credit, maximum term", "Classification", num, "6", "months", "Regulation 39(2)", reported);
        yield return P(ProductMaxPrincipal, "Product limit, maximum principal per loan", "Classification", dec, "8000", "ZAR", "Company decision", reported);
        yield return P(ProductMaxTermMonths, "Product limit, maximum term (assumed)", "Classification", num, "6", "months", "Company decision; term to be confirmed", confirm);

        // Interest
        yield return P(InterestFirstLoanMonthly, "Maximum interest, first short term loan in the calendar year", "Interest", dec, "5", "% per month", "Regulation 42(1) Table A", verified);
        yield return P(InterestSubsequentMonthly, "Maximum interest, later short term loans in the calendar year", "Interest", dec, "3", "% per month", "Regulation 42(1) Table A", verified);
        yield return P(InterestLoanCountingBasis, "Loan counting basis for the interest tiers (PerProvider or AllProviders)", "Interest", text, "PerProvider", null, "Open point, Appendix E", confirm);
        yield return P(InterestDayCountBasis, "Day count method for interest on a part month", "Interest", text, "Actual/365", null, "Regulation 40; open point, Appendix E", confirm);
        yield return P("interest.unsecured.annual_over_repo_percent", "Interest outside short term credit, over the repo rate (not offered)", "Interest", dec, "21", "% a year", "Regulation 42(1) Table A", verified, false);

        // Fees
        yield return P(InitiationBase, "Initiation fee, fixed part", "Fees", dec, "165", "ZAR", "Regulation 42(2) Table B; Notice 1080 of 2015", verified);
        yield return P(InitiationRateAbove, "Initiation fee, rate on the principal above the threshold", "Fees", dec, "10", "%", "Regulation 42(2) Table B; Notice 1080 of 2015", verified);
        yield return P(InitiationThreshold, "Initiation fee, principal threshold for the rate", "Fees", dec, "1000", "ZAR", "Regulation 42(2) Table B", verified);
        yield return P(InitiationAbsoluteCap, "Initiation fee, absolute cap", "Fees", dec, "1050", "ZAR", "Regulation 42(2) Table B", verified);
        yield return P(InitiationRelativeCapPercent, "Initiation fee, cap as a share of the principal debt", "Fees", dec, "15", "%", "Regulation 43(3)", verified);
        yield return P(ServiceFeeMonthlyMax, "Maximum service fee", "Fees", dec, "60", "ZAR per month", "Regulations 41(2) and 44", verified);
        yield return P(VatChargeOnFees, "Add VAT on top of the fee caps", "Fees", flag, "false", null, "Regulations; tax law; depends on the company's VAT status", confirm);
        yield return P(VatRatePercent, "VAT rate", "Fees", dec, "15", "%", "Value-Added Tax Act", verified, false);
        yield return P("fee.default_admin.letter_of_demand_max", "Default administration charge, ceiling per letter (current Magistrates' Courts tariff)", "Fees", dec, null, "ZAR", "Regulation 46; current tariff to be loaded", toSet);
        yield return P("fee.collection_costs.rule", "Collection costs", "Fees", text, "Actual costs within the scales of the Magistrates' Courts Act, Supreme Court Act, Attorneys Act or Debt Collectors Act", null, "Regulation 47", verified, false);
        yield return P("charges.in_duplum_enforced", "In duplum limit: charges in default may not exceed the unpaid principal at the date of default", "Fees", flag, "true", null, "Section 103(5)", verified);
        yield return P(CreditLifePer1000, "Credit life insurance, maximum premium per R1 000 a month", "Insurance", dec, "4.50", "ZAR per R1 000", "Credit Life Insurance Regulations 2017", reported);
        yield return P(CreditLifeDisabilityPer1000, "Temporary disability cover, additional premium per R1 000 a month", "Insurance", dec, "1.00", "ZAR per R1 000", "Credit Life Insurance Regulations 2017", reported);
        yield return P("credit_life.minimum_benefits", "Credit life minimum benefits and waiting period", "Insurance", text, null, null, "Credit Life Insurance Regulations 2017, Regulation 3(2); text to be loaded", reported, false);

        // Documents, statements and deadlines (business days unless stated)
        yield return P(QuotationValidityBusinessDays, "Quotation validity", "Deadlines", num, "5", "business days", "Section 92(3)", verified);
        yield return P(StatementMaxIntervalMonths, "Statement frequency, longest agreed interval", "Deadlines", num, "3", "months", "Section 108", verified);
        yield return P(BalanceStatementBusinessDaysShort, "Balance statement on request, up to one year of data", "Deadlines", num, "10", "business days", "Section 110", verified);
        yield return P(BalanceStatementBusinessDaysLong, "Balance statement on request, more than one year of data", "Deadlines", num, "20", "business days", "Section 110", verified);
        yield return P(SettlementIssueBusinessDays, "Settlement statement, time to issue", "Deadlines", num, "5", "business days", "Section 113", verified);
        yield return P(SettlementValidityBusinessDays, "Settlement statement, validity", "Deadlines", num, "5", "business days", "Section 113", verified);
        yield return P("notice.default_delivery", "Default notice delivery", "Deadlines", text, "Registered mail, or to an adult at the location the consumer designated in writing; proof as in section 129(7)", null, "Section 129(5) to (7)", verified, false);
        yield return P(EnforcementMinDaysInDefault, "Enforcement, minimum time in default", "Deadlines", num, "20", "business days", "Section 130(1)", verified);
        yield return P(EnforcementMinDaysAfterNotice, "Enforcement, minimum time after the default notice", "Deadlines", num, "10", "business days", "Section 130(1)", verified);
        yield return P(DebtReviewTerminationBusinessDays, "Debt review termination notice, minimum time after the application", "Deadlines", num, "60", "business days", "Section 86(10); amended text to be confirmed", confirm);

        yield return P(ParameterKeys.OverpaymentRule, "Early payment of more than is due: ReduceTerm (last instalments first) or ReduceInstalment (next instalments first)", "Payments", text, "ReduceTerm", null, "Section 126; company policy", confirm, false);
        yield return P(ChangeNoticeBusinessDays, "Notice before a permitted change to the agreement takes effect", "Deadlines", num, "5", "business days", "Section 104; company policy", confirm);
        yield return P(AmendedAgreementBusinessDays, "Amended agreement delivered after an agreed change", "Deadlines", num, "20", "business days", "Section 93(2)", verified);
        yield return P(RepeatStatementMonths, "A written balance or statement is not repeated within this time without a fee", "Deadlines", num, "3", "months", "Section 110(3)", verified, false);
        yield return P(RecordsAfterClosureYears, "Statements remain available on request after the agreement ends", "Deadlines", num, "3", "years", "Section 110(2)", verified, false);
        yield return P(DisputeResponseBusinessDays, "Time to answer a disputed account entry", "Deadlines", num, "10", "business days", "Section 111; company policy", confirm, false);

        yield return P(PrescriptionYears, "Prescription period for a loan debt", "Deadlines", num, "3", "years", "Prescription Act 68 of 1969; to be confirmed", confirm);
        yield return P(MarketingTextVersion, "Version of the marketing preference text shown to consumers", "Marketing", text, "v1", null, "Section 74 and POPIA; company policy", verified, false);
        yield return P(ComplaintResponseBusinessDays, "Time to answer a complaint", "Deadlines", num, "10", "business days", "Company policy", confirm, false);
        yield return P(AccessRequestDays, "Time to answer a request for personal information", "Deadlines", num, "30", "days", "POPIA section 23; company policy", confirm, false);
        yield return P(PreListingNoticeBusinessDays, "Notice to the consumer before adverse information goes to a bureau", "Deadlines", num, "20", "business days", "Regulation 19(4); to be confirmed", confirm);
        yield return P(BureauSubmitBusinessDays, "Time to send an update to the bureau", "Deadlines", num, "5", "business days", "Regulation 19; to be confirmed", confirm);

        // Records and returns
        yield return P(RecordsRetentionFloorYears, "Records retention, legal minimum", "Records", num, "3", "years", "Regulations 55 and 56; start dates to be confirmed", verified);
        yield return P(RecordsRetentionYears, "Records retention, period applied (cautious until the compliance officer sets it)", "Records", num, "5", "years", "Regulations 55 and 56; FICA; Prescription Act", confirm);
        yield return P(CertificateDisplayCheckDays, "How often staff confirm the registration certificate is on display at each premises", "Records", num, "90", "days", "Section 52(1); company policy", confirm, false);
        yield return P(AuditorMaxAccessDays, "Longest period of access given to an auditor or inspector in one grant", "Access", num, "90", "days", "Section 68; company policy", confirm, false);
        yield return P(WebsiteMaxReadingGrade, "Highest reading grade allowed for public marketing pages", "Website", dec, "10", "grade", "Section 64 (plain language); company policy", confirm, false);
        yield return P(JourneyMaxOpenApplications, "Most open applications one person may have at the same time", "Website", num, "1", "applications", "Company policy; requirement 10.3", verified, false);
        yield return P(JourneyReapplyWaitDays, "Waiting period before a person can apply again after a decline", "Website", num, "30", "days", "Company policy; requirement 10.4", confirm, false);
        yield return P(JourneyReferralResponseBusinessDays, "Expected time for a credit officer to answer a referred application", "Website", num, "2", "business days", "Company policy; requirement 10.4", confirm, false);
        yield return P(JourneySessionTimeoutMinutes, "Minutes of inactivity before a signed-in session ends (a warning is shown first)", "Website", num, "15", "minutes", "Company policy; requirement 10.3", confirm, false);
        yield return P(PolicyComprehensionQuestionCount, "Number of questions in the understanding check (3 to 5)", "Website", num, "4", "questions", "Section 74; requirement 3.4", confirm, false);
        yield return P(InsuranceLenderCommissionPercent, "Commission the lender receives, as a percentage of the credit life premium (shown on Form 21)", "Insurance", dec, "0", "%", "Credit Life Insurance Regulations 2017; to be confirmed", confirm, false);
        yield return P(PayoutDebitOrderMandatory, "A debit order authority is required before the loan is paid out (true) or optional, with instant EFT or card as the alternative (false)", "Payments", flag, "true", null, "Section 124; requirement 10.8; business decision", confirm, false);
        yield return P(PayoutMaxAttempts, "Most times a failed payout to the consumer is tried before staff are alerted and it stays failed", "Payments", num, "3", "attempts", "Company policy; requirement 10.8", confirm, false);
        yield return P(PayoutRetryDelayMinutes, "Minutes to wait before a failed payout is tried again (multiplied by the attempt number)", "Payments", num, "30", "minutes", "Company policy; requirement 10.8", confirm, false);
        yield return P(ReminderDaysBefore, "Days before an instalment is due that a payment reminder is sent", "Communications", num, "3", "days", "Company policy; requirement 10.11", confirm, false);
        yield return P(MaxContactsPerWeek, "Most reminders, arrears messages and marketing contacts one consumer may get in a week", "Communications", num, "3", "contacts", "Company policy; requirement 10.11", confirm, false);
        yield return P(ArrearsMessageAfterDays, "Days after a due date, with the instalment unpaid, before the first arrears message is sent", "Communications", num, "3", "days", "Company policy; requirement 10.11", confirm, false);
        yield return P(FraudDeviceApplications24h, "Applications from one device (address and browser) in 24 hours that send the application to a credit officer", "Fraud", num, "3", "applications", "Company policy; requirement 10.13", confirm, false);
        yield return P(FraudRapidReapplicationHours, "An application sent within this time of the same person's earlier application goes to a credit officer", "Fraud", num, "24", "hours", "Company policy; requirement 10.13", confirm, false);
        yield return P(FraudRecentBankChangeHours, "A bank account added or changed within this time before an application goes to a credit officer", "Fraud", num, "24", "hours", "Company policy; requirement 10.13", confirm, false);
        yield return P(SupportUnverifiedDays, "Days after sign-up with a phone or email still unverified before the person shows in the support queue", "Support", num, "3", "days", "Company policy; requirement 10.14", confirm, false);
        yield return P(SupportDraftIdleDays, "Days a draft application sits unchanged before the person shows in the support queue", "Support", num, "7", "days", "Company policy; requirement 10.14", confirm, false);
        yield return P(Form39AnnualDueMonth, "Form 39 statistical return, annual due month", "Returns", num, "2", "month", "Regulation 64", verified);
        yield return P(Form39AnnualDueDay, "Form 39 statistical return, annual due day", "Returns", num, "15", "day", "Regulation 64", verified);
        yield return P(Form39QuarterlyDisbursementThreshold, "Form 39 becomes quarterly above these annual disbursements", "Returns", dec, "15000000", "ZAR", "Regulation 64", verified);

        // Affordability
        yield return P(AffordabilityMinPayslips, "Affordability evidence, minimum payslips (or months of bank statements)", "Affordability", num, "3", "documents", "Regulation 23A(4)", verified);
        yield return P(AffordabilityIncomeAveragingPeriods, "Income averaging, minimum pay periods when income varies", "Affordability", num, "3", "pay periods", "Regulation 23A(5)", verified);
        yield return P(MinimumExpensesTable, "Minimum expense norms (Regulation 23A Table 1)", "Affordability", ParameterValueType.Json,
            "[{\"from\":0,\"to\":800,\"fixed\":0,\"rate\":100},{\"from\":800,\"to\":6250,\"fixed\":800,\"rate\":6.75},{\"from\":6250,\"to\":25000,\"fixed\":1167.88,\"rate\":9},{\"from\":25000,\"to\":50000,\"fixed\":2855.38,\"rate\":8.2},{\"from\":50000,\"to\":null,\"fixed\":4905.38,\"rate\":6.75}]",
            null, "Regulation 23A Table 1", verified);
        yield return P(LiveBureauRequired, "Production lending needs a live credit bureau connection", "Affordability", flag, "true", null, "Regulation 23A; open point, Appendix E", confirm);
        yield return P("debt_intervention.income_max", "Debt intervention, maximum monthly income (not in force)", "Affordability", dec, "7500", "ZAR", "Act 7 of 2019", reported, false);
        yield return P("debt_intervention.unsecured_debt_max", "Debt intervention, maximum unsecured debt (not in force)", "Affordability", dec, "50000", "ZAR", "Act 7 of 2019", reported, false);

        yield return P("policy.max_concurrent_loans", "Maximum concurrent loans per consumer", "Policy", num, "1", "loans", "Company policy", confirm, false);
        yield return P(StressMarginPercent, "Affordability stress case: instalment increase", "Affordability", dec, "10", "%", "Company policy; Regulation 23A", confirm, false);
        yield return P(IncomeTolerancePercent, "Tolerance between declared and documented income", "Affordability", dec, "10", "%", "Company policy; requirement 2.2", confirm, false);
        yield return P(CreditLifeBasis, "Credit life, deferred amount basis (AtInception or FromTimeToTime)", "Insurance", text, "AtInception", null, "Credit Life Insurance Regulations 2017", confirm, false);
        yield return P("documents.templates_approved", "Document templates approved by the compliance officer against the gazetted forms", "Documents", flag, "false", null, "Forms 20, 20.2 and 26; requirements 5.1 to 5.3", confirm);
        yield return P("documents.offered_languages", "Official languages offered (at least two are required)", "Documents", text, "en", null, "Section 63; requirement 5.2", confirm);
        yield return P(ReplacementKindsCaught, "Replacement situations that carry no initiation fee", "Replacement", text, "TopUp,Increase,Refinance,Consolidation", null, "Regulation 43(2); section 101(2); open point, Appendix E", confirm);
        yield return P(ReplacementNoInitiationFee, "No initiation fee on a replacement agreement", "Replacement", flag, "true", null, "Regulation 43(2); section 101(2)", confirm);
        yield return P(TemplateReviewDays, "Template legal review interval", "Documents", num, "365", "days", "Company policy; requirement 5.3", confirm, false);
        yield return P(ReasonsLetterDays, "Time allowed to answer a request for reasons", "Policy", num, null, "business days", "Section 62; company policy", toSet, false);
        yield return P("signing.provider_confirmed", "Advanced electronic signature provider confirmed as qualifying under the ECT Act", "Documents", flag, "false", null, "ECT Act 25 of 2002; section 2(3)", confirm);

        // Company policy: nothing is assumed, so production lending stays blocked until each one is set.
        yield return P("policy.auto_approval_max_amount", "Auto approval limit", "Policy", dec, null, "ZAR", "Company policy", toSet);
        yield return P("policy.score_cutoff", "Score cut-off", "Policy", num, null, "points", "Company policy", toSet);
        yield return P("policy.comprehension_pass_mark", "Understanding check pass mark", "Policy", num, null, "%", "Company policy", toSet);
        yield return P("policy.decision_service_level_hours", "Decision service level", "Policy", num, null, "hours", "Company policy", toSet);
        yield return P("policy.rights_flag_period_days", "Rights flag period", "Policy", num, null, "days", "Company policy", toSet);
        yield return P("policy.prelisting_hold_days", "Pre-listing hold period", "Policy", num, null, "days", "Company policy", toSet);
    }

    // Draft templates: the compliance officer must approve them against the gazetted forms before production use.
    public static IEnumerable<DocumentTemplate> Templates() =>
        Enum.GetValues<TemplateType>().Select(type => new DocumentTemplate
        {
            Type = type, Language = "en", Version = 1,
            Name = type switch
            {
                TemplateType.Quotation => "Form 20 quotation",
                TemplateType.Agreement => "Form 20.2 agreement",
                TemplateType.PaymentReminder => "Payment reminder",
                TemplateType.ArrearsMessage => "Arrears message",
                _ => "Reasons letter"
            },
            Body = DefaultTemplates.For(type), Status = TemplateStatus.Draft, CreatedBy = Seed,
            ClauseScanJson = EvidenceJson.Write(ProhibitedClauses.Scan(DefaultTemplates.For(type)))
        });

    // The starting scorecard: an approved champion so the decision always records a model version.
    public static ScoringModel BaselineModel() => new()
    {
        Name = "Baseline scorecard", Version = 1, Status = ModelStatus.Approved, Role = ModelRole.Champion,
        BaseScore = 0m, CutOff = 400m, Author = Seed, Approver = Seed, ApprovedAt = DateTime.UtcNow, EffectiveFrom = Baseline,
        VariablesJson = EvidenceJson.Write(new List<ModelVariable>
        {
            new(ScoreFeatures.BureauScore, 0.6m), new(ScoreFeatures.DiscretionaryRatio, 2m),
            new(ScoreFeatures.LatePayments, -40m), new(ScoreFeatures.MaxDaysInArrears, -2m)
        }),
        Notes = "Starting model using only affordability, bureau and repayment history. Review before production."
    };

    public static IEnumerable<ComplianceObligation> Obligations(DateOnly today)
    {
        var form39 = new DateOnly(today.Year, 2, 15);
        if (form39 < today) form39 = form39.AddYears(1);

        ComplianceObligation O(string name, string source, ObligationFrequency frequency, string rule, DateOnly? due = null) => new()
        {
            Name = name, LegalSource = source, Frequency = frequency, DueDateRule = rule, NextDueDate = due,
            Status = ObligationStatus.ToConfirm, UpdatedBy = Seed
        };

        yield return O("Annual registration renewal fee", "Sections 50(2) and 52(4); registration conditions",
            ObligationFrequency.Annual, "Every year on the date in the registration certificate. To be confirmed by the compliance officer.");
        yield return O("Form 39 statistical return", "Regulation 64", ObligationFrequency.Annual,
            "By 15 February for 1 January to 31 December while annual disbursements are R15 million or less; quarterly above that.", form39);
        yield return O("Form 40 annual financial and operational return", "Regulations 62 to 68; Form 40",
            ObligationFrequency.Annual, "To be confirmed by the compliance officer.");
        yield return O("Compliance report", "Regulations 62 to 68", ObligationFrequency.Annual,
            "To be confirmed by the compliance officer.");
        yield return O("Assurance engagement", "Regulations 62 to 68", ObligationFrequency.Annual,
            "To be confirmed by the compliance officer.");
    }
}
