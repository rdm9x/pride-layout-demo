using System;
using System.Collections.Generic;

namespace LayoutPlugin.Core.Nesting
{
    public struct RectD
    {
        public double X, Y, W, H;

        public RectD(double x, double y, double w, double h)
        {
            X = x; Y = y; W = w; H = h;
        }

        internal const double Eps = 1e-6;

        public bool Contains(RectD o) =>
            o.X >= X - Eps && o.Y >= Y - Eps &&
            o.X + o.W <= X + W + Eps && o.Y + o.H <= Y + H + Eps;
    }

    /// <summary>
    /// Упаковка прямоугольников MaxRects, эвристика Bottom-Left:
    /// сначала заполняется вся ширина материала, затем раскладка продвигается
    /// по длине (Y) — минимизируем занятую длину рулона/листа.
    /// Повороты 0°/90° (§7 спецификации). Вставка по одному — порядок очереди
    /// сохраняется, копии одного макета ложатся рядом.
    /// </summary>
    public class MaxRectsBin
    {
        private readonly List<RectD> _free = new List<RectD>();

        public double Width { get; }
        public double Height { get; }
        public bool AllowRotation { get; }

        public MaxRectsBin(double width, double height, bool allowRotation)
        {
            Width = width;
            Height = height;
            AllowRotation = allowRotation;
            _free.Add(new RectD(0, 0, width, height));
        }

        public bool Insert(double w, double h, out RectD placed, out bool rotated)
        {
            placed = default;
            rotated = false;
            // Bottom-Left: минимальный верхний край (Y+H) — не тянуть раскладку
            // по длине; при равенстве — левее (X); затем плотнее (short side fit).
            double bestTop = double.MaxValue, bestX = double.MaxValue, bestShort = double.MaxValue;
            bool found = false;

            foreach (var fr in _free)
            {
                if (fr.W >= w - RectD.Eps && fr.H >= h - RectD.Eps)
                {
                    double top = fr.Y + h;
                    double sf = Math.Min(fr.W - w, fr.H - h);
                    if (Better(top, fr.X, sf, ref bestTop, ref bestX, ref bestShort))
                    {
                        placed = new RectD(fr.X, fr.Y, w, h);
                        rotated = false;
                        found = true;
                    }
                }

                if (AllowRotation && Math.Abs(w - h) > RectD.Eps &&
                    fr.W >= h - RectD.Eps && fr.H >= w - RectD.Eps)
                {
                    double top = fr.Y + w;
                    double sf = Math.Min(fr.W - h, fr.H - w);
                    if (Better(top, fr.X, sf, ref bestTop, ref bestX, ref bestShort))
                    {
                        placed = new RectD(fr.X, fr.Y, h, w);
                        rotated = true;
                        found = true;
                    }
                }
            }

            if (!found) return false;
            PlaceRect(placed);
            return true;
        }

        private static bool Better(double top, double x, double sf,
                                   ref double bestTop, ref double bestX, ref double bestShort)
        {
            bool better =
                top < bestTop - RectD.Eps ||
                (Math.Abs(top - bestTop) < RectD.Eps &&
                    (x < bestX - RectD.Eps ||
                     (Math.Abs(x - bestX) < RectD.Eps && sf < bestShort - RectD.Eps)));
            if (!better) return false;
            bestTop = top; bestX = x; bestShort = sf;
            return true;
        }

        private void PlaceRect(RectD node)
        {
            var newFree = new List<RectD>();

            for (int i = _free.Count - 1; i >= 0; i--)
            {
                var fr = _free[i];
                if (node.X >= fr.X + fr.W - RectD.Eps || node.X + node.W <= fr.X + RectD.Eps ||
                    node.Y >= fr.Y + fr.H - RectD.Eps || node.Y + node.H <= fr.Y + RectD.Eps)
                    continue; // не пересекаются

                _free.RemoveAt(i);

                if (node.X - fr.X > RectD.Eps)
                    newFree.Add(new RectD(fr.X, fr.Y, node.X - fr.X, fr.H));

                double nodeRight = node.X + node.W, frRight = fr.X + fr.W;
                if (frRight - nodeRight > RectD.Eps)
                    newFree.Add(new RectD(nodeRight, fr.Y, frRight - nodeRight, fr.H));

                if (node.Y - fr.Y > RectD.Eps)
                    newFree.Add(new RectD(fr.X, fr.Y, fr.W, node.Y - fr.Y));

                double nodeBottom = node.Y + node.H, frBottom = fr.Y + fr.H;
                if (frBottom - nodeBottom > RectD.Eps)
                    newFree.Add(new RectD(fr.X, nodeBottom, fr.W, frBottom - nodeBottom));
            }

            _free.AddRange(newFree);
            PruneFreeList();
        }

        private void PruneFreeList()
        {
            for (int i = 0; i < _free.Count; i++)
            {
                for (int j = i + 1; j < _free.Count; j++)
                {
                    if (_free[j].Contains(_free[i]))
                    {
                        _free.RemoveAt(i);
                        i--;
                        break;
                    }
                    if (_free[i].Contains(_free[j]))
                    {
                        _free.RemoveAt(j);
                        j--;
                    }
                }
            }
        }
    }
}
