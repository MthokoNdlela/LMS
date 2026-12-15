namespace LoanManagement.Api.Services.Nca;

public record SaIdInfo(bool IsValid, DateOnly? DateOfBirth, string? Gender, bool IsCitizen, string? Error);

// Validates a South African identity number (13 digits): YYMMDD SSSS C A Z, where Z is a Luhn check digit.
// Gender is parsed only so the number can be rejected when it is malformed; it is never used for decisions.
public static class SaIdNumber
{
    public static SaIdInfo Parse(string? value, DateOnly today)
    {
        var id = value?.Trim() ?? string.Empty;
        if (id.Length != 13 || !id.All(char.IsAsciiDigit)) return Fail("The identity number must have 13 digits.");
        if (!LuhnValid(id)) return Fail("The identity number is not valid.");

        var yy = int.Parse(id[..2]);
        var month = int.Parse(id.Substring(2, 2));
        var day = int.Parse(id.Substring(4, 2));

        // Two-digit years resolve to the most recent past date, so 25 means 2025 while 26 means 1926 in 2025.
        var year = 2000 + yy;
        if (!TryDate(year, month, day, out var dob) || dob > today)
        {
            year = 1900 + yy;
            if (!TryDate(year, month, day, out dob)) return Fail("The identity number has an impossible date of birth.");
        }

        var gender = int.Parse(id.Substring(6, 4)) >= 5000 ? "M" : "F";
        return new(true, dob, gender, id[10] == '0', null);
    }

    // A leap-day birthday counts as 1 March in other years, the cautious reading for legal capacity.
    public static int AgeOn(DateOnly dateOfBirth, DateOnly date)
    {
        var age = date.Year - dateOfBirth.Year;
        var birthday = dateOfBirth.Month == 2 && dateOfBirth.Day == 29 && !DateTime.IsLeapYear(date.Year)
            ? new DateOnly(date.Year, 3, 1)
            : dateOfBirth.AddYears(age);
        if (date < birthday) age--;
        return age;
    }

    public static bool IsAdult(DateOnly dateOfBirth, DateOnly date) => AgeOn(dateOfBirth, date) >= 18;

    private static bool TryDate(int year, int month, int day, out DateOnly date)
    {
        date = default;
        if (month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(year, month)) return false;
        date = new DateOnly(year, month, day);
        return true;
    }

    private static bool LuhnValid(string digits)
    {
        var sum = 0;
        var alternate = false;
        for (var i = digits.Length - 1; i >= 0; i--)
        {
            var n = digits[i] - '0';
            if (alternate)
            {
                n *= 2;
                if (n > 9) n -= 9;
            }
            sum += n;
            alternate = !alternate;
        }
        return sum % 10 == 0;
    }

    private static SaIdInfo Fail(string error) => new(false, null, null, false, error);
}
