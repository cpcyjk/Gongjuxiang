using System;
using System.IO;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

static class AccessUI
{
    public static Form Dialog(string title, int w, int h)
    {
        var f = UI.Window(title, w, h);
        UI.Fixed(f);
        return f;
    }

    public static Label Note(string text, int x, int y, int w, int h)
    {
        var label = UI.Label(text, x, y, w, h, 9.5f);
        label.UseMnemonic = false;
        label.Tag = "muted";
        return label;
    }

    public static TextBox Field(int x, int y, int width, int limit, bool secret = false)
    {
        return new TextBox { Left = x, Top = y, Width = width, MaxLength = limit, UseSystemPasswordChar = secret };
    }

    public static Button Light(string text, int x, int y, int width, Action click)
    {
        var btn = UI.Button(text, x, y, width, click);
        btn.Tag = "secondary";
        return btn;
    }

    public static Button Cancel(Form f, int x, int y, int w)
    {
        var b = Light("取消", x, y, w, () => f.Close());
        f.CancelButton = b;
        return b;
    }

    static Button HintButton(Form owner, int x, int y)
    {
        return Light("提示", x, y, 82, () =>
        {
            var hints = SafeKeys.PublicHints();
            int bottom = 69 + Math.Max(1, hints.Length) * 84;
            using (var f = Dialog("密码提示", 520, bottom + 66))
            {
                f.StartPosition = FormStartPosition.CenterParent;
                f.Controls.Add(UI.Label("密码提示", 22, 10, 315, 44, 17));
                f.Controls.Add(Note("共 " + hints.Length + " 条", 423, 18, 78, 29));
                if (hints.Length == 0) f.Controls.Add(Note("还没有设置解锁密码。", 24, 72, 466, 42));
                for (int i = 0; i < hints.Length; ++i)
                {
                    int top = 63 + i * 84;
                    f.Controls.Add(UI.Label((i + 1).ToString("00"), 23, top, 37, 28, 11));
                    var line = UI.Label(hints[i], 68, top, 428, 78);
                    line.UseMnemonic = false;
                    line.TextAlign = ContentAlignment.TopLeft;
                    f.Controls.Add(line);
                }
                var close = UI.Button("返回", 391, bottom + 4, 104, () => f.Close());
                f.Controls.Add(close);
                f.AcceptButton = f.CancelButton = close;
                f.ShowDialog(owner);
            }
        });
    }

