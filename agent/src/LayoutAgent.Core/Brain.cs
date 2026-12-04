using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;

namespace LayoutAgent;

/// <summary>Claude through the Claude Code command line on this PC, under the account it is signed in with
/// (a subscription, no API key). One call = `claude -p` with the prompt on stdin and a JSON schema for the answer.
/// Claude may only read files (Read, Glob, Grep): the knowledge folder, previews and the folders given per call.</summary>
public sealed class Brain
{
    readonly string _exe;
    readonly string _dir;          // working folder: brain\ with the instructions and знания\
    readonly AssistantSettings _s;
    readonly Action<string> _log;

    public string Dir => _dir;

    Brain(string exe, string dir, AssistantSettings s, Action<string> log) { _exe = exe; _dir = dir; _s = s; _log = log; }

    /// <summary>null when Claude Code is not found (the assistant then works without the brain).</summary>
    public static Brain? Create(string dir, AssistantSettings s, Action<string> log)
    {
        var exe = Find(s.ClaudePath);
        if (exe == null) { log("brain: claude.exe не найден (PATH, %USERPROFILE%\\.local\\bin), разбор и проверка выключены"); return null; }
        Directory.CreateDirectory(dir);
        log($"brain: {exe}, model {s.Model}, folder {dir}");
        return new Brain(exe, dir, s, log);
    }

    static string? Find(string configured)
    {
        if (configured != "") return File.Exists(configured) ? configured : null;
        var names = OperatingSystem.IsWindows() ? new[] { "claude.exe" } : ["claude"];
        foreach (var d in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
            foreach (var n in names)
                try { var p = Path.Combine(d.Trim('"'), n); if (File.Exists(p)) return p; } catch { }
        var local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "bin", names[0]);
        return File.Exists(local) ? local : null;
    }

    /// <summary>Runs one request and returns the structured answer (it follows <paramref name="schema"/>).</summary>
    // the account's usage limit (28.10.2026: every pass kept calling while the limit lasted): calls wait 5 → 15 → 30 min
    static DateTime _pausedUntil;
    static int _limitHits;
    public static DateTime? PausedUntil => DateTime.Now < _pausedUntil ? _pausedUntil : null;
    /// <summary>While the calls wait, the passes leave at once: no sheet reads, no renders, no log line per project.</summary>
    public static bool Paused => PausedUntil != null;
    public static Action<string>? OnLimit { get; set; }

    public async Task<JsonNode> AskAsync(string prompt, string schema, IEnumerable<string> readDirs, string label)
    {
        if (PausedUntil is DateTime until) throw new InvalidOperationException($"помощник недоступен (лимит), пауза до {until:HH:mm}");
        try
        {
            var res = await AskOnceAsync(prompt, schema, readDirs, label);
            if (_limitHits > 0) { _log("brain: помощник снова отвечает"); OnLimit?.Invoke("✅ Помощник снова работает."); }
            _limitHits = 0;
            return res;
        }
        // 30.10–05.11.2026 an unpaid subscription and an unreachable organization did not match: every project of every pass failed
        // on its own (1649 log lines a day, the folder pass rendered the layouts each time); they pause all calls the same way
        catch (InvalidOperationException ex) when (System.Text.RegularExpressions.Regex.IsMatch(ex.Message,
            @"limit|resets|usage|payment|billing|subscription|past due|organization'?s settings|reach Anthropic|network proxy|credit balance",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase))
        {
            int[] steps = [5, 15, 30, 60];
            _pausedUntil = DateTime.Now.AddMinutes(steps[Math.Min(_limitHits, steps.Length - 1)]);
            if (_limitHits++ == 0) OnLimit?.Invoke($"⚠️ Помощник недоступен ({(ex.Message.Length > 200 ? ex.Message[..200] : ex.Message)}). Разбор и ответы менеджерам ждут, пробую снова в {_pausedUntil:HH:mm}, напишу, когда заработает.");
            _log($"brain: лимит, пауза вызовов до {_pausedUntil:HH:mm}");
            throw;
        }
    }

    /// <summary>A prompt may carry this line: what is before it is the same for every call (goes into the system prompt).</summary>
    public const string StableEnd = "\n<!-- конец общей части -->\n";

