using System.Globalization;
using System.Text.Json;
using LoanManagement.Api.Data;
using LoanManagement.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace LoanManagement.Api.Services;

public static class ParameterKeys
{
    public const string RegistrationThresholdPrincipal = "registration.threshold.principal_debt";
    public const string RegistrationThresholdAgreements = "registration.threshold.agreements";
    public const string SizeSmallMax = "size.small.max_principal";
    public const string SizeLargeMin = "size.large.min_principal";
    public const string ShortTermMaxPrincipal = "short_term.max_principal";
    public const string ShortTermMaxTermMonths = "short_term.max_term_months";
    public const string ProductMaxPrincipal = "product.max_principal";
    public const string ProductMaxTermMonths = "product.max_term_months";
    public const string InterestFirstLoanMonthly = "interest.short_term.first_loan_monthly_percent";
    public const string InterestSubsequentMonthly = "interest.short_term.subsequent_loan_monthly_percent";
    public const string InterestLoanCountingBasis = "interest.loan_counting_basis";
    public const string InterestDayCountBasis = "interest.day_count_basis";
    public const string InitiationBase = "fee.initiation.base";
    public const string InitiationRateAbove = "fee.initiation.rate_above_threshold_percent";
    public const string InitiationThreshold = "fee.initiation.threshold";
    public const string InitiationAbsoluteCap = "fee.initiation.absolute_cap";
    public const string InitiationRelativeCapPercent = "fee.initiation.relative_cap_percent";
    public const string ServiceFeeMonthlyMax = "fee.service.monthly_max";
    public const string VatChargeOnFees = "vat.charge_on_fees";
    public const string VatRatePercent = "vat.rate_percent";
    public const string CreditLifePer1000 = "credit_life.max_per_1000";
    public const string CreditLifeDisabilityPer1000 = "credit_life.disability_per_1000";
    public const string QuotationValidityBusinessDays = "quotation.validity_business_days";
    public const string StatementMaxIntervalMonths = "statement.max_interval_months";
    public const string BalanceStatementBusinessDaysShort = "balance_statement.business_days_up_to_one_year";
    public const string BalanceStatementBusinessDaysLong = "balance_statement.business_days_over_one_year";
    public const string SettlementIssueBusinessDays = "settlement.issue_business_days";
    public const string SettlementValidityBusinessDays = "settlement.validity_business_days";
    public const string EnforcementMinDaysInDefault = "enforcement.min_business_days_in_default";
    public const string EnforcementMinDaysAfterNotice = "enforcement.min_business_days_after_notice";
    public const string DebtReviewTerminationBusinessDays = "debt_review.termination_notice_business_days";
    public const string RecordsRetentionFloorYears = "records.retention_floor_years";
    public const string RecordsRetentionYears = "records.retention_years";
    public const string Form39AnnualDueMonth = "returns.form39.annual_due_month";
    public const string Form39AnnualDueDay = "returns.form39.annual_due_day";
    public const string Form39QuarterlyDisbursementThreshold = "returns.form39.quarterly_disbursement_threshold";
    public const string AffordabilityMinPayslips = "affordability.min_payslips";
    public const string AffordabilityIncomeAveragingPeriods = "affordability.income_averaging_min_periods";
    public const string MinimumExpensesTable = "affordability.min_expenses_table";
    public const string LiveBureauRequired = "lending.live_bureau_required_before_production";
    public const string ReplacementKindsCaught = "replacement.kinds_caught";
    public const string ReplacementNoInitiationFee = "replacement.no_initiation_fee";
    public const string TemplateReviewDays = "templates.review_interval_days";
    public const string ReasonsLetterDays = "policy.reasons_letter_business_days";
    public const string StressMarginPercent = "affordability.stress_margin_percent";
    public const string IncomeTolerancePercent = "affordability.income_tolerance_percent";
    public const string PolicyAutoApprovalMax = "policy.auto_approval_max_amount";
    public const string PolicyComprehensionPassMark = "policy.comprehension_pass_mark";
    public const string PolicyMaxConcurrentLoans = "policy.max_concurrent_loans";
    public const string CreditLifeBasis = "credit_life.deferred_amount_basis";
    public const string OverpaymentRule = "payments.overpayment_rule";
    public const string ChangeNoticeBusinessDays = "changes.notice_business_days";
    public const string AmendedAgreementBusinessDays = "changes.amended_agreement_business_days";
    public const string RepeatStatementMonths = "balance_statement.repeat_request_months";
    public const string RecordsAfterClosureYears = "balance_statement.records_after_closure_years";
    public const string DisputeResponseBusinessDays = "disputes.response_business_days";
    public const string RightsFlagPeriodDays = "policy.rights_flag_period_days";
    public const string PrescriptionYears = "prescription.period_years";
    public const string MarketingTextVersion = "marketing.preference_text_version";
    public const string ComplaintResponseBusinessDays = "complaints.response_business_days";
    public const string AccessRequestDays = "privacy.access_request_days";
    public const string PreListingNoticeBusinessDays = "bureau.pre_listing_notice_business_days";
    public const string BureauSubmitBusinessDays = "bureau.submit_business_days";
    public const string CertificateDisplayCheckDays = "registration.certificate_display_check_days";
    public const string AuditorMaxAccessDays = "access.auditor_max_days";
    public const string WebsiteMaxReadingGrade = "website.max_reading_grade";
    public const string JourneyMaxOpenApplications = "journey.max_open_applications";
    public const string JourneyReapplyWaitDays = "journey.reapply_wait_days_after_decline";
    public const string JourneyReferralResponseBusinessDays = "journey.referral_response_business_days";
    public const string JourneySessionTimeoutMinutes = "journey.session_timeout_minutes";
    public const string PolicyComprehensionQuestionCount = "policy.comprehension_question_count";
    public const string InsuranceLenderCommissionPercent = "credit_life.lender_commission_percent";
    public const string PayoutDebitOrderMandatory = "payout.debit_order_mandatory";
    public const string PayoutMaxAttempts = "payout.max_attempts";
    public const string PayoutRetryDelayMinutes = "payout.retry_delay_minutes";
    public const string ReminderDaysBefore = "communications.reminder_days_before";
    public const string MaxContactsPerWeek = "communications.max_contacts_per_week";
    public const string ArrearsMessageAfterDays = "communications.arrears_message_after_days";
    public const string FraudDeviceApplications24h = "fraud.device_applications_24h";
    public const string FraudRapidReapplicationHours = "fraud.rapid_reapplication_hours";
    public const string FraudRecentBankChangeHours = "fraud.recent_bank_change_hours";
    public const string SupportUnverifiedDays = "support.unverified_days";
    public const string SupportDraftIdleDays = "support.draft_idle_days";
}

