using System.Text.Json;
using LoanManagement.Api.Data;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services.Nca;
using Microsoft.EntityFrameworkCore;

namespace LoanManagement.Api.Services;

// ---- 6.9 Rights exercised and adverse action ----

public class RightsService(AppDbContext db, IRegulatoryParameters parameters, ICurrentUser user)
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    // Raising a dispute, a complaint, a debt review or a request marks the consumer so that any adverse step needs a second person.
    public async Task SetAsync(int customerId, int? loanId, string reason, string sourceType, int? sourceId, CancellationToken ct)
    {
        // Raising a right must never fail because a policy value is not set yet, so an unset period falls back to 90 days.
        var configured = (await parameters.GetAsync(ParameterKeys.RightsFlagPeriodDays, Today, ct))?.Value;
        var days = int.TryParse(configured, out var parsed) && parsed > 0 ? parsed : 90;
        db.RightsFlags.Add(new RightsFlag
        {
            CustomerId = customerId, LoanId = loanId, Reason = reason, SourceType = sourceType, SourceId = sourceId,
            SetOn = Today, ActiveUntil = Today.AddDays(days <= 0 ? 90 : days)
        });
    }

    public Task<bool> IsFlaggedAsync(int customerId, CancellationToken ct) =>
        db.RightsFlags.AsNoTracking().AnyAsync(f => f.CustomerId == customerId && f.ActiveUntil >= Today, ct);

    public async Task<bool> ApprovedAsync(int loanId, AdverseActionType action, CancellationToken ct)
    {
        var loan = await db.Loans.AsNoTracking().FirstOrDefaultAsync(l => l.Id == loanId, ct);
        if (loan is null) return false;
        if (!await IsFlaggedAsync(loan.CustomerId, ct)) return true;
        return await db.AdverseActionRequests.AsNoTracking()
            .AnyAsync(r => r.LoanId == loanId && r.Action == action && r.Status == AdverseActionStatus.Approved, ct);
    }

    public async Task<ServiceResult<AdverseActionRequest>> RequestAsync(int loanId, AdverseActionType action, string description, string? targetStatus, CancellationToken ct)
    {
        if (!await db.Loans.AnyAsync(l => l.Id == loanId, ct)) return ServiceResult<AdverseActionRequest>.Fail("Loan does not exist.", 404);
        if (string.IsNullOrWhiteSpace(description)) return ServiceResult<AdverseActionRequest>.Fail("Describe the action.", 422);
        var request = new AdverseActionRequest
        {
            LoanId = loanId, Action = action, Description = description.Trim(), TargetStatus = targetStatus,
            RequestedBy = user.Username, RequestedByUserId = user.UserId
        };
        db.AdverseActionRequests.Add(request);
        db.Audit("AdverseAction.Requested", request, $"{action} on loan {loanId}");
        await db.SaveChangesAsync(ct);
        return ServiceResult<AdverseActionRequest>.Success(request);
    }

    public async Task<ServiceResult<AdverseActionRequest>> DecideAsync(int id, bool approve, string reason, CancellationToken ct)
    {
        var request = await db.AdverseActionRequests.FirstOrDefaultAsync(r => r.Id == id, ct);
        if (request is null) return ServiceResult<AdverseActionRequest>.Fail("Request does not exist.", 404);
        if (request.Status != AdverseActionStatus.Pending) return ServiceResult<AdverseActionRequest>.Fail("This request has already been decided.");
        if (request.RequestedByUserId is not null && request.RequestedByUserId == user.UserId)
            return ServiceResult<AdverseActionRequest>.Fail("A different person must decide this request.", 403);
        if (string.IsNullOrWhiteSpace(reason)) return ServiceResult<AdverseActionRequest>.Fail("Give the independent reason for the decision.", 422);

        request.Status = approve ? AdverseActionStatus.Approved : AdverseActionStatus.Rejected;
        request.IndependentReason = reason.Trim();
        request.DecidedBy = user.Username;
        request.DecidedAt = DateTime.UtcNow;
        db.Audit($"AdverseAction.{request.Status}", request, request.Description, reason);
        await db.SaveChangesAsync(ct);
        return ServiceResult<AdverseActionRequest>.Success(request);
    }
}

