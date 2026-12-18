using System.Text.RegularExpressions;

namespace CallCenter.Infrastructure.OpenAI;

internal static class PersianPronunciation
{
    private static readonly Dictionary<string, string> Corrections = new(StringComparer.Ordinal)
    {
        ["آچار سرویس"] = "آچارْ سرویس",
        ["خدمات"] = "خَدَمات"
    };

    private static readonly Regex Words = new(@"\bآچار سرویس\b|\w+");

    public static string Apply(string text) =>
        Words.Replace(text, match => Corrections.GetValueOrDefault(match.Value, match.Value));
}
