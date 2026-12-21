using System.Text.Json;
using System.Text.RegularExpressions;
using LoanManagement.Api.Data;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services.Nca;
using Microsoft.EntityFrameworkCore;

namespace LoanManagement.Api.Services;

public record SigningPlaceResult(SigningPlace? Place, string? Error, int Status, bool ExceptionUsed);

public static class SigningPlaceRules
{
    private static readonly Regex Private = new(@"private\s*dwelling|\bhome\b|residence|\bhouse\b|\bflat\b|\bapartment\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // An agreement is not signed at the consumer's home (section 74 of the Act on direct marketing).
    public static string? Check(string? location) =>
        location is not null && Private.IsMatch(location)
            ? "An agreement cannot be signed at a private dwelling. Sign at a branch or remotely."
            : null;

    // Decides whether an agreement may be concluded where it was signed. A private dwelling or the consumer's workplace
    // is blocked unless a staff member records why it is allowed, for example a visit the consumer asked for.
    public static SigningPlaceResult Evaluate(SigningPlace? stated, string? location, string? exceptionReason, bool isStaff, bool remoteSignature)
    {
        var place = stated ?? (remoteSignature ? SigningPlace.Remote : null);
        if (place is null) return new(null, "Record where the consumer signed.", 422, false);
        if (!remoteSignature && place == SigningPlace.Remote)
            return new(place, "A signature given in person cannot be recorded as remote.", 422, false);

        // Free text cannot be used to hide a home visit.
        if (place is SigningPlace.Branch or SigningPlace.Workplace && Check(location) is not null) place = SigningPlace.PrivateDwelling;

        if (place is not (SigningPlace.PrivateDwelling or SigningPlace.Workplace)) return new(place, null, 200, false);

        if (!isStaff) return new(place, "An agreement cannot be concluded at a private dwelling or at the consumer's workplace. Sign at a branch or remotely.", 422, false);
        if (string.IsNullOrWhiteSpace(exceptionReason) || exceptionReason.Trim().Length < 10)
            return new(place, "An agreement cannot be concluded at a private dwelling or the consumer's workplace unless you record that the visit was arranged by the consumer or that another exception in the Act applies.", 422, false);
        return new(place, null, 200, true);
    }
}

// ---- 8.1 and 8.2 Marketing, advertising and solicitation ----

public class MarketingService(AppDbContext db, IRegulatoryParameters parameters, IMessageSender sender, ICurrentUser user)
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    // Nothing is pre-ticked: each flag is a choice the consumer made to be excluded.
    public async Task<MarketingPreference> SavePreferenceAsync(
        int customerId, bool telemarketing, bool listSharing, bool massMessages, bool limitIncreases, string channel, CancellationToken ct)
    {
        var version = (await parameters.GetAsync(ParameterKeys.MarketingTextVersion, Today, ct))?.Value ?? "v1";
        var pref = new MarketingPreference
        {
            CustomerId = customerId, OptOutTelemarketing = telemarketing, OptOutListSharing = listSharing, OptOutMassMessages = massMessages,
            DeclineLimitIncreases = limitIncreases, TextVersion = version, Channel = channel, ChosenBy = user.Username
        };
        db.MarketingPreferences.Add(pref);
        db.Audit("Marketing.PreferenceSaved", pref, $"Customer {customerId}, text {version}");
        await db.SaveChangesAsync(ct);
        return pref;
    }

    public async Task<MarketingPreference?> CurrentAsync(int customerId, CancellationToken ct) =>
        await db.MarketingPreferences.AsNoTracking().Where(p => p.CustomerId == customerId).OrderByDescending(p => p.ChosenAt).ThenByDescending(p => p.Id).FirstOrDefaultAsync(ct);

    public static string? BlockReason(MarketingPreference? pref, CommunicationKind kind, string channel)
    {
        if (pref is null) return null;
        if (kind == CommunicationKind.Solicitation && pref.DeclineLimitIncreases) return "The consumer declined credit limit increase offers.";
        if (channel.Equals("Phone", StringComparison.OrdinalIgnoreCase) && pref.OptOutTelemarketing) return "The consumer opted out of telemarketing.";
        if (channel is "Email" or "Sms" && pref.OptOutMassMessages) return "The consumer opted out of mass messages.";
        return null;
    }

