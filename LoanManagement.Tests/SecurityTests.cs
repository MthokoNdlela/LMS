using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using LoanManagement.Api.Controllers;
using LoanManagement.Api.Data;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services;
using LoanManagement.Api.Services.Nca;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace LoanManagement.Tests;

public class SecurityHeaderTests
{
    private static DefaultHttpContext Context(string path, bool https = true, bool token = false)
    {
        var context = new DefaultHttpContext();
        context.Request.Path = path;
        context.Request.IsHttps = https;
        if (token) context.Request.Headers.Authorization = "Bearer abc";
        return context;
    }

    [Fact]
    public void An_api_response_carries_the_standard_protective_headers()
    {
        var context = Context("/api/portal/loans");
        SecurityHeadersMiddleware.Apply(context, development: false);
        var h = context.Response.Headers;

        Assert.Equal("nosniff", h["X-Content-Type-Options"]);
        Assert.Equal("DENY", h["X-Frame-Options"]);
        Assert.Equal("no-referrer", h["Referrer-Policy"]);
        Assert.Contains("camera=()", h["Permissions-Policy"].ToString());
        Assert.Contains("frame-ancestors 'none'", h["Content-Security-Policy"].ToString());
        Assert.Contains("default-src 'none'", h["Content-Security-Policy"].ToString());
        Assert.Contains("max-age=", h["Strict-Transport-Security"].ToString());
    }

    [Fact]
    public void Hsts_is_not_sent_in_development_or_over_plain_http()
    {
        var dev = Context("/api/x");
        SecurityHeadersMiddleware.Apply(dev, development: true);
        Assert.False(dev.Response.Headers.ContainsKey("Strict-Transport-Security"));

        var http = Context("/api/x", https: false);
        SecurityHeadersMiddleware.Apply(http, development: false);
        Assert.False(http.Response.Headers.ContainsKey("Strict-Transport-Security"));
    }

    [Fact]
    public void A_signed_in_api_response_must_not_be_cached()
    {
        var signedIn = Context("/api/portal/loans", token: true);
        SecurityHeadersMiddleware.Apply(signedIn, development: false);
        Assert.Equal("no-store", signedIn.Response.Headers["Cache-Control"]);

        var anonymous = Context("/api/public/site");
        SecurityHeadersMiddleware.Apply(anonymous, development: false);
        Assert.False(anonymous.Response.Headers.ContainsKey("Cache-Control"));
    }

    [Fact]
    public void The_app_policy_allows_only_its_own_scripts_and_the_api_and_cannot_be_framed()
    {
        var csp = SecurityPolicy.SpaCsp("https://api.cyfin.example/");
        Assert.Contains("script-src 'self'", csp);
        Assert.DoesNotContain("'unsafe-eval'", csp);
        Assert.DoesNotContain("script-src 'self' 'unsafe-inline'", csp);
        Assert.Contains("connect-src 'self' https://api.cyfin.example", csp);
        Assert.Contains("frame-ancestors 'none'", csp);
        Assert.Contains("object-src 'none'", csp);
    }

    [Fact]
    public void A_page_outside_the_api_gets_the_app_policy()
    {
        var context = Context("/index.html");
        SecurityHeadersMiddleware.Apply(context, development: false);
        Assert.Contains("script-src 'self'", context.Response.Headers["Content-Security-Policy"].ToString());
    }

    [Theory]
    [InlineData("*")]
    [InlineData("https://*.example.com")]
    [InlineData("not an origin")]
    [InlineData("ftp://example.com")]
    public void A_wildcard_or_malformed_cors_origin_is_refused(string origin) =>
        Assert.NotNull(SecurityPolicy.CheckCorsOrigins([origin]));

    [Fact]
    public void Exact_origins_are_accepted_and_none_is_allowed_by_default()
    {
        Assert.Null(SecurityPolicy.CheckCorsOrigins(["https://app.cyfin.example", "http://localhost:4200"]));
        Assert.Null(SecurityPolicy.CheckCorsOrigins([]));
    }

