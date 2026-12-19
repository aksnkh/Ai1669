using CallCenter.Application.Abstractions;

namespace CallCenter.Application.Services;

public static class PersianDeviceMatcher
{
    // Match whole words, allowing "لباس شویی" and "لباسشویی" to share a key.
    // Prefer the longest match at each position, preserving ambiguity across devices.
    public static DeviceCoverage[] Find(string text, DeviceCoverage[] devices)
    {
        var words = PersianCityMatcher.Normalize(text).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var names = devices.ToLookup(d => PersianCityMatcher.Normalize(d.Name).Replace(" ", ""),
            StringComparer.OrdinalIgnoreCase);
        var found = new HashSet<DeviceCoverage>();
        for (int i = 0; i < words.Length; i++)
        {
            string key = "";
            int last = -1;
            DeviceCoverage[] best = [];
            for (int j = i; j < words.Length && key.Length <= 80; j++)
            {
                key += words[j];
                var matches = names[key];
                if (!matches.Any() && key.Length > 2 && key[^1] is 'م' or 'ه')
                    matches = names[key[..^1]];
                if (!matches.Any()) continue;
                best = matches.ToArray();
                last = j;
            }
            if (last < 0) continue;
            found.UnionWith(best);
            if (found.Count > 1) break;
            i = last;
        }
        return found.ToArray();
    }
}
