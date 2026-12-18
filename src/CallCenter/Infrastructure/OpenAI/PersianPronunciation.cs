using System.Text.RegularExpressions;

namespace CallCenter.Infrastructure.OpenAI;

internal static class PersianPronunciation
{
    private static readonly Dictionary<string, string> Corrections = new(StringComparer.Ordinal)
    {
        ["خدمات"] = "خَدَمات"
    };

    private static readonly Regex Words = new(@"\w+");

    public static string Apply(string text) =>
        Words.Replace(text, match => Corrections.GetValueOrDefault(match.Value, match.Value));
}
