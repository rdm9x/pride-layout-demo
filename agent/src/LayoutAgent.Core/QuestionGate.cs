using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace LayoutAgent;

/// <summary>
/// «Шлюз» before a question to a person (the technologist, 27.10.2026: «сначала правила, регламенты, потом работа, и потом
/// только вопросы»). The table of the gate lives in brain\шлюз.md, written for people; the code reads three things from it:
/// «kind → required sources», «kind → who answers» and the words a person must not see. A question or «Проверить» that skips a
/// source the task gave, breaks the text and button rules or quotes numbers that are not in the task goes back to Claude once
/// with «# Шлюз не пропустил».
/// </summary>
/// <remarks>
/// Extracted from <c>LayoutRegistry</c> (RegistryBrain.cs of the private agent) without changes to the logic: the only
/// difference is that the gate is a class of its own here and takes the brain folder in the constructor.
/// </remarks>
public sealed class QuestionGate
{
    readonly string _brainDir;
    readonly Action<string> _log;

    public QuestionGate(string brainDir, Action<string>? log = null) { _brainDir = brainDir; _log = log ?? (_ => { }); }

    /// <summary>The answer schema of the registry review (one object per position of the project).</summary>
    public const string Schema = """
    {"type":"object","properties":{"positions":{"type":"array","items":{"type":"object","properties":{
      "key":{"type":"string"},"product":{"type":"string"},"understood":{"type":"string"},
      "signal":{"type":"string","enum":["","Проверить","Вопрос"]},"check":{"type":"string"},
      "material":{"type":"string"},"thickness":{"type":"string"},"method":{"type":"string"},"print_machine":{"type":"string"},
      "cut":{"type":"string"},"cut_machine":{"type":"string"},"lamination":{"type":"string"},"roll_width":{"type":"string"},"application":{"type":"string","enum":["","снаружи","изнутри"]},
      "unsure":{"type":"array","items":{"type":"string"}},
      "options":{"type":"array","items":{"type":"string"}},
      "checked":{"type":"object","additionalProperties":{"type":"string"}},
      "checked_short":{"type":"string"},
      "quotes":{"type":"array","items":{"type":"object","properties":{"источник":{"type":"string"},"цитата":{"type":"string"}},"required":["источник","цитата"]}},
      "question_kind":{"type":"string","enum":["","файл","размер","тираж","материал","рез","станок","содержимое","заказ","уже_сверстано","другое"]},
      "question_to":{"type":"string","enum":["","менеджер","печатник"]},
      "variants":{"type":"array","items":{"type":"object","properties":{"file":{"type":"string"},"qty":{"type":"integer"},"page":{"type":"integer"},"object":{"type":"string"}},"required":["file","qty"]}}},
      "required":["key","product","understood","signal","check","material","method","print_machine","cut","cut_machine","unsure","options","checked","checked_short"]}}},
     "required":["positions"]}
    """;

    /// <summary>One task to the assistant with the gate: a question or «Проверить» that fails the gate goes back once with
    /// «# Шлюз не пропустил». Answers reach <paramref name="final"/> only once the gate is through. Returns what still fails.</summary>
    public async Task<List<(string Key, List<string> Miss)>> AskGatedAsync(Brain brain, string project, string prompt, List<string> dirs,
        List<string> keys, Func<string, bool> hasNote, Dictionary<string, JsonNode> final)
    {
        // the chunk's answers reach the caller only once the gate is through (tests 28.10.2026 №55: a failed re-ask left the
        // first, unchecked answers to be written)
        var answers = new Dictionary<string, JsonNode>();
        var res = await AskGatedCoreAsync(brain, project, prompt, dirs, keys, hasNote, answers);
        foreach (var (k, v) in answers) final[k] = v;
        return res;
    }

