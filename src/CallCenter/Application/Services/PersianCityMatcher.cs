using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using CallCenter.Domain.Entities;

namespace CallCenter.Application.Services;

public sealed partial class PersianCityMatcher
{
    public IReadOnlyList<ServiceCity> Find(string transcript, IReadOnlyList<ServiceCity> cities)
    {
        var normalized = $" {Normalize(transcript)} ";
        return cities.Where(city => ContainsCity(normalized, city.CityName)).ToArray();
    }

    public IReadOnlyList<string> KeepMentionedNames(string transcript, IEnumerable<string> candidates)
    {
        var normalized = $" {Normalize(transcript)} ";
        return candidates
            .Select(Normalize)
            .Where(name => name.Length is > 0 and <= 60 && normalized.Contains($" {name} ", StringComparison.Ordinal))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
    }

    private static bool ContainsCity(string transcript, string cityName)
    {
        var name = Normalize(cityName);
        if (name.Length == 0)
            return false;

        return HasName(name) || (name == "بندرعباس" && HasName("بندر عباس"));

        bool HasName(string city) =>
            transcript.Contains($" {city} ", StringComparison.Ordinal)
            || transcript.Contains($" {city}م ", StringComparison.Ordinal)
            || transcript.Contains($" {city}یم ", StringComparison.Ordinal);
    }

    internal static string Normalize(string value)
    {
        var letters = new StringBuilder();
        foreach (var character in value.Normalize(NormalizationForm.FormKC))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark
                || character is 'ـ' or '\u200e' or '\u200f' or '\u200d')
                continue;

            letters.Append(character switch
            {
                'ي' or 'ى' => 'ی',
                'ك' => 'ک',
                'أ' or 'إ' or 'ٱ' => 'ا',
                _ => character
            });
        }

        return WordSeparators().Replace(letters.ToString(), " ").Trim();
    }

    [GeneratedRegex(@"[^\p{L}\p{N}]+")]
    private static partial Regex WordSeparators();
}