// ---- 6.7 Disputes ----

public class DisputeService(AppDbContext db, ISequences numbers, IBusinessDays days, IRegulatoryParameters parameters, RightsService rights, ICurrentUser user)
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    public async Task<ServiceResult<Dispute>> OpenAsync(
        int loanId, RequestChannel channel, string reasons, IEnumerable<long>? entryIds, decimal amount, DateOnly? receivedOn, CancellationToken ct)
    {
        var loan = await db.Loans.FirstOrDefaultAsync(l => l.Id == loanId, ct);
        if (loan is null) return ServiceResult<Dispute>.Fail("Loan does not exist.", 404);
        if (string.IsNullOrWhiteSpace(reasons)) return ServiceResult<Dispute>.Fail("Say what is disputed and why.", 422);

        var received = receivedOn ?? Today;
        var business = await parameters.GetIntAsync(ParameterKeys.DisputeResponseBusinessDays, received, ct);
        var dispute = new Dispute
        {
            DisputeNumber = await numbers.NextAsync(AppDbContext.DisputeNumberSequence, "DP", ct), LoanId = loanId, ReceivedOn = received,
            Channel = channel, Reasons = reasons.Trim(), EntryIdsJson = JsonSerializer.Serialize(entryIds ?? []), DisputedAmount = amount,
            ResponseDue = await days.AddAsync(received, business <= 0 ? 10 : business, ct), HandledBy = user.Username
        };
        db.Disputes.Add(dispute);
        await db.SaveChangesAsync(ct);
        await rights.SetAsync(loan.CustomerId, loanId, "Dispute of an account entry", "Dispute", dispute.Id, ct);
        db.Audit("Dispute.Opened", dispute, $"{dispute.DisputeNumber} on {loan.LoanNumber}; answer due {dispute.ResponseDue:yyyy-MM-dd}");
        await db.SaveChangesAsync(ct);
        return ServiceResult<Dispute>.Success(dispute);
    }

    public async Task<ServiceResult<Dispute>> AnswerAsync(int id, bool entryWasWrong, string response, string? outcome, CancellationToken ct)
    {
        var dispute = await db.Disputes.FirstOrDefaultAsync(d => d.Id == id, ct);
        if (dispute is null) return ServiceResult<Dispute>.Fail("Dispute does not exist.", 404);
        if (dispute.Status == DisputeStatus.Closed) return ServiceResult<Dispute>.Fail("This dispute is closed.");
        if (string.IsNullOrWhiteSpace(response)) return ServiceResult<Dispute>.Fail("A written response is required.", 422);

        dispute.EntryWasWrong = entryWasWrong;
        dispute.ResponseText = response.Trim();
        dispute.Outcome = outcome?.Trim();
        dispute.AnsweredAt = DateTime.UtcNow;
        if (dispute.Status == DisputeStatus.Open) dispute.Status = DisputeStatus.Answered;
        db.Audit("Dispute.Answered", dispute, entryWasWrong ? "Entry was wrong" : "Entry was right");
        await db.SaveChangesAsync(ct);
        return ServiceResult<Dispute>.Success(dispute);
    }

    // Referring the matter keeps it open, so it still stops enforcement.
    public async Task<ServiceResult<Dispute>> EscalateAsync(int id, DisputeStatus to, string reference, CancellationToken ct)
    {
        var dispute = await db.Disputes.FirstOrDefaultAsync(d => d.Id == id, ct);
        if (dispute is null) return ServiceResult<Dispute>.Fail("Dispute does not exist.", 404);
        if (to is not (DisputeStatus.AlternativeDisputeResolution or DisputeStatus.Tribunal)) return ServiceResult<Dispute>.Fail("Choose alternative dispute resolution or the Tribunal.", 422);
        if (string.IsNullOrWhiteSpace(reference)) return ServiceResult<Dispute>.Fail("A reference number is required.", 422);
        dispute.Status = to;
        dispute.ReferenceNumber = reference.Trim();
        db.Audit("Dispute.Escalated", dispute, $"{to}: {reference}");
        await db.SaveChangesAsync(ct);
        return ServiceResult<Dispute>.Success(dispute);
    }

    public async Task<ServiceResult<Dispute>> CloseAsync(int id, CancellationToken ct)
    {
        var dispute = await db.Disputes.FirstOrDefaultAsync(d => d.Id == id, ct);
        if (dispute is null) return ServiceResult<Dispute>.Fail("Dispute does not exist.", 404);
        if (dispute.AnsweredAt is null) return ServiceResult<Dispute>.Fail("Answer the dispute in writing before closing it.");
        if (dispute.Status is DisputeStatus.AlternativeDisputeResolution or DisputeStatus.Tribunal && string.IsNullOrWhiteSpace(dispute.Outcome))
            return ServiceResult<Dispute>.Fail("Record the outcome of the referral before closing.");
        dispute.Status = DisputeStatus.Closed;
        dispute.ClosedAt = DateTime.UtcNow;
        db.Audit("Dispute.Closed", dispute, dispute.DisputeNumber);
        await db.SaveChangesAsync(ct);
        return ServiceResult<Dispute>.Success(dispute);
    }

    public Task<bool> HasOpenAsync(int loanId, CancellationToken ct) =>
        db.Disputes.AsNoTracking().AnyAsync(d => d.LoanId == loanId && d.Status != DisputeStatus.Closed, ct);
}

