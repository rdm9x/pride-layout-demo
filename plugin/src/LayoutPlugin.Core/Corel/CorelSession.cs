using System;
using System.Runtime.InteropServices;

namespace LayoutPlugin.Core.Corel
{
    /// <summary>Подключение к запущенному CorelDRAW через COM (Running Object Table).</summary>
    public class CorelSession
    {
        public dynamic App { get; private set; }

        private static readonly string[] FallbackProgIds =
        {
            "CorelDRAW.Application.25",   // CorelDRAW 2024
            "CorelDRAW.Application.24",   // CorelDRAW 2022/2023
            "CorelDRAW.Application.23",   // CorelDRAW 2021
            "CorelDRAW.Application.22",   // CorelDRAW 2020
            "CorelDRAW.Application.21",   // CorelDRAW 2019
            "CorelDRAW.Application",      // «версия по умолчанию» — в последнюю очередь:
                                          // при нескольких установленных Corel может
                                          // указывать не на запущенную версию
        };

        public static CorelSession Attach()
        {
            // Подключаемся только к УЖЕ запущенному Corel: сами не запускаем,
            // чтобы случайно не поднять другую установленную версию.
            var procs = System.Diagnostics.Process.GetProcessesByName("CorelDRW");
            if (procs.Length == 0)
                throw new InvalidOperationException(
                    "CorelDRAW не запущен. Откройте CorelDRAW с документом и повторите.");

            // ProgID версии работающего процесса — первым в списке
            var progIds = new System.Collections.Generic.List<string>();
            try
            {
                int major = procs[0].MainModule.FileVersionInfo.FileMajorPart;
                if (major > 0) progIds.Add("CorelDRAW.Application." + major);
            }
            catch { /* нет доступа к процессу — идём по списку */ }
            foreach (var id in FallbackProgIds)
                if (!progIds.Contains(id)) progIds.Add(id);

            object app = null;
            foreach (var progId in progIds)
            {
                try { app = Marshal.GetActiveObject(progId); break; }
                catch (COMException) { }
            }

            // Corel (по кр. мере 2022 при соседних установках) не регистрирует себя
            // в ROT — GetActiveObject даёт MK_E_UNAVAILABLE даже при запущенном Corel.
            // Приложение одноэкземплярное, CoCreateInstance подключается к живому процессу.
            if (app == null)
            {
                foreach (var progId in progIds)
                {
                    var t = Type.GetTypeFromProgID(progId);
                    if (t == null) continue;
                    try { app = Activator.CreateInstance(t); break; }
                    catch (COMException) { }
                }
            }

            if (app == null)
                throw new InvalidOperationException(
                    "Не удалось подключиться к запущенному CorelDRAW через COM.");

            return new CorelSession { App = app };
        }

        /// <summary>Активный документ; единицы принудительно переводятся в мм.</summary>
        public dynamic RequireDocument()
        {
            dynamic doc = App.ActiveDocument;
            if (doc == null)
                throw new InvalidOperationException("В CorelDRAW нет открытого документа.");
            doc.Unit = CorelConst.cdrMillimeter;
            return doc;
        }

        /// <summary>Проверка, что связь с Corel жива.</summary>
        public bool IsAlive()
        {
            try
            {
                var _ = App.VersionMajor;
                return true;
            }
            catch
            {
                return false;
            }
        }
    }
}
