using System;
using System.Collections.Generic;
using LayoutPlugin.Core.Model;
using LayoutPlugin.Core.Nesting;

namespace LayoutPlugin.Core.Corel
{
    /// <summary>Метки под станок на слое Marks (§4): уголки FineCut, круги iEcho, рамка.</summary>
    public static class MarkDrawer
    {
        /// <param name="marksLayer">слой для меток станка (Mimaki — «Слой приводочной
        /// метки FC1», чтобы FineCut распознавал метки прямо на странице сборки)</param>
        /// <param name="captionLayer">слой для служебной подписи (всегда Marks)</param>
        public static void Draw(dynamic app, dynamic marksLayer, dynamic captionLayer,
                                SheetLayout sheet, MachineProfile p,
                                double px, double pb, double pageH, string caption)
        {
            // bbox графики (с вылетами) в координатах Corel: Y — вверх
            double x1 = px + sheet.BxMin;
            double x2 = px + sheet.BxMax;
            double yT = pb + pageH - sheet.ByMin;
            double yB = pb + pageH - sheet.ByMax;
            var m = p.Mark ?? new MarkSettings();

            switch (p.MarkType)
            {
                case "frame":
                    DrawFrame(marksLayer, m, x1, x2, yT, yB);
                    break;
                case "cameraDot":
                    DrawCameraDots(app, marksLayer, m, sheet, x1, x2, yT, yB);
                    break;
                case "cornerTicks":
                    DrawCornerTicks(app, marksLayer, m, sheet, x1, x2, yT, yB);
                    break;
            }

            // служебная подпись — внутри сборки, в зарезервированной полосе
            // у нижнего края (CaptionBand); мелкий шрифт, габарит сборки не растёт
            try
            {
                double yCaption = yB + 0.8; // от низа полосы
                dynamic txt = captionLayer.CreateArtisticText(px + sheet.BxMin + 1, yCaption, caption);
                try { txt.Text.Story.Size = 5f; } catch { }
            }
            catch { }
        }

        /// <summary>Лазер/фреза: внешняя рамка прицеливания по периметру раскладки.</summary>
        private static void DrawFrame(dynamic layer, MarkSettings m,
                                      double x1, double x2, double yT, double yB)
        {
            double off = m.Offset ?? 2;
            dynamic rect = layer.CreateRectangle(x1 - off, yT + off, x2 + off, yB - off);
            try { rect.Fill.ApplyNoFill(); } catch { }
            rect.Outline.Width = m.StrokeWidth ?? 0.5;
            rect.Outline.Color.RGBAssign(0, 0, 0);
        }

        /// <summary>iEcho: чёрные круги по углам блока + промежуточные при длинной сборке.</summary>
        private static void DrawCameraDots(dynamic app, dynamic layer, MarkSettings m, SheetLayout sheet,
                                           double x1, double x2, double yT, double yB)
        {
            double c = m.Clearance ?? 3;
            double r = (m.Diameter ?? 6) / 2.0;
            double cxL = x1 - c - r, cxR = x2 + c + r;

            var centers = new List<double[]>
            {
                new[] { cxL, yT + c + r },
                new[] { cxR, yT + c + r },
                new[] { cxL, yB - c - r },
                new[] { cxR, yB - c - r },
            };

            double len = sheet.ByMax - sheet.ByMin;
            double step = m.IntermediateStep ?? 0;
            if (m.IntermediateFrom.HasValue && len > m.IntermediateFrom.Value && step > 0)
            {
                for (double d = step; d < len - 1; d += step)
                {
                    centers.Add(new[] { cxL, yT - d });
                    centers.Add(new[] { cxR, yT - d });
                }
            }

            dynamic black = app.CreateRGBColor(0, 0, 0);
            foreach (var ct in centers)
            {
                dynamic el = layer.CreateEllipse2(ct[0], ct[1], r, r);
                el.Fill.ApplyUniformFill(black);
                try { el.Outline.SetNoOutline(); } catch { }
            }
        }

