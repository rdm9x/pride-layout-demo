// Self-checks and demo output for the sanitized parts of LayoutAgent.
//
//   dotnet run --project agent/AgentDemo                 → all checks (exit code 1 on a failure)
//   dotnet run --project agent/AgentDemo -- prompt       → the knowledge block a demo position gets in its prompt
//   dotnet run --project agent/AgentDemo -- nest out.svg → the agent's raster true-shape nesting on fictional parts
//
// The brain folder is agent/brain: the real gate regulation and prompts (sanitized) plus a few demo graph nodes.
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using LayoutAgent;

Console.OutputEncoding = Encoding.UTF8;
var brain = FindBrain();
var mode = args.FirstOrDefault() ?? "check";

if (mode == "prompt")
{
    Console.WriteLine(PositionKnowledge.Block(brain, DemoPosition));
    Console.WriteLine(ClientCards.Block(ClientCards.Find(brain, "ООО «Кофейня Зерно»", "", "")));
    return 0;
}
if (mode == "nest")
{
    var r = Nester.Nest(DemoParts(), DemoNestSettings(), Console.WriteLine);
    var path = args.ElementAtOrDefault(1) ?? "nest.svg";
    File.WriteAllText(path, Svg(r, DemoParts()), new UTF8Encoding(false));
    Console.WriteLine($"→ {path}");
    return 0;
}

int failed = 0, passed = 0;
void Check(bool ok, string what)
{
    if (ok) { passed++; Console.WriteLine($"  ok   {what}"); }
    else { failed++; Console.WriteLine($"  FAIL {what}"); }
}

// ───────────── шлюз: the table of brain/шлюз.md as the code reads it ─────────────
Console.WriteLine("шлюз (brain/шлюз.md → QuestionGate)");
var gate = new QuestionGate(brain);
var g = gate.Gate();
Check(g.Required.TryGetValue("файл", out var fileSrc) && fileSrc.SetEquals(["примечание", "карточка", "уроки", "библиотека", "папка", "старые_проекты", "картинки", "превью_бланка", "в_печать"]),
      "вопрос «файл» требует 9 источников, от примечания до листов в «В печать»");
Check(g.Routes.GetValueOrDefault("станок") == "никому", "про станки вопросов нет: «никому»");
Check(g.Routes.GetValueOrDefault("файл") == "менеджер" && g.Routes.GetValueOrDefault("тираж") == "менеджер", "файл и тираж — менеджеру");
Check(g.Routes.GetValueOrDefault("рез") == "печатник", "рез — печатнику");
Check(g.Forbidden.Contains("groupKey") && g.Forbidden.Contains("добавьте") && g.Forbidden.Contains("внутри не смотрел"), "запретные слова: имена полей, поручения печатнику, отговорки");

var prompt = string.Concat(
    "Задание проекта DEMO-101",
    "\n\n# Примечания печатника (по позициям)\n- B: не поворачивать",
    "\n\n# Карточка клиента «Кофейня Зерно»\n…",
    "\n\n# Уроки клиента (вкладка «Уроки»)\n…",
    "\n\n# Библиотека готовых макетов клиента: 2 файла\n- Меню 300x420.pdf\n- Витрина 1200x800.pdf",
    "\n# Файлы по путям из бланка\n- DEMO-101\\Наклейка 370x370.pdf",
    "\n# Картинки макетов (первая страница каждого файла)\n- Наклейка 370x370.pdf",
    "\nБланк: «Наклейка на стекло 370х370», ПОС: «звезда+снежинка 370 x 370», в другой строке ПОС: «звезда 370х730»");
var given = QuestionGate.Sources(prompt);
Check(given.SetEquals(["примечание", "карточка", "уроки", "библиотека", "папка", "картинки"]), "источники задания узнаются по заголовкам досье");

JsonNode Answer(string kind, string to, string check, string[] options, JsonObject checkedSources, params (string Src, string Text)[] quotes) => new JsonObject
{
    ["key"] = "12345·A", ["signal"] = "Вопрос", ["question_kind"] = kind, ["question_to"] = to, ["check"] = check,
    ["checked_short"] = "Макета 600×200 в папке и библиотеке нет",
    ["options"] = new JsonArray([.. options.Select(o => (JsonNode)JsonValue.Create(o)!)]),
    ["checked"] = checkedSources,
    ["quotes"] = new JsonArray([.. quotes.Select(q => (JsonNode)new JsonObject { ["источник"] = q.Src, ["цитата"] = q.Text })]),
};
JsonObject AllChecked() => new()
{
    ["примечание"] = "про файл ничего", ["библиотека"] = "600×200 нет; есть 300×420, 1200×800", ["папка"] = "только превью",
    ["картинки"] = "превью табличек другого размера",
};

