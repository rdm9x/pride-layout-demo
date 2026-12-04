using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LayoutPlugin.Core.Model;
using LayoutPlugin.Core.Nesting;

namespace LayoutPlugin.Core.Corel
{
    public class ExportSettings
    {
        public bool Pdf = true;
        public bool CutFile = true;
        public string Folder;
        public string Job;
    }

    /// <summary>
    /// Экспорт собранных листов (§10). Запускается ТОЛЬКО вручную,
    /// после визуальной проверки сборки оператором.
    /// Naming: {job}_{profile}_L{n}_print.pdf / _cut.{cdr|dxf}.
    /// </summary>
    public static class Exporter
    {
        public static List<string> Export(CorelSession s, BuildResult build, ExportSettings es,
                                          Action<string> progress = null)
        {
            if (build == null || build.PageIndexes.Count == 0)
                throw new InvalidOperationException("Нет собранных листов — сначала нажмите «Собрать».");
            if (string.IsNullOrWhiteSpace(es.Folder))
                throw new InvalidOperationException("Укажите папку экспорта.");

            dynamic app = s.App;
            dynamic doc = s.RequireDocument();
            Directory.CreateDirectory(es.Folder);

            var p = build.Profile;
            var files = new List<string>();
            int total = build.PageIndexes.Count;

            for (int i = 0; i < total; i++)
            {
                int pageIndex = build.PageIndexes[i];
                var sheet = build.Nest.Sheets[i];
                dynamic page = ComUtil.Item(doc.Pages, pageIndex);
                // имя файла = подпись сборки (проект - материал - сборка - станок - дата - лист)
                string baseName = Sanitize(PageBuilder.CaptionText(build, i + 1, total, forFileName: true));

                if (es.Pdf)
                {
                    progress?.Invoke($"PDF печати: лист {i + 1}/{total}…");
                    string path = Path.Combine(es.Folder, baseName + "_print.pdf");
                    ExportPrintPdf(doc, page, pageIndex, path);
                    files.Add(path);
                }

                if (es.CutFile)
                {
                    progress?.Invoke($"Файл реза: лист {i + 1}/{total}…");
                    bool cdr = p.CutFile != null &&
                               string.Equals(p.CutFile.Format, "cdr", StringComparison.OrdinalIgnoreCase);
                    string path = Path.Combine(es.Folder, baseName + "_cut" + (cdr ? ".cdr" : ".dxf"));
                    if (cdr)
                        ExportCutCdr(app, doc, page, sheet, p, path);
                    else
                        ExportCutDxf(app, doc, page, path);
                    files.Add(path);
                }
            }

            return files;
        }

        /// <summary>PDF печати: слои Print + Marks; Cut скрывается на время экспорта (§10).</summary>
        private static void ExportPrintPdf(dynamic doc, dynamic page, int pageIndex, string path)
        {
            dynamic cut = ComUtil.FindLayer(page, "Cut");
            bool vis = true, prn = true;
            if (cut != null)
            {
                vis = (bool)cut.Visible;
                prn = (bool)cut.Printable;
                cut.Visible = false;
                cut.Printable = false;
            }
            try
            {
                dynamic ps = doc.PDFSettings;
                try { ps.TextAsCurves = true; } catch { }
                ps.PublishRange = CorelConst.pdfPageRange;
                ps.PageRange = pageIndex.ToString();
                doc.PublishToPDF(path);
            }
            finally
            {
                if (cut != null)
                {
                    cut.Visible = vis;
                    cut.Printable = prn;
                }
            }
        }

        /// <summary>DXF (iEcho/лазер/фреза): метки + контуры реза одной выборкой, 1:1 (§10).
        /// Сначала обычный ExportEx (работает на машинах с одной установкой Corel,
        /// VBA не нужен); при неудаче — VbaBridge (обход для машин с соседними
        /// установками Corel, где внешний ExportEx даёт TYPEMISMATCH).</summary>
        private static void ExportCutDxf(dynamic app, dynamic doc, dynamic page, string path)
        {
            page.Activate();
            doc.ClearSelection();
            AddLayerToSelection(page, "Cut");
            // подпись задания (текст) — только для печати, в файл реза не идёт
            AddLayerToSelection(page, "Marks", skipText: true);

            try
            {
                dynamic filter = doc.ExportEx(path, CorelConst.cdrDXF, CorelConst.cdrSelection);
                try { filter.Finish(); } catch { }
            }
            catch { /* прямой вызов недоступен — идём через VBA-мост */ }

            if (!File.Exists(path))
                VbaBridge.ExportSelectionDxf(app, path);
            // TODO M3: версия DXF под RDWorks/ArtCAM (R12/2000) — свойства фильтра (§12 п.3)
        }

