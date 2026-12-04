<p align="center">
  <img src="docs/cover.png" alt="LayoutPlugin — раскладка тиражей под печать и резку в CorelDRAW">
</p>

<h1 align="center">LayoutPlugin — раскладка под печать и резку для CorelDRAW</h1>

<p align="center">
  <b>Выделил макеты → проставил тиражи → «Собрать» → «Экспортировать».</b><br>
  Панель сама раскладывает копии по листу или рулону, ставит метки под конкретный станок<br>
  и выгружает PDF для печати и файл для резки — без ручной расстановки копий и меток.
</p>

<p align="center">
  <img alt="C#" src="https://img.shields.io/badge/language-C%23-512bd4">
  <img alt=".NET Framework 4.8" src="https://img.shields.io/badge/.NET%20Framework-4.8-512bd4">
  <img alt="CorelDRAW 2019–2024" src="https://img.shields.io/badge/CorelDRAW-2019%E2%80%932024-2f9e44">
  <img alt="Python demo" src="https://img.shields.io/badge/demo-Python%203.8%2B-3776ab">
  <a href="LICENSE"><img alt="MIT license" src="https://img.shields.io/badge/license-MIT-3fc8e8"></a>
  <a href="https://github.com/rdm9x/pride-layout-demo/actions/workflows/ci.yml"><img alt="CI" src="https://github.com/rdm9x/pride-layout-demo/actions/workflows/ci.yml/badge.svg"></a>
</p>

<p align="center">
  <a href="#попробовать-за-минуту-без-coreldraw">Попробовать</a> ·
  <a href="#как-это-работает">Как работает</a> ·
  <a href="#нестинг">Нестинг</a> ·
  <a href="#метки-станков">Метки</a> ·
  <a href="#проект-в-цифрах">В цифрах</a> ·
  <a href="#en-summary">English</a>
</p>

> **Демо-витрина рабочей системы: код настоящий, данные вымышленные.**
> Исходники панели — те самые, что работают на производстве рекламной фабрики PRIDE
> (версия 1.0.1, CorelDRAW 2022/2024, четыре станка). Номера заказов, клиенты, материалы
> заказчиков и внутренняя документация производства остались в закрытом репозитории;
> макеты на картинках ниже выдуманы, а сами раскладки — честный вывод алгоритма.

## Зачем это нужно

В типографии и рекламном производстве каждый заказ — это десятки макетов разного размера
и разными тиражами: «стикер 120×80 — 24 шт., этикетка 210×60 — 16 шт., круг Ø90 — 30 шт.».
Прежде чем что-то напечатать и вырезать, верстальщик вручную:

1. раскладывает копии по листу или рулону так, чтобы материал не уходил в отход;
2. держит зазоры и вылеты под обрез;
3. рисует метки, по которым режущий станок совмещает рез с печатью, — **у каждого станка
   свои**: плоттеру Mimaki нужны уголки FineCut в особом спот-цвете, раскройщику iEcho —
   чёрные круги для камеры, лазеру и фрезе — рамка;
4. разносит печать и контуры реза по слоям, экспортирует PDF для принтера и DXF/CDR для станка,
   подписывает сборку, чтобы её потом нашли в цеху.

Это долгая ручная работа на каждую сборку, и любая ошибка всплывает уже на станке: метку не распознало,
рез съехал на миллиметр, материал не тот. **LayoutPlugin делает всё это одной кнопкой** —
прямо в документе CorelDRAW, где и так живут макеты, без отдельного RIP или новой программы.

## Попробовать за минуту без CorelDRAW

Сама панель работает только в Windows рядом с запущенным Corel. Но её сердце — нестинг
и геометрия меток — не зависит от Corel ни строчкой, поэтому его можно запустить где угодно:

```bash
git clone https://github.com/rdm9x/pride-layout-demo && cd pride-layout-demo

python3 demo/nest_demo.py demo/examples/mimaki-roll.json   # раскладка → demo/out/*.svg
python3 demo/nest_demo.py --bench                           # бенчмарк против эталона C#
python3 -m unittest discover -s demo -v                     # тесты
```

Нужен только Python 3.8+ без сторонних пакетов. Задание — обычный JSON:

