using EmbroidererSim.Core;

namespace EmbroidererSim;

internal sealed class RegionStyleDialog : Form
{
    public RegionStyle Result { get; private set; }
    public RegionStyleDialog(EmbroideryRegion region, ImportOptions defaults)
    {
        Result = region.Style;
        Text = $"Область {region.Id} · нить и стежки"; StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false;
        ClientSize = new(420, 380); Font = new("Segoe UI", 10); AutoScaleMode = AutoScaleMode.Dpi;
        var table = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new(16), ColumnCount = 2, AutoSize = true };
        table.ColumnStyles.Add(new(SizeType.Percent, 50)); table.ColumnStyles.Add(new(SizeType.Percent, 50)); Controls.Add(table);
        void Row(string label, Control control) { int i = table.RowCount++; table.Controls.Add(new Label { Text = label, AutoSize = true, Margin = new(0, 7, 0, 7) }, 0, i); table.Controls.Add(control, 1, i); }
        var fill = new CheckBox { Text = "Вышивать", AutoSize = true, Checked = region.Style.Fill ?? defaults.Mode == EmbroideryMode.Tatami };
        var outline = new CheckBox { Text = "Вышивать", AutoSize = true, Checked = region.Style.Outline ?? (defaults.Mode == EmbroideryMode.Outline || defaults.OutlineAfter) };
        var fillColor = new Button { Text = "Цвет заливки", AutoSize = true };
        var outlineColor = new Button { Text = "Цвет обводки", AutoSize = true };
        int rgbFill = region.Style.FillRgb ?? RegionEmbroidery.DefaultFill, rgbOutline = region.Style.OutlineRgb ?? RegionEmbroidery.DefaultOutline;
        void Swatch(Button b, int rgb) { b.BackColor = Color.FromArgb(unchecked((int)0xff000000) | rgb); b.ForeColor = b.BackColor.GetBrightness() < .5 ? Color.White : Color.Black; }
        Swatch(fillColor, rgbFill); Swatch(outlineColor, rgbOutline);
        fillColor.Click += (_, _) => { using var d = new ColorDialog { Color = fillColor.BackColor, FullOpen = true }; if (d.ShowDialog(this) == DialogResult.OK) { rgbFill = d.Color.ToArgb() & 0xffffff; Swatch(fillColor, rgbFill); } };
        outlineColor.Click += (_, _) => { using var d = new ColorDialog { Color = outlineColor.BackColor, FullOpen = true }; if (d.ShowDialog(this) == DialogResult.OK) { rgbOutline = d.Color.ToArgb() & 0xffffff; Swatch(outlineColor, rgbOutline); } };
        var pattern = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 170 };
        pattern.Items.AddRange(["Кирпичик", "Диагональ", "Ёлочка", "Нерегулярный"]); pattern.SelectedIndex = (int)(region.Style.Pattern ?? defaults.Pattern);
        var angle = new NumericUpDown { Minimum = -360, Maximum = 360, DecimalPlaces = 1, Value = (decimal)(region.Style.Angle ?? defaults.FillAngle), Width = 120 };
        var spacing = new NumericUpDown { Minimum = .1m, Maximum = 10, DecimalPlaces = 2, Increment = .05m, Value = (decimal)(region.Style.Spacing ?? defaults.RowSpacing), Width = 120 };
        Row("Заливка", fill); Row("Нить заливки", fillColor); Row("Паттерн", pattern); Row("Угол, °", angle); Row("Шаг рядов, мм", spacing); Row("Обводка", outline); Row("Нить обводки", outlineColor);
        var explanation = new Label { Text = "Длина стежка и подача — общие. Смена цвета создаёт M6 с остановкой для замены нити.", AutoSize = true, MaximumSize = new(365, 0) };
        table.Controls.Add(explanation, 0, table.RowCount++); table.SetColumnSpan(explanation, 2);
        var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill };
        var ok = new Button { Text = "Применить", AutoSize = true }; var cancel = new Button { Text = "Отмена", DialogResult = DialogResult.Cancel, AutoSize = true };
        buttons.Controls.Add(ok); buttons.Controls.Add(cancel); table.Controls.Add(buttons, 0, table.RowCount++); table.SetColumnSpan(buttons, 2);
        ok.Click += (_, _) => { Result = new(rgbFill, rgbOutline, (TatamiPattern)pattern.SelectedIndex, (double)angle.Value, (double)spacing.Value, fill.Checked, outline.Checked); DialogResult = DialogResult.OK; };
        AcceptButton = ok; CancelButton = cancel;
    }
}