        /// <summary>
        /// Mimaki: отдельный .cdr — метки в слое «Слой приводочной метки FC2»,
        /// контуры реза в обычном слое, без печатной графики (§4.1, §10).
        /// </summary>
        private static void ExportCutCdr(dynamic app, dynamic doc, dynamic page,
                                         SheetLayout sheet, MachineProfile p, string path)
        {
            page.Activate();
            string fcName = p.CutFile?.MarksLayer;
            if (string.IsNullOrEmpty(fcName))
                fcName = "Слой приводочной метки FC1"; // FineCut, метки «тип 1» (уголки)

            // уголки лежат на FC-слое страницы сборки (см. PageBuilder);
            // fallback на Marks — для сборок старых версий
            dynamic marks = ComUtil.FindLayer(page, fcName);
            if (marks == null) marks = ComUtil.FindLayer(page, "Marks");
            dynamic cut = ComUtil.FindLayer(page, "Cut");

            double px = 0, pb = 0;
            try { px = (double)page.LeftX; pb = (double)page.BottomY; } catch { }

            dynamic nd = app.CreateDocument();
            try
            {
                nd.Unit = CorelConst.cdrMillimeter;
                dynamic npage = nd.ActivePage;
                npage.SizeWidth = sheet.Width;
                npage.SizeHeight = sheet.Length;
                dynamic fcLayer = npage.CreateLayer(fcName);
                dynamic cutLayer = npage.CreateLayer("Cut");

                // подпись задания (текст) в слой меток FC2 не идёт —
                // FineCut ищет там только уголки приводки
                CopyLayerShapes(nd, marks, fcLayer, px, pb, skipText: true);
                CopyLayerShapes(nd, cut, cutLayer, px, pb);

                // сначала обычный SaveAs; при неудаче — VBA-мост (nd — активный документ)
                try { nd.SaveAs(path); }
                catch { /* прямой вызов недоступен — идём через VBA-мост */ }
                if (!File.Exists(path))
                    VbaBridge.SaveActiveDocument(app, path);
            }
            finally
            {
                try { nd.Close(); } catch { }
                try { doc.Activate(); } catch { }
            }
        }

        /// <summary>Перенос фигур слоя в другой документ через буфер с восстановлением позиции.</summary>
        private static void CopyLayerShapes(dynamic dstDoc, dynamic srcLayer, dynamic dstLayer,
                                            double px, double pb, bool skipText = false)
        {
            if (srcLayer == null) return;
            dynamic range = srcLayer.Shapes.All();
            if (skipText)
            {
                for (int i = (int)range.Count; i >= 1; i--)
                {
                    dynamic sh = ComUtil.Item(range, i);
                    int type = 0;
                    try { type = (int)sh.Type; } catch { }
                    if (type == CorelConst.cdrTextShape) range.Remove(i);
                }
            }
            if ((int)range.Count == 0) return;

            // позиция фигур относительно страницы-источника
            double left = (double)range.LeftX - px;
            double top = (double)range.TopY - pb;

            range.Copy();
            dstLayer.Activate();
            try { dstLayer.Paste(); }
            catch { dstDoc.ActiveLayer.Paste(); }

            dynamic pasted = dstDoc.SelectionRange;
            double npx = 0, npb = 0;
            try
            {
                npx = (double)dstDoc.ActivePage.LeftX;
                npb = (double)dstDoc.ActivePage.BottomY;
            }
            catch { }
            pasted.Move(npx + left - (double)pasted.LeftX, npb + top - (double)pasted.TopY);
        }

        private static void AddLayerToSelection(dynamic page, string layerName, bool skipText = false)
        {
            dynamic layer = ComUtil.FindLayer(page, layerName);
            if (layer == null) return;
            dynamic range = layer.Shapes.All();
            if (skipText)
            {
                for (int i = (int)range.Count; i >= 1; i--)
                {
                    dynamic sh = ComUtil.Item(range, i);
                    int type = 0;
                    try { type = (int)sh.Type; } catch { }
                    if (type == CorelConst.cdrTextShape) range.Remove(i);
                }
            }
            if ((int)range.Count > 0)
                range.AddToSelection();
        }

        private static string Sanitize(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) name = "job";
            foreach (var ch in Path.GetInvalidFileNameChars())
                name = name.Replace(ch, '_');
            return name.Trim();
        }
    }
}
