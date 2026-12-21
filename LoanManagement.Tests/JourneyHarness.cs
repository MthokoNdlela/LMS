using System.Text;
using LoanManagement.Api.Controllers;
using LoanManagement.Api.Data;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services;
using LoanManagement.Api.Services.Nca;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace LoanManagement.Tests;

public class Actor : ICurrentUser
{
    public int? UserId { get; set; }
    public string Username { get; set; } = "system";
}

// A registered, verified website consumer with every journey service wired to one in-memory database.
public class JourneyHarness
{
    public ConsumerHarness C { get; }
    public OriginationHarness H => C.H;
    public AppDbContext Db => C.Db;
    public AppUser User { get; private set; } = null!;
    public Customer Customer => User.Customer!;
    public Actor Who { get; } = new();
    public IQueryable<LoanApplication> Apps => Db.LoanApplications.Where(a => a.CustomerId == Customer.Id);
    public JourneyService Journey { get; private set; } = null!;
    public WebContractingService Web { get; private set; } = null!;
    public DocumentUploadService Uploads { get; private set; } = null!;
    public RegulatoryParameters Parameters { get; private set; } = null!;
    public JourneyContext Ctx { get; } = new("10.0.0.7", "TestBrowser/1.0");
    public FraudService Fraud { get; private set; } = null!;
    private Func<FraudService?, JourneyService> _makeJourney = null!;

    // The same journey service with the fraud rules switched on.
    public JourneyService JourneyWithFraud() => _makeJourney(Fraud);

    public static readonly byte[] Pdf = Encoding.ASCII.GetBytes("%PDF-1.4\n1 0 obj\n<< /Type /Catalog >>\nendobj\n%%EOF");

    private JourneyHarness(bool sandbox, int autoLimit = 5000)
    {
        C = new ConsumerHarness(sandbox);
    }

    public static async Task<JourneyHarness> CreateAsync(bool verified = true, bool sandbox = true, bool documents = true, string email = "sipho@example.com", decimal documentedIncome = 15_000m)
    {
        var j = new JourneyHarness(sandbox);
        var db = j.Db;

        // The harness product offers credit life, so the insurance screen has something to offer.
        j.H.Product.CreditLifeOffered = true;
        await db.SaveChangesAsync();

        j.User = await j.C.RegisterAsync(email);
        j.User = await db.Users.Include(u => u.Customer).FirstAsync(u => u.Id == j.User.Id);
        if (verified) await j.C.VerifyBothAsync(j.User);
        j.Who.UserId = j.User.Id;
        j.Who.Username = email;

        if (documents)
        {
            foreach (var type in new[] { DocumentType.IdDocument, DocumentType.ProofOfAddress, DocumentType.Payslip, DocumentType.Payslip, DocumentType.Payslip })
                db.CustomerDocuments.Add(new CustomerDocument
                {
                    CustomerId = j.Customer.Id, Type = type, FileName = "f.pdf", StorageReference = "s3://x", Status = DocumentStatus.Verified,
                    DocumentedMonthlyIncome = type == DocumentType.Payslip ? documentedIncome : null
                });
            await db.SaveChangesAsync();
        }

        var parameters = new RegulatoryParameters(db);
        j.Parameters = parameters;
        var gate = new LendingGate(db, parameters);
        var company = Options.Create(new CompanyOptions { Name = "Test Lender (Pty) Ltd", RegisteredAddress = "10 Church Street, Durban" });
        j.Fraud = new FraudService(db, parameters, j.Who);
        j._makeJourney = fraud => new JourneyService(db, j.H.Origination, j.H.Contracting, parameters, gate, new BusinessDays(db), new FakeNumbers(), j.Who,
            new Templates(db), j.H.Delivery, company, Options.Create(new BureauOptions { Name = "Test Bureau" }), fraud);
        j.Journey = j._makeJourney(null);
        var marketing = new MarketingService(db, parameters, j.C.Sender, j.Who);
        j.Web = new WebContractingService(db, j.H.Contracting, j.H.Origination, j.Who, marketing, parameters);
        j.Uploads = new DocumentUploadService(db, new MockMalwareScanner(), gate, j.Who);
        return j;
    }

