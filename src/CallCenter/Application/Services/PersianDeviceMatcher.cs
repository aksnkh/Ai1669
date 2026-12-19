using CallCenter.Application.Abstractions;

namespace CallCenter.Application.Services;

public static class PersianDeviceMatcher
{
    private static readonly string[] Endings = ["مونه", "مون", "مه", "م", "ه"];

    private static string Key(string name) => PersianCityMatcher.Normalize(name).Replace(" ", "");

    public static IEnumerable<string> Vocabulary(DeviceCoverage[] catalog) =>
        catalog.SelectMany(d => new[] { d.Name, ShortName(d.Name) }).Distinct();

    private static string ShortName(string name)
    {
        var key = Key(name);
        return key is "ماشینظرفشویی" or "ماشینلباسشویی" ? key[5..] : name;
    }

    private static string SoundKey(string value)
    {
        var key = Key(value).Replace('ذ', 'ز').Replace('ض', 'ز').Replace('ظ', 'ز')
            .Replace('ث', 'س').Replace('ص', 'س').Replace('ط', 'ت');
        return key.EndsWith("شویی", StringComparison.Ordinal) ? key[..^1] : key;
    }

    // Only suggest a unique close catalog entry. Never use similarity to decide coverage.
    public static DeviceCoverage? Suggest(string text, DeviceCoverage[] catalog)
    {
        var phrase = PersianCityMatcher.Normalize(text);
        if (phrase.Length is < 4 or > 100 || phrase.Contains(" و ")) return null;
        foreach (var suffix in new[] { " دارم", " خراب شده", " هست", " است" })
            if (phrase.EndsWith(suffix, StringComparison.Ordinal))
            {
                phrase = phrase[..^suffix.Length];
                break;
            }
        var spoken = SoundKey(phrase);
        if (spoken.Length < 4) return null;
        var candidates = catalog.Where(d =>
            Close(spoken, SoundKey(d.Name)) || Close(spoken, SoundKey(ShortName(d.Name))))
            .Take(2).ToArray();
        return candidates.Length == 1 ? candidates[0] : null;
    }

    private static bool Close(string spoken, string name)
    {
        if (name.Length < 4 || Math.Abs(spoken.Length - name.Length) > 1) return false;
        int i = 0, j = 0, errors = 0;
        while (i < spoken.Length && j < name.Length)
        {
            if (spoken[i] == name[j]) { i++; j++; continue; }
            if (++errors > 1) return false;
            if (spoken.Length >= name.Length) i++;
            if (name.Length >= spoken.Length) j++;
        }
        return errors + spoken.Length - i + name.Length - j <= 1;
    }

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
