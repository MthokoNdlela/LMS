using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using LoanManagement.Api.Data;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services;
using LoanManagement.Api.Services.Nca;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

// Request size limits (requirement 10.13): no body over 10 MB, uploads over the document limit are refused, and no server banner.
builder.WebHost.ConfigureKestrel(o =>
{
    o.AddServerHeader = false;
    o.Limits.MaxRequestBodySize = 10 * 1024 * 1024;
});
builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(o =>
{
    o.MultipartBodyLengthLimit = UploadedFiles.MaxBytes + 500_000;
    o.ValueCountLimit = 200;
});

// Messages and audit details format numbers; keep them stable regardless of the server's regional settings.
CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.InvariantCulture;

var jwt = builder.Configuration.GetSection(JwtOptions.Section).Get<JwtOptions>() ?? new JwtOptions();
if (jwt.Key.Length < 32)
    throw new InvalidOperationException("Jwt:Key must be configured and at least 32 characters long.");

builder.Services.Configure<JwtOptions>(builder.Configuration.GetSection(JwtOptions.Section));
builder.Services.AddScoped<TokenService>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, CurrentUser>();
builder.Services.AddScoped<IAccess, Access>();
builder.Services.AddScoped<IRegulatoryParameters, RegulatoryParameters>();
builder.Services.AddScoped<ILendingGate, LendingGate>();
builder.Services.AddScoped<IBusinessDays, BusinessDays>();
builder.Services.AddScoped<IOrigination, Origination>();
builder.Services.AddScoped<IContracting, Contracting>();
builder.Services.AddScoped<INumbers, SqlNumbers>();
builder.Services.AddScoped<ITemplates, Templates>();
builder.Services.AddScoped<IDelivery, Delivery>();
builder.Services.AddScoped<LedgerService>();
builder.Services.AddScoped<IPaymentService, PaymentService>();
builder.Services.AddScoped<ISequences, SqlSequences>();
builder.Services.AddScoped<RightsService>();
builder.Services.AddScoped<StatementService>();
builder.Services.AddScoped<DisputeService>();
builder.Services.AddScoped<DebitOrderService>();
builder.Services.AddScoped<ChangeService>();
builder.Services.AddScoped<CollectionsService>();
builder.Services.AddScoped<MarketingService>();
builder.Services.AddScoped<RecordsService>();
builder.Services.AddScoped<BureauService>();
builder.Services.AddScoped<ComplaintService>();
builder.Services.AddScoped<ComplianceMonitor>();
builder.Services.AddScoped<ExtractService>();
builder.Services.AddScoped<RecordIntegrityService>();
builder.Services.AddScoped<CertificateService>();
builder.Services.AddScoped<WebsiteService>();
builder.Services.AddScoped<OtpService>();
builder.Services.AddScoped<ConsumerService>();
builder.Services.AddScoped<JourneyService>();
builder.Services.AddScoped<WebContractingService>();
builder.Services.AddScoped<DocumentUploadService>();
builder.Services.AddScoped<BankAccountService>();
builder.Services.AddScoped<DebitOrderAuthorityService>();
builder.Services.AddScoped<PayoutService>();
builder.Services.AddScoped<LoanClosureService>();
builder.Services.AddScoped<OnlinePaymentService>();
builder.Services.AddScoped<InboxService>();
builder.Services.AddScoped<ReminderService>();
builder.Services.AddScoped<PortalService>();
builder.Services.AddScoped<PortalRequestService>();
builder.Services.AddScoped<FraudService>();
builder.Services.AddScoped<SupportService>();
builder.Services.AddScoped<IChannelContext, ChannelContext>();
builder.Services.AddSingleton<IBotCheck, MockBotCheck>();
builder.Services.AddSingleton<IBankAccountVerifier, MockBankAccountVerifier>();
builder.Services.AddSingleton<IPayoutGateway, MockPayoutGateway>();
builder.Services.AddSingleton<IPaymentGateway, MockPaymentGateway>();
builder.Services.Configure<PaymentGatewayOptions>(builder.Configuration.GetSection(PaymentGatewayOptions.Section));
builder.Services.AddHostedService<PayoutRetryWorker>();
builder.Services.AddSingleton<IMalwareScanner, MockMalwareScanner>();
builder.Services.AddSingleton<IIdentityVerifier, MockIdentityVerifier>();

// Sign-up, one-time PIN and recovery endpoints get a tighter limit than the public pages.
var authLimit = builder.Configuration.GetValue("Security:AuthRequestsPerMinute", 20);

