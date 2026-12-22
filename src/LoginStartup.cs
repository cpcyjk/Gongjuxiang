using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// A standard, per-user Windows Startup shortcut. No registration on first run.
sealed class LoginStartup
{
    public const string Argument = "--startup";
    const string Description = "工具箱 · 登录后在通知区域运行";
    readonly string folder;

    public LoginStartup() : this(Environment.GetFolderPath(Environment.SpecialFolder.Startup,
        Environment.SpecialFolderOption.DoNotVerify)) { }

    internal LoginStartup(string folder)
    {
        this.folder = folder;
    }

    public static bool Requested(string[] args)
    {
        return args.Length == 1 && string.Equals(args[0], Argument, StringComparison.OrdinalIgnoreCase);
    }

    string LinkPath()
    {
        if (string.IsNullOrEmpty(folder))
            throw new IOException("无法找到当前账户的 Windows 启动文件夹。");
        string path = Path.Combine(folder, "工具箱.lnk");
        SafeStore.LocalPath(path);
        return path;
    }

    // CreateShortcut also opens an existing .lnk. Only Save commits changes.
    static bool Shortcut(string path, bool create)
    {
        dynamic shell = null, link = null;
        try
        {
            shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true));
            link = shell.CreateShortcut(path);
            if (create)
            {
                link.TargetPath = Application.ExecutablePath;
                link.WorkingDirectory = Application.StartupPath;
                link.Arguments = Argument;
                link.Description = Description;
                link.Save();
            }
            return string.Equals((string)link.TargetPath, Application.ExecutablePath, StringComparison.OrdinalIgnoreCase)
                && (string)link.Arguments == Argument && (string)link.Description == Description;
        }
        finally
        {
            if (link != null) Marshal.FinalReleaseComObject((object)link);
            if (shell != null) Marshal.FinalReleaseComObject((object)shell);
        }
    }

    public bool Enabled()
    {
        string path = LinkPath();
        return File.Exists(path) && Shortcut(path, false);
    }

    public void Set(bool enabled)
    {
        string path = LinkPath();
        if (File.Exists(path))
        {
            if (!Shortcut(path, false))
                throw new IOException("Windows 启动文件夹中已有其他同名快捷方式，已保留原文件。请先检查它。\r\n" + path);
            if (!enabled) File.Delete(path);
        }
        else if (enabled)
        {
            Directory.CreateDirectory(folder);
            Shortcut(path, true);
        }
        if (Enabled() != enabled)
            throw new IOException("无法确认开机自启动状态，请检查启动文件夹的写入权限。");
    }
}
