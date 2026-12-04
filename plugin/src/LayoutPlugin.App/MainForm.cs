using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using LayoutPlugin.Core.Config;
using LayoutPlugin.Core.Corel;
using LayoutPlugin.Core.Model;
using LayoutPlugin.Core.Nesting;

namespace LayoutPlugin.App
{
    /// <summary>
    /// Панель раскладки (§6 спецификации). Работает рядом с запущенным CorelDRAW 2022.
    /// Сценарий: «Взять выделенное» → тиражи → профиль → поле → «Собрать» →
    /// проверка оператором в Corel → «Экспортировать».
    /// </summary>
    public class MainForm : Form
    {
        private readonly List<LayoutItem> _items = new List<LayoutItem>();
        private List<MachineProfile> _profiles = new List<MachineProfile>();
        private CorelSession _session;
        private BuildResult _lastBuild;

        private Button _btnGrab, _btnClear, _btnBuild, _btnExport, _btnBrowse, _btnProfilesFolder, _btnReload;
        private DataGridView _grid;
        private ComboBox _cmbProfile, _cmbPreset, _cmbMaterial;
        private NumericUpDown _numW, _numD, _numGap, _numBleed;
        private CheckBox _chkBleed, _chkRotate, _chkPdf, _chkCutFile, _chkTopMost, _chkCutContour;
        private TextBox _txtJob, _txtFolder, _txtProject;
        private Label _lblStatus;

        private class PresetEntry
        {
            public double W, L;
            public override string ToString() => L > 0 ? $"{W:0.#} × {L:0.#}" : $"{W:0.#} × по факту";
        }

        public MainForm()
        {
            BuildUi();
            LoadProfiles();
        }

        private MachineProfile CurrentProfile => _cmbProfile.SelectedItem as MachineProfile;

        // ---------------------------------------------------------------- UI

