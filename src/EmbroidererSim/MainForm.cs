using System.Globalization;
using System.Diagnostics;
using System.Text.Json;
using EmbroidererSim.Core;

namespace EmbroidererSim;

internal sealed class MainForm : Form
{
    private readonly string root;
    private readonly string[] arguments;
    private readonly FirmwareSession session = new();
    private readonly StitchCanvas canvas = new();
    private readonly NeedlePanel needle = new();
    private readonly NumberedCodeBox code = new() { Dock = DockStyle.Fill, Font = new Font("Consolas", 10), BorderStyle = BorderStyle.None, WordWrap = false, AcceptsTab = true, HideSelection = false, SelectionBackColor = Color.FromArgb(225, 238, 218), BackColor = Color.FromArgb(250, 251, 248), ForeColor = Color.FromArgb(48, 68, 61), DetectUrls = false };
    private readonly RichTextBox journal = new() { Dock = DockStyle.Fill, ReadOnly = true, Font = new Font("Consolas", 9), BorderStyle = BorderStyle.None, BackColor = Color.FromArgb(29, 42, 38), ForeColor = Color.FromArgb(211, 224, 214), WordWrap = false };
    private readonly Label state = new() { Text = "Подготовка…", AutoSize = false, Height = 42, Font = new Font("Segoe UI Semibold", 15), Dock = DockStyle.Top, ForeColor = Color.FromArgb(17, 119, 113), Padding = new Padding(12, 8, 0, 0) };
    private readonly Label coordinates = new() { Text = "X   0.000 мм\nY   0.000 мм", Height = 66, Dock = DockStyle.Top, Font = new Font("Consolas", 15), Padding = new Padding(14, 8, 0, 0) };
    private readonly Label metrics = new() { Height = 120, Dock = DockStyle.Top, Font = new Font("Segoe UI", 10), Padding = new Padding(14, 4, 0, 0) };
    private readonly Label designInfo = new() { Height = 98, Dock = DockStyle.Top, Padding = new Padding(14, 8, 0, 0), Font = new Font("Segoe UI", 9) };
    private readonly Label fileLabel = new() { AutoSize = true, ForeColor = Color.FromArgb(169, 194, 179), Font = new Font("Segoe UI", 9), Dock = DockStyle.Bottom, Padding = new Padding(20, 0, 0, 9) };
    private readonly ToolStripStatusLabel footer = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft, Text = "Настоящая прошивка ARM · модель механики" };
    private readonly ToolStripStatusLabel pointer = new() { Text = "X / Y · мм" };
    private readonly ToolStripProgressBar progress = new() { Width = 180 };
    private readonly Label activeLine = new() { Dock = DockStyle.Top, Height = 30, Padding = new Padding(8, 5, 0, 0), Text = "G-code · ещё не запущен", ForeColor = Color.FromArgb(99, 121, 111) };
    private readonly DataGridView settingsGrid = new() { Dock = DockStyle.Fill, AllowUserToAddRows = false, AllowUserToDeleteRows = false, RowHeadersVisible = false, BackgroundColor = Color.White, BorderStyle = BorderStyle.None, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, SelectionMode = DataGridViewSelectionMode.CellSelect };
    private readonly ComboBox needleMode = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 177 };
    private readonly ToolStripComboBox variant = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 88 };
    private readonly ToolStripComboBox speed = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 90 };
    private readonly NumericUpDown maxRpm = new() { Minimum = 120, Maximum = 6000, Value = 1000, Increment = 100, Width = 100 };
    private readonly CheckBox autoOperator = new() { Text = "Автообрезка и смена нити", Dock = DockStyle.Top, Height = 42, Font = new Font("Segoe UI", 9) };
    private readonly Button hardwareButton = new() { Text = "Пауза / Пуск · IN3", Font = new Font("Segoe UI", 9), Height = 34, Dock = DockStyle.Top, FlatStyle = FlatStyle.Flat };
    private readonly ToolStripButton run, pause, step, reset, importDxf;
    private readonly Button applySettings = new() { Text = "Записать настройки в симулятор", Height = 34, Dock = DockStyle.Bottom, FlatStyle = FlatStyle.Flat };
    private bool engineFailed, ready, started, loadingSettings, settingsDirty, closing, settingsApplying, settingsReadPending;
    private readonly Label settingsMessage = new() { Dock = DockStyle.Top, Height = 65, ForeColor = Color.FromArgb(99, 121, 111), Text = "Параметры из настоящего $$; запись после завершения файла или сброса. Изменения сохраняются в виртуальной EEPROM." };
    private readonly Label settingHelp = new() { Dock = DockStyle.Bottom, Height = 54, ForeColor = Color.FromArgb(99, 121, 111) };
    private readonly Label simulationInfo = new() { AutoSize = true, MaximumSize = new Size(420, 0) };
    private readonly Label overrideInfo = new() { AutoSize = true, Font = new Font("Segoe UI", 9), Text = "Подача 100% · Привод 100%" };
    private readonly List<Button> liveButtons = [];
    private readonly Button readSettings = new() { Text = "Считать $$ / отменить правки", AutoSize = true };
    private readonly ComboBox settingsGroup = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 160 };
    private readonly FirmwareInbox inbox = new();
    private readonly BoundedJournal logBuffer = new();
    private readonly System.Windows.Forms.Timer uiTimer = new() { Interval = 50 };
    private readonly FlowLayoutPanel codePages = new() { Dock = DockStyle.Top, Height = 30 };
    private readonly Button previousPage = new() { Text = "← 500 строк", AutoSize = true };
    private readonly Button nextPage = new() { Text = "500 строк →", AutoSize = true };
    private long lastJournalPaint;
    private int codeWindowStart, codeWindowCount, journalRevision = -1;
    private bool loadingCode, codeDirty, drawingDirty;
    private bool codeWindowDirty, slideQueued;
    private List<string> codeCache = [];
    private const int CodePageSize = 500, FullEditorLimit = 500;
    private string? lastSettingsFingerprint;
    private JsonElement? latest;
    private int previousLine = -2;
    private readonly CheckBox followCode = new() { Text = "Следить за выполнением", Checked = true, Dock = DockStyle.Top, Height = 26 };
    private bool selectingCode;
    private int inspectedLine = -1;
    private string? sourcePath, projectPath;
    private EmbroideryProject? currentProject;
    private string WorkingDirectory => Path.GetDirectoryName(sourcePath) ?? Path.Combine(root,"examples");
    private string fileName = "Демонстрация · два цвета";
    private DesignDocument document = DesignDocument.Parse("");
    private string? capturePath;
    private readonly System.Windows.Forms.Timer captureTimer = new() { Interval = 10000 };

    public MainForm(string root, string[] arguments)
    {
        Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
        this.root = root; this.arguments = arguments;
        Text = "Вышиватель SIM 0.4.16 · виртуальная вышивальная машина";
        Size = new Size(1440, 900); MinimumSize = new Size(1120, 740); StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Segoe UI", 10); BackColor = Color.FromArgb(238, 242, 237);
        AutoScaleMode = AutoScaleMode.Dpi;

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new Padding(0), Margin = new Padding(0) };
        layout.RowStyles.Add(new(SizeType.Absolute, 76)); layout.RowStyles.Add(new(SizeType.Absolute, 46));
        layout.RowStyles.Add(new(SizeType.Percent, 100)); layout.RowStyles.Add(new(SizeType.Absolute, 32));
        Controls.Add(layout);
        var menu = new MenuStrip();
        var fileMenu = new ToolStripMenuItem("Файл"); menu.Items.Add(fileMenu);
        void Menu(string title, Func<Task> action, Keys shortcut = Keys.None)
        { var item = new ToolStripMenuItem(title) { ShortcutKeys=shortcut }; item.Click += async (_,_) => await Guard(action); fileMenu.DropDownItems.Add(item); }
        Menu("Открыть…",Open,Keys.Control|Keys.O);
        Menu("Импорт DXF…",ImportDxf);
        Menu("Редактировать рисунок проекта…",EditProject);
        fileMenu.DropDownItems.Add(new ToolStripSeparator());
        Menu("Сохранить проект…",SaveProject,Keys.Control|Keys.S);
        Menu("Сохранить G-code…",Save,Keys.Control|Keys.Shift|Keys.S);
        fileMenu.DropDownItems.Add(new ToolStripSeparator());
        Menu("Выход",()=>{Close();return Task.CompletedTask;});
        MainMenuStrip=menu; Controls.Add(menu);
        var header = new Panel { Dock = DockStyle.Fill, BackColor = Color.FromArgb(24, 49, 41), Margin = new Padding(0) };
        header.Controls.Add(new Label { Text = "ВЫШИВАТЕЛЬ  /  SIM", AutoSize = true, ForeColor = Color.FromArgb(242, 246, 230), Font = new Font("Segoe UI Semibold", 21), Location = new Point(18, 8) });
        header.Controls.Add(new Label { Text = "ARM  ·  прошивка 0.4.0  ·  виртуальный стенд", AutoSize = true, ForeColor = Color.FromArgb(162, 193, 175), Font = new Font("Segoe UI", 10), Anchor = AnchorStyles.Top | AnchorStyles.Right, Location = new Point(950, 24) });
        var firmwareLabel = header.Controls.OfType<Label>().First(label => label.Text.StartsWith("ARM"));
        firmwareLabel.Anchor = AnchorStyles.Top | AnchorStyles.Left;
        header.Resize += (_, _) => firmwareLabel.Left = Math.Max(420, header.ClientSize.Width - firmwareLabel.PreferredWidth - 22);
        header.Controls.Add(fileLabel); layout.Controls.Add(header, 0, 0);

        var toolbar = new ToolStrip { Dock = DockStyle.Fill, GripStyle = ToolStripGripStyle.Hidden, BackColor = Color.White, Padding = new Padding(12, 6, 8, 5), Font = new Font("Segoe UI", 10), ImageScalingSize = new Size(20, 20) };
        ToolStripButton Add(string title, Func<Task> action)
        { var button = new ToolStripButton(title) { Margin = new Padding(2, 0, 5, 0), Padding = new Padding(7, 2, 7, 2) }; button.Click += async (_, _) => await Guard(action); toolbar.Items.Add(button); return button; }
        Add("Открыть…", Open); importDxf = Add("Импорт DXF…", ImportDxf); Add("Сохранить…", Save);
        toolbar.Items.Add(new ToolStripSeparator());
        run = Add("▶  Пуск", Run); run.BackColor = Color.FromArgb(220, 238, 224);
        pause = Add("Ⅱ  Пауза", () => Send(new { op = "pause" }));
        step = Add("1 стежок", Step);
        reset = Add("Сброс", Reset);
        toolbar.Items.Add(new ToolStripSeparator());
        toolbar.Items.Add(new ToolStripLabel("Прошивка")); variant.Items.AddRange(["manual", "auto"]); variant.SelectedIndex = 0; toolbar.Items.Add(variant);
        toolbar.Items.Add(new ToolStripLabel("Время")); speed.Items.AddRange(["0.25×", "0.5×", "1×", "2×", "4×", "8×", "16×", "Максимум"]); speed.SelectedIndex = 2; toolbar.Items.Add(speed);
        Add("Вписать", () => { canvas.Fit(); return Task.CompletedTask; });
        layout.Controls.Add(toolbar, 0, 1);

        var body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Padding = new Padding(12, 8, 12, 6), Margin = new Padding(0) };
        body.ColumnStyles.Add(new(SizeType.Absolute, 226)); body.ColumnStyles.Add(new(SizeType.Percent, 100)); body.ColumnStyles.Add(new(SizeType.Absolute, 460));
        layout.Controls.Add(body, 0, 2);
        var side = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Margin = new Padding(0, 0, 10, 0), AutoScroll = true };
        var info = new Panel { Height = 225, Dock = DockStyle.Top }; info.Controls.Add(metrics); info.Controls.Add(coordinates); info.Controls.Add(state);
        var mechanics = new Panel { Height = 162, Dock = DockStyle.Top, Padding = new Padding(14, 6, 14, 6) };
        mechanics.Controls.Add(autoOperator);
        mechanics.Controls.Add(hardwareButton);
        var modeRow = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 66 };
        modeRow.Controls.Add(new Label { Text = "Датчик иглы IN4", AutoSize = true });
        needleMode.Items.AddRange(["Автоматический", "Застрял: поднята", "Застрял: в ткани"]); needleMode.SelectedIndex = 0; modeRow.Controls.Add(needleMode); mechanics.Controls.Add(modeRow);
        var legend = new Label { Text = "● стежки   ┄ G0   × обрезка\nПяльцы: 200 × 200 мм\n* PWM → В: расчёт, не измерение", Dock = DockStyle.Top, Height = 80, Padding = new Padding(14, 12, 0, 0), ForeColor = Color.FromArgb(101, 122, 108), Font = new Font("Segoe UI", 9) };
        var live = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 130, FlowDirection = FlowDirection.TopDown, Padding = new Padding(10, 5, 0, 0), WrapContents = false };
        live.Controls.Add(overrideInfo);
        foreach (var (label, prefix) in new[] { ("Подача XY", "feed"), ("Привод S", "spindle") })
        {
            var row = new FlowLayoutPanel { Width = 206, Height = 48, Margin = new Padding(0) };
            row.Controls.Add(new Label { Text = label, Width = 200, Height = 18 });
            foreach (var (text, command) in new[] { ("−10%", "minus10"), ("100%", "reset"), ("+10%", "plus10") })
            {
                var button = new Button { Text = text, Width = 60, Height = 26, Margin = new Padding(0, 0, 4, 0) };
                var operation = prefix + "_" + command;
                button.Click += async (_, _) => await Guard(() => Send(new { op = "override", command = operation }));
                liveButtons.Add(button); row.Controls.Add(button);
            }
            live.Controls.Add(row);
        }
        side.Controls.Add(legend); side.Controls.Add(designInfo); side.Controls.Add(mechanics); side.Controls.Add(needle); side.Controls.Add(live); side.Controls.Add(info); body.Controls.Add(side, 0, 0);

        var field = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 10, 0), BackColor = Color.White };
        var fieldTools = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 36, Padding = new Padding(10, 6, 0, 0), BackColor = Color.White };
        fieldTools.Controls.Add(new Label { Text = "ПОЛЕ ВЫШИВКИ", Font = new Font("Segoe UI Semibold", 9), AutoSize = true, Margin = new Padding(0, 1, 16, 0) });
        var jumps = new CheckBox { Text = "Переходы", Checked = true, AutoSize = true };
        jumps.CheckedChanged += (_, _) => { canvas.ShowJumps = jumps.Checked; canvas.Invalidate(); };
        var plan = new CheckBox { Text = "План", Checked = true, AutoSize = true };
        plan.CheckedChanged += (_, _) => { canvas.ShowPlan = plan.Checked; canvas.Invalidate(); };
        var preview = new CheckBox { Text = "Превью", AutoSize = true };
        preview.CheckedChanged += (_,_) => { canvas.ShowPreview=preview.Checked; canvas.Invalidate(); };
        fieldTools.Controls.Add(jumps); fieldTools.Controls.Add(plan); fieldTools.Controls.Add(preview);
        field.Controls.Add(canvas); field.Controls.Add(fieldTools); body.Controls.Add(field, 1, 0);
        canvas.PointerChanged += text => pointer.Text = text;

        var tabs = new TabControl { Dock = DockStyle.Fill, Font = new Font("Segoe UI", 10), Margin = new Padding(0) };
        var sourceTab = new TabPage("G-code") { Padding = new Padding(8), BackColor = Color.White };
        var applyCode = new Button { Text = "Применить текст и обновить план", Dock = DockStyle.Bottom, Height = 34, FlatStyle = FlatStyle.Flat };
        var saveCode = new Button { Text="Сохранить G-code…", Dock=DockStyle.Bottom, Height=32 };
        saveCode.Click += async (_,_) => await Guard(Save);
        applyCode.Click += async (_, _) => await Guard(async () => { SetDocument(SourceFromEditor()); await Reset(); });
        codePages.Controls.Add(previousPage); codePages.Controls.Add(nextPage);
        previousPage.Click += (_,_) => ChangeCodePage(-CodePageSize); nextPage.Click += (_,_) => ChangeCodePage(CodePageSize);
        code.TextChanged += (_,_) => { if (!loadingCode) { codeDirty = true; codeWindowDirty = true; inspectedLine = -1; canvas.InspectionSegment = null; canvas.Invalidate(); activeLine.Text = "Код изменён — примените текст для обновления рисунка"; UpdateCodePageButtons(); } };
        var codeHost = new Panel { Dock = DockStyle.Fill };
        codeHost.Controls.Add(code); codeHost.Controls.Add(code.CreateGutter());
        code.ViewportChanged += (_, _) => QueueCodeSlide();
        code.MouseUp += (_, e) => { if (e.Button == MouseButtons.Left) BrowseCodeSelection(); };
        code.KeyUp += (_, e) => { if (e.KeyCode is Keys.Up or Keys.Down or Keys.Left or Keys.Right or Keys.Home or Keys.End or Keys.PageUp or Keys.PageDown) BrowseCodeSelection(); };
        followCode.CheckedChanged += (_, _) =>
        {
            if (!followCode.Checked) return;
            inspectedLine = -1; canvas.InspectionSegment = null; canvas.Invalidate();
            if (latest is { } value) { int line = value.GetProperty("line").GetInt32(); HighlightCode(line); activeLine.Text = $"Выполняется строка {line+1} из {document.Lines.Length}" + CodeRangeLabel; }
        };
        sourceTab.Controls.Add(codeHost); sourceTab.Controls.Add(followCode); sourceTab.Controls.Add(codePages); sourceTab.Controls.Add(activeLine); sourceTab.Controls.Add(applyCode); sourceTab.Controls.Add(saveCode);
        code.VisibleChanged += (_,_) => { if (code.Visible && latest is { } value) HighlightCode(value.GetProperty("line").GetInt32()); };
        var logTab = new TabPage("Журнал") { Padding = new Padding(4) };
        var input = new TextBox { Dock = DockStyle.Bottom, PlaceholderText = "Команда + Enter, например $$ или M8", Font = new Font("Consolas", 10) };
        input.KeyDown += async (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; var text = input.Text.Trim(); input.Clear(); if (text.Length > 0) await Guard(() => Send(new { op = "command", text })); } };
        logTab.Controls.Add(journal); logTab.Controls.Add(input);
        var settingsTab = BuildSettingsTab();
        tabs.TabPages.Add(sourceTab); tabs.TabPages.Add(logTab); tabs.TabPages.Add(settingsTab); tabs.TabPages.Add(BuildSimulationTab());
        if (arguments.Contains("--capture-grbl")) tabs.SelectedTab = settingsTab; body.Controls.Add(tabs, 2, 0);
        var statusBar = new StatusStrip { Dock = DockStyle.Fill, SizingGrip = false, BackColor = Color.FromArgb(230, 237, 229), Font = new Font("Segoe UI", 9) };
        statusBar.Items.Add(footer); statusBar.Items.Add(pointer); statusBar.Items.Add(progress); layout.Controls.Add(statusBar, 0, 3);

        session.Message += message => inbox.Add(session.Generation,message);
        uiTimer.Tick += (_,_) => FlushMessages(); uiTimer.Start();
        session.Diagnostic += message => Post(() => Log(message));
        session.Ended += exitCode =>
        {
            var generation = session.Generation;
            Post(() => { if (session.Generation == generation) EngineFailure($"Процесс симуляции завершён, код {exitCode}."); });
        };
        variant.SelectedIndexChanged += async (_, _) => { if (ready) await Guard(Reset); };
        speed.SelectedIndexChanged += async (_, _) => { if (ready) await Guard(() => Send(new { op = "speed", value = SimulationSpeed })); };
        needleMode.SelectedIndexChanged += async (_, _) => { if (ready) await Guard(() => Send(new { op = "needle", mode = new[] { "auto", "up", "down" }[needleMode.SelectedIndex] })); };
        autoOperator.CheckedChanged += async (_, _) => { if (ready) await Guard(() => Send(new { op = "auto_operator", enabled = autoOperator.Checked })); };
        hardwareButton.MouseDown += async (_, _) => { if (ready) await Guard(() => Send(new { op = "button", pressed = true })); };
        hardwareButton.MouseUp += async (_, _) => { if (ready) await Guard(() => Send(new { op = "button", pressed = false })); };
        hardwareButton.MouseCaptureChanged += async (_, _) => { if (ready && !hardwareButton.Capture) await Guard(() => Send(new { op = "button", pressed = false })); };
        FormClosing += (_, _) => { closing = true; uiTimer.Stop(); inbox.Dispose(); captureTimer.Stop(); session.Dispose(); };
        Shown += async (_, _) => await Guard(() =>
        {
            session.Start(root, "manual");
            return Task.CompletedTask;
        });
        SetDocument(File.ReadAllText(Path.Combine(root, "examples", "flower.ngc")));
        var captureIndex = Array.IndexOf(arguments, "--capture");
        if (captureIndex >= 0 && captureIndex + 1 < arguments.Length) capturePath = arguments[captureIndex + 1];
        captureTimer.Tick += (_, _) =>
        {
            captureTimer.Stop();
            if (capturePath is not null)
            {
                using var bitmap = new Bitmap(Width, Height); DrawToBitmap(bitmap, new Rectangle(0, 0, Width, Height));
                bitmap.Save(capturePath); Close();
            }
        };
        UpdateButtons();
    }

    private double SimulationSpeed => speed.SelectedIndex == 7 ? 0 : double.Parse(speed.Text.TrimEnd('×'), CultureInfo.InvariantCulture);

    private TabPage BuildSettingsTab()
    {
        var tab = new TabPage("Настройки GRBL") { Padding = new Padding(8), BackColor = Color.White };
        settingsGrid.Font = new Font("Segoe UI", 9);
        settingsGrid.RowTemplate.Height = 28;
        settingsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "id", HeaderText = "$", FillWeight = 32, ReadOnly = true });
        settingsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "name", HeaderText = "Параметр", FillWeight = 160, ReadOnly = true });
        settingsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "actual", HeaderText = "Сейчас", FillWeight = 58, ReadOnly = true });
        settingsGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "value", HeaderText = "Новое", FillWeight = 58 });
        foreach (var definition in GrblSettings.All)
        {
            var index = settingsGrid.Rows.Add(definition.Id.ToString(), definition.Name, "—", "—");
            var row = settingsGrid.Rows[index]; row.Tag = definition; row.Cells[3].ReadOnly = definition.ReadOnly;
            if (definition.ReadOnly) row.DefaultCellStyle.ForeColor = Color.Gray;
        }
        settingsGrid.CellValueChanged += (_, e) =>
        {
            if (!loadingSettings && e.ColumnIndex == 3 && e.RowIndex >= 0)
            { settingsDirty = true; settingsGrid.Rows[e.RowIndex].Cells[3].Style.BackColor = Color.FromArgb(255, 245, 215); }
        };
        settingsGrid.SelectionChanged += (_, _) => settingHelp.Text = (settingsGrid.CurrentRow?.Tag as GrblSetting)?.Help;
        settingsGrid.DataError += (_, e) => e.ThrowException = false;
        settingsGroup.Items.AddRange(["Все", "Оси X/Y", "Вышивка", "GRBL"]); settingsGroup.SelectedIndex = 0;
        settingsGroup.SelectedIndexChanged += (_, _) =>
        {
            settingsGrid.CurrentCell = null;
            foreach (DataGridViewRow row in settingsGrid.Rows) row.Visible = settingsGroup.SelectedIndex == 0 || ((GrblSetting)row.Tag!).Group == settingsGroup.Text;
        };
        var controls = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 42 };
        controls.Controls.Add(settingsGroup); controls.Controls.Add(readSettings);
        readSettings.Click += async (_, _) => await Guard(async () =>
        {
            settingsGrid.CancelEdit(); settingsDirty = false;
            await Send(new { op = "command", text = "$$" });
            settingsReadPending = true; settingsMessage.Text = "Чтение параметров $$…";
        });
        settingsGroup.SelectedIndex = 1;
        applySettings.Text = "Записать изменённые параметры";
        applySettings.Click += async (_, _) => await Guard(async () =>
        {
            settingsGrid.EndEdit();
            var changes = new Dictionary<string, double>();
            foreach (DataGridViewRow row in settingsGrid.Rows)
            {
                var definition = (GrblSetting)row.Tag!;
                if (definition.ReadOnly) continue;
                var text = Convert.ToString(row.Cells[3].Value, CultureInfo.InvariantCulture)?.Replace(',', '.') ?? "";
                if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || !double.IsFinite(value)) throw new FormatException("Проверьте $" + definition.Id);
                var actual = double.Parse(Convert.ToString(row.Cells[2].Value)!, CultureInfo.InvariantCulture);
                if (Math.Abs(actual - value) < 1e-8) continue;
                GrblSettings.Validate(definition.Id, value); changes[definition.Id.ToString()] = value;
            }
            if (changes.Count == 0) { settingsMessage.Text = "Нет изменённых параметров"; return; }
            settingsApplying = true; settingsMessage.Text = "Запись с подтверждением каждой команды…"; UpdateButtons();
            try { await Send(new { op = "settings", changes }); }
            catch { settingsApplying = false; UpdateButtons(); throw; }
        });
        var content = new Panel { Dock = DockStyle.Fill };
        content.Controls.Add(settingsGrid); content.Controls.Add(settingHelp); content.Controls.Add(applySettings); content.Controls.Add(controls); content.Controls.Add(settingsMessage);
        tab.Controls.Add(content);
        return tab;
    }

    private TabPage BuildSimulationTab()
    {
        var tab = new TabPage("Симуляция") { Padding = new Padding(10), BackColor = Color.White };
        var model = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true };
        model.Controls.Add(new Label { Text = "Модель привода: максимум, стежков/мин", AutoSize = true }); model.Controls.Add(maxRpm);
        model.Controls.Add(new Label { Text = "Меняется во время вышивки. Это характеристика модели,\nа не записываемая настройка GRBL.", AutoSize = true });
        model.Controls.Add(simulationInfo);
        model.Controls.Add(new Label { Text = "Время: масштаб задаётся сверху, включая «Максимум».\nФактическое ускорение зависит от нагрузки ARM-эмулятора.\n\nКнопки слева меняют GRBL override во время файла:\n«Подача XY» — скорость перемещений, «Привод S» — PWM.\nОграничения $110/$111 и $36 продолжают действовать.\nИзменение подачи не ускоряет цикл иглы.\nСлишком низкий override S может вернуть нейтраль.", AutoSize = true });
        maxRpm.ValueChanged += async (_, _) => { if (ready) await Guard(() => Send(new { op = "rpm", value = (double)maxRpm.Value })); };
        tab.Controls.Add(model); return tab;
    }

    private void Post(Action action) { if (!closing && IsHandleCreated) BeginInvoke(() => { if (!closing) action(); }); }
    private Task Send(object command) => session.Send(command);
    private async Task Guard(Func<Task> action)
    {
        try { await action(); }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or FormatException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or ArgumentException or JsonException)
        { Log("Ошибка: " + ex.Message); settingsMessage.Text = ex.Message; footer.Text = ex.Message; }
    }

    private void SetDocument(string source)
    {
        inspectedLine = -1; canvas.InspectionSegment = null; followCode.Checked = true;
        document = DesignDocument.Parse(source); codeCache = document.Lines.ToList(); codeWindowDirty = false; codeDirty = false; DisplayCodeWindow(0); canvas.SetDocument(document); started = false; previousLine = -2;
        fileLabel.Text = fileName;
        designInfo.Text = $"ПЛАН G-CODE\n{document.Stitches:N0} стежков\n{document.Width:F1} × {document.Height:F1} мм\nНить по плану: {document.ThreadLength:F0} мм";
        foreach (var warning in document.Warnings) Log(warning);
        UpdateButtons();
    }

    private async Task Open()
    {
        using var dialog = new OpenFileDialog { Filter = "Вышивка и проекты|*.embsim;*.ngc;*.gcode;*.nc;*.tap;*.txt;*.dxf|Проект вышивки|*.embsim|DXF|*.dxf|Все файлы|*.*", Title = "Открыть программу или проект вышивки", InitialDirectory=WorkingDirectory };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        if (Path.GetExtension(dialog.FileName).Equals(".embsim",StringComparison.OrdinalIgnoreCase)) { await OpenProject(dialog.FileName); return; }
        if (Path.GetExtension(dialog.FileName).Equals(".dxf", StringComparison.OrdinalIgnoreCase)) { await ImportDxfFile(dialog.FileName); return; }
        sourcePath=dialog.FileName; currentProject=null; projectPath=null;
        fileName = Path.GetFileName(dialog.FileName); SetDocument(await File.ReadAllTextAsync(dialog.FileName));
        if (ready) await Reset();
    }

    private async Task ImportDxf()
    {
        using var dialog = new OpenFileDialog { Filter = "DXF|*.dxf|Все файлы|*.*", Title = "Импорт векторного рисунка", InitialDirectory = WorkingDirectory };
        if (dialog.ShowDialog(this) == DialogResult.OK) await ImportDxfFile(dialog.FileName);
    }

    private async Task ImportDxfFile(string path)
    {
        if (latest?.GetProperty("running").GetBoolean() == true) { footer.Text = "Перед импортом DXF выполните сброс симулятора"; return; }
        footer.Text = "Чтение DXF…"; UseWaitCursor = true;
        VectorArtwork vector;
        try { vector = await DxfReader.Read(root, path); }
        finally { UseWaitCursor = false; }
        var settings = latest?.GetProperty("settings");
        var neutral = (int)Math.Round((settings?.GetProperty("34").GetDouble() ?? 50) * 10);
        var maximum = (int)Math.Round((settings?.GetProperty("36").GetDouble() ?? 86) * 10);
        var speed = (int)Math.Round((settings?.GetProperty("35").GetDouble() ?? 74) * 10);
        using var import = new DxfImportDialog(root, path, vector, neutral, maximum, speed);
        if (import.ShowDialog(this) != DialogResult.OK || import.Result is not { } result) { footer.Text = "Импорт DXF отменён"; return; }
        sourcePath=path; projectPath=null; currentProject=import.Project;
        fileName = Path.GetFileNameWithoutExtension(path) + ".ngc · из DXF";
        SetDocument(result.Gcode);
        foreach (var warning in result.Artwork.Warnings) Log(warning);
        Log($"DXF: {result.ContourCount} контуров, {result.StitchCount} стежков");
        if (ready) await Reset();
    }

    private async Task OpenProject(string path)
    {
        if (latest?.GetProperty("running").GetBoolean()==true) { footer.Text="Перед открытием проекта выполните сброс"; return; }
        var project=EmbroideryProject.Load(path);
        var code=project.Gcode ?? EmbroideryGenerator.Generate(project.Artwork,project.Options).Gcode;
        currentProject=project; projectPath=path; sourcePath=path;
        fileName=Path.GetFileName(path); SetDocument(code);
        if (ready) await Reset();
        await EditProject();
    }

    private async Task EditProject()
    {
        if(currentProject is null) { footer.Text="Сначала импортируйте DXF или откройте проект"; return; }
        if (latest?.GetProperty("running").GetBoolean()==true) { footer.Text="Перед правкой рисунка выполните сброс"; return; }
        using var editor=new DxfImportDialog(root,currentProject.SourcePath,currentProject.Artwork,
            (int)Math.Round((latest?.GetProperty("settings").GetProperty("34").GetDouble() ?? 50)*10),
            (int)Math.Round((latest?.GetProperty("settings").GetProperty("36").GetDouble() ?? 86)*10),currentProject.Options.Pwm);
        editor.RestoreProject(currentProject);
        if(editor.ShowDialog(this)!=DialogResult.OK || editor.Result is not {} result) return;
        currentProject=editor.Project; SetDocument(result.Gcode);
        if(ready) await Reset();
    }

    private Task SaveProject()
    {
        if(currentProject is null) { footer.Text="Для проекта сначала импортируйте DXF"; return Task.CompletedTask; }
        using var dialog=new SaveFileDialog { Filter="Проект вышивки|*.embsim", InitialDirectory=projectPath is null ? WorkingDirectory : Path.GetDirectoryName(projectPath), FileName=Path.GetFileName(projectPath ?? Path.ChangeExtension(sourcePath ?? "embroidery",".embsim")) };
        if(dialog.ShowDialog(this)==DialogResult.OK) { (currentProject with { Gcode=SourceFromEditor() }).Save(dialog.FileName); projectPath=dialog.FileName; footer.Text="Проект сохранён: "+dialog.FileName; }
        return Task.CompletedTask;
    }

    private async Task Save()
    {
        using var dialog = new SaveFileDialog { Filter = "G-code|*.ngc|Все файлы|*.*", FileName = sourcePath is null ? "embroidery.ngc" : Path.GetFileNameWithoutExtension(sourcePath)+".ngc", InitialDirectory=WorkingDirectory };
        if (dialog.ShowDialog(this) == DialogResult.OK) { await File.WriteAllTextAsync(dialog.FileName, SourceFromEditor()); footer.Text = "Сохранено: " + dialog.FileName; }
    }

    private async Task Reset()
    {
        settingsApplying = false; started = false; latest = null; previousLine = -2; canvas.ClearExecution(); canvas.Position = new(); canvas.Invalidate();
        if (engineFailed || !session.IsConnected)
        {
            ready = false; engineFailed = false; state.Text = "Перезапуск…";
            session.Restart(root, variant.Text);
            UpdateButtons();
            return;
        }
        engineFailed = false;
        await Send(new { op = "reset", variant = variant.Text });
        await Send(new { op = "needle", mode = new[] { "auto", "up", "down" }[needleMode.SelectedIndex] });
        await Send(new { op = "rpm", value = (double)maxRpm.Value });
        await Send(new { op = "auto_operator", enabled = autoOperator.Checked });
        await Send(new { op = "load", text = document.Source });
        UpdateButtons();
    }

    private async Task Run()
    {
        if (latest is JsonElement snapshot && snapshot.GetProperty("state").GetInt32() == 16) { await Send(new { op = "resume" }); return; }
        if (latest is JsonElement old && old.GetProperty("finished").GetBoolean()) await Reset();
        if (codeDirty) { SetDocument(SourceFromEditor()); await Reset(); }
        started = true; await Send(new { op = "start" }); UpdateButtons();
    }

    private async Task Step()
    {
        if (latest is JsonElement old && old.GetProperty("finished").GetBoolean()) await Reset();
        if (codeDirty) { SetDocument(SourceFromEditor()); await Reset(); }
        started = true; await Send(new { op = "step" }); UpdateButtons();
    }

    private void Receive(JsonElement message)
    {
        var type = message.GetProperty("type").GetString();
        switch (type)
        {
            case "ready":
                engineFailed = false; ready = true; Log("ARM-симулятор готов · прошивка 0.4.0");
                _ = Guard(async () =>
                {
                    await Send(new { op = "speed", value = SimulationSpeed });
                    await Send(new { op = "needle", mode = new[] { "auto", "up", "down" }[needleMode.SelectedIndex] });
                    await Send(new { op = "rpm", value = (double)maxRpm.Value });
                    await Send(new { op = "auto_operator", enabled = autoOperator.Checked });
                    await Send(new { op = "load", text = document.Source });
                    if (capturePath is not null) { if (!arguments.Contains("--capture-grbl")) await Run(); captureTimer.Start(); }
                });
                UpdateButtons(); break;
            case "state":
                if (engineFailed) break;
                latest = message; UpdateState(message); break;
            case "stitch":
                canvas.Executed.Add(new(new(message.GetProperty("x0").GetDouble(), message.GetProperty("y0").GetDouble()),
                    new(message.GetProperty("x").GetDouble(), message.GetProperty("y").GetDouble()), false,
                    message.GetProperty("color").GetInt32(), message.GetProperty("line").GetInt32()));
                drawingDirty = true; break;
            case "trim": canvas.Cuts.Add(new(message.GetProperty("x").GetDouble(), message.GetProperty("y").GetDouble())); drawingDirty = true; Log("Обрезка нити"); break;
            case "serial":
                var serialText = message.GetProperty("text").GetString();
                Log("← " + serialText);
                if (settingsReadPending && serialText == "ok") { settingsReadPending = false; settingsMessage.Text = "Параметры считаны из $$; правки отменены."; }
                break;
            case "command": Log($"{message.GetProperty("line").GetInt32() + 1,5} → {message.GetProperty("text").GetString()}"); break;
            case "reset": Log("Сброс · настройки прошивки сохранены в текущей сессии"); break;
            case "settings_result":
                settingsApplying = false;
                var success = message.GetProperty("ok").GetBoolean();
                if (success) settingsDirty = false;
                settingsMessage.Text = success ? "Изменения подтверждены прошивкой и сохранены. Считаны новые $$." : "Запись остановлена: " + message.GetProperty("error").GetString() + "\nРанее подтверждённые параметры уже применены; смотрите «Сейчас».";
                UpdateButtons(); break;
            case "error": settingsApplying = false; settingsMessage.Text = message.GetProperty("text").GetString(); UpdateButtons(); Log("Ошибка: " + message.GetProperty("text").GetString()); footer.Text = message.GetProperty("text").GetString(); break;
            case "fatal": EngineFailure(message.GetProperty("text").GetString() ?? "Ошибка"); break;
        }
    }

    private void EngineFailure(string text)
    {
        engineFailed = true; ready = false; settingsApplying = false;
        state.Text = "Ошибка симуляции";
        footer.Text = "Эмулятор остановлен. Нажмите «Сброс» для перезапуска с начала.";
        Log(text);
        try
        {
            var folder = Path.Combine(root, "data"); Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "recovery.ngc"), SourceFromEditor());
            File.WriteAllText(Path.Combine(folder, "last-error.log"), logBuffer.Text);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log("Не удалось сохранить диагностику: " + ex.Message); }
        UpdateButtons();
    }

    private void UpdateState(JsonElement s)
    {
        var firmwareState = s.GetProperty("state").GetInt32();
        state.Text = s.GetProperty("status").GetString();
        state.ForeColor = firmwareState == 16 ? Color.FromArgb(194, 99, 58) : Color.FromArgb(17, 119, 113);
        var x = s.GetProperty("x").GetDouble(); var y = s.GetProperty("y").GetDouble(); var pwm = s.GetProperty("pwm").GetInt32();
        coordinates.Text = $"X {x,8:F3} мм\nY {y,8:F3} мм";
        metrics.Text = $"PWM  {pwm / 10.0:F1}%  ·  {pwm * 0.005:F2} В*\nСтежки  {s.GetProperty("stitches").GetInt32()}    Обрезки  {s.GetProperty("trims").GetInt32()}\nЦиклы иглы  {s.GetProperty("cycles").GetInt32()}\nЧасы прошивки  {s.GetProperty("simSeconds").GetDouble():F1} с";
        if (s.TryGetProperty("thread", out var threadStage) && document.ThreadNumbers.TryGetValue(threadStage.GetInt32(), out var spool))
        {
            metrics.Text += $"\nНить № {spool}";
            if (firmwareState == 16 && !s.GetProperty("tail").GetBoolean() && document.Lines.ElementAtOrDefault(s.GetProperty("line").GetInt32())?.Trim() == "M6")
                state.Text = $"Смена нити № {spool}";
        }
        var oldNeedle = (needle.Phase,needle.Down,needle.Motor,needle.Lamp,needle.Tail);
        needle.Phase = s.GetProperty("phase").GetDouble(); needle.Down = s.GetProperty("needleDown").GetBoolean(); needle.Motor = s.GetProperty("motor").GetBoolean();
        needle.Lamp = s.GetProperty("lamp").GetBoolean(); needle.Tail = s.GetProperty("tail").GetBoolean();
        if (oldNeedle != (needle.Phase,needle.Down,needle.Motor,needle.Lamp,needle.Tail)) needle.Invalidate();
        var position = new PointMm(x,y); int active = s.GetProperty("line").GetInt32();
        if (canvas.Position != position || canvas.NeedleDown != needle.Down || canvas.ActiveLine != active)
        { canvas.Position = position; canvas.NeedleDown = needle.Down; canvas.ActiveLine = active; drawingDirty = true; }
        var line = s.GetProperty("line").GetInt32();
        if (line != previousLine && line >= 0 && line < document.Lines.Length)
        {
            previousLine = line; HighlightCode(line);
            if (followCode.Checked && !codeDirty) activeLine.Text = $"Выполняется строка {line + 1} из {document.Lines.Length}" + CodeRangeLabel;
        }
        progress.Value = s.GetProperty("total").GetInt32() == 0 ? 0 : Math.Clamp((s.GetProperty("ack").GetInt32() + 1) * 100 / Math.Max(1, document.Lines.Length), 0, 100);
        if (s.GetProperty("finished").GetBoolean()) { progress.Value = 100; if (followCode.Checked && !codeDirty) activeLine.Text = "Программа завершена"; }
        footer.Text = needle.Tail ? "Обрежьте хвостик и нажмите Пуск или кнопку IN3" : $"{variant.Text} · ARM ELF 0.4.0 · {state.Text}" + (s.TryGetProperty("actualSpeed", out var tempo) ? $" · время {tempo.GetDouble():F2}×" : "");
        if (s.TryGetProperty("overrides", out var overrides)) overrideInfo.Text = $"Подача {overrides.GetProperty("feed").GetInt32()}% · Привод {overrides.GetProperty("spindle").GetInt32()}%";
        if (s.TryGetProperty("actualSpeed", out var actualSpeed))
            simulationInfo.Text = $"Время: задано {(SimulationSpeed == 0 ? "Максимум" : SimulationSpeed.ToString("0.##") + "×")}, фактически {actualSpeed.GetDouble():F2}×\nМаксимум модели: {maxRpm.Value} ст/мин\nПланировщик таймеров: {(s.TryGetProperty("engine", out var engine) ? engine.GetString() : "python")}\nОграничение скорости: цикл иглы, XY и производительность эмулятора.";
        var fingerprint = s.GetProperty("settings").GetRawText()+settingsDirty+settingsApplying+settingsGrid.IsCurrentCellInEditMode;
        if (fingerprint != lastSettingsFingerprint)
        {
            lastSettingsFingerprint = fingerprint;
            loadingSettings = true;
            foreach (DataGridViewRow row in settingsGrid.Rows)
                if (s.GetProperty("settings").TryGetProperty(Convert.ToString(row.Cells[0].Value) ?? "", out var value))
                {
                    var text = value.GetDouble().ToString("0.###", CultureInfo.InvariantCulture);
                    if (!Equals(row.Cells[2].Value,text)) row.Cells[2].Value = text;
                    if (!settingsDirty && !settingsGrid.IsCurrentCellInEditMode && !settingsApplying)
                    { if (!Equals(row.Cells[3].Value,text)) row.Cells[3].Value = text; if (row.Cells[3].Style.BackColor != Color.Empty) row.Cells[3].Style.BackColor = Color.Empty; }
                }
            loadingSettings = false;
        }
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        var isRunning = ready && (latest?.GetProperty("running").GetBoolean() ?? false);
        var onHold = latest?.GetProperty("state").GetInt32() == 16;
        run.Enabled = ready && !settingsApplying && (!isRunning || onHold); run.Text = onHold ? "▶  Продолжить" : "▶  Пуск";
        pause.Enabled = ready && isRunning && !onHold; step.Enabled = ready && !settingsApplying && (!isRunning || onHold); reset.Enabled = (ready || engineFailed) && !settingsApplying;
        variant.Enabled = !isRunning && !settingsApplying; importDxf.Enabled = ready && !isRunning && !settingsApplying; hardwareButton.Enabled = ready;
        if (code.ReadOnly != (started && isRunning)) code.ReadOnly = started && isRunning;
        applySettings.Enabled = ready && !settingsApplying && !isRunning && !(latest?.GetProperty("motor").GetBoolean() ?? false) && !onHold && latest?.GetProperty("state").GetInt32() == 0;
        readSettings.Enabled = applySettings.Enabled;
        foreach (var button in liveButtons) button.Enabled = ready && !settingsApplying;
        speed.Enabled = maxRpm.Enabled = ready;
        if (settingsGrid.ReadOnly == applySettings.Enabled) settingsGrid.ReadOnly = !applySettings.Enabled;
        UpdateCodePageButtons();
    }

    private string CodeRangeLabel => document.Lines.Length > FullEditorLimit ? $" · окно {codeWindowStart+1}–{codeWindowStart+codeWindowCount}" : "";

    private void UpdateCodePageButtons()
    {
        previousPage.Enabled = !codeDirty && !code.ReadOnly && codeWindowStart > 0;
        nextPage.Enabled = !codeDirty && !code.ReadOnly && codeWindowStart+codeWindowCount < document.Lines.Length;
    }

    private void DisplayCodeWindow(int first)
    {
        CommitCodeWindow();
        bool paged = codeCache.Count > FullEditorLimit;
        codeWindowStart = paged ? Math.Clamp(first,0,Math.Max(0,codeCache.Count-CodePageSize)) : 0;
        codeWindowCount = paged ? Math.Min(CodePageSize,codeCache.Count-codeWindowStart) : codeCache.Count;
        loadingCode = true;
        try
        {
            code.FirstLineNumber = codeWindowStart + 1;
            code.Text = paged ? string.Join("\n",codeCache.Skip(codeWindowStart).Take(codeWindowCount)) : string.Join("\n",codeCache);
            code.ClearUndo();
        }
        finally { loadingCode = false; }
        codePages.Visible = false; UpdateCodePageButtons();
    }

    private void ChangeCodePage(int delta)
    {
        if (codeDirty || code.ReadOnly) return;
        DisplayCodeWindow(Math.Max(0,codeWindowStart+delta));
        BrowseCodeSelection();

    }

    private void CommitCodeWindow()
    {
        if (!codeWindowDirty) return;
        var lines = code.Text.Replace("\r", "").Split('\n');
        codeCache.RemoveRange(codeWindowStart, codeWindowCount);
        codeCache.InsertRange(codeWindowStart, lines);
        codeWindowCount = lines.Length; codeWindowDirty = false;
    }

    private string SourceFromEditor()
    {
        if (!codeDirty) return document.Source;
        CommitCodeWindow();
        return string.Join("\n",codeCache);
    }

    private void QueueCodeSlide()
    {
        if (loadingCode || selectingCode || slideQueued || !IsHandleCreated || !code.IsHandleCreated || IsDisposed) return;
        slideQueued = true;
        BeginInvoke(() => { slideQueued = false; if (!IsDisposed) SlideCodeWindow(); });
    }

    private void SlideCodeWindow()
    {
        if (loadingCode || selectingCode || codeCache.Count <= FullEditorLimit || !code.IsHandleCreated || !code.Visible) return;
        CommitCodeWindow();
        int top = code.GetLineFromCharIndex(code.GetCharIndexFromPosition(new Point(0,0)));
        int bottom = code.GetLineFromCharIndex(code.GetCharIndexFromPosition(new Point(0,Math.Max(0,code.ClientSize.Height-1))));
        if (!(top < 40 && codeWindowStart > 0 || bottom >= codeWindowCount-40 && codeWindowStart+codeWindowCount < codeCache.Count)) return;
        int globalTop = codeWindowStart+top;
        int start = Math.Clamp(globalTop-100,0,Math.Max(0,codeCache.Count-CodePageSize));
        if (start == codeWindowStart) return;
        // Do not break a multi-line selection across a window boundary.
        int selectionLine = code.GetLineFromCharIndex(code.SelectionStart);
        int selectionEndLine = code.GetLineFromCharIndex(code.SelectionStart+code.SelectionLength);
        int globalSelection = codeWindowStart+selectionLine;
        if (code.SelectionLength > 0 && (globalSelection < start || codeWindowStart+selectionEndLine >= start+CodePageSize)) return;
        int column = code.SelectionStart-code.GetFirstCharIndexFromLine(selectionLine);
        int length = code.SelectionLength;
        int topY = code.GetPositionFromCharIndex(code.GetFirstCharIndexFromLine(top)).Y;
        var scroll = code.ScrollPosition();
        selectingCode = true;
        try
        {
            DisplayCodeWindow(start);
            int localSelection = Math.Clamp(globalSelection-start,0,codeWindowCount-1);
            int index = code.GetFirstCharIndexFromLine(localSelection);
            code.Select(Math.Clamp(index+column,0,code.TextLength),Math.Min(length,Math.Max(0,code.TextLength-index-column)));
            int newTop = code.GetFirstCharIndexFromLine(globalTop-start);
            var now = code.ScrollPosition();
            int newY = code.GetPositionFromCharIndex(newTop).Y;
            code.SetScrollPosition(new Point(scroll.X,Math.Max(0,now.Y+newY-topY)));
        }
        finally { selectingCode = false; code.Invalidate(); }
    }

    private void BrowseCodeSelection()
    {
        if (loadingCode || selectingCode) return;
        followCode.Checked = false;
        if (codeDirty) { activeLine.Text = "Код изменён — примените текст для обновления рисунка"; return; }
        inspectedLine = codeWindowStart + code.GetLineFromCharIndex(code.SelectionStart);
        canvas.InspectionSegment = document.SegmentAtOrAfterLine(inspectedLine);
        canvas.Invalidate();
        var segment = canvas.InspectionSegment;
        activeLine.Text = $"Просмотр строки {inspectedLine+1}" + (segment is null ? " · нет движения" :
            $" · начало X{segment.From.X:0.###} Y{segment.From.Y:0.###}" + (segment.Line != inspectedLine ? $" (стр. {segment.Line+1})" : ""));
    }

    private void HighlightCode(int line)
    {
        if (!followCode.Checked || !code.Visible || codeDirty || line < 0 || line >= document.Lines.Length) return;
        if (line < codeWindowStart || line >= codeWindowStart+codeWindowCount) DisplayCodeWindow(Math.Max(0,line-100));
        int first = code.GetFirstCharIndexFromLine(line-codeWindowStart);
        if (first >= 0 && (code.ReadOnly || started))
        {
            selectingCode = true;
            try { code.Select(first,document.Lines[line].Length); code.ScrollToCaret(); }
            finally { selectingCode = false; }
        }
    }

    private void FlushMessages()
    {
        var watch = Stopwatch.StartNew();
        int processed = 0;
        while (processed < 1024 && watch.ElapsedMilliseconds < 8 && inbox.TryTake(out var item))
        { if (item.Generation == session.Generation) Receive(item.Message); processed++; }
        if (inbox.TakeState() is { } stateMessage && stateMessage.Generation == session.Generation) Receive(stateMessage.Message);
        if (drawingDirty) { canvas.Invalidate(); drawingDirty = false; }
        FlushJournal();
    }

    private void FlushJournal(bool force = false)
    {
        if ((!journal.Visible && !force) || journalRevision == logBuffer.Revision || !force && Environment.TickCount64-lastJournalPaint < 250) return;
        lastJournalPaint = Environment.TickCount64;
        journalRevision = logBuffer.Revision;
        journal.Text = logBuffer.Text; journal.ClearUndo(); journal.SelectionStart = journal.TextLength; journal.ScrollToCaret();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { closing = true; uiTimer.Stop(); inbox.Dispose(); session.Dispose(); uiTimer.Dispose(); captureTimer.Dispose(); }
        base.Dispose(disposing);
    }

    private void Log(string text) => logBuffer.Add(text);
}
