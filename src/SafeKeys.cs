using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

// Each equal password wraps the same random unlock key. The archive root remains
// separate so existing .box files do not need to be rewritten during an upgrade.
sealed class SafeKeys : IDisposable
{
    public readonly byte[] Root;
    readonly byte[] unlock;
    Ring ring;
    string revision;
    static string At(string name) { return Path.Combine(SafeStore.Folder, name); }
    public static string KeyPath { get { return At("access.key"); } }
    public static string VaultPath { get { return Path.Combine(Data.Dir("private"), "accounts.vault"); } }
    public static string BookPath { get { return Path.Combine(Data.Dir("private"), "passwords.vault"); } }
    static string Pending { get { return VaultPath + ".upgrading"; } }
    static string Previous { get { return At("primary.key"); } }
    static string Other { get { return At("recovery.key"); } }
    public static bool Ready { get { return File.Exists(KeyPath); } }
    public static bool HasOther { get { return File.Exists(Other); } }
    public static bool HasOldSafe { get { return File.Exists(Previous) || HasOther; } }
    public static bool Legacy { get { return !Ready && (File.Exists(VaultPath) || HasOldSafe); } }

    class Slot
    {
        public string Hint { get; set; }
        public string Wrapped { get; set; }
    }

    class Ring
    {
        public int Version { get; set; }
        public List<Slot> Slots { get; set; }
        public string SealedRoot { get; set; }
        public string OldDocument { get; set; }
        public string OldKey { get; set; }
        public string OldOther { get; set; }
    }

    SafeKeys(byte[] root, byte[] shared, Ring state)
    {
        Root = root;
        unlock = shared;
        ring = state;
    }

    public void Dispose()
    {
        if (Root != null) Array.Clear(Root, 0, Root.Length);
        if (unlock != null) Array.Clear(unlock, 0, unlock.Length);
    }

    static byte[] Read(string path, int limit)
    {
        SafeStore.LocalPath(path);
        if (new FileInfo(path).Length > limit)
            throw new InvalidDataException("加密数据超过可读取的大小，请检查备份。");
        return File.ReadAllBytes(path);
    }

    static string Digest(byte[] bytes)
    {
        using (var sha = SHA256.Create())
            return Convert.ToBase64String(sha.ComputeHash(bytes));
    }

    static string Fingerprint(string path)
    {
        return File.Exists(path) ? Digest(Read(path, 32 * 1024 * 1024)) : null;
    }

    static byte[] Subkey(byte[] secret, string purpose)
    {
        using (var mac = new HMACSHA512(secret))
            return mac.ComputeHash(Encoding.UTF8.GetBytes("Gongjuxiang/v2/" + purpose));
    }

    static byte[] Seal(byte[] secret, string purpose, string value)
    {
        var key = Subkey(secret, purpose);
        try { return Vault.Encrypt(value, key, Vault.RandomBytes(16)); }
        finally { Array.Clear(key, 0, key.Length); }
    }

    static string Open(byte[] secret, string purpose, byte[] value)
    {
        var key = Subkey(secret, purpose);
        try { return Vault.Decrypt(value, key); }
        finally { Array.Clear(key, 0, key.Length); }
    }

    // Bind all public metadata (including the hints and order of the slots)
    // to the authenticated archive root without storing the unlock key itself.
    static string Context(Ring r)
    {
        var fields = new List<string> { "2", r.OldDocument, r.OldKey, r.OldOther };
        foreach (var s in r.Slots) { fields.Add(s.Hint); fields.Add(s.Wrapped); }
        return "archive/" + Digest(Encoding.UTF8.GetBytes(Data.Json.Serialize(fields)));
    }

    static Ring ReadRing(byte[] data)
    {
        var r = Data.Json.Deserialize<Ring>(Encoding.UTF8.GetString(data));
        if (r == null || r.Version != 2 || r.Slots == null || r.Slots.Count < 1 || r.Slots.Count > 3 ||
            string.IsNullOrEmpty(r.SealedRoot) || r.Slots.Any(s => s == null || string.IsNullOrWhiteSpace(s.Hint) ||
                s.Hint.Length > 80 || string.IsNullOrEmpty(s.Wrapped) || s.Wrapped.Length > 4096))
            throw new InvalidDataException("解锁密码配置损坏，请恢复完整备份。");
        return r;
    }

    static Slot ReadOther()
    {
        var item = Data.Json.Deserialize<Slot>(Encoding.UTF8.GetString(Read(Other, 16384)));
        if (item == null || string.IsNullOrEmpty(item.Wrapped))
            throw new InvalidDataException("旧保险箱密钥损坏。");
        return item;
    }

