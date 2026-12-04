using System;
using System.Collections.Generic;
using System.Linq;
using LayoutPlugin.Core.Model;

namespace LayoutPlugin.Core.Nesting
{
    public class NestingException : Exception
    {
        public NestingException(string message) : base(message) { }
    }

    public class NestRequest
    {
        public List<LayoutItem> Items;
        public MachineProfile Profile;

        /// <summary>Ширина поля материала, мм.</summary>
        public double FieldWidth;

        /// <summary>Длина поля, мм; 0 — «по факту» (только рулон).</summary>
        public double FieldLength;

        public double Gap;
        public double Bleed;
        public bool BleedEnabled;

        /// <summary>Строить контур реза по габариту макета (или готовой кривой в цвете палитры).
        /// Выключено — раскладываются только печатные файлы, слой Cut пуст.</summary>
        public bool MakeCutContour = true;

        public bool AllowRotation;
    }

    /// <summary>Размещение одной копии. X,Y — левый верхний угол габарита (контура реза)
    /// от левого верхнего угла листа, мм; ось Y — вниз.</summary>
    public class Placement
    {
        public LayoutItem Item;
        public int CopyIndex;
        public double X, Y;
        public double W, H; // габарит с учётом поворота
        public bool Rotated;
    }

    public class SheetLayout
    {
        public int Index;               // 1..N
        public double Width, Length;    // размер страницы, мм
        public double Margin;           // зона меток по периметру
        public bool LargeMarks;         // Mimaki: уголки 25 вместо 15
        public double Pad;              // вылет, заложенный в раскладку

        /// <summary>Полоса под служебную подпись внизу сборки, внутри рамки/меток.</summary>
        public double CaptionBand;

        public List<Placement> Items = new List<Placement>();

        // bbox графики с вылетами (top-down координаты) — база для меток
        public double BxMin, ByMin, BxMax, ByMax;
    }

    public class NestResult
    {
        public List<SheetLayout> Sheets = new List<SheetLayout>();
        public bool Roll;
    }

    public static class NestingEngine
    {
        /// <summary>Максимальная длина одной страницы рулона; сверх — новый лист.</summary>
        public const double MaxRollLength = 30000;

        /// <summary>Округление длины рулонной страницы вверх, мм (§7).</summary>
        public const double RollRounding = 10;

        /// <summary>Высота полосы под служебную подпись внизу сборки, мм.
        /// Полоса внутри рамки/меток — подпись не раздувает габарит сборки.</summary>
        public const double CaptionBandMm = 4;

        public static NestResult Pack(NestRequest r)
        {
            if (r.Items == null || r.Items.Count == 0)
                throw new NestingException("Список макетов пуст.");

            var p = r.Profile;
            bool roll = p.Field != null && p.Field.Mode == "roll";
            // Зазор считается от контура ПЕЧАТИ (габарит + вылет), а не от контура реза:
            // печать соседних деталей не пересекается даже при зазоре 0
            // (замечание оператора 2026-07-08; ранее для iEcho вылет не резервировался).
            double pad = r.BleedEnabled ? r.Bleed : 0;

            // Mimaki: размер уголка зависит от длины сборки → до двух проходов
            bool large = false;
            for (int attempt = 0; ; attempt++)
            {
                double margin = MarkGeometry.Margin(p, large);
                var result = PackOnce(r, roll, pad, margin, large);

                double threshold = p.Mark?.SizeThreshold ?? double.MaxValue;
                double maxDim = result.Sheets.Count == 0
                    ? 0
                    : result.Sheets.Max(s => Math.Max(s.Width, s.Length));

                if (p.MarkType == "cornerTicks" && !large && attempt == 0 && maxDim > threshold)
                {
                    large = true;
                    continue;
                }
                return result;
            }
        }

