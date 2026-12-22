using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Drawing;
using System.Windows.Forms;
using System.Web.Script.Serialization;
using System.Threading;

class Data
{
    public static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Gongjuxiang.Offline");
    public static JavaScriptSerializer Json = new JavaScriptSerializer
    {
        MaxJsonLength = 32 * 1024 * 1024
    };
    public static string Dir(string name)
    {
        string p = Path.Combine(Root, name);
        Directory.CreateDirectory(p);
        return p;
    }

    public static void Write(string path, byte[] bytes)
    {
        string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var f = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                f.Write(bytes, 0, bytes.Length);
                f.Flush(true);
            }

            if (File.Exists(path))
                File.Replace(tmp, path, null);
            else
                File.Move(tmp, path);
        }
        finally
        {
            if (File.Exists(tmp))
                File.Delete(tmp);
        }
    }

    public static void Save(string path, object value)
    {
        Write(path, Encoding.UTF8.GetBytes(Json.Serialize(value)));
    }

    public static T Read<T>(string path)
    {
        return Json.Deserialize<T>(File.ReadAllText(path));
    }

    public static void Local(string path)
    {
        var full = Path.GetFullPath(path);
        if (full.StartsWith(@"\\") || new DriveInfo(Path.GetPathRoot(full)).DriveType == DriveType.Network)
            throw new IOException("请选择本机磁盘上的文件。");
    }
}

class Package
{
    public string id { get; set; }
    public string name { get; set; }
    public string description { get; set; }
    public string kind { get; set; }
    public int version { get; set; }
    public string[] items { get; set; }
    public string from { get; set; }
    public string to { get; set; }
    public decimal factor { get; set; }
    public decimal offset { get; set; }

    public static Package Load(string path)
    {
        Data.Local(path);
        if (new FileInfo(path).Length > 131072)
            throw new InvalidDataException("扩展包超过 128 KB。");
        using (var z = ZipFile.OpenRead(path))
        {
            if (z.Entries.Count != 1 || z.Entries[0].FullName != "manifest.json" || z.Entries[0].Length > 32768)
                throw new InvalidDataException("扩展包必须只包含 manifest.json（最多 32 KB）。");
            using (var s = z.Entries[0].Open())
            {
                byte[] b = new byte[32769];
                int n = 0, k;
                while (n < b.Length && (k = s.Read(b, n, b.Length - n)) > 0)
                    n += k;
                if (n >= b.Length)
                    throw new InvalidDataException("清单过大。");
                var p = Data.Json.Deserialize<Package>(new UTF8Encoding(false, true).GetString(b, 0, n).TrimStart('\ufeff'));
                if (p == null || !Regex.IsMatch(p.id ?? "", "\\A[a-z][a-z0-9-]{1,39}\\z") || string.IsNullOrWhiteSpace(p.name) || p.name.Length > 28 || (p.description ?? "").Length > 180 || p.version < 1)
                    throw new InvalidDataException("清单的标识、名称或版本无效。");
                if (new[]
                {
                    "vault",
                    "settings",
                    "audio"
                }.Contains(p.id))
                {
                    if (p.id != p.kind)
                        throw new InvalidDataException("核心功能标识不匹配。");
                }
                else if (p.kind == OptionalTool.Kind || p.id == OptionalTool.Id)
                    OptionalTool.Validate(p);
                else if (p.kind == SafeShell.Feature || p.id == SafeShell.Feature)
                {
                    if (p.kind != SafeShell.Feature || p.id != SafeShell.Feature || p.version != 1 || p.name != "文件保险箱")
                        throw new InvalidDataException("保险箱扩展包与本版本不匹配。");
                }
                else if (p.kind == "converter")
                {
                    if (string.IsNullOrWhiteSpace(p.from) || p.from.Length > 20 || string.IsNullOrWhiteSpace(p.to) || p.to.Length > 20 || p.factor == 0)
                        throw new InvalidDataException("换算扩展需要单位名称及非零换算系数。");
                }
                else if (p.kind != "checklist" || p.items == null || p.items.Length < 1 || p.items.Length > 100 || p.items.Any(x => string.IsNullOrWhiteSpace(x) || x.Length > 160) || p.items.Distinct().Count() != p.items.Length)
                    throw new InvalidDataException("清单扩展需要 1 至 100 个不同的项目。");
                return p;
            }
        }
    }
}

