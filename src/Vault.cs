using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Windows.Forms;

class Vault
{
    [DllImport("bcrypt.dll", CharSet = CharSet.Unicode)]
    static extern int BCryptOpenAlgorithmProvider(out IntPtr handle, string algorithm, string provider, int flags);
    [DllImport("bcrypt.dll")]
    static extern int BCryptDeriveKeyPBKDF2(IntPtr alg, byte[] password, int cbPassword, byte[] salt, int cbSalt, ulong iterations, byte[] key, int cbKey, int flags);
    [DllImport("bcrypt.dll")]
    static extern int BCryptCloseAlgorithmProvider(IntPtr h, int flags);
    static byte[] Magic = Encoding.ASCII.GetBytes("TBVAULT1");
    public static byte[] RandomBytes(int n)
    {
        byte[] data = new byte[n];
        using (var rng = RandomNumberGenerator.Create())
            rng.GetBytes(data);
        return data;
    }

    public static byte[] Derive(string password, byte[] salt)
    {
        byte[] pass = Encoding.UTF8.GetBytes(password), key = new byte[64];
        IntPtr h = IntPtr.Zero;
        try
        {
            if (BCryptOpenAlgorithmProvider(out h, "SHA256", null, 8) != 0 || BCryptDeriveKeyPBKDF2(h, pass, pass.Length, salt, salt.Length, 600000, key, key.Length, 0) != 0)
                throw new CryptographicException("系统密钥派生失败。");
            return key;
        }
        finally
        {
            Array.Clear(pass, 0, pass.Length);
            if (h != IntPtr.Zero)
                BCryptCloseAlgorithmProvider(h, 0);
        }
    }

    public static byte[] Encrypt(string text, byte[] key, byte[] salt)
    {
        using (var a = Aes.Create())
        {
            a.Key = key.Take(32).ToArray();
            a.GenerateIV();
            var plain = Encoding.UTF8.GetBytes(text);
            try
            {
                using (var c = a.CreateEncryptor())
                {
                    var body = Magic.Concat(salt).Concat(a.IV).Concat(c.TransformFinalBlock(plain, 0, plain.Length)).ToArray();
                    using (var mac = new HMACSHA256(key.Skip(32).ToArray()))
                        return body.Concat(mac.ComputeHash(body)).ToArray();
                }
            }
            finally
            {
                Array.Clear(plain, 0, plain.Length);
            }
        }
    }

    public static void Verify(byte[] b, byte[] key)
    {
        if (b.Length < 88 || !Magic.SequenceEqual(b.Take(8)))
            throw new InvalidDataException("密码库格式损坏。");
        int end = b.Length - 32;
        using (var mac = new HMACSHA256(key.Skip(32).ToArray()))
        {
            var tag = mac.ComputeHash(b, 0, end);
            int dif = 0;
            for (int i = 0; i < 32; i++)
                dif |= tag[i] ^ b[end + i];
            if (dif != 0)
                throw new CryptographicException("密码不正确，或加密数据已损坏。");
        }

    }

    public static string Decrypt(byte[] b, byte[] key)
    {
        Verify(b, key);
        int end = b.Length - 32;
        using (var a = Aes.Create())
        {
            a.Key = key.Take(32).ToArray();
            a.IV = b.Skip(24).Take(16).ToArray();
            using (var c = a.CreateDecryptor())
            {
                var raw = c.TransformFinalBlock(b, 40, end - 40);
                try
                {
                    return Encoding.UTF8.GetString(raw);
                }
                finally
                {
                    Array.Clear(raw, 0, raw.Length);
                }
            }
        }
    }

    public static void Open()
    {
        using (var keys = AccessUI.Ask("解锁账户文档"))
        {
            if (keys == null)
                return;
            string content = keys.LoadDocument();
            using (var f = UI.Window("账户文档", 684, 490))
            {
                f.MinimumSize = new System.Drawing.Size(510, 365);
                var doc = new TextBox
                {
                    Multiline = true,
                    AcceptsReturn = true,
                    AcceptsTab = true,
                    ScrollBars = ScrollBars.Vertical,
                    MaxLength = 2000000,
                    Bounds = new System.Drawing.Rectangle(20, 67, 644, 350),
                    Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
                    Text = content,
                    Font = new System.Drawing.Font("Microsoft YaHei UI", 11)
                };
                bool dirty = false;
                var title = UI.Label("账户文档", 20, 8, 170, 48, 18);
                var hint = UI.Label("可按网站、用户名和密码分行记录", 190, 12, 370, 42);
                var status = UI.Label("已加密保存", 20, 437, 150, 32);
                status.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
                Action save = () =>
                {
                    keys.SaveDocument(doc.Text);
                    dirty = false;
                    status.Text = "已加密保存";
                };
                doc.TextChanged += (s, e) =>
                {
                    dirty = true;
                    status.Text = "有未保存的修改";
                };
                var saveBtn = UI.Button("保存", 437, 433, 94, save);
                var close = UI.Button("锁定文档", 543, 433, 121, () => f.Close());
                close.Tag="secondary";hint.Tag="muted";status.Tag="muted";
                saveBtn.Anchor = close.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
                f.Controls.AddRange(new Control[] { title, hint, doc, status, saveBtn, close });
                f.KeyPreview = true;
                f.KeyDown += (s, e) =>
                {
                    if (e.Control && e.KeyCode == Keys.S)
                    {
                        e.SuppressKeyPress = true;
                        UI.Run(save);
                    }
                };
                f.FormClosing += (s, e) =>
                {
                    if (!dirty)
                        return;
                    var r = Notice.Show(f, "锁定前保存修改吗？", "账户文档", MessageBoxButtons.YesNoCancel);
                    if (r == DialogResult.Cancel)
                        e.Cancel = true;
                    if (r == DialogResult.Yes)
                    {
                        e.Cancel = true;
                        UI.Run(() =>
                        {
                            save();
                            e.Cancel = false;
                        });
                    }
                };
                f.ShowDialog();
            }
        }
    }
}