// ---- 6.3 Debit orders ----

public record BankFileLine(int AuthorisationId, int LoanId, decimal Amount, DateOnly Date, string AccountToken, bool Allowed, string? Reason);

public class DebitOrderService(AppDbContext db, IDelivery delivery, ICurrentUser user)
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    // The full account number is hashed into a token and masked; it is never stored.
    public async Task<ServiceResult<PaymentAuthorisation>> CreateAsync(
        int loanId, string bankName, string holder, string accountNumber, decimal maxAmount, bool formulaIsAmountDue, string permittedDays,
        string consentEvidence, CancellationToken ct)
    {
        var loan = await db.Loans.FirstOrDefaultAsync(l => l.Id == loanId, ct);
        if (loan is null) return ServiceResult<PaymentAuthorisation>.Fail("Loan does not exist.", 404);
        var digits = new string(accountNumber.Where(char.IsDigit).ToArray());
        if (digits.Length < 6) return ServiceResult<PaymentAuthorisation>.Fail("Enter the full account number.", 422);
        if (maxAmount <= 0m) return ServiceResult<PaymentAuthorisation>.Fail("Set the most that may be debited.", 422);
        if (string.IsNullOrWhiteSpace(consentEvidence)) return ServiceResult<PaymentAuthorisation>.Fail("Record how the consumer agreed.", 422);

        var auth = new PaymentAuthorisation
        {
            CustomerId = loan.CustomerId, LoanId = loanId, BankName = bankName.Trim(), AccountHolder = holder.Trim(),
            AccountMasked = "****" + digits[^4..], AccountToken = Hashing.Sha($"{bankName.Trim().ToUpperInvariant()}|{digits}"),
            MaxAmount = maxAmount, FormulaIsAmountDue = formulaIsAmountDue, PermittedDays = permittedDays.Trim(), ConsentEvidence = consentEvidence.Trim()
        };
        db.PaymentAuthorisations.Add(auth);
        db.Audit("DebitOrder.Authorised", auth, $"Loan {loan.LoanNumber}, account {auth.AccountMasked}, up to {maxAmount:0.00}");
        await db.SaveChangesAsync(ct);
        return ServiceResult<PaymentAuthorisation>.Success(auth);
    }

    // The consumer's own verified account, agreed to on the website (10.8). The account was verified when it was added, so
    // the authority only carries its masked form and token. Any earlier authority on the loan is ended.
    public async Task<ServiceResult<PaymentAuthorisation>> CreateForVerifiedAccountAsync(
        Loan loan, BankAccount account, decimal maxAmount, string permittedDays, string consentEvidence, string wordingVersion, string wordingText,
        CancellationToken ct)
    {
        if (account.CustomerId != loan.CustomerId) return ServiceResult<PaymentAuthorisation>.Fail("This account does not belong to the consumer.", 403);
        if (account.Status != BankVerificationStatus.Verified) return ServiceResult<PaymentAuthorisation>.Fail("The account has not been verified.", 422);
        if (maxAmount <= 0m) return ServiceResult<PaymentAuthorisation>.Fail("Set the most that may be debited.", 422);

        foreach (var earlier in await db.PaymentAuthorisations.Where(a => a.LoanId == loan.Id && a.Status == AuthorisationStatus.Active).ToListAsync(ct))
        {
            earlier.Status = AuthorisationStatus.CancelledByConsumer;
            earlier.EndedAt = DateTime.UtcNow;
            earlier.EndedReason = "Replaced by a new authority";
            db.Audit("DebitOrder.Ended", earlier, "Replaced by a new authority");
        }

        var now = DateTime.UtcNow;
        var auth = new PaymentAuthorisation
        {
            CustomerId = loan.CustomerId, LoanId = loan.Id, BankName = account.BankName, AccountHolder = account.HolderName,
            AccountMasked = account.AccountMasked, AccountToken = account.AccountToken, MaxAmount = maxAmount, FormulaIsAmountDue = true,
            PermittedDays = permittedDays, ConsentEvidence = consentEvidence, BankAccountId = account.Id, ConsentWordingVersion = wordingVersion,
            ConsentWordingText = wordingText, ConsentedAt = now
        };
        db.PaymentAuthorisations.Add(auth);
        db.Audit("DebitOrder.Authorised", auth, $"Loan {loan.LoanNumber}, account {auth.AccountMasked}, up to {maxAmount:0.00}; agreed on the website, wording {wordingVersion}");
        await db.SaveChangesAsync(ct);
        return ServiceResult<PaymentAuthorisation>.Success(auth);
    }

    public async Task<ServiceResult<PaymentAuthorisation>> ReduceToWritingAsync(int id, DateOnly on, CancellationToken ct)
    {
        var auth = await db.PaymentAuthorisations.FirstOrDefaultAsync(a => a.Id == id, ct);
        if (auth is null) return ServiceResult<PaymentAuthorisation>.Fail("Authorisation does not exist.", 404);
        auth.ReducedToWritingOn = on;
        db.Audit("DebitOrder.InWriting", auth, on.ToString("yyyy-MM-dd"));
        await db.SaveChangesAsync(ct);
        return ServiceResult<PaymentAuthorisation>.Success(auth);
    }

    // The Form 27 notice goes to the consumer before the first charge.
    public async Task<ServiceResult<PaymentAuthorisation>> SendForm27Async(int id, CancellationToken ct)
    {
        var auth = await db.PaymentAuthorisations.Include(a => a.Customer).Include(a => a.Loan).FirstOrDefaultAsync(a => a.Id == id, ct);
        if (auth is null) return ServiceResult<PaymentAuthorisation>.Fail("Authorisation does not exist.", 404);
        var text = $"FORM 27 - NOTICE OF A PAYMENT AUTHORISATION\nAccount {auth.Loan.LoanNumber}. We will debit {auth.BankName} account {auth.AccountMasked} held by {auth.AccountHolder} " +
                   $"for the instalment due, never more than R{Money.Rand(auth.MaxAmount)}, on days {(string.IsNullOrWhiteSpace(auth.PermittedDays) ? "on or after the due date" : auth.PermittedDays)}. " +
                   "You may cancel this at any time by telling us.";
        var record = await delivery.SendAsync(auth.Customer, null, "Form27", auth.Id, Hashing.Sha(text), "Form 27 notice", text, false, ct);
        auth.Form27SentAt = DateTime.UtcNow;
        auth.Form27Proof = record.Proof;
        db.Audit("DebitOrder.Form27Sent", auth, auth.AccountMasked);
        await db.SaveChangesAsync(ct);
        return ServiceResult<PaymentAuthorisation>.Success(auth);
    }

    public async Task<ServiceResult<PaymentAuthorisation>> CancelAsync(int id, bool byConsumer, string reason, CancellationToken ct)
    {
        var auth = await db.PaymentAuthorisations.FirstOrDefaultAsync(a => a.Id == id, ct);
        if (auth is null) return ServiceResult<PaymentAuthorisation>.Fail("Authorisation does not exist.", 404);
        if (auth.Status != AuthorisationStatus.Active) return ServiceResult<PaymentAuthorisation>.Fail("Already ended.");
        auth.Status = byConsumer ? AuthorisationStatus.CancelledByConsumer : AuthorisationStatus.StoppedByStaff;
        auth.EndedAt = DateTime.UtcNow;
        auth.EndedReason = reason;
        db.Audit("DebitOrder.Ended", auth, $"{auth.Status} by {user.Username}", reason);
        await db.SaveChangesAsync(ct);
        return ServiceResult<PaymentAuthorisation>.Success(auth);
    }

    // The mock bank-file adapter: a line for every authorisation with something due, each checked against its authority.
    public async Task<List<BankFileLine>> BuildFileAsync(DateOnly date, CancellationToken ct)
    {
        var auths = await db.PaymentAuthorisations.Include(a => a.Loan).ThenInclude(l => l.Schedule)
            .Where(a => a.Status == AuthorisationStatus.Active).ToListAsync(ct);
        var lines = new List<BankFileLine>();
        foreach (var auth in auths)
        {
            if (await db.CollectionItems.AnyAsync(c => c.AuthorisationId == auth.Id && c.CollectionDate == date, ct)) continue;
            var loan = auth.Loan;
            var due = loan.Schedule.Where(r => r.DueDate <= date).Sum(r => Math.Max(0m, r.Outstanding));
            if (due <= 0m || !LoanStates.AcceptsPayments(loan.Status)) continue;

            var disputed = await db.Disputes.AnyAsync(d => d.LoanId == loan.Id && d.Status != DisputeStatus.Closed, ct);
            var hold = disputed ? "A dispute is open on this account." : loan.Status is LoanStatus.UnderDebtReview or LoanStatus.SuspendedByCourt
                ? "Collection is on hold while the loan is under debt review or suspended by a court." : null;
            var amount = Math.Min(due, auth.MaxAmount);
            var check = DebitOrderRules.Check(auth, loan.Id, amount, date, auth.AccountToken, due, hold is not null, hold);
            db.CollectionItems.Add(new CollectionItem
            {
                CollectionDate = date, AuthorisationId = auth.Id, LoanId = loan.Id, Amount = amount, AccountToken = auth.AccountToken,
                Allowed = check.Allowed, BlockedReason = check.Reason, FileName = $"DEBIT-{date:yyyyMMdd}.csv"
            });
            lines.Add(new BankFileLine(auth.Id, loan.Id, amount, date, auth.AccountToken, check.Allowed, check.Reason));
        }
        await db.SaveChangesAsync(ct);
        return lines;
    }
}