        private void BuildUi()
        {
            var ver = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
            Text = $"Раскладка под печать и резку — v{ver.Major}.{ver.Minor}.{ver.Build}";
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(578, 842);
            Font = new Font("Segoe UI", 9f);

            // --- макеты
            _btnGrab = new Button { Text = "Взять выделенное", Location = new Point(12, 10), Size = new Size(160, 30) };
            _btnGrab.Click += (s, e) => Guard(GrabSelection);

            _btnClear = new Button { Text = "Очистить", Location = new Point(180, 10), Size = new Size(90, 30) };
            _btnClear.Click += (s, e) => { _items.Clear(); RefreshGrid(); InvalidateBuild(); };

            _chkTopMost = new CheckBox { Text = "Поверх окон", Location = new Point(452, 15), AutoSize = true };
            _chkTopMost.CheckedChanged += (s, e) => TopMost = _chkTopMost.Checked;

            _grid = new DataGridView
            {
                Location = new Point(12, 48),
                Size = new Size(554, 186),
                AllowUserToAddRows = false,
                AllowUserToResizeRows = false,
                RowHeadersVisible = false,
                MultiSelect = false,
                SelectionMode = DataGridViewSelectionMode.CellSelect,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None,
            };
            _grid.Columns.Add(new DataGridViewTextBoxColumn
            { HeaderText = "Макет", ReadOnly = true, Width = 300, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
            _grid.Columns.Add(new DataGridViewTextBoxColumn
            { HeaderText = "Размер, мм", ReadOnly = true, Width = 120 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Тираж", Width = 70 });
            _grid.Columns.Add(new DataGridViewButtonColumn
            { HeaderText = "", Text = "✕", UseColumnTextForButtonValue = true, Width = 36 });
            _grid.CellContentClick += Grid_CellContentClick;
            _grid.CellEndEdit += Grid_CellEndEdit;

            // --- параметры
            var grpParams = new GroupBox { Text = "Параметры", Location = new Point(12, 244), Size = new Size(554, 232) };

            grpParams.Controls.Add(new Label { Text = "Профиль станка:", Location = new Point(12, 27), AutoSize = true });
            _cmbProfile = new ComboBox
            { Location = new Point(130, 24), Size = new Size(330, 24), DropDownStyle = ComboBoxStyle.DropDownList };
            _cmbProfile.SelectedIndexChanged += (s, e) => ApplyProfileDefaults();
            grpParams.Controls.Add(_cmbProfile);

            _btnReload = new Button { Text = "⟳", Location = new Point(466, 23), Size = new Size(30, 26) };
            _btnReload.Click += (s, e) => Guard(LoadProfiles);
            var tip = new ToolTip();
            tip.SetToolTip(_btnReload, "Перечитать profiles.json");
            grpParams.Controls.Add(_btnReload);

            _btnProfilesFolder = new Button { Text = "📁", Location = new Point(500, 23), Size = new Size(30, 26) };
            _btnProfilesFolder.Click += (s, e) => Guard(() => Process.Start("explorer.exe", ProfileStore.Dir));
            tip.SetToolTip(_btnProfilesFolder, "Открыть папку профилей");
            grpParams.Controls.Add(_btnProfilesFolder);

            grpParams.Controls.Add(new Label { Text = "Поле Ш × Д, мм:", Location = new Point(12, 62), AutoSize = true });
            _numW = new NumericUpDown
            { Location = new Point(130, 59), Size = new Size(80, 24), Minimum = 10, Maximum = 100000, Increment = 10 };
            grpParams.Controls.Add(_numW);
            grpParams.Controls.Add(new Label { Text = "×", Location = new Point(215, 62), AutoSize = true });
            _numD = new NumericUpDown
            { Location = new Point(232, 59), Size = new Size(80, 24), Minimum = 0, Maximum = 100000, Increment = 10 };
            grpParams.Controls.Add(_numD);

            _cmbPreset = new ComboBox
            { Location = new Point(330, 59), Size = new Size(200, 24), DropDownStyle = ComboBoxStyle.DropDownList };
            _cmbPreset.SelectedIndexChanged += (s, e) => ApplyPreset();
            grpParams.Controls.Add(_cmbPreset);

            grpParams.Controls.Add(new Label
            {
                Text = "Д = 0 — длина по факту раскладки (рулон)",
                Location = new Point(130, 86),
                AutoSize = true,
                ForeColor = SystemColors.GrayText,
            });

            grpParams.Controls.Add(new Label { Text = "Зазор, мм:", Location = new Point(12, 118), AutoSize = true });
            _numGap = new NumericUpDown
            { Location = new Point(130, 115), Size = new Size(70, 24), Minimum = 0, Maximum = 100, DecimalPlaces = 1 };
            grpParams.Controls.Add(_numGap);

            _chkBleed = new CheckBox { Text = "Сделать вылеты, мм:", Location = new Point(232, 117), AutoSize = true };
            _chkBleed.CheckedChanged += (s, e) => UpdateBleedControls();
            grpParams.Controls.Add(_chkBleed);
            _numBleed = new NumericUpDown
            { Location = new Point(390, 115), Size = new Size(70, 24), Minimum = 0, Maximum = 50, DecimalPlaces = 1, Enabled = false };
            grpParams.Controls.Add(_numBleed);

            _chkRotate = new CheckBox
            { Text = "Разрешить поворот 90°", Location = new Point(12, 152), AutoSize = true, Checked = true };
            grpParams.Controls.Add(_chkRotate);

            // контур реза по габариту макета; вылеты растягивают печать за контур
            _chkCutContour = new CheckBox
            { Text = "Сделать контур реза", Location = new Point(232, 152), AutoSize = true, Checked = true };
            _chkCutContour.CheckedChanged += (s, e) => UpdateBleedControls();
            grpParams.Controls.Add(_chkCutContour);

            // № проекта и материал — попадают в подпись сборки
            grpParams.Controls.Add(new Label { Text = "№ проекта:", Location = new Point(12, 191), AutoSize = true });
            _txtProject = new TextBox { Location = new Point(130, 188), Size = new Size(140, 24) };
            grpParams.Controls.Add(_txtProject);

            grpParams.Controls.Add(new Label { Text = "Материал:", Location = new Point(290, 191), AutoSize = true });
            _cmbMaterial = new ComboBox
            { Location = new Point(360, 188), Size = new Size(170, 24), DropDownStyle = ComboBoxStyle.DropDownList };
            grpParams.Controls.Add(_cmbMaterial);

            // --- сборка
            _btnBuild = new Button
            {
                Text = "Собрать",
                Location = new Point(12, 488),
                Size = new Size(554, 40),
                Font = new Font("Segoe UI Semibold", 10f),
            };
            _btnBuild.Click += (s, e) => Guard(BuildLayout);

            // --- экспорт (только после проверки оператором)
            var grpExport = new GroupBox
            { Text = "Экспорт — после проверки раскладки в Corel", Location = new Point(12, 538), Size = new Size(554, 186) };

            grpExport.Controls.Add(new Label { Text = "Номер сборки:", Location = new Point(12, 27), AutoSize = true });
            _txtJob = new TextBox
            { Location = new Point(130, 24), Size = new Size(400, 24), Text = "job_" + DateTime.Now.ToString("yyyyMMdd") };
            grpExport.Controls.Add(_txtJob);

            grpExport.Controls.Add(new Label { Text = "Папка:", Location = new Point(12, 62), AutoSize = true });
            _txtFolder = new TextBox { Location = new Point(130, 59), Size = new Size(330, 24) };
            grpExport.Controls.Add(_txtFolder);
            _btnBrowse = new Button { Text = "Обзор…", Location = new Point(466, 58), Size = new Size(64, 26) };
            _btnBrowse.Click += (s, e) => BrowseFolder();
            grpExport.Controls.Add(_btnBrowse);

            _chkPdf = new CheckBox { Text = "PDF печати", Location = new Point(130, 94), AutoSize = true, Checked = true };
            grpExport.Controls.Add(_chkPdf);
            _chkCutFile = new CheckBox { Text = "Файл реза", Location = new Point(250, 94), AutoSize = true, Checked = true };
            grpExport.Controls.Add(_chkCutFile);

            _btnExport = new Button
            {
                Text = "Экспортировать",
                Location = new Point(12, 128),
                Size = new Size(530, 40),
                Enabled = false,
                Font = new Font("Segoe UI Semibold", 10f),
            };
            _btnExport.Click += (s, e) => Guard(ExportFiles);
            grpExport.Controls.Add(_btnExport);

            _lblStatus = new Label
            {
                Location = new Point(12, 732),
                Size = new Size(554, 100),
                Text = "Откройте CorelDRAW, выделите макеты и нажмите «Взять выделенное».",
            };

            Controls.AddRange(new Control[]
            { _btnGrab, _btnClear, _chkTopMost, _grid, grpParams, _btnBuild, grpExport, _lblStatus });
        }

        // ----------------------------------------------------------- события

        private void Grid_CellContentClick(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0 || e.ColumnIndex != 3) return;
            _items.RemoveAt(e.RowIndex);
            RefreshGrid();
            InvalidateBuild();
        }

        private void Grid_CellEndEdit(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0 || e.ColumnIndex != 2) return;
            var raw = Convert.ToString(_grid.Rows[e.RowIndex].Cells[2].Value);
            if (int.TryParse(raw, out int copies) && copies >= 1)
            {
                _items[e.RowIndex].Copies = copies;
                InvalidateBuild();
            }
            else
            {
                _grid.Rows[e.RowIndex].Cells[2].Value = _items[e.RowIndex].Copies;
                SetStatus("Тираж — целое число не меньше 1.");
            }
        }

        // ----------------------------------------------------------- действия

        private void LoadProfiles()
        {
            _profiles = ProfileStore.Load();
            var prevId = CurrentProfile?.Id;
            _cmbProfile.Items.Clear();
            foreach (var p in _profiles) _cmbProfile.Items.Add(p);
            var restored = _profiles.FindIndex(p => p.Id == prevId);
            _cmbProfile.SelectedIndex = restored >= 0 ? restored : 0;

            var prevMaterial = _cmbMaterial.SelectedItem as string;
            _cmbMaterial.Items.Clear();
            foreach (var m in ProfileStore.LoadMaterials()) _cmbMaterial.Items.Add(m);
            if (prevMaterial != null)
            {
                int mi = _cmbMaterial.Items.IndexOf(prevMaterial);
                if (mi >= 0) _cmbMaterial.SelectedIndex = mi;
            }
        }

        private void ApplyProfileDefaults()
        {
            var p = CurrentProfile;
            if (p == null) return;

            _numGap.Value = ClampDec(_numGap, (decimal)p.GapDefault);
            _numBleed.Value = ClampDec(_numBleed, (decimal)p.BleedDefault);
            _chkRotate.Checked = p.AllowRotation;
            _chkRotate.Enabled = p.AllowRotation;

            _cmbPreset.Items.Clear();
            if (p.Field?.Presets != null)
                foreach (var pr in p.Field.Presets)
                    _cmbPreset.Items.Add(new PresetEntry { W = pr[0], L = pr.Length > 1 ? pr[1] : 0 });
            if (_cmbPreset.Items.Count > 0)
                _cmbPreset.SelectedIndex = 0; // выставит поле через ApplyPreset

            InvalidateBuild();
        }

        private void ApplyPreset()
        {
            if (_cmbPreset.SelectedItem is PresetEntry pe)
            {
                _numW.Value = ClampDec(_numW, (decimal)pe.W);
                _numD.Value = ClampDec(_numD, (decimal)pe.L);
            }
        }

        private void GrabSelection()
        {
            EnsureSession();
            var grabbed = SelectionAnalyzer.Read(_session);
            // каждое «Взять выделенное» заменяет список целиком
            _items.Clear();
            _items.AddRange(grabbed);
            RefreshGrid();
            InvalidateBuild();
            SetStatus($"Взято макетов: {grabbed.Count} (список заменён). Проставьте тиражи и параметры.");
        }

        private void BuildLayout()
        {
            if (_items.Count == 0)
                throw new InvalidOperationException("Список макетов пуст — сначала «Взять выделенное».");
            var p = CurrentProfile ?? throw new InvalidOperationException("Выберите профиль станка.");
            EnsureSession();

            var req = new NestRequest
            {
                Items = _items,
                Profile = p,
                FieldWidth = (double)_numW.Value,
                FieldLength = (double)_numD.Value,
                Gap = (double)_numGap.Value,
                Bleed = (double)_numBleed.Value,
                BleedEnabled = _chkBleed.Checked && _chkCutContour.Checked,
                MakeCutContour = _chkCutContour.Checked,
                AllowRotation = _chkRotate.Checked && p.AllowRotation,
            };

            UseWaitCursor = true;
            try
            {
                var nest = NestingEngine.Pack(req);
                _lastBuild = PageBuilder.Build(_session, nest, req, _txtJob.Text,
                    _txtProject.Text, _cmbMaterial.SelectedItem as string, SetStatus);
                _btnExport.Enabled = true;

                int copies = nest.Sheets.Sum(sh => sh.Items.Count);
                string sizes = string.Join("; ", nest.Sheets.Select(sh => $"№{sh.Index}: {sh.Width:0.#}×{sh.Length:0.#}"));
                SetStatus($"Собрано листов: {nest.Sheets.Count} ({copies} копий). {sizes}.\n" +
                          "Проверьте раскладку в CorelDRAW и нажмите «Экспортировать».");
            }
            finally
            {
                UseWaitCursor = false;
            }
        }

        private void ExportFiles()
        {
            if (_lastBuild == null)
                throw new InvalidOperationException("Сначала соберите раскладку.");
            if (!_chkPdf.Checked && !_chkCutFile.Checked)
                throw new InvalidOperationException("Отметьте, что экспортировать: PDF печати и/или файл реза.");
            if (string.IsNullOrWhiteSpace(_txtFolder.Text))
            {
                BrowseFolder();
                if (string.IsNullOrWhiteSpace(_txtFolder.Text)) return;
            }
            EnsureSession();

            var es = new ExportSettings
            {
                Pdf = _chkPdf.Checked,
                CutFile = _chkCutFile.Checked,
                Folder = _txtFolder.Text,
                Job = _txtJob.Text,
            };

            UseWaitCursor = true;
            try
            {
                var files = Exporter.Export(_session, _lastBuild, es, SetStatus);
                SetStatus("Экспортировано:\n" + string.Join("\n", files.Select(Path.GetFileName)));
            }
            finally
            {
                UseWaitCursor = false;
            }
        }

        // ------------------------------------------------------- вспомогательное

        /// <summary>Вылеты имеют смысл только вместе с контуром реза.</summary>
        private void UpdateBleedControls()
        {
            bool contour = _chkCutContour == null || _chkCutContour.Checked;
            _chkBleed.Enabled = contour;
            _numBleed.Enabled = contour && _chkBleed.Checked;
        }

        private void EnsureSession()
        {
            if (_session != null && _session.IsAlive()) return;
            _session = CorelSession.Attach();
        }

        private void RefreshGrid()
        {
            _grid.Rows.Clear();
            foreach (var it in _items)
                _grid.Rows.Add(it.Name, it.SizeText, it.Copies, null);
        }

        /// <summary>Сборка устарела (изменился состав/параметры) — экспорт до новой сборки запрещён.</summary>
        private void InvalidateBuild()
        {
            _lastBuild = null;
            _btnExport.Enabled = false;
        }

        private void BrowseFolder()
        {
            using (var dlg = new FolderBrowserDialog { Description = "Папка для файлов экспорта" })
            {
                if (dlg.ShowDialog(this) == DialogResult.OK)
                    _txtFolder.Text = dlg.SelectedPath;
            }
        }

        private void SetStatus(string text)
        {
            _lblStatus.Text = text;
            _lblStatus.Refresh();
            Application.DoEvents();
        }

        private void Guard(Action action)
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                // при обрыве COM-связи (перезапуск Corel) сбрасываем сессию
                if (_session != null && !_session.IsAlive()) _session = null;
                SetStatus("Ошибка: " + ex.Message);
                MessageBox.Show(this, ex.Message, "Раскладка", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private static decimal ClampDec(NumericUpDown num, decimal value) =>
            Math.Min(num.Maximum, Math.Max(num.Minimum, value));
    }
}