public class ParameterMissingException(string key, DateOnly asAt)
    : InvalidOperationException($"No approved value for regulatory parameter '{key}' as at {asAt:yyyy-MM-dd}.");

public interface IRegulatoryParameters
{
    // The approved version in force on the date, or null if there is none.
    Task<RegulatoryParameter?> GetAsync(string key, DateOnly asAt, CancellationToken ct);

    Task<decimal> GetDecimalAsync(string key, DateOnly asAt, CancellationToken ct);
    Task<int> GetIntAsync(string key, DateOnly asAt, CancellationToken ct);
    Task<bool> GetBoolAsync(string key, DateOnly asAt, CancellationToken ct);

    // Every approved version in force on the date.
    Task<List<RegulatoryParameter>> CurrentAsync(DateOnly asAt, CancellationToken ct);

    // Reasons production lending must stay blocked: mandatory values that are empty or still marked Confirm.
    Task<List<string>> BlockingIssuesAsync(DateOnly asAt, CancellationToken ct);
}

public static class ParameterQueries
{
    public static IQueryable<RegulatoryParameter> InForceOn(this IQueryable<RegulatoryParameter> query, DateOnly date) =>
        query.Where(p => p.Status == ParameterStatus.Approved && p.EffectiveFrom <= date &&
                         (p.EffectiveTo == null || p.EffectiveTo > date));
}