        private static NestResult PackOnce(NestRequest r, bool roll, double pad, double margin, bool large)
        {
            double fieldLen = r.FieldLength > 0 ? r.FieldLength : (roll ? MaxRollLength : 0);
            if (fieldLen <= 0)
                throw new NestingException("Для листового станка укажите длину поля (Д).");

            double usableW = r.FieldWidth - 2 * margin;
            double usableH = fieldLen - 2 * margin - CaptionBandMm; // полоса подписи внизу
            if (usableW <= 0 || usableH <= 0)
                throw new NestingException("Поле меньше зоны меток — увеличьте размеры поля.");

            // трюк с зазором: каждый прямоугольник расширяем на gap, контейнер — тоже,
            // тогда крайние детали прижимаются к зоне меток без потери gap по периметру
            double binW = usableW + r.Gap;
            double binH = usableH + r.Gap;

            // очередь: группируем копии одного макета, крупные макеты первыми (§7);
            // сортировка по площади в паре с Bottom-Left даёт лучшее заполнение
            // (сортировка по длинной стороне проверена 2026-07-08 — хуже)
            var queue = r.Items
                .Select((it, idx) => new { it, idx })
                .OrderByDescending(x => x.it.WidthMm * x.it.HeightMm)
                .ThenBy(x => x.idx)
                .SelectMany(x => Enumerable.Range(1, Math.Max(1, x.it.Copies))
                    .Select(c => new { x.it, x.idx, copy = c }))
                .ToList();

            var bins = new List<MaxRectsBin>();
            var sheets = new List<SheetLayout>();

            foreach (var q in queue)
            {
                double w = q.it.WidthMm + 2 * pad + r.Gap;
                double h = q.it.HeightMm + 2 * pad + r.Gap;

                bool fits = (w <= binW + RectD.Eps && h <= binH + RectD.Eps) ||
                            (r.AllowRotation && h <= binW + RectD.Eps && w <= binH + RectD.Eps);
                if (!fits)
                    throw new NestingException(
                        $"Строка {q.idx + 1} («{q.it.Name}», {q.it.WidthMm:0.#}×{q.it.HeightMm:0.#} мм): " +
                        "деталь с зазором, вылетом и зоной меток не помещается в поле.");

                RectD node = default;
                bool rot = false;
                int binIdx = -1;
                for (int i = 0; i < bins.Count; i++)
                {
                    if (bins[i].Insert(w, h, out node, out rot)) { binIdx = i; break; }
                }
                if (binIdx < 0)
                {
                    var bin = new MaxRectsBin(binW, binH, r.AllowRotation);
                    if (!bin.Insert(w, h, out node, out rot))
                        throw new NestingException($"Строка {q.idx + 1} («{q.it.Name}»): деталь не поместилась даже на пустой лист.");
                    bins.Add(bin);
                    sheets.Add(new SheetLayout
                    {
                        Index = sheets.Count + 1,
                        Width = r.FieldWidth,
                        Length = fieldLen,
                        Margin = margin,
                        LargeMarks = large,
                        Pad = pad,
                        CaptionBand = CaptionBandMm,
                    });
                    binIdx = bins.Count - 1;
                }

                double gw = rot ? q.it.HeightMm : q.it.WidthMm;
                double gh = rot ? q.it.WidthMm : q.it.HeightMm;
                sheets[binIdx].Items.Add(new Placement
                {
                    Item = q.it,
                    CopyIndex = q.copy,
                    X = margin + node.X + pad,
                    Y = margin + node.Y + pad,
                    W = gw,
                    H = gh,
                    Rotated = rot,
                });
            }

            foreach (var sh in sheets)
            {
                sh.BxMin = sh.Items.Min(i => i.X) - sh.Pad;
                sh.ByMin = sh.Items.Min(i => i.Y) - sh.Pad;
                sh.BxMax = sh.Items.Max(i => i.X + i.W) + sh.Pad;
                // снизу — полоса подписи, рамка/метки охватывают её
                sh.ByMax = sh.Items.Max(i => i.Y + i.H) + sh.Pad + sh.CaptionBand;

                if (roll && !(r.FieldLength > 0))
                {
                    double len = sh.ByMax + sh.Margin;
                    sh.Length = Math.Ceiling(len / RollRounding) * RollRounding;
                }
            }

            var res = new NestResult { Roll = roll };
            res.Sheets.AddRange(sheets);
            return res;
        }
    }
}
