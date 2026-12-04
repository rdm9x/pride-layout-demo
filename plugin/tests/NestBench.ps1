# Бенчмарк нестинга без Corel: длина занятой области и % заполнения на типовых наборах.
# Запуск (после dotnet build -c Release):
#   powershell -NoProfile -ExecutionPolicy Bypass -File tests\NestBench.ps1
# Базовые цифры v1.0.1 — в README.md (раздел «Нестинг в цифрах»);
# тот же бенчмарк без Windows: python3 demo/nest_demo.py --bench
$ErrorActionPreference = 'Stop'
$bin = Join-Path $PSScriptRoot '..\src\LayoutPlugin.App\bin\Release\net48'
Add-Type -Path (Join-Path $bin 'Newtonsoft.Json.dll')
Add-Type -Path (Join-Path $bin 'LayoutPlugin.Core.dll')

function NewItem($name, $w, $h, $copies) {
    $it = New-Object LayoutPlugin.Core.Model.LayoutItem
    $it.Name = $name; $it.WidthMm = $w; $it.HeightMm = $h; $it.Copies = $copies
    return $it
}

$profiles = [LayoutPlugin.Core.Config.ProfileStore]::Load()
$mimaki = $profiles | Where-Object { $_.Id -eq 'mimaki' }
$laser = $profiles | Where-Object { $_.Id -eq 'laser' }

function Bench($label, $items, $profile, $fw, $fl, $gap) {
    $list = New-Object 'System.Collections.Generic.List[LayoutPlugin.Core.Model.LayoutItem]'
    foreach ($x in $items) { $list.Add($x) }
    $req = New-Object LayoutPlugin.Core.Nesting.NestRequest
    $req.Items = $list
    $req.Profile = $profile
    $req.FieldWidth = $fw
    $req.FieldLength = $fl
    $req.Gap = $gap
    $req.BleedEnabled = $false
    $req.MakeCutContour = $true
    $req.AllowRotation = $true
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $nest = [LayoutPlugin.Core.Nesting.NestingEngine]::Pack($req)
    $ms = $sw.ElapsedMilliseconds

    $area = 0.0
    foreach ($it in $items) { $area += $it.WidthMm * $it.HeightMm * $it.Copies }
    $bboxArea = 0.0
    $out = "  " + $label + ": листов=" + $nest.Sheets.Count
    $i = 0
    foreach ($sh in $nest.Sheets) {
        $i++
        $w = $sh.BxMax - $sh.BxMin; $l = $sh.ByMax - $sh.ByMin
        $bboxArea += $w * $l
        $out += "; лист$i " + [math]::Round($w, 0) + "x" + [math]::Round($l, 0)
    }
    $out += "; заполнение=" + [math]::Round(100.0 * $area / $bboxArea, 1) + "%; " + $ms + " мс"
    Write-Host $out
}

Write-Host "=== Рулон 1000 мм (Mimaki), зазор 2 ==="
Bench "A: 100x50 x20, 80x80 x10, 120x40 x15" @((NewItem 'a' 100 50 20),(NewItem 'b' 80 80 10),(NewItem 'c' 120 40 15)) $mimaki 1000 0 2
Bench "B: 300x200 x6, 250x150 x8, 400x100 x4" @((NewItem 'a' 300 200 6),(NewItem 'b' 250 150 8),(NewItem 'c' 400 100 4)) $mimaki 1000 0 2
Bench "C: 450x320 x5, 210x160 x12" @((NewItem 'a' 450 320 5),(NewItem 'b' 210 160 12)) $mimaki 1000 0 2
Bench "D: смесь 9 размеров" @((NewItem 'a' 150 100 8),(NewItem 'b' 90 90 12),(NewItem 'c' 200 70 6),(NewItem 'd' 60 120 10),(NewItem 'e' 300 150 4),(NewItem 'f' 45 45 20),(NewItem 'g' 110 80 7),(NewItem 'h' 170 130 5),(NewItem 'i' 75 60 15)) $mimaki 1000 0 2

Write-Host "=== Лист 600x900 (Лазер), зазор 3 ==="
Bench "E: 100x50 x5, 80x80 x10, 120x40 x3" @((NewItem 'a' 100 50 5),(NewItem 'b' 80 80 10),(NewItem 'c' 120 40 3)) $laser 600 900 3
Bench "F: 210x148 x12 (А5)" @((NewItem 'a' 210 148 12)) $laser 600 900 3

Write-Host "=== Производительность нестинга (§7: 1000 деталей < 5 с) ==="
Bench "G: 10 макетов x 100 копий" @((NewItem 'a' 50 30 100),(NewItem 'b' 40 40 100),(NewItem 'c' 60 25 100),(NewItem 'd' 35 55 100),(NewItem 'e' 45 45 100),(NewItem 'f' 70 30 100),(NewItem 'g' 30 30 100),(NewItem 'h' 55 35 100),(NewItem 'i' 25 60 100),(NewItem 'j' 65 20 100)) $mimaki 1520 0 2
