using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;

namespace HumerBuchhaltung.Domain.Stammdaten;

/// <summary>What is wrong with one field of an input. The interface turns the code into a sentence.</summary>
public sealed record FieldError(string Field, FieldErrorCode Code, int? Limit = null);

public enum FieldErrorCode
{
    Required,
    TooLong,

    /// <summary>A list has more entries than allowed.</summary>
    TooMany,
    InvalidIban,
    InvalidUid,
    InvalidEmail,
    InvalidPostalCode,
    InvalidCountry,
    InvalidSozialversicherungsnummer,
    InvalidZaehlpunkt,
    InvalidGln,
    InvalidYear,
    OutOfRange,
    InvalidValue,

    /// <summary>Refers to something that does not exist in this Mandant.</summary>
    UnknownReference,

    /// <summary>There already is an entry with this value.</summary>
    Duplicate,

    /// <summary>The shares of all Beteiligte do not add up to 100 %.</summary>
    SharesNotComplete,

    /// <summary>The combination of values contradicts itself.</summary>
    Inconsistent,

    /// <summary>An amount of money has more than two decimals.</summary>
    NotWholeCents,

    /// <summary>Netto and Umsatzsteuer do not add up to Brutto, to the cent.</summary>
    AmountsDoNotAddUp,

    /// <summary>There is no rule set (Regelwerk) for the year given.</summary>
    NoRegelwerk,

    /// <summary>The rule set of the year has no such entry, or none that fits (an Ausgabe line for an Einnahme).</summary>
    NotInRegelwerk,

    /// <summary>The change would alter what was calculated for a closed year; <see cref="FieldError.Limit"/> names the year (S1-14).</summary>
    JahrAbgeschlossen,
}

/// <summary>Something an input refers to; it must exist within the same Mandant.</summary>
public sealed record Reference(string Field, Type EntityType, Guid Id);

/// <summary>Collects the errors of one input. Text values are trimmed; empty text counts as "not given".</summary>
public sealed partial class Checker
{
    /// <summary>Amounts of money stay below this, either way: far more than any Beleg, well within decimal(18,2), and sums cannot overflow.</summary>
    public const decimal MaxMoney = 100_000_000_000m;

    private readonly List<FieldError> _errors = [];

    public IReadOnlyList<FieldError> Errors => _errors;

    public static string? Clean(string? value)
    {
        var text = value?.Trim();
        return string.IsNullOrEmpty(text) ? null : text;
    }

    /// <summary>Removes everything people type for readability: blanks, dots, slashes, hyphens.</summary>
    public static string? Compact(string? value)
    {
        var text = Clean(value);
        return text is null ? null : Separators().Replace(text, string.Empty).ToUpperInvariant();
    }

    public Checker Add(string field, FieldErrorCode code, int? limit = null)
    {
        _errors.Add(new FieldError(field, code, limit));
        return this;
    }

    public Checker Required(string field, string? value, int maxLength)
    {
        if (Clean(value) is null)
        {
            return Add(field, FieldErrorCode.Required);
        }

        return Optional(field, value, maxLength);
    }

    public Checker Optional(string field, string? value, int maxLength)
    {
        if (Clean(value) is { } text && text.Length > maxLength)
        {
            Add(field, FieldErrorCode.TooLong, maxLength);
        }

        return this;
    }

    public Checker Defined<TEnum>(string field, TEnum? value)
        where TEnum : struct, Enum
    {
        if (value is not { } member)
        {
            return Add(field, FieldErrorCode.Required);
        }

        return Enum.IsDefined(member) ? this : Add(field, FieldErrorCode.InvalidValue);
    }

    public Checker Given<T>(string field, T? value)
        where T : struct =>
        value is null ? Add(field, FieldErrorCode.Required) : this;

    /// <summary>Checks the length for the country and the check digits (ISO 13616, modulo 97).</summary>
    public Checker Iban(string field, string? value, bool required = false)
    {
        var iban = Compact(value);
        if (iban is null)
        {
            return required ? Add(field, FieldErrorCode.Required) : this;
        }

        return IsValidIban(iban) ? this : Add(field, FieldErrorCode.InvalidIban);
    }

    /// <summary>A VAT identification number: country code followed by 2 to 12 letters or digits; "ATU" plus 8 digits for Austria.</summary>
    public Checker Uid(string field, string? value)
    {
        var uid = Compact(value);
        if (uid is null)
        {
            return this;
        }

        var valid = uid.StartsWith("AT", StringComparison.Ordinal) ? AustrianUid().IsMatch(uid) : ForeignUid().IsMatch(uid);
        return valid ? this : Add(field, FieldErrorCode.InvalidUid);
    }

    public Checker Email(string field, string? value, int maxLength = 256)
    {
        var email = Clean(value);
        if (email is null)
        {
            return this;
        }

        return email.Length <= maxLength && EmailShape().IsMatch(email) ? this : Add(field, FieldErrorCode.InvalidEmail);
    }

