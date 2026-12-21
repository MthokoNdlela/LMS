using LoanManagement.Api.Controllers;
using LoanManagement.Api.Data;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services;
using LoanManagement.Api.Services.Nca;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace LoanManagement.Tests;

public class FixedChannel(ApplicationChannel channel) : IChannelContext
{
    public ApplicationChannel Channel { get; } = channel;
}

public class ChannelPolicyTests
{
    [Fact]
    public void Ussd_cannot_show_forms_sign_or_upload_and_must_use_a_link()
    {
        var c = ChannelPolicy.For(ApplicationChannel.Ussd);
        Assert.False(c.FullForms);
        Assert.False(c.AdvancedSignature);
        Assert.False(c.DocumentUpload);
        Assert.True(c.DocumentByLink);
        Assert.Equal(182, c.MaxMessageLength);
    }

    [Fact]
    public void WhatsApp_cannot_carry_an_advanced_signature_but_can_receive_a_photo_and_a_link()
    {
        var c = ChannelPolicy.For(ApplicationChannel.WhatsApp);
        Assert.False(c.AdvancedSignature);
        Assert.False(c.FullForms);
        Assert.True(c.DocumentUpload);
        Assert.True(c.DocumentByLink);
    }

    [Theory]
    [InlineData(ApplicationChannel.Website)]
    [InlineData(ApplicationChannel.Mobile)]
    public void The_website_and_the_app_can_do_everything_a_consumer_needs(ApplicationChannel channel)
    {
        var c = ChannelPolicy.For(channel);
        Assert.True(c.FullForms && c.AdvancedSignature && c.DocumentUpload && c.Declarations && c.ReceiveNotices && c.StepUp);
        Assert.False(c.InPersonSignature);
    }

    [Fact]
    public void Only_staff_channels_can_record_an_in_person_signature()
    {
        foreach (var c in ChannelPolicy.All)
            Assert.Equal(ChannelPolicy.IsStaffChannel(c.Channel), c.InPersonSignature);
    }

    [Fact]
    public void Every_channel_in_the_enum_has_a_capability_row()
    {
        foreach (var channel in Enum.GetValues<ApplicationChannel>())
            Assert.Single(ChannelPolicy.All, c => c.Channel == channel);
    }

    [Fact]
    public void The_new_channels_are_stored_as_text()
    {
        using var db = TestDb.Create();
        var entity = db.Model.FindEntityType(typeof(LoanApplication))!.FindProperty(nameof(LoanApplication.Channel))!;
        Assert.Equal(typeof(string), entity.GetProviderClrType());
    }

    [Theory]
    [InlineData("Ussd", ApplicationChannel.Ussd)]
    [InlineData(" whatsapp ", ApplicationChannel.WhatsApp)]
    [InlineData("MOBILE", ApplicationChannel.Mobile)]
    [InlineData("Website", ApplicationChannel.Website)]
    public void A_channel_header_is_matched_to_the_enum(string text, ApplicationChannel expected) =>
        Assert.Equal(expected, ChannelPolicy.Parse(text));

    [Theory]
    [InlineData("")]
    [InlineData("Carrier-pigeon")]
    [InlineData("5")]
    [InlineData("99")]
    public void An_unknown_channel_is_not_accepted(string? text) => Assert.Null(ChannelPolicy.Parse(text));

    [Fact]
    public void Signing_on_a_channel_that_cannot_carry_the_signature_gets_a_clear_message()
    {
        var message = ChannelPolicy.CheckSigning(ApplicationChannel.Ussd, SignatureMethod.AdvancedElectronic);
        Assert.Contains("USSD cannot carry an advanced electronic signature", message);
        Assert.Contains("website", message);
        Assert.Null(ChannelPolicy.CheckSigning(ApplicationChannel.Website, SignatureMethod.AdvancedElectronic));
        Assert.Null(ChannelPolicy.CheckSigning(ApplicationChannel.Staff, SignatureMethod.InPersonSimple));
    }
}