    private static string PricingHash(LoanProduct p) =>
        Hashing.Sha($"{p.Id}|{p.FirstLoanMonthlyRatePercent}|{p.SubsequentLoanMonthlyRatePercent}|{p.MonthlyServiceFee}|{p.MinAmount}|{p.MaxAmount}|{p.MinTermMonths}|{p.MaxTermMonths}");

    // The figures in a message are filled in from the live product. Typed-in figures are rejected.
    public static string Render(string body, LoanProduct p) => body
        .Replace("{{FirstLoanRate}}", p.FirstLoanMonthlyRatePercent.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture))
        .Replace("{{SubsequentLoanRate}}", p.SubsequentLoanMonthlyRatePercent.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture))
        .Replace("{{ServiceFee}}", Money.Rand(p.MonthlyServiceFee))
        .Replace("{{MinAmount}}", Money.Rand(p.MinAmount)).Replace("{{MaxAmount}}", Money.Rand(p.MaxAmount))
        .Replace("{{MaxTerm}}", p.MaxTermMonths.ToString());

    public static string? TypedFigures(string body) =>
        Regex.IsMatch(Regex.Replace(body, @"\{\{.*?\}\}", ""), @"R\s?\d|\d+(\.\d+)?\s?%")
            ? "Rates and amounts must use the merge fields, such as {{FirstLoanRate}}, not typed figures." : null;

    public async Task<ServiceResult<CommunicationItem>> CreateAsync(CommunicationKind kind, string title, string body, int productId, string channel, CancellationToken ct)
    {
        if (!await db.LoanProducts.AnyAsync(p => p.Id == productId, ct)) return ServiceResult<CommunicationItem>.Fail("Product does not exist.", 404);
        if (TypedFigures(body) is { } error) return ServiceResult<CommunicationItem>.Fail(error, 422);
        var item = new CommunicationItem { Kind = kind, Title = title.Trim(), Body = body, LoanProductId = productId, Channel = channel, Author = user.Username, AuthorUserId = user.UserId };
        db.CommunicationItems.Add(item);
        db.Audit("Communication.Created", item, title);
        await db.SaveChangesAsync(ct);
        return ServiceResult<CommunicationItem>.Success(item);
    }

    public async Task<ServiceResult<CommunicationItem>> ApproveAsync(int id, CancellationToken ct)
    {
        var item = await db.CommunicationItems.FirstOrDefaultAsync(i => i.Id == id, ct);
        if (item is null) return ServiceResult<CommunicationItem>.Fail("Item does not exist.", 404);
        if (item.AuthorUserId is not null && item.AuthorUserId == user.UserId) return ServiceResult<CommunicationItem>.Fail("A different person must approve it.", 403);
        var product = await db.LoanProducts.AsNoTracking().FirstAsync(p => p.Id == item.LoanProductId, ct);
        item.Status = CommunicationStatus.Approved;
        item.PricingHashAtApproval = PricingHash(product);
        item.ApprovedBy = user.Username;
        item.ApprovedAt = DateTime.UtcNow;
        db.Audit("Communication.Approved", item, item.Title);
        await db.SaveChangesAsync(ct);
        return ServiceResult<CommunicationItem>.Success(item);
    }

    // If the product's pricing changed after approval, the item goes back to draft and must be approved again.
    public async Task<ServiceResult<List<CommunicationSend>>> SendAsync(int id, IReadOnlyList<int> customerIds, CancellationToken ct)
    {
        var item = await db.CommunicationItems.FirstOrDefaultAsync(i => i.Id == id, ct);
        if (item is null) return ServiceResult<List<CommunicationSend>>.Fail("Item does not exist.", 404);
        if (item.Status != CommunicationStatus.Approved) return ServiceResult<List<CommunicationSend>>.Fail("Only an approved item can be sent.");
        var product = await db.LoanProducts.AsNoTracking().FirstAsync(p => p.Id == item.LoanProductId, ct);
        if (PricingHash(product) != item.PricingHashAtApproval)
        {
            item.Status = CommunicationStatus.Draft;
            db.Audit("Communication.PricingChanged", item, "Sent back for approval because the product pricing changed");
            await db.SaveChangesAsync(ct);
            return ServiceResult<List<CommunicationSend>>.Fail("The product pricing changed since approval. The item needs approval again.");
        }

        var text = Render(item.Body, product);
        var sends = new List<CommunicationSend>();
        foreach (var customer in await db.Customers.Where(c => customerIds.Contains(c.Id)).ToListAsync(ct))
        {
            var reason = BlockReason(await CurrentAsync(customer.Id, ct), item.Kind, item.Channel);
            var send = new CommunicationSend
            {
                CommunicationItemId = item.Id, CustomerId = customer.Id, Channel = item.Channel, Audience = "Selected customers", RenderedText = text,
                TextHash = Hashing.Sha(text), Blocked = reason is not null, BlockedReason = reason, SentBy = user.Username
            };
            if (reason is null)
            {
                var channel = Enum.TryParse<DeliveryChannel>(item.Channel, true, out var c) ? c : DeliveryChannel.Email;
                await sender.SendAsync(channel, customer, item.Title, text, ct);
                InboxCapture.Add(db, customer, item.Title, text, channel, null, "Marketing", item.Id, send.TextHash, kind: InboxKind.Marketing);
            }
            db.CommunicationSends.Add(send);
            sends.Add(send);
        }
        await db.SaveChangesAsync(ct);
        return ServiceResult<List<CommunicationSend>>.Success(sends);
    }

    // The register of marketing choices (Form 36), with any marketing that went out against a choice.
    public async Task<OptOutReport> OptOutReportAsync(CancellationToken ct)
    {
        var history = await db.MarketingPreferences.AsNoTracking().OrderBy(p => p.ChosenAt).ThenBy(p => p.Id).ToListAsync(ct);
        var latest = history.GroupBy(p => p.CustomerId).Select(g => g.Last()).ToList();
        var names = await db.Customers.AsNoTracking().Select(c => new { c.Id, c.FirstName, c.LastName }).ToDictionaryAsync(c => c.Id, c => $"{c.FirstName} {c.LastName}".Trim(), ct);

        var optOuts = latest.Where(p => p.OptOutTelemarketing || p.OptOutListSharing || p.OptOutMassMessages || p.DeclineLimitIncreases)
            .OrderByDescending(p => p.ChosenAt)
            .Select(p => new OptOutRow(p.CustomerId, names.GetValueOrDefault(p.CustomerId, ""), p.OptOutTelemarketing, p.OptOutListSharing, p.OptOutMassMessages,
                p.DeclineLimitIncreases, p.ChosenAt, p.Channel, p.TextVersion)).ToList();

        return new OptOutReport(
            latest.Count, latest.Count(p => p.OptOutTelemarketing), latest.Count(p => p.OptOutListSharing), latest.Count(p => p.OptOutMassMessages),
            latest.Count(p => p.DeclineLimitIncreases), await db.CommunicationSends.CountAsync(s => s.Blocked, ct), optOuts, await BreachesAsync(db, ct));
    }

    public static async Task<List<MarketingBreach>> BreachesAsync(AppDbContext db, CancellationToken ct)
    {
        var history = await db.MarketingPreferences.AsNoTracking().ToListAsync(ct);
        var sends = (await (from s in db.CommunicationSends.AsNoTracking()
                            join i in db.CommunicationItems.AsNoTracking() on s.CommunicationItemId equals i.Id
                            select new { Send = s, i.Kind }).ToListAsync(ct)).Select(x => (x.Send, x.Kind)).ToList();
        return MarketingBreaches.Find(history, sends, await db.Disclosures.AsNoTracking().ToListAsync(ct));
    }
}

