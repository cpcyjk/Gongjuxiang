using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Windows.Forms;
using Microsoft.Win32;

// The installed program cannot remove its own running image. This short-lived
// finisher is started only after verification, and takes no file path arguments.
static class Finish
{
    const string Key = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Gongjuxiang.Offline";

    static string Hash(string path)
    {
        using (var sha = SHA256.Create())
        using (var file = File.OpenRead(path))
            return BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "");
    }

    static void Local(string path)
    {
        if (path.StartsWith(@"\\") || new DriveInfo(Path.GetPathRoot(path)).DriveType == DriveType.Network)
            throw new IOException("安装路径必须位于本机。");
        for (string p = path; p != null; p = Path.GetDirectoryName(p))
            if ((File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("安装路径已变为链接。");
    }

    // Only remove exact build artifacts. Unknown files and edited files survive.
    internal static bool RemovePackage(string exe, string digest)
    {
        Local(exe);
        if (!string.Equals(Path.GetFileName(exe), "工具箱.exe", StringComparison.OrdinalIgnoreCase) ||
            digest != Hash(exe)) throw new IOException("程序版本已变化，已保留文件。");
        string root = Path.GetDirectoryName(exe);
        bool skipped = false;
        var manifest = Assembly.GetExecutingAssembly().GetManifestResourceStream("installed-files.tsv");
        if (manifest == null) throw new IOException("缺少程序文件清单。");
        using (var reader = new StreamReader(manifest))
        {
            File.Delete(exe);
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                string[] fields = line.Split('\t');
                string file = Path.Combine(root, fields[1]);
                if (!File.Exists(file)) continue;
                try
                {
                    Local(file);
                    if (Hash(file) == fields[0]) File.Delete(file);
                }
                catch (IOException) { skipped = true; }
                catch (UnauthorizedAccessException) { skipped = true; }
            }
        }
        foreach (string sub in new[] { "examples", "packages" })
        {
            string dir = Path.Combine(root, sub);
            try
            {
                if (!Directory.Exists(dir)) continue;
                Local(dir);
                if (Directory.GetFileSystemEntries(dir).Length == 0) Directory.Delete(dir, false);
            }
            catch (IOException) { skipped = true; }
            catch (UnauthorizedAccessException) { skipped = true; }
        }
        // The user may have extracted into an existing directory. Never delete the root.
        return skipped;
    }

    [STAThread] static int Main()
    {
        bool committed = false;
        try
        {
            if (!Console.IsInputRedirected || !Console.IsOutputRedirected) return 2;
            int pid;
            if (!int.TryParse(Console.ReadLine(), out pid)) return 2;
            string exe;
            bool markers;
            string digest = Console.ReadLine();
            using (var owner = Process.GetProcessById(pid))
            {
                // Pin the process before acknowledging it. On .NET Framework, a
                // process opened by PID otherwise loses its exit code on exit.
                if (owner.Handle == IntPtr.Zero) return 2;
                exe = owner.MainModule.FileName;
                Local(exe);
                if (!string.Equals(Path.GetFileName(exe), "工具箱.exe", StringComparison.OrdinalIgnoreCase) || Hash(exe) != digest ||
                    AssemblyName.GetAssemblyName(exe).Name != "工具箱") return 2;
                using (var entry = Registry.CurrentUser.OpenSubKey(Key))
                    if (entry == null || !string.Equals(entry.GetValue("UninstallString") as string, "\"" + exe + "\" --uninstall", StringComparison.OrdinalIgnoreCase))
                        return 2;
                Console.WriteLine("READY");
                Console.Out.Flush();
                string message = Console.ReadLine();
                markers = message == "VERIFIED_WITH_MARKERS";
                if (!markers && message != "VERIFIED") return 2;
                committed = true;
                if (!owner.WaitForExit(60000) || owner.ExitCode != 0)
                    throw new IOException("工具箱未正常退出，安装文件已保留。");
            }
            bool skipped = RemovePackage(exe, digest);
            using (var entry = Registry.CurrentUser.OpenSubKey(Key))
                if (entry != null && string.Equals(entry.GetValue("UninstallString") as string, "\"" + exe + "\" --uninstall", StringComparison.OrdinalIgnoreCase))
                    Registry.CurrentUser.DeleteSubKey(Key, false);
            MessageBox.Show("工具箱已卸载。所有已检测到的保险箱均已还原并校验。\r\n\r\n加密备份、密钥、账户文档、密码库和设置仍保存在：\r\n" +
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Gongjuxiang.Offline") +
                "\r\n\r\n请核对还原文件并妥善保管备份。" +
                (markers ? "\r\n部分原位置无法访问，可能保留旧的 .gx-safe 入口。" : "") +
                (skipped ? "\r\n部分安装附件无法移除，已留在原安装目录。" : ""), "卸载完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return 0;
        }
        catch (Exception ex)
        {
            if (committed)
                MessageBox.Show("文件已还原，但程序清理未完成。加密备份仍保留。\r\n" + ex.Message, "卸载未完成", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return 1;
        }
    }
}