var lazy = Answer("файл", "", "Пришлёте макет таблички 600×200?", ["Спросить менеджера", "Указать файл…"], new JsonObject { ["папка"] = "нет" }, ("бланк", "Наклейка на стекло 370х370"));
var miss = gate.Skipped(lazy, given, hasNote: true, prompt);
Check(miss.Contains("библиотека") && miss.Contains("картинки") && miss.Contains("примечание"), $"вопрос без просмотра библиотеки и картинок не проходит ({string.Join(", ", miss)})");
Check(!miss.Contains("карточка") && !miss.Contains("уроки"), "карточка и уроки и так целиком в задании — не повод для переспроса");

var good = Answer("файл", "", "Пришлёте макет таблички 600×200?", ["Спросить менеджера", "Указать файл…"], AllChecked(), ("бланк", "Наклейка на стекло 370х370"));
Check(gate.Skipped(good, given, true, prompt).Count == 0, "вопрос, прошедший все источники, с цитатой и двумя кнопками — проходит");

var noQuote = Answer("файл", "", "Пришлёте макет таблички 600×200?", ["Спросить менеджера", "Указать файл…"], AllChecked());
Check(gate.Skipped(noQuote, given, true, prompt).Any(m => m.StartsWith("цитаты")), "вопрос менеджеру без цитаты источника не проходит");

var bossy = Answer("рез", "", "Добавьте контур реза и растяните макет?", ["Верстать как есть", "Отложить"], AllChecked());
var bm = gate.Skipped(bossy, given, true, prompt);
Check(bm.Contains("текст: «добавьте»") && bm.Contains("текст: «растяните»"), "поручения печатнику доработать макет отклоняются");
var twoQ = Answer("рез", "", "Резать по контуру? Или по габариту?", ["По контуру", "По габариту"], AllChecked());
Check(gate.Skipped(twoQ, given, true, prompt).Any(m => m.Contains("больше одного «?»")), "один пункт — один вопрос");
var oneButton = Answer("материал", "печатник", "На каком рулоне печатать?", ["Верстать как есть"], AllChecked());
var ob = gate.Skipped(oneButton, given, true, prompt);
Check(ob.Contains("кнопки: нужно 2–4 варианта") && ob.Any(m => m.Contains("«Верстать как есть» нельзя")), "кнопки: 2–4 варианта, без «Верстать как есть» для материала");

var same = Answer("размер", "менеджер", "Какой размер наклейки?", ["370×370", "370×730"], AllChecked(), ("бланк", "Наклейка на стекло 370х370"), ("ПОС", "звезда+снежинка 370 x 370"));
Check(QuestionGate.QuoteProblem(same, prompt, "размер") == QuestionGate.QuotesSame, "370х370 и «370 x 370» — одно и то же число: вопроса нет");
var differ = Answer("размер", "менеджер", "Какой размер наклейки?", ["370×370", "370×730"], AllChecked(), ("бланк", "Наклейка на стекло 370х370"), ("ПОС", "звезда 370х730"));
Check(QuestionGate.QuoteProblem(differ, prompt, "размер") == null && gate.Skipped(differ, given, true, prompt).Count == 0, "числа в дословных цитатах правда разные — вопрос проходит");
var invented = Answer("размер", "менеджер", "Какой размер наклейки?", ["370×370", "400×400"], AllChecked(), ("бланк", "Наклейка на стекло 370х370"), ("ПОС", "звезда 400х400"));
Check(QuestionGate.QuoteProblem(invented, prompt, "размер")?.Contains("нет в задании дословно") == true, "цитата, которой нет в задании, — вопрос не публикуется");

var machine = new Dictionary<string, JsonNode> { ["12345·C"] = new JsonObject { ["signal"] = "Проверить", ["question_kind"] = "станок", ["check"] = "Какой станок?", ["options"] = new JsonArray() } };
gate.DropNobodysQuestions("DEMO-101", machine);
Check((string?)machine["12345·C"]["signal"] == "", "вопрос про станок снимается, остаётся значение по умолчанию");

