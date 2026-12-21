using LoanManagement.Api.Data;
using LoanManagement.Api.Dtos;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LoanManagement.Api.Controllers;

// Quotation, understanding step, agreement and signing. Applicants work on their own application; staff can act
// for a consumer who is with them (and are the only ones who can record an in person signature).
[Route("api/loan-applications/{applicationId:int}")]
public class ContractingController(AppDbContext db, IAccess access, IContracting contracting, IChannelContext? channels = null) : ApiControllerBase
{
    [HttpPost("quotation")]
    public async Task<ActionResult<QuotationResponse>> CreateQuotation(int applicationId, QuotationRequest request, CancellationToken ct)
    {
        var app = await LoadAsync(applicationId, ct);
        if (app is null) return NotFound();

        var result = await contracting.CreateQuotationAsync(app, request.Insurance, ct);
        return result.Ok ? QuotationResponse.From(result.Value!) : Failure(result);
    }

    [HttpGet("quotations")]
    public async Task<ActionResult<IEnumerable<QuotationResponse>>> GetQuotations(int applicationId, CancellationToken ct)
    {
        var app = await LoadAsync(applicationId, ct, track: false);
        if (app is null) return NotFound();

        var quotations = await db.Quotations.AsNoTracking().Where(q => q.LoanApplicationId == applicationId)
            .OrderByDescending(q => q.PresentedAt).ToListAsync(ct);
        return Ok(quotations.Select(QuotationResponse.From));
    }

    // Opens the comprehension questions for the open quotation (or returns the ones already started).
    [HttpGet("understanding")]
    public async Task<ActionResult<UnderstandingResponse>> GetUnderstanding(int applicationId, CancellationToken ct)
    {
        var app = await LoadAsync(applicationId, ct);
        if (app is null) return NotFound();

        var result = await contracting.StartUnderstandingAsync(app, ct);
        return result.Ok ? UnderstandingResponse.From(result.Value!) : Failure(result);
    }

    // Read-only: shows the latest check (if any) without starting one or its timer.
    [HttpGet("understanding/status")]
    public async Task<ActionResult<UnderstandingResponse>> GetUnderstandingStatus(int applicationId, CancellationToken ct)
    {
        var app = await LoadAsync(applicationId, ct, track: false);
        if (app is null) return NotFound();

        var check = await db.UnderstandingChecks.AsNoTracking().Where(u => u.LoanApplicationId == applicationId)
            .OrderByDescending(u => u.StartedAt).ThenByDescending(u => u.Id).FirstOrDefaultAsync(ct);
        return check is null ? NotFound() : UnderstandingResponse.From(check);
    }

    [HttpPost("understanding")]
    public async Task<ActionResult<UnderstandingResponse>> SubmitAnswers(int applicationId, AnswersRequest request, CancellationToken ct)
    {
        var app = await LoadAsync(applicationId, ct);
        if (app is null) return NotFound();

        var result = await contracting.SubmitAnswersAsync(app, request.Answers, ct);
        return result.Ok ? UnderstandingResponse.From(result.Value!) : Failure(result);
    }

    // A staff member explains the loan after a failed check and records the outcome.
    [Authorize(Roles = Roles.Credit)]
    [HttpPost("understanding/review")]
    public async Task<ActionResult<UnderstandingResponse>> ReviewUnderstanding(int applicationId, UnderstandingReviewRequest request, CancellationToken ct)
    {
        var app = await LoadAsync(applicationId, ct);
        if (app is null) return NotFound();

        var result = await contracting.ReviewUnderstandingAsync(app, request.Clear == true, request.Note.Trim(), ct);
        return result.Ok ? UnderstandingResponse.From(result.Value!) : Failure(result);
    }

    [HttpPost("agreement")]
    public async Task<ActionResult<AgreementResponse>> CreateAgreement(int applicationId, CancellationToken ct)
    {
        var app = await LoadAsync(applicationId, ct);
        if (app is null) return NotFound();

        var result = await contracting.CreateAgreementAsync(app, ct);
        return result.Ok ? AgreementResponse.From(result.Value!, null) : Failure(result);
    }

    [HttpGet("agreement")]
    public async Task<ActionResult<AgreementResponse>> GetAgreement(int applicationId, CancellationToken ct)
    {
        var app = await LoadAsync(applicationId, ct, track: false);
        if (app is null) return NotFound();

        var agreement = await db.CreditAgreements.AsNoTracking().Where(a => a.LoanApplicationId == applicationId)
            .OrderByDescending(a => a.CreatedAt).ThenByDescending(a => a.Id).FirstOrDefaultAsync(ct);
        return agreement is null ? NotFound() : AgreementResponse.From(agreement, app.Loan?.Id);
    }

    // Signing creates the loan. A tick box or typed name is refused; only an advanced electronic signature
    // (remote) or a staff-recorded in person signature is accepted.
    [HttpPost("agreement/sign")]
    public async Task<ActionResult<LoanResponse>> Sign(int applicationId, SignAgreementRequest request, CancellationToken ct)
    {
        var app = await LoadAsync(applicationId, ct);
        if (app is null) return NotFound();

        var agreement = await db.CreditAgreements.Include(a => a.Quotation).Include(a => a.LoanApplication).ThenInclude(a => a.Customer)
            .Where(a => a.LoanApplicationId == applicationId && a.Status == AgreementStatus.AwaitingSignature)
            .OrderByDescending(a => a.CreatedAt).FirstOrDefaultAsync(ct);
        if (agreement is null) return NotFound();

        var signer = $"{app.Customer.FirstName} {app.Customer.LastName}".Trim();
        var result = await contracting.SignAsync(
            agreement,
            new SignRequest(request.Method, request.Location, request.Device,
                HttpContext.Connection.RemoteIpAddress?.ToString(), access.IsStaff, signer, request.Place, request.PrivateDwellingException,
                access.IsStaff ? null : access.UserId, request.StepUpToken, channels?.Channel), ct);
        if (!result.Ok) return Failure(result);

        var loan = await db.Loans.AsNoTracking().Include(l => l.Customer).Include(l => l.LoanProduct).Include(l => l.Schedule)
            .FirstAsync(l => l.Id == result.Value!.Id, ct);
        return LoanResponse.From(loan, Today);
    }

    private async Task<LoanApplication?> LoadAsync(int id, CancellationToken ct, bool track = true)
    {
        var query = db.LoanApplications.Include(a => a.Customer).Include(a => a.LoanProduct).Include(a => a.Loan).AsQueryable();
        if (!track) query = query.AsNoTracking();
        var app = await query.FirstOrDefaultAsync(a => a.Id == id, ct);
        return app is null || !await access.CanAccessCustomerAsync(app.CustomerId, ct) ? null : app;
    }

    private ObjectResult Failure<T>(ServiceResult<T> result) => result.Status switch
    {
        403 => Problem(statusCode: StatusCodes.Status403Forbidden, detail: result.Error),
        422 => Problem(statusCode: StatusCodes.Status422UnprocessableEntity, detail: result.Error),
        _ => ConflictProblem(result.Error!)
    };
}
