using CallCenter.Application.Abstractions;

namespace CallCenter.Application.Services;

public static class PersianDeviceMatcher
{
    private static readonly string[] Endings = ["مونه", "مون", "مه", "م", "ه"];

    private static string Key(string name) => PersianCityMatcher.Normalize(name).Replace(" ", "");

    // Match whole words, allowing "لباس شویی" and "لباسشویی" to share a key.
    // Prefer the longest match at each position, preserving ambiguity across devices.
    public static DeviceCoverage[] Find(string text, DeviceCoverage[] devices)
    {
        var words = PersianCityMatcher.Normalize(text).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var names = devices.ToLookup(d => Key(d.Name), StringComparer.OrdinalIgnoreCase);
        IEnumerable<DeviceCoverage> Lookup(string key)
        {
            if (names.Contains(key)) return names[key];
            // Only expand a short name if the catalog has no exact entry.
            if (key is "لباسشویی" or "ظرفشویی") return names["ماشین" + key];
            return [];
        }
        var found = new HashSet<DeviceCoverage>();
        for (int i = 0; i < words.Length; i++)
        {
            string key = "";
            int last = -1;
            DeviceCoverage[] best = [];
            for (int j = i; j < words.Length && key.Length <= 80; j++)
            {
                key += words[j];
                var matches = Lookup(key);
                foreach (var ending in Endings)
                {
                    if (matches.Any()) break;
                    if (key.Length >= ending.Length + 3 && key.EndsWith(ending, StringComparison.Ordinal))
                        matches = Lookup(key[..^ending.Length]);
                }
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
