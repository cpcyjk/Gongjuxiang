using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

static class Marks
{
    public static GraphicsPath Round(float x, float y, float w, float h, float r)
    {
        var path = new GraphicsPath();
        float d = r * 2;
        path.AddArc(x, y, d, d, 180, 90);
        path.AddArc(x + w - d, y, d, d, 270, 90);
        path.AddArc(x + w - d, y + h - d, d, d, 0, 90);
        path.AddArc(x, y + h - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    static void Box(Graphics g, Brush fill, Pen outline, int x, int y, int w, int h, int radius)
    {
        using (var p = Round(x, y, w, h, radius))
        {
            g.FillPath(fill, p);
            if (outline != null)
                g.DrawPath(outline, p);
        }
    }

    // All paths use a 100 x 80 logical canvas, rendered directly at the destination resolution.
    public static void Draw(Graphics g, string kind, Color ink, Color paper)
    {
        using (var p = new Pen(ink, 2.7f))
        using (var fg = new SolidBrush(ink))
        using (var bg = new SolidBrush(paper))
        {
            p.StartCap = p.EndCap = LineCap.Round;
            p.LineJoin = LineJoin.Round;
            switch (kind)
            {
                case "brand":
                    Box(g, bg, p, 34, 11, 32, 21, 5);
                    Box(g, fg, null, 8, 24, 84, 48, 7);
                    using (var seam = new Pen(paper, 3))
                    {
                        g.DrawLine(seam, 9, 45, 91, 45);
                    }

                    Box(g, bg, null, 43, 40, 14, 12, 2);
                    break;
                case "passwordbook":
                    Box(g, fg, null, 18, 6, 62, 68, 7);
                    Box(g, bg, null, 23, 11, 52, 52, 4);
                    Box(g, bg, null, 26, 66, 48, 3, 1);
                    g.FillEllipse(fg, 30, 26, 22, 22);
                    g.FillEllipse(bg, 36, 32, 10, 10);
                    Box(g, fg, null, 48, 34, 22, 6, 2);
                    Box(g, fg, null, 64, 36, 5, 11, 2);
                    Box(g, fg, null, 55, 36, 5, 9, 2);
                    break;
                case "filesafe":
                    Box(g, fg, null, 13, 6, 74, 65, 7);
                    Box(g, bg, null, 19, 12, 62, 53, 4);
                    g.DrawEllipse(p, 30, 21, 34, 34);
                    g.FillEllipse(fg, 42, 33, 10, 10);
                    g.DrawLine(p, 47, 38, 47, 24);
                    g.DrawLine(p, 47, 38, 35, 45);
                    g.DrawLine(p, 47, 38, 59, 45);
                    Box(g, fg, null, 72, 24, 5, 27, 2);
                    Box(g, fg, null, 21, 66, 12, 9, 2);
                    Box(g, fg, null, 67, 66, 12, 9, 2);
                    break;
                case "vault":
                    Box(g, fg, null, 30, 11, 53, 48, 4);
                    Box(g, bg, p, 17, 19, 59, 48, 4);
                    g.DrawLine(p, 25, 28, 46, 28);
                    g.DrawLine(p, 25, 35, 36, 35);
                    Box(g, fg, null, 24, 46, 45, 13, 3);
                    for (int i = 0; i < 5; i++)
                        g.FillEllipse(bg, 29 + 8 * i, 51, 3, 3);
                    break;
                case "settings":
                    Box(g, fg, null, 19, 15, 67, 53, 5);
                    Box(g, bg, p, 14, 10, 67, 53, 5);
                    for (int i = 0; i < 3; i++)
                    {
                        int y = 23 + 14 * i;
                        g.DrawLine(p, 24, y, 71, y);
                        int x = i == 0 ? 40 : i == 1 ? 60 : 34;
                        g.FillEllipse(bg, x - 4, y - 4, 8, 8);
                        g.DrawEllipse(p, x - 4, y - 4, 8, 8);
                    }

                    break;
                case "performance":
                    Box(g,fg,null,10,11,80,52,7);
                    Box(g,bg,null,16,17,68,39,3);
                    using(var pulse=new Pen(ink,4f))
                    {
                        pulse.LineJoin=LineJoin.Round;
                        g.DrawLines(pulse,new[]{new Point(21,39),new Point(32,39),new Point(39,26),new Point(49,48),new Point(58,34),new Point(64,39),new Point(78,39)});
                    }
                    Box(g,fg,null,44,60,12,10,2);
                    Box(g,fg,null,32,68,36,5,2);
                    break;
                case "audio":
                    Box(g, fg, null, 26, 10, 42, 61, 5);
                    Box(g, bg, p, 21, 6, 42, 61, 5);
                    g.DrawEllipse(p, 37, 16, 10, 10);
                    g.DrawEllipse(p, 29, 35, 26, 26);
                    g.FillEllipse(fg, 37, 43, 10, 10);
                    g.DrawArc(p, 57, 28, 20, 23, -54, 108);
                    g.DrawArc(p, 58, 21, 31, 37, -52, 104);
                    break;
                case "converter":
                    g.DrawLines(p, new[] { new Point(14, 24), new Point(76, 24), new Point(65, 13) });
                    g.DrawLines(p, new[] { new Point(85, 54), new Point(24, 54), new Point(35, 65) });
                    break;
                default:
                    Box(g, bg, p, 22, 10, 56, 58, 5);
                    for (int i = 0; i < 3; i++)
                    {
                        int y = 24 + 14 * i;
                        g.DrawLines(p, new[] { new Point(30, y), new Point(33, y + 3), new Point(38, y - 3) });
                        g.DrawLine(p, 46, y, 68, y);
                    }

                    break;
            }
        }
    }
}

class BrandMark : Control
{
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float s = Math.Min(Width / 100f, Height / 80f);
        g.TranslateTransform((Width - 100 * s) / 2, (Height - 80 * s) / 2);
        g.ScaleTransform(s, s);
        Marks.Draw(g, "brand", Theme.Text, Theme.Canvas);
    }
}

class ToolCard : Button
{
    readonly Package package;
    readonly Font heading = new Font("Microsoft YaHei UI", 14, FontStyle.Bold);
    readonly Font caption = new Font("Microsoft YaHei UI", 9.5f);
    bool over, down;
    public ToolCard(Package p, Action open)
    {
        package = p;
        Text = p.name;
        AccessibleName = p.name;
        AccessibleDescription = p.description;
        SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Cursor = Cursors.Hand;
        Click += (s, e) => UI.Run(open);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            heading.Dispose();
            caption.Dispose();
        }

