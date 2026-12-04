using System.Text;
using System.Text.RegularExpressions;

namespace LayoutAgent;

/// <summary>General rules (brain\знания\правила_верстки and правила) for every assistant step, so a project with no client card still
/// follows them (the technologist, 26.10.2026: a new client gets the general layout rules). The graph marks a rule «общее: да|нет» in its header.</summary>
public static class LayoutRules
{
    // vision and the sheet check get only this core in full, the other general rules as a list (coordinator 26.10.2026: ~116 KB is too much there)
    static readonly string[] Core =
    [
        "ПРАВИЛО.Верстка Решения технолога",
        "ПРАВИЛО.Верстка Область верстки",
        "ПРАВИЛО.Верстка Нет контура реза",
        "ПРАВИЛО.Верстка Поля и зазоры по резу",
        "ПРАВИЛО.Верстка Контур Hexachrome Yellow",
    ];

    public static string[] Dirs(string brainDir) => [Path.Combine(brainDir, "знания", "правила_верстки"), Path.Combine(brainDir, "знания", "правила")];

    /// <summary>Rules in full, then the rest as a list with their one-line summaries to open when needed.
    /// <paramref name="all"/>: every «общее: да» rule in full (разбор, реестр); otherwise only the core (зрение, проверка).</summary>
    public static string Block(string brainDir, bool all)
    {
        var files = Dirs(brainDir).Where(Directory.Exists)
            .SelectMany(d => Directory.EnumerateFiles(d, "ПРАВИЛО.*.md").OrderBy(p => p, StringComparer.OrdinalIgnoreCase)).ToList();
        if (files.Count == 0) return "";
        string Name(string p) => Path.GetFileNameWithoutExtension(p);
        var heads = files.ToDictionary(p => p, Head);
        bool General(string p) => Regex.IsMatch(heads[p], @"^общее:\s*да\b", RegexOptions.Multiline | RegexOptions.IgnoreCase);
        bool InCore(string p) => Core.Contains(Name(p), StringComparer.OrdinalIgnoreCase);
        // service rules of the graph (passport «проходы: []») are for the graph itself, not for a pass: listed only
        bool Service(string p) => Regex.IsMatch(heads[p], @"^проходы:\s*\[\s*\]", RegexOptions.Multiline);
        var full = files.Where(p => !Service(p) && (all ? General(p) || InCore(p) : InCore(p))).OrderBy(p => Name(p).Contains("Решения") ? 0 : 1).ToList();

        var sb = new StringBuilder();
        // the digest of the technologist's rules goes first in every pass (audit 27.10.2026 §3.7)
        var digest = Path.Combine(brainDir, "СВОД.md");
        if (File.Exists(digest)) sb.Append("\n\n# Свод правил\n").Append(File.ReadAllText(digest)).Append('\n');
        sb.Append("\n\n# Общие правила (для всех клиентов; пункты карточки клиента главнее их)\n");
        foreach (var p in full) sb.Append($"\n## {Name(p)}\n{File.ReadAllText(p)}\n");
        var rest = files.Except(full).Where(p => !Service(p)).OrderBy(p => General(p) ? 0 : 1).ToList();
        if (rest.Count > 0)
        {
            sb.Append($"\n# Остальные правила (файлы в {string.Join(" и ", Dirs(brainDir))}; открывай нужное через Read)\n");
            foreach (var p in rest)
            {
                var m = Regex.Match(heads[p], @"описание_короткое:\s*\|?\s*\n?\s*(.+)");
                sb.Append($"- {Name(p)}{(General(p) ? " (общее)" : "")}: {(m.Success ? m.Groups[1].Value.Trim() : "")}\n");
            }
        }
        return sb.ToString();
    }

    // the YAML header of a rule file
    static string Head(string path)
    {
        var t = File.ReadAllText(path);
        var end = t.IndexOf("\n---", 4, StringComparison.Ordinal);
        return end > 0 ? t[..end] : t.Length > 1500 ? t[..1500] : t;
    }
}