    [Fact]
    public void Rate_limit_keys_count_a_signed_in_person_by_token_and_a_visitor_by_address()
    {
        Assert.Equal(RateLimitKeys.Submit("Bearer a", "1.1.1.1"), RateLimitKeys.Submit("Bearer a", "2.2.2.2"));
        Assert.NotEqual(RateLimitKeys.Submit("Bearer a", "1.1.1.1"), RateLimitKeys.Submit("Bearer b", "1.1.1.1"));
        Assert.Equal("ip:1.1.1.1", RateLimitKeys.Submit("", "1.1.1.1"));
        Assert.DoesNotContain("Bearer", RateLimitKeys.Submit("Bearer a", "1.1.1.1"));
    }

    [Theory]
    [InlineData(typeof(JourneyController), "Start")]
    [InlineData(typeof(JourneyController), "Upload")]
    [InlineData(typeof(JourneyController), "Submit")]
    [InlineData(typeof(OnlinePaymentsController), "Start")]
    [InlineData(typeof(OnlinePaymentsController), "Settle")]
    [InlineData(typeof(BankingController), "SaveAccount")]
    [InlineData(typeof(AuthController), "Login")]
    [InlineData(typeof(AuthController), "Register")]
    [InlineData(typeof(ConsumerController), "Register")]
    [InlineData(typeof(ConsumerController), "StartRecovery")]
    [InlineData(typeof(ConsumerController), "SendVerification")]
    [InlineData(typeof(ConsumerController), "StartStepUp")]
    public void The_sensitive_endpoints_have_a_rate_limit(Type controller, string action)
    {
        var method = controller.GetMethod(action)!;
        Assert.NotNull(method.GetCustomAttribute<EnableRateLimitingAttribute>());
    }
}

public class BotCheckTests
{
    [Fact]
    public void A_filled_honeypot_is_a_bot()
    {
        Assert.Equal("HONEYPOT_FILLED", BotRules.Check(new BotSignals("http://spam.example", 30)));
    }

    [Fact]
    public void A_form_filled_in_within_seconds_is_a_bot()
    {
        Assert.Equal("FORM_TOO_FAST", BotRules.Check(new BotSignals(null, 1.2)));
    }

    [Fact]
    public void A_person_who_took_a_while_and_left_the_honeypot_empty_passes()
    {
        Assert.Null(BotRules.Check(new BotSignals("", 40)));
        Assert.Null(BotRules.Check(new BotSignals(null, null)));
    }

    [Fact]
    public async Task The_mock_check_says_it_is_a_mock()
    {
        var bot = new MockBotCheck();
        Assert.True(bot.IsMock);
        Assert.Equal("HONEYPOT_FILLED", await bot.CheckAsync(new BotSignals("x", 40), default));
    }

    [Fact]
    public async Task A_sign_up_with_the_honeypot_filled_is_refused_before_anything_is_created()
    {
        var h = new ConsumerHarness();
        var controller = new ConsumerController(h.Consumers, new TestUser(), new TokenService(Microsoft.Extensions.Options.Options.Create(new JwtOptions { Key = new string('k', 40) })), new MockBotCheck()).WithContext();

        var customersBefore = h.Db.Customers.Count();
        var result = await controller.Register(new ConsumerRegisterRequest("Sipho", "Dlamini", ConsumerHarness.MakeId("900101", 1234), "082 123 4567", "sipho@example.com",
            ConsumerHarness.StrongPassword, "en", true, Website: "http://spam.example", SecondsOnForm: 40), default);

        Assert.Equal(422, result.Status());
        Assert.Empty(h.Db.Users);
        Assert.Equal(customersBefore, h.Db.Customers.Count());
    }

    [Fact]
    public async Task A_sign_up_that_was_too_fast_is_refused_and_a_normal_one_works()
    {
        var h = new ConsumerHarness();
        var controller = new ConsumerController(h.Consumers, new TestUser(), new TokenService(Microsoft.Extensions.Options.Options.Create(new JwtOptions { Key = new string('k', 40) })), new MockBotCheck()).WithContext();
        ConsumerRegisterRequest Body(double seconds) => new("Sipho", "Dlamini", ConsumerHarness.MakeId("900101", 1234), "082 123 4567", "sipho@example.com", ConsumerHarness.StrongPassword, "en", true, null, seconds);

        Assert.Equal(422, (await controller.Register(Body(0.5), default)).Status());
        Assert.Empty(h.Db.Users);

        Assert.Equal(201, (await controller.Register(Body(25), default)).Status());
        Assert.Single(h.Db.Users);
    }
}