        base.Dispose(disposing);
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        over = true;
        Invalidate();
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        over = false;
        down = false;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        down = e.Button == MouseButtons.Left;
        Invalidate();
        base.OnMouseDown(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        down = false;
        Invalidate();
        base.OnMouseUp(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        float scale = g.DpiX / 96f;
        Func<float, int> px = n => (int)Math.Round(n * scale);
        g.Clear(Theme.Canvas);
        var outline = over || Focused ? Theme.Text : Theme.Line;
        using (var bg = new SolidBrush(Theme.Surface))
        using (var line = new Pen(outline, Math.Max(1, px(1))))
        {
            g.FillRectangle(bg, 0, 0, Width, Height);
            g.DrawRectangle(line, 0, 0, Width - 1, Height - 1);
        }

        int inset = px(10), artHeight = px(105);
        var art = new Rectangle(inset, inset, Width - 2 * inset, artHeight);
        bool inverse = package.kind == "settings";
        Color paper = inverse ? Theme.Primary : Theme.Inset, ink = inverse ? Theme.OnPrimary : Theme.Text;
        using (var b = new SolidBrush(paper))
            g.FillRectangle(b, art);
        var st = g.Save();
        g.SetClip(art);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var dot = new SolidBrush(Color.FromArgb(inverse ? 55 : 34, ink)))
        {
            for (int x = art.Left + px(8); x < art.Right; x += px(12))
                for (int y = art.Top + px(8); y < art.Bottom; y += px(12))
                    g.FillEllipse(dot, x, y, Math.Max(1, scale), Math.Max(1, scale));
        }

        float k = art.Height / 97f;
        g.TranslateTransform(art.X + (art.Width - 100 * k) / 2, art.Y + (art.Height - 80 * k) / 2 + (down ? px(1) : 0));
        g.ScaleTransform(k, k);
        Marks.Draw(g, package.kind, ink, paper);
        g.Restore(st);
        int pad = px(18), top = art.Bottom + px(12);
        TextRenderer.DrawText(g, package.name, heading, new Rectangle(pad, top, Width - 2 * pad, px(31)), Theme.Text, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        TextRenderer.DrawText(g, package.description ?? "", caption, new Rectangle(pad, top + px(38), Width - 2 * pad, px(50)), Theme.Muted, TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        int y0 = Height - px(46);
        using (var l = new Pen(Theme.Line))
            g.DrawLine(l, pad, y0, Width - pad, y0);
        TextRenderer.DrawText(g, "打开", caption, new Rectangle(pad, y0, px(80), px(44)), Theme.Text, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
        var arrow = g.Save();
        g.TranslateTransform(Width - pad - px(10), y0 + px(22));
        g.ScaleTransform(scale, scale);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var p = new Pen(Theme.Text, 1.6f))
        {
            g.DrawLine(p, -6, 0, 6, 0);
            g.DrawLines(p, new[] { new Point(1, -5), new Point(6, 0), new Point(1, 5) });
        }

        g.Restore(arrow);
        if (Focused && ShowFocusCues)
            ControlPaint.DrawFocusRectangle(g, new Rectangle(3, 3, Width - 6, Height - 6), Theme.Text, Theme.Surface);
    }
}