    public Checker PostalCode(string field, string? value)
    {
        var code = Clean(value);
        return code is null || code.Length <= 10 ? this : Add(field, FieldErrorCode.InvalidPostalCode);
    }

    /// <summary>Two letters as in ISO 3166, for example AT or DE.</summary>
    public Checker Country(string field, string? value)
    {
        var country = Clean(value);
        return country is null || CountryCode().IsMatch(country.ToUpperInvariant()) ? this : Add(field, FieldErrorCode.InvalidCountry);
    }

    /// <summary>Ten digits: serial number with check digit, then the date of birth.</summary>
    public Checker Sozialversicherungsnummer(string field, string? value)
    {
        var number = Compact(value);
        return number is null || TenDigits().IsMatch(number) ? this : Add(field, FieldErrorCode.InvalidSozialversicherungsnummer);
    }

    /// <summary>An Austrian Zählpunkt: "AT" followed by 31 digits or letters.</summary>
    public Checker Zaehlpunkt(string field, string? value)
    {
        var number = Compact(value);
        return number is null || ZaehlpunktShape().IsMatch(number) ? this : Add(field, FieldErrorCode.InvalidZaehlpunkt);
    }

    public Checker Gln(string field, string? value)
    {
        var gln = Compact(value);
        return gln is null || ThirteenDigits().IsMatch(gln) ? this : Add(field, FieldErrorCode.InvalidGln);
    }

    public Checker Range(string field, decimal? value, decimal min, decimal max)
    {
        if (value is { } number && (number < min || number > max))
        {
            Add(field, FieldErrorCode.OutOfRange);
        }

        return this;
    }

    public Checker Year(string field, int year) =>
        year is >= 2000 and <= 2100 ? this : Add(field, FieldErrorCode.InvalidYear);

    /// <summary>A day whose year lies between 2000 and 2100.</summary>
    public Checker Day(string field, DateOnly? value, bool required)
    {
        if (value is not { } day)
        {
            return required ? Add(field, FieldErrorCode.Required) : this;
        }

        return Year(field, day.Year);
    }

    /// <summary>
    /// An amount of money: whole cents and below one hundred billion euros either way. Negative
    /// amounts are allowed here; a Storno or a credit note has them.
    /// </summary>
    public Checker Money(string field, decimal? value, bool required)
    {
        if (value is not { } amount)
        {
            return required ? Add(field, FieldErrorCode.Required) : this;
        }

        if (amount != decimal.Round(amount, 2))
        {
            return Add(field, FieldErrorCode.NotWholeCents);
        }

        return Math.Abs(amount) < MaxMoney ? this : Add(field, FieldErrorCode.OutOfRange);
    }

    /// <summary>A share in percent between 0 and 100 with at most two decimals.</summary>
    public Checker Percent(string field, decimal? value)
    {
        if (value is not { } percent)
        {
            return this;
        }

        return percent is >= 0 and <= 100 && percent == decimal.Round(percent, 2) ? this : Add(field, FieldErrorCode.OutOfRange);
    }

    private static bool IsValidIban(string iban)
    {
        if (!IbanShape().IsMatch(iban) || (iban.StartsWith("AT", StringComparison.Ordinal) && iban.Length != 20))
        {
            return false;
        }

        // Move the first four characters to the end and read letters as numbers (A = 10 … Z = 35).
        var rearranged = string.Concat(iban.AsSpan(4), iban.AsSpan(0, 4));
        var digits = string.Concat(rearranged.Select(character =>
            char.IsAsciiDigit(character)
                ? character.ToString()
                : (character - 'A' + 10).ToString(CultureInfo.InvariantCulture)));
        return BigInteger.Parse(digits, CultureInfo.InvariantCulture) % 97 == 1;
    }

    [GeneratedRegex(@"[\s./\-]")]
    private static partial Regex Separators();

    [GeneratedRegex("^[A-Z]{2}[0-9]{2}[A-Z0-9]{11,30}$")]
    private static partial Regex IbanShape();

    [GeneratedRegex("^ATU[0-9]{8}$")]
    private static partial Regex AustrianUid();

    // Every VAT number contains digits; without this any short word would pass.
    [GeneratedRegex("^[A-Z]{2}(?=[A-Z0-9]*[0-9])[A-Z0-9]{2,12}$")]
    private static partial Regex ForeignUid();

    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$")]
    private static partial Regex EmailShape();

    [GeneratedRegex("^[A-Z]{2}$")]
    private static partial Regex CountryCode();

    [GeneratedRegex("^[0-9]{10}$")]
    private static partial Regex TenDigits();

    [GeneratedRegex("^[0-9]{13}$")]
    private static partial Regex ThirteenDigits();

    [GeneratedRegex("^AT[A-Z0-9]{31}$")]
    private static partial Regex ZaehlpunktShape();
}
