using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Runtime.Versioning;

[assembly: TargetFramework(".NETFramework,Version=v4.8")]
static class Theme
{
    public static bool Dark { get; private set; }

    static Color Gray(int value)
    {
        return Color.FromArgb(value, value, value);
    }

    public static Color Canvas
    {
        get
        {
            return Gray(Dark ? 20 : 249);
        }
    }

    public static Color Surface
    {
        get
        {
            return Gray(Dark ? 32 : 255);
        }
    }

    public static Color Text
    {
        get
        {
            return Gray(Dark ? 246 : 23);
        }
    }

    public static Color Muted
    {
        get
        {
            return Gray(Dark ? 182 : 89);
        }
    }

    public static Color Line
    {
        get
        {
            return Gray(Dark ? 70 : 211);
        }
    }

    public static Color Inset
    {
        get
        {
            return Gray(Dark ? 44 : 236);
        }
    }

    public static Color Hover
    {
        get
        {
            return Gray(Dark ? 58 : 226);
        }
    }

    public static Color Primary
    {
        get
        {
            return Gray(Dark ? 241 : 25);
        }
    }

    public static Color OnPrimary
    {
        get
        {
            return Gray(Dark ? 20 : 255);
        }
    }

    static string FilePath
    {
        get
        {
            return Path.Combine(Data.Dir("appearance"), "theme.json");
        }
    }

    public static void Load()
    {
        string path = FilePath;
        try
        {
            Dark = File.Exists(path) && Data.Read<string>(path) == "dark";
        }
        catch (ArgumentException)
        {
            Dark = false;
        }
        catch (InvalidOperationException)
        {
            Dark = false;
        }
    }

    public static void Select(bool dark)
    {
        if (Dark == dark)
            return;
        Data.Save(FilePath, dark ? "dark" : "light");
        Dark = dark;
        foreach (Form window in Application.OpenForms.Cast<Form>().ToArray())
            Apply(window);
    }

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    static extern int SetWindowTheme(IntPtr hwnd, string name, string ids);
    public static void Apply(Form f)
    {
        Style(f);
        if (f.IsHandleCreated)
        {
            int flag = Dark ? 1 : 0;
            if (DwmSetWindowAttribute(f.Handle, 20, ref flag, 4) != 0)
                DwmSetWindowAttribute(f.Handle, 19, ref flag, 4);
        }

        f.Invalidate(true);
    }

    static void Style(Control c)
    {
        string role = c.Tag as string;
        c.ForeColor = role == "muted" ? Muted : Text;
        var button = c as Button;
        if (button != null && !(button is ToolCard))
        {
            bool active = role == "light" ? !Dark : role == "dark" ? Dark : role != "secondary";
            button.UseVisualStyleBackColor = false;
            button.BackColor = active ? Primary : Surface;
            button.ForeColor = active ? OnPrimary : Text;
            button.FlatAppearance.BorderColor = active ? Primary : Line;
            button.FlatAppearance.BorderSize = 1;
            button.FlatAppearance.MouseOverBackColor = active ? (Dark ? Gray(214) : Gray(52)) : Hover;
            button.FlatAppearance.MouseDownBackColor = active ? (Dark ? Gray(199) : Gray(62)) : Inset;
        }
        else if (c is TextBoxBase || c is ListBox || c is ComboBox)
        {
            c.BackColor = Surface;
            if (c.IsHandleCreated)
                SetWindowTheme(c.Handle, Dark ? "DarkMode_Explorer" : "Explorer", null);
            var box = c as TextBoxBase;
            if (box != null)
                box.BorderStyle = BorderStyle.FixedSingle;
            var list = c as ListBox;
            if (list != null)
                list.BorderStyle = BorderStyle.FixedSingle;
        }
        else if (c is MonoCheckBox)
            c.BackColor = c.Parent == null ? Canvas : c.Parent.BackColor;
        else if (c is Label || c is CheckBox)
            c.BackColor = Color.Transparent;
        else
            c.BackColor = role == "surface" ? Surface : Canvas;
        foreach (Control child in c.Controls)
            Style(child);
        var preview = c as ProfilePreview;
        if (preview != null) preview.ApplyColors();
        if (c.ContextMenuStrip != null)
            Menu(c.ContextMenuStrip);
    }

    public static void Menu(ContextMenuStrip menu)
    {
        menu.ShowImageMargin = false;
        menu.BackColor = Surface;
        menu.ForeColor = Text;
        menu.Renderer = new ToolStripProfessionalRenderer(new MenuColors());
        foreach (ToolStripItem item in menu.Items)
        {
            item.BackColor = Surface;
            item.ForeColor = Text;
        }
    }

    class MenuColors : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground
        {
            get
            {
                return Surface;
            }
        }

        public override Color MenuBorder
        {
            get
            {
                return Line;
            }
        }

        public override Color MenuItemSelected
        {
            get
            {
                return Hover;
            }
        }

        public override Color MenuItemBorder
        {
            get
            {
                return Line;
            }
        }

        public override Color MenuItemSelectedGradientBegin
        {
            get
            {
                return Hover;
            }
        }

        public override Color MenuItemSelectedGradientEnd
        {
            get
            {
                return Hover;
            }
        }
    }
}

class ThemedWindow : Form
{
    public ThemedWindow()
    {
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
    }

    protected override void OnLoad(EventArgs e)
    {
        ResumeLayout(true);
        Theme.Apply(this);
        base.OnLoad(e);
    }
}

