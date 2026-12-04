using System;
using System.Collections.Generic;
using LayoutPlugin.Core.Model;
using LayoutPlugin.Core.Nesting;

namespace LayoutPlugin.Core.Corel
{
    public class BuildResult
    {
        public string Job;
        public string Project;
        public string Material;
        public MachineProfile Profile;
        public NestResult Nest;
        public List<int> PageIndexes = new List<int>();
        public DateTime BuiltAt;
    }

    /// <summary>
    /// Сборка страниц в текущем документе: слои Print / Cut / Marks (§9).
    /// Исходные макеты не модифицируются — работаем с дубликатами.
    /// </summary>
    public static class PageBuilder
    {
        // палитра цветов реза компании (§3) — для поиска готовых кривых реза в макете
        private static readonly int[][] PaletteCutColors =
        {
            new[] { 255, 0, 255 }, // Mimaki
            new[] { 255, 0, 0 },   // iEcho
            new[] { 0, 0, 255 },   // лазер
            new[] { 0, 160, 0 },   // фреза
        };

        public static BuildResult Build(CorelSession s, NestResult nest, NestRequest req,
                                        string job, string project = null, string material = null,
                                        Action<string> progress = null)
        {
            dynamic app = s.App;
            dynamic doc = s.RequireDocument();
            var p = req.Profile;
            var result = new BuildResult
            {
                Job = job,
                Project = project,
                Material = material,
                Profile = p,
                Nest = nest,
                BuiltAt = DateTime.Now,
            };

            bool oldOptimization = false, oldEvents = true;
            try { oldOptimization = (bool)app.Optimization; app.Optimization = true; } catch { }
            try { oldEvents = (bool)app.EventsEnabled; app.EventsEnabled = false; } catch { }
            try { doc.BeginCommandGroup("Раскладка: сборка"); } catch { }

            try
            {
                int total = nest.Sheets.Count;
                foreach (var sheet in nest.Sheets)
                {
                    progress?.Invoke($"Сборка листа {sheet.Index}/{total}…");

                    dynamic page = doc.AddPages(1);
                    page.SizeWidth = sheet.Width;
                    page.SizeHeight = sheet.Length;
                    result.PageIndexes.Add((int)page.Index);

                    // порядок создания = порядок снизу вверх: Print, Cut, Marks (§9).
                    // AddPages наследует структуру слоёв текущей страницы — если слои
                    // уже есть (пустые), переиспользуем их, иначе имена задваиваются.
                    dynamic printL = GetOrCreateLayer(page, "Print");
                    dynamic cutL = GetOrCreateLayer(page, "Cut");
                    dynamic marksL = GetOrCreateLayer(page, "Marks");

                    // Mimaki: уголки — на слой с именем FineCut прямо на странице сборки,
                    // чтобы плагин FineCut распознавал метки без экспорта
                    dynamic tickL = marksL;
                    if (p.MarkType == "cornerTicks" && !string.IsNullOrEmpty(p.CutFile?.MarksLayer))
                        tickL = GetOrCreateLayer(page, p.CutFile.MarksLayer);

                    // смещение страницы в координатах документа (Y в Corel — вверх)
                    double px = 0, pb = 0;
                    try { px = (double)page.LeftX; pb = (double)page.BottomY; } catch { }
                    double pageH = sheet.Length;

                    // Копии одного макета ставятся дубликатом готового «шаблона»
                    // (1–2 COM-вызова на копию вместо ~8): out-of-proc вызовы Corel
                    // дорогие, а приёмка требует 300 копий за 30 сек (§12 п.1).
                    var tplPrint = new Dictionary<Tuple<LayoutItem, bool>, dynamic>();
                    var tplCut = new Dictionary<Tuple<LayoutItem, bool>, dynamic>();
                    var tplPos = new Dictionary<Tuple<LayoutItem, bool>, double[]>();
                    double bleed = req.BleedEnabled ? req.Bleed : 0;

                    foreach (var pl in sheet.Items)
                    {
                        double left = px + pl.X;
                        double top = pb + pageH - pl.Y;
                        var key = Tuple.Create(pl.Item, pl.Rotated);

                        dynamic tpl;
                        if (tplPrint.TryGetValue(key, out tpl))
                        {
                            // копия шаблона: слой, стиль, размер и поворот уже готовы
                            var pos = tplPos[key];
                            tpl.Duplicate(left - pos[0], top - pos[1]);
                            dynamic cutT = tplCut[key];
                            if (cutT != null) cutT.Duplicate(left - pos[0], top - pos[1]);
                            continue;
                        }

                        dynamic src = pl.Item.Shape;
                        dynamic dup = src.Duplicate(0.0, 0.0);
                        dup.MoveToLayer(printL);
                        if (pl.Rotated) dup.Rotate(90.0);
                        dup.Move(left - (double)dup.LeftX, top - (double)dup.TopY);

                        // контур реза: сначала ищем готовую кривую в цвете палитры
                        // внутри макета (§6 п.5) — до растяжения, чтобы не масштабировать её
                        dynamic cutShape = null;
                        if (req.MakeCutContour)
                            cutShape = TryExtractCutCurve(dup, cutL);

                        // вылет: печать растягивается на bleed за контур реза
                        // с каждой стороны; рез идёт по исходному габариту
                        if (bleed > 0)
                        {
                            dup.SetSize(pl.W + 2 * bleed, pl.H + 2 * bleed);
                            dup.Move(left - bleed - (double)dup.LeftX,
                                     top + bleed - (double)dup.TopY);
                        }

                        if (req.MakeCutContour)
                        {
                            if (cutShape == null)
                                cutShape = cutL.CreateRectangle(left, top, left + pl.W, top - pl.H);
                            ApplyCutStyle(cutShape, p);
                        }

                        tplPrint[key] = dup;
                        tplCut[key] = cutShape;
                        tplPos[key] = new[] { left, top };
                    }

                    string caption = CaptionText(result, sheet.Index, total);
                    MarkDrawer.Draw(app, tickL, marksL, sheet, p, px, pb, pageH, caption);
                }
            }
            finally
            {
                try { doc.EndCommandGroup(); } catch { }
                try { app.EventsEnabled = oldEvents; } catch { }
                try { app.Optimization = oldOptimization; app.Refresh(); } catch { }
            }

            return result;
        }