class UI
{
    public static Color Ink { get {return Theme.Text;} }
    public static Form Window(string title, int w, int h)
    {
        var f = new ThemedWindow
        {
            Text = title,
            ClientSize = new Size(w, h),
            Font = new Font("Microsoft YaHei UI", 10),
            BackColor = Theme.Canvas,
            ForeColor = Ink,
            StartPosition = FormStartPosition.CenterScreen,
            AutoScaleMode = AutoScaleMode.Dpi,
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath)
        };
        return f;
    }

    public static Label Label(string t, int x, int y, int w, int h, float size = 10)
    {
        return new Label
        {
            Text = t,
            Bounds = new Rectangle(x, y, w, h),
            Font = new Font("Microsoft YaHei UI", size),
            ForeColor = Ink,
            AutoEllipsis = true,
            TextAlign = ContentAlignment.MiddleLeft
        };
    }

    public static Button Button(string t, int x, int y, int w, Action a)
    {
        var b = new Button
        {
            Text = t,
            Bounds = new Rectangle(x, y, w, 37),
            FlatStyle = FlatStyle.Flat,
            BackColor = Theme.Primary,
            ForeColor = Theme.OnPrimary,
            Cursor = Cursors.Hand
        };
        b.FlatAppearance.BorderSize = 0;
        b.Click += (s, e) => Run(a);
        return b;
    }

    public static void Run(Action a)
    {
        try
        {
            a();
        }
        catch (Exception e)
        {
            if (Application.OpenForms.Count == 0) MessageBox.Show(e.Message, "工具箱", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            else Notice.Show(Form.ActiveForm, e.Message, "工具箱");
        }
    }

    public static void Fixed(Form f)
    {
        f.FormBorderStyle = FormBorderStyle.FixedDialog;
        f.MaximizeBox = false;
    }

    public static string Prompt(string title, string label, bool secret = false, bool confirm = false)
    {
        using (var f = Window(title, 420, confirm ? 242 : 166))
        {
            Fixed(f);
            f.Controls.Add(Label(label, 20, 12, 385, 40));
            var t = new TextBox
            {
                Left = 20,
                Top = 57,
                Width = 378,
                UseSystemPasswordChar = secret,
                MaxLength = 256
            };
            f.Controls.Add(t);
            var t2 = new TextBox
            {
                Left = 20,
                Top = 136,
                Width = 378,
                UseSystemPasswordChar = true,
                MaxLength = 256
            };
            if (confirm)
            {
                f.Controls.Add(Label("再次输入密码", 20, 99, 370, 30));
                f.Controls.Add(t2);
            }

            var ok = Button("确定", 302, confirm ? 187 : 111, 96, () =>
            {
                if (confirm && (t.Text.Length < 10 || t.Text != t2.Text))
                    throw new Exception("密码至少需要 10 个字符，两次输入须一致。");
                f.DialogResult = DialogResult.OK;
            });
            f.Controls.Add(ok);
            f.AcceptButton = ok;
            return f.ShowDialog() == DialogResult.OK ? t.Text : null;
        }
    }
}

class Policy
{
    public const string Prefix = "Gongjuxiang.Offline.";
    public static void Check()
    {
        dynamic p = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2", true));
        try
        {
            foreach (int profile in new[]
            {
                1,
                2,
                4
            }

            )
            {
                if (!p.FirewallEnabled[profile])
                    throw new Exception();
                var excluded = p.ExcludedInterfaces[profile] as Array;
                if (excluded != null && excluded.Length > 0)
                    throw new Exception();
            }

            if ((int)p.LocalPolicyModifyState != 0)
                throw new Exception();
            foreach (int direction in new[]
            {
                1,
                2
            }

            )
            {
                dynamic r = p.Rules.Item(Prefix + direction);
                if (!r.Enabled || r.Action != 0 || r.Direction != direction || (r.Profiles & 7) != 7 || r.Protocol != 256 || r.Interfaces != null || !string.IsNullOrEmpty((string)r.ServiceName) || r.LocalAddresses != "*" || r.RemoteAddresses != "*" || !string.Equals((string)r.InterfaceTypes, "All", StringComparison.OrdinalIgnoreCase) || !string.Equals((string)r.ApplicationName, Application.ExecutablePath, StringComparison.OrdinalIgnoreCase))
                    throw new Exception();
            }
        }
        catch
        {
            throw new Exception("无法确认系统断网规则。请解压整个文件夹，启用 Windows 防火墙，然后运行「配置断网.exe」。");
        }
    }
}

class Entry
{
    const string ShowEvent = @"Local\GongjuxiangOffline_Show_v1";

    [STAThread]
    static void Main(string[] args)
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        if(OptionalTool.Handle(args))return;
        if (SafeShell.Handle(args)) return;
        if (args.Length == 1 && args[0] == Uninstall.RegisterArgument)
        {
            try { Policy.Check(); Uninstall.Register(); }
            catch (Exception e) { Console.Error.WriteLine(e.Message); Environment.ExitCode = 1; }
            return;
        }
        bool uninstall = args.Length == 1 && args[0] == Uninstall.Argument;
        bool atLogin = LoginStartup.Requested(args);
        bool owner;
        using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEvent))
        using (var m = new Mutex(true, "Local\\GongjuxiangOffline_v1", out owner))
        {
            if (!owner)
            {
                if (uninstall)
                {
                    EventWaitHandle request;
                    if (EventWaitHandle.TryOpenExisting(Uninstall.RequestEvent, out request))
                    {
                        using (request) request.Set();
                    }
                    else MessageBox.Show("请先右键通知区域的工具箱图标，选择「退出工具箱」，再重新卸载。未还原或删除任何文件。", "卸载工具箱");
                }
                else if (!atLogin) show.Set();
                return;
            }

            UI.Run(() =>
            {
                Policy.Check();
                Data.Local(Data.Root);
                Theme.Load();
                if (uninstall)
                {
                    if (!Uninstall.Run()) Environment.ExitCode = 1;
                    return;
                }
                UI.Run(Uninstall.Register);
                using (var request = new EventWaitHandle(false, EventResetMode.AutoReset, Uninstall.RequestEvent))
                    Application.Run(new Home(atLogin, show, null, request));
            });
        }
    }
}
