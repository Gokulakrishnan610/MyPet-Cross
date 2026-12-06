using System.Text.RegularExpressions;

namespace Rova.Core.Agent;

/// <summary>Rova never types passwords, codes or card numbers from a request. They are hidden before any model sees them.</summary>
public static class Credentials
{
    private static readonly Regex SecretAfterLabel = new(
        @"(?i)\b(password|passwd|pwd|passcode|pass code|pin|otp|one[- ]time code|verification code|2fa code|cvv|cvc|security code|api key|secret key|token)\b(\s*(?:is|=|:|-)\s*|\s+)([""']?)([^\s""',]{3,})\3",
        RegexOptions.Compiled);
    private static readonly Regex CardNumber = new(@"\b(?:\d[ -]?){13,19}\b", RegexOptions.Compiled);

    public static bool ContainsSecret(string text) => SecretAfterLabel.IsMatch(text) || CardNumber.IsMatch(text);

    public static string Redact(string text) =>
        CardNumber.Replace(SecretAfterLabel.Replace(text, "$1$2••••"), "•••• card number ••••");

    public const string Refusal =
        "I won’t type passwords, passcodes, one-time codes or card details from a request. I removed them from this chat. " +
        "When a password or code is needed, I’ll show a box so you can type it yourself — I’ll fill it without seeing or saving it.";
}