public static class ParameterValues
{
    // Returns an error message, or null when the text is a valid value of the given type.
    public static string? Validate(ParameterValueType type, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "A value is required.";

        switch (type)
        {
            case ParameterValueType.Decimal:
                return decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out _)
                    ? null : "The value must be a number, for example 4.50.";
            case ParameterValueType.Integer:
                return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out _)
                    ? null : "The value must be a whole number.";
            case ParameterValueType.Boolean:
                return bool.TryParse(value, out _) ? null : "The value must be true or false.";
            case ParameterValueType.Json:
                try
                {
                    using var document = JsonDocument.Parse(value);
                    return null;
                }
                catch (JsonException)
                {
                    return "The value must be valid JSON.";
                }
            default:
                return null;
        }
    }
}

public class RegulatoryParameters(AppDbContext db) : IRegulatoryParameters
{
    public async Task<RegulatoryParameter?> GetAsync(string key, DateOnly asAt, CancellationToken ct) =>
        await db.RegulatoryParameters.AsNoTracking().Where(p => p.Key == key).InForceOn(asAt)
            .OrderByDescending(p => p.EffectiveFrom).FirstOrDefaultAsync(ct);

    public async Task<decimal> GetDecimalAsync(string key, DateOnly asAt, CancellationToken ct)
    {
        var p = await GetAsync(key, asAt, ct);
        if (p?.Value is null || !decimal.TryParse(p.Value, NumberStyles.Number, CultureInfo.InvariantCulture, out var value))
            throw new ParameterMissingException(key, asAt);
        return value;
    }

    public async Task<int> GetIntAsync(string key, DateOnly asAt, CancellationToken ct)
    {
        var p = await GetAsync(key, asAt, ct);
        if (p?.Value is null || !int.TryParse(p.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
            throw new ParameterMissingException(key, asAt);
        return value;
    }

    public async Task<bool> GetBoolAsync(string key, DateOnly asAt, CancellationToken ct)
    {
        var p = await GetAsync(key, asAt, ct);
        if (p?.Value is null || !bool.TryParse(p.Value, out var value)) throw new ParameterMissingException(key, asAt);
        return value;
    }

    public async Task<List<RegulatoryParameter>> CurrentAsync(DateOnly asAt, CancellationToken ct)
    {
        var rows = await db.RegulatoryParameters.AsNoTracking().InForceOn(asAt).ToListAsync(ct);
        return rows.GroupBy(p => p.Key).Select(g => g.OrderByDescending(p => p.EffectiveFrom).First())
            .OrderBy(p => p.Category).ThenBy(p => p.Key).ToList();
    }

    public async Task<List<string>> BlockingIssuesAsync(DateOnly asAt, CancellationToken ct)
    {
        var current = (await CurrentAsync(asAt, ct)).ToDictionary(p => p.Key);
        var mandatory = await db.RegulatoryParameters.AsNoTracking().Where(p => p.IsMandatory)
            .Select(p => new { p.Key, p.Name }).Distinct().ToListAsync(ct);

        var issues = new List<string>();
        foreach (var m in mandatory.OrderBy(m => m.Key))
        {
            if (!current.TryGetValue(m.Key, out var p)) issues.Add($"{m.Name}: no approved value is in force.");
            else if (string.IsNullOrWhiteSpace(p.Value)) issues.Add($"{m.Name}: the value is empty.");
            else if (p.Verification is VerificationStatus.Confirm or VerificationStatus.ToBeSet)
                issues.Add($"{m.Name}: the value must still be confirmed.");
        }
        return issues;
    }
}
