using System.Runtime.InteropServices;
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

class MonoCheckBox : CheckBox
{
    public MonoCheckBox()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.Opaque | ControlStyles.AllPaintingInWmPaint |
            ControlStyles.ResizeRedraw | ControlStyles.OptimizedDoubleBuffer, true);
        UseVisualStyleBackColor = false;
        BackColor = Theme.Canvas;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        // The buffer may still contain another control. Cover the dirty region before drawing the glyph and label.
        using (var background = new SolidBrush(BackColor))
            g.FillRectangle(background, e.ClipRectangle);
        int size = LogicalToDeviceUnits(16), left = LogicalToDeviceUnits(2), top = (Height - size) / 2;
        var box = new Rectangle(left, top, size, size);
        var ink = Enabled ? Theme.Text : Theme.Muted;
        using (var fill = new SolidBrush(Checked ? Theme.Primary : Theme.Surface))
        using (var edge = new Pen(Enabled ? Theme.Muted : Theme.Line))
        {
            g.FillRectangle(fill, box);
            g.DrawRectangle(edge, box);
        }

        if (Checked)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var pen = new Pen(Theme.OnPrimary, Math.Max(1.5f, size * .13f)))
                g.DrawLines(pen, new[] { new PointF(left + .2f * size, top + .52f * size), new PointF(left + .42f * size, top + .72f * size), new PointF(left + .82f * size, top + .28f * size) });
        }

        int x = size + LogicalToDeviceUnits(10);
        TextRenderer.DrawText(g, Text, Font, new Rectangle(x, 0, Width - x, Height), ink, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.PreserveGraphicsClipping);
        if (Focused && ShowFocusCues)
            ControlPaint.DrawFocusRectangle(g, ClientRectangle, ink, Theme.Canvas);
    }
}

class MonoList : ListBox
{
    public Func<object, string> Heading { get; set; }
    public Func<object, string> Caption { get; set; }

    public MonoList()
    {
        DrawMode = DrawMode.OwnerDrawFixed;
        IntegralHeight = false;
        Heading = item => ((Snapshot)item).Name;
        Caption = item => ((Snapshot)item).SavedAt();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        UpdateRowHeight();
    }

    void UpdateRowHeight()
    {
        ItemHeight = 2 * Font.Height + LogicalToDeviceUnits(12);
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        UpdateRowHeight();
    }

    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= Items.Count)
            return;
        bool selected = (e.State & DrawItemState.Selected) != 0;
        using (var bg = new SolidBrush(selected ? Theme.Primary : Theme.Surface))
            e.Graphics.FillRectangle(bg, e.Bounds);
        var r = e.Bounds;
        r.Inflate(-LogicalToDeviceUnits(7), -LogicalToDeviceUnits(3));
        var item = Items[e.Index];
        var line = new Rectangle(r.Left, r.Top, r.Width, r.Height / 2);
        var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
        TextRenderer.DrawText(e.Graphics, Heading(item), Font, line, selected ? Theme.OnPrimary : Theme.Text, flags);
        line.Offset(0, line.Height);
        TextRenderer.DrawText(e.Graphics, Caption(item), Font, line, selected ? Theme.OnPrimary : Theme.Muted, flags);
        if ((e.State & DrawItemState.Focus) != 0)
            e.DrawFocusRectangle();
    }
}

class Notice
{
    public static DialogResult Show(Form owner, string message, string title, MessageBoxButtons buttons = MessageBoxButtons.OK, MessageBoxIcon icon = MessageBoxIcon.None, MessageBoxDefaultButton preferred = MessageBoxDefaultButton.Button1)
    {
        bool yesNo = buttons == MessageBoxButtons.YesNo || buttons == MessageBoxButtons.YesNoCancel;
        var answers = yesNo ? (buttons == MessageBoxButtons.YesNoCancel ? new[]
        {
            DialogResult.Yes,
            DialogResult.No,
            DialogResult.Cancel
        }

        : new[]
        {
            DialogResult.Yes,
            DialogResult.No
        }

        ) : (buttons == MessageBoxButtons.OKCancel ? new[]
        {
            DialogResult.OK,
            DialogResult.Cancel
        }

        : new[]
        {
            DialogResult.OK
        }

        );
        using (var f = UI.Window(title, 454, 200))
        {
            UI.Fixed(f);
            f.ShowInTaskbar = false;
            if (owner != null)
                f.StartPosition = owner.Opacity == 0 ? FormStartPosition.CenterScreen : FormStartPosition.CenterParent;
            var region = new Panel
            {
                Bounds = new Rectangle(22, 18, 410, 110),
                AutoScroll = true
            };
            var body = UI.Label(message, 0, 0, 385, 88, 11);
            body.AutoSize = true;
            body.MaximumSize = new Size(385, 0);
            body.UseMnemonic = false;
            region.Controls.Add(body);
            f.Controls.Add(region);
            for (int i = 0; i < answers.Length; i++)
            {
                var answer = answers[i];
                string text = answer == DialogResult.Yes ? "是" : answer == DialogResult.No ? "否" : answer == DialogResult.Cancel ? "取消" : "确定";
                var b = UI.Button(text, 432 - (answers.Length - i) * 88, 143, 80, () => f.DialogResult = answer);
                f.Controls.Add(b);
                int index = preferred == MessageBoxDefaultButton.Button2 ? 1 : 0;
                if (i == index)
                {
                    f.AcceptButton = b;
                    f.ActiveControl = b;
                }
                else
                    b.Tag = "secondary";
                if (answer == DialogResult.Cancel || (buttons == MessageBoxButtons.YesNo && answer == DialogResult.No))
                    f.CancelButton = b;
            }

            return owner == null ? f.ShowDialog() : f.ShowDialog(owner);
        }
    }
}

