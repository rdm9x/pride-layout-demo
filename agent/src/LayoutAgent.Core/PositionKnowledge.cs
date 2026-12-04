using System.Text;

namespace LayoutAgent;

/// <summary>
/// The slice of the production graph a position needs. brain\знания\ is the assistant's package of the production graph
/// (same nodes and YAML headers: МАТЕРИАЛ., ВИД., НАНЕСЕНИЕ., СПОСОБ., СТАНОК., ПРАВИЛО., КЛИЕНТ. …). Before a call the code puts
/// into the prompt the nodes the position names (material, kind, application, print method, machines), so Claude needs no
/// search for them; everything else stays reachable through Grep/Read, because the folder is given to Claude with --add-dir.
/// </summary>
/// <remarks>
/// Extracted from <c>Assistant.Knowledge</c> of the private agent. There it reads columns of the order form
/// (E, F, H, I, S, T); here the same columns come as named fields of <see cref="PositionFields"/>.
/// </remarks>
public static class PositionKnowledge
{
    /// <summary>What a position of the form says about itself, in the words of the graph's dictionary.</summary>
    public sealed record PositionFields(string Material = "", string Kind = "", string Application = "", string Method = "",
                                        string PrintMachine = "", string CutMachine = "");

    /// <summary>The nodes picked for the position: exact node name, a name containing the value («Iecho TK4S 3516»), or the value
    /// among the node's aliases («Плоттер Mimaki»).</summary>
    public static List<string> Pick(string brainDir, PositionFields f)
    {
        var dir = Path.Combine(brainDir, "знания");
        if (!Directory.Exists(dir)) return [];
        var files = Directory.EnumerateFiles(dir, "*.md", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.Ordinal).ToList();
        var picked = new List<string>();
        foreach (var (v0, prefix) in new[] { (f.Material, "МАТЕРИАЛ."), (f.Kind, "ВИД."), (f.Application, "НАНЕСЕНИЕ."), (f.Method, "СПОСОБ."),
                                             (f.PrintMachine, "СТАНОК."), (f.CutMachine, "СТАНОК.") })
        {
            string v = v0.Trim();
            if (v == "" || v.Equals("нет", StringComparison.OrdinalIgnoreCase)) continue;
            var mine = files.Where(p => Path.GetFileName(p).StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList();
            var hit = mine.FirstOrDefault(p => Path.GetFileNameWithoutExtension(p).Equals(prefix + v, StringComparison.OrdinalIgnoreCase))
                   ?? mine.FirstOrDefault(p => Path.GetFileNameWithoutExtension(p).Contains(v, StringComparison.OrdinalIgnoreCase))
                   ?? mine.FirstOrDefault(p => File.ReadAllText(p).Contains("- " + v, StringComparison.OrdinalIgnoreCase));
            if (hit != null && !picked.Contains(hit)) picked.Add(hit);
        }
        return picked;
    }

    /// <summary>The prompt block: the general rules (digest first), then the position's nodes, each cut at 6 000 characters.</summary>
    public static string Block(string brainDir, PositionFields f)
    {
        var sb = new StringBuilder(LayoutRules.Block(brainDir, all: true));
        sb.Append("\n# Знания позиции (папка знания\\: ГРАФ для верстки; остальное ищи там через Grep/Read)\n");
        foreach (var p in Pick(brainDir, f))
        {
            var t = File.ReadAllText(p);
            sb.Append($"\n## {Path.GetFileNameWithoutExtension(p)}\n{(t.Length > 6000 ? t[..6000] + "\n…" : t)}\n");
        }
        return sb.ToString();
    }
}