var buttons = QuestionGate.Buttons(["Рулон 1270", "Спросить менеджера", "Отложить"]);
Check((string?)buttons[0]!["kind"] == "choice" && (bool?)buttons[0]!["recommended"] == true && (string?)buttons[1]!["kind"] == "manager" && (string?)buttons[2]!["kind"] == "later",
      "кнопки окна: первая рекомендуемая, «Спросить менеджера» и «Отложить» — свои действия");
Check(QuestionGate.ReAsk("задание", new List<(string Key, List<string> Miss)> { ("12345·A", new List<string> { "библиотека", "текст: «добавьте»" }) }).Contains("- `12345·A`: не просмотрено: библиотека, текст: «добавьте»"), "переспрос перечисляет пробелы шлюза");

// ───────────── знания: rules, client cards, graph nodes ─────────────
Console.WriteLine("знания (brain/знания → LayoutRules, ClientCards, PositionKnowledge)");
var full = LayoutRules.Block(brain, all: true);
int svod = full.IndexOf("# Свод правил", StringComparison.Ordinal);
Check(svod >= 0 && svod < full.IndexOf("# Общие правила", StringComparison.Ordinal), "свод правил идёт первым блоком");
Check(full.Contains("## ПРАВИЛО.Верстка Поля и зазоры по резу\n"), "правило «общее: да» — целиком");
Check(full.Contains("- ПРАВИЛО.Верстка Баннер шире рулона: Баннер шире рулона") && !full.Contains("## ПРАВИЛО.Верстка Баннер"), "правило «общее: нет» — строкой в списке, открыть через Read");
Check(!full.Contains("Канонический словарь"), "служебное правило графа («проходы: []») в проход не попадает");
var core = LayoutRules.Block(brain, all: false);
Check(core.IndexOf("## ПРАВИЛО.Верстка Решения технолога", StringComparison.Ordinal) < core.IndexOf("## ПРАВИЛО.Верстка Поля", StringComparison.Ordinal),
      "зрению и проверке — только ядро правил, решения технолога первыми");

Check(ClientCards.Find(brain, "ООО «Кофейня Зерно»", "", "").Count == 1, "карточка по компании из Битрикса (ООО и кавычки не мешают)");
Check(ClientCards.Find(brain, "", ClientCards.FolderOf(@"X:\ЗЕРНО\10234\макеты"), "").Count == 1, "карточка по папке клиента на файловом сервере");
Check(ClientCards.Find(brain, "", "", "Меню ZERNO, осень").Count == 1, "карточка по имени в заголовке бланка");
Check(ClientCards.Find(brain, "Пекарня Колосок", "КОЛОСОК", "Вывеска").Count == 0, "у нового клиента карточки нет — работают общие правила");
Check(ClientCards.Block([]).Contains("# Карточка клиента: нет"), "нет карточки — одна строка в задании");

var picked = PositionKnowledge.Pick(brain, DemoPosition).Select(p => Path.GetFileNameWithoutExtension(p)).ToList();
Check(picked.SequenceEqual(new[] { "МАТЕРИАЛ.Самоклейка", "СПОСОБ.Обычная", "СТАНОК.Режущий плоттер" }), $"узлы графа под позицию: {string.Join(", ", picked)}");

// ───────────── статусы ─────────────
Console.WriteLine("статусы позиции (ItemStatus)");
Check(ItemStatus.OnFormSync("", isNew: true, printed: false, layoutChanged: false).Status == ItemStatus.New, "новая позиция бланка — «Новая»");
Check(ItemStatus.OnFormSync(ItemStatus.Done, false, false, true, "тираж 20 → 30").Status == ItemStatus.FormChanged, "бланк изменён после вёрстки — «Бланк изменён»");
Check(ItemStatus.OnFormSync(ItemStatus.Running, false, false, true).Status == ItemStatus.Running, "во время вёрстки изменение бланка ждёт конца вёрстки");
Check(ItemStatus.OnFormSync(ItemStatus.Question, false, true, false).Status == ItemStatus.Printed, "в бланке всё отпечатано — верстать нечего");
Check(ItemStatus.AfterReview("Вопрос", 0) == ItemStatus.Question && ItemStatus.AfterReview("", 2) == ItemStatus.NeedsData && ItemStatus.AfterReview("Проверить", 0) == ItemStatus.Ready,
      "итог разбора: Вопрос / Нужны данные / Готово к запуску («Проверить» — не остановка)");
Check(!ItemStatus.CanBatch(ItemStatus.WaitManager, "") && !ItemStatus.CanBatch(ItemStatus.New, "Вопрос") && ItemStatus.CanBatch(ItemStatus.Ready, "Вопрос") && ItemStatus.CanBatch(ItemStatus.Error, ""),
      "в пакет не идут строки с открытым вопросом");