public record OptOutRow(
    int CustomerId, string Customer, bool Telemarketing, bool ListSharing, bool MassMessages, bool LimitIncreases, DateTime ChosenAt, string Channel, string TextVersion);

public record OptOutReport(
    int CustomersWithChoices, int Telemarketing, int ListSharing, int MassMessages, int LimitIncreases, int BlockedSends,
    List<OptOutRow> OptOuts, List<MarketingBreach> Breaches);

// ---- 9.1 and 9.2 Records, retention and privacy ----

public class RecordsService(AppDbContext db, IRegulatoryParameters parameters, IBusinessDays days, ICurrentUser user)
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    public async Task<LegalHold> PlaceHoldAsync(int? customerId, int? loanId, string reason, CancellationToken ct)
    {
        var hold = new LegalHold { CustomerId = customerId, LoanId = loanId, Reason = reason.Trim(), PlacedBy = user.Username };
        db.LegalHolds.Add(hold);
        db.Audit("LegalHold.Placed", hold, reason);
        await db.SaveChangesAsync(ct);
        return hold;
    }

    public async Task<ServiceResult<LegalHold>> ReleaseHoldAsync(int id, CancellationToken ct)
    {
        var hold = await db.LegalHolds.FirstOrDefaultAsync(h => h.Id == id, ct);
        if (hold is null) return ServiceResult<LegalHold>.Fail("Hold does not exist.", 404);
        if (hold.ReleasedAt is not null) return ServiceResult<LegalHold>.Fail("Already released.");
        hold.ReleasedAt = DateTime.UtcNow;
        hold.ReleasedBy = user.Username;
        db.Audit("LegalHold.Released", hold, hold.Reason);
        await db.SaveChangesAsync(ct);
        return ServiceResult<LegalHold>.Success(hold);
    }

    public async Task<ServiceResult<DeletionRequest>> RequestDeletionAsync(int customerId, string reason, CancellationToken ct)
    {
        var customer = await db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == customerId, ct);
        if (customer is null) return ServiceResult<DeletionRequest>.Fail("Customer does not exist.", 404);
        if (string.IsNullOrWhiteSpace(reason)) return ServiceResult<DeletionRequest>.Fail("Give the reason for deletion.", 422);

        var loans = await db.Loans.AsNoTracking().Where(l => l.CustomerId == customerId).ToListAsync(ct);
        if (loans.Any(l => l.ClosedOn is null && !LoanStates.IsClosed(l.Status))) return ServiceResult<DeletionRequest>.Fail("The consumer still has an open loan.");
        if (await db.LegalHolds.AnyAsync(h => h.ReleasedAt == null && (h.CustomerId == customerId || loans.Select(l => (int?)l.Id).Contains(h.LoanId)), ct))
            return ServiceResult<DeletionRequest>.Fail("A legal hold applies, so the records cannot be deleted.");

        var years = await parameters.GetIntAsync(ParameterKeys.RecordsRetentionYears, Today, ct);
        var floor = await parameters.GetIntAsync(ParameterKeys.RecordsRetentionFloorYears, Today, ct);
        // Kept for the longer of the set period and the legal floor, counted from when each loan closed.
        var span = Math.Max(years, floor);
        var end = loans.Count == 0
            ? DateOnly.FromDateTime(customer.CreatedAt).AddYears(span)
            : loans.Max(l => (l.ClosedOn ?? DateOnly.FromDateTime(l.CreatedAt)).AddYears(span));        if (Today < end) return ServiceResult<DeletionRequest>.Fail($"The records must be kept until {end:yyyy-MM-dd}.");

        var request = new DeletionRequest
        {
            RecordType = "Customer", RecordId = customerId, CustomerId = customerId, Reason = reason.Trim(), RetentionEndsOn = end,
            RequestedBy = user.Username, RequestedByUserId = user.UserId
        };
        db.DeletionRequests.Add(request);
        db.Audit("Deletion.Requested", request, $"Customer {customerId}");
        await db.SaveChangesAsync(ct);
        return ServiceResult<DeletionRequest>.Success(request);
    }

    // A second person approves, and the personal details are erased. The certificate records what was done and when.
    public async Task<ServiceResult<DeletionRequest>> DecideAsync(int id, bool approve, CancellationToken ct)
    {
        var request = await db.DeletionRequests.FirstOrDefaultAsync(r => r.Id == id, ct);
        if (request is null) return ServiceResult<DeletionRequest>.Fail("Request does not exist.", 404);
        if (request.Status != DeletionStatus.Pending) return ServiceResult<DeletionRequest>.Fail("Already decided.");
        if (request.RequestedByUserId is not null && request.RequestedByUserId == user.UserId) return ServiceResult<DeletionRequest>.Fail("A different person must approve.", 403);

        request.ApprovedBy = user.Username;
        request.DecidedAt = DateTime.UtcNow;
        if (!approve)
        {
            request.Status = DeletionStatus.Rejected;
            db.Audit("Deletion.Rejected", request, $"Customer {request.CustomerId}");
            await db.SaveChangesAsync(ct);
            return ServiceResult<DeletionRequest>.Success(request);
        }
        if (await db.LegalHolds.AnyAsync(h => h.ReleasedAt == null && h.CustomerId == request.CustomerId, ct))
            return ServiceResult<DeletionRequest>.Fail("A legal hold was placed after the request.");

        var customer = await db.Customers.FirstAsync(c => c.Id == request.CustomerId, ct);
        customer.FirstName = "Deleted";
        customer.LastName = "Deleted";
        customer.Email = $"deleted-{customer.Id}@invalid.example";
        customer.Phone = null;
        customer.NationalIdNumber = $"DELETED-{customer.Id}";
        customer.AddressLine1 = "Deleted";
        customer.AddressLine2 = null;
        customer.City = "Deleted";
        customer.PostalCode = "0000";
        customer.EmployerName = null;
        customer.Section129Location = null;
        request.Status = DeletionStatus.Executed;
        request.ExecutedAt = DateTime.UtcNow;
        request.Certificate = $"CERTIFICATE OF DELETION\nCustomer {customer.Id}: personal details erased on {DateTime.UtcNow:yyyy-MM-dd}. Approved by {user.Username}. Retention ended {request.RetentionEndsOn:yyyy-MM-dd}.";
        request.CertificateHash = Hashing.Sha(request.Certificate);
        db.Audit("Deletion.Executed", request, $"Customer {customer.Id}");
        await db.SaveChangesAsync(ct);
        return ServiceResult<DeletionRequest>.Success(request);
    }

    public async Task<Disclosure> DiscloseAsync(int customerId, string recipient, string legalBasis, string purpose, string? details, CancellationToken ct)
    {
        var d = new Disclosure { CustomerId = customerId, Recipient = recipient.Trim(), LegalBasis = legalBasis.Trim(), Purpose = purpose.Trim(), Details = details?.Trim(), RecordedBy = user.Username };
        db.Disclosures.Add(d);
        db.Audit("Privacy.Disclosure", d, $"{recipient}: {purpose}");
        await db.SaveChangesAsync(ct);
        return d;
    }

    public async Task<ConsentRecord> RecordConsentAsync(int customerId, string purpose, bool granted, string textVersion, CancellationToken ct)
    {
        var c = new ConsentRecord { CustomerId = customerId, Purpose = purpose.Trim(), Granted = granted, TextVersion = textVersion, RecordedBy = user.Username };
        db.ConsentRecords.Add(c);
        db.Audit("Privacy.Consent", c, $"{purpose}: {(granted ? "granted" : "withdrawn")}");
        await db.SaveChangesAsync(ct);
        return c;
    }

    public async Task<AccessRequest> OpenAccessRequestAsync(int customerId, CancellationToken ct)
    {
        var due = await parameters.GetIntAsync(ParameterKeys.AccessRequestDays, Today, ct);
        var r = new AccessRequest { CustomerId = customerId, DueOn = Today.AddDays(due <= 0 ? 30 : due), HandledBy = user.Username };
        db.AccessRequests.Add(r);
        db.Audit("Privacy.AccessRequested", r, $"Customer {customerId}");
        await db.SaveChangesAsync(ct);
        return r;
    }

    // The consumer asks for the information held about them (requirement 10.13). One request is open at a time; the
    // answer is prepared by the compliance officer and is due within the configured number of days.
    public async Task<ServiceResult<AccessRequest>> OpenOwnAccessRequestAsync(int customerId, CancellationToken ct)
    {
        if (await db.AccessRequests.AnyAsync(a => a.CustomerId == customerId && a.Status == AccessRequestStatus.Open, ct))
            return ServiceResult<AccessRequest>.Fail("You already have a request open. We will answer it by its due date.");
        return ServiceResult<AccessRequest>.Success(await OpenAccessRequestAsync(customerId, ct));
    }

    public async Task<List<AccessRequest>> AccessRequestsForAsync(int customerId, CancellationToken ct) =>
        await db.AccessRequests.AsNoTracking().Where(a => a.CustomerId == customerId).OrderByDescending(a => a.RequestedAt).ToListAsync(ct);

    // Everything held about the consumer, as one bundle with a hash so that what was handed over can be proved.
    public async Task<ServiceResult<object>> AnswerAccessRequestAsync(int id, CancellationToken ct)
    {
        var r = await db.AccessRequests.FirstOrDefaultAsync(a => a.Id == id, ct);
        if (r is null) return ServiceResult<object>.Fail("Request does not exist.", 404);
        var c = await db.Customers.AsNoTracking().FirstAsync(x => x.Id == r.CustomerId, ct);
        var loans = await db.Loans.AsNoTracking().Where(l => l.CustomerId == c.Id).Select(l => new { l.LoanNumber, l.PrincipalAmount, l.Status, l.CreatedAt }).ToListAsync(ct);
        var bundle = new
        {
            customer = new { c.FirstName, c.LastName, c.Email, c.Phone, c.NationalIdNumber, c.AddressLine1, c.City, c.PostalCode, c.EmployerName },
            loans,
            marketing = await db.MarketingPreferences.AsNoTracking().Where(m => m.CustomerId == c.Id).ToListAsync(ct),
            disclosures = await db.Disclosures.AsNoTracking().Where(d => d.CustomerId == c.Id).Select(d => new { d.Recipient, d.Purpose, d.LegalBasis, d.At }).ToListAsync(ct),
            consents = await db.ConsentRecords.AsNoTracking().Where(x => x.CustomerId == c.Id).Select(x => new { x.Purpose, x.Granted, x.At }).ToListAsync(ct)
        };
        r.BundleHash = Hashing.Sha(JsonSerializer.Serialize(bundle));
        r.Status = AccessRequestStatus.Answered;
        r.AnsweredAt = DateTime.UtcNow;
        db.AuditRead("Customer", c.Id, "Personal information access request");
        db.Audit("Privacy.AccessAnswered", r, $"Customer {c.Id}");
        await db.SaveChangesAsync(ct);
        return ServiceResult<object>.Success(bundle);
    }
}