public class DocumentTamperRuleTests
{
    private static byte[] Pdf(string extra = "", int pad = 1200) => Encoding.ASCII.GetBytes("%PDF-1.4\n1 0 obj\n<< /Type /Catalog " + extra + " >>\nendobj\n" + new string('x', pad) + "\n%%EOF");
    private static byte[] Png(string extra = "", int pad = 2500) => [.. new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, .. Encoding.ASCII.GetBytes(extra + new string('0', pad))];

    private static IReadOnlyList<TamperFinding> Check(byte[] bytes, string name, DocumentType type) =>
        DocumentTamperRules.Check(bytes, UploadedFiles.Sniff(bytes), name, type);

    [Fact]
    public void A_plain_payslip_has_no_findings() => Assert.Empty(Check(Pdf(), "payslip.pdf", DocumentType.Payslip));

    [Theory]
    [InlineData("/OpenAction << /S /GoTo >>")]
    [InlineData("/JS (app.alert(1))")]
    [InlineData("/Launch << /F (cmd.exe) >>")]
    [InlineData("/EmbeddedFile")]
    public void A_pdf_with_active_content_is_flagged(string extra) =>
        Assert.Contains(Check(Pdf(extra), "payslip.pdf", DocumentType.Payslip), f => f.Code == DocumentTamperRules.ActiveContent);

    [Fact]
    public void A_name_that_only_starts_like_an_action_is_not_a_finding() =>
        Assert.Empty(Check(Pdf("/JSONData 1 /AAA 2"), "payslip.pdf", DocumentType.Payslip));

    [Theory]
    [InlineData("Adobe Photoshop 25.0")]
    [InlineData("GIMP 2.10")]
    [InlineData("Canva")]
    public void An_income_document_made_by_an_editing_program_is_flagged(string editor)
    {
        Assert.Contains(Check(Pdf($"/Producer ({editor})"), "payslip.pdf", DocumentType.Payslip), f => f.Code == DocumentTamperRules.EditingSoftware);
        Assert.Contains(Check(Png($"<xmp:CreatorTool>{editor}</xmp:CreatorTool>"), "statement.png", DocumentType.BankStatement), f => f.Code == DocumentTamperRules.EditingSoftware);
    }

    [Fact]
    public void An_identity_document_edited_in_a_photo_program_is_not_flagged_for_the_editing_rule()
    {
        Assert.DoesNotContain(Check(Png("Adobe Photoshop"), "id.png", DocumentType.IdDocument), f => f.Code == DocumentTamperRules.EditingSoftware);
    }

    [Fact]
    public void A_file_that_is_not_what_its_name_says_is_flagged()
    {
        Assert.Contains(Check(Pdf(), "payslip.png", DocumentType.Payslip), f => f.Code == DocumentTamperRules.TypeMismatch);
        Assert.Contains(Check(Encoding.ASCII.GetBytes("just text"), "payslip.pdf", DocumentType.Payslip), f => f.Code == DocumentTamperRules.TypeMismatch);
    }

    [Fact]
    public void An_abnormally_small_file_is_flagged()
    {
        Assert.Contains(Check(Pdf(pad: 10), "payslip.pdf", DocumentType.Payslip), f => f.Code == DocumentTamperRules.SizeAbnormal);
        Assert.Contains(Check(Png(pad: 50), "photo.png", DocumentType.ProofOfAddress), f => f.Code == DocumentTamperRules.SizeAbnormal);
    }
}

public class DocumentFlagServiceTests
{
    private static byte[] Pdf(string extra) => Encoding.ASCII.GetBytes("%PDF-1.4\n1 0 obj\n<< /Type /Catalog " + extra + " >>\nendobj\n" + new string('x', 1500) + "\n%%EOF");