// ---- 6.8 Changes to the agreement ----

public class ChangeService(
    AppDbContext db, IBusinessDays days, IRegulatoryParameters parameters, RightsService rights, IDelivery delivery, LedgerService ledger, ICurrentUser user)
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    public async Task<ServiceResult<ChangeRequest>> RequestAsync(
        int loanId, ChangeSubject subject, string description, decimal? oldValue, decimal? newValue, bool agreedByConsumer, bool variableRate, CancellationToken ct)
    {
        var loan = await db.Loans.FirstOrDefaultAsync(l => l.Id == loanId, ct);
        if (loan is null) return ServiceResult<ChangeRequest>.Fail("Loan does not exist.", 404);
        var noticeDays = await parameters.GetIntAsync(ParameterKeys.ChangeNoticeBusinessDays, Today, ct);
        var current = subject switch
        {
            ChangeSubject.InterestRate => loan.MonthlyInterestRatePercent,
            ChangeSubject.ServiceFee => loan.MonthlyServiceFee,
            _ => oldValue
        };
        var a = ChangeRules.Assess(subject, current, newValue, agreedByConsumer, variableRate, noticeDays <= 0 ? 5 : noticeDays);

        var request = new ChangeRequest
        {
            LoanId = loanId, Kind = a.Kind, Subject = subject, Description = description.Trim(), OldValue = current, NewValue = newValue,
            VariableRateLoan = variableRate, RequestedBy = user.Username
        };
        if (!a.Allowed)
        {
            request.Status = ChangeStatus.Blocked;
            request.BlockedReason = a.BlockedReason;
        }
        else if (a.Kind == ChangeKind.Unilateral && !await rights.ApprovedAsync(loanId, AdverseActionType.FeeChange, ct))
        {
            request.Status = ChangeStatus.Blocked;
            request.BlockedReason = "The consumer recently exercised a right, so a second person must approve this change in the adverse-action queue first.";
        }
        else
        {
            request.Status = a.Kind switch
            {
                ChangeKind.Unilateral => ChangeStatus.NoticeScheduled,
                ChangeKind.Agreed => ChangeStatus.AwaitingSignature,
                _ => ChangeStatus.Effective
            };
        }

        db.ChangeRequests.Add(request);
        db.Audit("Change.Requested", request, $"{subject} on {loan.LoanNumber}: {request.Status}", request.BlockedReason);
        await db.SaveChangesAsync(ct);
        return request.Status == ChangeStatus.Blocked
            ? new ServiceResult<ChangeRequest>(request, request.BlockedReason, 409)
            : ServiceResult<ChangeRequest>.Success(request);
    }

    // A permitted unilateral change takes effect only after the notice period counted from delivery.
    public async Task<ServiceResult<ChangeRequest>> DeliverNoticeAsync(int id, CancellationToken ct)
    {
        var change = await db.ChangeRequests.Include(c => c.Loan).ThenInclude(l => l.Customer).FirstOrDefaultAsync(c => c.Id == id, ct);
        if (change is null) return ServiceResult<ChangeRequest>.Fail("Change does not exist.", 404);
        if (change.Status != ChangeStatus.NoticeScheduled) return ServiceResult<ChangeRequest>.Fail("This change does not need a notice, or is blocked.");

        var noticeDays = await parameters.GetIntAsync(ParameterKeys.ChangeNoticeBusinessDays, Today, ct);
        var calendar = await days.CalendarAsync(ct);
        change.NoticeText = $"NOTICE OF CHANGE\nAccount {change.Loan.LoanNumber}: {change.Description}. From {change.OldValue:0.##} to {change.NewValue:0.##}. " +
                            "This takes effect after the notice period. Tell us if you disagree.";
        var record = await delivery.SendAsync(change.Loan.Customer, null, "ChangeNotice", change.Id, Hashing.Sha(change.NoticeText), "Notice of change", change.NoticeText, false, ct);
        change.NoticeDeliveredAt = DateTime.UtcNow;
        change.EarliestEffective = ChangeRules.EarliestEffective(Today, noticeDays <= 0 ? 5 : noticeDays, calendar);
        db.Audit("Change.NoticeDelivered", change, record.Proof);
        await db.SaveChangesAsync(ct);
        return ServiceResult<ChangeRequest>.Success(change);
    }

    public async Task<ServiceResult<ChangeRequest>> SignAsync(int id, CancellationToken ct)
    {
        var change = await db.ChangeRequests.FirstOrDefaultAsync(c => c.Id == id, ct);
        if (change is null) return ServiceResult<ChangeRequest>.Fail("Change does not exist.", 404);
        if (change.Status != ChangeStatus.AwaitingSignature) return ServiceResult<ChangeRequest>.Fail("This change is not waiting for a signature.");
        change.Status = ChangeStatus.Signed;
        db.Audit("Change.Signed", change, change.Description);
        await db.SaveChangesAsync(ct);
        return ServiceResult<ChangeRequest>.Success(change);
    }

    // Writes a new version of the terms and recalculates the rest of the schedule. The original terms are kept as version 1.
    public async Task<ServiceResult<ChangeRequest>> ApplyAsync(int id, CancellationToken ct)
    {
        var change = await db.ChangeRequests.Include(c => c.Loan).ThenInclude(l => l.Schedule).FirstOrDefaultAsync(c => c.Id == id, ct);
        if (change is null) return ServiceResult<ChangeRequest>.Fail("Change does not exist.", 404);
        var loan = change.Loan;
        var today = Today;

        switch (change.Status)
        {
            case ChangeStatus.Effective or ChangeStatus.Signed: break;
            case ChangeStatus.NoticeScheduled when change.EarliestEffective is { } e && today >= e: break;
            case ChangeStatus.NoticeScheduled: return ServiceResult<ChangeRequest>.Fail("The notice period has not passed. The change cannot take effect yet.");
            default: return ServiceResult<ChangeRequest>.Fail($"A {change.Status} change cannot be applied.");
        }
        if (change.NewValue is null) return ServiceResult<ChangeRequest>.Fail("This kind of change needs the schedule rebuilt manually; record the new terms through a restructure.", 422);

        var versions = await db.LoanTermVersions.Where(v => v.LoanId == loan.Id).ToListAsync(ct);
        if (versions.Count == 0)
        {
            db.LoanTermVersions.Add(new LoanTermVersion
            {
                LoanId = loan.Id, Version = 1, EffectiveFrom = loan.DisbursementDate, Source = "Signed agreement", ScheduleJson = loan.ScheduleBaseJson,
                MonthlyRatePercent = loan.MonthlyInterestRatePercent, MonthlyServiceFee = loan.MonthlyServiceFee, TermMonths = loan.TermMonths, CreatedBy = "system"
            });
        }

        switch (change.Subject)
        {
            case ChangeSubject.InterestRate:
                loan.MonthlyInterestRatePercent = change.NewValue.Value;
                AllocationEngine.Recalculate(loan.Schedule, today, loan.MonthlyInterestRatePercent);
                break;
            case ChangeSubject.ServiceFee:
                var delta = change.NewValue.Value - loan.MonthlyServiceFee;
                foreach (var r in loan.Schedule.Where(r => r.DueDate > today && r.FeesPaid == 0m)) r.FeesDue = Math.Max(0m, r.FeesDue + delta);
                loan.MonthlyServiceFee = change.NewValue.Value;
                break;
            default:
                return ServiceResult<ChangeRequest>.Fail("Only rate and service fee changes can be applied automatically.", 422);
        }

        LoanBalances.Refresh(loan);
        var version = new LoanTermVersion
        {
            LoanId = loan.Id, Version = Math.Max(1, versions.Count == 0 ? 1 : versions.Max(v => v.Version)) + 1, EffectiveFrom = today,
            Source = $"Change {change.Id}: {change.Description}", ScheduleJson = ScheduleSnapshot.Write(loan.Schedule),
            MonthlyRatePercent = loan.MonthlyInterestRatePercent, MonthlyServiceFee = loan.MonthlyServiceFee, TermMonths = loan.TermMonths, CreatedBy = user.Username
        };
        db.LoanTermVersions.Add(version);
        await db.SaveChangesAsync(ct);

        change.TermVersionId = version.Id;
        change.EffectiveOn = today;
        change.Status = ChangeStatus.Effective;
        if (change.Kind == ChangeKind.Agreed)
        {
            var due = await parameters.GetIntAsync(ParameterKeys.AmendedAgreementBusinessDays, today, ct);
            change.AmendedAgreementDueBy = await days.AddAsync(today, due <= 0 ? 20 : due, ct);
        }
        db.Audit("Change.Applied", change, $"Version {version.Version} of loan {loan.LoanNumber}");
        await db.SaveChangesAsync(ct);
        await ledger.SyncAsync(loan, today, ct);
        await db.SaveChangesAsync(ct);
        return ServiceResult<ChangeRequest>.Success(change);
    }
}