// ---- 9.3 Credit bureau readiness ----

public interface IBureauAdapter
{
    bool IsMock { get; }
    Task<string> SubmitAsync(BureauEvent e, CancellationToken ct);
}

public class MockBureauAdapter : IBureauAdapter
{
    public bool IsMock => true;
    public Task<string> SubmitAsync(BureauEvent e, CancellationToken ct) => Task.FromResult($"MOCK-BUREAU-{e.Id:D6} (not really sent)");
}

public class BureauService(AppDbContext db, IBureauAdapter adapter, IBusinessDays days, IRegulatoryParameters parameters, ICurrentUser user)
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    public async Task<BureauEvent> QueueAsync(Loan loan, BureauEventType type, DateOnly occurredOn, CancellationToken ct)
    {
        var submit = await parameters.GetIntAsync(ParameterKeys.BureauSubmitBusinessDays, Today, ct);
        var e = new BureauEvent
        {
            LoanId = loan.Id, CustomerId = loan.CustomerId, Type = type, OccurredOn = occurredOn,
            PayloadJson = JsonSerializer.Serialize(new { loan.LoanNumber, loan.PrincipalAmount, loan.OutstandingPrincipal, status = loan.Status.ToString(), type = type.ToString() }),
            Immediate = type is BureauEventType.Settled or BureauEventType.Terminated,
            MustBeSentBy = await days.AddAsync(occurredOn, submit <= 0 ? 5 : submit, ct)
        };
        if (type == BureauEventType.Default)
        {
            var notice = await db.PreListingNotices.AsNoTracking().Where(n => n.LoanId == loan.Id).OrderByDescending(n => n.SentAt).FirstOrDefaultAsync(ct);
            e.Status = BureauStatus.Held;
            e.HeldUntil = notice?.HoldUntil;
            e.HeldReason = notice is null ? "A pre-listing notice must go to the consumer first." : "Waiting for the pre-listing notice period to end.";
        }
        db.BureauEvents.Add(e);
        db.Audit("Bureau.Queued", e, $"{type} on loan {loan.LoanNumber}");
        await db.SaveChangesAsync(ct);
        return e;
    }

    public async Task<ServiceResult<PreListingNotice>> SendPreListingNoticeAsync(int loanId, string adverseInformation, CancellationToken ct)
    {
        var loan = await db.Loans.FirstOrDefaultAsync(l => l.Id == loanId, ct);
        if (loan is null) return ServiceResult<PreListingNotice>.Fail("Loan does not exist.", 404);
        var wait = await parameters.GetIntAsync(ParameterKeys.PreListingNoticeBusinessDays, Today, ct);
        var notice = new PreListingNotice
        {
            CustomerId = loan.CustomerId, LoanId = loanId, AdverseInformation = adverseInformation.Trim(), HoldUntil = await days.AddAsync(Today, wait <= 0 ? 20 : wait, ct)
        };
        db.PreListingNotices.Add(notice);
        var held = await db.BureauEvents.Where(e => e.LoanId == loanId && e.Status == BureauStatus.Held && e.HeldUntil == null).ToListAsync(ct);
        foreach (var e in held) { e.HeldUntil = notice.HoldUntil; e.HeldReason = "Waiting for the pre-listing notice period to end."; }
        db.Audit("Bureau.PreListingNotice", notice, $"Loan {loan.LoanNumber}; holds until {notice.HoldUntil:yyyy-MM-dd}");
        await db.SaveChangesAsync(ct);
        return ServiceResult<PreListingNotice>.Success(notice);
    }

    public async Task<ServiceResult<BureauChallenge>> RaiseChallengeAsync(int loanId, string description, CancellationToken ct)
    {
        var loan = await db.Loans.FirstOrDefaultAsync(l => l.Id == loanId, ct);
        if (loan is null) return ServiceResult<BureauChallenge>.Fail("Loan does not exist.", 404);
        var challenge = new BureauChallenge { CustomerId = loan.CustomerId, LoanId = loanId, Description = description.Trim(), RaisedOn = Today, HandledBy = user.Username };
        db.BureauChallenges.Add(challenge);
        foreach (var e in await db.BureauEvents.Where(e => e.LoanId == loanId && e.Status == BureauStatus.Pending).ToListAsync(ct))
        {
            e.Status = BureauStatus.Held;
            e.HeldReason = "The consumer challenged this information.";
        }
        db.Audit("Bureau.ChallengeRaised", challenge, $"Loan {loan.LoanNumber}");
        await db.SaveChangesAsync(ct);
        return ServiceResult<BureauChallenge>.Success(challenge);
    }

    public async Task<ServiceResult<BureauChallenge>> ResolveChallengeAsync(int id, bool upheld, string evidence, CancellationToken ct)
    {
        var c = await db.BureauChallenges.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null) return ServiceResult<BureauChallenge>.Fail("Challenge does not exist.", 404);
        if (c.Outcome != ChallengeOutcome.Pending) return ServiceResult<BureauChallenge>.Fail("Already resolved.");
        if (string.IsNullOrWhiteSpace(evidence)) return ServiceResult<BureauChallenge>.Fail("Record the evidence search.", 422);
        c.Outcome = upheld ? ChallengeOutcome.Upheld : ChallengeOutcome.Rejected;
        c.EvidenceSearch = evidence.Trim();
        c.ClosedOn = Today;
        c.DoNotReport = upheld;
        if (!upheld && !await db.BureauChallenges.AnyAsync(x => x.LoanId == c.LoanId && x.Id != c.Id && x.Outcome == ChallengeOutcome.Pending, ct))
        {
            foreach (var e in await db.BureauEvents.Where(e => e.LoanId == c.LoanId && e.Status == BureauStatus.Held && e.HeldUntil == null).ToListAsync(ct)) e.Status = BureauStatus.Pending;
        }
        db.Audit("Bureau.ChallengeResolved", c, c.Outcome.ToString());
        await db.SaveChangesAsync(ct);
        return ServiceResult<BureauChallenge>.Success(c);
    }

    // Sends what is ready. Held events wait for their notice period and for any challenge to be resolved.
    public async Task<int> SubmitDueAsync(DateOnly asOf, CancellationToken ct)
    {
        var challenged = await db.BureauChallenges.Where(c => c.Outcome == ChallengeOutcome.Pending).Select(c => c.LoanId).ToListAsync(ct);
        var ready = await db.BureauEvents.Where(e => e.Status == BureauStatus.Pending || (e.Status == BureauStatus.Held && e.HeldUntil != null && e.HeldUntil <= asOf)).ToListAsync(ct);
        var sent = 0;
        foreach (var e in ready.Where(e => !challenged.Contains(e.LoanId)))
        {
            e.Reference = await adapter.SubmitAsync(e, ct);
            e.Status = BureauStatus.Submitted;
            e.SubmittedAt = DateTime.UtcNow;
            e.HeldReason = null;
            sent++;
        }
        await db.SaveChangesAsync(ct);
        return sent;
    }
}