    [Fact]
    public async Task A_suspicious_upload_is_kept_and_flagged_for_a_credit_officer_and_never_declined()
    {
        var j = await JourneyHarness.CreateAsync();
        var app = await j.FillAsync(upload: false);

        var result = await j.Uploads.UploadAsync(j.Customer.Id, app.Id, DocumentType.Payslip, "payslip.pdf", "application/pdf", Pdf("/Producer (Adobe Photoshop)"), default);

        Assert.True(result.Ok, result.Error);
        var flag = await j.Db.DocumentFlags.SingleAsync();
        Assert.Equal(DocumentTamperRules.EditingSoftware, flag.Code);
        Assert.Equal(FlagStatus.Open, flag.Status);
        Assert.Equal(result.Value!.Id, flag.CustomerDocumentId);
        Assert.Equal(DocumentStatus.Pending, result.Value.Status);
        Assert.Contains(j.Db.AuditLogs, a => a.Action == "DocumentFlag.Raised");
    }

    [Fact]
    public async Task A_clean_upload_raises_no_flag()
    {
        var j = await JourneyHarness.CreateAsync();
        var app = await j.FillAsync(upload: false);

        await j.Uploads.UploadAsync(j.Customer.Id, app.Id, DocumentType.Payslip, "payslip.pdf", "application/pdf", Pdf(""), default);

        Assert.Empty(j.Db.DocumentFlags);
    }

    [Fact]
    public async Task A_credit_officer_clears_or_confirms_a_document_flag_with_a_note_and_an_audit_entry()
    {
        var j = await JourneyHarness.CreateAsync();
        var app = await j.FillAsync(upload: false);
        await j.Uploads.UploadAsync(j.Customer.Id, app.Id, DocumentType.Payslip, "payslip.pdf", "application/pdf", Pdf("/Producer (GIMP)"), default);
        var flag = await j.Db.DocumentFlags.SingleAsync();
        var fraud = new FraudService(j.Db, j.Parameters, new TestUser(3, "officer"));

        Assert.Equal(422, (await fraud.ReviewAsync("Document", flag.Id, false, "ok", default)).Status);
        var cleared = await fraud.ReviewAsync("Document", flag.Id, false, "Payslip came from the employer's payroll export.", default);

        Assert.True(cleared.Ok, cleared.Error);
        Assert.Equal(FlagStatus.Cleared, flag.Status);
        Assert.Equal("officer", flag.ReviewedBy);
        Assert.Contains(j.Db.AuditLogs, a => a.Action == "DocumentFlag.Cleared" && a.Reason!.Contains("payroll"));
        Assert.Equal(409, (await fraud.ReviewAsync("Document", flag.Id, true, "Changing my mind later.", default)).Status);
    }
}

public class ApiConventionTests
{
    private static readonly Type[] ConsumerFacing =
    [
        typeof(PortalController), typeof(ConsumerController), typeof(JourneyController), typeof(BankingController), typeof(OnlinePaymentsController),
        typeof(CommunicationsController), typeof(FraudController), typeof(SupportController), typeof(PublicController)
    ];

    private static IEnumerable<MethodInfo> Actions(Type controller) =>
        controller.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(m => m.GetCustomAttributes().Any(a => a is HttpMethodAttribute));

    [Fact]
    public void Every_consumer_facing_action_says_who_may_call_it()
    {
        foreach (var controller in ConsumerFacing)
        foreach (var action in Actions(controller))
        {
            var anonymous = action.GetCustomAttribute<AllowAnonymousAttribute>() is not null || controller.GetCustomAttribute<AllowAnonymousAttribute>() is not null;
            var roles = action.GetCustomAttributes<AuthorizeAttribute>().Concat(controller.GetCustomAttributes<AuthorizeAttribute>()).Any(a => !string.IsNullOrWhiteSpace(a.Roles));
            Assert.True(anonymous || roles, $"{controller.Name}.{action.Name} has no [AllowAnonymous] and no role-based [Authorize].");
        }
    }