        /// <summary>
        /// Mimaki/FineCut: уголки в углах блока, «смотрят» наружу от центра.
        /// Структура повторяет метки, которые генерирует сам FineCut (сверено с
        /// эталоном из FineCut 2026-07-08): ОДНА кривая с 4 открытыми Г-образными
        /// подпутями по 3 узла (плечо-вершина-плечо), абрис 1 мм, чёрный.
        /// </summary>
        private static void DrawCornerTicks(dynamic app, dynamic layer, MarkSettings m,
                                            SheetLayout sheet,
                                            double x1, double x2, double yT, double yB)
        {
            double c = m.Clearance ?? 2;
            double size = sheet.LargeMarks ? (m.SizeLarge ?? 25) : (m.SizeSmall ?? 15);
            double bx1 = x1 - c, bx2 = x2 + c;
            double byT = yT + c, byB = yB - c;

            dynamic curve = app.CreateCurve(app.ActiveDocument);

            // уголок: ломаная «кончик плеча → вершина → кончик плеча», плечи наружу
            AddCornerSubPath(curve, bx1, byT, -size, +size); // левый верхний
            AddCornerSubPath(curve, bx2, byT, +size, +size); // правый верхний
            AddCornerSubPath(curve, bx1, byB, -size, -size); // левый нижний
            AddCornerSubPath(curve, bx2, byB, +size, -size); // правый нижний

            // промежуточные метки по длинным сторонам; шаг задаётся в профиле
            // после теста на станке (§12 п.1) — пока intermediateStep = null → не ставим
            double len = sheet.ByMax - sheet.ByMin;
            double step = m.IntermediateStep ?? 0;
            if (m.IntermediateFrom.HasValue && len > m.IntermediateFrom.Value && step > 0)
            {
                for (double d = step; d < len - 1; d += step)
                {
                    double y = yT - d;
                    AddLineSubPath(curve, bx1, y, bx1 - size, y);
                    AddLineSubPath(curve, bx2, y, bx2 + size, y);
                }
            }

            dynamic sh = layer.CreateCurve(curve);
            try { sh.Fill.ApplyNoFill(); } catch { }
            sh.Outline.Width = m.StrokeWidth ?? 1.0; // FineCut рисует метки линией 1 мм
            ApplyFineCutMarkColor(app, sh);
        }

        /// <summary>
        /// FineCut распознаёт свои метки по спот-цвету «MimakiFCRM» из палитры
        /// «FC Color» (сверено с эталоном 2026-07-08). Если палитры на машине нет
        /// (FineCut не установлен) — подключаем свою копию fcinks.xml, которая
        /// лежит рядом с exe. Крайний случай — чёрный: метки печатаются,
        /// но автораспознавание FineCut работать не будет.
        /// </summary>
        private static void ApplyFineCutMarkColor(dynamic app, dynamic shape)
        {
            if (TryAssignSpot(shape)) return;

            // палитры нет — подключаем поставляемую с плагином
            try
            {
                string bundled = System.IO.Path.Combine(
                    AppDomain.CurrentDomain.BaseDirectory, "fcinks.xml");
                if (System.IO.File.Exists(bundled))
                {
                    app.Palettes.Open(bundled);
                    if (TryAssignSpot(shape)) return;
                }
            }
            catch { }

            try { shape.Outline.Color.RGBAssign(0, 0, 0); } catch { }
        }

        private static bool TryAssignSpot(dynamic shape)
        {
            const string fcPaletteGuid = "1628f72a-f059-48a6-ba07-eed57853b0dd";
            try { shape.Outline.Color.SpotAssignByName(fcPaletteGuid, "MimakiFCRM", 100); return true; }
            catch { }
            try { shape.Outline.Color.SpotAssignByName("FC Color", "MimakiFCRM", 100); return true; }
            catch { }
            return false;
        }

        private static void AddCornerSubPath(dynamic curve, double vx, double vy,
                                             double armX, double armY)
        {
            dynamic sp = curve.CreateSubPath(vx + armX, vy);
            sp.AppendLineSegment(vx, vy);
            sp.AppendLineSegment(vx, vy + armY);
        }

        private static void AddLineSubPath(dynamic curve, double x1, double y1,
                                           double x2, double y2)
        {
            dynamic sp = curve.CreateSubPath(x1, y1);
            sp.AppendLineSegment(x2, y2);
        }
    }
}