    public string[] Hints { get { return ring.Slots.Select(s => s.Hint).ToArray(); } }

    public static string[] PublicHints()
    {
        if (Ready) return ReadRing(Read(KeyPath, 32768)).Slots.Select(s => s.Hint).ToArray();
        var hints = new List<string>();
        if (File.Exists(VaultPath) || File.Exists(Previous)) hints.Add("原密码尚未填写提示，升级时请补充。");
        if (HasOther) hints.Add(ReadOther().Hint);
        return hints.ToArray();
    }

    static void CheckHint(string password, string hint)
    {
        if (string.IsNullOrWhiteSpace(hint) || hint.Length > 80 || hint.Any(char.IsControl))
            throw new ArgumentException("请填写 1 至 80 字的密码提示。");
        if (password.Length > 0 && hint.IndexOf(password, StringComparison.OrdinalIgnoreCase) >= 0)
            throw new ArgumentException("提示会在解锁前显示，请勿写入密码。");
    }

    static Slot Wrap(string password, string hint, byte[] shared, bool existing)
    {
        if (string.IsNullOrEmpty(password) || (!existing && (password.Length < 10 || string.IsNullOrWhiteSpace(password))) || password.Length > 256)
            throw new ArgumentException("新密码需为 10 至 256 个字符，不能全为空格。");
        CheckHint(password, hint);
        byte[] salt = Vault.RandomBytes(16);
        byte[] key = Vault.Derive(password, salt);
        try
        {
            var bytes = Vault.Encrypt("GXACCESS2:" + Convert.ToBase64String(shared), key, salt);
            return new Slot { Hint = hint.Trim(), Wrapped = Convert.ToBase64String(bytes) };
        }
        finally { Array.Clear(key, 0, key.Length); }
    }

    static byte[] TryUnwrap(string password, byte[] data, string prefix)
    {
        if (data.Length < 88 || data.Length > 4096)
            throw new InvalidDataException("密钥数据损坏。");
        var key = Vault.Derive(password, data.Skip(8).Take(16).ToArray());
        try
        {
            string plain;
            try { plain = Vault.Decrypt(data, key); }
            catch (CryptographicException) { return null; }
            if (!plain.StartsWith(prefix, StringComparison.Ordinal))
                throw new InvalidDataException("密钥格式不匹配。");
            var value = Convert.FromBase64String(plain.Substring(prefix.Length));
            if (value.Length != 64) throw new InvalidDataException("密钥长度无效。");
            return value;
        }
        finally { Array.Clear(key, 0, key.Length); }
    }

    static byte[] Match(Ring r, string password, int skip)
    {
        if (string.IsNullOrEmpty(password)) return null;
        for (int i = 0; i < r.Slots.Count; i++)
        {
            if (i == skip) continue;
            var shared = TryUnwrap(password, Convert.FromBase64String(r.Slots[i].Wrapped), "GXACCESS2:");
            if (shared != null) return shared;
        }
        return null;
    }

    static byte[] ExtractRoot(Ring r, byte[] shared)
    {
        var bytes = Convert.FromBase64String(Open(shared, Context(r), Convert.FromBase64String(r.SealedRoot)));
        if (bytes.Length != 64) throw new InvalidDataException("保险箱密钥长度无效。");
        return bytes;
    }

    public static SafeKeys Unlock(string password)
    {
        byte[] data = Read(KeyPath, 32768);
        var r = ReadRing(data);
        var shared = Match(r, password, -1);
        if (shared == null) throw new CryptographicException("密码不正确或密钥损坏，请重试。");
        SafeKeys keys = null;
        try
        {
            keys = new SafeKeys(ExtractRoot(r, shared), shared, r) { revision = Digest(data) };
            keys.FinishUpgrade();
            return keys;
        }
        catch
        {
            if (keys != null) keys.Dispose();
            else Array.Clear(shared, 0, shared.Length);
            throw;
        }
    }

    // Only available before upgrade. A legacy safe-only password cannot open
    // the account document or edit the set of passwords.
    public static SafeKeys OldSafe(string password)
    {
        if (Ready || !HasOldSafe) throw new IOException("请重新打开验证窗口。");
        byte[] root = File.Exists(Previous) ? TryUnwrap(password, Read(Previous, 4096), "GXSAFE1:") : null;
        if (root == null && HasOther)
            root = TryUnwrap(password, Convert.FromBase64String(ReadOther().Wrapped), "GXSAFE1:");
        if (root == null) throw new CryptographicException("原保险箱密码不正确。");
        return new SafeKeys(root, null, null);
    }

