using EmbroidererSim.Core;

namespace EmbroidererSim;

internal sealed class DxfImportDialog : Form
{
    private readonly string root, file, catalogPath;
    private VectorArtwork artwork;
    private VectorArtwork? beforeRepair, selectable;
    private readonly ContextMenuStrip regionMenu = new();
    private readonly DataGridView trajectoryGrid = new() { Dock = DockStyle.Fill, AllowUserToAddRows = false, AllowUserToDeleteRows = false, RowHeadersVisible = false, MultiSelect = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, BackgroundColor = Color.White };
    private bool refreshingTrajectories;
    private readonly DataGridView threadGrid = new() { Dock = DockStyle.Fill, AllowUserToAddRows = false, AllowUserToDeleteRows = false, RowHeadersVisible = false, MultiSelect = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, BackgroundColor = Color.White, ReadOnly = true };
    private readonly Button repair = new() { Text = "Исправить", AutoSize = true, Height = 35 };
    private readonly Button undoRepair = new() { Text = "Отменить исправление", AutoSize = true, Height = 35, Enabled = false };
    private readonly int neutral, maximum;
    private readonly StitchCanvas preview = new() { MoveArtwork = true };
    private readonly Label summary = new() { Dock = DockStyle.Bottom, Height = 66, Padding = new Padding(10, 8, 0, 0), ForeColor = Color.FromArgb(42, 101, 80) };
    private readonly Label sourceInfo = new() { Dock = DockStyle.Top, Height = 62, Padding = new Padding(10, 8, 0, 0) };
    private readonly TextBox notes = new() { ReadOnly = true, Multiline = true, Dock = DockStyle.Bottom, Height = 92, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.None, BackColor = Color.FromArgb(245, 247, 241) };
    private readonly NumericUpDown percent = Number(0.001m, 10000, 100, 3);
    private readonly NumericUpDown width = Number(0, 1000000, 0, 3);
    private readonly NumericUpDown height = Number(0, 1000000, 0, 3);
    private readonly NumericUpDown x = Number(-100000, 100000, 0, 3);
    private readonly NumericUpDown y = Number(-100000, 100000, 0, 3);
    private readonly NumericUpDown angle = Number(-360, 360, 0, 1);
    private readonly NumericUpDown stitch = Number(0.1m, 20, 2, 2);
    private readonly NumericUpDown feed = Number(1, 100000, 2000, 0);
    private readonly NumericUpDown pwm = Number(1, 1000, 740, 0);
    private readonly ComboBox units = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 155 };
    private readonly ComboBox anchor = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 155 };
    private readonly ComboBox regionFillThread = new() { DropDownStyle = ComboBoxStyle.DropDownList, DisplayMember = nameof(EmbroideryThread.Number), Width = 140 };
    private readonly ComboBox regionOutlineThread = new() { DropDownStyle = ComboBoxStyle.DropDownList, DisplayMember = nameof(EmbroideryThread.Number), Width = 140 };
    private readonly Label regionOutlineLabel = new() { Text = "Нить контура", AutoSize = true };
    private readonly Label selectedRegionLabel = new() { Text = "Выберите область на рисунке", AutoSize = true };
    private readonly TabPage regionsPage = new("Траектории") { BackColor = Color.White, Padding = new Padding(6) };
    private bool refreshingAssignment;
    private readonly ComboBox pattern = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 155 };
    private readonly NumericUpDown rowSpacing = Number(.1m, 10, .4m, 2);
    private readonly NumericUpDown fillAngle = Number(-360, 360, 45, 1);
    private readonly NumericUpDown minimumStitch = Number(0, 20, .5m, 2);
    private readonly NumericUpDown seed = Number(0, 100000, 1, 0);
    private readonly CheckBox underlay = new() { Text = "Редкий подстил (90° к заливке)", AutoSize = true };
    private readonly CheckBox outlineAfter = new() { Text = "Обводка после заливки", AutoSize = true };
    private readonly TabControl parameterTabs = new() { Dock = DockStyle.Fill };
    private readonly CheckBox mirror = new() { Text = "Отразить по горизонтали", AutoSize = true };
    private readonly CheckBox trim = new() { Text = "Обрезать между контурами", Checked = true, AutoSize = true };
    private readonly CheckBox join = new() { Text = "Соединять общие концы", Checked = true, AutoSize = true };
    private readonly Button generate = new() { Text = "Создать G-code", AutoSize = true, Height = 35, BackColor = Color.FromArgb(216, 237, 220) };
    private readonly System.Windows.Forms.Timer debounce = new() { Interval = 160 };
    private bool updating, busy, fitted, previewing;
    private int previewRevision;
    public ImportResult? Result { get; private set; }
    private string UnitsChoice => new[] { "auto", "mm", "cm", "in", "m" }[units.SelectedIndex];

    private static NumericUpDown Number(decimal min, decimal max, decimal value, int decimals) => new()
    { Minimum = min, Maximum = max, Value = value, DecimalPlaces = decimals, Width = 150, Increment = decimals > 0 ? 0.1m : 1 };

    public DxfImportDialog(string root, string file, VectorArtwork artwork, int neutral, int maximum, int defaultPwm, string? catalogPath = null)
    {
        Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
        this.root = root; this.file = file; this.catalogPath = catalogPath ?? Path.Combine(root,"data","threads.json"); this.artwork = artwork with { Threads = ThreadCatalog.Load(this.catalogPath) }; this.neutral = neutral; this.maximum = maximum;
        Text = "Импорт DXF · контуры и заливка"; Size = new Size(1160, 810); MinimumSize = new Size(1050, 730);
        StartPosition = FormStartPosition.CenterParent; Font = new Font("Segoe UI", 10); BackColor = Color.FromArgb(238, 242, 237);
        AutoScaleMode = AutoScaleMode.Dpi;
        var content = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(12), RowCount = 1 };
        content.ColumnStyles.Add(new(SizeType.Absolute, 340)); content.ColumnStyles.Add(new(SizeType.Percent, 100)); Controls.Add(content);
        var left = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Color.White, Margin = new Padding(0, 0, 10, 0) };
        var table = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, Padding = new Padding(10) };
        table.ColumnStyles.Add(new(SizeType.Absolute, 144)); table.ColumnStyles.Add(new(SizeType.Absolute, 158));
        void Row(string label, Control control)
        {
            var index = table.RowCount++; table.RowStyles.Add(new(SizeType.AutoSize));
            table.Controls.Add(new Label { Text = label, AutoSize = true, Margin = new Padding(0, 7, 0, 8) }, 0, index);
            control.Margin = new Padding(0, 3, 0, 3); table.Controls.Add(control, 1, index);
        }
        void Check(CheckBox box)
        {
            var index = table.RowCount++; table.RowStyles.Add(new(SizeType.AutoSize));
            box.Margin = new Padding(0, 6, 0, 4); table.Controls.Add(box, 0, index); table.SetColumnSpan(box, 2);
        }
        units.Items.AddRange(["Из файла DXF", "Миллиметры", "Сантиметры", "Дюймы", "Метры"]); units.SelectedIndex = 0;
        anchor.Items.AddRange(["Центр рисунка", "Нижний левый угол", "Ноль чертежа DXF"]); anchor.SelectedIndex = 0;
        pattern.Items.AddRange(["Кирпичик", "Диагональ", "Ёлочка", "Нерегулярный"]); pattern.SelectedIndex = 0;
        pwm.Value = Math.Clamp(defaultPwm, 1, 1000);
        Row("Единицы DXF", units); Row("Масштаб, %", percent); Row("Ширина, мм", width); Row("Высота, мм", height);
        Row("Поворот, °", angle); Check(mirror); Row("Привязка X/Y", anchor); Row("Положение X, мм", x); Row("Положение Y, мм", y);
        Row("Макс. стежок, мм", stitch); Row("Подача, мм/мин", feed); Row("PWM, промилле", pwm); Check(join); Check(trim);
        var basicPage = new TabPage("Рисунок") { AutoScroll = true, BackColor = Color.White };
        var fillPage = new TabPage("Заливка") { AutoScroll = true, BackColor = Color.White };
        basicPage.Controls.Add(table);
        var fillTable = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, Padding = new Padding(10) };
        fillTable.ColumnStyles.Add(new(SizeType.Absolute, 144)); fillTable.ColumnStyles.Add(new(SizeType.Absolute, 158));
        void FillRow(string label, Control control)
        {
            var index = fillTable.RowCount++;
            fillTable.Controls.Add(new Label { Text = label, AutoSize = true, Margin = new Padding(0, 7, 0, 8) }, 0, index);
            control.Margin = new Padding(0, 3, 0, 3); fillTable.Controls.Add(control, 1, index);
        }
        void FillWide(Control control)
        {
            int row = fillTable.RowCount++; fillTable.Controls.Add(control,0,row); fillTable.SetColumnSpan(control,2);
        }
        var sample = new PatternSample();
        var patternInfo = new Label { AutoSize = true, MaximumSize = new(290,0), Margin = new Padding(0,4,0,10) };
        void DescribePattern()
        {
            sample.UpdatePattern((TatamiPattern)pattern.SelectedIndex,(int)seed.Value);
            patternInfo.Text = new[] { "Кирпичик: точки прокола сдвигаются на ½ стежка через ряд.", "Диагональ: сдвиг точек на ¼ стежка в каждом следующем ряду.", "Ёлочка: сдвиг точек сначала растёт, затем уменьшается.", "Нерегулярный: смещение точек определяется Seed." }[pattern.SelectedIndex] + " Ряды параллельны; паттерн задаёт расположение проколов.";
        }
        FillRow("Паттерн", pattern); FillWide(sample); FillWide(patternInfo);
        FillRow("Шаг рядов, мм", rowSpacing); FillRow("Угол заливки, °", fillAngle);
        FillRow("Желаемый мин., мм", minimumStitch); FillRow("Seed паттерна", seed);
        FillWide(underlay); FillWide(outlineAfter);
        var applyFill = new Button { Text = "Применить заливку ко всем областям", AutoSize = true };
        FillWide(applyFill);
        applyFill.Click += (_,_) =>
        {
            if (!EnsureEditable() || artwork.Regions is null) return;
            artwork = artwork with { Regions = artwork.Regions.Select(r => r with { Style = r.Style with { Pattern = null, Angle = null, Spacing = null } }).ToList() };
            selectable = artwork; QueuePreview();
        };
        FillWide(new Label { AutoSize = true, MaximumSize = new(290,0), Margin = new Padding(0,12,0,0), Text = "Точки на образце — проколы иглы. Оранжевые стежки на модели короче желаемого минимума.\n\nСвои параметры области имеют приоритет. Кнопка выше возвращает всем областям общие паттерн, угол и шаг.\n\nПодстил: шаг рядов ×3, направление +90°. Обводки идут после всех заливок." });
        pattern.SelectedIndexChanged += (_,_) => DescribePattern(); seed.ValueChanged += (_,_) => DescribePattern(); DescribePattern();
        fillPage.Controls.Add(fillTable); parameterTabs.TabPages.Add(basicPage); parameterTabs.TabPages.Add(fillPage);
        var editRegion = new Button { Text = "Цвет и параметры области…", Dock = DockStyle.Bottom, Height = 34 };
        var regionHelp = new Label { Text = "Клик по области — выбор в таблице. Галка включает заливку или обводку. Участку обводки можно задать свою нить.", Dock = DockStyle.Top, Height = 64 };
        trajectoryGrid.Font = new Font("Segoe UI", 9);
        trajectoryGrid.Columns.Add(new DataGridViewCheckBoxColumn { Name = "enabled", HeaderText = "✓", FillWeight = 30 });
        trajectoryGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "region", HeaderText = "№", FillWeight = 30, ReadOnly = true });
        trajectoryGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "path", HeaderText = "Траектория", FillWeight = 110, ReadOnly = true });
        trajectoryGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "color", HeaderText = "Нить", FillWeight = 45, ReadOnly = true });
        trajectoryGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "length", HeaderText = "мм", FillWeight = 50, ReadOnly = true });
        foreach (DataGridViewColumn column in trajectoryGrid.Columns) column.SortMode = DataGridViewColumnSortMode.NotSortable;
        trajectoryGrid.CurrentCellDirtyStateChanged += (_, _) => { if (trajectoryGrid.IsCurrentCellDirty) trajectoryGrid.CommitEdit(DataGridViewDataErrorContexts.Commit); };
        trajectoryGrid.CellValueChanged += (_, e) =>
        {
            if (refreshingTrajectories || e.RowIndex < 0 || e.ColumnIndex != 0 || busy) return;
            if (trajectoryGrid.Rows[e.RowIndex].Tag is EmbroideryTrajectory path) SetTrajectory(path.Id, Convert.ToBoolean(trajectoryGrid.Rows[e.RowIndex].Cells[0].Value));
        };
        trajectoryGrid.SelectionChanged += (_, _) => HighlightTrajectory();
        editRegion.Click += (_, _) => { if (trajectoryGrid.CurrentRow?.Tag is EmbroideryTrajectory path) EditProperties(path.RegionId); };
        trajectoryGrid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0 && e.ColumnIndex != 0 && trajectoryGrid.Rows[e.RowIndex].Tag is EmbroideryTrajectory path) EditProperties(path.RegionId); };
        var tools = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 76, Padding = new Padding(0), WrapContents = true };
        var noOutlines = new Button { Text = "Без обводок", AutoSize = true };
        var duplicates = new Button { Text = "Убрать повторы обводки", AutoSize = true };
        var enableAll = new Button { Text = "Включить все", AutoSize = true };
        tools.Controls.Add(noOutlines); tools.Controls.Add(duplicates); tools.Controls.Add(enableAll);
        noOutlines.Click += (_, _) => SetTrajectories(false, outlinesOnly: true);
        enableAll.Click += (_, _) => SetTrajectories(true, outlinesOnly: false);
        duplicates.Click += (_, _) =>
        {
            if (!EnsureEditable()) return;
            artwork = TrajectoryPlanner.RemoveDuplicateOutlines(artwork, Options(), out var count);
            artwork = selectable = ThreadPalette.Ensure(artwork); RefreshRegionList(); QueuePreview();
            notes.Text = $"Отключено повторных участков обводки: {count}. Заливки сохранены.";
        };
        var assignment = new TableLayoutPanel { Dock = DockStyle.Bottom, Height = 100, ColumnCount = 2, Padding = new Padding(0,4,0,0) };
        assignment.ColumnStyles.Add(new(SizeType.Percent,50)); assignment.ColumnStyles.Add(new(SizeType.Percent,50));
        assignment.Controls.Add(selectedRegionLabel,0,0); assignment.SetColumnSpan(selectedRegionLabel,2);
        assignment.Controls.Add(new Label { Text = "Нить заливки", AutoSize = true },0,1); assignment.Controls.Add(regionFillThread,1,1);
        assignment.Controls.Add(regionOutlineLabel,0,2); assignment.Controls.Add(regionOutlineThread,1,2);
        regionFillThread.SelectionChangeCommitted += (_,_) => AssignSelectedThreads(false);
        regionOutlineThread.SelectionChangeCommitted += (_,_) => AssignSelectedThreads(true);
        regionsPage.Controls.Add(trajectoryGrid); regionsPage.Controls.Add(assignment); regionsPage.Controls.Add(editRegion); regionsPage.Controls.Add(tools); regionsPage.Controls.Add(regionHelp); parameterTabs.TabPages.Add(regionsPage);
        var threadsPage = new TabPage("Нити") { BackColor = Color.White, Padding = new Padding(6) };
        threadGrid.Columns.Add("number", "Нить №"); threadGrid.Columns.Add("color", "Цвет"); threadGrid.Columns.Add("usage", "Областей");
        foreach (DataGridViewColumn column in threadGrid.Columns) column.SortMode = DataGridViewColumnSortMode.NotSortable;
        var threadHelp = new Label { Text = "Это ваш набор катушек для любых DXF. Добавьте нити и задайте их цвета. Назначения областям — на вкладке «Траектории».\n\nПри удалении назначения переходят на ближайший оставшийся цвет. Можно удалить все и создать набор заново.", Dock = DockStyle.Top, Height = 160 };
        var threadTools = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 76 };
        var addThread = new Button { Text = "Добавить нить", AutoSize = true };
        var changeThread = new Button { Text = "Изменить цвет", AutoSize = true };
        var deleteThread = new Button { Text = "Удалить", AutoSize = true };
        threadTools.Controls.Add(addThread); threadTools.Controls.Add(changeThread); threadTools.Controls.Add(deleteThread);
        deleteThread.Click += (_,_) => { if (threadGrid.CurrentRow?.Tag is EmbroideryThread t) DeleteThread(t.Number); };
        addThread.Click += (_,_) => SetThreadColor(null,0x808080);
        changeThread.Click += (_,_) => { if (threadGrid.CurrentRow?.Tag is EmbroideryThread t) EditThread(t.Number); };
        threadGrid.CellDoubleClick += (_,e) => { if (e.RowIndex >= 0 && threadGrid.Rows[e.RowIndex].Tag is EmbroideryThread t) EditThread(t.Number); };
        threadsPage.Controls.Add(threadGrid); threadsPage.Controls.Add(threadTools); threadsPage.Controls.Add(threadHelp); parameterTabs.TabPages.Insert(2,threadsPage);
        left.Controls.Add(parameterTabs); left.Controls.Add(sourceInfo); content.Controls.Add(left, 0, 0);
        var right = new Panel { Dock = DockStyle.Fill, BackColor = Color.White };
        right.Controls.Add(preview); right.Controls.Add(notes); right.Controls.Add(summary); content.Controls.Add(right, 1, 0);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 53, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(8), BackColor = Color.White };
        var cancel = new Button { Text = "Отмена", DialogResult = DialogResult.Cancel, AutoSize = true, Height = 35 };
        var fit = new Button { Text = "Вписать", AutoSize = true, Height = 35 };
        actions.Controls.Add(cancel); actions.Controls.Add(generate); actions.Controls.Add(fit); actions.Controls.Add(undoRepair); actions.Controls.Add(repair);
        Controls.Remove(content);
        var shell = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = new Padding(0) };
        shell.RowStyles.Add(new(SizeType.Percent, 100)); shell.RowStyles.Add(new(SizeType.Absolute, 56));
        content.Margin = new Padding(0); actions.Dock = DockStyle.Fill; actions.Margin = new Padding(0);
        shell.Controls.Add(content, 0, 0); shell.Controls.Add(actions, 0, 1); Controls.Add(shell);
        CancelButton = cancel;
        fit.Click += (_, _) => preview.Fit();
        repair.Click += async (_, _) => await Repair();
        undoRepair.Click += async (_, _) =>
        {
            if (beforeRepair is null) return;
            artwork = beforeRepair with { Threads = artwork.Threads }; beforeRepair = null; undoRepair.Enabled = false; repair.Enabled = true;
            preview.SelectedRegion = -1; selectable = null; await PrepareSelection(); QueuePreview();
        };
        preview.RegionRightClicked += EditRegion;
        preview.RegionClicked += SelectRegion;
        parameterTabs.SelectedIndexChanged += (_,_) => { preview.MoveArtwork = parameterTabs.SelectedIndex == 0; HighlightTrajectory(); };
        percent.ValueChanged += (_, _) => { if (!updating) { UpdateDimensions(); QueuePreview(); } };
        width.ValueChanged += (_, _) => SetDimension(width, artwork.Width);
        height.ValueChanged += (_, _) => SetDimension(height, artwork.Height);
        foreach (var number in new[] { x, y, angle, stitch, feed, pwm, rowSpacing, fillAngle, minimumStitch, seed }) number.ValueChanged += (_, _) => QueuePreview();
        foreach (var check in new[] { mirror, trim, join, underlay, outlineAfter }) check.CheckedChanged += (_, _) => QueuePreview();
        pattern.SelectedIndexChanged += (_, _) => { seed.Enabled = pattern.SelectedIndex == 3; QueuePreview(); };
        seed.Enabled = false; outlineAfter.Checked = true;
        anchor.SelectedIndexChanged += (_, _) => QueuePreview();
        units.SelectedIndexChanged += async (_, _) => await Reload();
        preview.ArtworkDragged += delta =>
        {
            x.Value = Math.Clamp(x.Value + (decimal)delta.X, x.Minimum, x.Maximum);
            y.Value = Math.Clamp(y.Value + (decimal)delta.Y, y.Minimum, y.Maximum);
        };
        debounce.Tick += (_, _) => { debounce.Stop(); UpdatePreview(); };
        generate.Click += async (_, _) => await Generate();
        FormClosed += (_, _) => debounce.Dispose();
        UpdateDimensions(); Shown += async (_, _) =>
        {
            busy = true; parameterTabs.Enabled = false;
            try { await PrepareSelection(); }
            finally { busy = false; if (!IsDisposed) { parameterTabs.Enabled = true; UpdatePreview(); } }
        };
    }

    internal void ShowTatamiPreview()
    {
        UpdatePreview();
    }

    internal async Task ShowRegionsPreview(bool colors)
    {
        while (busy && !IsDisposed) await Task.Delay(25);
        if (IsDisposed) return;
        await Repair();
        if (colors && artwork.Regions is { } regions)
        {
            int[] palette = [0xffff00, 0x00b5e4, 0xff0000, 0x92d050, 0x7030a0, 0xffc000];
            artwork = artwork with { Threads = null, Regions = regions.Select((r, i) => r with { Style = new(palette[i % palette.Length], 0x111111, (TatamiPattern)(i % 4), 15 * (i % 6), .5, true, true) }).ToList() };
            artwork = selectable = ThreadPalette.Ensure(artwork); RefreshRegionList(); UpdatePreview();
        }
    }

    private ImportOptions Options() => new((double)percent.Value / 100, (double)angle.Value, (double)x.Value, (double)y.Value,
        (ImportAnchor)anchor.SelectedIndex, mirror.Checked, (double)stitch.Value, (double)feed.Value, (int)pwm.Value, trim.Checked, join.Checked,
        EmbroideryMode.Tatami, (TatamiPattern)pattern.SelectedIndex, (double)rowSpacing.Value,
        (double)fillAngle.Value, (double)minimumStitch.Value, underlay.Checked, outlineAfter.Checked, (int)seed.Value);

    private void SetDimension(NumericUpDown field, double original)
    {
        if (updating || original <= 1e-9) return;
        var value = field.Value / (decimal)original * 100;
        percent.Value = Math.Clamp(value, percent.Minimum, percent.Maximum);
        UpdateDimensions(); QueuePreview();
    }

    private void UpdateDimensions()
    {
        updating = true;
        width.Value = Math.Clamp((decimal)artwork.Width * percent.Value / 100, width.Minimum, width.Maximum);
        height.Value = Math.Clamp((decimal)artwork.Height * percent.Value / 100, height.Minimum, height.Maximum);
        width.Enabled = artwork.Width > 1e-9; height.Enabled = artwork.Height > 1e-9;
        sourceInfo.Text = $"{Path.GetFileName(file)}\nИсходник: {artwork.Width:F2} × {artwork.Height:F2} мм";
        updating = false;
    }

    private void QueuePreview() { if (!updating && !busy) { previewRevision++; debounce.Stop(); debounce.Start(); } }
    private async void UpdatePreview()
    {
        if (IsDisposed || busy) return;
        if (previewing) { debounce.Start(); return; }
        previewing = true; generate.Enabled = false;
        var revision = previewRevision;
        try
        {
            if ((int)pwm.Value <= neutral || (int)pwm.Value > maximum) throw new ArgumentException($"PWM должен быть выше {neutral} и не выше {maximum}, согласно профилю прошивки");
            var options = Options(); var input = artwork;
            preview.RegionArtwork = EmbroideryGenerator.Transform(selectable ?? input, options);
            summary.Text = "Построение стежков…";
            var result = await Task.Run(() => EmbroideryGenerator.Generate(input, options));
            if (IsDisposed || revision != previewRevision) return;
            var plan = DesignDocument.Parse(result.Gcode);
            preview.ShortStitchThreshold = (double)minimumStitch.Value;
            preview.SetDocument(plan, fit: !fitted);
            preview.Executed.AddRange(plan.Segments.Where(segment => !segment.Jump));
            fitted = true;
            RefreshRegionList();
            var bounds = result.Artwork;
            var outside = bounds.MinX < -100 || bounds.MaxX > 100 || bounds.MinY < -100 || bounds.MaxY > 100;
            summary.Text = $"{result.StitchCount:N0} стежков · смен нити: {plan.Lines.Count(l => l.Trim() == "M6")} · участков: {result.ContourCount} · {bounds.Width:F2} × {bounds.Height:F2} мм\nX {bounds.MinX:F2}…{bounds.MaxX:F2}   Y {bounds.MinY:F2}…{bounds.MaxY:F2}" + (outside ? " · за рамкой 200 × 200 мм" : "");
            summary.ForeColor = outside ? Color.Sienna : Color.FromArgb(42, 101, 80);
            notes.Text = (artwork.Regions is not null ? "Области: индивидуальные настройки имеют приоритет над общими.\r\n" : "Татами: максимум стежка соблюдается; короткие стежки выделены оранжевым.\r\n") + "Порядок нитей: " + string.Join(" → ", plan.ThreadNumbers.OrderBy(p => p.Key).Select(p => p.Value)) + ". ПКМ — нити и паттерн области.\r\n" + string.Join("\r\n", result.Artwork.Warnings);
            generate.Enabled = true;
        }
        catch (ArgumentException ex) { if (IsDisposed || revision != previewRevision) return; preview.SetDocument(GeometryPlan(selectable ?? artwork, Options()), fit: !fitted); fitted = true; notes.Text = "Для пересечений нажмите «Исправить». Затем ПКМ внутри области — цвет и заливка. Проверьте также параметры выше."; summary.Text = ex.Message; summary.ForeColor = Color.Firebrick; generate.Enabled = false; }
        finally
        {
            previewing = false;
            if (!IsDisposed && revision != previewRevision && !busy) { debounce.Stop(); debounce.Start(); }
        }
    }


    private static DesignDocument GeometryPlan(VectorArtwork input, ImportOptions options)
    {
        var transformed = EmbroideryGenerator.Transform(input, options);
        var code = new System.Text.StringBuilder("G21G90\n");
        foreach (var contour in transformed.Contours)
            for (int i = 0; i < contour.Points.Count; i++)
            {
                var p = contour.Points[i]; code.AppendLine(FormattableString.Invariant($"{(i == 0 ? "G0" : "G1")}X{p.X:0.###}Y{p.Y:0.###}"));
            }
        return DesignDocument.Parse(code.ToString());
    }

    private async Task PrepareSelection()
    {
        var input = artwork;
        try { var result = input.Regions is null ? await Task.Run(() => RegionTopology.Repair(input, includeHoles:true)) : input; if (!IsDisposed && ReferenceEquals(artwork, input))
            {
                beforeRepair ??= input; artwork = selectable = ThreadPalette.Ensure(result);
                undoRepair.Enabled = true; repair.Enabled = false;
            }
            RefreshRegionList(); }
        catch (ArgumentException)
        {
            if (!IsDisposed)
            {
                if (input.Contours.All(c => !c.Closed)) artwork = selectable = ThreadPalette.Ensure(input with { Regions = [] });
                else selectable = null;
                RefreshRegionList();
            }
        }
    }

    private async Task Repair()
    {
        if (busy || artwork.Regions is not null) return;
        busy = true; previewRevision++; debounce.Stop(); repair.Enabled = generate.Enabled = parameterTabs.Enabled = false;
        summary.Text = "Разделение пересечений и общих границ…";
        try
        {
            var input = artwork;
            var result = await Task.Run(() => RegionTopology.Repair(input, includeHoles:true));
            if (IsDisposed) return;
            beforeRepair = input; artwork = selectable = ThreadPalette.Ensure(result); undoRepair.Enabled = true; RefreshRegionList();
            notes.Text = string.Join("\r\n", result.Warnings);
        }
        catch (ArgumentException ex) { if (!IsDisposed) { summary.Text = ex.Message; summary.ForeColor = Color.Firebrick; } }
        finally { busy = false; if (!IsDisposed) { parameterTabs.Enabled = true; repair.Enabled = artwork.Regions is null; UpdatePreview(); } }
    }


    private void ApplyCatalog(IReadOnlyList<EmbroideryThread> threads)
    {
        var overrides = artwork.TrajectoryThreads?.Select(p =>
        {
            int? number = threads.Any(t => t.Number == p.Value) ? p.Value : ThreadPalette.Nearest(threads,ThreadPalette.Color(artwork,p.Value));
            return (p.Key,Number:number);
        }).Where(p => p.Number is not null).ToDictionary(p => p.Key,p => p.Number!.Value);
        artwork = ThreadPalette.Ensure(artwork with { Threads = threads, TrajectoryThreads = overrides });
        if (selectable is not null) selectable = artwork.Regions is not null ? artwork : ThreadPalette.Ensure(selectable with { Threads = threads });
        try { ThreadCatalog.Save(catalogPath,threads); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { notes.Text = "Не удалось сохранить набор нитей: " + ex.Message; }
        RefreshRegionList(); QueuePreview();
    }

    private void DeleteThread(int number)
    {
        if (busy) return;
        ApplyCatalog((artwork.Threads ?? []).Where(t => t.Number != number).ToList());
    }

    private void SelectRegion(int id)
    {
        var row = trajectoryGrid.Rows.Cast<DataGridViewRow>().FirstOrDefault(r => r.Tag is EmbroideryTrajectory p && p.RegionId == id && p.Fill);
        if (row is null) return;
        parameterTabs.SelectedTab = regionsPage;
        trajectoryGrid.CurrentCell = row.Cells[2];
        trajectoryGrid.FirstDisplayedScrollingRowIndex = row.Index;
        HighlightTrajectory();
    }

    private void RefreshAssignment()
    {
        refreshingAssignment = true;
        try
        {
            regionFillThread.Items.Clear(); regionOutlineThread.Items.Clear();
            foreach (var t in (selectable ?? artwork).Threads ?? []) { regionFillThread.Items.Add(t); regionOutlineThread.Items.Add(t); }
            var path = trajectoryGrid.CurrentRow?.Tag as EmbroideryTrajectory;
            var region = selectable?.Regions?.FirstOrDefault(r => r.Id == path?.RegionId);
            selectedRegionLabel.Text = region is not null ? region.IsHole ? $"Вложенная область № {region.Id}" : $"Область № {region.Id}" : path is not null ? path.Name : "Выберите область на рисунке";
            regionOutlineLabel.Text = path?.Fill == false ? "Нить участка" : "Нить контура";
            regionFillThread.Enabled = region is not null && regionFillThread.Items.Count > 0;
            regionOutlineThread.Enabled = path is not null && regionOutlineThread.Items.Count > 0;
            regionFillThread.SelectedItem = regionFillThread.Items.Cast<EmbroideryThread>().FirstOrDefault(t => t.Number == region?.Style.FillThread);
            regionOutlineThread.SelectedItem = regionOutlineThread.Items.Cast<EmbroideryThread>().FirstOrDefault(t => t.Number == (path?.Fill == false ? path.ThreadNumber : region?.Style.OutlineThread));
            foreach (var picker in new[] { regionFillThread,regionOutlineThread })
            {
                var color = picker.SelectedItem is EmbroideryThread t ? Color.FromArgb(unchecked((int)0xff000000) | t.Rgb) : Color.White;
                picker.BackColor = color; picker.ForeColor = color.GetBrightness() < .5 ? Color.White : Color.Black;
            }
        }
        finally { refreshingAssignment = false; }
    }

    private void AssignSelectedThreads(bool outlineOnly)
    {
        if (refreshingAssignment || !EnsureEditable() || trajectoryGrid.CurrentRow?.Tag is not EmbroideryTrajectory path) return;
        if (path.RegionId > 0)
        {
            var region = artwork.Regions!.First(r => r.Id == path.RegionId);
            if (outlineOnly && !path.Fill && regionOutlineThread.SelectedItem is EmbroideryThread selected)
            {
                var overrides = artwork.TrajectoryThreads?.ToDictionary(p => p.Key,p => p.Value) ?? [];
                overrides[path.Id] = selected.Number;
                artwork = artwork with { TrajectoryThreads = overrides }; selectable = artwork;
                RefreshRegionList(); QueuePreview();
            }
            else ApplyRegionStyle(region.Id,outlineOnly
                ? region.Style with { OutlineThread = (regionOutlineThread.SelectedItem as EmbroideryThread)?.Number }
                : region.Style with { FillThread = (regionFillThread.SelectedItem as EmbroideryThread)?.Number });
        }
        else if (regionOutlineThread.SelectedItem is EmbroideryThread t)
        {
            int index = 0;
            artwork = artwork with { Contours = artwork.Contours.Select(c => c.Closed ? c : ++index == int.Parse(path.Id[1..]) ? c with { OutlineThread = t.Number, OutlineRgb = t.Rgb } : c).ToList() };
            selectable = ThreadPalette.Ensure(artwork); artwork = selectable;
            RefreshRegionList(); QueuePreview();
        }
    }

    private void RefreshThreads()
    {
        int? selected = (threadGrid.CurrentRow?.Tag as EmbroideryThread)?.Number;
        threadGrid.Rows.Clear();
        foreach (var t in (selectable ?? artwork).Threads ?? [])
        {
            int uses = (selectable ?? artwork).Regions?.Count(r => r.Style.FillThread == t.Number || r.Style.OutlineThread == t.Number || (selectable ?? artwork).TrajectoryThreads?.Any(p => p.Key.StartsWith($"R{r.Id}:") && p.Value == t.Number) == true) ?? 0;
            var row = threadGrid.Rows[threadGrid.Rows.Add(t.Number,$"#{t.Rgb:X6}",uses)]; row.Tag = t;
            var color = Color.FromArgb(unchecked((int)0xff000000) | t.Rgb);
            row.Cells[1].Style.BackColor = row.Cells[1].Style.SelectionBackColor = color;
            row.Cells[1].Style.ForeColor = row.Cells[1].Style.SelectionForeColor = color.GetBrightness() < .5 ? Color.White : Color.Black;
            if (t.Number == selected) threadGrid.CurrentCell = row.Cells[0];
        }
    }

    private void EditThread(int? number)
    {
        if (busy) return;
        var threads = artwork.Threads!.ToList();
        var old = threads.FirstOrDefault(t => t.Number == number);
        using var picker = new ColorDialog { FullOpen = true, Color = Color.FromArgb(unchecked((int)0xff000000) | (old?.Rgb ?? 0x128988)) };
        if (picker.ShowDialog(this) != DialogResult.OK) return;
        SetThreadColor(number, picker.Color.ToArgb() & 0xffffff);
    }

    private void SetThreadColor(int? number, int rgb)
    {
        if (busy) return;
        var threads = artwork.Threads!.ToList();
        var old = threads.FirstOrDefault(t => t.Number == number);
        if (old is null) threads.Add(new(threads.Select(t => t.Number).DefaultIfEmpty(0).Max()+1,rgb));
        else threads[threads.IndexOf(old)] = old with { Rgb = rgb };
        ApplyCatalog(threads);
        var row = threadGrid.Rows.Cast<DataGridViewRow>().FirstOrDefault(r => r.Tag is EmbroideryThread t && t.Number == (old?.Number ?? threads.Last().Number));
        if (row is not null) { threadGrid.CurrentCell = row.Cells[0]; threadGrid.FirstDisplayedScrollingRowIndex = row.Index; }
    }

    private void RefreshRegionList()
    {
        if (IsDisposed || refreshingTrajectories) return;
        var selected = (trajectoryGrid.CurrentRow?.Tag as EmbroideryTrajectory)?.Id;
        refreshingTrajectories = true;
        try
        {
            RefreshThreads();
            trajectoryGrid.Rows.Clear();
            if (selectable is null) return;
            foreach (var path in TrajectoryPlanner.Build(selectable, Options()))
            {
                double length = path.Points.Zip(path.Points.Skip(1)).Sum(p => p.First.DistanceTo(p.Second)) * (double)percent.Value / 100;
                var index = trajectoryGrid.Rows.Add(path.Enabled, path.RegionId == 0 ? "—" : path.RegionId, path.Name, path.ThreadNumber == 0 ? "—" : path.ThreadNumber, path.Fill ? "—" : length.ToString("0.##"));
                var row = trajectoryGrid.Rows[index]; row.Tag = path; row.Cells[2].ToolTipText = path.Name;
                row.Cells[3].Style.BackColor = Color.FromArgb(unchecked((int)0xff000000) | path.Rgb);
                row.Cells[3].Style.SelectionBackColor = row.Cells[3].Style.BackColor;
                row.Cells[3].Style.ForeColor = row.Cells[3].Style.SelectionForeColor = row.Cells[3].Style.BackColor.GetBrightness() < .5 ? Color.White : Color.Black;
                row.Cells[3].ToolTipText = $"#{path.Rgb:X6}";
                row.DefaultCellStyle.ForeColor = path.Enabled ? Color.Black : Color.Gray;
                if (path.Id == selected) trajectoryGrid.CurrentCell = row.Cells[2];
            }
        }
        finally { refreshingTrajectories = false; HighlightTrajectory(); }
    }

    private void HighlightTrajectory()
    {
        if (refreshingTrajectories) return;
        RefreshAssignment();
        if (parameterTabs.SelectedTab != regionsPage)
        { preview.SelectedRegion = -1; preview.SelectedPathId = null; preview.SelectedBoundary = null; preview.Invalidate(); return; }
        if (trajectoryGrid.CurrentRow?.Tag is not EmbroideryTrajectory path || selectable is null)
        { preview.SelectedRegion = -1; preview.SelectedPathId = null; preview.SelectedBoundary = null; preview.Invalidate(); return; }
        var transformed = EmbroideryGenerator.Transform(selectable, Options());
        var worldPath = TrajectoryPlanner.Build(transformed, Options()).FirstOrDefault(p => p.Id == path.Id);
        preview.SelectedPathId = path.Id;
        preview.SelectedRegion = path.Fill ? path.RegionId : -1;
        preview.SelectedBoundary = worldPath?.Fill == false ? worldPath.Points : null;
        preview.Invalidate();
    }

    private bool EnsureEditable()
    {
        if (busy || selectable is null) return false;
        if (artwork.Regions is null) { beforeRepair = artwork; artwork = selectable; undoRepair.Enabled = true; repair.Enabled = false; }
        return true;
    }

    private void SetTrajectory(string id, bool enabled)
    {
        if (!EnsureEditable()) return;
        var values = artwork.TrajectoryEnabled?.ToDictionary(p => p.Key, p => p.Value) ?? [];
        values[id] = enabled;
        artwork = artwork with { TrajectoryEnabled = values }; selectable = artwork;
        QueuePreview();
    }

    private void SetTrajectories(bool enabled, bool outlinesOnly)
    {
        if (!EnsureEditable()) return;
        var values = artwork.TrajectoryEnabled?.ToDictionary(p => p.Key, p => p.Value) ?? [];
        foreach (var path in TrajectoryPlanner.Build(artwork, Options()).Where(p => !outlinesOnly || !p.Fill)) values[path.Id] = enabled;
        artwork = artwork with { TrajectoryEnabled = values }; selectable = artwork;
        RefreshRegionList(); QueuePreview();
    }

    private void ApplyRegionStyle(int id, RegionStyle style, bool applyEnableFlags = false)
    {
        if (!EnsureEditable()) return;
        var paths = TrajectoryPlanner.Build(artwork, Options());
        var values = artwork.TrajectoryEnabled?.ToDictionary(p => p.Key, p => p.Value) ?? [];
        foreach (var path in paths.Where(p => p.RegionId == id)) values[path.Id] = path.Enabled;
        bool oldFill = paths.Any(p => p.RegionId == id && p.Fill && p.Enabled);
        bool oldOutline = paths.Any(p => p.RegionId == id && !p.Fill && p.Enabled);
        bool newFill = style.Fill ?? Options().Mode == EmbroideryMode.Tatami;
        bool newOutline = style.Outline ?? (Options().Mode == EmbroideryMode.Outline || Options().OutlineAfter);
        foreach (var path in paths.Where(p => applyEnableFlags && p.RegionId == id && (p.Fill ? newFill != oldFill : newOutline != oldOutline))) values.Remove(path.Id);
        var previousStyle = artwork.Regions!.First(r => r.Id == id).Style;
        var overrides = artwork.TrajectoryThreads;
        if (previousStyle.OutlineThread != style.OutlineThread)
            overrides = overrides?.Where(p => !p.Key.StartsWith($"R{id}:")).ToDictionary(p => p.Key,p => p.Value);
        artwork = artwork with { Regions = artwork.Regions!.Select(r => r.Id == id ? r with { Style = style } : r).ToList(), TrajectoryEnabled = values, TrajectoryThreads = overrides };
        artwork = selectable = ThreadPalette.Ensure(artwork); RefreshRegionList(); QueuePreview();
    }

    private void EditProperties(int id)
    {
        if (busy || id <= 0 || selectable?.Regions is null || selectable.Threads?.Count == 0) return;
        var region = selectable.Regions.First(r => r.Id == id);
        var paths = TrajectoryPlanner.Build(selectable, Options()).Where(p => p.RegionId == id).ToList();
        using var dialog = new RegionStyleDialog(region with { Style = region.Style with { Fill = paths.Any(p => p.Fill && p.Enabled), Outline = paths.Any(p => !p.Fill && p.Enabled) } }, Options(), selectable.Threads);
        if (dialog.ShowDialog(this) == DialogResult.OK) ApplyRegionStyle(id, dialog.Result,applyEnableFlags:true);
    }

    private void EditRegion(int id, Point location)
    {
        if (busy || selectable?.Regions is null) return;
        var region = selectable.Regions.First(r => r.Id == id);
        SelectRegion(id);
        var row = trajectoryGrid.Rows.Cast<DataGridViewRow>().FirstOrDefault(r => r.Tag is EmbroideryTrajectory p && p.RegionId == id && p.Fill);
        if (row is not null) trajectoryGrid.CurrentCell = row.Cells[2];
        var menu = regionMenu;
        foreach (ToolStripItem old in menu.Items.Cast<ToolStripItem>().ToArray()) old.Dispose();
        menu.Items.Clear();
        menu.Items.Add($"Область {id}").Enabled = false;
        void Apply(RegionStyle style) => ApplyRegionStyle(id, style,applyEnableFlags:true);
        menu.Items.Add("Цвет и параметры…", null, (_, _) => EditProperties(id));
        void ThreadItem(string text, bool fill)
        {
            var submenu = new ToolStripMenuItem(text);
            foreach (var t in selectable.Threads ?? [])
            {
                var item = new ToolStripMenuItem($"Нить {t.Number} · #{t.Rgb:X6}") { Checked = (fill ? region.Style.FillThread : region.Style.OutlineThread) == t.Number };
                item.Click += (_,_) => Apply(fill ? region.Style with { FillThread = t.Number, FillRgb = t.Rgb, Fill = true } : region.Style with { OutlineThread = t.Number, OutlineRgb = t.Rgb, Outline = true });
                submenu.DropDownItems.Add(item);
            }
            menu.Items.Add(submenu);
        }
        ThreadItem("Нить заливки", true); ThreadItem("Нить обводки", false);
        var patterns = new ToolStripMenuItem("Паттерн заливки");
        var names = new[] { "Кирпичик", "Диагональ", "Ёлочка", "Нерегулярный" };
        foreach (var value in Enum.GetValues<TatamiPattern>())
        {
            var item = new ToolStripMenuItem(names[(int)value]) { Checked = (region.Style.Pattern ?? Options().Pattern) == value };
            item.Click += (_, _) => Apply(region.Style with { Pattern = value, Fill = true }); patterns.DropDownItems.Add(item);
        }
        menu.Items.Add(patterns); menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Без заливки", null, (_, _) => Apply(region.Style with { Fill = false }));
        menu.Items.Add("Сбросить к общим параметрам", null, (_, _) =>
        {
            if (!EnsureEditable()) return;
            var values = artwork.TrajectoryEnabled?.Where(p => !p.Key.StartsWith($"R{id}:")).ToDictionary(p => p.Key, p => p.Value);
            artwork = artwork with { Regions = artwork.Regions!.Select(r => r.Id == id ? r with { Style = new() } : r).ToList(), TrajectoryEnabled = values,
                TrajectoryThreads = artwork.TrajectoryThreads?.Where(p => !p.Key.StartsWith($"R{id}:")).ToDictionary(p => p.Key,p => p.Value) };
            artwork = selectable = ThreadPalette.Ensure(artwork); RefreshRegionList(); QueuePreview();
        });
        menu.Show(preview, location);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) regionMenu.Dispose();
        base.Dispose(disposing);
    }

    private async Task Reload()
    {
        if (busy) return;
        previewRevision++; busy = true; units.Enabled = generate.Enabled = false; summary.Text = "Чтение единиц DXF…";
        try { var loaded = await DxfReader.Read(root, file, UnitsChoice); if (IsDisposed) return; artwork = loaded with { Threads = artwork.Threads }; beforeRepair = null; undoRepair.Enabled = false; repair.Enabled = true; fitted = false; await PrepareSelection(); UpdateDimensions(); }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException) { MessageBox.Show(this, ex.Message, "Импорт DXF", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        finally { busy = false; if (!IsDisposed) { units.Enabled = true; UpdatePreview(); } }
    }

    private async Task Generate()
    {
        if (busy) return;
        debounce.Stop(); busy = true; parameterTabs.Enabled = false; generate.Enabled = false; summary.Text = "Преобразование DXF в G-code…";
        try
        {
            var options = Options();
            var precise = artwork.Regions is not null ? artwork :
                await DxfReader.Read(root, file, UnitsChoice, Math.Clamp(0.01 / options.Scale, 0.000001, 1));
            if (IsDisposed) return;
            Result = await Task.Run(() => EmbroideryGenerator.Generate(precise, options));
            if (IsDisposed) return;
            DialogResult = DialogResult.OK; Close();
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or System.Text.Json.JsonException)
        { if (!IsDisposed) { summary.Text = ex.Message; summary.ForeColor = Color.Firebrick; } }
        finally { busy = false; if (!IsDisposed) { parameterTabs.Enabled = true; UpdatePreview(); } }
    }
}
