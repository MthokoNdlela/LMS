using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LoanManagement.Api.Controllers;
using LoanManagement.Api.Data;
using LoanManagement.Api.Dtos;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services;
using LoanManagement.Api.Services.Nca;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LoanManagement.Tests;

public class ThrowingScanner : IMalwareScanner
{
    public string Name => "Broken scanner";
    public bool IsMock => false;
    public Task<ScanResult> ScanAsync(byte[] content, string fileName, CancellationToken ct) => throw new InvalidOperationException("scanner offline");
}

public class UnscannableScanner : IMalwareScanner
{
    public string Name => "Busy scanner";
    public bool IsMock => false;
    public Task<ScanResult> ScanAsync(byte[] content, string fileName, CancellationToken ct) =>
        Task.FromResult(new ScanResult(ScanVerdict.Unscannable, "timed out", Name));
}

public class UploadTests
{
    private static byte[] Png() => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4];
    private static byte[] Jpeg() => [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3, 4, 5];
    private static byte[] PdfWith(string extra) => Encoding.Latin1.GetBytes("%PDF-1.4\n" + extra);

    private static Task<ServiceResult<CustomerDocument>> Upload(JourneyHarness j, string name, byte[] bytes, DocumentType type = DocumentType.Payslip) =>
        j.Uploads.UploadAsync(j.Customer.Id, null, type, name, "application/octet-stream", bytes, default);

    [Fact]
    public async Task A_clean_pdf_is_stored_with_its_hash_size_and_scan_record()
    {
        var j = await JourneyHarness.CreateAsync();

        var result = await Upload(j, "pay.pdf", JourneyHarness.Pdf);

        Assert.True(result.Ok, result.Error);
        var doc = result.Value!;
        Assert.True(doc.HasContent);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(JourneyHarness.Pdf)), doc.ContentHash);
        Assert.Equal(JourneyHarness.Pdf.Length, doc.SizeBytes);
        Assert.Equal("application/pdf", doc.ContentType);
        Assert.Equal(DocumentStatus.Pending, doc.Status);
        Assert.StartsWith("db:customer-documents/", doc.StorageReference);
        Assert.Equal("Mock malware scanner", doc.ScanProvider);
        Assert.NotNull(doc.ScannedAt);
        Assert.Equal(JourneyHarness.Pdf, (await j.Db.CustomerDocumentContents.SingleAsync()).Content);
        Assert.Contains(j.Db.DocumentUploadAttempts, a => a.Outcome == UploadOutcome.Accepted && a.CustomerDocumentId == doc.Id);
        Assert.Contains(j.Db.AuditLogs, a => a.Action == "CustomerDocument.Uploaded");
    }

    [Fact]
    public async Task Png_and_jpeg_files_are_accepted_by_their_magic_bytes()
    {
        var j = await JourneyHarness.CreateAsync();

        Assert.True((await Upload(j, "scan.png", Png())).Ok);
        Assert.True((await Upload(j, "scan.jpg", Jpeg())).Ok);
        Assert.Equal("image/png", (await j.Db.CustomerDocuments.SingleAsync(d => d.FileName == "scan.png")).ContentType);
        Assert.Equal("image/jpeg", (await j.Db.CustomerDocuments.SingleAsync(d => d.FileName == "scan.jpg")).ContentType);
    }

    [Fact]
    public async Task A_file_with_the_eicar_test_string_is_rejected_and_recorded_and_never_stored()
    {
        var j = await JourneyHarness.CreateAsync();

        var result = await Upload(j, "pay.pdf", PdfWith(MockMalwareScanner.Eicar));

        Assert.False(result.Ok);
        Assert.Equal(422, result.Status);
        Assert.Contains("safety check", result.Error);
        Assert.Empty(j.Db.CustomerDocuments.Where(d => d.HasContent));
        Assert.Empty(j.Db.CustomerDocumentContents);
        var attempt = await j.Db.DocumentUploadAttempts.SingleAsync();
        Assert.Equal(UploadOutcome.Infected, attempt.Outcome);
        Assert.Equal(64, attempt.Sha256!.Length);
        Assert.Contains(j.Db.AuditLogs, a => a.Action == "CustomerDocument.UploadRejected");
    }

    [Theory]
    [InlineData("<script>alert(1)</script>")]
    [InlineData("<SCRIPT SRC=x>")]
    [InlineData("javascript:alert(1)")]
    [InlineData("<</S /JavaScript /JS (app.alert(1))>>")]
    [InlineData("<</S /Launch /F (cmd.exe)>>")]
    [InlineData("<?php system($_GET['c']); ?>")]
    public async Task A_file_with_embedded_script_markers_is_rejected(string marker)
    {
        var j = await JourneyHarness.CreateAsync();

        var result = await Upload(j, "pay.pdf", PdfWith(marker));

        Assert.False(result.Ok);
        Assert.Equal(UploadOutcome.Infected, (await j.Db.DocumentUploadAttempts.SingleAsync()).Outcome);
        Assert.Empty(j.Db.CustomerDocuments.Where(d => d.HasContent));
    }

    [Fact]
    public async Task The_limit_is_five_megabytes_exactly()
    {
        var j = await JourneyHarness.CreateAsync();
        var atLimit = new byte[UploadedFiles.MaxBytes];
        Encoding.ASCII.GetBytes("%PDF-1.4").CopyTo(atLimit, 0);
        var over = new byte[UploadedFiles.MaxBytes + 1];
        Encoding.ASCII.GetBytes("%PDF-1.4").CopyTo(over, 0);

        var tooBig = await Upload(j, "big.pdf", over);
        var ok = await Upload(j, "ok.pdf", atLimit);

        Assert.Equal(422, tooBig.Status);
        Assert.Contains("5 MB", tooBig.Error);
        Assert.True(ok.Ok, ok.Error);
        Assert.Contains(j.Db.DocumentUploadAttempts, a => a.Outcome == UploadOutcome.TooLarge);
    }

    [Fact]
    public async Task A_file_of_the_wrong_type_or_with_a_false_name_is_rejected()
    {
        var j = await JourneyHarness.CreateAsync();

        var text = await Upload(j, "pay.pdf", Encoding.ASCII.GetBytes("just some words"));
        var exe = await Upload(j, "pay.pdf", Encoding.ASCII.GetBytes("MZ\u0090 program"));
        var disguised = await Upload(j, "pay.png", JourneyHarness.Pdf);
        var empty = await Upload(j, "pay.pdf", []);
        var system = await Upload(j, "x.pdf", JourneyHarness.Pdf, DocumentType.SignedAgreement);

        foreach (var r in new[] { text, exe, disguised, empty, system }) { Assert.False(r.Ok); Assert.Equal(422, r.Status); }
        Assert.Empty(j.Db.CustomerDocuments.Where(d => d.HasContent));
        Assert.Equal(5, await j.Db.DocumentUploadAttempts.CountAsync());
        Assert.Contains(j.Db.DocumentUploadAttempts, a => a.Outcome == UploadOutcome.Empty);
        Assert.Contains(j.Db.DocumentUploadAttempts, a => a.Outcome == UploadOutcome.WrongType);
        Assert.Contains(j.Db.DocumentUploadAttempts, a => a.Outcome == UploadOutcome.NotAllowed);
    }

    [Fact]
    public async Task A_file_that_cannot_be_scanned_is_rejected_and_recorded()
    {
        var j = await JourneyHarness.CreateAsync();
        var gate = new LendingGate(j.Db, j.Parameters);

        foreach (IMalwareScanner scanner in new IMalwareScanner[] { new ThrowingScanner(), new UnscannableScanner() })
        {
            var service = new DocumentUploadService(j.Db, scanner, gate, j.Who);
            var result = await service.UploadAsync(j.Customer.Id, null, DocumentType.Payslip, "pay.pdf", null, JourneyHarness.Pdf, default);
            Assert.False(result.Ok);
            Assert.Contains("could not check", result.Error);
        }
        Assert.Empty(j.Db.CustomerDocuments.Where(d => d.HasContent));
        Assert.Equal(2, await j.Db.DocumentUploadAttempts.CountAsync(a => a.Outcome == UploadOutcome.Unscannable));
    }

    [Fact]
    public async Task The_mock_scanner_is_never_accepted_as_a_real_check_in_production()
    {
        var j = await JourneyHarness.CreateAsync(sandbox: false);

        var result = await Upload(j, "pay.pdf", JourneyHarness.Pdf);

        Assert.False(result.Ok);
        Assert.Equal(503, result.Status);
        Assert.Empty(j.Db.CustomerDocuments.Where(d => d.HasContent));
        Assert.Equal(UploadOutcome.Unscannable, (await j.Db.DocumentUploadAttempts.SingleAsync()).Outcome);
    }

    [Fact]
    public async Task A_download_returns_the_stored_bytes_and_is_written_to_the_audit_log()
    {
        var j = await JourneyHarness.CreateAsync();
        var doc = (await Upload(j, "pay.pdf", JourneyHarness.Pdf)).Value!;

        var content = await j.Uploads.GetContentAsync(j.Customer.Id, doc.Id, default);

        Assert.True(content.Ok);
        Assert.Equal(JourneyHarness.Pdf, content.Value!.Content);
        Assert.Contains(j.Db.AuditLogs, a => a.Action == "CustomerDocument.Viewed" && a.EntityId == doc.Id && a.IsRead);
        Assert.Equal(404, (await j.Uploads.GetContentAsync(j.Customer.Id + 99, doc.Id, default)).Status);
    }

    [Fact]
    public async Task An_applicant_can_only_upload_and_download_on_their_own_customer()
    {
        var j = await JourneyHarness.CreateAsync();
        var other = await j.C.RegisterAsync("other@example.com", "083 765 4321", ConsumerHarness.MakeId("850505", 4321));
        var doc = (await Upload(j, "pay.pdf", JourneyHarness.Pdf)).Value!;
        var stranger = new CustomerDocumentsController(j.Db, j.Who, new FakeAccess(false, other.CustomerId), j.Uploads).WithContext();
        var owner = new CustomerDocumentsController(j.Db, j.Who, new FakeAccess(false, j.Customer.Id), j.Uploads).WithContext();

        FormFile NewFile() => new(new MemoryStream(JourneyHarness.Pdf), 0, JourneyHarness.Pdf.Length, "file", "pay.pdf") { Headers = new HeaderDictionary(), ContentType = "application/pdf" };
        var form = new UploadDocumentRequest { Type = DocumentType.Payslip, File = NewFile() };

        Assert.IsType<NotFoundResult>((await stranger.Upload(j.Customer.Id, form, default)).Result);
        Assert.IsType<NotFoundResult>(await stranger.Content(j.Customer.Id, doc.Id, default));
        Assert.IsType<FileContentResult>(await owner.Content(j.Customer.Id, doc.Id, default));
        Assert.NotNull((await owner.Upload(j.Customer.Id, new UploadDocumentRequest { Type = DocumentType.Payslip, File = NewFile() }, default)).Value);
        Assert.Equal(2, await j.Db.CustomerDocuments.CountAsync(d => d.CustomerId == j.Customer.Id && d.HasContent));
    }

    [Fact]
    public async Task The_staff_metadata_flow_still_works_without_a_file()
    {
        var j = await JourneyHarness.CreateAsync();
        var staff = new CustomerDocumentsController(j.Db, new TestUser(7, "officer"), new FakeAccess(true), j.Uploads).WithContext();

        var created = await staff.Create(j.Customer.Id, new DocumentRequest { Type = DocumentType.IdDocument, FileName = "id.pdf", StorageReference = "s3://bucket/id.pdf" }, default);

        Assert.Equal(201, created.Result.Status());
        var doc = await j.Db.CustomerDocuments.SingleAsync(d => d.StorageReference == "s3://bucket/id.pdf");
        Assert.False(doc.HasContent);
        Assert.Equal(404, (await j.Uploads.GetContentAsync(j.Customer.Id, doc.Id, default)).Status);
    }

    [Fact]
    public async Task A_profile_cannot_hold_an_unlimited_number_of_uploads()
    {
        var j = await JourneyHarness.CreateAsync();
        for (var i = 0; i < DocumentUploadService.MaxDocumentsPerCustomer; i++)
            j.Db.CustomerDocuments.Add(new CustomerDocument { CustomerId = j.Customer.Id, FileName = $"f{i}.pdf", StorageReference = "x", HasContent = true, Type = DocumentType.Other });
        await j.Db.SaveChangesAsync();

        var result = await Upload(j, "one-more.pdf", JourneyHarness.Pdf);

        Assert.Equal(409, result.Status);
    }
}

