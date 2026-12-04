using System;
using System.Collections.Generic;
using LayoutPlugin.Core.Model;

namespace LayoutPlugin.Core.Corel
{
    /// <summary>Разбор выделения: каждая фигура/группа верхнего уровня — один макет.</summary>
    public static class SelectionAnalyzer
    {
        public static List<LayoutItem> Read(CorelSession s)
        {
            dynamic doc = s.RequireDocument();
            dynamic sel = doc.SelectionRange;
            int count = (int)sel.Count;
            if (count == 0)
                throw new InvalidOperationException("Ничего не выделено. Выделите макеты в CorelDRAW и повторите.");

            var list = new List<LayoutItem>();
            for (int i = 1; i <= count; i++)
            {
                dynamic sh = ComUtil.Item(sel, i);

                string name = null;
                try { name = (string)sh.Name; } catch { }
                if (string.IsNullOrWhiteSpace(name))
                    name = "Макет " + i;

                double w = (double)sh.SizeWidth;
                double h = (double)sh.SizeHeight;

                int sid = 0;
                try { sid = (int)sh.StaticID; } catch { }

                list.Add(new LayoutItem
                {
                    Name = name,
                    WidthMm = Math.Round(w, 2),
                    HeightMm = Math.Round(h, 2),
                    Copies = 1,
                    Shape = sh,
                    StaticId = sid,
                });
            }
            return list;
        }
    }
}
