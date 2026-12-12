using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;

namespace ClassBridge.Client.Contracts;

// A real phone-number check. The built-in [Phone] accepts almost anything
// (even "123"). This one allows an optional leading +, then digits that may be
// grouped with spaces, dashes, dots or brackets, and needs 8 to 15 digits
// (15 is the international maximum; Egyptian mobiles have 11, landlines 9-10).
// Empty values pass, so pair it with [Required] where the number is mandatory.
// The server maps it to jQuery's "regex" rule so Razor Pages check it in the
// browser too (see PhoneNumberClientValidation).
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter)]
public sealed partial class PhoneNumberAttribute : ValidationAttribute
{
    // Every repetition must end in a digit and separators are never digits,
    // so the pattern cannot backtrack badly. Valid in .NET and JavaScript.
    public const string Pattern = @"^ *\+?(?:[ ().-]*[0-9]){8,15}[ ().-]*$";

    public const string Message =
        "Enter a valid phone number, for example 01012345678 or +20 10 1234 5678.";

    public PhoneNumberAttribute() : base(Message)
    {
    }

    public override bool IsValid(object? value) =>
        value is not string text || string.IsNullOrWhiteSpace(text) || IsValidNumber(text);

    public static bool IsValidNumber(string? text) =>
        !string.IsNullOrWhiteSpace(text) && PhoneRegex().IsMatch(text);

    [GeneratedRegex(Pattern, RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 200)]
    private static partial Regex PhoneRegex();
}