    async Task<List<(string Key, List<string> Miss)>> AskGatedCoreAsync(Brain brain, string project, string prompt, List<string> dirs,
        List<string> keys, Func<string, bool> hasNote, Dictionary<string, JsonNode> answers)
    {
        var j = await brain.AskAsync(prompt, Schema, dirs, $"{project} ({keys.Count} поз.)");
        foreach (var a in j["positions"] as JsonArray ?? [])
            if ((string?)a?["key"] is string k) answers[k] = a!;
        var given = Sources(prompt);
        List<(string Key, List<string> Miss)> Check() => [.. keys.Where(answers.ContainsKey).Select(k => (Key: k, Miss: Skipped(answers[k], given, hasNote(k), prompt))).Where(x => x.Miss.Count > 0)];
        var skipped = Check();
        if (skipped.Count == 0) { DropNobodysQuestions(project, answers); return []; }
        _log($"реестр: помощник {project}: вопрос без проверки источников ({string.Join("; ", skipped.Select(x => $"{x.Key}: {string.Join(",", x.Miss)}"))}), переспрашиваю");
        var j2 = await brain.AskAsync(ReAsk(prompt, skipped), Schema, dirs, $"{project} ({keys.Count} поз., переспрос)");
        foreach (var a in j2["positions"] as JsonArray ?? [])
            if ((string?)a?["key"] is string k) answers[k] = a!;
        var still = Check();
        if (still.Count > 0) _log($"реестр: помощник {project}: шлюз не пройден и после переспроса: {string.Join("; ", still.Select(x => $"{x.Key}: {string.Join(",", x.Miss)}"))}");
        DropNobodysQuestions(project, answers);
        return [.. still.Where(x => answers.TryGetValue(x.Key, out var a) && ((string?)a["signal"] ?? "") != "")];
    }

    /// <summary>The second task: the first one plus the gaps the gate found.</summary>
    public static string ReAsk(string prompt, IEnumerable<(string Key, List<string> Miss)> skipped) =>
        prompt + "\n\n# Шлюз не пропустил\nЗакрой эти пробелы и ответь заново по ВСЕМ позициям; вопрос оставь, только если ответа нет и там " +
        "(«текст: …» — переписать без этих слов, «кнопки: …» — исправить варианты)\n" +
        string.Join("\n", skipped.Select(x => $"- `{x.Key}`: {string.Join(", ", x.Miss.Select(m => m.StartsWith("текст") || m.StartsWith("кнопки") ? m : "не просмотрено: " + m))}")) + "\n";

    /// <summary>Questions of a kind the gate gives to nobody (the machine of print or cut, the technologist 28.10.2026: «про станки
    /// не нужны нам вопросы»): no question, no «Проверить»; the value stays the assistant's default and the printer changes it.</summary>
    public void DropNobodysQuestions(string project, Dictionary<string, JsonNode> answers)
    {
        var routes = Gate().Routes;
        foreach (var (k, a) in answers)
            if (a is JsonObject o && ((string?)o["signal"] ?? "") != "" && (string?)o["question_kind"] is { Length: > 0 } kind &&
                routes.TryGetValue(kind, out var to) && to == "никому")
            {
                o["signal"] = ""; o["check"] = ""; o["options"] = new JsonArray(); o["question_kind"] = "";
                _log($"реестр: помощник {project}: {k}: вопрос вида «{kind}» не задаю (никому), оставляю значение по умолчанию");
            }
    }

    // the sources a task gives, by the headers the prompt has (keys of the graph rule «Перед вопросом»)
    static readonly (string Marker, string Key)[] SourceMarkers =
    [
        // the exact headers the code writes (the instructions mention some of these words too)
        ("\n\n# Примечания печатника (", "примечание"), ("\n\n# Карточка клиента «", "карточка"), ("\n\n# Уроки клиента (вкладка", "уроки"),
        ("\n\n# Библиотека готовых макетов клиента: ", "библиотека"), ("\n# Файлы по путям из бланка\n", "папка"),
        ("\n# Картинки макетов (", "картинки"), ("\n# Уже лежит в «В печать» (листы", "в_печать"),
    ];
    public static HashSet<string> Sources(string prompt) => SourceMarkers.Where(m => prompt.Contains(m.Marker)).Select(m => m.Key).ToHashSet();

    /// <summary>«checked» as source → phrase: an object (graph 27.10.2026) or a plain list of sources (before).</summary>
    static List<(string Key, string Phrase)> CheckedPairs(JsonNode? n) => n switch
    {
        JsonObject o => [.. o.Select(kv => (kv.Key.Trim(), kv.Value?.ToString().Trim() ?? ""))],
        JsonArray a => [.. a.Select(x => ((string?)x ?? "", "")).Where(x => x.Item1 != "")],
        _ => [],
    };

