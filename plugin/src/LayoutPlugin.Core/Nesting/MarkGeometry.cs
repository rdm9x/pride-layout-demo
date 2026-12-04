using LayoutPlugin.Core.Model;

namespace LayoutPlugin.Core.Nesting
{
    /// <summary>Расчёт зоны меток по периметру раскладки (§4, §7).</summary>
    public static class MarkGeometry
    {
        public static double Margin(MachineProfile p, bool largeMarks)
        {
            var m = p.Mark ?? new MarkSettings();
            switch (p.MarkType)
            {
                case "cornerTicks":
                    // уголок начинается в clearance от графики и уходит наружу на size
                    double size = largeMarks ? (m.SizeLarge ?? 25) : (m.SizeSmall ?? 15);
                    return size + (m.Clearance ?? 2);

                case "cameraDot":
                    // круг целиком за пределами графики: clearance + диаметр
                    return (m.Diameter ?? 6) + (m.Clearance ?? 3);

                case "frame":
                    return (m.Offset ?? 2) + (m.StrokeWidth ?? 0.5);

                default:
                    return 5;
            }
        }
    }
}
