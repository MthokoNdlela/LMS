using LoanManagement.Api.Data;
using LoanManagement.Api.Dtos;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services;
using LoanManagement.Api.Services.Nca;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LoanManagement.Api.Controllers;

// Applicants work only with their own applications (create, edit a draft, submit, withdraw). Submitting runs the
// Regulation 23A assessment and the decision engine, so an application ends as approved, declined or referred to a
// credit officer. Credit officers decide referrals; they can never override a legal hard stop.
[Route("api/loan-applications")]
public class LoanApplicationsController(
    AppDbContext db, ICurrentUser user, IAccess access, ILendingGate gate, IOrigination origination) : ApiControllerBase
{
    public const string DeclarationVersion = "DECL-1.0";
    private const string UseJourney = "Please use the online application to apply, so every check is done in the right order. Start at /apply.";

    private IQueryable<LoanApplication> Applications =>
        db.LoanApplications.Include(a => a.Customer).Include(a => a.LoanProduct).Include(a => a.Loan);

    [HttpGet]
    public async Task<ActionResult<IEnumerable<LoanApplicationResponse>>> GetAll(
        [FromQuery] int? customerId, [FromQuery] ApplicationStatus? status, CancellationToken ct)
    {
        var query = Applications.AsNoTracking();
        if (!access.IsStaff)
        {
            var ownId = await access.CustomerIdAsync(ct);
            query = query.Where(a => a.CustomerId == ownId);
        }
        else if (customerId is not null) query = query.Where(a => a.CustomerId == customerId);
        if (status is not null) query = query.Where(a => a.Status == status);

        var applications = await query.OrderByDescending(a => a.CreatedAt).ToListAsync(ct);
        return Ok(applications.Select(Present));
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<LoanApplicationResponse>> Get(int id, CancellationToken ct)
    {
        var application = await Applications.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id, ct);
        if (application is null || !await access.CanAccessCustomerAsync(application.CustomerId, ct)) return NotFound();
        return Present(application);
    }

    [HttpPost]
    public async Task<ActionResult<LoanApplicationResponse>> Create(LoanApplicationRequest request, CancellationToken ct)
    {
        if (!access.IsStaff) return ConflictProblem(UseJourney);
        if (await LendingBlocked(ct) is { } blocked) return blocked;

        // An Applicant always applies as themselves, whatever customer id the request carries.
        var customerId = request.CustomerId;
        if (!access.IsStaff)
        {
            var ownId = await access.CustomerIdAsync(ct);
            if (ownId is null) return Invalid(nameof(request.CustomerId), "Create your profile before applying for a loan.");
            customerId = ownId.Value;
        }

        var customer = await db.Customers.FirstOrDefaultAsync(c => c.Id == customerId, ct);
        if (customer is null) return Invalid(nameof(request.CustomerId), "Customer does not exist.");
        if (!customer.IsNaturalPerson) return Invalid(nameof(request.CustomerId), "Only natural persons can apply.");

        var product = await db.LoanProducts.FirstOrDefaultAsync(p => p.Id == request.LoanProductId, ct);
        if (product is null) return Invalid(nameof(request.LoanProductId), "Loan product does not exist.");
        if (!product.IsActive) return Invalid(nameof(request.LoanProductId), "Loan product is not active.");
        if (CheckProductLimits(product, request.RequestedAmount, request.TermMonths) is { } invalid) return invalid;
        if (await CheckReplacement(request, customer.Id, null, ct) is { } badReplacement) return badReplacement;

        var application = new LoanApplication
        {
            ApplicationNumber = await NumberGenerator.NextApplicationNumber(db, ct),
            Customer = customer,
            LoanProduct = product,
            Channel = access.IsStaff ? ApplicationChannel.Staff : ApplicationChannel.Website
        };
        Apply(application, request);
        db.LoanApplications.Add(application);
        db.Audit("LoanApplication.Created", application,
            $"{application.ApplicationNumber}: {application.RequestedAmount:0.00} over {application.TermMonths} months via {application.Channel}");
        await db.SaveChangesAsync(ct);

        return CreatedAtAction(nameof(Get), new { id = application.Id }, Present(application));
    }

    [HttpPut("{id:int}")]
    public async Task<ActionResult<LoanApplicationResponse>> Update(int id, LoanApplicationRequest request, CancellationToken ct)
    {
        if (!access.IsStaff) return ConflictProblem(UseJourney);
        var application = await Applications.FirstOrDefaultAsync(a => a.Id == id, ct);
        if (application is null || !await access.CanAccessCustomerAsync(application.CustomerId, ct)) return NotFound();
        if (application.Status != ApplicationStatus.Draft) return ConflictProblem("Only draft applications can be edited.");
        if (access.IsStaff && request.CustomerId != application.CustomerId)
            return Invalid(nameof(request.CustomerId), "An application cannot be moved to another customer.");

        var product = await db.LoanProducts.FirstOrDefaultAsync(p => p.Id == request.LoanProductId, ct);
        if (product is null) return Invalid(nameof(request.LoanProductId), "Loan product does not exist.");
        if (!product.IsActive) return Invalid(nameof(request.LoanProductId), "Loan product is not active.");
        if (CheckProductLimits(product, request.RequestedAmount, request.TermMonths) is { } invalid) return invalid;
        if (await CheckReplacement(request, application.CustomerId, application.ReplacesLoanId, ct) is { } badReplacement) return badReplacement;

        application.LoanProduct = product;
        Apply(application, request);
        db.Audit("LoanApplication.Updated", application);
        await db.SaveChangesAsync(ct);

        return Present(application);
    }

    [HttpPost("{id:int}/submit")]
    public async Task<ActionResult<LoanApplicationResponse>> Submit(int id, CancellationToken ct)
    {
        if (!access.IsStaff) return ConflictProblem(UseJourney);
        if (await LendingBlocked(ct) is { } blocked) return blocked;

        var application = await Applications.FirstOrDefaultAsync(a => a.Id == id, ct);
        if (application is null || !await access.CanAccessCustomerAsync(application.CustomerId, ct)) return NotFound();
        if (application.Status != ApplicationStatus.Draft)
            return ConflictProblem($"Cannot submit an application that is {application.Status}.");

        // The declarations and the confirmation that the information is true are required before submitting.
        if (application.DeclaredCourtOrder is null || application.DeclaredDebtReview is null)
            return Invalid("Declarations", "Answer the court order and debt review questions before submitting.");
        if (application.TruthConfirmedAt is null)
            return Invalid("TruthConfirmed", "Confirm that the information you gave is true and complete.");

        application.Status = ApplicationStatus.Submitted;
        application.SubmittedAt = DateTime.UtcNow;
        db.Audit("LoanApplication.Submitted", application);

        await origination.AssessAndDecideAsync(application, InsuranceCover.None, null, ct);
        await db.SaveChangesAsync(ct);
        return Present(application);
    }

    [HttpPost("{id:int}/withdraw")]
    public async Task<ActionResult<LoanApplicationResponse>> Withdraw(int id, CancellationToken ct)
    {
        var application = await Applications.FirstOrDefaultAsync(a => a.Id == id, ct);
        if (application is null || !await access.CanAccessCustomerAsync(application.CustomerId, ct)) return NotFound();
        if (application.Status is not (ApplicationStatus.Draft or ApplicationStatus.Submitted or ApplicationStatus.UnderReview or ApplicationStatus.Approved)
            || application.Loan is not null)
            return ConflictProblem($"Cannot withdraw an application that is {application.Status}.");

        application.Status = ApplicationStatus.Withdrawn;
        db.Audit("LoanApplication.Withdrawn", application);
        await db.SaveChangesAsync(ct);
        return Present(application);
    }

    // Reruns the assessment and the decision pipeline. This is how a credit officer accepts lower declared expenses
    // on an exceptional basis (with the Annexure A questionnaire and a reason) after documents have been verified.
    [Authorize(Roles = Roles.Credit)]
    [HttpPost("{id:int}/assess")]
    public async Task<ActionResult<LoanApplicationResponse>> Assess(int id, AssessRequest request, CancellationToken ct)
    {
        if (await LendingBlocked(ct) is { } blocked) return blocked;

        var application = await Applications.FirstOrDefaultAsync(a => a.Id == id, ct);
        if (application is null) return NotFound();
        if (application.Status is not (ApplicationStatus.UnderReview or ApplicationStatus.Approved) || application.Loan is not null)
            return ConflictProblem($"An application that is {application.Status} cannot be reassessed.");
        if (request.AcceptLowerExpenses && (!request.AnnexureACompleted || string.IsNullOrWhiteSpace(request.LowerExpensesReason)))
            return Invalid(nameof(request.LowerExpensesReason), "Accepting lower expenses needs the Annexure A questionnaire and a reason.");

        await origination.AssessAndDecideAsync(
            application, InsuranceCover.None,
            new AssessOptions(request.AcceptLowerExpenses, request.LowerExpensesReason?.Trim(), request.AnnexureACompleted, request.Notes?.Trim()), ct);
        await db.SaveChangesAsync(ct);
        return Present(application);
    }

    // A credit officer decides a referral. Declining is always allowed; approving needs a reason and is refused
    // when any legal hard stop applies.
    [Authorize(Roles = Roles.Credit)]
    [HttpPost("{id:int}/decision")]
    public async Task<ActionResult<LoanApplicationResponse>> Decide(int id, ApplicationDecisionRequest request, CancellationToken ct)
    {
        var application = await Applications.FirstOrDefaultAsync(a => a.Id == id, ct);
        if (application is null) return NotFound();
        if (application.Status != ApplicationStatus.UnderReview)
            return ConflictProblem($"Only referred applications can be decided (current status: {application.Status}).");

        var reason = request.Reason!.Trim();
        var latest = await db.DecisionRecords.Where(d => d.LoanApplicationId == id)
            .OrderByDescending(d => d.DecidedAt).ThenByDescending(d => d.Id).FirstAsync(ct);

        if (request.Approved == true)
        {
            if (await LendingBlocked(ct) is { } blocked) return blocked;
            if (!latest.CanOfficerOverride)
                return ConflictProblem($"This referral is a legal hard stop ({latest.DominantReasonCode}) and cannot be approved.");
        }

        var outcome = request.Approved == true ? DecisionOutcome.Approved : DecisionOutcome.Declined;
        db.DecisionRecords.Add(new DecisionRecord
        {
            LoanApplication = application,
            DecidedBy = user.Username,
            IsManual = true,
            Outcome = outcome,
            RuleVersion = DecisionEngine.RuleVersion,
            DominantReasonCode = latest.DominantReasonCode,
            DominantReason = latest.DominantReason,
            CanOfficerOverride = latest.CanOfficerOverride,
            Reason = reason,
            RulesJson = latest.RulesJson,
            InputJson = latest.InputJson
        });

        application.Status = outcome == DecisionOutcome.Approved ? ApplicationStatus.Approved : ApplicationStatus.Declined;
        application.DecidedAt = DateTime.UtcNow;
        application.DecidedBy = user.Username;
        application.DecisionReason = reason;
        db.Audit($"LoanApplication.Manual{outcome}", application, $"Overriding {latest.DominantReasonCode}", reason);
        await db.SaveChangesAsync(ct);

        return Present(application);
    }

    private static void Apply(LoanApplication a, LoanApplicationRequest r)
    {
        a.RequestedAmount = r.RequestedAmount;
        a.TermMonths = r.TermMonths;
        a.Purpose = r.Purpose?.Trim();
        a.IncomeType = r.IncomeType;
        a.GrossMonthlyIncome = r.GrossMonthlyIncome;
        a.PayPeriodIncomesJson = r.PayPeriodIncomes is { Length: > 0 } ? EvidenceJson.Write(r.PayPeriodIncomes) : null;
        a.StatutoryDeductions = r.StatutoryDeductions;
        a.DeclaredExpenses = r.DeclaredExpenses;
        a.DeclaredObligations = r.DeclaredObligations;
        a.HouseholdShared = r.HouseholdShared;
        a.BusinessPurpose = r.BusinessPurpose;
        a.BusinessRevenueEstimate = r.BusinessRevenueEstimate;
        a.BusinessBasis = r.BusinessBasis?.Trim();
        a.ReplacesLoanId = r.ReplacesLoanId;
        a.ReplacementKind = r.ReplacesLoanId is null ? null : r.ReplacementKind ?? ReplacementKind.TopUp;

        if (r.DeclaredCourtOrder is not null || r.DeclaredDebtReview is not null)
        {
            a.DeclaredCourtOrder = r.DeclaredCourtOrder;
            a.DeclaredDebtReview = r.DeclaredDebtReview;
            a.DeclarationVersion = DeclarationVersion;
            a.DeclarationsAt = DateTime.UtcNow;
        }
        if (r.TruthConfirmed) a.TruthConfirmedAt ??= DateTime.UtcNow;
        else a.TruthConfirmedAt = null;
    }

    // Applicants see the decision and its reason, but not which staff member made it.
    private LoanApplicationResponse Present(LoanApplication application)
    {
        var response = LoanApplicationResponse.From(application);
        return access.IsStaff ? response : response with { DecidedBy = null };
    }

    private async Task<ActionResult?> CheckReplacement(LoanApplicationRequest request, int customerId, int? existingReplaces, CancellationToken ct)
    {
        if (request.ReplacesLoanId is not { } loanId) return null;
        if (existingReplaces is not null && existingReplaces != loanId)
            return Invalid(nameof(request.ReplacesLoanId), "The loan being replaced cannot be changed.");

        var loan = await db.Loans.AsNoTracking().FirstOrDefaultAsync(l => l.Id == loanId, ct);
        if (loan is null || loan.CustomerId != customerId) return Invalid(nameof(request.ReplacesLoanId), "That loan does not exist.");
        if (loan.Status != LoanStatus.Active) return Invalid(nameof(request.ReplacesLoanId), "Only an active loan can be replaced.");
        if (request.RequestedAmount <= loan.OutstandingPrincipal)
            return Invalid(nameof(request.RequestedAmount), "The new loan must be larger than what is still owed on the loan it replaces.");

        var pending = await db.LoanApplications.AnyAsync(a => a.ReplacesLoanId == loanId && a.Loan == null &&
            (a.Status == ApplicationStatus.Draft || a.Status == ApplicationStatus.Submitted || a.Status == ApplicationStatus.UnderReview || a.Status == ApplicationStatus.Approved)
            && a.Id != 0, ct);
        return pending && existingReplaces is null ? ConflictProblem("There is already an open replacement application for this loan.") : null;
    }

    private async Task<ActionResult?> LendingBlocked(CancellationToken ct)
    {
        var result = await gate.EvaluateAsync(ct);
        return result.CanOriginate ? null : ConflictProblem($"New lending is blocked. {result.Summary}");
    }

    private ActionResult? CheckProductLimits(LoanProduct product, decimal amount, int termMonths)
    {
        if (amount < product.MinAmount || amount > product.MaxAmount)
            ModelState.AddModelError(nameof(LoanApplicationRequest.RequestedAmount),
                $"Amount must be between {product.MinAmount:0.00} and {product.MaxAmount:0.00} for {product.Name}.");
        if (termMonths < product.MinTermMonths || termMonths > product.MaxTermMonths)
            ModelState.AddModelError(nameof(LoanApplicationRequest.TermMonths),
                $"Term must be between {product.MinTermMonths} and {product.MaxTermMonths} months for {product.Name}.");

        return ModelState.IsValid ? null : ValidationProblem(ModelState);
    }
}
