using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;

namespace ClassBridge.Client.Contracts;

// A real email-format check. The built-in [EmailAddress] only checks for an @
// that is not at either end, so "a@b" or "name@site" pass. This one needs:
// - a name part of letters, digits and . _ % + - ' (no leading, trailing or
//   double dots), as mail providers accept;
// - a domain of one or more dot-separated labels (letters, digits, hyphens
//   inside) ending in a letters-only extension such as .com or .eg;
// - at most 254 characters in all (the email standard's limit).
// Empty values pass, so pair it with [Required] where the email is mandatory.
// The server maps it to jQuery's "regex" rule so Razor Pages check it in the
// browser too (see PatternClientValidation).
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter)]
public sealed partial class EmailFormatAttribute : ValidationAttribute
{
    public const int MaxLength = 254;

    // Lookaheads reject a leading dot, ".." and ".@". Labels are bounded and
    // separated by literal dots, so the pattern cannot backtrack badly.
    // Valid in .NET and JavaScript.
    public const string Pattern =
        @"^(?!\.)(?!.*\.\.)(?!.*\.@)[A-Za-z0-9._%+'-]{1,64}@" +
        @"(?:[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?\.)+[A-Za-z]{2,24}$";

    public const string Message =
        "Enter a valid email address, for example name@example.com.";

    public EmailFormatAttribute() : base(Message)
    {
    }

    public override bool IsValid(object? value) =>
        value is not string text || string.IsNullOrWhiteSpace(text) || IsValidEmail(text);

    public static bool IsValidEmail(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var value = text.Trim();

        return value.Length <= MaxLength && EmailRegex().IsMatch(value);
    }

    [GeneratedRegex(Pattern, RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 200)]
    private static partial Regex EmailRegex();
}
