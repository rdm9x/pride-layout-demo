using System.Diagnostics;
using System.Numerics;

namespace LayoutAgent;

// True-shape nesting on a raster (like eCut): every part is rasterized from its cut contour for each allowed
// angle, dilated by gap/2 + bleed, and placed bottom-left on an occupancy grid of the sheet. Several orderings,
// angle sets and placement scores are tried and the shortest result (fewest sheets, then shortest last sheet) wins.
// Coordinates: input contours in mm, Corel style (y up). Output: sheet coordinates in mm, origin at the page's
// top-left corner, y down (along the sheet length). A placement gives the angle (degrees, counter-clockwise, as in
// Corel's RotateEx) and where the contour's bbox center (the rotation center) lands.

public sealed class NestPart
{
    public string Id = "";
    public int Copies = 1;
    public int Order;                       // row order in «Варианты»; parts with equal geometry keep it
    public List<List<double[]>> Rings = []; // closed contours, mm, y up; holes are rings inside rings (even-odd)
}

public sealed class NestRequestFile
{
    public NestSettings Settings = new();
    public List<NestPart> Parts = [];
}

public sealed class NestSettings
{
    public double SheetWidth = 1220;   // across the material (filled first)
    public double SheetLength = 0;     // along the material; 0 = roll (one sheet up to MaxRollLength)
    public double Margin = 10;         // free band for marks on every side (preferred)
    public double MarginMin = 10;      // narrowest band allowed when it saves material
    public double Gap = 6;             // between neighbouring parts (between print areas), preferred
    public double GapMin = 6;          // narrowest gap allowed when it saves material
    public double Pad = 0;             // bleed reserved around every contour
    public double[] Angles = [0, 90];  // allowed angles
    public double Resolution = 0.5;    // mm per raster cell
    public double TimeLimitSec = 60;
    public bool TrimAll = false;       // roll: every sheet ends at its content (a sheet material keeps its length, only the last one is trimmed)
    public const double MaxRollLength = 30000;
}

public sealed class NestPlacement
{
    public string Id = "";
    public int Copy;
    public double Angle;
    public double Cx, Cy;                 // rotation center in sheet coordinates (mm, y down)
    public double Left, Top, Right, Bottom; // rotated contour bbox in sheet coordinates (without gap/bleed)
}

public sealed class NestSheet
{
    public int Index;
    public double Margin;                 // band for marks used on this sheet, mm
    public double Width, Length;          // page size, mm (last/roll sheet trimmed to content)
    public double UsedLength;             // content bottom + margin
    public List<NestPlacement> Items = [];
}

public sealed class NestResult
{
    public List<NestSheet> Sheets = [];
    public string Strategy = "";
    public double Utilization;            // contour area / used sheet area
    public double Resolution;             // raster actually used, mm
    public double Gap;                    // gap actually used, mm
    public double Seconds;
    public List<string> Tried = [];
}

public static class Nester
{
    sealed class Mask
    {
        public int W, H;                  // cells
        public int[][] Spans = [];        // per row: x0,x1,x0,x1,... (half-open, cells)
        public double Mx, My;             // world offset of cell (0,0) relative to the rotation center, mm (y down)
        public double BL, BT, BR, BB;     // rotated contour bbox relative to the center (no dilation), mm (y down)
        public int Cells;
    }

    sealed class Shape
    {
        public NestPart Part = null!;
        public int Index;
        public double Area;                // contour area, mm²
        public double BboxW, BboxH;
        public Dictionary<double, Mask> Masks = [];
        public string GeoKey = "";
    }

    sealed class Grid
    {
        public readonly int W, H, Words;
        public readonly ulong[] Bits;
        public int MaxY = -1;              // lowest occupied row (content end)
        public readonly Dictionary<(string, double), (int y, int x)> Hint = [];
        public Grid(int w, int h) { W = w; H = h; Words = (w + 63) >> 6; Bits = new ulong[(long)Words * h]; }

        // -1 if cells [a,b) of row y are free, else the last occupied cell in [a,b)
        public int LastOccupied(int y, int a, int b)
        {
            long row = (long)y * Words;
            int hi = b - 1;
            while (hi >= a)
            {
                int w = hi >> 6, bit = hi & 63;
                ulong word = Bits[row + w];
                int lo = Math.Max(a, w << 6);
                // keep bits lo..hi of this word
                ulong m = (bit == 63 ? ulong.MaxValue : (1UL << (bit + 1)) - 1) & ~((1UL << (lo & 63)) - 1);
                ulong v = word & m;
                if (v != 0) return (w << 6) + 63 - BitOperations.LeadingZeroCount(v);
                hi = lo - 1;
            }
            return -1;
        }

