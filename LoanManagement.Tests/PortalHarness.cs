using LoanManagement.Api.Controllers;
using LoanManagement.Api.Data;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services;
using LoanManagement.Api.Services.Nca;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace LoanManagement.Tests;

public class CapturingSender : IMessageSender
{
    public bool IsMock => true;
    public bool Fail { get; set; }
    public List<(DeliveryChannel Channel, Customer Customer, string Subject, string Body)> Sent { get; } = [];

    public Task<string> SendAsync(DeliveryChannel channel, Customer customer, string subject, string body, CancellationToken ct)
    {
        if (Fail) throw new InvalidOperationException("The provider is down.");
        Sent.Add((channel, customer, subject, body));
        return Task.FromResult($"sent-{Sent.Count}");
    }
}

// A signed loan for a customer with a website account, with the portal, inbox and reminder services wired to one database
// and one recording message sender, so every message a service sends can be seen.
public class PortalHarness
{
    public PayoutHarness P { get; private set; } = null!;
    public ServicingHarness S => P.S;
    public AppDbContext Db => P.Db;
    public Loan Loan => P.Loan;
    public Customer Customer => P.Customer;
    public AppUser User => P.User;
    public CapturingSender Sender { get; } = new();
    public Delivery Delivery { get; private set; } = null!;
    public StatementService Statements { get; private set; } = null!;
    public DisputeService Disputes { get; private set; } = null!;
    public ChangeService Changes { get; private set; } = null!;
    public CollectionsService Collections { get; private set; } = null!;
    public DebitOrderAuthorityService Authority { get; private set; } = null!;
    public OnlinePaymentService Online { get; private set; } = null!;
    public MarketingService Marketing { get; private set; } = null!;
    public InboxService Inbox { get; private set; } = null!;
    public ReminderService Reminders { get; private set; } = null!;
    public PortalService Portal { get; private set; } = null!;
    public PortalRequestService Requests { get; private set; } = null!;
    public ComplianceMonitor Monitor { get; private set; } = null!;

    public static async Task<PortalHarness> CreateAsync(LendingMode mode = LendingMode.Sandbox, int monthsAgo = 0)
    {
        var p = await PayoutHarness.CreateAsync(mode, monthsAgo: monthsAgo);
        var h = new PortalHarness { P = p };
        var s = p.S;
        var db = p.Db;
        var seq = new FakeSequences();
        var company = Options.Create(new CompanyOptions { Name = "Test Lender (Pty) Ltd", RegisteredAddress = "10 Church Street, Durban" });

        h.Delivery = new Delivery(db, h.Sender, s.User);
        h.Statements = new StatementService(db, s.Ledger, seq, h.Delivery, s.Days, s.Parameters, s.User);
        h.Disputes = new DisputeService(db, seq, s.Days, s.Parameters, s.Rights, s.User);
        h.Changes = new ChangeService(db, s.Days, s.Parameters, s.Rights, h.Delivery, s.Ledger, s.User);
        h.Collections = new CollectionsService(db, s.User, new FakeAccess(), s.Days, s.Parameters, h.Delivery, s.Rights, s.Ledger);
        var debit = new DebitOrderService(db, h.Delivery, s.User);
        var payouts = new PayoutService(db, p.PayoutGateway, p.Gate, s.Parameters, h.Delivery, s.User);
        h.Authority = new DebitOrderAuthorityService(db, debit, p.Otp, s.Parameters, payouts, company);
        var bureau = new BureauService(db, new MockBureauAdapter(), s.Days, s.Parameters, s.User);
        var closure = new LoanClosureService(db, h.Statements, bureau, h.Delivery);
        h.Online = new OnlinePaymentService(db, p.PaymentGateway, s.Payments, h.Statements, closure, p.Gate, s.Parameters, h.Delivery, s.User);
        h.Marketing = new MarketingService(db, s.Parameters, h.Sender, s.User);
        h.Inbox = new InboxService(db, s.User);
        h.Reminders = new ReminderService(db, new Templates(db), h.Sender, p.Gate, s.Parameters, company, s.User);
        h.Portal = new PortalService(db, h.Online, s.User);
        var consumers = new ConsumerService(db, p.Otp, new MockIdentityVerifier(), p.Gate, s.User);
        var journey = new JourneyService(db, s.H.Origination, s.H.Contracting, s.Parameters, p.Gate, s.Days, new FakeNumbers(), s.User, new Templates(db), h.Delivery, company,
            Options.Create(new BureauOptions { Name = "Test Bureau" }));
        h.Requests = new PortalRequestService(db, h.Portal, h.Statements, h.Online, h.Disputes, new ComplaintService(db, seq, s.Days, s.Parameters, s.Rights, s.User), h.Changes, debit,
            h.Authority, h.Marketing, consumers, journey, h.Collections, h.Delivery, s.Days, new RecordsService(db, s.Parameters, s.Days, s.User));
        h.Monitor = new ComplianceMonitor(db, s.User, s.Days, h.Statements, h.Collections);
        return h;
    }

    public RepaymentSchedule Row(int number) => Loan.Schedule.Single(r => r.InstallmentNumber == number);

    public Task SetParameterAsync(string key, string value) => P.SetParameterAsync(key, value);

    public PortalController ControllerFor(int? customerId) =>
        new PortalController(Portal, Requests, Inbox, Marketing, new FakeAccess(false, customerId)).WithContext();

    public async Task<Customer> OtherAsync() => await P.AddOtherCustomerAsync();

    // Marks the draft templates as approved and in effect, as a compliance officer would.
    public async Task ApproveMessageTemplatesAsync()
    {
        foreach (var t in await Db.DocumentTemplates.Where(t => t.Type == TemplateType.PaymentReminder || t.Type == TemplateType.ArrearsMessage).ToListAsync())
        {
            t.Status = TemplateStatus.Approved;
            t.EffectiveFrom = TestDb.Today.AddDays(-1);
        }
        await Db.SaveChangesAsync();
    }

    public Dictionary<string, string?> ReminderValues() => new()
    {
        ["ConsumerName"] = "Thandi Nkosi", ["LenderName"] = "Test Lender (Pty) Ltd", ["LoanNumber"] = Loan.LoanNumber, ["DueDate"] = "1 January 2030", ["Amount"] = "100.00",
        ["ArrearsAmount"] = "100.00", ["DaysOverdue"] = "5"
    };
}
