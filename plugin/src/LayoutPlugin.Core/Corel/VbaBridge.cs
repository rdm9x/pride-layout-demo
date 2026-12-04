using System;
using System.IO;
using System.Text;
using System.Threading;

namespace LayoutPlugin.Core.Corel
{
    /// <summary>
    /// In-proc мост для операций, которые ломаются при внешнем COM-вызове.
    ///
    /// На машинах с несколькими установками CorelDRAW (2017 + 2022) внешние
    /// IDispatch-вызовы Document.ExportEx и Document.SaveAs возвращают
    /// DISP_E_TYPEMISMATCH из-за конфликта регистраций типовых библиотек,
    /// хотя изнутри процесса (VBA) те же методы работают. Мост внедряет
    /// VBA-модуль в GlobalMacros и гоняет команды через файл:
    /// %TEMP%\layoutplugin_cmd.txt → GMSManager.RunMacro → %TEMP%\layoutplugin_result.txt.
    /// </summary>
    public static class VbaBridge
    {
        private const string ModuleName = "LayoutPluginM3";
        private const string ProjectName = "GlobalMacros";

        private static string CmdPath => Path.Combine(Path.GetTempPath(), "layoutplugin_cmd.txt");
        private static string ResultPath => Path.Combine(Path.GetTempPath(), "layoutplugin_result.txt");

        /// <summary>Кодировка команд/ответов: VBA читает и пишет ANSI (для русской Windows — cp1251).</summary>
        private static Encoding Ansi => Encoding.GetEncoding(1251);

        private const string VbaCode = @"
' LayoutPlugin: in-proc помощник экспорта. Создаётся плагином автоматически.
' Не редактировать вручную — модуль перезаписывается при несовпадении версии.
' Протокол: %TEMP%\layoutplugin_cmd.txt (строка 1 — операция, строка 2 — путь),
' ответ в %TEMP%\layoutplugin_result.txt: OK ... | ERR <номер>: <описание>

Public Sub LP_Run()
    Dim cmdPath As String, resPath As String
    cmdPath = Environ(""TEMP"") & ""\layoutplugin_cmd.txt""
    resPath = Environ(""TEMP"") & ""\layoutplugin_result.txt""
    On Error Resume Next
    Kill resPath
    On Error GoTo fail

    Dim f As Integer, op As String, target As String
    f = FreeFile
    Open cmdPath For Input As #f
    Line Input #f, op
    If Not EOF(f) Then Line Input #f, target
    Close #f

    Select Case LCase$(Trim$(op))
        Case ""ping""
            WriteResult resPath, ""OK ping v1""
        Case ""exportdxf""
            Dim ef As ExportFilter
            Set ef = ActiveDocument.ExportEx(target, cdrDXF, cdrSelection)
            ef.Finish
            WriteResult resPath, ""OK "" & target
        Case ""savecdr""
            ActiveDocument.SaveAs target
            WriteResult resPath, ""OK "" & target
        Case Else
            WriteResult resPath, ""ERR 0: неизвестная операция "" & op
    End Select
    Exit Sub
fail:
    WriteResult resPath, ""ERR "" & Err.Number & "": "" & Err.Description
End Sub

Private Sub WriteResult(path As String, msg As String)
    Dim f As Integer
    f = FreeFile
    Open path For Output As #f
    Print #f, msg
    Close #f
End Sub
";

        /// <summary>Экспорт текущего выделения активного документа в DXF (через in-proc ExportEx).</summary>
        public static void ExportSelectionDxf(dynamic app, string path) => Run(app, "exportdxf", path);

        /// <summary>SaveAs активного документа (через in-proc SaveAs).</summary>
        public static void SaveActiveDocument(dynamic app, string path) => Run(app, "savecdr", path);

        /// <summary>Пояснение для машин, где VBA-мост не работает (нет компонента VBA
        /// или запрещены макросы) — вместо голого HRESULT типа RPC_E_SERVERFAULT.</summary>
        private static string VbaHelp(string detail) =>
            "Экспорт через VBA CorelDRAW не удался (" + detail + ").\n" +
            "Проверьте на этом компьютере:\n" +
            "1) в установке CorelDRAW есть компонент VBA (Visual Basic for Applications);\n" +
            "2) макросы разрешены: Инструменты → Параметры → VBA → Безопасность;\n" +
            "3) после включения перезапустите CorelDRAW.";

        private static void Run(dynamic app, string op, string target)
        {
            EnsureInstalled(app);
            File.Delete(ResultPath);
            File.WriteAllLines(CmdPath, new[] { op, target ?? "-" }, Ansi);
            try
            {
                app.GMSManager.RunMacro(ProjectName, ModuleName + ".LP_Run");
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(VbaHelp(ex.Message), ex);
            }
            string result = WaitResult(TimeSpan.FromSeconds(120));
            if (result == null)
                throw new InvalidOperationException(
                    "Экспорт через Corel не ответил за 2 минуты (операция " + op + ").");
            if (!result.StartsWith("OK", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Ошибка экспорта в Corel: " + result);
        }

        private static string WaitResult(TimeSpan timeout)
        {
            var deadline = DateTime.UtcNow + timeout;
            while (DateTime.UtcNow < deadline)
            {
                if (File.Exists(ResultPath))
                {
                    Thread.Sleep(100); // дать VBA дописать файл
                    try { return File.ReadAllText(ResultPath, Ansi).Trim(); }
                    catch (IOException) { }
                }
                Thread.Sleep(150);
            }
            return null;
        }

        /// <summary>Проверяет наличие модуля (ping) и при необходимости внедряет его через VBE.</summary>
        private static void EnsureInstalled(dynamic app)
        {
            if (Ping(app)) return;
            try
            {
                Install(app);
            }
            catch (InvalidOperationException) { throw; }
            catch (Exception ex)
            {
                // доступ к VBE на машинах без VBA/с запретом макросов роняет сервер
                // (RPC_E_SERVERFAULT) — переводим в понятное сообщение
                throw new InvalidOperationException(VbaHelp(ex.Message), ex);
            }
            if (!Ping(app))
                throw new InvalidOperationException(VbaHelp("модуль установлен, но не отвечает"));
        }

        private static bool Ping(dynamic app)
        {
            try
            {
                File.Delete(ResultPath);
                File.WriteAllLines(CmdPath, new[] { "ping", "-" }, Ansi);
                app.GMSManager.RunMacro(ProjectName, ModuleName + ".LP_Run");
                string result = WaitResult(TimeSpan.FromSeconds(10));
                return result != null && result.StartsWith("OK ping v1", StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        private static void Install(dynamic app)
        {
            dynamic vbe = app.VBE;
            dynamic proj = null;
            int projCount = (int)vbe.VBProjects.Count;
            for (int i = 1; i <= projCount; i++)
            {
                dynamic p = ComUtil.Item(vbe.VBProjects, i);
                if ((string)p.Name == ProjectName) { proj = p; break; }
            }
            if (proj == null)
                throw new InvalidOperationException("В Corel VBA нет проекта GlobalMacros.");

            // удалить прежнюю версию модуля
            dynamic components = proj.VBComponents;
            int compCount = (int)components.Count;
            for (int i = 1; i <= compCount; i++)
            {
                dynamic c = ComUtil.Item(components, i);
                if ((string)c.Name == ModuleName) { components.Remove(c); break; }
            }

            dynamic comp = components.Add(1); // vbext_ct_StdModule
            comp.Name = ModuleName;
            comp.CodeModule.AddFromString(VbaCode);
        }
    }
}