class MonoVolume : TrackBar
{
    [StructLayout(LayoutKind.Sequential)]
    struct Header
    {
        public IntPtr Window, Id;
        public int Code;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct CustomDraw
    {
        public Header Header;
        public uint Stage;
        public IntPtr DC;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct NativeRect
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    static extern IntPtr GetTrackRect(IntPtr handle, int message, IntPtr unused, out NativeRect rect);

    protected override void WndProc(ref Message message)
    {
        const int ReflectedNotify = 0x204e, CustomDrawNotification = -12;
        if (message.Msg == ReflectedNotify && message.LParam != IntPtr.Zero)
        {
            var header = (Header)Marshal.PtrToStructure(message.LParam, typeof(Header));
            if (header.Code == CustomDrawNotification)
            {
                var draw = (CustomDraw)Marshal.PtrToStructure(message.LParam, typeof(CustomDraw));
                if (draw.Stage == 1) // CDDS_PREPAINT
                {
                    using (var g = Graphics.FromHdc(draw.DC))
                        PaintVolume(g);
                    message.Result = new IntPtr(4); // CDRF_SKIPDEFAULT
                    return;
                }
            }
        }
        base.WndProc(ref message);
    }

    void PaintVolume(Graphics g)
    {
        // TrackBar.Value refreshes WinForms' cached position. During native painting
        // that would consume a pending scroll change before WM_HSCROLL is handled.
        NativeRect thumb, channel;
        GetTrackRect(Handle, 0x419, IntPtr.Zero, out thumb);    // TBM_GETTHUMBRECT
        GetTrackRect(Handle, 0x41a, IntPtr.Zero, out channel);  // TBM_GETCHANNELRECT
        int x = (thumb.Left + thumb.Right) / 2;
        int y = (thumb.Top + thumb.Bottom) / 2;
        int diameter = Math.Max(1, Math.Min(thumb.Right - thumb.Left, thumb.Bottom - thumb.Top));
        int thickness = Math.Max(2, LogicalToDeviceUnits(3));
        using (var background = new SolidBrush(BackColor))
        using (var rail = new SolidBrush(Theme.Line))
        using (var fill = new SolidBrush(Theme.Primary))
        {
            g.FillRectangle(background, ClientRectangle);
            g.FillRectangle(rail, channel.Left, y - thickness / 2, channel.Right - channel.Left, thickness);
            g.FillRectangle(fill, channel.Left, y - thickness / 2, Math.Max(0, x - channel.Left), thickness);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.FillEllipse(fill, x - diameter / 2, y - diameter / 2, diameter, diameter);
        }
        if (Focused && ShowFocusCues)
            ControlPaint.DrawFocusRectangle(g, ClientRectangle, Theme.Text, BackColor);
    }

    protected override void OnValueChanged(EventArgs e)
    {
        base.OnValueChanged(e);
        Invalidate(); // Clear the old fill and thumb, including pixels outside the native thumb's dirty region.
    }
}


class MonoCombo : ComboBox
{
    public MonoCombo()
    {
        FlatStyle = FlatStyle.Flat;
        DrawMode = DrawMode.OwnerDrawFixed;
    }

    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        if (e.Index < 0)
            return;
        bool highlight = DroppedDown && (e.State & DrawItemState.Selected) != 0;
        using (var brush = new SolidBrush(highlight ? Theme.Primary : Theme.Surface))
            e.Graphics.FillRectangle(brush, e.Bounds);
        var r = e.Bounds;
        r.Inflate(-LogicalToDeviceUnits(3), 0);
        TextRenderer.DrawText(e.Graphics, GetItemText(Items[e.Index]), Font, r, highlight ? Theme.OnPrimary : Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        if ((e.State & DrawItemState.Focus) != 0)
            e.DrawFocusRectangle();
    }
}

class MonoCheckedList : CheckedListBox
{
    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= Items.Count)
            return;
        bool selected = (e.State & DrawItemState.Selected) != 0;
        Color paper = selected ? Theme.Primary : Theme.Surface;
        Color ink = selected ? Theme.OnPrimary : Theme.Text;
        using (var background = new SolidBrush(paper))
        using (var edge = new Pen(ink))
        {
            e.Graphics.FillRectangle(background, e.Bounds);
            int size = Math.Min(LogicalToDeviceUnits(13), e.Bounds.Height - 4);
            int x = e.Bounds.X + LogicalToDeviceUnits(5), y = e.Bounds.Top + (e.Bounds.Height - size) / 2;
            e.Graphics.DrawRectangle(edge, x, y, size, size);
            if (GetItemChecked(e.Index))
                e.Graphics.DrawLines(edge, new[] { new Point(x + size / 5, y + size / 2), new Point(x + size * 2 / 5, y + size * 3 / 4), new Point(x + size * 4 / 5, y + size / 4) });
            var text = Rectangle.FromLTRB(x + size + LogicalToDeviceUnits(8), e.Bounds.Top, e.Bounds.Right, e.Bounds.Bottom);
            TextRenderer.DrawText(e.Graphics, GetItemText(Items[e.Index]), Font, text, ink, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            if ((e.State & DrawItemState.Focus) != 0)
                e.DrawFocusRectangle();
        }
    }
}



