using System;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Threading;

// Only files created by the safe are protected. The user's existing directories keep their ACLs.
static class SafeStore
{
    public const string Extension = ".gx-safe";
    public static string Folder
    {
        get
        {
            return Data.Dir("file-safe");
        }
    }

    public static string PathFor(Guid id)
    {
        return Path.Combine(Folder, id.ToString("N") + ".box");
    }

    public static void LocalPath(string path)
    {
        Data.Local(path);
        for (string p = Path.GetFullPath(path); p != null; p = Path.GetDirectoryName(p))
        {
            if ((File.Exists(p) || Directory.Exists(p)) && (File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("请选择本机实际路径，不能经过链接或云端占位文件。");
        }
    }

    public static void Initialize()
    {
        LocalPath(Folder);
        if (!new DriveInfo(Path.GetPathRoot(Folder)).DriveFormat.Equals("NTFS", StringComparison.OrdinalIgnoreCase))
            throw new IOException("文件保险箱的数据目录需要 NTFS，以便保护加密数据。");
        var acl = Directory.GetAccessControl(Folder);
        var rule = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User, FileSystemRights.DeleteSubdirectoriesAndFiles, AccessControlType.Deny);
        acl.AddAccessRule(rule);
        Directory.SetAccessControl(Folder, acl);
        RequireGuard(Directory.GetAccessControl(Folder), rule);
    }

    static void RequireGuard(FileSystemSecurity security, FileSystemAccessRule expected)
    {
        var rules = security.GetAccessRules(true, false, typeof(SecurityIdentifier));
        if (!rules.Cast<FileSystemAccessRule>().Any(r => r.IdentityReference.Equals(expected.IdentityReference) && r.AccessControlType == AccessControlType.Deny && (r.FileSystemRights & expected.FileSystemRights) == expected.FileSystemRights))
            throw new IOException("磁盘未保留保险箱的防删除权限，已暂停操作。");
    }

    public static void Guard(string file, bool protect)
    {
        LocalPath(file);
        var acl = File.GetAccessControl(file);
        bool marker = file.EndsWith(Extension, StringComparison.OrdinalIgnoreCase);
        var rights = FileSystemRights.Delete | FileSystemRights.WriteData | FileSystemRights.AppendData;
        if (marker)
            rights |= FileSystemRights.WriteAttributes;
        if (marker && protect)
            File.SetAttributes(file, File.GetAttributes(file) | FileAttributes.ReadOnly);
        var rule = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User, rights, AccessControlType.Deny);
        if (protect)
            acl.AddAccessRule(rule);
        else
            acl.RemoveAccessRuleSpecific(rule);
        File.SetAccessControl(file, acl);
        if (protect)
            RequireGuard(File.GetAccessControl(file), rule);
        if (marker && !protect)
            File.SetAttributes(file, File.GetAttributes(file) & ~FileAttributes.ReadOnly);
    }

    public static void RemoveOwned(string file)
    {
        Guard(file, false);
        try
        {
            File.Delete(file);
        }
        catch
        {
            if (File.Exists(file))
                Guard(file, true);
            throw;
        }
    }

    public static void Publish(string temp, string target)
    {
        bool replacing = File.Exists(target);
        if (replacing)
            Guard(target, false);
        try
        {
            if (replacing)
                File.Replace(temp, target, null);
            else
                File.Move(temp, target);
        }
        finally
        {
            if (File.Exists(target))
                Guard(target, true);
        }
    }

    public static void Exclusive(Action operation)
    {
        using (var m = new Mutex(false, @"Local\Gongjuxiang.FileSafe." + WindowsIdentity.GetCurrent().User.Value))
        {
            try
            {
                if (!m.WaitOne(0))
                    throw new IOException("文件保险箱正在操作中，请先关闭已打开的保险箱窗口。");
            }
            catch (AbandonedMutexException)
            {
            }

            try
            {
                operation();
            }
            finally
            {
                m.ReleaseMutex();
            }
        }
    }
}
