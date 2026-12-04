namespace LayoutAgent;

/// <summary>
/// The status of a registry row (one position of an order form). The private agent keeps these rules spread over the registry
/// sync, the review, the printer's window and the layout queue; here they are gathered in one place with the same names and
/// conditions, so the state machine of the README can be checked by tests.
/// </summary>
/// <remarks>
/// Sources in the private agent: Registry.cs (sync with the form), RegistryBrain.cs (result of the review), WindowServer.cs
/// (what goes into a batch, «Ждём менеджера», «Отложено»), RegistryQueue.cs and Program.cs (В пакете → Верстается → Готово /
/// Ошибка, a restart in the middle), RegistryAccept.cs (Принято, Отпечатано → Архив).
/// </remarks>
public static class ItemStatus
{
    // the main line
    public const string New = "Новая", Reviewing = "Разбирается", Ready = "Готово к запуску", InBatch = "В пакете", Waiting = "В очереди",
                        Running = "Верстается", Done = "Готово", Accepted = "Принято";
    // stops: the row waits for a person
    public const string Question = "Вопрос", NeedsData = "Нужны данные", WaitManager = "Ждём менеджера", Postponed = "Отложено";
    // side branches and the end of a row
    public const string Error = "Ошибка", FormChanged = "Бланк изменён", Printed = "Отпечатано", Deleted = "Удалена в бланке", NoLayout = "Без вёрстки";

    /// <summary>Rows the printer's window does not show at all (WindowServer.Hidden).</summary>
    public static readonly string[] Hidden = [Printed, Accepted, NoLayout, Deleted];

    /// <summary>Rows that do not go into a batch: they wait for an answer or are already on their way (WindowServer.Blocked).</summary>
    public static readonly string[] Blocked = [Question, NeedsData, WaitManager, Postponed, Waiting, InBatch, Running, NoLayout, Printed, Deleted];

    /// <summary>Rows the registry review may still change (RegistryBrain.Open).</summary>
    public static readonly string[] Open = ["", New, Reviewing, NeedsData, Ready, Question];

    /// <summary>A batch from the window: the row goes in unless it is blocked or still has an open question.</summary>
    public static bool CanBatch(string status, string signal) => !(Blocked.Contains(status) || (signal == Question && status != Ready));

    /// <summary>The registry sync with the manager's form (Registry.cs). <paramref name="printed"/>: the form says every copy is
    /// printed; <paramref name="layoutChanged"/>: a field that matters for the layout changed since the layout was made.
    /// Returns the new status and the note for the row (null: keep the note).</summary>
    public static (string Status, string? Note) OnFormSync(string status, bool isNew, bool printed, bool layoutChanged, string changes = "")
    {
        if (isNew) return printed ? (Printed, "В бланке всё отпечатано, верстать нечего.") : (New, "");
        // only a change that matters for the layout, and only for a row already laid out
        if (layoutChanged && status is Done or Accepted)
            return (FormChanged, "Менеджер изменил бланк после вёрстки: " + changes + ". Переверстать?");
        if (printed && status is "" or New or Reviewing or NeedsData or Ready or Question or Deleted)
            return (Printed, "В бланке всё отпечатано, верстать нечего.");
        if (!printed && status is Printed or Deleted) return (New, null);
        return (status, null);
    }

    /// <summary>The result of the review by the assistant (RegistryBrain.cs): a question, missing data or ready.</summary>
    public static string AfterReview(string signal, int missing) => signal == Question ? Question : missing > 0 ? NeedsData : Ready;

    /// <summary>Where the project stands before production (WindowValidation.ValidationOf): «manager» while a question to the
    /// manager is open, «checking» while the assistant still reads rows, null when the printer has a question of his own,
    /// «ok» (= «Проверен, можно верстать») when nothing is open and something waits for layout.</summary>
    public static string? Validation(int managerQuestions, IReadOnlyCollection<(string Status, bool Question)> rows) =>
        managerQuestions > 0 || rows.Any(r => r.Status == WaitManager) ? "manager"
        : rows.Any(r => r.Status is "" or New or Reviewing) ? "checking"
        : rows.Any(r => r.Question) ? null
        : rows.Any(r => r.Status is Ready or Waiting or InBatch or Running) ? "ok" : null;

    /// <summary>A person answered a question in the window (WindowServer): the row goes back to the assistant with the answer.</summary>
    public static string OnAnswer(string status) => status is WaitManager or Question or NeedsData ? Reviewing : status;

    /// <summary>The window's answer to «Бланк изменён. Переверстать?»: «Да» sends the row to the next batch, «Нет» keeps the old layout.</summary>
    public static string OnRelayoutAnswer(bool yes) => yes ? Ready : Postponed;

    /// <summary>Rows left «В очереди» / «Верстается» by a crash or a reboot would hang forever: they become «Ошибка», and a person
    /// presses «Сверстать» again (Program.cs, RegistryQueue.cs).</summary>
    public static string OnRestart(string status) => status is Waiting or Running ? Error : status;

    /// <summary>Every transition the agent makes, for the README diagram and the tests: (from, to, who/why).</summary>
    public static readonly (string From, string To, string By)[] Transitions =
    [
        ("", New, "агент: позиция появилась в бланке"),
        (New, Reviewing, "Claude: разбор проекта"),
        (Reviewing, Ready, "Claude: всё ясно"),
        (Reviewing, Question, "Claude: вопрос прошёл шлюз"),
        (Reviewing, NeedsData, "Claude: не хватает файла или размера"),
        (Question, WaitManager, "агент: вопрос по данным заказа — менеджеру в Битрикс"),
        (WaitManager, Reviewing, "менеджер ответил, Claude разбирает ответ"),
        (Question, Reviewing, "печатник ответил в окне"),
        (NeedsData, Ready, "агент: файл появился в папке"),
        (Ready, Postponed, "печатник отложил"),
        (Postponed, Ready, "печатник вернул в работу"),
        (Ready, InBatch, "печатник: «Сверстать»"),
        (InBatch, Running, "агент: скрытый CorelDRAW"),
        (Running, Done, "агент: листы выложены"),
        (Running, Error, "агент: ошибка или перезапуск"),
        (Error, InBatch, "печатник: «Сверстать» ещё раз"),
        (Done, Accepted, "печатник: «Принять»"),
        (Done, InBatch, "печатник: «Есть замечания» → правка"),
        (Done, FormChanged, "агент: менеджер изменил бланк"),
        (Accepted, FormChanged, "агент: менеджер изменил бланк"),
        (FormChanged, Ready, "печатник: «Переверстать? — Да»"),
        (FormChanged, Postponed, "печатник: «Нет»"),
        (Accepted, Printed, "Битрикс: «Отпечатано» → Архив"),
    ];
}
