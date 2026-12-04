using Microsoft.CSharp.RuntimeBinder;

namespace LayoutPlugin.Core.Corel
{
    internal static class ComUtil
    {
        /// <summary>Элемент COM-коллекции по индексу (1-based) — с запасным путём через .Item.</summary>
        public static dynamic Item(dynamic collection, int index)
        {
            try { return collection[index]; }
            catch (RuntimeBinderException) { return collection.Item[index]; }
        }

        /// <summary>Слой страницы по имени; null, если не найден.</summary>
        public static dynamic FindLayer(dynamic page, string name)
        {
            try
            {
                dynamic byName = page.Layers[name];
                if (byName != null) return byName;
            }
            catch { }

            try
            {
                int n = (int)page.Layers.Count;
                for (int i = 1; i <= n; i++)
                {
                    dynamic l = Item(page.Layers, i);
                    if ((string)l.Name == name) return l;
                }
            }
            catch { }
            return null;
        }
    }
}