        public void Fill(int y, int a, int b)
        {
            long row = (long)y * Words;
            for (int x = a; x < b;)
            {
                int w = x >> 6, s = x & 63;
                int e = Math.Min(64, s + (b - x));
                ulong m = (e == 64 ? ulong.MaxValue : (1UL << e) - 1) & ~((1UL << s) - 1);
                Bits[row + w] |= m;
                x += e - s;
            }
        }
    }

    // Margins and gaps are flexible: Margin down to MarginMin and Gap down to GapMin in 1 mm steps. A narrower value is
    // taken only when it saves material (fewer sheets or a shorter last sheet); otherwise the widest gap and margin win.
    public static NestResult Nest(List<NestPart> parts, NestSettings s, Action<string>? log = null)
    {
        var sw = Stopwatch.StartNew();
        double len = s.SheetLength > 0 ? s.SheetLength : NestSettings.MaxRollLength;
        static List<double> Steps(double hi, double lo)
        {
            var l = new List<double> { hi };
            for (double v = Math.Floor(hi) - (Math.Floor(hi) == hi ? 1 : 0); v >= lo - 1e-9; v--) l.Add(v);
            if (lo < hi && !l.Contains(lo)) l.Add(lo);
            return l;
        }
        var margins = Steps(s.Margin, Math.Min(s.Margin, s.MarginMin));
        var gaps = Steps(s.Gap, Math.Min(s.Gap, s.GapMin));
        int combos = margins.Count * gaps.Count;
        NestResult? best = null;
        double bestScore = double.MaxValue;
        Exception? lastError = null;
        var tried = new List<string>();
        foreach (var g in gaps)
            foreach (var m in margins)
            {
                var sm = new NestSettings
                {
                    SheetWidth = s.SheetWidth, SheetLength = s.SheetLength, Margin = m, MarginMin = m, Gap = g, GapMin = g, Pad = s.Pad,
                    Angles = s.Angles, Resolution = s.Resolution, TimeLimitSec = s.TimeLimitSec / combos, TrimAll = s.TrimAll,
                };
                NestResult r;
                try { r = NestFixed(parts, sm); }
                catch (InvalidDataException ex) { lastError = ex; continue; }
                double score = Length(r, len);
                tried.AddRange(r.Tried.Select(x => $"зазор {g:0.#}, поля {m:0.#}: {x}"));
                if (best == null || score < bestScore - 1)
                {
                    best = r; bestScore = score;
                    best.Gap = g;
                    best.Strategy = $"зазор {g:0.#} мм, поля {m:0.#} мм, {r.Strategy}";
                }
            }
        if (best == null) throw lastError ?? new InvalidDataException("раскладка не удалась");
        // one long part sets the length of a roll file anyway: the placement fills rows, so also try narrower strips of the roll;
        // the short parts stack beside the long one, 630×1840 instead of 1240×1824 (a real order)
        double longest = parts.Max(p => Math.Max(Span(p, 0), Span(p, 1)));
        if (s.TrimAll && best.Sheets.Count == 1 && parts.Count > 1 && longest >= 0.8 * best.Sheets[0].UsedLength)
        {
            var pool = new List<(NestResult r, int n)> { (best, 0) };
            double margin = best.Sheets[0].Margin, curW = best.Sheets[0].Width;
            double minW = parts.Max(p => Math.Min(Span(p, 0), Span(p, 1))) + 2 * (s.Pad + margin);
            const int steps = 16;
            for (int k = 0; k < steps && curW - minW > 20; k++)
            {
                double w = Math.Floor(minW + (curW - minW) * k / steps);
                var sm = new NestSettings
                {
                    SheetWidth = w, SheetLength = s.SheetLength, Margin = margin, MarginMin = margin, Gap = best.Gap, GapMin = best.Gap, Pad = s.Pad,
                    Angles = s.Angles, Resolution = s.Resolution, TimeLimitSec = Math.Max(1, s.TimeLimitSec / 40), TrimAll = true,
                };
                NestResult r;
                try { r = NestFixed(parts, sm); }
                catch (InvalidDataException) { continue; }
                if (r.Sheets.Count != 1) continue;
                tried.Add($"полоса {w:0} мм: {r.Sheets[0].Width:0}×{r.Sheets[0].UsedLength:0}");
                r.Gap = best.Gap;
                r.Strategy = $"зазор {best.Gap:0.#} мм, поля {margin:0.#} мм, полоса {w:0} мм, {r.Strategy}";
                pool.Add((r, k + 1));
            }
            best = Choose(pool, x => x.r, x => x.n, len, s).r;
        }
        best.Tried = tried;
        best.Seconds = sw.Elapsed.TotalSeconds;
        log?.Invoke($"nest: {best.Strategy}, sheets {best.Sheets.Count}, last {best.Sheets[^1].UsedLength:0} mm, fill {best.Utilization:P0}, {tried.Count} variants in {best.Seconds:F1} s");
        return best;
    }

