using System;

namespace LayoutPlugin.Core.Model
{
    /// <summary>Один макет из выделения: строка таблицы тиражей.</summary>
    public class LayoutItem
    {
        public string Name;
        public double WidthMm;
        public double HeightMm;
        public int Copies = 1;

        /// <summary>Динамическая ссылка на Corel Shape (живёт, пока открыт документ-источник).</summary>
        public object Shape;

        /// <summary>StaticID фигуры в Corel — для контроля дублей при повторном «Взять выделенное».</summary>
        public int StaticId;

        public string SizeText => $"{WidthMm:0.#} × {HeightMm:0.#}";
    }
}
