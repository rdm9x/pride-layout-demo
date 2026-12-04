using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using LayoutPlugin.Core.Model;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;

namespace LayoutPlugin.Core.Config
{
    /// <summary>
    /// Загрузка профилей станков из %AppData%\LayoutPlugin\profiles.json.
    /// Файл создаётся с дефолтами при первом запуске; правки — без пересборки кода.
    /// </summary>
    public static class ProfileStore
    {
        public static string Dir =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LayoutPlugin");

        public static string FilePath => Path.Combine(Dir, "profiles.json");

        private static JsonSerializerSettings JsonSettings => new JsonSerializerSettings
        {
            ContractResolver = new CamelCasePropertyNamesContractResolver(),
            NullValueHandling = NullValueHandling.Ignore,
        };

        public static List<MachineProfile> Load()
        {
            Directory.CreateDirectory(Dir);
            if (!File.Exists(FilePath))
                File.WriteAllText(FilePath, DefaultJson, new UTF8Encoding(false));

            var root = JsonConvert.DeserializeObject<ProfilesRoot>(File.ReadAllText(FilePath), JsonSettings);
            if (root?.Profiles == null || root.Profiles.Count == 0)
                throw new InvalidOperationException(
                    "В profiles.json нет ни одного профиля. Удалите файл, чтобы восстановить дефолты:\n" + FilePath);
            return root.Profiles;
        }

        /// <summary>Материалы для подписи сборки. Правятся в profiles.json ("materials");
        /// если в файле списка нет — дефолтный список производства.</summary>
        public static List<string> LoadMaterials()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    var root = JsonConvert.DeserializeObject<ProfilesRoot>(
                        File.ReadAllText(FilePath), JsonSettings);
                    if (root?.Materials != null && root.Materials.Count > 0)
                        return root.Materials;
                }
            }
            catch { }
            return new List<string>(DefaultMaterials);
        }

        /// <summary>Дефолтный список материалов (данные производства, 2026-07).</summary>
        public static readonly string[] DefaultMaterials =
        {
            "Самоклейка прозрачная",
            "Самоклейка белая",
            "Спайдер прозрачный",
            "Спайдер белый",
            "Фера",
            "Магнофилм",
            "Бумага",
            "ПВХ Белый",
            "ПВХ черный",
            "Акрил",
            "ПЭТ",
            "Полистирол",
            "Баннер",
            "Ткань",
            "Серебро",
            "Золото",
            "Картон",
        };

        private class ProfilesRoot
        {
            public List<MachineProfile> Profiles = null; // заполняет Json.NET
            public List<string> Materials = null;
        }

        /// <summary>Дефолтные профили — данные производства, §4 спецификации.
        /// Пресеты поля: ПЕРВОЕ число — ширина материала (заполняется сразу),
        /// ВТОРОЕ — длина (по ней идёт раскладка); 0 = «по факту» (рулон).</summary>
        private const string DefaultJson = @"{
  ""profiles"": [
    {
      ""id"": ""mimaki"",
      ""name"": ""Плоттер Mimaki CG-130AR"",
      ""cutColor"": [255, 0, 255],
      ""markType"": ""cornerTicks"",
      ""mark"": {
        ""sizeSmall"": 15,
        ""sizeLarge"": 25,
        ""sizeThreshold"": 1500,
        ""intermediateFrom"": 1200,
        ""intermediateStep"": null,
        ""clearance"": 2,
        ""strokeWidth"": 1.0
      },
      ""gapDefault"": 2,
      ""bleedDefault"": 3,
      ""allowRotation"": true,
      ""gapBetween"": ""bleed"",
      ""field"": {
        ""mode"": ""roll"",
        ""presets"": [[1000, 0], [1070, 0], [1270, 0], [1370, 0], [1520, 0]]
      },
      ""cutFile"": {
        ""format"": ""cdr"",
        ""marksLayer"": ""Слой приводочной метки FC1""
      }
    },
    {
      ""id"": ""iecho"",
      ""name"": ""Раскройщик iEcho TK4S3216"",
      ""cutColor"": [255, 0, 0],
      ""markType"": ""cameraDot"",
      ""mark"": {
        ""diameter"": 6,
        ""minCount"": 4,
        ""intermediateFrom"": 3000,
        ""intermediateStep"": 1000,
        ""clearance"": 3
      },
      ""gapDefault"": 4,
      ""bleedDefault"": 3,
      ""allowRotation"": true,
      ""gapBetween"": ""cut"",
      ""field"": {
        ""mode"": ""sheet"",
        ""presets"": [[1600, 3200]]
      },
      ""cutFile"": {
        ""format"": ""dxf"",
        ""includeMarks"": true
      }
    },
    {
      ""id"": ""laser"",
      ""name"": ""Лазер (RDWorks)"",
      ""cutColor"": [0, 0, 255],
      ""markType"": ""frame"",
      ""mark"": {
        ""strokeWidth"": 0.5,
        ""offset"": 2
      },
      ""gapDefault"": 3,
      ""bleedDefault"": 5,
      ""allowRotation"": true,
      ""gapBetween"": ""bleed"",
      ""field"": {
        ""mode"": ""sheet"",
        ""presets"": [[600, 900]]
      },
      ""cutFile"": {
        ""format"": ""dxf"",
        ""includeFrame"": true
      }
    },
    {
      ""id"": ""mill"",
      ""name"": ""Фреза Multicut 3000"",
      ""cutColor"": [0, 160, 0],
      ""markType"": ""frame"",
      ""mark"": {
        ""strokeWidth"": 0.5,
        ""offset"": 5
      },
      ""gapDefault"": 8,
      ""bleedDefault"": 5,
      ""allowRotation"": true,
      ""gapBetween"": ""bleed"",
      ""field"": {
        ""mode"": ""sheet"",
        ""presets"": [[2100, 3100]]
      },
      ""cutFile"": {
        ""format"": ""dxf"",
        ""includeFrame"": true
      }
    }
  ],
  ""materials"": [
    ""Самоклейка прозрачная"",
    ""Самоклейка белая"",
    ""Спайдер прозрачный"",
    ""Спайдер белый"",
    ""Фера"",
    ""Магнофилм"",
    ""Бумага"",
    ""ПВХ Белый"",
    ""ПВХ черный"",
    ""Акрил"",
    ""ПЭТ"",
    ""Полистирол"",
    ""Баннер"",
    ""Ткань"",
    ""Серебро"",
    ""Золото"",
    ""Картон""
  ]
}
";
    }
}