public class ChannelRequestTests
{
    private static DefaultHttpContext Request(string? header, bool signedIn = false, string role = Roles.Applicant)
    {
        var context = new DefaultHttpContext { RequestServices = Mvc.Services };
        context.Response.Body = new MemoryStream();
        if (header is not null) context.Request.Headers[ChannelContext.Header] = header;
        if (signedIn)
            context.User = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity(
                [new System.Security.Claims.Claim("role", role)], "test", "unique_name", "role"));
        return context;
    }

    private static async Task<(int Status, bool Reached)> RunAsync(DefaultHttpContext context)
    {
        var reached = false;
        await new ChannelMiddleware(_ => { reached = true; return Task.CompletedTask; }).InvokeAsync(context);
        return (context.Response.StatusCode, reached);
    }

    [Fact]
    public async Task A_request_without_a_header_goes_through()
    {
        Assert.True((await RunAsync(Request(null))).Reached);
    }

    [Fact]
    public async Task A_known_consumer_channel_goes_through()
    {
        Assert.True((await RunAsync(Request("Ussd", true))).Reached);
    }

    [Fact]
    public async Task A_header_that_is_not_a_channel_is_refused_with_400()
    {
        var (status, reached) = await RunAsync(Request("Fax"));
        Assert.Equal(400, status);
        Assert.False(reached);
    }

    [Theory]
    [InlineData("Staff")]
    [InlineData("Telephone")]
    public async Task A_consumer_or_a_visitor_cannot_claim_a_staff_channel(string header)
    {
        Assert.Equal(403, (await RunAsync(Request(header, true))).Status);
        Assert.Equal(403, (await RunAsync(Request(header))).Status);
    }

    [Fact]
    public async Task Staff_can_use_a_staff_channel()
    {
        Assert.True((await RunAsync(Request("Telephone", true, Roles.CreditOfficer))).Reached);
    }

    [Theory]
    [InlineData(null, false, ApplicationChannel.Website)]
    [InlineData("Mobile", true, ApplicationChannel.Mobile)]
    [InlineData("WhatsApp", true, ApplicationChannel.WhatsApp)]
    public void The_channel_comes_from_the_header_and_defaults_to_the_website_for_consumers(string? header, bool signedIn, ApplicationChannel expected)
    {
        var context = Request(header, signedIn);
        Assert.Equal(expected, new ChannelContext(new HttpContextAccessor { HttpContext = context }).Channel);
    }

    [Fact]
    public void Signed_in_staff_default_to_the_staff_channel()
    {
        var context = Request(null, true, Roles.CreditOfficer);
        Assert.Equal(ApplicationChannel.Staff, new ChannelContext(new HttpContextAccessor { HttpContext = context }).Channel);
    }

    [Fact]
    public void The_public_channel_matrix_lists_every_channel()
    {
        var result = new PublicController(null!).Channels() as Microsoft.AspNetCore.Mvc.OkObjectResult;
        Assert.NotNull(result);
        var json = System.Text.Json.JsonSerializer.Serialize(result!.Value);
        foreach (var name in Enum.GetNames<ApplicationChannel>()) Assert.Contains($"\"Channel\":{(int)Enum.Parse<ApplicationChannel>(name)}", json);
        Assert.Contains("X-Channel", json);
    }
}

public class ChannelEnforcementTests
{
    [Fact]
    public async Task An_advanced_signature_is_refused_by_the_service_on_USSD_and_nothing_is_used_up()
    {
        var j = await JourneyHarness.CreateAsync();
        var app = await j.SubmitAsync();
        var agreement = await WebFlow.ReadyToSignAsync(j, app);
        var token = await j.C.StepUpTokenAsync(j.User);

        var result = await j.H.Contracting.SignAsync(agreement,
            new SignRequest("AdvancedElectronic", null, "ussd", "1.2.3.4", false, "Sipho Dlamini", UserId: j.User.Id, StepUpToken: token, Channel: ApplicationChannel.Ussd), default);

        Assert.Equal(422, result.Status);
        Assert.Contains("USSD cannot carry an advanced electronic signature", result.Error);
        Assert.Equal(AgreementStatus.AwaitingSignature, agreement.Status);
        Assert.Empty(j.Db.Loans.Where(l => l.CustomerId == j.Customer.Id));

        // The code was not used up, so the same person can still sign on the website.
        var onWeb = await j.H.Contracting.SignAsync(agreement,
            new SignRequest("AdvancedElectronic", null, "browser", "1.2.3.4", false, "Sipho Dlamini", UserId: j.User.Id, StepUpToken: token, Channel: ApplicationChannel.Website), default);
        Assert.True(onWeb.Ok, onWeb.Error);
    }

