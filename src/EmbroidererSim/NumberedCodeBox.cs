using System.Globalization;

namespace EmbroidererSim;

// Numbers belong to the editor only: copying/saving returns the unchanged G-code.
internal sealed class NumberedCodeBox : RichTextBox
{
    public event EventHandler? ViewportChanged;
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern IntPtr SendPoint(IntPtr window, int message, IntPtr wParam, ref Point point);
    public Point ScrollPosition()
    { var point = new Point(); SendPoint(Handle, 0x400+221, IntPtr.Zero, ref point); return point; }
    public void SetScrollPosition(Point point) => SendPoint(Handle, 0x400+222, IntPtr.Zero, ref point);

    private LineGutter? gutter;
    private int firstLineNumber = 1;
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int FirstLineNumber
    {
        get => firstLineNumber;
        set { firstLineNumber = value; gutter?.RefreshWidth(); gutter?.Invalidate(); }
    }

    public Control CreateGutter() => gutter ??= new LineGutter(this);

    protected override void OnTextChanged(EventArgs e)
    {
        base.OnTextChanged(e);
        gutter?.RefreshWidth(); gutter?.Invalidate();
    }
    protected override void OnSelectionChanged(EventArgs e) { base.OnSelectionChanged(e); gutter?.Invalidate(); Invalidate(); ViewportChanged?.Invoke(this, EventArgs.Empty); }
    protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); gutter?.RefreshWidth(); gutter?.Invalidate(); }
    protected override void OnResize(EventArgs e) { base.OnResize(e); gutter?.Invalidate(); }
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetUpdateRect(IntPtr window, out NativeRect rect, bool erase);

    protected override void WndProc(ref Message m)
    {
        var update = new NativeRect();
        bool repaint = m.Msg == 0xF && GetUpdateRect(Handle, out update, false);
        base.WndProc(ref m);
        // Overlay only: preserve caret, plain text, clipboard and native undo history.
        if (repaint && IsHandleCreated)
        {
            using var graphics = Graphics.FromHwnd(Handle);
            graphics.SetClip(Rectangle.FromLTRB(update.Left, update.Top, update.Right, update.Bottom));
            PaintCurrentLine(graphics);
        }
        else if (m.Msg == 0x318 && m.WParam != IntPtr.Zero)
        {
            using var graphics = Graphics.FromHdc(m.WParam);
            PaintCurrentLine(graphics);
        }
        if (m.Msg is 0x115 or 0x20A) ViewportChanged?.Invoke(this, EventArgs.Empty);
        // Native RichEdit scrolling, including ScrollToCaret and scrollbar dragging.
        if (m.Msg is 0x115 or 0x114 or 0x20A or 0xB7 or 0xB6 or 0xF) gutter?.Invalidate();
    }

    private void PaintCurrentLine(Graphics graphics)
    {
        int line = GetLineFromCharIndex(SelectionStart);
        int first = GetFirstCharIndexFromLine(line);
        if (first < 0) return;
        int y = GetPositionFromCharIndex(first).Y;
        if (y + Font.Height < 0 || y >= ClientSize.Height) return;
        using var tint = new SolidBrush(Color.FromArgb(30, Color.DodgerBlue));
        graphics.FillRectangle(tint, 0, y, ClientSize.Width, Font.Height);
        using var border = new Pen(Color.FromArgb(100, Color.DodgerBlue));
        graphics.DrawLine(border, 0, y + Font.Height - 1, ClientSize.Width, y + Font.Height - 1);
    }

    private sealed class LineGutter : Control
    {
        private readonly NumberedCodeBox editor;
        public LineGutter(NumberedCodeBox editor)
        {
            this.editor = editor;
            Dock = DockStyle.Left; BackColor = Color.FromArgb(240, 244, 240);
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            AccessibleName = "Номера строк GRBL";
            RefreshWidth();
        }
        public void RefreshWidth()
        {
            if (!editor.IsHandleCreated) { Width = 54; return; }
            int last = editor.FirstLineNumber + editor.GetLineFromCharIndex(editor.TextLength);
            int width = TextRenderer.MeasureText(last.ToString(CultureInfo.InvariantCulture), editor.Font).Width + 18;
            Width = Math.Max(48, width);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (!editor.IsHandleCreated) return;
            int first = editor.GetLineFromCharIndex(editor.GetCharIndexFromPosition(new Point(0, 0)));
            int last = editor.GetLineFromCharIndex(editor.GetCharIndexFromPosition(new Point(0, editor.ClientSize.Height - 1)));
            int selected = editor.GetLineFromCharIndex(editor.SelectionStart);
            for (int line = first; line <= last; line++)
            {
                int index = editor.GetFirstCharIndexFromLine(line);
                if (index < 0) break;
                int y = editor.GetPositionFromCharIndex(index).Y;
                var rect = new Rectangle(0, y, Width - 7, editor.Font.Height);
                if (line == selected) e.Graphics.FillRectangle(SystemBrushes.ControlLight, new Rectangle(0, y, Width, editor.Font.Height));
                TextRenderer.DrawText(e.Graphics, (editor.FirstLineNumber + line).ToString(CultureInfo.InvariantCulture), editor.Font,
                    rect, line == selected ? Color.FromArgb(30, 100, 100) : Color.Gray,
                    TextFormatFlags.Right | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            }
        }
    }
}
