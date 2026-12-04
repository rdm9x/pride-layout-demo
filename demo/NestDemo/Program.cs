// Консольное демо ядра LayoutPlugin: тот же NestingEngine.Pack, что вызывает панель
// в CorelDRAW, но вход — JSON-файл задания, выход — JSON раскладки в stdout.
//
//   dotnet run --project demo/NestDemo -- demo/examples/laser-sheet.json [docs/profiles.json]
//
// Формат вывода совпадает с `python3 demo/nest_demo.py <job> --json` — CI сравнивает
// оба вывода и падает при расхождении больше 1e-6 мм.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using LayoutPlugin.Core.Model;
using LayoutPlugin.Core.Nesting;

internal static class Program
{
    private static int Main(string[] args)
    {
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        if (args.Length < 1)
        {
            Console.Error.WriteLine("usage: NestDemo <job.json> [profiles.json]");
            return 2;
        }

        string jobPath = Path.GetFullPath(args[0]);
        string profilesPath = args.Length > 1
            ? args[1]
            : Path.Combine(Path.GetDirectoryName(jobPath), "..", "..", "docs", "profiles.json");

        var job = JsonNode.Parse(File.ReadAllText(jobPath));
        var profiles = JsonNode.Parse(File.ReadAllText(profilesPath))["profiles"].AsArray();
        string profileId = (string)job["profile"];
        var pj = profiles.FirstOrDefault(p => (string)p["id"] == profileId)
                 ?? throw new ArgumentException("Нет профиля " + profileId);
        var profile = ToProfile(pj);

        var items = job["items"].AsArray().Select(i => new LayoutItem
        {
            Name = (string)i["name"],
            WidthMm = (double)i["w"],
            HeightMm = (double)i["h"],
            Copies = (int?)i["copies"] ?? 1,
        }).ToList();

        var field = job["field"].AsArray();
        var req = new NestRequest
        {
            Items = items,
            Profile = profile,
            FieldWidth = (double)field[0],
            FieldLength = (double)field[1],
            Gap = (double?)job["gap"] ?? profile.GapDefault,
            Bleed = (double?)job["bleed"] ?? profile.BleedDefault,
            BleedEnabled = (bool?)job["bleedEnabled"] ?? false,
            AllowRotation = (bool?)job["allowRotation"] ?? profile.AllowRotation,
        };

        NestResult res;
        try { res = NestingEngine.Pack(req); }
        catch (NestingException ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }

        var outSheets = new JsonArray();
        foreach (var sh in res.Sheets)
        {
            var its = new JsonArray();
            foreach (var p in sh.Items)
                its.Add(new JsonObject
                {
                    ["item"] = items.IndexOf(p.Item),
                    ["copy"] = p.CopyIndex,
                    ["x"] = p.X, ["y"] = p.Y, ["w"] = p.W, ["h"] = p.H,
                    ["rotated"] = p.Rotated,
                });
            outSheets.Add(new JsonObject
            {
                ["index"] = sh.Index,
                ["width"] = sh.Width,
                ["length"] = sh.Length,
                ["margin"] = sh.Margin,
                ["largeMarks"] = sh.LargeMarks,
                ["bbox"] = new JsonArray(sh.BxMin, sh.ByMin, sh.BxMax, sh.ByMax),
                ["items"] = its,
            });
        }
        var root = new JsonObject { ["roll"] = res.Roll, ["sheets"] = outSheets };
        Console.WriteLine(root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }

    private static double? D(JsonNode n) => n == null ? (double?)null : (double)n;

    private static MachineProfile ToProfile(JsonNode p)
    {
        var m = p["mark"] ?? new JsonObject();
        var f = p["field"] ?? new JsonObject();
        return new MachineProfile
        {
            Id = (string)p["id"],
            Name = (string)p["name"],
            MarkType = (string)p["markType"] ?? "frame",
            GapDefault = D(p["gapDefault"]) ?? 2,
            BleedDefault = D(p["bleedDefault"]) ?? 3,
            AllowRotation = (bool?)p["allowRotation"] ?? true,
            Field = new FieldSettings { Mode = (string)f["mode"] ?? "sheet" },
            Mark = new MarkSettings
            {
                SizeSmall = D(m["sizeSmall"]),
                SizeLarge = D(m["sizeLarge"]),
                SizeThreshold = D(m["sizeThreshold"]),
                IntermediateFrom = D(m["intermediateFrom"]),
                IntermediateStep = D(m["intermediateStep"]),
                Clearance = D(m["clearance"]),
                Diameter = D(m["diameter"]),
                MinCount = (int?)m["minCount"],
                StrokeWidth = D(m["strokeWidth"]),
                Offset = D(m["offset"]),
            },
        };
    }
}