    static string OldText(string password)
    {
        var data = Read(VaultPath, 32 * 1024 * 1024);
        var key = Vault.Derive(password, data.Skip(8).Take(16).ToArray());
        try { return Vault.Decrypt(data, key); }
        finally { Array.Clear(key, 0, key.Length); }
    }

    public static SafeKeys Create(string password, string hint, string otherPassword, bool upgrading, bool dropOther)
    {
        if (Ready || upgrading != Legacy || File.Exists(BookPath))
            throw new IOException("解锁配置已变化或密钥缺失，请重新打开工具。若已丢失 access.key，请恢复备份。");
        if (!HasOldSafe && Directory.EnumerateFiles(SafeStore.Folder, "*.box").Any())
            throw new IOException("找不到已有保险箱的密钥，请先恢复备份。");
        if (HasOther && string.IsNullOrEmpty(otherPassword) && !dropOther)
            throw new IOException("请先确认另一组保险箱密码的处理方式。");
        if (string.IsNullOrEmpty(password)) throw new ArgumentException("请输入密码。");
        CheckHint(password, hint);
        string original = Fingerprint(VaultPath);
        string text = original == null ? null : OldText(password);
        var r = new Ring { Version = 2, OldDocument = original, OldKey = Fingerprint(Previous), OldOther = Fingerprint(Other), Slots = new List<Slot>() };
        byte[] root = null, shared = Vault.RandomBytes(64);
        try
        {
            if (r.OldKey != null) root = TryUnwrap(password, Read(Previous, 4096), "GXSAFE1:");
            r.Slots.Add(Wrap(password, hint, shared, upgrading));
            if (!string.IsNullOrEmpty(otherPassword))
            {
                Slot old = ReadOther();
                var check = TryUnwrap(otherPassword, Convert.FromBase64String(old.Wrapped), "GXSAFE1:");
                if (check == null) throw new CryptographicException("另一组保险箱密码不正确，尚未升级。");
                if (root == null) root = check;
                else
                {
                    bool same = root.SequenceEqual(check);
                    Array.Clear(check, 0, check.Length);
                    if (!same) throw new InvalidDataException("旧保险箱的两份密钥不一致，已暂停升级。");
                }
                if (password != otherPassword)
                {
                    CheckHint(otherPassword, hint);
                    CheckHint(password, old.Hint);
                    r.Slots.Add(Wrap(otherPassword, old.Hint, shared, true));
                }
            }
            if (root == null && HasOldSafe)
                throw new CryptographicException("无法验证原保险箱密钥，请核对原密码或恢复备份。");
            if (root == null) root = Vault.RandomBytes(64);
            SafeStore.Initialize();
            var keys = new SafeKeys(root, shared, r);
            if (text != null)
            {
                var pending = Seal(shared, "document", text);
                SafeStore.LocalPath(Pending);
                Data.Write(Pending, pending);
                if (Open(shared, "document", Read(Pending, 32 * 1024 * 1024)) != text || Fingerprint(VaultPath) != original)
                    throw new IOException("原文档在升级期间发生变化，未替换文档。");
            }
            keys.Publish(r, password, 0);
            keys.FinishUpgrade();
            return keys;
        }
        catch
        {
            Array.Clear(shared, 0, shared.Length);
            if (root != null) Array.Clear(root, 0, root.Length);
            throw;
        }
    }

    // The old encrypted document is replaced only after the new ring and
    // encrypted staging file have both been read back. Retry after interruption.
    void FinishUpgrade()
    {
        if (ring.OldDocument == null && ring.OldKey == null && ring.OldOther == null) return;
        if (ring.OldDocument != null && File.Exists(Pending))
        {
            SafeStore.LocalPath(Pending);
            SafeStore.LocalPath(VaultPath);
            if (Fingerprint(VaultPath) != ring.OldDocument)
                throw new IOException("原账户文档已变化，已保留两个版本，请检查升级备份。");
            Open(unlock, "document", Read(Pending, 32 * 1024 * 1024));
            File.Replace(Pending, VaultPath, null);
        }
        if (ring.OldDocument != null)
        {
            if (!File.Exists(VaultPath) || Fingerprint(VaultPath) == ring.OldDocument)
                throw new IOException("账户文档升级尚未完成，请恢复升级前的完整备份。");
            Open(unlock, "document", Read(VaultPath, 32 * 1024 * 1024));
        }
        if (ring.OldKey != null && Fingerprint(Previous) == ring.OldKey) SafeStore.RemoveOwned(Previous);
        if (ring.OldOther != null && Fingerprint(Other) == ring.OldOther) SafeStore.RemoveOwned(Other);
        Publish(new Ring { Version = 2, Slots = ring.Slots }, null, -1);
    }

