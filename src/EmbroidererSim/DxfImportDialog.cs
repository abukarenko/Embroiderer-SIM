using EmbroidererSim.Core;

namespace EmbroidererSim;

internal sealed class DxfImportDialog : Form
{
    private readonly string root, file;
    private VectorArtwork artwork;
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
    private readonly CheckBox mirror = new() { Text = "Отразить по горизонтали", AutoSize = true };
    private readonly CheckBox trim = new() { Text = "Обрезать между контурами", Checked = true, AutoSize = true };
    private readonly CheckBox join = new() { Text = "Соединять общие концы", Checked = true, AutoSize = true };
    private readonly Button generate = new() { Text = "Создать G-code", AutoSize = true, Height = 35, BackColor = Color.FromArgb(216, 237, 220) };
    private readonly System.Windows.Forms.Timer debounce = new() { Interval = 160 };
    private bool updating, busy, fitted;
    public ImportResult? Result { get; private set; }
    private string UnitsChoice => new[] { "auto", "mm", "cm", "in", "m" }[units.SelectedIndex];

    private static NumericUpDown Number(decimal min, decimal max, decimal value, int decimals) => new()
    { Minimum = min, Maximum = max, Value = value, DecimalPlaces = decimals, Width = 150, Increment = decimals > 0 ? 0.1m : 1 };

    public DxfImportDialog(string root, string file, VectorArtwork artwork, int neutral, int maximum, int defaultPwm)
    {
        Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
        this.root = root; this.file = file; this.artwork = artwork; this.neutral = neutral; this.maximum = maximum;
        Text = "Импорт DXF · контурная вышивка"; Size = new Size(1160, 810); MinimumSize = new Size(1050, 730);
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
        pwm.Value = Math.Clamp(defaultPwm, 1, 1000);
        Row("Единицы DXF", units); Row("Масштаб, %", percent); Row("Ширина, мм", width); Row("Высота, мм", height);
        Row("Поворот, °", angle); Check(mirror); Row("Привязка X/Y", anchor); Row("Положение X, мм", x); Row("Положение Y, мм", y);
        Row("Стежок, мм", stitch); Row("Подача, мм/мин", feed); Row("PWM, промилле", pwm); Check(join); Check(trim);
        left.Controls.Add(table); left.Controls.Add(sourceInfo); content.Controls.Add(left, 0, 0);
        var right = new Panel { Dock = DockStyle.Fill, BackColor = Color.White };
        right.Controls.Add(preview); right.Controls.Add(notes); right.Controls.Add(summary); content.Controls.Add(right, 1, 0);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 53, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(8), BackColor = Color.White };
        var cancel = new Button { Text = "Отмена", DialogResult = DialogResult.Cancel, AutoSize = true, Height = 35 };
        var fit = new Button { Text = "Вписать", AutoSize = true, Height = 35 };
        actions.Controls.Add(cancel); actions.Controls.Add(generate); actions.Controls.Add(fit);
        Controls.Remove(content);
        var shell = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = new Padding(0) };
        shell.RowStyles.Add(new(SizeType.Percent, 100)); shell.RowStyles.Add(new(SizeType.Absolute, 56));
        content.Margin = new Padding(0); actions.Dock = DockStyle.Fill; actions.Margin = new Padding(0);
        shell.Controls.Add(content, 0, 0); shell.Controls.Add(actions, 0, 1); Controls.Add(shell);
        CancelButton = cancel;
        fit.Click += (_, _) => preview.Fit();
        percent.ValueChanged += (_, _) => { if (!updating) { UpdateDimensions(); QueuePreview(); } };
        width.ValueChanged += (_, _) => SetDimension(width, artwork.Width);
        height.ValueChanged += (_, _) => SetDimension(height, artwork.Height);
        foreach (var number in new[] { x, y, angle, stitch, feed, pwm }) number.ValueChanged += (_, _) => QueuePreview();
        foreach (var check in new[] { mirror, trim, join }) check.CheckedChanged += (_, _) => QueuePreview();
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
        UpdateDimensions(); Shown += (_, _) => UpdatePreview();
    }

    private ImportOptions Options() => new((double)percent.Value / 100, (double)angle.Value, (double)x.Value, (double)y.Value,
        (ImportAnchor)anchor.SelectedIndex, mirror.Checked, (double)stitch.Value, (double)feed.Value, (int)pwm.Value, trim.Checked, join.Checked);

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

    private void QueuePreview() { if (!updating && !busy) { debounce.Stop(); debounce.Start(); } }
    private void UpdatePreview()
    {
        try
        {
            if ((int)pwm.Value <= neutral || (int)pwm.Value > maximum) throw new ArgumentException($"PWM должен быть выше {neutral} и не выше {maximum}, согласно профилю прошивки");
            var result = EmbroideryGenerator.Generate(artwork, Options());
            var plan = DesignDocument.Parse(result.Gcode);
            preview.SetDocument(plan, fit: !fitted);
            preview.Executed.AddRange(plan.Segments.Where(segment => !segment.Jump));
            fitted = true;
            var bounds = result.Artwork;
            var outside = bounds.MinX < -100 || bounds.MaxX > 100 || bounds.MinY < -100 || bounds.MaxY > 100;
            summary.Text = $"{result.StitchCount:N0} стежков · {result.ContourCount} контуров · {bounds.Width:F2} × {bounds.Height:F2} мм\nX {bounds.MinX:F2}…{bounds.MaxX:F2}   Y {bounds.MinY:F2}…{bounds.MaxY:F2}" + (outside ? " · за рамкой 200 × 200 мм" : "");
            summary.ForeColor = outside ? Color.Sienna : Color.FromArgb(42, 101, 80);
            notes.Text = "Контурная вышивка, без заливки. Размеры сохраняют пропорции.\r\n" + string.Join("\r\n", artwork.Warnings);
            generate.Enabled = true;
        }
        catch (ArgumentException ex) { summary.Text = ex.Message; summary.ForeColor = Color.Firebrick; generate.Enabled = false; }
    }

    private async Task Reload()
    {
        if (busy) return;
        busy = true; units.Enabled = generate.Enabled = false; summary.Text = "Чтение единиц DXF…";
        try { var loaded = await DxfReader.Read(root, file, UnitsChoice); if (IsDisposed) return; artwork = loaded; fitted = false; UpdateDimensions(); }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException) { MessageBox.Show(this, ex.Message, "Импорт DXF", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        finally { busy = false; if (!IsDisposed) { units.Enabled = true; UpdatePreview(); } }
    }

    private async Task Generate()
    {
        if (busy) return;
        debounce.Stop(); busy = true; generate.Enabled = false; summary.Text = "Преобразование DXF в G-code…";
        try
        {
            var options = Options();
            var precise = await DxfReader.Read(root, file, UnitsChoice, Math.Clamp(0.01 / options.Scale, 0.000001, 1));
            if (IsDisposed) return;
            Result = EmbroideryGenerator.Generate(precise, options);
            DialogResult = DialogResult.OK; Close();
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or System.Text.Json.JsonException)
        { if (!IsDisposed) { summary.Text = ex.Message; summary.ForeColor = Color.Firebrick; } }
        finally { busy = false; if (!IsDisposed) generate.Enabled = true; }
    }
}
