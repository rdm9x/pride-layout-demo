using System.Collections.Generic;

namespace LayoutPlugin.Core.Model
{
    /// <summary>Профиль станка из profiles.json (см. §4–5 спецификации).</summary>
    public class MachineProfile
    {
        public string Id;
        public string Name;

        /// <summary>Цвет контура реза RGB.</summary>
        public int[] CutColor = { 255, 0, 255 };

        /// <summary>cornerTicks (Mimaki) | cameraDot (iEcho) | frame (лазер/фреза).</summary>
        public string MarkType = "frame";

        public MarkSettings Mark = new MarkSettings();

        public double GapDefault = 2;
        public double BleedDefault = 3;
        public bool AllowRotation = true;

        /// <summary>
        /// Не используется с 2026-07-08: зазор всегда считается от контура печати
        /// (габарит + вылет), печать соседних деталей не пересекается даже при зазоре 0.
        /// Поле оставлено для совместимости со старыми profiles.json.
        /// </summary>
        public string GapBetween = "bleed";

        public FieldSettings Field = new FieldSettings();
        public CutFileSettings CutFile = new CutFileSettings();

        public override string ToString() => string.IsNullOrEmpty(Name) ? Id : Name;
    }

    public class MarkSettings
    {
        // cornerTicks (Mimaki)
        public double? SizeSmall;
        public double? SizeLarge;
        public double? SizeThreshold;

        // cornerTicks + cameraDot
        public double? IntermediateFrom;
        /// <summary>Шаг промежуточных меток; null — не ставить (уточняется на тесте станка).</summary>
        public double? IntermediateStep;
        public double? Clearance;

        // cameraDot (iEcho)
        public double? Diameter;
        public int? MinCount;

        // frame (лазер/фреза)
        public double? StrokeWidth;
        public double? Offset;
    }

    public class FieldSettings
    {
        /// <summary>roll | sheet.</summary>
        public string Mode = "sheet";

        /// <summary>Пресеты [ширина, длина]; длина 0 — «по факту» (рулон).</summary>
        public List<double[]> Presets = new List<double[]>();
    }

    public class CutFileSettings
    {
        /// <summary>cdr | dxf.</summary>
        public string Format = "dxf";

        /// <summary>Имя слоя меток в файле реза (Mimaki: «Слой приводочной метки FC2»).</summary>
        public string MarksLayer;

        public bool IncludeMarks = true;
        public bool IncludeFrame = true;
    }
}
