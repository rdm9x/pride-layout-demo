# Сквозной тест на живом CorelDRAW (должен быть запущен).
# Создаёт СВОЙ новый документ (документы оператора не трогает), рисует 3 макета,
# собирает раскладку под лазер и Mimaki, экспортирует и проверяет результат.
# Запуск (после dotnet build -c Release):
#   powershell -NoProfile -Sta -ExecutionPolicy Bypass -File tests\E2E-Corel.ps1
# Параметр -KeepDocument оставляет тестовый документ открытым для осмотра.
param([switch]$KeepDocument)
$ErrorActionPreference = 'Stop'
$bin = Join-Path $PSScriptRoot '..\src\LayoutPlugin.App\bin\Release\net48'
Add-Type -Path (Join-Path $bin 'Newtonsoft.Json.dll')
Add-Type -Path (Join-Path $bin 'LayoutPlugin.Core.dll')

$script:fails = 0
function Check($ok, $msg) {
    if ($ok) { Write-Host ("  OK   " + $msg) } else { Write-Host ("  FAIL " + $msg); $script:fails++ }
}

function Find-Layer($page, $name) {
    for ($i = 1; $i -le $page.Layers.Count; $i++) {
        $l = $page.Layers.Item($i)
        if ([string]$l.Name -eq $name) { return $l }
    }
    return $null
}

Write-Host '=== Подключение ==='
$session = [LayoutPlugin.Core.Corel.CorelSession]::Attach()
$app = $session.App
Write-Host ("Corel " + $app.VersionMajor + "." + $app.VersionMinor)

$doc = $app.CreateDocument()
$doc.Unit = 3   # мм
$layer = $doc.ActiveLayer
$px = [double]$doc.ActivePage.LeftX; $pb = [double]$doc.ActivePage.BottomY
$specs = @(
    @{W=100; H=50;  Name='E2E-А 100x50'},
    @{W=80;  H=80;  Name='E2E-Б 80x80'},
    @{W=120; H=40;  Name='E2E-В 120x40'}
)
$shapes = @()
$x = $px + 10; $y = $pb + 100
foreach ($sp in $specs) {
    $sh = $layer.CreateRectangle($x, $y + $sp.H, $x + $sp.W, $y)
    try { $sh.Fill.UniformColor.RGBAssign(200, 80, 60) } catch {}
    $sh.Name = $sp.Name
    $shapes += $sh
    $x += $sp.W + 15
}
$shapes[0].CreateSelection()
for ($i = 1; $i -lt $shapes.Count; $i++) { $shapes[$i].AddToSelection() }

$items = [LayoutPlugin.Core.Corel.SelectionAnalyzer]::Read($session)
Check ($items.Count -eq 3) ("прочитано макетов: " + $items.Count)
foreach ($it in $items) { $it.Copies = 3 }

$profiles = [LayoutPlugin.Core.Config.ProfileStore]::Load()
$outDir = Join-Path $env:TEMP ("layoutplugin_e2e_" + (Get-Date -Format 'yyyyMMdd_HHmmss'))

function NewReq($profile, $fw, $fl, $gap, $bleed) {
    $req = New-Object LayoutPlugin.Core.Nesting.NestRequest
    $req.Items = $items
    $req.Profile = $profile
    $req.FieldWidth = $fw
    $req.FieldLength = $fl
    $req.Gap = $gap
    $req.Bleed = $bleed
    $req.BleedEnabled = ($bleed -gt 0)
    $req.MakeCutContour = $true
    $req.AllowRotation = $true
    return $req
}

function Export-Build($build) {
    $es = New-Object LayoutPlugin.Core.Corel.ExportSettings
    $es.Pdf = $true; $es.CutFile = $true; $es.Folder = $outDir; $es.Job = 'E2E'
    return [LayoutPlugin.Core.Corel.Exporter]::Export($session, $build, $es, $null)
}

# ---------------------------------------------------------------- лазер
Write-Host '=== Лазер 600x900, вылет 3, зазор 0 (худший случай для пересечений) ==='
$laser = $profiles | Where-Object { $_.Id -eq 'laser' }
$req = NewReq $laser 600 900 0 3
$nest = [LayoutPlugin.Core.Nesting.NestingEngine]::Pack($req)
$build = [LayoutPlugin.Core.Corel.PageBuilder]::Build($session, $nest, $req, 'СБ-E2E', 'P-E2E', 'Акрил', $null)
$pg = $doc.Pages.Item($build.PageIndexes[0])

$printL = Find-Layer $pg 'Print'; $cutL = Find-Layer $pg 'Cut'; $marksL = Find-Layer $pg 'Marks'
Check ($printL -ne $null -and $cutL -ne $null -and $marksL -ne $null) 'слои Print/Cut/Marks созданы'
Check ($printL.Shapes.Count -eq 9) ("печать: " + $printL.Shapes.Count + " из 9")
Check ($cutL.Shapes.Count -eq 9) ("контуры: " + $cutL.Shapes.Count + " из 9")

