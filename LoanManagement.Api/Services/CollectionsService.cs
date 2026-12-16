using System.Text.Json;
using LoanManagement.Api.Data;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services.Nca;
using Microsoft.EntityFrameworkCore;

namespace LoanManagement.Api.Services;

// ---- 7.1 to 7.7 Default, notices, enforcement, debt review, court orders, loan states and prescription ----

public class CollectionsService(
    AppDbContext db, ICurrentUser user, IAccess access, IBusinessDays days, IRegulatoryParameters parameters, IDelivery delivery,
    RightsService rights, LedgerService ledger)
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    private async Task<Loan?> LoadAsync(int loanId, CancellationToken ct) =>
        await db.Loans.Include(l => l.Customer).Include(l => l.Schedule).FirstOrDefaultAsync(l => l.Id == loanId, ct);

    // ---- 7.6 Loan state machine ----

    private async Task<TransitionContext> ContextAsync(Loan loan, bool complianceApproved, CancellationToken ct)
    {
        var eligibility = await EligibilityAsync(loan, ct);
        var review = await ActiveReviewAsync(loan, ct);
        var court = await db.LegalOrders.AnyAsync(o => o.LoanId == loan.Id && o.Status == LegalOrderStatus.Applied && o.Type == LegalOrderType.SuspendedUntil
            && o.EffectiveFrom <= Today && (o.EffectiveTo == null || o.EffectiveTo >= Today), ct);
        var notice = await db.DefaultNotices.AnyAsync(n => n.LoanId == loan.Id, ct);
        var disputed = await db.Disputes.AnyAsync(d => d.LoanId == loan.Id && d.Status != DisputeStatus.Closed, ct);
        return new TransitionContext(
            eligibility.Eligible, review is not null, court, notice, StatementService.Arrears(loan, Today) <= 0m,
            loan.TotalOutstanding <= 0m, complianceApproved, disputed);
    }

    private static AdverseActionType? AdverseFor(LoanStatus to) => to switch
    {
        LoanStatus.InEnforcement => AdverseActionType.LegalHandover,
        LoanStatus.Terminated => AdverseActionType.Termination,
        LoanStatus.Defaulted or LoanStatus.DefaultNoticeSent => AdverseActionType.Default,
        _ => null
    };

    // A system caller (a daily job or a court-order effect) is not held to a role; every other caller is.
    public async Task<ServiceResult<Loan>> TransitionAsync(
        int loanId, LoanStatus to, string reason, string? evidence, bool complianceApproved, bool system, CancellationToken ct)
    {
        var loan = await LoadAsync(loanId, ct);
        if (loan is null) return ServiceResult<Loan>.Fail("Loan does not exist.", 404);
        if (string.IsNullOrWhiteSpace(reason)) return ServiceResult<Loan>.Fail("Give a reason for the change.", 422);
        return await ApplyTransitionAsync(loan, to, reason, evidence, complianceApproved, system, ct);
    }

    private async Task<ServiceResult<Loan>> ApplyTransitionAsync(
        Loan loan, LoanStatus to, string reason, string? evidence, bool complianceApproved, bool system, CancellationToken ct)
    {
        var result = LoanStateMachine.Check(loan.Status, to, await ContextAsync(loan, complianceApproved, ct));
        if (!result.Allowed) return ServiceResult<Loan>.Fail(result.Reason!);
        if (!system && !result.Roles.Any(access.IsInRole))
            return ServiceResult<Loan>.Fail($"Your role cannot move a loan from {loan.Status} to {to}.", 403);

        if (!system && AdverseFor(to) is { } action && !await rights.ApprovedAsync(loan.Id, action, ct))
            return ServiceResult<Loan>.Fail("The consumer recently exercised a right. A second person must approve this step in the adverse-action queue first.", 409);

        var from = loan.Status;
        loan.Status = to;
        if (to == LoanStatus.Closed) loan.ClosedOn ??= Today;
        db.LoanStateChanges.Add(new LoanStateChange { LoanId = loan.Id, From = from, To = to, Actor = system ? "system" : user.Username, Reason = reason.Trim(), Evidence = evidence });
        db.Audit("Loan.StateChanged", loan, $"{loan.LoanNumber}: {from} -> {to}", reason);
        await db.SaveChangesAsync(ct);
        return ServiceResult<Loan>.Success(loan);
    }

    // ---- 7.1 Default detection ----

    public async Task<(int Opened, int Closed, int Updated)> DetectDefaultsAsync(DateOnly asOf, CancellationToken ct)
    {
        int opened = 0, closed = 0, updated = 0;
        var calendar = await days.CalendarAsync(ct);
        var loans = await db.Loans.Include(l => l.Schedule).Where(l => l.Status != LoanStatus.Closed && l.Status != LoanStatus.Settled
            && l.Status != LoanStatus.WrittenOff && l.Status != LoanStatus.Terminated).ToListAsync(ct);

        foreach (var loan in loans)
        {
            var overdue = loan.Schedule.Where(r => r.DueDate < asOf && r.Outstanding > 0m).ToList();
            var arrears = overdue.Sum(r => r.Outstanding);
            var episode = await db.DefaultEpisodes.FirstOrDefaultAsync(e => e.LoanId == loan.Id && e.ClosedOn == null, ct);

            if (arrears <= 0m)
            {
                if (episode is null) continue;
                episode.ClosedOn = asOf;
                loan.FirstDefaultDate = null;
                closed++;
                if (loan.Status is LoanStatus.InArrears or LoanStatus.Defaulted or LoanStatus.DefaultNoticeSent)
                {
                    var from = loan.Status;
                    loan.Status = LoanStatus.Active;
                    db.LoanStateChanges.Add(new LoanStateChange { LoanId = loan.Id, From = from, To = LoanStatus.Active, Actor = "system", Reason = "Arrears cleared" });
                }
                continue;
            }

            var start = overdue.Min(r => r.DueDate);
            var rearranged = loan.Status is LoanStatus.Restructured or LoanStatus.UnderDebtReview;
            if (episode is null)
            {
                episode = new DefaultEpisode { LoanId = loan.Id, StartDate = start };
                db.DefaultEpisodes.Add(episode);
                opened++;
            }
            else updated++;

            episode.ArrearsAmount = arrears;
            episode.PrincipalAtDefault = loan.OutstandingPrincipal;
            episode.CalendarDaysInDefault = asOf.DayNumber - start.DayNumber;
            episode.BusinessDaysInDefault = calendar.CountBusinessDays(start, asOf);
            episode.Bucket = DefaultAging.Bucket(episode.CalendarDaysInDefault);
            episode.UnderRearrangement = rearranged;
            episode.LastUpdatedAt = DateTime.UtcNow;
            loan.FirstDefaultDate ??= start;

            if (loan.Status == LoanStatus.Active)
            {
                loan.Status = LoanStatus.InArrears;
                db.LoanStateChanges.Add(new LoanStateChange { LoanId = loan.Id, From = LoanStatus.Active, To = LoanStatus.InArrears, Actor = "system", Reason = $"{episode.CalendarDaysInDefault} days overdue" });
            }
        }
        await db.SaveChangesAsync(ct);
        return (opened, closed, updated);
    }

    // ---- 7.2 Section 129 notice, delivery and the enforcement check ----

    public async Task<ServiceResult<Customer>> SetNoticePreferenceAsync(int customerId, Section129Delivery method, string? location, CancellationToken ct)
    {
        var customer = await db.Customers.FirstOrDefaultAsync(c => c.Id == customerId, ct);
        if (customer is null) return ServiceResult<Customer>.Fail("Customer does not exist.", 404);
        if (method == Section129Delivery.NotSet) return ServiceResult<Customer>.Fail("Choose registered mail or personal delivery.", 422);
        if (method == Section129Delivery.PersonalDelivery && string.IsNullOrWhiteSpace(location))
            return ServiceResult<Customer>.Fail("Give the place where the notice must be delivered.", 422);
        customer.Section129Delivery = method;
        customer.Section129Location = location?.Trim();
        customer.Section129PreferenceOn = Today;
        db.Audit("Customer.Section129Preference", customer, method.ToString());
        await db.SaveChangesAsync(ct);
        return ServiceResult<Customer>.Success(customer);
    }

    public async Task<ServiceResult<DefaultNotice>> CreateNoticeAsync(int loanId, CancellationToken ct)
    {
        var loan = await LoadAsync(loanId, ct);
        if (loan is null) return ServiceResult<DefaultNotice>.Fail("Loan does not exist.", 404);
        var episode = await db.DefaultEpisodes.FirstOrDefaultAsync(e => e.LoanId == loanId && e.ClosedOn == null, ct);
        if (episode is null) return ServiceResult<DefaultNotice>.Fail("The loan is not in default.");
        var method = loan.Customer.Section129Delivery;
        if (method == Section129Delivery.NotSet)
            return ServiceResult<DefaultNotice>.Fail("The consumer has not said in writing how a default notice must be delivered.");
        if (await ActiveReviewAsync(loan, ct) is not null) return ServiceResult<DefaultNotice>.Fail("A debt review is in progress. No default notice may be sent.");
        if (await db.Disputes.AnyAsync(d => d.LoanId == loanId && d.Status != DisputeStatus.Closed, ct))
            return ServiceResult<DefaultNotice>.Fail("A dispute is open on this account.");

        var address = method == Section129Delivery.PersonalDelivery
            ? loan.Customer.Section129Location ?? string.Empty
            : (await delivery.CurrentNoticeAddressAsync(loan.CustomerId, ct))?.Address
              ?? $"{loan.Customer.AddressLine1}, {loan.Customer.City}, {loan.Customer.PostalCode}";
        var reinstate = EnforcementEligibility.Reinstatement(StatementService.Arrears(loan, Today), 0m, 0m);
        var text = $"{(loan.IsTest ? "*** TEST DOCUMENT ***\n" : "")}NOTICE OF DEFAULT (section 129)\nAccount {loan.LoanNumber}\nTo: {loan.Customer.FirstName} {loan.Customer.LastName}, {address}\n" +
                   $"You are in default. Arrears: R{Money.Rand(episode.ArrearsAmount)}. To reinstate, pay R{Money.Rand(reinstate)}.\n" +
                   "You may refer this agreement to a debt counsellor, an ombud with jurisdiction, a consumer court or the Tribunal, to resolve the dispute or to agree a plan to bring the payments up to date.";
        var notice = new DefaultNotice
        {
            LoanId = loanId, EpisodeId = episode.Id, CreatedBy = user.Username, Text = text, Hash = Hashing.Sha(text), Method = method, Address = address
        };
        db.DefaultNotices.Add(notice);
        db.Audit("DefaultNotice.Created", notice, $"{loan.LoanNumber} via {method}");
        await db.SaveChangesAsync(ct);

        var copy = await delivery.SendAsync(loan.Customer, null, "DefaultNoticeCopy", notice.Id, notice.Hash, "Notice of default", text, false, ct);
        notice.CourtesyEmailAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);

        if (loan.Status is LoanStatus.InArrears or LoanStatus.Defaulted)
            await ApplyTransitionAsync(loan, LoanStatus.DefaultNoticeSent, "Default notice created", copy.Proof, false, true, ct);
        return ServiceResult<DefaultNotice>.Success(notice);
    }

    // Delivery is proved only with what section 129(7) needs for the chosen method.
    public async Task<ServiceResult<DefaultNotice>> RecordDeliveryAsync(
        int noticeId, string? tracking, string? postalConfirmation, string? recipient, string? mark, DateOnly deliveredOn, CancellationToken ct)
    {
        var notice = await db.DefaultNotices.FirstOrDefaultAsync(n => n.Id == noticeId, ct);
        if (notice is null) return ServiceResult<DefaultNotice>.Fail("Notice does not exist.", 404);
        if (deliveredOn > Today) return ServiceResult<DefaultNotice>.Fail("The delivery date cannot be in the future.", 422);

        if (notice.Method == Section129Delivery.RegisteredMail)
        {
            if (string.IsNullOrWhiteSpace(tracking)) return ServiceResult<DefaultNotice>.Fail("Record the registered mail tracking number.", 422);
            if (string.IsNullOrWhiteSpace(postalConfirmation)) return ServiceResult<DefaultNotice>.Fail("Record the postal service's written confirmation that the item reached the post office.", 422);
            notice.TrackingReference = tracking.Trim();
            notice.PostalConfirmation = postalConfirmation.Trim();
        }
        else
        {
            if (string.IsNullOrWhiteSpace(recipient)) return ServiceResult<DefaultNotice>.Fail("Record the adult who received the notice.", 422);
            if (string.IsNullOrWhiteSpace(mark)) return ServiceResult<DefaultNotice>.Fail("Record the recipient's signature or identifying mark.", 422);
            notice.RecipientName = recipient.Trim();
            notice.RecipientMark = mark.Trim();
        }
        notice.DeliveredOn = deliveredOn;
        db.Audit("DefaultNotice.Delivered", notice, $"{notice.Method} on {deliveredOn:yyyy-MM-dd}");
        await db.SaveChangesAsync(ct);
        return ServiceResult<DefaultNotice>.Success(notice);
    }

    public async Task<ServiceResult<DefaultNotice>> RecordResponseAsync(int noticeId, NoticeResponse response, DateOnly on, bool? planKept, CancellationToken ct)
    {
        var notice = await db.DefaultNotices.FirstOrDefaultAsync(n => n.Id == noticeId, ct);
        if (notice is null) return ServiceResult<DefaultNotice>.Fail("Notice does not exist.", 404);
        notice.Response = response;
        notice.ResponseOn = on;
        notice.PlanKept = planKept;
        db.Audit("DefaultNotice.Response", notice, response.ToString());
        await db.SaveChangesAsync(ct);
        return ServiceResult<DefaultNotice>.Success(notice);
    }

    public async Task<EligibilityResult> EligibilityAsync(Loan loan, CancellationToken ct)
    {
        var today = Today;
        var calendar = await days.CalendarAsync(ct);
        var episode = await db.DefaultEpisodes.AsNoTracking().FirstOrDefaultAsync(e => e.LoanId == loan.Id && e.ClosedOn == null, ct);
        var notice = await db.DefaultNotices.AsNoTracking().Where(n => n.LoanId == loan.Id).OrderByDescending(n => n.CreatedAt).FirstOrDefaultAsync(ct);
        var disputed = await db.Disputes.AnyAsync(d => d.LoanId == loan.Id && d.Status != DisputeStatus.Closed, ct);
        var adr = await db.Disputes.AnyAsync(d => d.LoanId == loan.Id && (d.Status == DisputeStatus.AlternativeDisputeResolution || d.Status == DisputeStatus.Tribunal), ct)
                  || await db.Complaints.AnyAsync(c => c.CustomerId == loan.CustomerId && c.Route != ComplaintRoute.DirectResolution
                      && c.Status != ComplaintStatus.Closed && c.Status != ComplaintStatus.Resolved, ct);
        var review = await ActiveReviewAsync(loan, ct) is not null;
        var suspended = await db.LegalOrders.AnyAsync(o => o.LoanId == loan.Id && o.Status == LegalOrderStatus.Applied && o.Type == LegalOrderType.SuspendedUntil
            && o.EffectiveFrom <= today && (o.EffectiveTo == null || o.EffectiveTo >= today), ct);
        var prescription = await PrescriptionAsync(loan, ct);

        var proof = notice is not null && notice.DeliveredOn is not null && (notice.Method == Section129Delivery.RegisteredMail
            ? !string.IsNullOrWhiteSpace(notice.TrackingReference) && !string.IsNullOrWhiteSpace(notice.PostalConfirmation)
            : !string.IsNullOrWhiteSpace(notice.RecipientName) && !string.IsNullOrWhiteSpace(notice.RecipientMark));

        var input = new EligibilityInput(
            today, episode?.StartDate, loan.Customer?.Section129Delivery ?? Section129Delivery.NotSet, notice is not null,
            notice?.Method ?? Section129Delivery.NotSet, notice?.DeliveredOn, proof, notice?.Response ?? NoticeResponse.None, notice?.PlanKept ?? false,
            StatementService.Arrears(loan, today) <= 0m, disputed, review || suspended, adr, prescription is { Status: "Prescribed" },
            await Min(ParameterKeys.EnforcementMinDaysInDefault, 20, ct), await Min(ParameterKeys.EnforcementMinDaysAfterNotice, 10, ct));
        return EnforcementEligibility.Evaluate(input, calendar);
    }

    private async Task<int> Min(string key, int fallback, CancellationToken ct)
    {
        var v = await parameters.GetIntAsync(key, Today, ct);
        return v <= 0 ? fallback : v;
    }

    public async Task<ServiceResult<EligibilityResult>> CheckEligibilityAsync(int loanId, CancellationToken ct)
    {
        var loan = await LoadAsync(loanId, ct);
        return loan is null ? ServiceResult<EligibilityResult>.Fail("Loan does not exist.", 404) : ServiceResult<EligibilityResult>.Success(await EligibilityAsync(loan, ct));
    }

    // The only way to start enforcement. Without an eligible result nothing is written.
    public async Task<ServiceResult<EnforcementRecord>> StartEnforcementAsync(int loanId, EnforcementKind kind, string? notes, CancellationToken ct)
    {
        var loan = await LoadAsync(loanId, ct);
        if (loan is null) return ServiceResult<EnforcementRecord>.Fail("Loan does not exist.", 404);
        var eligibility = await EligibilityAsync(loan, ct);
        if (!eligibility.Eligible) return ServiceResult<EnforcementRecord>.Fail("Enforcement is not allowed: " + string.Join(" ", eligibility.Reasons));
        if (!await rights.ApprovedAsync(loanId, AdverseActionType.LegalHandover, ct))
            return ServiceResult<EnforcementRecord>.Fail("The consumer recently exercised a right. A second person must approve this step first.");

        var moved = await ApplyTransitionAsync(loan, LoanStatus.InEnforcement, $"Enforcement started ({kind})", null, false, false, ct);
        if (!moved.Ok) return ServiceResult<EnforcementRecord>.Fail(moved.Error!, moved.Status);

        var record = new EnforcementRecord { LoanId = loanId, Kind = kind, CreatedBy = user.Username, EligibilityJson = EvidenceJson.Write(eligibility), Notes = notes?.Trim() };
        db.EnforcementRecords.Add(record);
        db.Audit("Enforcement.Started", record, $"{loan.LoanNumber}: {kind}");
        await db.SaveChangesAsync(ct);
        return ServiceResult<EnforcementRecord>.Success(record);
    }

    public async Task<ServiceResult<decimal>> ReinstatementAsync(int loanId, decimal permittedCharges, decimal enforcementCosts, CancellationToken ct)
    {
        var loan = await LoadAsync(loanId, ct);
        if (loan is null) return ServiceResult<decimal>.Fail("Loan does not exist.", 404);
        return ServiceResult<decimal>.Success(EnforcementEligibility.Reinstatement(StatementService.Arrears(loan, Today), permittedCharges, enforcementCosts));
    }

    // ---- 7.3 Debt review ----

    private async Task<DebtReviewCase?> ActiveReviewAsync(Loan loan, CancellationToken ct)
    {
        var cases = await db.DebtReviewCases.AsNoTracking().Where(c => c.CustomerId == loan.CustomerId && c.Status == DebtReviewCaseStatus.Open).ToListAsync(ct);
        return cases.FirstOrDefault(c => JsonSerializer.Deserialize<List<int>>(c.LoanIdsJson)?.Contains(loan.Id) == true);
    }

    public async Task<ServiceResult<DebtReviewCase>> OpenDebtReviewAsync(
        int customerId, DateOnly applicationDate, string counsellor, string? contact, IReadOnlyList<int> loanIds, CancellationToken ct)
    {
        var customer = await db.Customers.FirstOrDefaultAsync(c => c.Id == customerId, ct);
        if (customer is null) return ServiceResult<DebtReviewCase>.Fail("Customer does not exist.", 404);
        if (string.IsNullOrWhiteSpace(counsellor)) return ServiceResult<DebtReviewCase>.Fail("Record the debt counsellor.", 422);

        var loans = await db.Loans.Where(l => l.CustomerId == customerId && (loanIds.Count == 0 || loanIds.Contains(l.Id))).ToListAsync(ct);
        var open = loans.Where(l => !LoanStates.IsClosed(l.Status)).ToList();
        var term = await Min(ParameterKeys.DebtReviewTerminationBusinessDays, 60, ct);
        var review = new DebtReviewCase
        {
            CustomerId = customerId, ApplicationDate = applicationDate, CounsellorName = counsellor.Trim(), CounsellorContact = contact?.Trim(),
            LoanIdsJson = JsonSerializer.Serialize(open.Select(l => l.Id)), TerminationDecisionDue = await days.AddAsync(applicationDate, term, ct), CreatedBy = user.Username
        };
        db.DebtReviewCases.Add(review);
        customer.DebtReviewStatus = DebtReviewStatus.UnderReview;
        customer.DebtReviewDate = applicationDate;
        await db.SaveChangesAsync(ct);

        foreach (var loan in open.Where(l => l.Status != LoanStatus.UnderDebtReview))
        {
            var from = loan.Status;
            loan.Status = LoanStatus.UnderDebtReview;
            db.LoanStateChanges.Add(new LoanStateChange { LoanId = loan.Id, From = from, To = LoanStatus.UnderDebtReview, Actor = user.Username, Reason = "Debt review notice received" });
        }
        db.StaffTasks.Add(new StaffTask
        {
            Kind = TaskKind.DebtReviewTerminationDecision, Title = $"Decide whether to give a termination notice for debt review of {customer.FirstName} {customer.LastName}",
            DueOn = review.TerminationDecisionDue
        });
        await rights.SetAsync(customerId, null, "Debt review", "DebtReview", review.Id, ct);
        db.Audit("DebtReview.Opened", review, $"Customer {customerId}; decision due {review.TerminationDecisionDue:yyyy-MM-dd}");
        await db.SaveChangesAsync(ct);
        return ServiceResult<DebtReviewCase>.Success(review);
    }

    public async Task<ServiceResult<DebtReviewCase>> GiveTerminationNoticeAsync(int caseId, DateOnly on, CancellationToken ct)
    {
        var review = await db.DebtReviewCases.FirstOrDefaultAsync(c => c.Id == caseId, ct);
        if (review is null) return ServiceResult<DebtReviewCase>.Fail("Debt review does not exist.", 404);
        if (review.Status != DebtReviewCaseStatus.Open) return ServiceResult<DebtReviewCase>.Fail("This review is not open.");
        if (on < review.TerminationDecisionDue) return ServiceResult<DebtReviewCase>.Fail($"A termination notice cannot be given before {review.TerminationDecisionDue:yyyy-MM-dd}.");
        review.Status = DebtReviewCaseStatus.TerminationNoticeGiven;
        review.TerminationNoticeOn = on;
        db.Audit("DebtReview.TerminationNotice", review, on.ToString("yyyy-MM-dd"));
        await db.SaveChangesAsync(ct);
        return ServiceResult<DebtReviewCase>.Success(review);
    }

    public async Task<ServiceResult<DebtReviewCase>> RecordOutcomeAsync(int caseId, DebtReviewOutcome outcome, DateOnly on, string? notes, CancellationToken ct)
    {
        var review = await db.DebtReviewCases.FirstOrDefaultAsync(c => c.Id == caseId, ct);
        if (review is null) return ServiceResult<DebtReviewCase>.Fail("Debt review does not exist.", 404);
        if (outcome == DebtReviewOutcome.None) return ServiceResult<DebtReviewCase>.Fail("Choose an outcome.", 422);

        var customer = await db.Customers.FirstAsync(c => c.Id == review.CustomerId, ct);
        var ids = JsonSerializer.Deserialize<List<int>>(review.LoanIdsJson) ?? [];
        var loans = await db.Loans.Where(l => ids.Contains(l.Id)).ToListAsync(ct);
        var restructured = outcome is DebtReviewOutcome.ConsentOrder or DebtReviewOutcome.CourtOrder or DebtReviewOutcome.VoluntaryPlan;

        review.Outcome = outcome;
        review.OutcomeOn = on;
        review.Notes = notes?.Trim();
        review.Status = DebtReviewCaseStatus.Cleared;
        review.ClearedOn = on;
        review.ResumedOn = restructured ? null : on;
        customer.DebtReviewStatus = restructured ? DebtReviewStatus.Rearranged : DebtReviewStatus.Cleared;

        foreach (var loan in loans.Where(l => l.Status == LoanStatus.UnderDebtReview))
        {
            var to = restructured ? LoanStatus.Restructured : LoanStatus.InArrears;
            loan.Status = to;
            db.LoanStateChanges.Add(new LoanStateChange { LoanId = loan.Id, From = LoanStatus.UnderDebtReview, To = to, Actor = user.Username, Reason = $"Debt review ended: {outcome}" });
        }
        db.Audit("DebtReview.Outcome", review, outcome.ToString(), notes);
        await db.SaveChangesAsync(ct);
        return ServiceResult<DebtReviewCase>.Success(review);
    }

    // ---- 7.5 Court and Tribunal orders ----

    public async Task<ServiceResult<LegalOrder>> RecordOrderAsync(LegalOrder order, CancellationToken ct)
    {
        if (!await db.Loans.AnyAsync(l => l.Id == order.LoanId, ct)) return ServiceResult<LegalOrder>.Fail("Loan does not exist.", 404);
        if (string.IsNullOrWhiteSpace(order.CopyReference)) return ServiceResult<LegalOrder>.Fail("Record where the copy of the order is kept.", 422);
        if (order.Type == LegalOrderType.SuspendedUntil && order.EffectiveTo is null) return ServiceResult<LegalOrder>.Fail("A suspension needs an end date.", 422);
        order.Status = LegalOrderStatus.PendingApproval;
        order.RecordedBy = user.Username;
        order.RecordedByUserId = user.UserId;
        db.LegalOrders.Add(order);
        db.Audit("LegalOrder.Recorded", order, $"{order.Type} on loan {order.LoanId}");
        await db.SaveChangesAsync(ct);
        return ServiceResult<LegalOrder>.Success(order);
    }

    // A second person approves the entry before its effect is applied to the account.
    public async Task<ServiceResult<LegalOrder>> DecideOrderAsync(int orderId, bool approve, CancellationToken ct)
    {
        var order = await db.LegalOrders.FirstOrDefaultAsync(o => o.Id == orderId, ct);
        if (order is null) return ServiceResult<LegalOrder>.Fail("Order does not exist.", 404);
        if (order.Status != LegalOrderStatus.PendingApproval) return ServiceResult<LegalOrder>.Fail("This order has already been decided.");
        if (order.RecordedByUserId is not null && order.RecordedByUserId == user.UserId) return ServiceResult<LegalOrder>.Fail("A different person must approve the order.", 403);

        order.ApprovedBy = user.Username;
        order.DecidedAt = DateTime.UtcNow;
        if (!approve)
        {
            order.Status = LegalOrderStatus.Rejected;
            db.Audit("LegalOrder.Rejected", order, order.Type.ToString());
            await db.SaveChangesAsync(ct);
            return ServiceResult<LegalOrder>.Success(order);
        }

        var loan = await LoadAsync(order.LoanId, ct);
        if (loan is null) return ServiceResult<LegalOrder>.Fail("Loan does not exist.", 404);
        var effect = new Dictionary<string, object?> { ["type"] = order.Type.ToString() };
        void Move(LoanStatus to, string why)
        {
            if (loan.Status == to) return;
            db.LoanStateChanges.Add(new LoanStateChange { LoanId = loan.Id, From = loan.Status, To = to, Actor = user.Username, Reason = why, ApprovalRequestId = order.Id });
            loan.Status = to;
        }

        switch (order.Type)
        {
            case LegalOrderType.SuspendedUntil:
                Move(LoanStatus.SuspendedByCourt, $"Suspended until {order.EffectiveTo:yyyy-MM-dd}");
                effect["suspendedUntil"] = order.EffectiveTo;
                break;
            case LegalOrderType.Restructured:
                if (order.RestructureRatePercent is { } rate)
                {
                    loan.MonthlyInterestRatePercent = rate;
                    AllocationEngine.Recalculate(loan.Schedule, order.EffectiveFrom, rate);
                    LoanBalances.Refresh(loan);
                    effect["monthlyRatePercent"] = rate;
                }
                Move(LoanStatus.Restructured, "Restructured by order");
                break;
            case LegalOrderType.DeclaredUnlawfulVoid:
            {
                var paid = await db.Payments.AsNoTracking().Where(p => p.LoanId == loan.Id && p.ReversedAt == null).ToListAsync(ct);
                var refund = LegalOrderRules.Refund(paid.Select(p => (p.PaymentDate, p.Amount)), loan.MonthlyInterestRatePercent, Today);
                db.StaffTasks.Add(new StaffTask { Kind = TaskKind.Refund, LoanId = loan.Id, Title = $"Refund to the consumer under the order on {loan.LoanNumber}", Amount = refund, DueOn = Today, Details = "Every payment with interest from its date, because the agreement is void." });
                effect["refund"] = refund;
                Move(LoanStatus.Terminated, "Agreement declared unlawful and void");
                break;
            }
            case LegalOrderType.DeclaredRecklessSetAside:
                db.StaffTasks.Add(new StaffTask { Kind = TaskKind.Other, LoanId = loan.Id, Title = $"Set aside rights and obligations under the order on {loan.LoanNumber}", DueOn = Today, Details = order.Notes });
                Move(LoanStatus.Terminated, "Agreement declared reckless; rights set aside");
                break;
            case LegalOrderType.ProvisionSevered:
                effect["note"] = "A provision was severed. The terms are reviewed manually.";
                break;
        }

        order.Status = LegalOrderStatus.Applied;
        order.EffectJson = JsonSerializer.Serialize(effect);
        db.Audit("LegalOrder.Applied", order, $"{order.Type} on {loan.LoanNumber}");
        await db.SaveChangesAsync(ct);
        await ledger.SyncAsync(loan, Today, ct);
        await db.SaveChangesAsync(ct);
        return ServiceResult<LegalOrder>.Success(order);
    }

    // A suspension ends on its own date and the loan goes back to collection by the usual rules.
    public async Task<int> ExpireSuspensionsAsync(DateOnly asOf, CancellationToken ct)
    {
        var due = await db.LegalOrders.Where(o => o.Type == LegalOrderType.SuspendedUntil && o.Status == LegalOrderStatus.Applied && o.EffectiveTo < asOf).ToListAsync(ct);
        var count = 0;
        foreach (var order in due)
        {
            var loan = await db.Loans.FirstOrDefaultAsync(l => l.Id == order.LoanId, ct);
            if (loan?.Status != LoanStatus.SuspendedByCourt) continue;
            loan.Status = LoanStatus.InArrears;
            db.LoanStateChanges.Add(new LoanStateChange { LoanId = loan.Id, From = LoanStatus.SuspendedByCourt, To = LoanStatus.InArrears, Actor = "system", Reason = "Court suspension ended" });
            count++;
        }
        await db.SaveChangesAsync(ct);
        return count;
    }

    // ---- 7.7 Prescription ----

    public record PrescriptionView(DateOnly? DebtDue, DateOnly? Date, string Status, int Years);

    public async Task<PrescriptionView> PrescriptionAsync(Loan loan, CancellationToken ct)
    {
        var years = await Min(ParameterKeys.PrescriptionYears, 3, ct);
        if (loan.FirstDefaultDate is null) return new(null, null, "Not running", years);
        var events = await db.PrescriptionEvents.AsNoTracking().Where(e => e.LoanId == loan.Id).Select(e => e.Date).ToListAsync(ct);
        var parts = await db.Payments.AsNoTracking().Where(p => p.LoanId == loan.Id && p.ReversedAt == null && p.PaymentDate >= loan.FirstDefaultDate).Select(p => p.PaymentDate).ToListAsync(ct);
        var date = Prescription.Date(loan.FirstDefaultDate.Value, events.Concat(parts), years);
        return new(loan.FirstDefaultDate, date, Prescription.Status(date, Today), years);
    }

    public async Task<ServiceResult<PrescriptionEvent>> RecordPrescriptionEventAsync(int loanId, PrescriptionEventType type, DateOnly date, string? note, CancellationToken ct)
    {
        if (!await db.Loans.AnyAsync(l => l.Id == loanId, ct)) return ServiceResult<PrescriptionEvent>.Fail("Loan does not exist.", 404);
        var e = new PrescriptionEvent { LoanId = loanId, Type = type, Date = date, Note = note?.Trim(), RecordedBy = user.Username };
        db.PrescriptionEvents.Add(e);
        db.Audit("Prescription.EventRecorded", e, $"{type} on {date:yyyy-MM-dd}");
        await db.SaveChangesAsync(ct);
        return ServiceResult<PrescriptionEvent>.Success(e);
    }

    // ---- The daily job ----

    public async Task<object> RunDailyAsync(DateOnly asOf, CancellationToken ct)
    {
        var expired = await ExpireSuspensionsAsync(asOf, ct);
        var (opened, closed, updated) = await DetectDefaultsAsync(asOf, ct);
        return new { opened, closed, updated, suspensionsEnded = expired };
    }
}