        /// <summary>Текст подписи сборки: проект - материал - сборка - станок - дата - лист.
        /// Тот же текст используется как имя файла при экспорте (forFileName: «лист n-N»
        /// вместо «лист n/N», дата с точкой — без запрещённых в имени файла символов).</summary>
        public static string CaptionText(BuildResult r, int sheetIndex, int total, bool forFileName = false)
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(r.Project)) parts.Add(r.Project.Trim());
            if (!string.IsNullOrWhiteSpace(r.Material)) parts.Add(r.Material.Trim());
            if (!string.IsNullOrWhiteSpace(r.Job)) parts.Add(r.Job.Trim());
            parts.Add(r.Profile.Name);
            parts.Add(r.BuiltAt.ToString("yyyy-MM-dd HH.mm"));
            parts.Add(forFileName ? $"лист {sheetIndex}-{total}" : $"лист {sheetIndex}/{total}");
            return string.Join(" - ", parts);
        }

        private static dynamic GetOrCreateLayer(dynamic page, string name)
        {
            RemoveEmptyDuplicateLayers(page, name);
            dynamic existing = ComUtil.FindLayer(page, name);
            return existing != null ? existing : page.CreateLayer(name);
        }

        /// <summary>AddPages копирует структуру слоёв текущей страницы, поэтому на новой
        /// странице может оказаться несколько пустых слоёв с одним именем — оставляем один.</summary>
        private static void RemoveEmptyDuplicateLayers(dynamic page, string name)
        {
            try
            {
                bool kept = false;
                int n = (int)page.Layers.Count;
                for (int i = n; i >= 1; i--)
                {
                    dynamic l = ComUtil.Item(page.Layers, i);
                    if ((string)l.Name != name) continue;
                    if ((int)l.Shapes.Count != 0) { kept = true; continue; }
                    if (!kept) { kept = true; continue; }
                    l.Delete();
                }
            }
            catch
            {
                // не удалось почистить — не критично, слои просто задвоятся
            }
        }

        /// <summary>Ищет внутри дубликата кривую с абрисом в цвете палитры реза
        /// и переносит её на слой Cut (из печати она при этом уходит).</summary>
        private static dynamic TryExtractCutCurve(dynamic shape, dynamic cutLayer)
        {
            try
            {
                dynamic found = shape.Shapes.FindShapes();
                int n = (int)found.Count;
                for (int i = 1; i <= n; i++)
                {
                    dynamic ch = ComUtil.Item(found, i);
                    if (IsCutColored(ch))
                    {
                        ch.MoveToLayer(cutLayer);
                        return ch;
                    }
                }
            }
            catch
            {
                // не группа или нет доступа к дочерним фигурам — обычный случай
            }
            return null;
        }

        private static bool IsCutColored(dynamic sh)
        {
            try
            {
                dynamic col = sh.Outline.Color;
                int r = (int)col.RGBRed, g = (int)col.RGBGreen, b = (int)col.RGBBlue;
                foreach (var c in PaletteCutColors)
                    if (c[0] == r && c[1] == g && c[2] == b)
                        return true;
            }
            catch { }
            return false;
        }

        private static void ApplyCutStyle(dynamic shape, MachineProfile p)
        {
            try { shape.Fill.ApplyNoFill(); } catch { }
            shape.Outline.Width = CorelConst.HairlineMm;
            shape.Outline.Color.RGBAssign(p.CutColor[0], p.CutColor[1], p.CutColor[2]);
        }
    }
}
