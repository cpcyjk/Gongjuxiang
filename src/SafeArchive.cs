using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

// The encrypted index holds names and sizes. Each file has its own IV.
// The first 32 bytes authenticate the index offset, all encrypted files and the index.
sealed class SafeArchive : IDisposable
{
    public class Entry
    {
        public string Relative, Origin;
        public long Size, Offset, Ticks;
        public bool Directory;
        public FileAttributes Attributes;
    }

    public class Index
    {
        public string Original;
        public List<Entry> Items = new List<Entry>();
        public bool Folder()
        {
            return Items[0].Directory;
        }

        public override string ToString()
        {
            return Path.GetFileName(Original);
        }
    }

    public readonly Guid Id;
    public readonly Index Info;
    readonly FileStream stream;
    readonly byte[] fileKey;
    readonly Action checkpoint;
    const int MaxIndex = 32 * 1024 * 1024;
    const int BufferSize = 128 * 1024;
    static byte[] Key(SafeKeys keys, Guid id, string purpose)
    {
        using (var hash = new HMACSHA512(keys.Root))
            return hash.ComputeHash(Encoding.ASCII.GetBytes("GXS1/" + purpose + "/" + id.ToString("N")));
    }

    static byte[] Hash(Stream input, HashAlgorithm algorithm, Action checkpoint)
    {
        if (checkpoint == null) return algorithm.ComputeHash(input);
        var buffer = new byte[BufferSize];
        int n;
        while ((n = input.Read(buffer, 0, buffer.Length)) != 0)
        {
            checkpoint();
            algorithm.TransformBlock(buffer, 0, n, buffer, 0);
        }
        algorithm.TransformFinalBlock(buffer, 0, 0);
        return algorithm.Hash;
    }

    static byte[] Tag(Stream input, byte[] key, Action checkpoint = null)
    {
        input.Position = 32;
        using (var mac = new HMACSHA256(key.Skip(32).ToArray()))
            return Hash(input, mac, checkpoint);
    }

    public static void Write(string temp, Guid id, SafeKeys keys, Index index, string source)
    {
        var contentKey = Key(keys, id, "files");
        var indexKey = Key(keys, id, "directory");
        try
        {
            using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, BufferSize))
            using (var aes = Aes.Create())
            {
                output.Write(new byte[40], 0, 40);
                aes.Key = contentKey.Take(32).ToArray();
                foreach (var item in index.Items.Where(x => !x.Directory))
                {
                    string path = Combine(source, item.Relative);
                    SafeStore.LocalPath(path);
                    using (var sourceFile = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize))
                    {
                        if (sourceFile.Length != item.Size)
                            throw new IOException("文件大小已改变，请重试。");
                        item.Offset = output.Position;
                        aes.GenerateIV();
                        output.Write(aes.IV, 0, 16);
                        using (var cipher = aes.CreateEncryptor())
                        using (var encrypted = new CryptoStream(output, cipher, CryptoStreamMode.Write, true))
                            sourceFile.CopyTo(encrypted, BufferSize);
                    }
                }

