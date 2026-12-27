using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Apex.Core.Language;

/// <summary>
/// Translates text where it is shown. The code, the log and saved data stay in English, and ar.txt pairs each English text with its Arabic one.
/// Texts with changing parts are stored with {0}, {1}; the parts are recognised in the finished sentence and translated in turn.
/// </summary>
public static class Lang
{
    sealed record Template(string Key, Regex Match, string Arabic, int Weight);
    static readonly Lazy<(Dictionary<string, string> Exact, Template[] Templates)> Table = new(Load);
    const char Mark = '\u200E'; // invisible left-to-right letter; around a stretch it keeps "7 ms" from turning into "ms 7". WPF ignores the embedding marks

    const char Turn = '\u200F'; // its right-to-left counterpart, so a comma between two such stretches follows the Arabic order

    public static bool Arabic { get; private set; }
    /// <param name="choice">"ar", "en", or anything else for the language of Windows.</param>
    public static void Use(string? choice) => Arabic = choice is "ar" or "en" ? choice == "ar" : CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar";

    /// <summary>When set, collects English texts that had no translation. Used by the page test.</summary>
    public static HashSet<string>? Missing { get; set; }

    /// <summary>Every pair in ar.txt.</summary>
    public static IEnumerable<(string English, string Arabic)> Pairs()
    {
        using var r = new StreamReader(typeof(Lang).Assembly.GetManifestResourceStream("ar.txt")!, Encoding.UTF8);
        while (r.ReadLine() is { } line)
        {
            var tab = line.IndexOf('\t'); if (tab < 0) continue;
            yield return (line[..tab].Replace("\\n", "\n"), line[(tab + 1)..].Replace("\\n", "\n"));
        }
    }

    static (Dictionary<string, string>, Template[]) Load()
    {
        var exact = new Dictionary<string, string>(); var all = new List<Template>();
        foreach (var (en, ar) in Pairs())
        {
            var parts = Regex.Split(en, @"\{\d+\}"); if (parts.Length == 1) { exact[en] = ar; continue; }
            all.Add(new(parts.MaxBy(p => p.Length)!, new("^" + string.Join("(.*?)", parts.Select(Regex.Escape)) + "$", RegexOptions.Singleline | RegexOptions.CultureInvariant), ar, parts.Sum(p => p.Length)));
        }
        return (exact, [.. all.OrderByDescending(t => t.Weight)]);
    }

    /// <summary>The text in the chosen language, ready to show. Text without a translation comes back as it was.</summary>
    public static string T(string? s) => !Arabic || string.IsNullOrEmpty(s) ? s ?? "" : Direct(Translate(s, true));
    /// <summary>The same without direction marks, for screen readers and window titles.</summary>
    public static string Plain(string? s) => !Arabic || string.IsNullOrEmpty(s) ? s ?? "" : Translate(s, true);

    static string? Exact(string s)
    {
        var e = Table.Value.Exact; if (e.TryGetValue(s, out var ar)) return ar;
        if (s.EndsWith('.')) return e.TryGetValue(s[..^1], out ar) ? ar + "." : null;
        return e.TryGetValue(s + ".", out ar) ? ar.TrimEnd('.') : null;
    }

    static string Translate(string s, bool top)
    {
        var core = s.Trim(); if (!core.Any(char.IsAsciiLetter)) return s;
        var r = Find(core); if (r is null) { if (top) lock (Table) Missing?.Add(s); return s; }
        var at = s.IndexOf(core, StringComparison.Ordinal); return s[..at] + r + s[(at + core.Length)..];
    }

    static string? Find(string s)
    {
        if (Exact(s) is { } known) return known;
        if (Match(s, false) is { } whole) return whole;
        // "Large Send Offload (IPv4) (Ethernet)": the last bracket is often a name added to a known text.
        if (s.EndsWith(')') && s.LastIndexOf(" (", StringComparison.Ordinal) is > 0 and var at && Find(s[..at]) is { } head) return head + " (" + Translate(s[(at + 2)..^1], false) + ")";
        // Several texts joined together: lines, sentences, then "name: value" and lists.
        foreach (var (by, with) in new[] { ("\n", "\n"), (". ", ". "), (": ", ": "), ("  ", "  "), (", ", "، "), (" (", " (") })
        {
            if (!s.Contains(by, StringComparison.Ordinal)) continue;
            var parts = s.Split(by); var done = parts.Select(p => Translate(p, false)).ToArray(); if (!done.SequenceEqual(parts)) return string.Join(with, done);
        }
        return Match(s, true) ?? (s.EndsWith(')') && !s.Contains('(') && Find(s[..^1]) is { } inner ? inner + ")" : null);
    }

    /// <param name="vague">Tries the texts whose fixed part is a single short word, such as "{0} of {1}", which could also match by accident.</param>
    static string? Match(string s, bool vague)
    {
        foreach (var t in Table.Value.Templates)
        {
            if (t.Key.Trim().Length <= 2 != vague || !s.Contains(t.Key, StringComparison.Ordinal) || t.Match.Match(s) is not { Success: true } m) continue;
            return Regex.Replace(t.Arabic, @"\{(\d+)\}", x => Translate(m.Groups[int.Parse(x.Groups[1].Value, CultureInfo.InvariantCulture) + 1].Value, false));
        }
        return null;
    }

    static bool IsArabic(char c) => c is >= '\u0600' and <= '\u06FF';
    static bool Latin(char c) => c is >= ' ' and < '\u007F' or '\u00B0' or '\u00B7';

    /// <summary>Keeps numbers with units, paths and names in reading order inside Arabic text.</summary>
    static string Direct(string s)
    {
        if (s.Contains(Mark)) return s;
        if (!s.Any(IsArabic)) return !s.Any(char.IsAsciiLetterOrDigit) ? s : string.Join('\n', s.Split('\n').Select(l => l.Length == 0 ? l : Mark + l + Mark));
        var o = new StringBuilder(s.Length + 16);
        for (var i = 0; i < s.Length;)
        {
            var next = i + 1 < s.Length && char.IsAsciiLetterOrDigit(s[i + 1]);
            if (!char.IsAsciiLetterOrDigit(s[i]) && !(next && s[i] is '+' or '-' or '#' or '\\' or '.' && next)) { o.Append(s[i++]); continue; }
            int last = i, open = 0;
            for (var j = i; j < s.Length && Latin(s[j]); j++)
            {
                if (s[j] == '(') open++; else if (s[j] == ')' && --open < 0) break;
                if (char.IsAsciiLetterOrDigit(s[j]) || s[j] is '%' or '\u00B0' or '+' or '\\' or ')') last = j;
            }
            var run = s[i..(last + 1)];
            // A bracket that closes after Arabic text belongs to the Arabic text.
            if (run.Count(c => c == '(') > run.Count(c => c == ')')) { var cut = run[..run.LastIndexOf('(')].TrimEnd(); run = cut.Length > 0 ? cut : s[i..(i + 1)]; }
            if (run.Length > 1) o.Append(Turn).Append(Mark).Append(run).Append(Mark).Append(Turn); else o.Append(run);
            i += run.Length;
        }
        return o.ToString();
    }
}