```json
{
  "profile": "mimaki",
  "field": [1270, 0],
  "gap": 2, "bleed": 2, "bleedEnabled": true,
  "items": [
    { "name": "Стикер «Кофейня»", "w": 120, "h": 80, "copies": 24 },
    { "name": "Круг Ø90",         "w": 90,  "h": 90, "copies": 30 }
  ]
}
```

`profile` — один из профилей станков в [`docs/profiles.json`](docs/profiles.json)
(`mimaki`, `iecho`, `laser`, `mill`), `field` — ширина и длина поля в мм (длина `0` у рулона
значит «по факту»). Результат — SVG на каждый лист: печать с вылетами, контуры реза
в цвете станка, метки и служебная подпись — то же, что панель строит на странице Corel.

**Что именно запускается.** [`demo/layoutnest.py`](demo/layoutnest.py) — построчный порт
C#-ядра (`MaxRectsBin.cs`, `NestingEngine.cs`, `MarkGeometry.cs`, геометрия из `MarkDrawer.cs`)
с тем же порядком обхода, допусками и правилами выбора. Это не «похожий алгоритм»:

- `--bench` воспроизводит эталонные цифры C#-версии 1.0.1 из `plugin/tests/NestBench.ps1`
  до миллиметра (962×272 мм / 90.2 %, 954×914 / 94 %, 902×1294 / 96.2 % …);
- в CI консоль [`demo/NestDemo`](demo/NestDemo) (.NET 8) собирает **настоящие** файлы
  `plugin/src/LayoutPlugin.Core/Nesting/*.cs` без единой правки, прогоняет те же задания,
  и сборка падает, если хоть одна координата у C# и Python разойдётся больше чем на 1e-6 мм.

Если у вас стоит .NET SDK 8+, можно запустить и сам C#-код:

```bash
dotnet run --project demo/NestDemo -- demo/examples/laser-sheet.json
```

## Как это выглядит

Три задания из [`demo/examples`](demo/examples), картинки сгенерированы
[`demo/make_docs_images.py`](demo/make_docs_images.py) из вывода алгоритма.

**Рулон самоклейки 1270 мм под плоттер Mimaki** — 112 копий пяти макетов, длина рулона
«по факту», округлена до 10 мм. Пурпурный hairline — контур реза, по углам — уголки FineCut.

<p align="center"><img src="docs/img/mimaki-roll_sheet1.svg" alt="Раскладка наклеек на рулоне 1270 мм под Mimaki" width="85%"></p>

<table>
<tr>
<td width="50%"><b>Акрил 600×900 под лазер</b> — 52 таблички и бирки, вылет 2 мм, зазор 3 мм,
рамка прицеливания 0.5 мм вокруг сборки.<br><br>
<img src="docs/img/laser-sheet_sheet1.svg" alt="Раскладка табличек на листе 600×900 под лазер"></td>
<td width="50%"><b>ПВХ 1600×3200 под iEcho</b> — 102 детали не влезли на один лист, панель
открыла второй. Сборка длиннее 3 м — появились промежуточные круги через каждый метр.<br><br>
<img src="docs/img/iecho-sheet_sheet1.svg" alt="Первый лист раскладки ПВХ под iEcho" width="49%">
<img src="docs/img/iecho-sheet_sheet2.svg" alt="Второй лист раскладки ПВХ под iEcho" width="49%"></td>
</tr>
</table>

## Как это работает

```mermaid
flowchart LR
    subgraph Corel["CorelDRAW 2019–2024 (документ оператора)"]
        SEL["Выделенные макеты"]
        PAGE["Страница сборки<br/>слои Print · Cut · Marks<br/>+ «Слой приводочной метки FC1»"]
    end
    subgraph Panel["LayoutPlugin.App — WinForms-панель"]
        UI["Таблица тиражей<br/>станок · поле · зазор · вылет<br/>№ проекта · материал"]
    end
    subgraph Core["LayoutPlugin.Core.dll"]
        SA["SelectionAnalyzer"]
        NEST["NestingEngine<br/>MaxRects Bottom-Left"]
        MG["MarkGeometry"]
        PB["PageBuilder"]
        MD["MarkDrawer"]
        EX["Exporter<br/>(+ VbaBridge)"]
    end
    PROF["profiles.json<br/>станки и материалы"]
    OUT1["…_print.pdf<br/>→ принтер"]
    OUT2["…_cut.dxf / .cdr<br/>→ Mimaki · iEcho · лазер · фреза"]

    SEL -- COM --> SA --> UI
    PROF --> UI
    UI -- «Собрать» --> NEST
    MG --> NEST
    NEST --> PB --> PAGE
    PB --> MD --> PAGE
    UI -- «Экспортировать» --> EX
    PAGE --> EX --> OUT1
    EX --> OUT2
```

