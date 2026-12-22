using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32.SafeHandles;

static class SafeFiles
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct StreamInfo
    {
        public long Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 296)]
        public string Name;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr FindFirstStreamW(string path, int level, out StreamInfo info, uint flags);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool FindNextStreamW(IntPtr handle, out StreamInfo info);
    [DllImport("kernel32.dll")]
    static extern bool FindClose(IntPtr handle);
    [StructLayout(LayoutKind.Sequential)]
    struct FileInfoNative
    {
        public uint Attributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME Created, Accessed, Written;
        public uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GetFileInformationByHandle(SafeFileHandle handle, out FileInfoNative info);
    // Keep the Windows download-origin information when a file is restored.
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern SafeFileHandle CreateFileW(string path, uint access, uint share, IntPtr security, uint mode, uint flags, IntPtr template);
    static FileStream OriginStream(string path, bool write)
    {
        var handle = CreateFileW(path + ":Zone.Identifier", write ? 0x40000000u : 0x80000000u, 1, IntPtr.Zero, write ? 1u : 3u, 0, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            handle.Dispose();
            throw new IOException("无法保留文件的下载来源标记：" + path);
        }

        return new FileStream(handle, write ? FileAccess.Write : FileAccess.Read);
    }

    public static void RestoreOrigin(string path, string encoded)
    {
        if (encoded == null)
            return;
        byte[] data = Convert.FromBase64String(encoded);
        using (var output = OriginStream(path, true))
            output.Write(data, 0, data.Length);
    }

    static string CheckStreams(string path, bool directory)
    {
        StreamInfo info;
        string origin = null;
        IntPtr search = FindFirstStreamW(path, 0, out info, 0);
        if (search == new IntPtr(-1))
        {
            if (Marshal.GetLastWin32Error() == 38)
                return null;
            throw new IOException("无法检查文件数据流：" + path);
        }

        try
        {
            do
            {
                if (string.Equals(info.Name, "::$DATA", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (directory || !string.Equals(info.Name, ":Zone.Identifier:$DATA", StringComparison.OrdinalIgnoreCase) || info.Size > 65536)
                    throw new IOException("包含不支持的附加数据流，无法无损加锁：" + path);
                using (var input = OriginStream(path, false))
                using (var reader = new BinaryReader(input))
                {
                    var bytes = reader.ReadBytes(65537);
                    if (bytes.Length != info.Size)
                        throw new IOException("下载来源标记正在改变。");
                    origin = Convert.ToBase64String(bytes);
                }
            }
            while (FindNextStreamW(search, out info));
            if (Marshal.GetLastWin32Error() != 38)
                throw new IOException("检查数据流失败：" + path);
        }
        finally
        {
            FindClose(search);
        }

        return origin;
    }

    static bool Under(string candidate, string parent)
    {
        if (string.IsNullOrEmpty(parent))
            return false;
        parent = parent.TrimEnd('\\');
        return candidate.Equals(parent, StringComparison.OrdinalIgnoreCase) || candidate.StartsWith(parent + "\\", StringComparison.OrdinalIgnoreCase);
    }

    public static void CheckSource(string full)
    {
        SafeStore.LocalPath(full);
        var drive = new DriveInfo(Path.GetPathRoot(full));
        if (drive.DriveFormat != "NTFS" || drive.DriveType == DriveType.Network)
            throw new IOException("请选择本机 NTFS 磁盘上的个人文件或文件夹。");
        var app = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
        if (Path.GetDirectoryName(full) == null || Under(full, Data.Root) || Under(Data.Root, full) || Under(full, app) || Under(app, full) || Under(full, Environment.GetFolderPath(Environment.SpecialFolder.Windows)) || Under(full, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)) || Under(full, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)) || Under(full, Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData)) || Under(full, Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)) || Under(full, Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)) || new[]
        {
            Environment.SpecialFolder.DesktopDirectory,
            Environment.SpecialFolder.MyDocuments,
            Environment.SpecialFolder.UserProfile,
            Environment.SpecialFolder.MyPictures,
            Environment.SpecialFolder.MyMusic,
            Environment.SpecialFolder.MyVideos
        }.Any(d => Under(Environment.GetFolderPath(d), full)))
            throw new IOException("请选择单独的个人文件或子文件夹。系统、程序、用户主目录和工具箱自身不能整体加锁。");
    }

    // Shell selections must identify exactly one ordinary, local filesystem item.
    // Reject invalid paths before asking for a password or initializing a new vault.
    public static string ValidateSelection(string selected)
    {
        if (string.IsNullOrWhiteSpace(selected) || selected.Length < 4 ||
            selected[1] != ':' || selected[2] != '\\' || selected.IndexOf(':', 2) >= 0)
            throw new IOException("请选择本机磁盘上的单个文件或文件夹。");
        string full = Path.GetFullPath(selected).TrimEnd('\\');
        if (full.Length < 4 || !full.Equals(selected.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            throw new IOException("无法确认所选路径，请从文件所在目录重新选择。");
        if (full.EndsWith(SafeStore.Extension, StringComparison.OrdinalIgnoreCase))
            throw new IOException("该项目已经上锁，请双击保险箱图标打开。");
        CheckSource(full);
        if (!File.Exists(full) && !Directory.Exists(full))
            throw new IOException("未找到所选文件或文件夹，请检查它是否已移动。");
        CheckAttributes(full, "", File.GetAttributes(full));
        return full;
    }

    // Windows stores folder customization in desktop.ini. Only allow this
    // specific metadata file as a child of a user-selected folder.
    internal static bool IsFolderConfig(string relative, FileAttributes attributes)
    {
        return !string.IsNullOrEmpty(relative) && (attributes & FileAttributes.Directory) == 0
            && string.Equals(Path.GetFileName(relative), "desktop.ini", StringComparison.OrdinalIgnoreCase);
    }

    static void CheckAttributes(string path, string relative, FileAttributes attributes)
    {
        if ((attributes & FileAttributes.ReparsePoint) != 0)
            throw new IOException("无法上锁链接或云端占位文件：" + path);
        if ((attributes & FileAttributes.Offline) != 0)
            throw new IOException("文件不在本机，请先下载到本机：" + path);
        if ((attributes & FileAttributes.Encrypted) != 0)
            throw new IOException("该项目已使用 Windows EFS 加密：" + path);
        if (path.EndsWith(SafeStore.Extension, StringComparison.OrdinalIgnoreCase))
            throw new IOException("文件夹中已有保险箱入口，不能重复上锁：" + path);
        if ((attributes & FileAttributes.System) != 0 && !IsFolderConfig(relative, attributes))
            throw new IOException("无法上锁受保护的系统项目：" + path);
    }

    public static SafeArchive.Index Inspect(string source)
    {
        string root = ValidateSelection(source);
        var index = new SafeArchive.Index
        {
            Original = root
        };
        Scan(root, "", index.Items);
        return index;
    }

    static void Scan(string root, string relative, List<SafeArchive.Entry> rows)
    {
        string path = SafeArchive.Combine(root, relative);
        var attributes = File.GetAttributes(path);
        CheckAttributes(path, relative, attributes);
        bool directory = (attributes & FileAttributes.Directory) != 0;
        string origin = CheckStreams(path, directory);
        var item = new SafeArchive.Entry
        {
            Relative = relative,
            Origin = origin,
            Directory = directory,
            Attributes = attributes,
            Ticks = File.GetLastWriteTimeUtc(path).Ticks
        };
        rows.Add(item);
        if (directory)
        {
            foreach (var child in Directory.EnumerateFileSystemEntries(path).OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
                Scan(root, Path.Combine(relative, Path.GetFileName(child)), rows);
        }
        else
        {
            using (var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                FileInfoNative native;
                if (!GetFileInformationByHandle(input.SafeFileHandle, out native) || native.Links != 1)
                    throw new IOException("无法独占识别该文件，可能存在其他硬链接：" + path);
                item.Size = input.Length;
            }
        }
    }

    static void EnsureUnchanged(string root, SafeArchive.Index index)
    {
        var rows = new List<SafeArchive.Entry>();
        Scan(root, "", rows);
        if (rows.Count != index.Items.Count)
            throw new IOException("目录内容已改变，请重新选择。");
        for (int i = 0; i < rows.Count; ++i)
        {
            var old = index.Items[i];
            var now = rows[i];
            const FileAttributes preserved = FileAttributes.System | FileAttributes.Hidden | FileAttributes.ReadOnly;
            if (old.Relative != now.Relative || old.Size != now.Size || old.Ticks != now.Ticks || old.Directory != now.Directory ||
                old.Origin != now.Origin || ((old.Attributes ^ now.Attributes) & preserved) != 0)
                throw new IOException("文件已发生变化，已停止加锁。");
        }
    }

    public static string ReadMarker(string path)
    {
        SafeStore.LocalPath(path);
        if (!path.EndsWith(SafeStore.Extension, StringComparison.OrdinalIgnoreCase) || new FileInfo(path).Length != 40)
            throw new IOException("请选择工具箱生成的保险箱入口。");
        var text = File.ReadAllText(path, Encoding.ASCII);
        Guid id;
        if (!text.StartsWith("GXSAFE1:", StringComparison.Ordinal) || !Guid.TryParseExact(text.Substring(8), "N", out id))
            throw new IOException("保险箱入口无效。");
        return id.ToString("N");
    }

    public static string Marker(string source)
    {
        return source + SafeStore.Extension;
    }

    public static void MakeMarker(string source, Guid id)
    {
        string marker = Marker(source);
        SafeStore.LocalPath(marker);
        using (var f = new FileStream(marker, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            byte[] bytes = Encoding.ASCII.GetBytes("GXSAFE1:" + id.ToString("N"));
            f.Write(bytes, 0, bytes.Length);
            f.Flush(true);
        }

        SafeStore.Guard(marker, true);
    }

    static void Move(string source, string target, bool directory)
    {
        if (directory)
            Directory.Move(source, target);
        else
            File.Move(source, target);
    }

    // Restricted to verified staging trees. Never delete a nonempty directory.
    internal static void RemoveStagedItem(string path, bool directory)
    {
        SafeStore.LocalPath(path);
        var attributes = File.GetAttributes(path);
        if (((attributes & FileAttributes.Directory) != 0) != directory)
            throw new IOException("项目类型已改变，已停止清理：" + path);
        bool readOnly = (attributes & FileAttributes.ReadOnly) != 0;
        if (readOnly)
            File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
        try
        {
            if (directory) Directory.Delete(path, false);
            else File.Delete(path);
        }
        catch
        {
            if (readOnly && (directory ? Directory.Exists(path) : File.Exists(path)))
            {
                SafeStore.LocalPath(path);
                File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.ReadOnly);
            }
            throw;
        }
    }

    // Only the path explicitly confirmed in the dialog can enter this operation.
    // Publish and reopen a complete, authenticated copy before retiring any original.
    public static Guid Seal(SafeArchive.Index index, SafeKeys keys)
    {
        string source = index.Original;
        CheckSource(source);
        keys.PrepareStorage();
        EnsureUnchanged(source, index);
        if (File.Exists(Marker(source)) || Directory.Exists(Marker(source)))
            throw new IOException("同名保险箱入口已存在。请先处理名称冲突。");
        string parent = Path.GetDirectoryName(source);
        Guid id = Guid.NewGuid();
        string final = SafeStore.PathFor(id);
        string temp = final + ".tmp";
        string stage = Path.Combine(parent, ".gx-pending-" + id.ToString("N"));
        try
        {
            SafeArchive.Write(temp, id, keys, index, source);
            using (var saved = new SafeArchive(id, keys, temp))
                saved.VerifySource(source);
            SafeStore.Publish(temp, final);
            using (var saved = new SafeArchive(id, keys))
            {
                MakeMarker(source, id);
                Move(source, stage, index.Folder());
                try
                {
                    EnsureUnchanged(stage, index);
                    saved.VerifySource(stage);
                    foreach (var item in index.Items.AsEnumerable().Reverse())
                    {
                        var file = SafeArchive.Combine(stage, item.Relative);
                        SafeStore.LocalPath(file);
                        if (!item.Directory && (new FileInfo(file).Length != item.Size || File.GetLastWriteTimeUtc(file).Ticks != item.Ticks))
                            throw new IOException("有文件在操作期间发生了变化。");
                        RemoveStagedItem(file, item.Directory);
                    }
                }
                catch
                {
                    if ((File.Exists(stage) || Directory.Exists(stage)) && !File.Exists(source) && !Directory.Exists(source))
                        Move(stage, source, index.Folder());
                    throw;
                }
            }

            return id;
        }
        catch (Exception ex)
        {
            if (File.Exists(final))
            {
                string remaining = File.Exists(stage) || Directory.Exists(stage) ? stage : source;
                throw new IOException("加锁未全部完成。加密副本已保留，请在保险箱内核对，并检查原位置的明文：" + remaining + "\r\n" + ex.Message);
            }

            throw;
        }
        finally
        {
            if (File.Exists(temp))
                File.Delete(temp);
        }
    }

    // Always resolve the deletion path from the authenticated index, never from the shortcut.
    public static void Delete(Guid id, SafeKeys keys)
    {
        string marker;
        using (var saved = new SafeArchive(id, keys))
            marker = Marker(saved.Info.Original);
        bool ownsMarker = File.Exists(marker) && ReadMarker(marker) == id.ToString("N");
        SafeStore.RemoveOwned(SafeStore.PathFor(id));
        if (ownsMarker)
        {
            try
            {
                if (File.Exists(marker) && ReadMarker(marker) == id.ToString("N"))
                    SafeStore.RemoveOwned(marker);
            }
            catch (Exception ex)
            {
                throw new IOException("加密内容已删除，但入口清理失败：" + ex.Message);
            }
        }
    }
}