    static NestResult NestFixed(List<NestPart> parts, NestSettings s)
    {
        var sw = Stopwatch.StartNew();
        if (parts.Count == 0) throw new InvalidDataException("нечего раскладывать");
        double len = s.SheetLength > 0 ? s.SheetLength : NestSettings.MaxRollLength;
        // big parts (posters, 2 m stickers) do not need a 0.5 mm raster: keep masks about 1200 cells across
        double maxSide = parts.Max(p => Math.Max(p.Rings.SelectMany(r => r).Max(q => q[0]) - p.Rings.SelectMany(r => r).Min(q => q[0]),
                                                 p.Rings.SelectMany(r => r).Max(q => q[1]) - p.Rings.SelectMany(r => r).Min(q => q[1])));
        double res = Math.Max(s.Resolution, Math.Ceiling(maxSide / 1200 * 2) / 2);
        while ((s.SheetWidth / res) * (len / res) > 60e6) res *= 1.5;
        double halo = s.Gap / 2 + s.Pad;
        int gw = (int)Math.Floor((s.SheetWidth - 2 * s.Margin + s.Gap) / res + 1e-9);
        int gh = (int)Math.Floor((len - 2 * s.Margin + s.Gap) / res + 1e-9);
        if (gw <= 0 || gh <= 0) throw new InvalidDataException("лист меньше полей под метки");
        double gox = s.Margin - s.Gap / 2, goy = s.Margin - s.Gap / 2; // world position of grid cell (0,0)

        var angles = s.Angles.Select(a => ((a % 360) + 360) % 360).Distinct().ToArray();
        if (angles.Length == 0) angles = [0];
        var shapes = parts.Select((p, i) => BuildShape(p, i, angles, res, halo)).ToList();
        // parts with the same contour are one class for hints (variants of one die-cut)
        foreach (var sh in shapes)
        {
            var fits = sh.Masks.Where(kv => kv.Value.W <= gw && kv.Value.H <= gh).Select(kv => kv.Key).ToList();
            if (fits.Count == 0)
                throw new InvalidDataException($"«{sh.Part.Id}» ({sh.BboxW:0.#}×{sh.BboxH:0.#} мм) с зазором и вылетом не помещается на лист {s.SheetWidth:0}×{len:0} мм");
        }

        var orders = new (string name, Func<Shape, double> key)[]
        {
            ("площадь", sh => -sh.Area),
            ("длина", sh => -Math.Max(sh.BboxW, sh.BboxH)),
            ("ширина", sh => -Math.Min(sh.BboxW, sh.BboxH)),
        };
        var angleSets = new List<(string name, double[] set)> { ("все углы", angles) };
        if (angles.Length > 1) foreach (var a in angles.Take(4)) angleSets.Add(($"только {a:0}°", [a]));
        var scores = new (string name, Func<int, int, Mask, double> f)[]
        {
            ("низ", (x, y, m) => (y + m.H) * 1e6 + x),
            ("верх", (x, y, m) => y * 1e6 + x),
            ("центр", (x, y, m) => (y + m.H / 2.0) * 1e6 + x + m.W / 2.0),
            // column first: keeps a roll file narrow when one long part sets the length anyway
            ("лево", (x, y, m) => (x + m.W) * 1e6 + y + m.H),
        };

        var variants = new List<(int n, string name, double[] set, Func<Shape, double> okey, Func<int, int, Mask, double> sf)>();
        foreach (var (aname, aset) in angleSets)
            foreach (var (oname, okey) in orders)
                foreach (var (sname, sf) in scores)
                    // a single-angle set must fit every part
                    if (shapes.All(sh => aset.Any(a => sh.Masks[a].W <= gw && sh.Masks[a].H <= gh)))
                        variants.Add((variants.Count, $"{oname}/{aname}/{sname}", aset, okey, sf));

        var results = new System.Collections.Concurrent.ConcurrentBag<(int n, string name, NestResult r, double score)>();
        Parallel.ForEach(variants, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1) }, v =>
        {
            if (!results.IsEmpty && sw.Elapsed.TotalSeconds > s.TimeLimitSec) return;
            var queue = shapes.OrderBy(v.okey).ThenBy(sh => sh.Part.Order).ThenBy(sh => sh.Index)
                .SelectMany(sh => Enumerable.Range(1, Math.Max(1, sh.Part.Copies)).Select(c => (sh, c))).ToList();
            var r = Run(queue, v.set, v.sf, gw, gh, gox, goy, res, s, len);
            results.Add((v.n, v.name, r, Length(r, len)));
        });
        // shaped parts: spend the rest of the time on random orders (whole classes move together) and keep the best
        bool rectsOnly = shapes.All(sh => sh.Area >= 0.995 * sh.BboxW * sh.BboxH);
        if (!rectsOnly && shapes.Count > 1)
        {
            int seed = 0;
            while (sw.Elapsed.TotalSeconds < s.TimeLimitSec * 0.9)
            {
                int batch = Math.Max(1, Environment.ProcessorCount - 1), first = seed;
                seed += batch;
                Parallel.For(first, first + batch, k =>
                {
                    var rnd = new Random(k);
                    var keys = shapes.Select(sh => sh.GeoKey).Distinct().ToDictionary(g => g, _ => rnd.NextDouble());
                    var queue = shapes.OrderBy(sh => keys[sh.GeoKey]).ThenBy(sh => sh.Part.Order)
                        .SelectMany(sh => Enumerable.Range(1, Math.Max(1, sh.Part.Copies)).Select(c => (sh, c))).ToList();
                    var (sname, sf) = scores[k % scores.Length];
                    var r = Run(queue, angles, sf, gw, gh, gox, goy, res, s, len);
                    results.Add((1000 + k, $"случайный порядок {k}/все углы/{sname}", r, Length(r, len)));
                });
            }
        }
        // ties go to the earlier variant (all angles, area order) so the result is repeatable
        var win = Choose(results, x => x.r, x => x.n, len, s);
        var best = win.r;
        best.Strategy = win.name;
        var tried = results.Where(x => x.n < 1000).OrderBy(x => x.n).Select(x => $"{x.name}: листов {x.r.Sheets.Count}, последний {x.r.Sheets[^1].UsedLength:0} мм").ToList();

        best.Seconds = sw.Elapsed.TotalSeconds;
        if (results.Any(x => x.n >= 1000)) tried.Add($"случайных порядков: {results.Count(x => x.n >= 1000)}, лучший {results.Where(x => x.n >= 1000).Min(x => x.score):0}");
        best.Tried = tried;
        best.Resolution = res;
        double area = shapes.Sum(sh => sh.Area * Math.Max(1, sh.Part.Copies));
        double used = best.Sheets.Sum(sh => sh.Width * sh.UsedLength);
        best.Utilization = used > 0 ? area / used : 0;
        return best;
    }

    // fewer sheets, then a shorter last sheet
    static double Length(NestResult r, double len) => (r.Sheets.Count - 1) * len + r.Sheets[^1].UsedLength;

    static double Span(NestPart p, int axis) => p.Rings.SelectMany(r => r).Max(q => q[axis]) - p.Rings.SelectMany(r => r).Min(q => q[axis]);

    // The shortest result wins, ties to the earlier variant. A roll file is cut to its content both ways, so among results at most
    // ~2 % longer the one with the smallest area wins: the rest of the roll width stays free (the technologist, 26.10.2026: «перерасход»).
    // A wide short sticker sheet stays as it is: a narrow strip three times longer would take more roll.
    static T Choose<T>(IEnumerable<T> xs, Func<T, NestResult> res, Func<T, int> order, double len, NestSettings s)
    {
        var list = xs.ToList();
        double min = list.Min(x => Length(res(x), len));
        if (!s.TrimAll) return list.OrderBy(x => Math.Round(Length(res(x), len), 3)).ThenBy(order).First();
        return list.Where(x => Length(res(x), len) <= min + Math.Max(20, 0.02 * min))
                   .OrderBy(x => Math.Round(res(x).Sheets[^1].Width * res(x).Sheets[^1].UsedLength / 1e4))
                   .ThenBy(x => Length(res(x), len)).ThenBy(order).First();
    }
    static NestResult Run(List<(Shape sh, int copy)> queue, double[] angles, Func<int, int, Mask, double> score,
                          int gw, int gh, double gox, double goy, double res, NestSettings s, double len)
    {
        var grids = new List<Grid>();
        var sheets = new List<NestSheet>();
        foreach (var (sh, copy) in queue)
        {
            bool placed = false;
            for (int gi = 0; gi <= grids.Count && !placed; gi++)
            {
                if (gi == grids.Count) { grids.Add(new Grid(gw, gh)); sheets.Add(new NestSheet { Index = gi + 1, Margin = s.Margin, Width = s.SheetWidth, Length = len }); }
                var g = grids[gi];
                (int x, int y, double a, Mask m)? bestPos = null;
                double bestScore = double.MaxValue;
                foreach (var a in angles)
                {
                    var m = sh.Masks[a];
                    if (m.W > gw || m.H > gh) continue;
                    var hk = (sh.GeoKey, a);
                    var (hy, hx) = g.Hint.TryGetValue(hk, out var h) ? h : (0, 0);
                    var pos = Find(g, m, hy, hx);
                    if (pos == null) { g.Hint[hk] = (gh, 0); continue; }
                    g.Hint[hk] = (pos.Value.y, pos.Value.x);
                    double sc = score(pos.Value.x, pos.Value.y, m);
                    if (sc < bestScore) { bestScore = sc; bestPos = (pos.Value.x, pos.Value.y, a, m); }
                }
                if (bestPos == null) continue;
                var (px, py, pa, pm) = bestPos.Value;
                for (int r = 0; r < pm.H; r++)
                {
                    var sp = pm.Spans[r];
                    for (int k = 0; k < sp.Length; k += 2) g.Fill(py + r, px + sp[k], px + sp[k + 1]);
                }
                g.MaxY = Math.Max(g.MaxY, py + pm.H - 1);
                double cx = gox + px * res - pm.Mx, cy = goy + py * res - pm.My;
                sheets[gi].Items.Add(new NestPlacement
                {
                    Id = sh.Part.Id, Copy = copy, Angle = pa, Cx = cx, Cy = cy,
                    Left = cx + pm.BL, Top = cy + pm.BT, Right = cx + pm.BR, Bottom = cy + pm.BB,
                });
                placed = true;
            }
        }
        // drop sheets that stayed empty, trim the last one (and the roll) to the content
        for (int i = sheets.Count - 1; i >= 0; i--) if (sheets[i].Items.Count == 0) sheets.RemoveAt(i);
        foreach (var sh in sheets)
        {
            double bottom = sh.Items.Max(p => p.Bottom) + s.Pad;
            sh.UsedLength = Math.Min(len, Math.Ceiling(bottom + s.Margin));
        }
        var last = sheets[^1];
        last.Length = last.UsedLength;
        // a roll file is the size of its content both ways (old PRIME files: 1230×2586 on a 1270 roll)
        if (s.TrimAll) foreach (var sh in sheets) { sh.Length = sh.UsedLength; sh.Width = Math.Min(sh.Width, Math.Ceiling(sh.Items.Max(p => p.Right) + s.Pad + s.Margin)); }
        return new NestResult { Sheets = sheets };
    }

    // Lowest row, then leftmost column, where the mask fits; starts at the hint (copies of one class only move forward).
    static (int x, int y)? Find(Grid g, Mask m, int y0, int x0)
    {
        int hot = 0; // the row that collided last time usually collides again: test it first
        for (int y = y0; y <= g.H - m.H; y++)
        {
            int x = y == y0 ? x0 : 0;
            while (x <= g.W - m.W)
            {
                int jump = RowJump(g, m, hot, x, y);
                for (int r = 0; r < m.H && jump < 0; r++)
                    if (r != hot && (jump = RowJump(g, m, r, x, y)) >= 0) hot = r;
                if (jump < 0) return (x, y);
                x = Math.Max(x + 1, jump);
            }
        }
        return null;
    }

    static int RowJump(Grid g, Mask m, int r, int x, int y)
    {
        var sp = m.Spans[r];
        for (int k = 0; k < sp.Length; k += 2)
        {
            int occ = g.LastOccupied(y + r, x + sp[k], x + sp[k + 1]);
            if (occ >= 0) return occ + 1 - sp[k];
        }
        return -1;
    }

    static Shape BuildShape(NestPart p, int index, double[] angles, double res, double halo)
    {
        if (p.Rings.Count == 0 || p.Rings.All(r => r.Count < 3)) throw new InvalidDataException($"«{p.Id}»: пустой контур");
        var pts = p.Rings.SelectMany(r => r).ToList();
        double cx = (pts.Min(q => q[0]) + pts.Max(q => q[0])) / 2, cy = (pts.Min(q => q[1]) + pts.Max(q => q[1])) / 2;
        // centered, y down
        var rings = p.Rings.Where(r => r.Count >= 3).Select(r => r.Select(q => (x: q[0] - cx, y: -(q[1] - cy))).ToArray()).ToList();
        double area = Math.Abs(rings.Sum(SignedArea));
        // holes have opposite orientation only if the source says so; even-odd area: outer minus holes
        area = EvenOddArea(rings);
        var sh = new Shape
        {
            Part = p, Index = index, Area = area,
            BboxW = pts.Max(q => q[0]) - pts.Min(q => q[0]), BboxH = pts.Max(q => q[1]) - pts.Min(q => q[1]),
        };
        sh.GeoKey = GeometryKey(rings);
        foreach (var a in angles) sh.Masks[a] = Rasterize(rings, a, res, halo);
        return sh;
    }

    static string GeometryKey(List<(double x, double y)[]> rings)
        => string.Join("|", rings.Select(r => r.Length + ":" + string.Join(";", r.Take(64).Select(q => $"{Math.Round(q.x, 1)},{Math.Round(q.y, 1)}"))));

    static double SignedArea((double x, double y)[] r)
    {
        double a = 0;
        for (int i = 0, j = r.Length - 1; i < r.Length; j = i++) a += (r[j].x * r[i].y - r[i].x * r[j].y);
        return a / 2;
    }

    // a ring inside an odd number of other rings is a hole
    static double EvenOddArea(List<(double x, double y)[]> rings)
    {
        double total = 0;
        for (int i = 0; i < rings.Count; i++)
        {
            int depth = 0;
            for (int j = 0; j < rings.Count; j++) if (j != i && Inside(rings[j], rings[i][0])) depth++;
            total += (depth % 2 == 0 ? 1 : -1) * Math.Abs(SignedArea(rings[i]));
        }
        return Math.Max(total, 0);
    }

    static bool Inside((double x, double y)[] r, (double x, double y) p)
    {
        bool c = false;
        for (int i = 0, j = r.Length - 1; i < r.Length; j = i++)
            if ((r[i].y > p.y) != (r[j].y > p.y) && p.x < (r[j].x - r[i].x) * (p.y - r[i].y) / (r[j].y - r[i].y) + r[i].x) c = !c;
        return c;
    }

    static Mask Rasterize(List<(double x, double y)[]> rings, double angleDeg, double res, double halo)
    {
        // Corel angles are counter-clockwise with y up; our y is down, so rotate by -angle here
        double t = -angleDeg * Math.PI / 180, cs = Math.Cos(t), sn = Math.Sin(t);
        if (Math.Abs(cs) < 1e-12) cs = 0; if (Math.Abs(sn) < 1e-12) sn = 0;
        var rot = rings.Select(r => r.Select(q => (x: q.x * cs - q.y * sn, y: q.x * sn + q.y * cs)).ToArray()).ToList();
        double minX = rot.Min(r => r.Min(q => q.x)), maxX = rot.Max(r => r.Max(q => q.x));
        double minY = rot.Min(r => r.Min(q => q.y)), maxY = rot.Max(r => r.Max(q => q.y));
        int rad = (int)Math.Ceiling(halo / res - 1e-9);
        double mx = minX - rad * res, my = minY - rad * res;
        int w = (int)Math.Ceiling((maxX - mx) / res - 1e-9) + rad;
        int h = (int)Math.Ceiling((maxY - my) / res - 1e-9) + rad;

        // contour coverage per row: even-odd scanlines at several heights inside the cell row
        var rows = new List<(int a, int b)>[h];
        for (int j = 0; j < h; j++) rows[j] = [];
        const int S = 4;
        var xs = new List<double>();
        for (int j = rad; j < h - rad; j++)
        {
            for (int k = 0; k <= S; k++)
            {
                double y = my + (j + (k == 0 ? 1e-6 : k == S ? 1 - 1e-6 : (double)k / S)) * res;
                if (y < minY || y > maxY) continue;
                xs.Clear();
                foreach (var r in rot)
                    for (int i = 0, q = r.Length - 1; i < r.Length; q = i++)
                    {
                        var (x1, y1) = r[q]; var (x2, y2) = r[i];
                        if ((y1 > y) != (y2 > y)) xs.Add(x1 + (y - y1) * (x2 - x1) / (y2 - y1));
                    }
                xs.Sort();
                for (int i = 0; i + 1 < xs.Count; i += 2)
                    rows[j].Add(((int)Math.Floor((xs[i] - mx) / res + 1e-9), (int)Math.Ceiling((xs[i + 1] - mx) / res - 1e-9)));
            }
            // thin horizontal edges between samples: cover the cells the edges pass through
            double yTop = my + j * res, yBot = yTop + res;
            foreach (var r in rot)
                for (int i = 0, q = r.Length - 1; i < r.Length; q = i++)
                {
                    var (x1, y1) = r[q]; var (x2, y2) = r[i];
                    if (Math.Max(y1, y2) < yTop || Math.Min(y1, y2) > yBot) continue;
                    double ya = Math.Max(yTop, Math.Min(y1, y2)), yb = Math.Min(yBot, Math.Max(y1, y2));
                    double xa, xb;
                    if (Math.Abs(y2 - y1) < 1e-12) { xa = Math.Min(x1, x2); xb = Math.Max(x1, x2); }
                    else
                    {
                        double u1 = x1 + (ya - y1) * (x2 - x1) / (y2 - y1), u2 = x1 + (yb - y1) * (x2 - x1) / (y2 - y1);
                        xa = Math.Min(u1, u2); xb = Math.Max(u1, u2);
                    }
                    int ca = (int)Math.Floor((xa - mx) / res + 1e-9), cb = Math.Max(ca + 1, (int)Math.Ceiling((xb - mx) / res - 1e-9));
                    rows[j].Add((ca, cb));
                }
        }
        var baseRows = rows.Select(Merge).ToArray();

        // dilate by a disk of rad cells: row j takes rows j+dy widened by sqrt(rad² - dy²)
        var spans = new int[h][];
        int cells = 0;
        for (int j = 0; j < h; j++)
        {
            var acc = new List<(int a, int b)>();
            for (int dy = -rad; dy <= rad; dy++)
            {
                int src = j + dy;
                if (src < 0 || src >= h) continue;
                int wd = rad == 0 ? 0 : (int)Math.Ceiling(Math.Sqrt(Math.Max(0, rad * rad - (Math.Abs(dy) - 0.5) * (Math.Abs(dy) - 0.5))) - 1e-9);
                if (Math.Abs(dy) == rad && rad > 0) wd = Math.Max(wd, 1);
                foreach (var (a, b) in baseRows[src]) acc.Add((Math.Max(0, a - wd), Math.Min(w, b + wd)));
            }
            var m = Merge(acc);
            spans[j] = m.SelectMany(z => new[] { z.a, z.b }).ToArray();
            cells += m.Sum(z => z.b - z.a);
        }
        return new Mask
        {
            W = w, H = h, Spans = spans, Mx = mx, My = my, Cells = cells,
            BL = minX, BT = minY, BR = maxX, BB = maxY,
        };
    }

    static List<(int a, int b)> Merge(List<(int a, int b)> l)
    {
        var res = new List<(int a, int b)>();
        foreach (var z in l.Where(z => z.b > z.a).OrderBy(z => z.a))
        {
            if (res.Count > 0 && z.a <= res[^1].b) res[^1] = (res[^1].a, Math.Max(res[^1].b, z.b));
            else res.Add(z);
        }
        return res;
    }

    public static List<double[]> Rect(double w, double h) => [[0, 0], [w, 0], [w, h], [0, h]];
}
