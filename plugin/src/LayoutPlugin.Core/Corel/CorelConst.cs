namespace LayoutPlugin.Core.Corel
{
    /// <summary>
    /// Числовые значения enum'ов CorelDRAW для позднего связывания.
    /// Сверены 2026-07-07 с VGCoreAuto.tlb установленного CorelDRAW 2022 (24.2).
    /// </summary>
    public static class CorelConst
    {
        // cdrUnit
        public const int cdrMillimeter = 3;

        // cdrFilter (сверено с VGCoreAuto.tlb, CorelDRAW 2022 24.2)
        public const int cdrCDR = 1795;
        public const int cdrDXF = 1296;

        // cdrExportRange (сверено с VGCoreAuto.tlb)
        public const int cdrSelection = 2;

        // pdfExportRange
        public const int pdfPageRange = 3;

        // cdrShapeType
        public const int cdrTextShape = 6;

        /// <summary>Толщина «hairline»-абриса контура реза, мм.</summary>
        public const double HairlineMm = 0.01;
    }
}
