using EmbroidererSim.Core;

namespace EmbroidererSim;

internal sealed class RegionStyleDialog : Form
{
    public RegionStyle Result { get; private set; }
    public RegionStyleDialog(EmbroideryRegion region, ImportOptions defaults)
    {
        Result = region.Style;
        Text = $"Область {region.Id} · параметры заливки"; StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false;
        ClientSize = new(440, 280); Font = new("Segoe UI", 10); AutoScaleMode = AutoScaleMode.Dpi;
        var table = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new(16), ColumnCount = 2, AutoSize = true };
        table.ColumnStyles.Add(new(SizeType.Percent, 50)); table.ColumnStyles.Add(new(SizeType.Percent, 50)); Controls.Add(table);
        void Row(string label, Control control) { int i = table.RowCount++; table.Controls.Add(new Label { Text = label, AutoSize = true, Margin = new(0, 7, 0, 7) }, 0, i); table.Controls.Add(control, 1, i); }
        var pattern = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 170 };
        pattern.Items.AddRange(["Кирпичик", "Диагональ", "Ёлочка", "Нерегулярный"]); pattern.SelectedIndex = (int)(region.Style.Pattern ?? defaults.Pattern);
        var angle = new NumericUpDown { Minimum = -360, Maximum = 360, DecimalPlaces = 1, Value = (decimal)(region.Style.Angle ?? defaults.FillAngle), Width = 120 };
        var spacing = new NumericUpDown { Minimum = .1m, Maximum = 10, DecimalPlaces = 2, Increment = .05m, Value = (decimal)(region.Style.Spacing ?? defaults.RowSpacing), Width = 120 };
        Row("Паттерн", pattern); Row("Угол, °", angle); Row("Шаг рядов, мм", spacing);
        var explanation = new Label { Text = "Длина стежка и подача — общие. Нить назначается выбранной строке на вкладке «Траектории».", AutoSize = true, MaximumSize = new(365, 0) };
        table.Controls.Add(explanation, 0, table.RowCount++); table.SetColumnSpan(explanation, 2);
        var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill };
        var ok = new Button { Text = "Применить", AutoSize = true }; var cancel = new Button { Text = "Отмена", DialogResult = DialogResult.Cancel, AutoSize = true };
        buttons.Controls.Add(ok); buttons.Controls.Add(cancel); table.Controls.Add(buttons, 0, table.RowCount++); table.SetColumnSpan(buttons, 2);
        ok.Click += (_, _) => { Result = region.Style with {
            Pattern = region.Style.Pattern is null && pattern.SelectedIndex == (int)defaults.Pattern ? null : (TatamiPattern)pattern.SelectedIndex,
            Angle = region.Style.Angle is null && (double)angle.Value == defaults.FillAngle ? null : (double)angle.Value,
            Spacing = region.Style.Spacing is null && (double)spacing.Value == defaults.RowSpacing ? null : (double)spacing.Value };
            DialogResult = DialogResult.OK;
        };
        AcceptButton = ok; CancelButton = cancel;
    }
}