    public async Task SetParameterAsync(string key, string value)
    {
        var p = await Db.RegulatoryParameters.FirstAsync(x => x.Key == key);
        p.Value = value;
        await Db.SaveChangesAsync();
    }

    public async Task<LoanApplication> FillAsync(
        decimal amount = 2000m, int term = 3, decimal gross = 15_000m, decimal expenses = 4_000m, decimal? obligations = 500m, bool upload = true,
        bool courtOrder = false, bool debtReview = false)
    {
        var start = await Journey.StartAsync(Customer.Id, amount, term, null, Ctx, default);
        Assert.True(start.Ok, start.Error);
        var id = start.Value!.Id;
        Assert.True((await Journey.SavePersonalAsync(Customer.Id, id, new PersonalInput(EmploymentStatus.Employed, "Acme", "1 Main Road", null, "Durban", "4001"), default)).Ok);
        var finances = await Journey.SaveFinancesAsync(Customer.Id, id,
            new FinancesInput(IncomeType.Salaried, gross, null, 2_000m, expenses, obligations, false, false, null, null), default);
        Assert.True(finances.Ok, finances.Error);
        var declared = await Journey.SaveDeclarationsAsync(Customer.Id, id, new DeclarationsInput(true, courtOrder, debtReview, true), default);
        Assert.True(declared.Ok, declared.Error);
        if (upload)
        {
            var uploaded = await Uploads.UploadAsync(Customer.Id, id, DocumentType.Payslip, "payslip.pdf", "application/pdf", Pdf, default);
            Assert.True(uploaded.Ok, uploaded.Error);
        }
        return start.Value!;
    }

    public async Task<LoanApplication> SubmitAsync(string? key = "k1", decimal amount = 2000m, int term = 3, decimal gross = 15_000m, decimal expenses = 4_000m,
        decimal? obligations = 500m, bool courtOrder = false, bool debtReview = false)
    {
        var app = await FillAsync(amount, term, gross, expenses, obligations, true, courtOrder, debtReview);
        var result = await Journey.SubmitAsync(Customer.Id, app.Id, key, Ctx, default);
        Assert.True(result.Ok, result.Error);
        return result.Value!;
    }

    public async Task<StatusView> StatusAsync(int id) => (await Journey.StatusAsync(Customer.Id, id, default)).Value!;

    // Takes an approved application to the point where the agreement can be made, the way the screens do.
    public async Task<Quotation> QuotedAndAcceptedAsync(LoanApplication app, InsuranceInput? insurance = null)
    {
        Assert.Equal(ApplicationStatus.Approved, app.Status);
        if (!await Db.Quotations.AnyAsync(q => q.LoanApplicationId == app.Id && q.Status == QuotationStatus.Open))
        {
            var quote = await Web.RequestQuotationAsync(Customer.Id, app.Id, default);
            Assert.True(quote.Ok, quote.Error);
        }
        Assert.True((await Web.MarkQuotationOpenedAsync(Customer.Id, app.Id, default)).Ok);
        Assert.True((await Web.MarkQuotationViewedAsync(Customer.Id, app.Id, default)).Ok);
        var chosen = await Web.ChooseInsuranceAsync(Customer.Id, app.Id, insurance ?? new InsuranceInput(InsuranceChoiceKind.Declined, null, null, null, null, null, false), default);
        Assert.True(chosen.Ok, chosen.Error);
        if (chosen.Value!.NewQuotationIssued)
        {
            Assert.True((await Web.MarkQuotationOpenedAsync(Customer.Id, app.Id, default)).Ok);
            Assert.True((await Web.MarkQuotationViewedAsync(Customer.Id, app.Id, default)).Ok);
        }
        var accepted = await Web.AcceptQuotationAsync(Customer.Id, app.Id, default);
        Assert.True(accepted.Ok, accepted.Error);
        return await Db.Quotations.FirstAsync(q => q.LoanApplicationId == app.Id && q.Status == QuotationStatus.Open);
    }
}