    void RequireCurrent()
    {
        if (unlock == null || revision == null || Fingerprint(KeyPath) != revision)
            throw new IOException("解锁配置已改变，请关闭窗口并重新验证。");
    }

    void Publish(Ring updated, string testPassword, int testIndex)
    {
        if (revision == null)
        {
            if (Ready) throw new IOException("解锁密码已创建，请重新打开。");
        }
        else RequireCurrent();
        updated.SealedRoot = Convert.ToBase64String(Seal(unlock, Context(updated), Convert.ToBase64String(Root)));
        string temp = KeyPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Data.Save(temp, updated);
            var data = Read(temp, 32768);
            var check = ReadRing(data);
            if (testIndex >= 0)
            {
                var probe = TryUnwrap(testPassword, Convert.FromBase64String(check.Slots[testIndex].Wrapped), "GXACCESS2:");
                if (probe == null) throw new CryptographicException("新密码校验失败。");
                try
                {
                    if (!probe.SequenceEqual(unlock)) throw new CryptographicException("密码校验失败。");
                }
                finally { Array.Clear(probe, 0, probe.Length); }
            }
            var recovered = ExtractRoot(check, unlock);
            try
            {
                if (!Root.SequenceEqual(recovered)) throw new CryptographicException("密钥校验失败。");
            }
            finally { Array.Clear(recovered, 0, recovered.Length); }
            SafeStore.Publish(temp, KeyPath);
            revision = Digest(data);
            ring = check;
            RequireCurrent();
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    public void SetPassword(int index, string password, string hint)
    {
        RequireCurrent();
        var copy = ReadRing(Read(KeyPath, 32768));
        if (index < 0 || index > copy.Slots.Count || index >= 3)
            throw new InvalidOperationException("最多可以设置 3 个解锁密码。");
        var slot = Wrap(password, hint, unlock, false);
        var duplicate = Match(copy, password, index);
        if (duplicate != null)
        {
            Array.Clear(duplicate, 0, duplicate.Length);
            throw new ArgumentException("这个密码已在使用，请换一个不同的密码。");
        }
        for (int i = 0; i < copy.Slots.Count; ++i)
            if (i != index) CheckHint(password, copy.Slots[i].Hint);
        if (index == copy.Slots.Count) copy.Slots.Add(slot);
        else copy.Slots[index] = slot;
        Publish(copy, password, index);
    }

    public void RemovePassword(int index)
    {
        RequireCurrent();
        var copy = ReadRing(Read(KeyPath, 32768));
        if (copy.Slots.Count == 1) throw new InvalidOperationException("至少保留 1 个解锁密码。");
        copy.Slots.RemoveAt(index);
        Publish(copy, null, -1);
    }

    public void PrepareStorage()
    {
        RequireCurrent();
        SafeStore.Initialize();
        SafeStore.Guard(KeyPath, true);
    }

    string LoadText(string path, string purpose, string initial)
    {
        RequireCurrent();
        if (!File.Exists(path)) return initial;
        return Open(unlock, purpose, Read(path, 96 * 1024 * 1024));
    }

    void SaveText(string path, string purpose, string value)
    {
        SafeStore.Exclusive(() =>
        {
            RequireCurrent();
            SafeStore.LocalPath(path);
            var bytes = Seal(unlock, purpose, value);
            if (bytes.Length > 96 * 1024 * 1024 || Open(unlock, purpose, bytes) != value)
                throw new IOException("保存前校验失败，请检查内容和大小。");
            Data.Write(path, bytes);
        });
    }

    public string LoadDocument() { return LoadText(VaultPath, "document", ""); }
    public void SaveDocument(string text) { SaveText(VaultPath, "document", text); }
    public List<PasswordBook.Record> LoadBook()
    {
        return Data.Json.Deserialize<List<PasswordBook.Record>>(LoadText(BookPath, "book", "[]"));
    }
    public void SaveBook(List<PasswordBook.Record> records)
    {
        SaveText(BookPath, "book", Data.Json.Serialize(records));
    }
}
