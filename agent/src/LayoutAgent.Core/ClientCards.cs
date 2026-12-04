using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace LayoutAgent;

public sealed record ClientCard(string File, string Name, List<string> Names, List<string> Folders, string Text);

/// <summary>Client cards (brain\знания\клиенты\КЛИЕНТ.&lt;name&gt;.md): what past runs taught about one client. A card is picked
/// by the company in Bitrix, the client folder on the file server (&lt;drive&gt;:\&lt;folder&gt;\&lt;number&gt;) or a name in the form's
/// title, and goes whole into every call of the assistant (spec «обучение помощника», 22.10.2026).</summary>
public static class ClientCards
{
    const int MaxChars = 12000;
    static readonly object Lock = new();
    static readonly Dictionary<string, (DateTime At, ClientCard Card)> Cache = [];
    static readonly Dictionary<string, string> Logged = [];   // project → what was logged for it

    static List<ClientCard> All(string brainDir)
    {
        var dir = Path.Combine(brainDir, "знания", "клиенты");
        if (!Directory.Exists(dir)) return [];
        var list = new List<ClientCard>();
        lock (Lock)
            foreach (var f in Directory.GetFiles(dir, "КЛИЕНТ.*.md"))
            {
                var at = File.GetLastWriteTimeUtc(f);
                if (!Cache.TryGetValue(f, out var c) || c.At != at)
                {
                    var text = File.ReadAllText(f);
                    var name = Path.GetFileNameWithoutExtension(f)["КЛИЕНТ.".Length..];
                    Cache[f] = c = (at, new ClientCard(f, name, [name, .. HeaderList(text, "имена")], HeaderList(text, "папки"), text));
                }
                list.Add(c.Card);
            }
        return list;
    }

    // «имена: [a, b]» or a block of «- a» lines under «имена:» in the card's header
    static List<string> HeaderList(string text, string field)
    {
        var head = Regex.Match(text, @"\A---\s*\n([\s\S]*?)\n---");
        if (!head.Success) return [];
        var lines = head.Groups[1].Value.Split('\n');
        var res = new List<string>();
        for (int i = 0; i < lines.Length; i++)
        {
            var m = Regex.Match(lines[i], $@"^{Regex.Escape(field)}\s*:\s*(.*)$");
            if (!m.Success) continue;
            var rest = Regex.Replace(m.Groups[1].Value, @"\s+#.*$", "").Trim();
            if (rest.StartsWith('['))
                res.AddRange(rest.Trim('[', ']').Split(','));
            else
                for (int j = i + 1; j < lines.Length && Regex.IsMatch(lines[j], @"^\s+-\s*"); j++)
                    res.Add(Regex.Replace(lines[j], @"^\s+-\s*", ""));
        }
        return res.Select(s => s.Trim().Trim('"', '\'').Trim()).Where(s => s != "" && s != "…").ToList();
    }

    public static string Norm(string s)
    {
        s = s.ToLowerInvariant().Replace('ё', 'е');
        s = Regex.Replace(s, "[«»\"'“”„]", "");
        s = Regex.Replace(s, @"[^\p{L}\p{Nd}]+", " ");
        s = Regex.Replace(s, @"(^| )(ооо|ип|ао|пао|зао|оао)(?= |$)", " ");
        return Regex.Replace(s, @"\s+", " ").Trim();
    }

    /// <summary>The client folder of a project path: &lt;drive&gt;:\&lt;folder&gt;\&lt;number&gt; or \\server\fs\&lt;folder&gt;\…</summary>
    public static string FolderOf(string path)
    {
        var parts = path.Split('\n')[0].Trim().Trim('"').Split('\\', '/').Where(p => p != "").ToList();
        if (parts.Count < 2) return "";
        if (parts[0].Length == 2 && parts[0][1] == ':') return parts[1];
        int fs = parts.FindIndex(p => p.Equals("fs", StringComparison.OrdinalIgnoreCase));
        return fs >= 0 && fs + 1 < parts.Count ? parts[fs + 1] : "";
    }

    /// <summary>Cards of a project: a candidate equals a name, the folder equals a folder of the card, or a name of five
    /// letters or more stands as whole words in the form's title.</summary>
    public static List<ClientCard> Find(string brainDir, string client, string folder, string title)
    {
        var cand = new[] { client }.Select(Norm).Where(x => x != "").ToList();
        string fo = Norm(folder), ti = " " + Norm(title) + " ";
        return All(brainDir).Where(c =>
        {
            var names = c.Names.Select(Norm).Where(x => x != "").ToList();
            return cand.Any(names.Contains)
                || (fo != "" && (c.Folders.Select(Norm).Contains(fo) || names.Contains(fo)))
                || names.Any(n => n.Length >= 5 && ti.Contains(" " + n + " "));
        }).ToList();
    }

    /// <summary>Logs the pick once per project (again when it changes).</summary>
    public static void LogPick(string project, List<ClientCard> cards, Action<string> log)
    {
        var what = cards.Count == 0 ? "brain: карточки клиента нет" : $"brain: клиент «{string.Join("», «", cards.Select(c => c.Name))}» → {string.Join(", ", cards.Select(c => Path.GetFileName(c.File)))}";
        lock (Lock)
        {
            if (Logged.TryGetValue(project, out var was) && was == what) return;
            Logged[project] = what;
        }
        log($"{what} ({project}{(cards.Count > 1 ? ", совпало несколько карточек" : "")})");
    }

    /// <summary>The prompt block: every card whole (cut at 12 000 characters), or one line when there is none.</summary>
    public static string Block(IEnumerable<ClientCard> cards)
    {
        var list = cards.DistinctBy(c => c.File).ToList();
        if (list.Count == 0) return "\n\n# Карточка клиента: нет\n";
        var sb = new StringBuilder();
        foreach (var c in list)
            sb.Append($"\n\n# Карточка клиента «{c.Name}» (особенности этого клиента: пункты [Д] главнее общих правил, [Н] — наблюдения, при расхождении «Проверить»)\n")
              .Append(c.Text.Length > MaxChars ? c.Text[..MaxChars] + "\n…" : c.Text).Append('\n');
        return sb.ToString();
    }

    /// <summary>Changes when a card of the project changes: part of the registry assistant's hash of a project.</summary>
    public static string Hash(IEnumerable<ClientCard> cards) =>
        Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(string.Join("|", cards.OrderBy(c => c.File).Select(c => c.Text))))).ToLowerInvariant()[..12];
}