1. **«Взять выделенное».** `SelectionAnalyzer` через COM читает выделение в Corel: имя
   и габарит каждого макета в мм. Оператор проставляет тиражи, выбирает станок, поле,
   зазор, вылеты, номер проекта и материал.
2. **«Собрать».** `NestingEngine` раскладывает копии, `PageBuilder` создаёт новые страницы
   в том же документе: дубликаты макетов на слое *Print* (исходники не трогаются), контуры
   реза hairline в цвете станка на слое *Cut*, метки на слое *Marks* и подпись сборки
   вида `проект - материал - сборка - станок - дата - лист n/N`.
3. **Проверка глазами.** Экспорт активен только после сборки, а любое изменение
   таблицы снова его блокирует: в станок не уходит раскладка, которую никто не видел.
4. **«Экспортировать».** `Exporter` публикует PDF печати со скрытым слоем реза и файл
   реза: DXF для iEcho, лазера и фрезы, CDR с метками на слое FC1 для Mimaki FineCut.
   Текст подписи из файлов реза вырезается, чтобы станок не пытался его резать.
   Имена файлов совпадают с подписью — по ним сборку находят в цеху.

## Нестинг

Задача — уложить N прямоугольников (габариты макетов с вылетом и зазором) на полосу
фиксированной ширины так, чтобы **занятая длина была минимальной**: на рулоне платишь
за метры, на листе хочешь влезть в один лист.

- **MaxRects** хранит список всех максимальных свободных прямоугольников; после каждой
  вставки пересекающиеся свободные области режутся на до четырёх частей, вложенные
  удаляются ([`MaxRectsBin.cs`](plugin/src/LayoutPlugin.Core/Nesting/MaxRectsBin.cs)).
- **Эвристика Bottom-Left** вместо классического Best Short Side Fit: выбирается позиция
  с минимальным нижним краем, при равенстве — левее, затем — плотнее. Так раскладка
  сначала заполняет всю ширину материала и только потом идёт по длине. На производственных
  наборах это дало **85–96 % заполнения против 74–85 %** у BSSF.
- **Очередь**: макеты сортируются по площади (крупные первыми), копии одного макета идут
  подряд и ложатся рядом — их удобно снимать со стола. Сортировка по длинной стороне
  проверялась и оказалась хуже.
- **Повороты 0°/90°**, если профиль станка их разрешает.
- **Зазор без потерь по краям**: каждая деталь и сам контейнер расширяются на величину
  зазора, поэтому крайние детали прижимаются к зоне меток, а между соседями зазор ровно
  тот, что задан. Зазор считается от контура *печати* (габарит + вылет), так что печать
  соседних деталей не пересекается даже при зазоре 0.
- **Лист или рулон**: на листе не влезло — открывается следующий лист; на рулоне длина
  страницы считается «по факту» и округляется вверх до 10 мм (максимум 30 м на страницу).
- **Метки влияют на раскладку**: зона меток по периметру зависит от станка, а у Mimaki
  размер уголка зависит от длины сборки (15 мм, свыше 1500 мм — 25 мм) — поэтому нестинг
  делает до двух проходов.

Полная раскладка 1000 деталей на рулоне 1520 мм — меньше секунды даже в Python-порте
(требование было «до 5 секунд»).

## Метки станков

<p align="center"><img src="docs/img/marks.svg" alt="Один и тот же набор под три типа меток: рамка, круги iEcho, уголки FineCut" width="100%"></p>

