using LoanManagement.Api.Data;
using LoanManagement.Api.Dtos;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services;
using LoanManagement.Api.Services.Nca;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LoanManagement.Api.Controllers;

[Route("api/[controller]")]
public class CustomersController(AppDbContext db, IAccess access) : ApiControllerBase
{
    // Admins see every customer; an Applicant sees only their own profile (or nothing until they create it).
    [HttpGet]
    public async Task<ActionResult<IEnumerable<CustomerResponse>>> GetAll([FromQuery] string? search, CancellationToken ct)
    {
        var query = db.Customers.AsNoTracking();
        if (!access.IsStaff)
        {
            var ownId = await access.CustomerIdAsync(ct);
            query = query.Where(c => c.Id == ownId);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(c => c.FirstName.Contains(term) || c.LastName.Contains(term)
                || c.Email.Contains(term) || c.NationalIdNumber.Contains(term));
        }

        var customers = await query.OrderBy(c => c.LastName).ThenBy(c => c.FirstName).ToListAsync(ct);
        return Ok(customers.Select(Present));
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<CustomerResponse>> Get(int id, CancellationToken ct)
    {
        if (!await access.CanAccessCustomerAsync(id, ct)) return NotFound();

        var customer = await db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id, ct);
        if (customer is null) return NotFound();

        // Opening a customer file by staff is recorded (requirement 9.2).
        if (access.IsStaff)
        {
            db.AuditRead(nameof(Customer), id);
            await db.SaveChangesAsync(ct);
        }
        return Present(customer);
    }

    private CustomerResponse Present(Customer customer)
    {
        var response = CustomerResponse.From(customer);
        return access.SeesFullIdentity ? response : response.MaskIdentity();
    }

    // An Applicant creates their own single profile, which is linked to their login. Admins create any customer.
    [HttpPost]
    public async Task<ActionResult<CustomerResponse>> Create(CustomerRequest request, CancellationToken ct)
    {
        if (!access.SeesFullIdentity) return Forbid();

        AppUser? owner = null;
        if (!access.IsStaff)
        {
            if (await access.CustomerIdAsync(ct) is not null)
                return ConflictProblem("You already have a profile. Edit it instead of creating another.");

            var userId = access.UserId;
            owner = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct);
            if (owner is null) return Unauthorized();
        }

        if (!IsAdult(request.DateOfBirth!.Value)) return Invalid(nameof(request.DateOfBirth), "Customer must be at least 18 years old.");
        if (IdentityProblem(request) is { } badId) return badId;
        if (await Duplicate(request, null, ct) is { } conflict) return conflict;

        var customer = new Customer();
        Apply(customer, request);
        db.Customers.Add(customer);
        if (owner is not null) owner.Customer = customer;
        db.Audit("Customer.Created", customer, $"{customer.FirstName} {customer.LastName}");
        await db.SaveChangesAsync(ct);

        return CreatedAtAction(nameof(Get), new { id = customer.Id }, Present(customer));
    }

    [HttpPut("{id:int}")]
    public async Task<ActionResult<CustomerResponse>> Update(int id, CustomerRequest request, CancellationToken ct)
    {
        // Roles that only see masked identity numbers must not save a profile back over the real value.
        if (!access.SeesFullIdentity) return Forbid();
        if (!await access.CanAccessCustomerAsync(id, ct)) return NotFound();

        var customer = await db.Customers.FirstOrDefaultAsync(c => c.Id == id, ct);
        if (customer is null) return NotFound();
        if (!IsAdult(request.DateOfBirth!.Value)) return Invalid(nameof(request.DateOfBirth), "Customer must be at least 18 years old.");
        if (IdentityProblem(request) is { } badId) return badId;
        if (await Duplicate(request, id, ct) is { } conflict) return conflict;

        Apply(customer, request);
        customer.UpdatedAt = DateTime.UtcNow;
        db.Audit("Customer.Updated", customer);
        await db.SaveChangesAsync(ct);

        return Present(customer);
    }

    [Authorize(Roles = Roles.Administrator)]
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id, CancellationToken ct)
    {
        var customer = await db.Customers.FirstOrDefaultAsync(c => c.Id == id, ct);
        if (customer is null) return NotFound();

        if (await db.LoanApplications.AnyAsync(a => a.CustomerId == id, ct))
            return ConflictProblem("Customer has loan applications and cannot be deleted.");

        db.Customers.Remove(customer);
        db.Audit("Customer.Deleted", customer, $"{customer.FirstName} {customer.LastName}");
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    private static bool IsAdult(DateOnly dateOfBirth) => SaIdNumber.IsAdult(dateOfBirth, Today);

    // A 13 digit number is validated as a South African identity number and its date of birth must match the one
    // given; anything else is accepted as a passport number (requirement 2.1).
    private ActionResult? IdentityProblem(CustomerRequest request)
    {
        var number = request.NationalIdNumber.Trim();
        if (number.Length == 13 && number.All(char.IsAsciiDigit))
        {
            var info = SaIdNumber.Parse(number, Today);
            if (!info.IsValid) return Invalid(nameof(request.NationalIdNumber), info.Error!);
            if (info.DateOfBirth != request.DateOfBirth)
                return Invalid(nameof(request.DateOfBirth), "The date of birth does not match the identity number.");
        }
        else if (number.Length < 6 || !number.All(char.IsAsciiLetterOrDigit))
        {
            return Invalid(nameof(request.NationalIdNumber), "Enter a 13 digit identity number or a passport number.");
        }
        return null;
    }

    private async Task<ObjectResult?> Duplicate(CustomerRequest request, int? excludeId, CancellationToken ct)
    {
        var email = request.Email.Trim();
        var nationalId = request.NationalIdNumber.Trim();
        if (await db.Customers.AnyAsync(c => c.Email == email && c.Id != excludeId, ct))
            return ConflictProblem("A customer with this email already exists.");
        if (await db.Customers.AnyAsync(c => c.NationalIdNumber == nationalId && c.Id != excludeId, ct))
            return ConflictProblem("A customer with this national ID number already exists.");
        return null;
    }

    private static void Apply(Customer c, CustomerRequest r)
    {
        c.FirstName = r.FirstName.Trim();
        c.LastName = r.LastName.Trim();
        c.Email = r.Email.Trim();
        c.Phone = r.Phone?.Trim();
        c.DateOfBirth = r.DateOfBirth!.Value;
        c.NationalIdNumber = r.NationalIdNumber.Trim();
        c.AddressLine1 = r.AddressLine1.Trim();
        c.AddressLine2 = r.AddressLine2?.Trim();
        c.City = r.City.Trim();
        c.PostalCode = r.PostalCode.Trim();
        c.Employment = r.Employment;
        c.EmployerName = r.EmployerName?.Trim();
        c.PreferredLanguage = r.PreferredLanguage.Trim().ToLowerInvariant();
        c.PreferredDelivery = r.PreferredDelivery;
    }
}
