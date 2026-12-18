using System.Text.RegularExpressions;
using CallCenter.Domain.Entities;

namespace CallCenter.Application.Services;

public static partial class CityCorrectionMatcher
{
    // Match a whole reply or a narrowly defined city introduction. Never replace substrings.
    public static CityCorrection? Match(string transcript, IReadOnlyList<CityCorrection> rules)
    {
        var normalized = PersianCityMatcher.Normalize(transcript);
        var exact = rules.FirstOrDefault(rule => rule.Heard == normalized);
        if (exact != null || normalized.Length > 250) return exact;
        var match = Introduction().Match(normalized);
        if (!match.Success) return null;
        return rules.FirstOrDefault(rule => rule.InSentences && rule.Heard == match.Groups[1].Value);
    }

    [GeneratedRegex(@"^(?:سلام )?(?:من )?از (?:شهر )?(.+?) تماس می ?گیرم$")]
    private static partial Regex Introduction();
}