    async Task<JsonNode> AskOnceAsync(string prompt, string schema, IEnumerable<string> readDirs, string label)
    {
        var psi = new ProcessStartInfo(_exe)
        {
            WorkingDirectory = _dir, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in new[]
                 {
                     "-p", "--output-format", "json", "--model", _s.Model, "--json-schema", schema,
                     "--tools", "Read,Glob,Grep", "--allowedTools", "Read,Glob,Grep", "--permission-mode", "dontAsk",
                     "--no-session-persistence", "--strict-mcp-config",
                 })
            psi.ArgumentList.Add(a);
        foreach (var d in readDirs.Where(d => d != "" && Directory.Exists(d)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            psi.ArgumentList.Add("--add-dir");
            psi.ArgumentList.Add(d);
        }
        // the part that is the same for every project (instruction, rules, lists) goes into the system prompt, the project after it
        // in the message: the system prompt is cached and read back by the next call instead of written again (product thread
        // 28.10.2026: 6.7M cache tokens written against 3.6M read); the per-run sections (folders) move into the message too
        string? stableFile = null;
        if (prompt.IndexOf(StableEnd, StringComparison.Ordinal) is int cut && cut > 0)
        {
            var stable = prompt[..cut];
            prompt = prompt[(cut + StableEnd.Length)..];
            stableFile = Path.Combine(Path.GetTempPath(), "la_stable_" + Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(Encoding.UTF8.GetBytes(stable)))[..16] + ".md");
            if (!File.Exists(stableFile)) File.WriteAllText(stableFile, stable, new UTF8Encoding(false));
            psi.ArgumentList.Add("--append-system-prompt-file");
            psi.ArgumentList.Add(stableFile);
            psi.ArgumentList.Add("--exclude-dynamic-system-prompt-sections");
        }
        // the subscription of the signed-in account, never a key from the environment
        psi.Environment.Remove("ANTHROPIC_API_KEY");
        psi.Environment.Remove("ANTHROPIC_AUTH_TOKEN");

        var sw = Stopwatch.StartNew();
        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("claude не запустился");
        var stdout = proc.StandardOutput.ReadToEndAsync();
        var stderr = proc.StandardError.ReadToEndAsync();
        await proc.StandardInput.WriteAsync(prompt);
        proc.StandardInput.Close();
        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(Math.Max(1, _s.BrainTimeoutMinutes)));
        try { await proc.WaitForExitAsync(cts.Token); }
        catch (OperationCanceledException)
        {
            try { proc.Kill(true); } catch { }
            throw new TimeoutException($"Claude не ответил за {_s.BrainTimeoutMinutes} мин");
        }
        var outText = await stdout;
        var errText = (await stderr).Trim();
        JsonNode? j = null;
        try { j = JsonNode.Parse(outText); } catch { }
        if (j == null || (bool?)j["is_error"] == true)
        {
            var why = (string?)j?["result"] ?? (errText != "" ? errText : outText);
            Usage(label, j, sw.Elapsed, false);
            throw new InvalidOperationException($"Claude: {(why.Length > 300 ? why[..300] : why)}");
        }
        var answer = j["structured_output"] ?? TryParse((string?)j["result"]);
        Usage(label, j, sw.Elapsed, answer != null);
        if (answer == null) throw new InvalidOperationException("Claude ответил не по схеме");
        _log($"  brain {label}: {sw.Elapsed.TotalSeconds:F0} s, turns {j["num_turns"]}");
        return answer.DeepClone();
    }

    static readonly object UsageLock = new();
    public static string UsageDir { get; set; } = Path.Combine(AppContext.BaseDirectory, "logs");

    /// <summary>One line per call in agent\logs\usage-&lt;date&gt;.csv (the technologist, 28.10.2026: what the assistant really costs): time,
    /// project, step, model, tokens in / out / cache written / cache read, cost in USD, seconds, success.</summary>
    void Usage(string label, JsonNode? j, TimeSpan took, bool ok)
    {
        try
        {
            string step = label switch
            {
                var l when l.StartsWith("регрессия") => "регрессия",
                var l when l.StartsWith("ответ менеджера") => "ответ_менеджера",
                var l when l.StartsWith("зрение") => "зрение",
                var l when l.StartsWith("check") => "проверка",
                var l when l.StartsWith("уроки") => "уроки",
                var l when l.StartsWith("макеты папки") => "папка",
                var l when l.StartsWith("чат") || l.StartsWith("окно") => "окно",
                var l when l.StartsWith("review") || l.StartsWith("разбор") => "разбор",
                var l when System.Text.RegularExpressions.Regex.IsMatch(l, @"^P-\d+") => "реестр",
                _ => "другое",
            };
            var project = System.Text.RegularExpressions.Regex.Match(label, @"P-\d+").Value;
            var u = j?["usage"];
            string N(string k) => u?[k]?.ToString() ?? "";
            string cost = j?["total_cost_usd"] is JsonNode c ? ((double)c).ToString("0.######", System.Globalization.CultureInfo.InvariantCulture) : "";
            var dir = UsageDir;
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, $"usage-{DateTime.Now:yyyy-MM-dd}.csv");
            // the model the alias resolved to (coordinator 28.10.2026: «sonnet» is claude-sonnet-5-5 now); the CLI prices by it
            var model = (j?["modelUsage"] as JsonObject)?.Select(kv => kv.Key).FirstOrDefault() ?? _s.Model;
            var line = string.Join(";", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"), project, step, model, N("input_tokens"), N("output_tokens"),
                N("cache_creation_input_tokens"), N("cache_read_input_tokens"), cost, took.TotalSeconds.ToString("0", System.Globalization.CultureInfo.InvariantCulture),
                ok ? "1" : "0", "\"" + label.Replace("\"", "'") + "\"");
            lock (UsageLock)
            {
                if (!File.Exists(file)) File.WriteAllText(file, "время;проект;шаг;модель;вход;выход;кэш_запись;кэш_чтение;usd;сек;успех;метка\n", new UTF8Encoding(true));
                File.AppendAllText(file, line + "\n", new UTF8Encoding(false));
            }
        }
        catch { }
    }

    static JsonNode? TryParse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        int a = text.IndexOf('{'), b = text.LastIndexOf('}');
        if (a < 0 || b <= a) return null;
        try { return JsonNode.Parse(text[a..(b + 1)]); } catch { return null; }
    }
}

/// <summary>The settings of the private agent's assistant that <see cref="Brain"/> reads (the rest — Telegram, rounds of
/// questions — stay there).</summary>
public sealed class AssistantSettings
{
    public string ClaudePath { get; set; } = "";             // empty: claude on PATH or in ~/.local/bin
    public string Model { get; set; } = "sonnet";
    public double BrainTimeoutMinutes { get; set; } = 5;
}