    [Fact]
    public async Task WhatsApp_cannot_carry_the_signature_either()
    {
        var j = await JourneyHarness.CreateAsync();
        var agreement = await WebFlow.ReadyToSignAsync(j, await j.SubmitAsync());

        var result = await j.H.Contracting.SignAsync(agreement,
            new SignRequest("AdvancedElectronic", null, "wa", "1.2.3.4", false, "Sipho Dlamini", UserId: j.User.Id, StepUpToken: "x", Channel: ApplicationChannel.WhatsApp), default);

        Assert.Equal(422, result.Status);
        Assert.Contains("WhatsApp", result.Error);
    }

    [Fact]
    public async Task An_upload_on_USSD_is_refused_by_the_service_and_recorded()
    {
        var j = await JourneyHarness.CreateAsync();
        var app = await j.FillAsync(upload: false);
        var service = new DocumentUploadService(j.Db, new MockMalwareScanner(), new LendingGate(j.Db, j.Parameters), j.Who, new FixedChannel(ApplicationChannel.Ussd));

        var result = await service.UploadAsync(j.Customer.Id, app.Id, DocumentType.Payslip, "payslip.pdf", "application/pdf", JourneyHarness.Pdf, default);

        Assert.Equal(422, result.Status);
        Assert.Contains("cannot be uploaded on USSD", result.Error);
        Assert.Contains(j.Db.DocumentUploadAttempts, a => a.Outcome == UploadOutcome.NotAllowed);
        Assert.DoesNotContain(j.Db.CustomerDocuments, d => d.LoanApplicationId == app.Id && d.HasContent);
    }

    [Fact]
    public async Task An_upload_on_the_mobile_app_is_accepted()
    {
        var j = await JourneyHarness.CreateAsync();
        var app = await j.FillAsync(upload: false);
        var service = new DocumentUploadService(j.Db, new MockMalwareScanner(), new LendingGate(j.Db, j.Parameters), j.Who, new FixedChannel(ApplicationChannel.Mobile));

        Assert.True((await service.UploadAsync(j.Customer.Id, app.Id, DocumentType.Payslip, "payslip.pdf", "application/pdf", JourneyHarness.Pdf, default)).Ok);
    }

    [Theory]
    [InlineData(ApplicationChannel.Mobile)]
    [InlineData(ApplicationChannel.Ussd)]
    [InlineData(ApplicationChannel.WhatsApp)]
    public async Task An_application_records_the_channel_it_came_through_and_keeps_the_website_rules(ApplicationChannel channel)
    {
        var j = await JourneyHarness.CreateAsync();
        var ctx = new JourneyContext("10.0.0.7", "TestBrowser/1.0", channel);

        var start = await j.Journey.StartAsync(j.Customer.Id, 2000m, 3, null, ctx, default);

        Assert.True(start.Ok, start.Error);
        Assert.Equal(channel, start.Value!.Channel);
        Assert.Equal(channel, (await j.Journey.CurrentDraftAsync(j.Customer.Id, default))!.Channel);
        Assert.Contains(j.Db.AuditLogs, a => a.Action == "LoanApplication.DraftCreated" && a.Details!.Contains(channel.ToString()));
        Assert.True(ChannelPolicy.IsSelfService(channel));
    }

    [Fact]
    public async Task A_consumer_journey_cannot_be_started_on_a_staff_channel()
    {
        var j = await JourneyHarness.CreateAsync();

        var start = await j.Journey.StartAsync(j.Customer.Id, 2000m, 3, null, new JourneyContext("10.0.0.7", "B", ApplicationChannel.Staff), default);

        Assert.Equal(ApplicationChannel.Website, start.Value!.Channel);
    }

    [Fact]
    public async Task The_outcome_view_and_the_marketing_step_record_the_channel()
    {
        var j = await JourneyHarness.CreateAsync();
        var app = await j.SubmitAsync();
        await j.Journey.RecordOutcomeViewAsync(j.Customer.Id, app.Id, default);

        Assert.Equal("Website", (await j.Db.OutcomeViews.FirstAsync()).Channel);
        Assert.All(j.Db.JourneyStepRecords, s => Assert.Equal("Website", s.Channel));
    }
}