    // No selector: any password is tried against the set of equal slots.
    public static SafeKeys Ask(string purpose, bool allowOldSafe = false)
    {
        if (SafeKeys.Ready) return Verify(purpose, false);
        bool upgrading = SafeKeys.Legacy;
        if (!upgrading) return Setup();
        bool second = SafeKeys.HasOther;
        bool direct = allowOldSafe && SafeKeys.HasOldSafe;
        int bottom = second ? 397 : 289;
        using (var f = Dialog("升级解锁密码", 556, bottom + 67))
        {
            var current = Field(24, 139, 508, 256, true);
            var hint = Field(24, 215, 508, 80);
            var other = Field(24, 301, 508, 256, true);
            f.Controls.AddRange(new Control[] {
                UI.Label("补充密码提示", 21, 9, 378, 46, 18), HintButton(f, 450, 15),
                Note("完成后，任一已启用的密码都能打开账户文档、密码库和全部文件保险箱。", 24, 53, 508, 48),
                UI.Label(File.Exists(SafeKeys.VaultPath) ? "原账户文档密码" : "原保险箱密码", 22, 106, 505, 29), current,
                UI.Label("设置提示（必填，解锁前可见）", 22, 181, 505, 29), hint
            });
            if (second)
            {
                f.Controls.AddRange(new Control[] {
                    UI.Label("另一组保险箱密码（选填）", 22, 268, 505, 29), other,
                    Note("填入后沿用原提示并获得相同权限。留空将停用这组密码。", 24, 334, 508, 46)
                });
            }
            else f.Controls.Add(Note("请勿在提示中写入密码或其他敏感信息。", 24, 246, 508, 30));
            SafeKeys result = null;
            if (direct)
            {
                f.Controls.Add(Light("仅访问旧保险箱", 24, bottom, 163, () =>
                {
                    result = Verify("验证原保险箱密码", true);
                    if (result != null) f.DialogResult = DialogResult.OK;
                }));
            }
            var ok = UI.Button("确认升级", 413, bottom, 119, () =>
            {
                if (string.IsNullOrEmpty(current.Text) || string.IsNullOrWhiteSpace(hint.Text))
                    throw new IOException("请填写原密码和新的提示。");
                bool disable = second && other.Text.Length == 0;
                if (disable && Notice.Show(f, "另一组保险箱密码没有填写。确认停用它，并只保留本次输入的密码吗？",
                    "确认停用", MessageBoxButtons.OKCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.OK) return;
                f.UseWaitCursor = true;
                try
                {
                    SafeStore.Exclusive(() => result = SafeKeys.Create(current.Text, hint.Text, other.Text, true, disable));
                    f.DialogResult = DialogResult.OK;
                }
                finally { f.UseWaitCursor = false; }
            });
            f.Controls.AddRange(new Control[] { Cancel(f, 299, bottom, 102), ok });
            f.Shown += (s, e) => current.Focus();
            f.AcceptButton = ok;
            return f.ShowDialog() == DialogResult.OK ? result : null;
        }
    }

    internal static SafeKeys ForUninstall()
    {
        if (!SafeKeys.Ready && !SafeKeys.HasOldSafe)
            throw new IOException("找不到保险箱密钥，已停止卸载。请先恢复密钥备份。");
        return Verify("卸载前验证保险箱密码", !SafeKeys.Ready);
    }

    static SafeKeys Verify(string purpose, bool oldOnly)
    {
        using (var f = Dialog(purpose, 480, 222))
        {
            var text = Field(24, 95, 432, 256, true);
            SafeKeys result = null;
            var ok = UI.Button("验证", 344, 159, 112, () =>
            {
                string input = text.Text;
                if (input.Length == 0) throw new IOException("请输入密码。");
                text.Clear();
                f.UseWaitCursor = true;
                try
                {
                    SafeStore.Exclusive(() => result = oldOnly ? SafeKeys.OldSafe(input) : SafeKeys.Unlock(input));
                    f.DialogResult = DialogResult.OK;
                }
                finally { f.UseWaitCursor = false; text.Focus(); }
            });
            f.Controls.AddRange(new Control[] {
                UI.Label("输入解锁密码", 21, 10, 421, 44, 18),
                Note(oldOnly ? "验证后仅能访问旧保险箱。" : "输入任意一个有效密码即可。", 23, 50, 432, 32),
                text, HintButton(f, 24, 159), Cancel(f, 228, 159, 104), ok
            });
            f.AcceptButton = ok;
            f.Shown += (s, e) => text.Focus();
            return f.ShowDialog() == DialogResult.OK ? result : null;
        }
    }

    static SafeKeys Setup()
    {
        SafeKeys result = null;
        Edit("设置解锁密码", "", true, (password, hint) =>
            result = SafeKeys.Create(password, hint, null, false, false));
        return result;
    }

    static void Edit(string title, string existingHint, bool initial, Action<string,string> save)
    {
        using (var f = Dialog(title, 510, 404))
        {
            var password = Field(24, 128, 462, 256, true);
            var confirmation = Field(24, 196, 462, 256, true);
            var hint = Field(24, 264, 462, 80);
            hint.Text = existingHint;
            var ok = UI.Button("保存", 376, 341, 110, () =>
            {
                if (password.Text != confirmation.Text) throw new ArgumentException("两次输入的密码不一致。");
                f.UseWaitCursor = true;
                try
                {
                    SafeStore.Exclusive(() => save(password.Text, hint.Text));
                    f.DialogResult = DialogResult.OK;
                }
                finally { f.UseWaitCursor = false; }
            });
            f.Controls.AddRange(new Control[] {
                UI.Label(title, 21, 8, 356, 44, 18),
                Note(initial ? "账户文档、密码库与文件保险箱共用，最多可设置 3 个。" : "所有解锁密码具有相同权限，修改后立即生效。", 24, 49, 462, 43),
                UI.Label("解锁密码（至少 10 个字符）", 22, 96, 460, 29), password,
                UI.Label("再次输入密码", 22, 164, 460, 29), confirmation,
                UI.Label("密码提示（必填）", 22, 232, 460, 29), hint,
                Note("提示在解锁前可见，请勿写入密码或隐私信息。", 24, 295, 462, 30),
                Cancel(f, 263, 341, 101), ok
            });
            if (!initial) f.Controls.Add(HintButton(f, 404, 13));
            f.AcceptButton = ok;
            f.Shown += (s, e) => password.Focus();
            f.ShowDialog();
        }
    }

    public static void Manage()
    {
        using (var keys = Ask("管理解锁密码"))
            if (keys != null) Manage(keys);
    }

    public static void Manage(SafeKeys keys)
    {
        using (var f = Dialog("管理解锁密码", 608, 422))
        {
            var count = Note("", 488, 19, 110, 35);
            var rows = new Label[3];
            var changes = new Button[3];
            var removes = new Button[3];
            Action refresh = null;
            var add = UI.Button("添加密码", 24, 357, 133, () =>
            {
                int index = keys.Hints.Length;
                Edit("添加解锁密码", "", false, (password, hint) => keys.SetPassword(index, password, hint));
                refresh();
            });
            f.Controls.AddRange(new Control[] {
                UI.Label("管理解锁密码", 22, 9, 423, 47, 18), count,
                Note("任意一个密码都可以解锁全部内容。下方仅显示提示。", 24, 54, 558, 35),
                add, Light("完成", 469, 357, 115, () => f.Close())
            });
            for (int i = 0; i < 3; ++i)
            {
                int index = i, y = 93 + i * 83;
                var number = UI.Label((index + 1).ToString("00"), 23, y + 14, 39, 36, 12);
                rows[i] = UI.Label("", 68, y, 329, 76, 9.5f);
                rows[i].UseMnemonic = false;
                changes[i] = Light("修改", 403, y + 17, 86, () =>
                {
                    Edit("修改密码与提示", keys.Hints[index], false, (password, hint) => keys.SetPassword(index, password, hint));
                    refresh();
                });
                removes[i] = Light("移除", 499, y + 17, 85, () =>
                {
                    if (Notice.Show(f, "确认移除这组解锁密码吗？\r\n提示　" + keys.Hints[index] + "\r\n请确保记得至少一个其他密码。",
                        "移除密码", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.OK) return;
                    SafeStore.Exclusive(() => keys.RemovePassword(index));
                    refresh();
                });
                f.Controls.AddRange(new Control[] { number, rows[i], changes[i], removes[i] });
            }
            refresh = () =>
            {
                var hints = keys.Hints;
                count.Text = "已设置  " + hints.Length + " / 3";
                for (int i = 0; i < 3; ++i)
                {
                    rows[i].Text = i < hints.Length ? hints[i] : "尚未设置";
                    rows[i].ForeColor = i < hints.Length ? Theme.Text : Theme.Muted;
                    changes[i].Visible = removes[i].Visible = i < hints.Length;
                    removes[i].Enabled = hints.Length > 1;
                }
                add.Enabled = hints.Length < 3;
            };
            f.Shown += (s, e) => refresh();
            f.ShowDialog();
        }
    }
}