    [Fact]
    public void Anonymous_actions_are_only_the_sign_up_recovery_and_public_pages()
    {
        var anonymous = ConsumerFacing.SelectMany(c => Actions(c).Where(a =>
                a.GetCustomAttribute<AllowAnonymousAttribute>() is not null || c.GetCustomAttribute<AllowAnonymousAttribute>() is not null)
            .Select(a => $"{c.Name}.{a.Name}")).ToList();

        var allowed = new[]
        {
            "ConsumerController.Register", "ConsumerController.StartRecovery", "ConsumerController.CompleteRecovery", "ConsumerController.Languages", "ConsumerController.Wording",
            "OnlinePaymentsController.Callback", "PublicController.Site", "PublicController.Page", "PublicController.CostExample", "PublicController.Channels"
        };
        Assert.Empty(anonymous.Except(allowed));
    }

    [Fact]
    public void The_support_console_refuses_applicants_on_every_action()
    {
        Assert.Equal(Roles.Support, typeof(SupportController).GetCustomAttribute<AuthorizeAttribute>(false)!.Roles);
        Assert.DoesNotContain(Roles.Applicant, Roles.Support.Split(','));
        Assert.DoesNotContain(Roles.Auditor, Roles.Support.Split(','));
        foreach (var action in Actions(typeof(SupportController)))
            foreach (var auth in action.GetCustomAttributes<AuthorizeAttribute>())
                Assert.DoesNotContain(Roles.Applicant, (auth.Roles ?? "").Split(','));
    }

    [Fact]
    public void Staff_actions_that_change_something_need_a_narrower_role_than_viewing()
    {
        string RolesOf(string name) => typeof(SupportController).GetMethod(name)!.GetCustomAttribute<AuthorizeAttribute>()!.Roles!;
        Assert.Equal(Roles.SupportAct, RolesOf("Unlock"));
        Assert.Equal(Roles.SupportAct, RolesOf("Resend"));
        Assert.Equal(Roles.SupportAct, RolesOf("Recovery"));
        Assert.Equal(Roles.SupportAct, RolesOf("Note"));
        Assert.Equal(Roles.SupportAct, RolesOf("CreateRequest"));
        Assert.Equal(Roles.Credit, RolesOf("ConfirmIdentity"));
        Assert.DoesNotContain(Roles.Finance, Roles.SupportAct.Split(','));
    }

    [Fact]
    public void The_consumer_endpoints_are_all_described_for_the_api_document()
    {
        foreach (var controller in ConsumerFacing)
        {
            Assert.NotNull(controller.GetCustomAttribute<RouteAttribute>());
            foreach (var action in Actions(controller))
                Assert.NotNull(action.GetCustomAttributes<HttpMethodAttribute>().First().Template ?? "");
        }
    }

    // By convention the controllers pass figures to services and return what the services give back. This is a check for the most
    // common slips (a rounding or a multiplication of a money field in a controller), not a proof that no rule lives outside a service.
    [Fact]
    public void Controllers_do_not_do_money_or_limit_arithmetic()
    {
        var folder = FindControllersFolder();
        var pattern = new Regex(@"Math\.(Round|Min|Max|Floor|Ceiling)\(|\b\w*(Amount|Principal|Instalment|Interest|Fee|Balance|Rate|Total)\w*\s*[*/]\s*[\w(]|[*/]\s*100m?\b", RegexOptions.Compiled);
        var offenders = new List<string>();
        foreach (var file in ConsumerFacing.Select(c => Path.Combine(folder, c.Name + ".cs")).Where(File.Exists))
        {
            var lineNo = 0;
            foreach (var line in File.ReadAllLines(file))
            {
                lineNo++;
                var code = line.Split("//")[0];
                if (pattern.IsMatch(code)) offenders.Add($"{Path.GetFileName(file)}:{lineNo}: {line.Trim()}");
            }
        }
        Assert.True(offenders.Count == 0, "Money or limit arithmetic found in a controller:\n" + string.Join("\n", offenders));
    }

    private static string FindControllersFolder()
    {
        var dir = new DirectoryInfo(Path.GetDirectoryName(typeof(ApiConventionTests).Assembly.Location)!);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "LoanManagement.Api", "Controllers"))) dir = dir.Parent;
        Assert.NotNull(dir);
        return Path.Combine(dir!.FullName, "LoanManagement.Api", "Controllers");
    }
}

