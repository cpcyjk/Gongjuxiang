using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

static class Uninstall
{
    public const string Argument = "--uninstall";
    public const string RegisterArgument = "--register-uninstall";
    public const string RequestEvent = @"Local\Gongjuxiang.Offline.Uninstall";
    public const string RegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Gongjuxiang.Offline";
    public static void Register()
    {
        using (var key = Registry.CurrentUser.CreateSubKey(RegistryPath))
            RegisterAt(key, Application.ExecutablePath);
    }

    internal static void RegisterAt(RegistryKey key, string exe)
    {
        key.SetValue("DisplayName", "工具箱");
        key.SetValue("DisplayIcon", "\"" + exe + "\",0");
        key.SetValue("DisplayVersion", "1.1.1");
        key.SetValue("InstallLocation", Path.GetDirectoryName(exe));
        key.SetValue("UninstallString", "\"" + exe + "\" " + Argument);
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
    }

    public static FileStream ShellLease(bool exclusive)
    {
        string path = Path.Combine(Data.Dir("features"), "session.lock");
        SafeStore.LocalPath(path);
        try
        {
            return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite,
                exclusive ? FileShare.None : FileShare.ReadWrite);
        }
        catch (IOException)
        {
            throw new IOException("有其他工具箱操作正在进行。请先关闭独立打开的保险箱和上锁窗口，再重试。");
        }
    }

    public static bool Run()
    {
        bool finished = false;
        using (ShellLease(true))
            SafeStore.Exclusive(() => finished = UninstallUI.Run(Commit));
        return finished;
    }

    // ReflectionOnlyLoad cannot load a second copy of the same image on retry.
    // Bind the first verified digest to this running instance, then re-hash on every attempt.
    static string verifiedDigest;
    static string CurrentDigest()
    {
        string path = Application.ExecutablePath;
        SafeStore.LocalPath(path);
        byte[] bytes = File.ReadAllBytes(path);
        string digest;
        using (var hash = SHA256.Create())
            digest = BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-", "");
        if (!string.Equals(Path.GetFileName(path), "工具箱.exe", StringComparison.OrdinalIgnoreCase) ||
            (verifiedDigest == null
              ? Assembly.ReflectionOnlyLoad(bytes).ManifestModule.ModuleVersionId != Assembly.GetExecutingAssembly().ManifestModule.ModuleVersionId
              : verifiedDigest != digest))
            throw new IOException("运行中的程序与安装版本不一致，请退出后重新启动工具箱。");
        return verifiedDigest = digest;
    }

    static Process PrepareFinisher()
    {
        string digest = CurrentDigest();
        string path = Path.Combine(Path.GetTempPath(), "工具箱卸载-" + Guid.NewGuid().ToString("N") + ".exe");
        SafeStore.LocalPath(path);
        using (var source = Assembly.GetExecutingAssembly().GetManifestResourceStream("finish.exe"))
        using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            source.CopyTo(file);
        var child = Process.Start(new ProcessStartInfo(path) {
            UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true,
            WorkingDirectory = Path.GetDirectoryName(path)
        });
        try
        {
            using (var current = Process.GetCurrentProcess()) child.StandardInput.WriteLine(current.Id);
            child.StandardInput.WriteLine(digest);
            child.StandardInput.Flush();
            var ready = child.StandardOutput.ReadLineAsync();
            if (!ready.Wait(15000) || ready.Result != "READY")
                throw new IOException("无法启动卸载组件，请重新打开工具箱后再试。");
            return child;
        }
        catch
        {
            child.StandardInput.Close();
            child.Dispose();
            throw;
        }
    }

    internal static int RemoveMarkers(RestoreBatch batch)
    {
        batch.RequireComplete();
        int skipped = 0;
        foreach (var item in batch.Items)
        {
            // An alternate restore destination may be used when the original drive is offline.
            try
            {
                string marker = SafeFiles.Marker(item.Source.Info.Original);
                SafeStore.LocalPath(marker);
                if (!Directory.Exists(Path.GetDirectoryName(marker))) { skipped++; continue; }
                if (!File.Exists(marker) || new FileInfo(marker).Length != 40) continue;
                if (SafeFiles.ReadMarker(marker) == item.Source.Id.ToString("N")) SafeStore.RemoveOwned(marker);
            }
            catch (IOException) { skipped++; }
            catch (UnauthorizedAccessException) { skipped++; }
        }
        return skipped;
    }

    static void Commit(RestoreBatch batch)
    {
        batch.RequireComplete();
        Policy.Check();
        Register();
        using (var finisher = PrepareFinisher())
        using (var control = finisher.StandardInput)
        {
            var startup = new LoginStartup();
            int skipped = RemoveMarkers(batch);
            if (startup.Enabled()) startup.Set(false);
            using (var classes = Registry.CurrentUser.OpenSubKey(@"Software\Classes", true))
                if (classes != null) SafeShell.Unregister(classes, Application.ExecutablePath);
            control.WriteLine(skipped == 0 ? "VERIFIED" : "VERIFIED_WITH_MARKERS");
            control.Flush();
        }
    }
}