                long indexOffset = output.Position;
                var bytes = Vault.Encrypt(Data.Json.Serialize(index), indexKey, Vault.RandomBytes(16));
                if (bytes.Length > MaxIndex)
                    throw new IOException("文件目录信息过大，请分成多个保险箱。");
                output.Write(bytes, 0, bytes.Length);
                output.Position = 32;
                output.Write(BitConverter.GetBytes(indexOffset), 0, 8);
                byte[] tag = Tag(output, contentKey);
                output.Position = 0;
                output.Write(tag, 0, tag.Length);
                output.Flush(true);
            }
        }
        finally
        {
            Array.Clear(contentKey, 0, contentKey.Length);
            Array.Clear(indexKey, 0, indexKey.Length);
        }
    }

    public SafeArchive(Guid id, SafeKeys keys, string path = null, Action checkpoint = null)
    {
        this.checkpoint = checkpoint;
        Id = id;
        path = path ?? SafeStore.PathFor(id);
        SafeStore.LocalPath(path);
        stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize);
        fileKey = Key(keys, id, "files");
        var indexKey = Key(keys, id, "directory");
        try
        {
            using (var reader = new BinaryReader(stream, Encoding.UTF8, true))
            {
                if (stream.Length < 128)
                    throw new InvalidDataException("加密文件不完整。");
                byte[] expected = reader.ReadBytes(32);
                long offset = reader.ReadInt64();
                if (offset < 40 || offset > stream.Length - 88 || stream.Length - offset > MaxIndex)
                    throw new InvalidDataException("保险箱目录损坏。");
                byte[] actual = Tag(stream, fileKey, checkpoint);
                int diff = 0;
                for (int i = 0; i < expected.Length; ++i)
                    diff |= actual[i] ^ expected[i];
                if (diff != 0)
                    throw new CryptographicException("加密内容校验失败，已停止操作。");
                stream.Position = offset;
                var bytes = reader.ReadBytes((int)(stream.Length - offset));
                Info = Data.Json.Deserialize<Index>(Vault.Decrypt(bytes, indexKey));
                if (Info.Items.Count == 0 || Info.Items[0].Relative != "")
                    throw new InvalidDataException("缺少根项目。");
                long next = 40;
                foreach (var item in Info.Items)
                {
                    Combine(Info.Original, item.Relative);
                    if (item.Directory)
                        continue;
                    if (item.Offset != next || item.Size < 0)
                        throw new InvalidDataException("无效的文件索引。");
                    next = checked(next + 16 + CipherSize(item));
                }

                if (next != offset)
                    throw new InvalidDataException("文件长度校验失败。");
            }
        }
        catch
        {
            Dispose();
            throw;
        }
        finally
        {
            Array.Clear(indexKey, 0, indexKey.Length);
        }
    }

    public void Dispose()
    {
        stream.Dispose();
        Array.Clear(fileKey, 0, fileKey.Length);
    }

    public static string Combine(string root, string relative)
    {
        if (relative == "")
            return root;
        if (Path.IsPathRooted(relative) || relative.Split('\\').Any(piece => piece.Length == 0 || piece == "." || piece == ".." || piece.EndsWith(" ") || piece.EndsWith(".") || piece.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0))
            throw new InvalidDataException("目录中包含无效路径。");
        return Path.Combine(root, relative);
    }

    static long CipherSize(Entry item)
    {
        return checked((item.Size / 16 + 1) * 16);
    }

    void Copy(Entry item, Stream destination)
    {
        stream.Position = item.Offset;
        using (var aes = Aes.Create())
        {
            var iv = new byte[16];
            if (stream.Read(iv, 0, 16) != 16)
                throw new EndOfStreamException();
            aes.Key = fileKey.Take(32).ToArray();
            aes.IV = iv;
            using (var transform = aes.CreateDecryptor())
            using (var decrypt = new CryptoStream(destination, transform, CryptoStreamMode.Write, true))
            {
                long remaining = CipherSize(item);
                byte[] buffer = new byte[BufferSize];
                while (remaining > 0)
                {
                    if (checkpoint != null) checkpoint();
                    int count = stream.Read(buffer, 0, (int)Math.Min(remaining, buffer.Length));
                    if (count <= 0)
                        throw new EndOfStreamException();
                    decrypt.Write(buffer, 0, count);
                    remaining -= count;
                }
            }
        }
    }

    public void VerifySource(string root)
    {
        foreach (var item in Info.Items.Where(x => !x.Directory))
        {
            string path = Combine(root, item.Relative);
            SafeStore.LocalPath(path);
            using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize))
            using (var original = SHA256.Create())
            using (var restored = SHA256.Create())
            using (var sink = new CryptoStream(Stream.Null, restored, CryptoStreamMode.Write))
            {
                Copy(item, sink);
                if (!sink.HasFlushedFinalBlock)
                    sink.FlushFinalBlock();
                if (file.Length != item.Size || !Hash(file, original, checkpoint).SequenceEqual(restored.Hash))
                    throw new IOException("解密核对失败，已保留原文件。");
            }
        }
    }

    // Export uses CreateNew and a sibling staging path. Never replace an existing user file.
    public void Export(string destination, Entry single)
    {
        SafeStore.LocalPath(destination);
        if (File.Exists(destination) || Directory.Exists(destination))
            throw new IOException("目标已存在，请换一个名称或位置。");
        bool directory = single == null && Info.Folder();
        string stage = Path.Combine(Path.GetDirectoryName(destination), ".gx-export-" + Guid.NewGuid().ToString("N"));
        var created = new Stack<string>();
        try
        {
            foreach (var item in single == null ? (IEnumerable<Entry>)Info.Items : new[]
            {
                single
            }

            )
            {
                var path = single == null ? Combine(stage, item.Relative) : stage;
                if (checkpoint != null) checkpoint();
                SafeStore.LocalPath(path);
                if (item.Directory)
                {
                    Directory.CreateDirectory(path);
                    created.Push(path);
                }
                else
                {
                    using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, BufferSize))
                    {
                        created.Push(path);
                        Copy(item, output);
                        output.Flush(true);
                        if (output.Length != item.Size)
                            throw new IOException("还原的文件大小不匹配。");
                    }

                    SafeFiles.RestoreOrigin(path, item.Origin);
                    File.SetLastWriteTimeUtc(path, new DateTime(item.Ticks, DateTimeKind.Utc));
                    var mask = FileAttributes.Hidden | FileAttributes.Archive | FileAttributes.ReadOnly;
                    if (directory && SafeFiles.IsFolderConfig(item.Relative, item.Attributes))
                        mask |= FileAttributes.System;
                    File.SetAttributes(path, item.Attributes & mask);
                }
            }

            if (directory)
            {
                // Apply the folder customization marker only once its files are complete.
                foreach (var entry in Info.Items.Where(i => i.Directory && (i.Attributes & FileAttributes.ReadOnly) != 0).Reverse())
                {
                    string folder = Combine(stage, entry.Relative);
                    SafeStore.LocalPath(folder);
                    File.SetAttributes(folder, File.GetAttributes(folder) | FileAttributes.ReadOnly);
                }
                Directory.Move(stage, destination);
            }
            else
                File.Move(stage, destination);
            created.Clear();
        }
        catch
        {
            foreach (string path in created)
            {
                try
                {
                    SafeFiles.RemoveStagedItem(path, Directory.Exists(path));
                }
                catch
                {
                    throw new IOException("导出未完成，请检查残留的明文临时项目：" + stage);
                }
            }

            throw;
        }
    }
}