| Станок | Метки | Файл реза | Тонкость, выясненная на живом станке |
|---|---|---|---|
| **Mimaki CG-130AR** (FineCut) | уголки 15/25 мм, наружу от сборки | `.cdr`, слой «Слой приводочной метки FC1» | FineCut узнаёт метки **по спот-цвету `MimakiFCRM`** из своей палитры, а не по форме; чёрный и Registration не распознаются. Уголки — одна кривая с четырьмя Г-образными подпутями, абрис 1 мм, как у меток, которые рисует сам FineCut |
| **iEcho TK4S3216** (BrightCut) | круги Ø6 по углам, промежуточные каждые 1000 мм при длине > 3 м | `.dxf` | круги целиком за пределами графики, отступ 3 мм |
| **Лазер** (RDWorks) | рамка 0.5 мм с отступом 2 мм | `.dxf` | рамка входит в файл реза — по ней наводится лазер |
| **Фреза Multicut 3000** | рамка 0.5 мм с отступом 5 мм | `.dxf` | поле 2100×3100, зазор по умолчанию 8 мм под фрезу |

Все размеры, цвета реза, поля и пресеты — в [`docs/profiles.json`](docs/profiles.json):
новый станок добавляется правкой JSON, без пересборки.

## Что пришлось решить на производстве

Самое интересное в проекте — не алгоритм, а то, что вылезло на реальной машине оператора.

- **Две версии Corel на одном ПК.** Corel 2022 не регистрировался в Running Object Table,
  и стандартный `GetActiveObject` всегда отвечал «нет такого объекта».
  [`CorelSession`](plugin/src/LayoutPlugin.Core/Corel/CorelSession.cs) находит живой процесс
  `CorelDRW.exe`, берёт из него мажорную версию и подключается к нужному ProgID — без
  риска поднять второй, не тот Corel.
- **Экспорт, который ломается снаружи процесса.** Внешние COM-вызовы `ExportEx`/`SaveAs`
  на той же машине стабильно падали с `DISP_E_TYPEMISMATCH` (конфликт typelib 2017/2022),
  хотя изнутри Corel работали. [`VbaBridge`](plugin/src/LayoutPlugin.Core/Corel/VbaBridge.cs)
  при первом экспорте сам внедряет маленький VBA-модуль в GlobalMacros и гоняет экспорт
  внутри процесса Corel через файл-команду. На обычных машинах этот обход не включается.
- **Скорость out-of-proc COM.** Каждый вызов в Corel дорогой. `PageBuilder` строит один
  «шаблон» на пару «макет + поворот», остальные копии ставит одним `Duplicate(dx, dy)`
  и на время сборки выключает перерисовку и события. Приёмка «300 копий за 30 с»
  пройдена за 24.6 с.
- **Сборка без Corel на машине разработчика.** Всё общение с Corel — позднее связывание
  (`dynamic`), interop-сборки не нужны; таргетинг .NET 4.8 подтягивается NuGet-пакетом.
  Поэтому плагин собирается обычным `dotnet build` (в CI — на `windows-latest`).

## Проект в цифрах