    /// <summary>What a question («Вопрос»/«Проверить») misses: sources the task gave that it does not list in «checked»,
    /// forbidden words, wrong buttons, quotes that are not in the task. Empty: the gate lets it through.</summary>
    public List<string> Skipped(JsonNode a, HashSet<string> given, bool hasNote, string prompt)
    {
        var signal = (string?)a["signal"] ?? "";
        if (signal == "") return [];
        var gate = Gate();
        var kind = (string?)a["question_kind"] is { Length: > 0 } k && gate.Required.ContainsKey(k) ? k : "другое";
        // G2: the sources the gate table wants for this kind of question, of those the task gave
        var want = gate.Required.TryGetValue(kind, out var req) ? req : given;
        var chk = CheckedPairs(a["checked"]).Select(x => x.Key).ToHashSet();
        // the card and the lessons are in the task whole, the assistant reads them anyway: their absence from «checked» is no
        // reason for a second call (graph 28.10.2026: most re-asks were only «карточка, уроки»)
        var miss = given.Where(g => want.Contains(g) && !chk.Contains(g) && (g != "примечание" || hasNote) && g is not ("карточка" or "уроки")).ToList();
        // G4: words a person must not see; G6: buttons of a question
        var texts = new[] { (string?)a["check"] ?? "", (string?)a["checked_short"] ?? "" }.Concat((a["options"] as JsonArray ?? []).Select(x => (string?)x ?? ""))
            .Concat(CheckedPairs(a["checked"]).Select(x => x.Phrase)).ToList();
        foreach (var w in gate.Forbidden.Where(w => texts.Any(t => t.Contains(w, StringComparison.OrdinalIgnoreCase)))) miss.Add($"текст: «{w}»");
        if (texts.Any(t => Regex.IsMatch(t, @"\d{5}·"))) miss.Add("текст: ключ позиции");
        if (signal == "Вопрос")
        {
            var opts = (a["options"] as JsonArray ?? []).Select(x => (string?)x ?? "").Where(x => x != "").ToList();
            if (opts.Count is < 2 or > 4) miss.Add("кнопки: нужно 2–4 варианта");
            if (kind is "файл" or "тираж" or "материал" or "содержимое" && opts.Any(o => o.StartsWith("Верстать как есть", StringComparison.OrdinalIgnoreCase)))
                miss.Add("кнопки: «Верстать как есть» нельзя для такого вопроса");
            // one point of a letter = one question (graph 28.10.2026): a single «?» in the question itself
            if (((string?)a["check"] ?? "").Count(ch => ch == '?') > 1) miss.Add("текст: в вопросе больше одного «?», задай один вопрос");
            // a question to the manager always stands on a quote of its source
            if (RouteOf(kind, (string?)a["question_to"] ?? "") == "менеджер" && (a["quotes"] as JsonArray ?? []).Count == 0)
                miss.Add("цитаты: у вопроса менеджеру нужна цитата источника в `quotes`");
            if (kind is "размер" or "тираж" && QuoteProblem(a, prompt, kind) is string qp) miss.Add(qp);
            // «заказ» (the form against the shop sheet): quotes are not always numbers, but those given must be in the task and differ
            else if (kind == "заказ" && a["quotes"] is JsonArray { Count: >= 2 } && QuoteProblem(a, prompt, "размер") is string qz) miss.Add(qz);
        }
        return miss;
    }

    public const string QuotesSame = "цитаты: числа в цитатах одинаковые, вопроса нет";

    /// <summary>A question about differing numbers (size, quantity) stands only on word-for-word quotes of both sources
    /// (graph 28.10.2026): each quote is in the task, and the numbers in them really differ.</summary>
    public static string? QuoteProblem(JsonNode a, string prompt, string kind)
    {
        var quotes = (a["quotes"] as JsonArray ?? []).Select(q => (Src: ((string?)q?["источник"] ?? "").Trim(), Text: ((string?)q?["цитата"] ?? "").Trim()))
            .Where(q => q.Text != "").ToList();
        if (quotes.Count < 2) return "цитаты: нужны дословные цитаты обоих источников в `quotes`";
        var task = Norm(prompt);
        if (quotes.FirstOrDefault(q => !task.Contains(Norm(q.Text))) is { Text: not null } bad && bad.Text != "")
            return $"цитаты: «{(bad.Text.Length > 80 ? bad.Text[..80] + "…" : bad.Text)}» нет в задании дословно";
        var nums = quotes.Select(q => kind == "размер" ? Sizes(q.Text) : Counts(q.Text)).ToList();
        if (nums.All(n => n.Count > 0) && nums.Skip(1).All(n => n.SetEquals(nums[0]))) return QuotesSame;
        return null;
    }

    // a quote compared with the task: case, spaces and line breaks, and х/x/×/* between digits do not matter
    static string Norm(string s) => Regex.Replace(
        Regex.Replace(s.ToLowerInvariant().Replace('ё', 'е'), @"\s+", " "), @"(?<=\d)\s*[хx×*]\s*(?=\d)", "x").Trim();

    // sizes as «small×big», so 370×730 and 730×370 are the same
    static HashSet<string> Sizes(string s) => Regex.Matches(Norm(s), @"(\d+(?:[.,]\d+)?)x(\d+(?:[.,]\d+)?)")
        .Select(m => (double.Parse(m.Groups[1].Value.Replace(',', '.'), Inv), double.Parse(m.Groups[2].Value.Replace(',', '.'), Inv)))
        .Select(p => $"{Math.Min(p.Item1, p.Item2)}x{Math.Max(p.Item1, p.Item2)}").ToHashSet();