$prints = @()
for ($s = 1; $s -le $printL.Shapes.Count; $s++) {
    $sh = $printL.Shapes.Item($s)
    $prints += ,@([double]$sh.LeftX, [double]$sh.BottomY, [double]$sh.RightX, [double]$sh.TopY)
}
$overlaps = 0
for ($ia = 0; $ia -lt $prints.Count; $ia++) {
    for ($ib = $ia + 1; $ib -lt $prints.Count; $ib++) {
        $r1 = $prints[$ia]; $r2 = $prints[$ib]
        $ix = [math]::Min($r1[2], $r2[2]) - [math]::Max($r1[0], $r2[0])
        $iy = [math]::Min($r1[3], $r2[3]) - [math]::Max($r1[1], $r2[1])
        if ($ix -gt 0.05 -and $iy -gt 0.05) { $overlaps++ }
    }
}
Check ($overlaps -eq 0) ("пересечений печати: " + $overlaps)

$caption = $null
for ($s = 1; $s -le $marksL.Shapes.Count; $s++) {
    $sh = $marksL.Shapes.Item($s)
    if ($sh.Type -eq 6) { $caption = $sh }
}
Check ($caption -ne $null) 'подпись создана'
if ($caption -ne $null) {
    $text = [string]$caption.Text.Story.Text
    Check ($text -like 'P-E2E - Акрил - СБ-E2E - *лист 1/1') ("формат подписи: '" + $text + "'")
    $minPrintBottom = ($prints | ForEach-Object { $_[1] } | Measure-Object -Minimum).Minimum
    Check ([double]$caption.TopY -le $minPrintBottom + 0.05) 'подпись не задевает печать'
}

$files = Export-Build $build
Check ($files.Count -eq 2) ("экспортировано файлов: " + $files.Count)
foreach ($f in $files) { Check ((Get-Item $f).Length -gt 100) ("  " + (Split-Path $f -Leaf)) }

# ---------------------------------------------------------------- Mimaki
Write-Host '=== Mimaki рулон 1000, вылет 3, зазор 2 ==='
$mimaki = $profiles | Where-Object { $_.Id -eq 'mimaki' }
$req2 = NewReq $mimaki 1000 0 2 3
$nest2 = [LayoutPlugin.Core.Nesting.NestingEngine]::Pack($req2)
Check (($nest2.Sheets[0].Length % 10) -eq 0) ("длина рулона кратна 10: " + $nest2.Sheets[0].Length)
$build2 = [LayoutPlugin.Core.Corel.PageBuilder]::Build($session, $nest2, $req2, 'СБ-E2E', 'P-E2E', 'Самоклейка белая', $null)
$pg2 = $doc.Pages.Item($build2.PageIndexes[0])

$fcName = $mimaki.CutFile.MarksLayer
$fcL = Find-Layer $pg2 $fcName
Check ($fcL -ne $null) ("слой меток '" + $fcName + "' на странице сборки")
if ($fcL -ne $null) {
    Check ($fcL.Shapes.Count -eq 1) ("фигур на слое меток: " + $fcL.Shapes.Count + " (ожидается 1 кривая)")
    $tick = $fcL.Shapes.Item(1)
    Check ($tick.Curve.SubPaths.Count -eq 4 -and $tick.Curve.Nodes.Count -eq 12) ("уголки: подпутей " + $tick.Curve.SubPaths.Count + ", узлов " + $tick.Curve.Nodes.Count)
    Check ([math]::Abs($tick.Outline.Width - 1.0) -lt 0.01) ("абрис уголков: " + $tick.Outline.Width + " мм")
    $c = $tick.Outline.Color
    Check ($c.Type -eq 25 -and [string]$c.SpotColorName -eq 'MimakiFCRM') ("цвет меток: Type=" + $c.Type + " spot='" + $c.SpotColorName + "' (нужен MimakiFCRM для FineCut)")
}

$files2 = Export-Build $build2
$cdr = $files2 | Where-Object { $_ -like '*_cut.cdr' }
Check ($cdr -ne $null -and (Get-Item $cdr).Length -gt 100) 'экспорт .cdr для Mimaki'

# ---------------------------------------------------------------- итог
Write-Host ''
Write-Host ("Файлы экспорта: " + $outDir)
if (-not $KeepDocument) {
    try { $doc.Dirty = $false; $doc.Close() } catch {}
}
if ($script:fails -eq 0) { Write-Host '=== E2E ПРОЙДЕН ==='; exit 0 }
Write-Host ("=== E2E: ПРОВАЛОВ " + $script:fails + " ==="); exit 1
