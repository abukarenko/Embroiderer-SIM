using EmbroidererSim.Core;

namespace EmbroidererSim;

internal sealed class RegionStyleDialog : Form
{
    public RegionStyle Result { get; private set; }
    public RegionStyleDialog(EmbroideryRegion region, ImportOptions defaults, IReadOnlyList<EmbroideryThread>? threads = null)
    {
        Result = region.Style;
        Text = $"Область {region.Id} · нить и стежки"; StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false;
        ClientSize = new(440, 400); Font = new("Segoe UI", 10); AutoScaleMode = AutoScaleMode.Dpi;
        var table = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new(16), ColumnCount = 2, AutoSize = true };
        table.ColumnStyles.Add(new(SizeType.Percent, 50)); table.ColumnStyles.Add(new(SizeType.Percent, 50)); Controls.Add(table);
        void Row(string label, Control control) { int i = table.RowCount++; table.Controls.Add(new Label { Text = label, AutoSize = true, Margin = new(0, 7, 0, 7) }, 0, i); table.Controls.Add(control, 1, i); }
        var fill = new CheckBox { Text = "Вышивать", AutoSize = true, Checked = region.Style.Fill ?? defaults.Mode == EmbroideryMode.Tatami };
        var outline = new CheckBox { Text = "Вышивать", AutoSize = true, Checked = region.Style.Outline ?? (defaults.Mode == EmbroideryMode.Outline || defaults.OutlineAfter) };
        threads ??= [new(1,region.Style.FillRgb ?? RegionEmbroidery.DefaultFill), new(2,region.Style.OutlineRgb ?? RegionEmbroidery.DefaultOutline)];
        ComboBox ThreadChoice(int? number, int rgb)
        {
            var box = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 180, DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 23 };
            foreach (var thread in threads.OrderBy(t => t.Number)) box.Items.Add(thread);
            box.DrawItem += (_,e) =>
            {
                e.DrawBackground(); if (e.Index < 0) return;
                var t = (EmbroideryThread)box.Items[e.Index]!;
                using var brush = new SolidBrush(Color.FromArgb(unchecked((int)0xff000000) | t.Rgb));
                e.Graphics.FillRectangle(brush,e.Bounds.X+3,e.Bounds.Y+3,22,16);
                e.Graphics.DrawRectangle(Pens.Gray,e.Bounds.X+3,e.Bounds.Y+3,22,16);
                TextRenderer.DrawText(e.Graphics,$"Нить {t.Number} · #{t.Rgb:X6}",box.Font,new Point(e.Bounds.X+31,e.Bounds.Y+3),e.ForeColor);
                e.DrawFocusRectangle();
            };
            box.SelectedItem = threads.FirstOrDefault(t => t.Number == number) ?? threads.FirstOrDefault(t => t.Rgb == rgb) ?? threads[0];
            return box;
        }
        var fillThread = ThreadChoice(region.Style.FillThread,region.Style.FillRgb ?? RegionEmbroidery.DefaultFill);
        var outlineThread = ThreadChoice(region.Style.OutlineThread,region.Style.OutlineRgb ?? RegionEmbroidery.DefaultOutline);
        var pattern = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 170 };
        pattern.Items.AddRange(["Кирпичик", "Диагональ", "Ёлочка", "Нерегулярный"]); pattern.SelectedIndex = (int)(region.Style.Pattern ?? defaults.Pattern);
        var angle = new NumericUpDown { Minimum = -360, Maximum = 360, DecimalPlaces = 1, Value = (decimal)(region.Style.Angle ?? defaults.FillAngle), Width = 120 };
        var spacing = new NumericUpDown { Minimum = .1m, Maximum = 10, DecimalPlaces = 2, Increment = .05m, Value = (decimal)(region.Style.Spacing ?? defaults.RowSpacing), Width = 120 };
        Row("Заливка", fill); Row("Нить заливки", fillThread); Row("Паттерн", pattern); Row("Угол, °", angle); Row("Шаг рядов, мм", spacing); Row("Обводка", outline); Row("Нить обводки", outlineThread);
        var explanation = new Label { Text = "Длина стежка и подача — общие. Номера и цвета задаются на вкладке «Нити». Сначала все заливки, затем обводки.", AutoSize = true, MaximumSize = new(365, 0) };
        table.Controls.Add(explanation, 0, table.RowCount++); table.SetColumnSpan(explanation, 2);
        var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill };
        var ok = new Button { Text = "Применить", AutoSize = true }; var cancel = new Button { Text = "Отмена", DialogResult = DialogResult.Cancel, AutoSize = true };
        buttons.Controls.Add(ok); buttons.Controls.Add(cancel); table.Controls.Add(buttons, 0, table.RowCount++); table.SetColumnSpan(buttons, 2);
        ok.Click += (_, _) => { Result = new(((EmbroideryThread)fillThread.SelectedItem!).Rgb, ((EmbroideryThread)outlineThread.SelectedItem!).Rgb, region.Style.Pattern is null && pattern.SelectedIndex == (int)defaults.Pattern ? null : (TatamiPattern)pattern.SelectedIndex, region.Style.Angle is null && (double)angle.Value == defaults.FillAngle ? null : (double)angle.Value, region.Style.Spacing is null && (double)spacing.Value == defaults.RowSpacing ? null : (double)spacing.Value, fill.Checked, outline.Checked, ((EmbroideryThread)fillThread.SelectedItem!).Number, ((EmbroideryThread)outlineThread.SelectedItem!).Number); DialogResult = DialogResult.OK; };
        AcceptButton = ok; CancelButton = cancel;
    }
}
