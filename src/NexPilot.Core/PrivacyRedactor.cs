using System.Text.RegularExpressions;

namespace NexPilot.Core;

/// <summary>
/// Redacts common secrets and PII patterns before sending optional text snippets to cloud AI providers.
/// </summary>
public static partial class PrivacyRedactor
{
    private static readonly Regex ApiKeyRegex = new(@"\b(AIza[0-9A-Za-z\-_]{20,}|sk-[0-9A-Za-z\-_]{20,}|gsk_[0-9A-Za-z]{20,}|ghp_[0-9A-Za-z]{20,}|github_pat_[0-9A-Za-z_]{20,}|AKIA[0-9A-Z]{16}|eyJ[A-Za-z0-9\-_]{10,}\.eyJ[A-Za-z0-9\-_]{10,}\.[A-Za-z0-9\-_]{10,})\b", RegexOptions.Compiled);
    private static readonly Regex CardRegex = new(@"\b(?:\d[ -]*?){13,16}\b", RegexOptions.Compiled);
    private static readonly Regex PhoneRegex = new(@"(?<!\d)(?:\+?\d{1,3}[\s-]?)?[6-9]\d{9}(?!\d)", RegexOptions.Compiled);
    private static readonly Regex PasswordAssignRegex = new(@"(?i)\b(password|passwd|pwd|otp|pin|secret)\s*[:=]\s*\S+", RegexOptions.Compiled);

    public static string RedactSensitiveText(string? input)
    {
        if (string.IsNullOrEmpty(input)) return "";
        var s = input;
        s = ApiKeyRegex.Replace(s, "[REDACTED_KEY]");
        s = PasswordAssignRegex.Replace(s, "$1=[REDACTED]");
        s = CardRegex.Replace(s, "[REDACTED_CARD]");
        s = PhoneRegex.Replace(s, "[REDACTED_PHONE]");
        return s;
    }
}