public class OutcomeTests
{
    [Fact]
    public async Task A_clean_application_is_shown_as_approved_with_the_quotation_as_the_next_step()
    {
        var j = await JourneyHarness.CreateAsync();
        var app = await j.SubmitAsync();

        var status = await j.StatusAsync(app.Id);

        Assert.Equal(ApplicationState.Approved, status.State);
        Assert.False(status.ShouldPoll);
        Assert.True(status.CanWithdraw);
        Assert.Equal("quotation", status.Progress!.NextStep);
        Assert.False(status.EvidenceComplete);
    }

    [Fact]
    public async Task An_application_marked_approved_without_a_decision_and_assessment_is_not_shown_as_approved()
    {
        var j = await JourneyHarness.CreateAsync();
        var app = await j.FillAsync();
        app.Status = ApplicationStatus.Approved;
        await j.Db.SaveChangesAsync();

        var status = await j.StatusAsync(app.Id);

        Assert.Equal(ApplicationState.BeingAssessed, status.State);
        Assert.True(status.ShouldPoll);
        Assert.DoesNotContain("approved", status.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_referred_application_shows_the_expected_response_time_from_the_parameter()
    {
        var j = await JourneyHarness.CreateAsync(documents: false);
        var app = await j.SubmitAsync();
        Assert.Equal(ApplicationStatus.UnderReview, app.Status);

        var status = await j.StatusAsync(app.Id);
        Assert.Equal(ApplicationState.Referred, status.State);
        Assert.Equal(2, status.ExpectedResponseBusinessDays);
        Assert.Contains("2 business days", status.Message);

        await j.SetParameterAsync(ParameterKeys.JourneyReferralResponseBusinessDays, "3");
        Assert.Contains("3 business days", (await j.StatusAsync(app.Id)).Message);
    }

    [Fact]
    public async Task A_declined_application_shows_a_neutral_message_and_offers_the_written_reason()
    {
        var j = await JourneyHarness.CreateAsync();
        var app = await j.SubmitAsync(debtReview: true);

        var status = await j.StatusAsync(app.Id);

        Assert.Equal(ApplicationState.Declined, status.State);
        Assert.True(status.CanAskForReasons);
        Assert.Contains("in writing", status.Message);
        Assert.DoesNotContain("debt review", status.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("approved", status.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task One_action_asks_for_the_reason_and_the_letter_goes_out_by_the_chosen_channel()
    {
        var j = await JourneyHarness.CreateAsync();
        var app = await j.SubmitAsync(debtReview: true);
        j.Customer.PreferredDelivery = DeliveryChannel.Sms;
        await j.Db.SaveChangesAsync();

        var result = await j.Journey.RequestReasonsAsync(j.Customer.Id, app.Id, default);

        Assert.True(result.Ok, result.Error);
        Assert.Equal(ReasonRequestStatus.Delivered, result.Value!.Status);
        Assert.Equal(DeliveryChannel.Sms, result.Value.DeliveredVia);
        var request = await j.Db.ReasonRequests.SingleAsync();
        Assert.Equal("Website", request.RequestedVia);
        Assert.Equal("DEBT_REVIEW_ACTIVE", request.DominantReasonCode);
        Assert.Contains(ReasonCatalogue.Plain("DEBT_REVIEW_ACTIVE", "en"), request.LetterText);
        Assert.NotNull(request.DeliveryProof);
        var record = await j.Db.DeliveryRecords.SingleAsync(d => d.DocumentType == "ReasonLetter");
        Assert.Equal(DeliveryChannel.Sms, record.Channel);
        Assert.Equal(request.LetterHash, record.DocumentHash);

        var status = await j.StatusAsync(app.Id);
        Assert.False(status.CanAskForReasons);
        Assert.Equal("We sent you the reason in writing.", status.ReasonRequest!.Message);
    }

    [Fact]
    public async Task The_written_reason_can_only_be_requested_for_a_declined_application_and_only_once()
    {
        var j = await JourneyHarness.CreateAsync();
        var approved = await j.SubmitAsync();

        Assert.False((await j.Journey.RequestReasonsAsync(j.Customer.Id, approved.Id, default)).Ok);
        Assert.Empty(j.Db.ReasonRequests);

        await j.Journey.WithdrawAsync(j.Customer.Id, approved.Id, default);
        await j.SetParameterAsync(ParameterKeys.JourneyReapplyWaitDays, "0");
        var declined = await j.SubmitAsync("second", debtReview: true);
        Assert.True((await j.Journey.RequestReasonsAsync(j.Customer.Id, declined.Id, default)).Ok);
        Assert.False((await j.Journey.RequestReasonsAsync(j.Customer.Id, declined.Id, default)).Ok);
        Assert.Equal(1, await j.Db.ReasonRequests.CountAsync());
    }

    [Fact]
    public async Task When_no_letter_template_exists_the_request_stays_open_for_staff()
    {
        var j = await JourneyHarness.CreateAsync();
        var app = await j.SubmitAsync(debtReview: true);
        j.Db.DocumentTemplates.RemoveRange(j.Db.DocumentTemplates.Where(t => t.Type == TemplateType.ReasonLetter));
        await j.Db.SaveChangesAsync();

        var result = await j.Journey.RequestReasonsAsync(j.Customer.Id, app.Id, default);

        Assert.True(result.Ok);
        Assert.Equal(ReasonRequestStatus.Open, result.Value!.Status);
        Assert.Empty(j.Db.DeliveryRecords.Where(d => d.DocumentType == "ReasonLetter"));
    }

    [Fact]
    public async Task An_application_can_be_withdrawn_at_any_stage_before_signing()
    {
        var j = await JourneyHarness.CreateAsync();
        var draft = await j.FillAsync();
        Assert.True((await j.Journey.WithdrawAsync(j.Customer.Id, draft.Id, default)).Ok);
        Assert.Equal(ApplicationState.Withdrawn, (await j.StatusAsync(draft.Id)).State);
        Assert.False((await j.Journey.WithdrawAsync(j.Customer.Id, draft.Id, default)).Ok);

        var approved = await j.SubmitAsync("again");
        await j.Web.RequestQuotationAsync(j.Customer.Id, approved.Id, default);
        var withdrawn = await j.Journey.WithdrawAsync(j.Customer.Id, approved.Id, default);

        Assert.True(withdrawn.Ok, withdrawn.Error);
        Assert.Equal(ApplicationStatus.Withdrawn, approved.Status);
        Assert.NotNull(approved.WithdrawnAt);
        Assert.DoesNotContain(j.Db.Quotations, q => q.Status == QuotationStatus.Open);
        Assert.Contains(j.Db.AuditLogs, a => a.Action == "LoanApplication.Withdrawn");
    }

    [Fact]
    public async Task A_signed_application_cannot_be_withdrawn()
    {
        var j = await JourneyHarness.CreateAsync();
        var app = await SignedAsync(j);

        var result = await j.Journey.WithdrawAsync(j.Customer.Id, app.Id, default);

        Assert.False(result.Ok);
        Assert.Contains("already signed", result.Error);
        Assert.False((await j.StatusAsync(app.Id)).CanWithdraw);
    }

    internal static async Task<LoanApplication> SignedAsync(JourneyHarness j)
    {
        var app = await j.SubmitAsync();
        var agreement = await WebFlow.ReadyToSignAsync(j, app);
        var signed = await j.H.Contracting.SignAsync(agreement, new SignRequest("AdvancedElectronic", null, "browser", "1.2.3.4", false, "Sipho Dlamini",
            UserId: j.User.Id, StepUpToken: await j.C.StepUpTokenAsync(j.User)), default);
        Assert.True(signed.Ok, signed.Error);
        return app;
    }

    [Fact]
    public async Task Every_outcome_message_shown_is_logged_and_the_log_cannot_be_edited()
    {
        var j = await JourneyHarness.CreateAsync();
        var app = await j.SubmitAsync();

        await j.Journey.RecordOutcomeViewAsync(j.Customer.Id, app.Id, default);
        await j.Journey.RecordOutcomeViewAsync(j.Customer.Id, app.Id, default);

        var views = await j.Db.OutcomeViews.ToListAsync();
        Assert.Equal(2, views.Count);
        Assert.All(views, v =>
        {
            Assert.Equal("Approved", v.State);
            Assert.Equal(j.User.Id, v.UserId);
            Assert.Contains("read your quotation", v.MessageText);
        });
        Assert.Equal(2, await j.Db.AuditLogs.CountAsync(a => a.Action == "OutcomeView.Shown"));

        views[0].MessageText = "changed";
        await Assert.ThrowsAsync<InvalidOperationException>(() => j.Db.SaveChangesAsync());
    }

    // ---- The smaller offer ----

    private static async Task<(JourneyHarness J, LoanApplication App, LowerAmountOffer Offer)> OfferedAsync()
    {
        // Income of R6 000, R2 000 deductions and R3 400 of expenses leaves about R600 a month: not enough for R2 000, enough for less.
        var j = await JourneyHarness.CreateAsync(documentedIncome: 6_000m);
        var app = await j.SubmitAsync(gross: 6_000m, expenses: 3_400m, obligations: 0m);
        Assert.Equal(ApplicationStatus.Declined, app.Status);
        Assert.Equal("AFFORDABILITY_FAIL", app.DecisionReasonCode);
        var offer = await j.Db.LowerAmountOffers.SingleAsync();
        return (j, app, offer);
    }

    [Fact]
    public async Task When_the_full_amount_is_not_affordable_a_smaller_amount_is_offered_with_its_full_cost()
    {
        var (j, app, offer) = await OfferedAsync();

        Assert.True(offer.OfferedAmount is >= 500m and < 2000m);
        Assert.Equal(0m, offer.OfferedAmount % 10m);
        Assert.Equal(2000m, offer.OriginalAmount);
        Assert.Equal(OfferStatus.Offered, offer.Status);
        Assert.True(offer.TotalRepayable > offer.OfferedAmount);
        Assert.True(offer.MaxAffordableInstalment > 0m);

        // The same pricing as a quotation for that amount.
        var rules = await j.H.Origination.LoadPricingRulesAsync(TestDb.Today, default);
        var priced = PricingEngine.Compute(new PricingRequest(offer.OfferedAmount, 3, true, 5m, 60m, TestDb.Today), rules);
        Assert.Equal(priced.TotalRepayable, offer.TotalRepayable);
        Assert.Equal(priced.TotalCostOfCredit, offer.TotalCostOfCredit);
        Assert.Equal(priced.FirstInstalment, offer.FirstInstalment);

        var status = await j.StatusAsync(app.Id);
        Assert.Equal(ApplicationState.OfferedLowerAmount, status.State);
        Assert.Equal(offer.OfferedAmount, status.Offer!.OfferedAmount);
        Assert.Equal(offer.TotalCostOfCredit, status.Offer.TotalCostOfCredit);
    }

    [Fact]
    public async Task The_offered_amount_is_the_largest_that_passes_and_the_next_step_up_does_not()
    {
        var (j, app, offer) = await OfferedAsync();
        var input = EvidenceJson.Read<System.Text.Json.JsonElement>((await j.Db.AffordabilityAssessments.OrderBy(a => a.Id).FirstAsync()).InputJson)
            .GetProperty("affordabilityInput").Deserialize<AffordabilityInput>(EvidenceJson.Options)!;
        var rules = await j.H.Origination.LoadPricingRulesAsync(TestDb.Today, default);
        var bands = MinimumExpenses.Parse((await j.Parameters.GetAsync(ParameterKeys.MinimumExpensesTable, TestDb.Today, default))!.Value!);

        AffordabilityResult Result(decimal principal)
        {
            var pricing = PricingEngine.Compute(new PricingRequest(principal, 3, true, 5m, 60m, TestDb.Today), rules);
            return AffordabilityEngine.Assess(input with { ProposedInstalment = pricing.Schedule.Max(l => l.Total) }, bands).Result;
        }

        Assert.Equal(AffordabilityResult.Pass, Result(offer.OfferedAmount));
        Assert.NotEqual(AffordabilityResult.Pass, Result(offer.OfferedAmount + LowerOfferCalculator.Step));
        Assert.NotEqual(AffordabilityResult.Pass, Result(app.RequestedAmount));
    }

    [Fact]
    public async Task Accepting_the_offer_puts_the_new_amount_on_the_application_and_issues_a_new_quotation()
    {
        var (j, app, offer) = await OfferedAsync();

        var accepted = await j.Journey.RespondToOfferAsync(j.Customer.Id, app.Id, true, default);

        Assert.True(accepted.Ok, accepted.Error);
        Assert.Equal(ApplicationStatus.Approved, app.Status);
        Assert.Equal(offer.OfferedAmount, app.RequestedAmount);
        var quote = await j.Db.Quotations.SingleAsync(q => q.Status == QuotationStatus.Open);
        Assert.Equal(offer.OfferedAmount, quote.Principal);
        Assert.Equal(offer.TotalRepayable, quote.TotalRepayable);
        Assert.Equal(OfferStatus.Accepted, (await j.Db.LowerAmountOffers.SingleAsync()).Status);
        Assert.True(await j.Db.DecisionRecords.AnyAsync(d => d.LoanApplicationId == app.Id && d.Outcome == DecisionOutcome.Approved));
        Assert.Equal(ApplicationState.Approved, (await j.StatusAsync(app.Id)).State);
    }

    [Fact]
    public async Task Declining_the_offer_leaves_the_application_declined()
    {
        var (j, app, _) = await OfferedAsync();

        var declined = await j.Journey.RespondToOfferAsync(j.Customer.Id, app.Id, false, default);

        Assert.True(declined.Ok);
        Assert.Equal(ApplicationStatus.Declined, app.Status);
        Assert.Equal(2000m, app.RequestedAmount);
        Assert.Empty(j.Db.Quotations);
        Assert.Equal(ApplicationState.Declined, (await j.StatusAsync(app.Id)).State);
        Assert.False((await j.Journey.RespondToOfferAsync(j.Customer.Id, app.Id, true, default)).Ok);
    }

    [Fact]
    public async Task An_offer_that_has_expired_cannot_be_accepted()
    {
        var (j, app, offer) = await OfferedAsync();
        offer.ExpiresOn = TestDb.Today.AddDays(-1);
        await j.Db.SaveChangesAsync();

        Assert.False((await j.Journey.RespondToOfferAsync(j.Customer.Id, app.Id, true, default)).Ok);
        Assert.Equal(ApplicationState.Declined, (await j.StatusAsync(app.Id)).State);
    }

    [Fact]
    public async Task No_offer_is_made_when_the_decline_is_for_another_reason()
    {
        var j = await JourneyHarness.CreateAsync();

        await j.SubmitAsync(debtReview: true);

        Assert.Empty(j.Db.LowerAmountOffers);
    }
}
