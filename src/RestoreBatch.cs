using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;

// Holds the authenticated source streams open from preflight to final verification.
// No original .box or key is removed, even after successful uninstall.
sealed class RestoreBatch : IDisposable
{
    internal sealed class Item
    {
        internal SafeArchive Source;
        internal string Destination;
        internal bool Published;
        internal long Bytes;
    }

    readonly Guid[] ids;
    public readonly List<Item> Items = new List<Item>();
    public int Count { get { return ids.Length; } }
    public long Bytes { get { return Items.Sum(x => x.Bytes); } }
    public long Files { get { return Items.Sum(x => x.Source.Info.Items.LongCount(e => !e.Directory)); } }
    public Action Checkpoint;
    public bool Verified { get; private set; }

    public RestoreBatch() { ids = Inventory(); }

    static Guid[] Inventory()
    {
        string root = SafeStore.Folder;
        SafeStore.LocalPath(root);
        var ids = new List<Guid>();
        foreach (string path in Directory.EnumerateFileSystemEntries(root))
        {
            string name = Path.GetFileName(path);
            if (name.EndsWith(".box.tmp", StringComparison.OrdinalIgnoreCase))
                throw new IOException("发现尚未完成的保险箱文件，请先核对数据。已停止卸载。");
            if (!name.EndsWith(".box", StringComparison.OrdinalIgnoreCase)) continue;
            SafeStore.LocalPath(path);
            Guid id;
            if (Directory.Exists(path) || !Guid.TryParseExact(Path.GetFileNameWithoutExtension(name), "N", out id))
                throw new IOException("发现无法识别的保险箱，已停止卸载。请检查 " + name);
            ids.Add(id);
        }
        return ids.OrderBy(x => x).ToArray();
    }

    void Check() { if (Checkpoint != null) Checkpoint(); }
    void Stable()
    {
        if (!Inventory().SequenceEqual(ids))
            throw new IOException("保险箱清单已变化。请关闭其他工具箱窗口后重试。");
    }

    public void Inspect(SafeKeys keys, Action<string> status)
    {
        Stable();
        for (int i = 0; i < Count; i++)
        {
            Check();
            status("检查保险箱完整性　" + (i + 1) + " / " + Count);
            var box = new SafeArchive(ids[i], keys, null, Check);
            var item = new Item { Source = box };
            Items.Add(item);
            var info = box.Info;
            if (string.IsNullOrEmpty(info.Original) || info.Items.Any(x => x.Size < 0) ||
                !Path.IsPathRooted(info.Original) || string.IsNullOrEmpty(Path.GetFileName(info.Original)))
                throw new InvalidDataException("保险箱原始路径或索引无效。");
            item.Bytes = info.Items.Sum(x => x.Size);
        }
    }

    static bool Occupied(string path)
    {
        try { File.GetAttributes(path); return true; }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
    }

    // No output is created here. The complete plan is shown before any plaintext is written.
    public void Plan(string alternate)
    {
        if (Items.Count != Count) throw new IOException("尚未检查完全部保险箱。");
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in Items)
        {
            var info = item.Source.Info;
            string parent = alternate ?? Path.GetDirectoryName(info.Original);
            if (string.IsNullOrEmpty(parent)) throw new IOException("请另选还原目录。");
            SafeStore.LocalPath(parent);
            if (!Directory.Exists(parent)) throw new IOException("原目录不存在或磁盘不可用，请另选还原目录。\r\n" + parent);
            string name = Path.GetFileName(info.Original);
            string extension = info.Folder() ? "" : Path.GetExtension(name);
            string stem = name.Substring(0, name.Length - extension.Length);
            string path = Path.Combine(parent, name);
            SafeFiles.CheckSource(path);
            int n = 0;
            while (used.Contains(path) || Occupied(path))
            {
                if (++n > 9999) throw new IOException("同名项目过多，请另选还原目录。");
                path = Path.Combine(parent, stem + "（工具箱还原 " + n + "）" + extension);
            }
            SafeFiles.CheckSource(path);
            used.Add(path);
            item.Destination = path;
        }
        CheckSpaceAndPaths();
    }

    void CheckSpaceAndPaths()
    {
        var required = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in Items)
        {
            string path = item.Destination;
            if (string.IsNullOrEmpty(path)) throw new IOException("缺少还原路径。");
            SafeFiles.CheckSource(path);
            if (!Directory.Exists(Path.GetDirectoryName(path)) || Occupied(path))
                throw new IOException("还原位置已经变化，未覆盖任何同名项目。\r\n" + path);
            string drive = Path.GetPathRoot(path);
            long total;
            required.TryGetValue(drive, out total);
            required[drive] = checked(total + item.Bytes + item.Source.Info.Items.Count * 4096L);
        }
        foreach (var pair in required)
            if (new DriveInfo(pair.Key).AvailableFreeSpace < pair.Value)
                throw new IOException(pair.Key + " 可用空间不足，预计需要 " + Size(pair.Value) + "。请另选还原目录。");
    }

    public static string Size(long n)
    {
        if (n < 1024) return n + " 字节";
        string[] units = { "KiB", "MiB", "GiB", "TiB" };
        double value = n / 1024.0;
        int i = 0;
        while (value >= 1024 && i < units.Length - 1) { i++; value /= 1024; }
        return value.ToString("0.##") + " " + units[i];
    }

    public void Restore(Action<string> status)
    {
        Verified = false;
        if (Items.Count != Count) throw new IOException("尚未检查完全部保险箱。");
        Stable();
        CheckSpaceAndPaths();
        for (int i = 0; i < Count; i++)
        {
            Check();
            Item item = Items[i];
            status("正在还原　" + (i + 1) + " / " + Count + "　" + Size(item.Bytes));
            item.Source.Export(item.Destination, null);
            item.Published = true;
        }
        for (int i = 0; i < Count; i++)
        {
            Check();
            var item = Items[i];
            status("逐个核对还原文件　" + (i + 1) + " / " + Count);
            var scan = SafeFiles.Inspect(item.Destination);
            var info = item.Source.Info;
            if (scan.Items.Count != info.Items.Count) throw new IOException("还原项目数量与保险箱不一致。");
            for (int j = 0; j < info.Items.Count; j++)
            {
                var a = info.Items[j]; var b = scan.Items[j];
                if (a.Relative != b.Relative || a.Directory != b.Directory || a.Size != b.Size || a.Origin != b.Origin)
                    throw new IOException("还原内容不完整，请检查 " + item.Destination);
            }
            item.Source.VerifySource(item.Destination);
        }
        Check();
        Stable();
        Verified = true;
    }

    public void RequireComplete()
    {
        if (!Verified || Items.Count != Count || Items.Any(x => !x.Published))
            throw new InvalidOperationException("只有全部还原并校验成功后才能卸载。");
        Stable();
        foreach (var item in Items)
        {
            foreach (var entry in item.Source.Info.Items)
            {
                var path = SafeArchive.Combine(item.Destination, entry.Relative);
                SafeStore.LocalPath(path);
                if (entry.Directory ? !Directory.Exists(path) :
                    (!File.Exists(path) || new FileInfo(path).Length != entry.Size ||
                     File.GetLastWriteTimeUtc(path).Ticks != entry.Ticks))
                    throw new IOException("还原结果在校验时发生了变化，已停止卸载。\r\n" + path);
            }
        }
    }

    public void Dispose()
    {
        foreach (var item in Items) item.Source.Dispose();
    }
}