// ---- 9.4 Complaints ----

public class ComplaintService(AppDbContext db, ISequences numbers, IBusinessDays days, IRegulatoryParameters parameters, RightsService rights, ICurrentUser user)
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    public async Task<ServiceResult<Complaint>> OpenAsync(int customerId, IReadOnlyList<int> loanIds, string category, string description, string channel, int? disputeId, CancellationToken ct)
    {
        if (!await db.Customers.AnyAsync(c => c.Id == customerId, ct)) return ServiceResult<Complaint>.Fail("Customer does not exist.", 404);
        if (string.IsNullOrWhiteSpace(description)) return ServiceResult<Complaint>.Fail("Describe the complaint.", 422);
        var respond = await parameters.GetIntAsync(ParameterKeys.ComplaintResponseBusinessDays, Today, ct);
        var complaint = new Complaint
        {
            Reference = await numbers.NextAsync(AppDbContext.ComplaintNumberSequence, "CP", ct), CustomerId = customerId, LoanIdsJson = JsonSerializer.Serialize(loanIds),
            DisputeId = disputeId, Category = category.Trim(), Description = description.Trim(), Channel = channel, ReceivedOn = Today, Owner = user.Username,
            ResponseDue = await days.AddAsync(Today, respond <= 0 ? 10 : respond, ct)
        };
        db.Complaints.Add(complaint);
        await db.SaveChangesAsync(ct);
        await rights.SetAsync(customerId, loanIds.Count == 1 ? loanIds[0] : null, "Complaint", "Complaint", complaint.Id, ct);
        db.Audit("Complaint.Opened", complaint, $"{complaint.Reference}: {category}");
        await db.SaveChangesAsync(ct);
        return ServiceResult<Complaint>.Success(complaint);
    }

    public async Task<ServiceResult<Complaint>> RouteAsync(int id, ComplaintRoute route, string? reference, DateOnly? on, CancellationToken ct)
    {
        var c = await db.Complaints.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null) return ServiceResult<Complaint>.Fail("Complaint does not exist.", 404);
        if (c.Status is ComplaintStatus.Closed) return ServiceResult<Complaint>.Fail("This complaint is closed.");
        if (route != ComplaintRoute.DirectResolution && string.IsNullOrWhiteSpace(reference)) return ServiceResult<Complaint>.Fail("Record the reference given by the body it was sent to.", 422);
        c.Route = route;
        c.RouteReference = reference?.Trim();
        c.RouteDate = on ?? Today;
        c.Escalated = route != ComplaintRoute.DirectResolution;
        c.Status = ComplaintStatus.InProgress;
        db.Audit("Complaint.Routed", c, $"{c.Reference} to {route}");
        await db.SaveChangesAsync(ct);
        return ServiceResult<Complaint>.Success(c);
    }

    public async Task<ServiceResult<Complaint>> ResolveAsync(int id, string outcome, decimal? compensation, string? rootCause, CancellationToken ct)
    {
        var c = await db.Complaints.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null) return ServiceResult<Complaint>.Fail("Complaint does not exist.", 404);
        if (string.IsNullOrWhiteSpace(outcome)) return ServiceResult<Complaint>.Fail("Record the outcome.", 422);
        c.Outcome = outcome.Trim();
        c.Compensation = compensation;
        c.RootCause = rootCause?.Trim();
        c.Status = ComplaintStatus.Resolved;
        db.Audit("Complaint.Resolved", c, c.Reference);
        await db.SaveChangesAsync(ct);
        return ServiceResult<Complaint>.Success(c);
    }

    public async Task<ServiceResult<Complaint>> CloseAsync(int id, CancellationToken ct)
    {
        var c = await db.Complaints.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null) return ServiceResult<Complaint>.Fail("Complaint does not exist.", 404);
        if (c.Status != ComplaintStatus.Resolved) return ServiceResult<Complaint>.Fail("Resolve the complaint and record its root cause first.");
        if (string.IsNullOrWhiteSpace(c.RootCause)) return ServiceResult<Complaint>.Fail("Record the root cause before closing.");
        c.Status = ComplaintStatus.Closed;
        c.ClosedOn = Today;
        db.Audit("Complaint.Closed", c, c.Reference);
        await db.SaveChangesAsync(ct);
        return ServiceResult<Complaint>.Success(c);
    }
}