Check(ItemStatus.OnAnswer(ItemStatus.WaitManager) == ItemStatus.Reviewing, "ответ человека возвращает строку помощнику");
Check(ItemStatus.OnRestart(ItemStatus.Running) == ItemStatus.Error, "вёрстка, прерванная перезапуском, — «Ошибка», а не вечное «Верстается»");
Check(ItemStatus.Validation(1, [(ItemStatus.Ready, false)]) == "manager" && ItemStatus.Validation(0, [(ItemStatus.Ready, false)]) == "ok" && ItemStatus.Validation(0, [(ItemStatus.Reviewing, false)]) == "checking",
      "проект: «Ждём менеджера» → «Проверяется» → «Проверен, можно верстать»");
var known = typeof(ItemStatus).GetFields().Where(f => f.IsLiteral).Select(f => (string)f.GetRawConstantValue()!).Append("").ToHashSet();
Check(ItemStatus.Transitions.All(t => known.Contains(t.From) && known.Contains(t.To)), $"переходов: {ItemStatus.Transitions.Length}, все между известными статусами");

// ───────────── группы и имена ─────────────
Console.WriteLine("группы и имена файлов (Grouping)");
var ga = new Dictionary<string, string> { ["material"] = "Самоклейка Белая", ["roll"] = "1270", ["method"] = "Обычная", ["printer"] = "УФ рулонный", ["cut"] = "По контуру из макета", ["cutter"] = "Плоттер", ["finish"] = "Нет" };
var gb = new Dictionary<string, string>(ga) { ["finish"] = "Ламинация матовая" };
Check(Grouping.GroupKey(ga) == Grouping.GroupKey(new Dictionary<string, string>(ga)) && Grouping.GroupKey(ga) != Grouping.GroupKey(gb), "разная ламинация — никогда на один лист");
Check(Grouping.OutputName(["DEMO-101", "DEMO-102"], ["Кофейня Зерно"], "Самоклейка Белая", "Накатка на ПВХ 5 мм") == "(AI)_DEMO-101+DEMO-102_Кофейня Зерно_Самоклейка Белая на ПВХ 5 мм",
      "имя сборки: (AI)_проекты_клиент_материал на подложке");

// ───────────── нестинг агента ─────────────
Console.WriteLine("растровый нестинг агента (Nester)");
var parts = DemoParts();
var res = Nester.Nest(parts, DemoNestSettings());
var items = res.Sheets.SelectMany(s => s.Items.Select(i => (s, i))).ToList();
Check(items.Count == parts.Sum(p => p.Copies), $"все {parts.Sum(p => p.Copies)} копий разложены ({res.Sheets.Count} лист, {res.Sheets[^1].Width:0}×{res.Sheets[^1].UsedLength:0} мм, заполнение {res.Utilization:P0})");
Check(items.All(x => x.i.Left >= 0 && x.i.Top >= 0 && x.i.Right <= x.s.Width + 1e-6 && x.i.Bottom <= x.s.Length + 1e-6), "детали внутри листа");
var circles = items.Where(x => x.i.Id == "Круг Ø80").ToList();
Check(circles.SelectMany((c, k) => circles.Skip(k + 1).Select(d => Math.Sqrt(Math.Pow(c.i.Cx - d.i.Cx, 2) + Math.Pow(c.i.Cy - d.i.Cy, 2)))).All(dist => dist >= 80 + 4 - 3 * res.Resolution),
      "круги не пересекаются, зазор 4 мм соблюдён с точностью растра");
Check(res.Tried.Count >= 9, $"перебрано вариантов: {res.Tried.Count}, победил «{res.Strategy}»");

Console.WriteLine($"\n{passed} ok, {failed} failed");
return failed == 0 ? 0 : 1;

// ───────────── demo data ─────────────

static string FindBrain()
{
    for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
    {
        var p = Path.Combine(d.FullName, "agent", "brain");
        if (Directory.Exists(p)) return p;
        if (d.Name == "agent" && Directory.Exists(Path.Combine(d.FullName, "brain"))) return Path.Combine(d.FullName, "brain");
    }
    throw new DirectoryNotFoundException("agent/brain не найден");
}

partial class Program
{
    static readonly PositionKnowledge.PositionFields DemoPosition = new(Material: "Самоклейка", Kind: "Самоклейка Белая", Method: "Обычная",
                                                                         PrintMachine: "УФ рулонный", CutMachine: "Плоттер Mimaki");

