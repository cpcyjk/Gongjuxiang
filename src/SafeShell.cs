using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

static class SafeShell
{
    public const string Feature = "filesafe";
    public const string Open = "--safe-open";
    public const string Delete = "--safe-delete";
    public const string Lock = "--safe-lock";
    const string RefreshMenu = "--refresh-safe-menu";
    const string LockVerb = @"shell\Gongjuxiang.Lock";
    const string TypeName = "Gongjuxiang.SafeEntry.1";
    public static string PackagePath
    {
        get
        {
            return Path.Combine(Data.Dir("features"), "filesafe.zip");
        }
    }

    public static bool Installed
    {
        get
        {
            return File.Exists(PackagePath) && Package.Load(PackagePath).kind == Feature;
        }
    }

    [DllImport("shell32.dll")]
    static extern void SHChangeNotify(int change, uint flags, IntPtr first, IntPtr second);
    public static void Register()
    {
        string icon = Path.Combine(Data.Dir("features"), "safe.ico");
        using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("safe.ico"))
        using (var buffer = new MemoryStream())
        {
            stream.CopyTo(buffer);
            if (!File.Exists(icon) || !File.ReadAllBytes(icon).SequenceEqual(buffer.ToArray()))
                Data.Write(icon, buffer.ToArray());
        }

        using (var classes = Registry.CurrentUser.CreateSubKey(@"Software\Classes"))
            WriteRegistration(classes, Application.ExecutablePath, icon);
        SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
    }

    public static void WriteRegistration(RegistryKey classes, string program, string icon)
    {
        using (var extension = classes.CreateSubKey(SafeStore.Extension))
        {
            string prior = extension.GetValue("") as string;
            if (!string.IsNullOrEmpty(prior) && prior != TypeName)
                throw new IOException("文件后缀已由其他应用使用，未修改其关联。");
            using (var type = classes.CreateSubKey(TypeName))
            {
                type.SetValue("", "工具箱保险箱");
                Put(type, "DefaultIcon", "\"" + icon + "\",0");
                Put(type, "shell", "open");
                Put(type, @"shell\open", "打开保险箱");
                Put(type, @"shell\open\command", "\"" + program + "\" " + Open + " \"%1\"");
                Put(type, @"shell\verifiedremove", "验证密码后删除保险箱");
                Put(type, @"shell\verifiedremove\command", "\"" + program + "\" " + Delete + " \"%1\"");
            }

            extension.SetValue("", TypeName);
        }

        // Only the selected filesystem item, never a drive or the folder background.
        WriteLockVerb(classes, "*", program);
        WriteLockVerb(classes, "Directory", program);
    }

    static void WriteLockVerb(RegistryKey classes, string scope, string program)
    {
        using (var verb = classes.CreateSubKey(scope + "\\" + LockVerb))
        {
            foreach (var setting in LockMenuValues(program, scope == "*"))
                verb.SetValue(setting.Key, setting.Value);
            Put(verb, "command", LockCommand(program));
        }
    }

    internal static System.Collections.Generic.Dictionary<string, string> LockMenuValues(string program, bool file)
    {
        var settings = new System.Collections.Generic.Dictionary<string, string> {
            { "", "上锁" }, { "Icon", "\"" + program + "\",0" },
            { "MultiSelectModel", "Single" }, { "NeverDefault", "" }
        };
        if (file)
            settings["AppliesTo"] = "NOT System.FileExtension:=\"" + SafeStore.Extension + "\"";
        return settings;
    }

    internal static string LockCommand(string program)
    {
        return "\"" + program + "\" " + Lock + " \"%1\"";
    }

    static bool Matches(RegistryKey parent, string path, string command)
    {
        using (var key = parent.OpenSubKey(path))
            return key != null && string.Equals(key.GetValue("") as string, command, StringComparison.OrdinalIgnoreCase);
    }

    public static void Unregister(RegistryKey classes, string program)
    {
        foreach (string scope in new[] { "*", "Directory" })
        {
            string path = scope + "\\" + LockVerb;
            if (Matches(classes, path + @"\command", LockCommand(program)))
                classes.DeleteSubKeyTree(path, false);
        }
        if (Matches(classes, TypeName + @"\shell\open\command", "\"" + program + "\" " + Open + " \"%1\"") &&
            Matches(classes, TypeName + @"\shell\verifiedremove\command", "\"" + program + "\" " + Delete + " \"%1\""))
        {
            if (Matches(classes, SafeStore.Extension, TypeName))
                using (var ext = classes.OpenSubKey(SafeStore.Extension, true)) ext.DeleteValue("", false);
            classes.DeleteSubKeyTree(TypeName, false);
        }
        SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
    }

    static void Put(RegistryKey parent, string sub, string value)
    {
        using (var key = parent.CreateSubKey(sub))
            key.SetValue("", value);
    }

    public static bool Handle(string[] args)
    {
        // Allow an in-place upgrade to refresh Explorer while the tray instance runs.
        if (args.Length == 1 && args[0] == RefreshMenu)
        {
            try
            {
                Policy.Check();
                Data.Local(Data.Root);
                if (Installed) Register();
                else Environment.ExitCode = 2;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex.Message);
                Environment.ExitCode = 1;
            }
            return true;
        }
        if (args.Length == 1 && args[0].EndsWith(SafeStore.Extension, StringComparison.OrdinalIgnoreCase))
            args = new[] { Open, args[0] };
        if (args.Length == 0 || (args[0] != Open && args[0] != Delete && args[0] != Lock))
            return false;
        UI.Run(() =>
        {
            using (Uninstall.ShellLease(false))
                Dispatch(args);
        });
        return true;
    }

    static void Dispatch(string[] args)
    {
        if (args.Length != 2)
            throw new IOException("请一次选择一个文件或文件夹。");
        Policy.Check();
        Data.Local(Data.Root);
        Theme.Load();
        if (!Installed)
            throw new IOException("请先在工具箱中部署「文件保险箱.zip」。");
        if (args[0] == Lock)
        {
            SafePanel.LockSelected(args[1]);
            return;
        }
        var id = Guid.ParseExact(SafeFiles.ReadMarker(args[1]), "N");
        if (!File.Exists(SafeStore.PathFor(id)))
            throw new IOException("找不到该入口对应的本机加密数据。");
        SafePanel.Access(id, args[0] == Delete);
    }
}
