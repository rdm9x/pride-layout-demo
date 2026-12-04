namespace LayoutAgent;

/// <summary>Which positions share a sheet, and how the sheet's files are named.</summary>
/// <remarks>From WindowServer.GroupKey and the job builder of Program.cs in the private agent.</remarks>
public static class Grouping
{
    /// <summary>The fields a group of the printer's window is made of: positions with equal values go onto one set of sheets.
    /// Lamination / mounting is part of the key, so different boards or laminations never share a sheet, inside a project
    /// and between projects.</summary>
    public static readonly string[] Fields = ["material", "thick", "roll", "method", "printer", "cut", "cutter", "finish"];

    public static string GroupKey(IReadOnlyDictionary<string, string> f) =>
        string.Join("|", Fields.Select(k => f.TryGetValue(k, out var v) ? v ?? "" : ""));

    /// <summary>«(AI)_&lt;projects&gt;_&lt;clients&gt;_&lt;material&gt;[ на &lt;board&gt; | + &lt;lamination&gt;]»: «(AI)» tells the shop the file was
    /// made by the agent, not by a layout artist; the board or lamination is in the name, because two sheets of one material for
    /// different boards share a folder. The job script adds «_Макет A,B(3шт)_&lt;W&gt;х&lt;L&gt;» per sheet.</summary>
    public static string OutputName(IEnumerable<string> projects, IEnumerable<string> clients, string material, string mount)
    {
        string mountTag = mount == "" ? "" : mount.StartsWith("Накатка на ", StringComparison.OrdinalIgnoreCase)
            ? " на " + mount["Накатка на ".Length..] : " + " + char.ToLower(mount[0]) + mount[1..];   // «+ ламинация матовая»
        string safe(string s) => string.Concat(s.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) || ch is '\\' or ':' or '*' or '?' or '"' or '<' or '>' or '|' ? '_' : ch)).Trim();
        return safe("(AI)_" + string.Join("_", new[] { string.Join("+", projects.Distinct()), string.Join("+", clients.Where(c => c != "").Distinct()), material + mountTag }.Where(x => x != "")));
    }
}