    static NestSettings DemoNestSettings() => new()
    {
        SheetWidth = 600, SheetLength = 0, Margin = 10, MarginMin = 10, Gap = 4, GapMin = 4, Pad = 0,
        Angles = [0, 90], Resolution = 1, TimeLimitSec = 4,
    };

    static List<NestPart> DemoParts()
    {
        static List<double[]> Circle(double d, int n = 48) =>
            [.. Enumerable.Range(0, n).Select(k => new[] { d / 2 * Math.Cos(2 * Math.PI * k / n), d / 2 * Math.Sin(2 * Math.PI * k / n) })];
        static List<double[]> Rounded(double w, double h, double r, int n = 8)
        {
            var pts = new List<double[]>();
            var corners = new[] { (w - r, r, -90.0), (w - r, h - r, 0.0), (r, h - r, 90.0), (r, r, 180.0) };
            foreach (var (cx, cy, a0) in corners)
                for (int k = 0; k <= n; k++) { double a = (a0 + 90.0 * k / n) * Math.PI / 180; pts.Add([cx + r * Math.Cos(a), cy + r * Math.Sin(a)]); }
            return pts;
        }
        static List<double[]> Star(double ro, double ri) =>
            [.. Enumerable.Range(0, 10).Select(k => { double a = Math.PI / 2 + Math.PI * k / 5, r = k % 2 == 0 ? ro : ri; return new[] { r * Math.Cos(a), r * Math.Sin(a) }; })];
        static List<double[]> Arch(double w, double h, int n = 24)
        {
            var pts = new List<double[]> { new[] { 0.0, 0.0 }, new[] { w, 0.0 } };
            for (int k = 0; k <= n; k++) { double a = Math.PI * k / n; pts.Add([w / 2 + w / 2 * Math.Cos(a), h - w / 2 + w / 2 * Math.Sin(a)]); }
            return pts;
        }
        int order = 0;
        NestPart P(string id, int copies, List<double[]> ring) => new() { Id = id, Copies = copies, Order = order++, Rings = [ring] };
        return
        [
            P("Табличка-арка 160×220", 4, Arch(160, 220)),
            P("Меню 120×80 R12", 10, Rounded(120, 80, 12)),
            P("Круг Ø80", 14, Circle(80)),
            P("Звезда 100", 8, Star(50, 22)),
        ];
    }

    static string Svg(NestResult r, List<NestPart> parts)
    {
        var inv = CultureInfo.InvariantCulture;
        string F(double v) => v.ToString("0.##", inv);
        var byId = parts.ToDictionary(p => p.Id);
        string[] palette = ["#8fb8de", "#f2b880", "#c9a7e4", "#9fd8a8"];
        var sb = new StringBuilder();
        double y0 = 0, W = r.Sheets.Max(s => s.Width), H = r.Sheets.Sum(s => s.Length + 20);
        sb.Append($"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"-10 -10 {F(W + 20)} {F(H + 10)}\" font-family=\"Helvetica, Arial, sans-serif\">\n");
        foreach (var s in r.Sheets)
        {
            sb.Append($"<rect x=\"0\" y=\"{F(y0)}\" width=\"{F(s.Width)}\" height=\"{F(s.Length)}\" fill=\"#fff\" stroke=\"#bbb\"/>\n");
            foreach (var it in s.Items)
            {
                var p = byId[it.Id];
                var ring = p.Rings[0];
                double minX = ring.Min(q => q[0]), maxX = ring.Max(q => q[0]), minY = ring.Min(q => q[1]), maxY = ring.Max(q => q[1]);
                double cx0 = (minX + maxX) / 2, cy0 = (minY + maxY) / 2, a = it.Angle * Math.PI / 180;
                var pts = ring.Select(q =>
                {
                    double x = q[0] - cx0, y = q[1] - cy0;                       // y up, around the bbox center
                    double rx = x * Math.Cos(a) - y * Math.Sin(a), ry = x * Math.Sin(a) + y * Math.Cos(a);
                    return $"{F(it.Cx + rx)},{F(y0 + it.Cy - ry)}";             // sheet: y down
                });
                var color = palette[parts.IndexOf(p) % palette.Length];
                sb.Append($"<polygon points=\"{string.Join(" ", pts)}\" fill=\"{color}\" stroke=\"#e6007e\" stroke-width=\"0.8\"/>\n");
            }
            y0 += s.Length + 20;
        }
        sb.Append("</svg>\n");
        return sb.ToString();
    }
}