// Public endpoints are limited per caller. Behind a proxy or CloudFront every visitor can share one address, so the
// limits are generous and can be set with Security:PublicRequestsPerMinute.
var publicLimit = builder.Configuration.GetValue("Security:PublicRequestsPerMinute", 120);
var submitLimit = builder.Configuration.GetValue("Security:SubmitRequestsPerMinute", 30);
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("public", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = publicLimit, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    options.AddPolicy("auth", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = authLimit, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));

    // Application start, submit, document upload, bank details and payment start: each signed-in person (by token, or by address when
    // there is none) gets a modest allowance, so one account or one address cannot flood these endpoints.
    options.AddPolicy("submit", context => RateLimitPartition.GetFixedWindowLimiter(
        RateLimitKeys.Submit(context.Request.Headers.Authorization.ToString(), context.Connection.RemoteIpAddress?.ToString()),
        _ => new FixedWindowRateLimiterOptions { PermitLimit = submitLimit, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
});
builder.Services.AddSingleton<IBureauAdapter, MockBureauAdapter>();
builder.Services.Configure<JobOptions>(builder.Configuration.GetSection(JobOptions.Section));
builder.Services.AddHostedService<DailyJobs>();
builder.Services.AddSingleton<IMessageSender, MockMessageSender>();
builder.Services.Configure<BureauOptions>(builder.Configuration.GetSection(BureauOptions.Section));
builder.Services.AddSingleton<IESignatureProvider, MockESignatureProvider>();
builder.Services.Configure<CompanyOptions>(builder.Configuration.GetSection(CompanyOptions.Section));
builder.Services.AddSingleton<ICreditBureau, SimulatedCreditBureau>();

builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("DefaultConnection")));

builder.Services.AddControllers()
    .AddJsonOptions(o =>
    {
        o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
        o.JsonSerializerOptions.ReferenceHandler = System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles;
    });

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        // Keep claim names exactly as written in the token ("sub", "unique_name", "role") so role checks
        // behave the same whichever JWT handler the framework picks.
        options.MapInboundClaims = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwt.Issuer,
            ValidateAudience = true,
            ValidAudience = jwt.Audience,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.Key)),
            ClockSkew = TimeSpan.FromMinutes(1),
            NameClaimType = "unique_name",
            RoleClaimType = "role"
        };
        options.Events = new JwtBearerEvents
        {
            // Tokens issued before roles existed carry no role; those users have to sign in again.
            // Staff accounts with an end date (every auditor) stop working on that date, even with a valid token.
            OnTokenValidated = async context =>
            {
                var role = context.Principal?.FindFirst("role")?.Value;
                if (role is null) { context.Fail("The token has no role."); return; }
                if (role == Roles.Applicant) return;

                if (!int.TryParse(context.Principal!.FindFirst("sub")?.Value, out var userId)) { context.Fail("The token has no user."); return; }
                var db = context.HttpContext.RequestServices.GetRequiredService<AppDbContext>();
                var account = await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => new { u.AccessExpiresAt }).FirstOrDefaultAsync(context.HttpContext.RequestAborted);
                if (account is null) context.Fail("The account no longer exists.");
                else if (AuditorAccess.Check(account.AccessExpiresAt, DateTime.UtcNow) is { } ended) context.Fail(ended);
            }
        };
    });
builder.Services.AddAuthorization();

var allowedOrigins = builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? [];
if (SecurityPolicy.CheckCorsOrigins(allowedOrigins) is { } corsProblem) throw new InvalidOperationException(corsProblem);

// Only the listed origins may call the API from a browser, with the methods and headers the app uses.
builder.Services.AddCors(options =>
    options.AddDefaultPolicy(policy => policy.WithOrigins(allowedOrigins)
        .WithHeaders("Authorization", "Content-Type", "Accept", ChannelContext.Header)
        .WithMethods("GET", "POST", "PUT", "DELETE", "OPTIONS")));

builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

// Migrations run on startup in Development. In any other environment (for example Production on EC2)
// set Database__ApplyMigrationsOnStartup=true to apply them; a failed migration stops the app from starting.
if (app.Configuration.GetValue("Database:ApplyMigrationsOnStartup", app.Environment.IsDevelopment()))
{
    using var scope = app.Services.CreateScope();
    scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.Migrate();
}

// Creates the first Administrator from configuration (Admin__Username and Admin__Password) if it does not exist yet.
// Self-registration only ever creates Applicants, so this is how staff access is bootstrapped.
await AdminSeeder.EnsureAdminAsync(app.Services, app.Configuration, app.Logger);

// Loads the Appendix A parameter values, the registration record (sandbox mode) and the compliance calendar.
await DataSeeder.EnsureAsync(app.Services, app.Logger);

app.UseExceptionHandler();
app.UseMiddleware<SecurityHeadersMiddleware>();
app.UseHttpsRedirection();
app.UseCors();
app.UseRateLimiter();
app.UseAuthentication();

// The X-Channel header must name a known channel, and only staff may claim a staff channel (requirement 10.15).
app.UseMiddleware<ChannelMiddleware>();

// Auditors have read-only access to everything they can see, and every request they make is logged.
app.UseMiddleware<AuditorMiddleware>();
app.UseAuthorization();

app.MapControllers();

app.Run();