    static HashSet<string> Counts(string s) => Regex.Matches(s.Replace(" ", ""), @"\d+").Select(m => m.Value.TrimStart('0')).ToHashSet();

    static readonly System.Globalization.CultureInfo Inv = System.Globalization.CultureInfo.InvariantCulture;

    // brain\шлюз.md: «kind → required sources», the forbidden words and «kind → who answers», read once per minute
    (Dictionary<string, HashSet<string>> Required, List<string> Forbidden, Dictionary<string, string> Routes) _gate = ([], [], []);
    DateTime _gateAt;
    public (Dictionary<string, HashSet<string>> Required, List<string> Forbidden, Dictionary<string, string> Routes) Gate()
    {
        if (DateTime.Now - _gateAt < TimeSpan.FromMinutes(1)) return _gate;
        _gateAt = DateTime.Now;
        var path = Path.Combine(_brainDir, "шлюз.md");
        if (!File.Exists(path)) return _gate = ([], [], []);
        var req = new Dictionary<string, HashSet<string>>();
        var bad = new List<string>();
        var routes = new Dictionary<string, string>();
        string section = "";
        foreach (var line in File.ReadAllLines(path))
        {
            if (line.StartsWith("## ")) { section = line[3..].Trim(); continue; }
            if (section.StartsWith("Обязательные") && line.StartsWith("|") && !line.Contains("---"))
            {
                var c = line.Split('|', StringSplitOptions.TrimEntries);
                if (c.Length > 2 && c[1] != "kind")
                    req[c[1]] = c[2].Split(',').Select(s => s.Trim().TrimEnd('*').Trim()).Where(s => s != "").ToHashSet();
            }
            // «| файл, размер, тираж | менеджер |», «| заказ — что заказано: … | менеджер |»; «менеджер, если …» stays open
            if (section.StartsWith("Кому") && line.StartsWith("|") && !line.Contains("---"))
            {
                var c = line.Split('|', StringSplitOptions.TrimEntries);
                if (c.Length > 2 && c[1] != "kind")
                {
                    var to = c[2].StartsWith("никому") ? "никому" : c[2].StartsWith("менеджер") && !c[2].Contains("если") ? "менеджер" : c[2].StartsWith("печатник") && !c[2].Contains("если") ? "печатник" : "?";
                    foreach (var k in c[1].Split(" — ")[0].Split(',').Select(s => s.Trim()).Where(s => s != "")) routes[k] = to;
                }
            }
            if (section.StartsWith("Запретные") && line.TrimStart().StartsWith("-"))
            {
                bad.AddRange(Regex.Matches(line, @"«([^»]+)»").Select(m => m.Groups[1].Value));
                if (line.Contains("имена полей"))
                    bad.AddRange(Regex.Matches(line, @"`([A-Za-z_]+)`").Select(m => m.Groups[1].Value)
                        .Where(w => w is not ("null" or "true" or "false")));   // too common inside words and numbers
            }
        }
        return _gate = (req, bad.Distinct().ToList(), routes);
    }

    /// <summary>«менеджер» or «печатник» for a question: the table «Кому вопрос» of brain\шлюз.md by kind; where it says
    /// «если…» (or the kind is not there), the assistant's own «question_to»; else the printer.</summary>
    public string RouteOf(string kind, string to)
    {
        var routes = Gate().Routes;
        if (kind != "" && routes.TryGetValue(kind, out var r) && r is "менеджер" or "печатник") return r;
        return to is "менеджер" or "печатник" ? to : "печатник";
    }

    /// <summary>The answer buttons of a row's question for the window: a label becomes the answer («choice»), the usual ones keep
    /// their action; the first is recommended.</summary>
    public static JsonArray Buttons(IReadOnlyList<string> opts)
    {
        static string Kind(string l) => l.ToLowerInvariant() switch
        {
            var x when x.Contains("спросить менеджера") || x.StartsWith("спросить у менеджера") => "manager",
            var x when x.StartsWith("указать файл") || x.StartsWith("указать другой файл") => "file",
            var x when x.StartsWith("отложить") => "later",
            var x when x.StartsWith("верстать как есть") => "as_is",
            _ => "choice",
        };
        return new JsonArray([.. opts.Select((l, i) => (JsonNode)new JsonObject { ["label"] = l, ["kind"] = Kind(l), ["recommended"] = i == 0 })]);
    }
}