| | |
|---|---|
| Версия в работе у оператора | **1.0.1**, CorelDRAW 2022 → 2024 |
| Станков с разными метками и форматами реза | **4** (Mimaki, iEcho, лазер, фреза) |
| Код панели (C#) | **~2 250 строк**, из них нестинг — **~400** |
| Заполнение материала (Bottom-Left vs BSSF) | **85–96 %** vs 74–85 % |
| Эталонный бенчмарк, рулон 1000 мм | 962×272 мм (90.2 %) · 954×914 (94 %) · 902×1294 (96.2 %) · 966×954 (90.4 %) |
| 1000 деталей, рулон 1520 мм | **< 1 с** (норматив — 5 с) |
| Сборка 300 копий в Corel | **24.6 с** (норматив — 30 с) |
| Сквозной тест на живом Corel | `plugin/tests/E2E-Corel.ps1`: сборка под лазер и Mimaki, экспорт, проверка слоёв, спот-цвета меток и непересечения печати |

## Структура репозитория

```
plugin/                       настоящий плагин (Windows, .NET Framework 4.8)
  LayoutPlugin.sln
  src/LayoutPlugin.App/       WinForms-панель рядом с Corel
  src/LayoutPlugin.Core/
    Nesting/                  MaxRectsBin, NestingEngine, MarkGeometry — без COM
    Model/                    LayoutItem, MachineProfile
    Config/ProfileStore.cs    profiles.json в %AppData%\LayoutPlugin\
    Corel/                    сессия, сборка страниц, метки, экспорт, VBA-мост
  tests/NestBench.ps1         бенчмарк нестинга через ту же DLL
  tests/E2E-Corel.ps1         сквозной тест на живом CorelDRAW
  tools/VerifyConstants.bas   сверка enum'ов Corel на другой машине
  dist/УСТАНОВКА.txt          инструкция, которая едет в дистрибутив
demo/                         запускается без Corel и Windows
  layoutnest.py               порт нестинга и геометрии меток
  nest_demo.py                CLI: задание JSON → SVG, --bench, --json
  NestDemo/                   .NET 8 консоль на исходниках Core (паритет C# ↔ Python)
  examples/                   три вымышленных задания
  test_layoutnest.py          тесты: эталон C#, отсутствие пересечений, рулон, метки
docs/
  profiles.json               профили станков
  img/, cover.png             картинки README (сгенерированы из вывода алгоритма)
```

Ссылки вида «§7» в комментариях кода — пункты внутренней спецификации заказчика;
сама спецификация не публикуется, все принятые по ней решения описаны выше.

### Сборка самого плагина (Windows)

```powershell
dotnet build plugin\LayoutPlugin.sln -c Release
# → plugin\src\LayoutPlugin.App\bin\Release\net48\LayoutPlugin.App.exe
```

Нужен Windows и .NET SDK (или Visual Studio 2022+); CorelDRAW для сборки не нужен, для
работы — CorelDRAW 2019–2024 с открытым документом. Палитра FineCut `fcinks.xml` в репозиторий
не входит — это файл из установки Mimaki FineCut; без него метки Mimaki будут чёрными
и FineCut их автоматически не распознает.

## Что осталось за кадром

- **LayoutAgent** — автоматический верстальщик поверх этой панели: читает бланки заказов
  и реестр, сам поднимает скрытый Corel, собирает раскладки и показывает их в «окне печатника»;
  живая интеграция с Bitrix24 и Telegram, база знаний с уроками и регресс-набором
  на реальных заказах. Он целиком завязан на внутренние данные производства и остался
  в закрытом репозитории.
- Спецификация заказчика, журнал испытаний, документация производственного ПК,
  реальные заказы, клиентские макеты и выгрузки.
- Готовые дистрибутивы (zip) и история разработки — здесь чистый срез исходников.

## Лицензия

[MIT](LICENSE). CorelDRAW — товарный знак Alludo; Mimaki, FineCut, iEcho, BrightCut,
RDWorks — товарные знаки своих владельцев. Проект не связан с ними и не одобрен ими.

---

## EN summary

**LayoutPlugin** is a CorelDRAW panel (C#, .NET Framework 4.8) used in production at the
PRIDE sign & print shop. The operator selects artwork in CorelDRAW, enters quantities and
picks a machine; the panel nests all copies onto a sheet or roll (MaxRects with a
Bottom-Left heuristic, 0/90° rotation, gap and bleed handling, multi-sheet overflow,
roll length "as needed" rounded to 10 mm), builds a layout page with Print / Cut / Marks
layers, draws machine-specific registration marks (Mimaki FineCut corner ticks in the
`MimakiFCRM` spot colour, iEcho camera dots, a frame for laser and CNC router) and exports a
print PDF plus a cut file (DXF, or CDR for Mimaki). Real-world quirks it solves: attaching to
CorelDRAW when it is missing from the ROT, an in-process VBA bridge for exports that fail over
external COM, and fast page building with template duplication (300 copies in 24.6 s).

This is a **public showcase: the code is real, the data is fictional.** Production orders,
customers and internal docs stay private. The nesting core has no COM dependency, so you can
run it anywhere: `python3 demo/nest_demo.py demo/examples/mimaki-roll.json` renders SVG layouts,
`--bench` reproduces the C# v1.0.1 benchmark numbers exactly, and CI builds the unmodified C#
nesting sources in a .NET 8 console (`demo/NestDemo`) and fails if C# and the Python port
differ by more than 1e-6 mm. The plugin itself builds with `dotnet build` on Windows. MIT licence.