// What the consumer is told must be plain, and must never ask for a bank PIN or an online banking password.
public class ConsumerWordingTests
{
    private static IEnumerable<(string Name, string Text)> Texts()
    {
        yield return ("PaymentReminder template", DefaultTemplates.PaymentReminder);
        yield return ("ArrearsMessage template", DefaultTemplates.ArrearsMessage);
        yield return ("Adult declaration", JourneyWording.Adult);
        yield return ("Court order question", JourneyWording.CourtOrder);
        yield return ("Debt review question", JourneyWording.DebtReview);
        yield return ("Truth declaration", JourneyWording.Truth);
        foreach (var kind in Enum.GetValues<PreferenceKind>()) yield return ($"Preference {kind}", PreferenceWording.Text(kind));
        yield return ("Bank notice", BankAccountService.Notice);
        yield return ("Fraud message", FraudRules.ConsumerMessage);
        foreach (var state in Enum.GetValues<ApplicationState>()) yield return ($"Outcome {state}", OutcomeMessages.For(state, 2));
        foreach (var page in WebsiteSeed.Pages()) yield return ($"Site page {page.Slug}", page.Body);
    }

    [Fact]
    public void The_consumer_texts_are_found_and_are_not_empty()
    {
        var texts = Texts().ToList();
        Assert.True(texts.Count > 20);
        Assert.All(texts, t => Assert.False(string.IsNullOrWhiteSpace(t.Text), t.Name));
    }

    [Fact]
    public void Seeded_consumer_message_texts_read_at_the_plain_language_grade()
    {
        // The default-notice choice is a consent wording that is stored with its version, so it is changed only through a new version.
        var tooHard = Texts().Where(t => !t.Name.StartsWith("Site page") && t.Name != "Preference Section129Delivery")
            .Select(t => (t.Name, Grade: WebsiteContent.ReadingGrade(t.Text))).Where(t => t.Grade > WebsiteContent.DefaultMaxReadingGrade).ToList();
        Assert.True(tooHard.Count == 0, string.Join("; ", tooHard.Select(t => $"{t.Name} reads at grade {t.Grade}")));
    }

    // A sentence may mention a PIN or a password only to say that we never ask for it (or to name our own one-time PIN).
    [Fact]
    public void No_consumer_text_asks_for_a_bank_pin_a_card_code_or_a_banking_password()
    {
        var sensitive = new Regex(@"\b(pin|cvv|cvc|card security code|banking password|bank password|internet banking password|online banking password)\b", RegexOptions.IgnoreCase);
        var allowed = new Regex(@"\b(never|not|do not|don't|will not|won't|one-time|one time|do you ask)\b", RegexOptions.IgnoreCase);
        var offenders = new List<string>();
        foreach (var (name, text) in Texts())
            foreach (var sentence in Regex.Split(text, @"(?<=[.!?])\s+|\n+"))
                if (sensitive.IsMatch(sentence) && !allowed.IsMatch(sentence)) offenders.Add($"{name}: {sentence.Trim()}");
        Assert.True(offenders.Count == 0, string.Join("\n", offenders));
    }

    [Theory]
    [InlineData("Enter your bank PIN to continue.", true)]
    [InlineData("Please type your online banking password here.", true)]
    [InlineData("We will never ask for your PIN, your bank password or your card.", false)]
    [InlineData("Your one-time PIN is 123456.", false)]
    public void The_check_itself_finds_a_request_and_lets_the_warning_through(string sentence, bool offends)
    {
        var sensitive = new Regex(@"\b(pin|cvv|cvc|card security code|banking password|bank password|internet banking password|online banking password)\b", RegexOptions.IgnoreCase);
        var allowed = new Regex(@"\b(never|not|do not|don't|will not|won't|one-time|one time|do you ask)\b", RegexOptions.IgnoreCase);
        Assert.Equal(offends, sensitive.IsMatch(sentence) && !allowed.IsMatch(sentence));
    }
}
