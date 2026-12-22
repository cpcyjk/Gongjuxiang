using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

static class PasswordBook
{
    public class Record
    {
        public string Name { get; set; }
        public string Login { get; set; }
        public string Secret { get; set; }
        public string Notes { get; set; }
        public override string ToString() { return Name + (string.IsNullOrEmpty(Login) ? "" : "　" + Login); }
        public bool Matches(string value)
        {
            return Name.IndexOf(value, StringComparison.OrdinalIgnoreCase) >= 0 ||
                Login.IndexOf(value, StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }

    static Button Reveal(TextBox field, int x, int y)
    {
        Button button = null;
        button = AccessUI.Light("显示", x, y, 81, () =>
        {
            field.UseSystemPasswordChar = !field.UseSystemPasswordChar;
            button.Text = field.UseSystemPasswordChar ? "显示" : "隐藏";
        });
        return button;
    }

    static Record Edit(Record old, Action<Record> commit)
    {
        string title = old == null ? "新增记录" : "编辑记录";
        using (var f = AccessUI.Dialog(title, 515, 491))
        {
            var name = AccessUI.Field(24, 92, 467, 160);
            var login = AccessUI.Field(24, 163, 467, 512);
            var secret = AccessUI.Field(24, 234, 370, 4096, true);
            var notes = AccessUI.Field(24, 306, 467, 12000);
            notes.Multiline = true;
            notes.ScrollBars = ScrollBars.Vertical;
            notes.Height = 95;
            name.Text = old == null ? "" : old.Name;
            login.Text = old == null ? "" : old.Login;
            secret.Text = old == null ? "" : old.Secret;
            notes.Text = old == null ? "" : old.Notes;
            Record result = null;
            var reveal = Reveal(secret, 410, 229);
            f.Deactivate += (s, e) => { secret.UseSystemPasswordChar = true; reveal.Text = "显示"; };
            var save = UI.Button("保存", 378, 428, 113, () =>
            {
                if (string.IsNullOrWhiteSpace(name.Text) || secret.Text.Length == 0)
                    throw new IOException("请填写网站或软件名称和密码。");
                var updated = new Record { Name = name.Text.Trim(), Login = login.Text, Secret = secret.Text, Notes = notes.Text };
                commit(updated);
                result = updated;
                f.DialogResult = DialogResult.OK;
            });
            f.Controls.AddRange(new Control[] {
                UI.Label(title, 21, 10, 451, 43, 17),
                UI.Label("网站或软件", 22, 59, 450, 29), name,
                UI.Label("账号", 22, 130, 450, 29), login,
                UI.Label("密码", 22, 201, 450, 29), secret, reveal,
                UI.Label("备注", 22, 273, 450, 29), notes,
                AccessUI.Cancel(f, 261, 428, 104), save
            });
            f.AcceptButton = save;
            f.Shown += (s, e) => name.Focus();
            f.ShowDialog();
            return result;
        }
    }

    public static void Show()
    {
        using (var keys = AccessUI.Ask("解锁密码库"))
        {
            if (keys == null) return;
            var records = keys.LoadBook();
            using (var f = AccessUI.Dialog("密码库", 814, 515))
            {
                var search = AccessUI.Field(24, 114, 293, 256);
                var list = new MonoList {
                    Bounds = new Rectangle(24, 157, 293, 271),
                    Heading = item => ((Record)item).Name,
                    Caption = item => string.IsNullOrEmpty(((Record)item).Login) ? "未填写账号" : ((Record)item).Login
                };
                var count = AccessUI.Note("", 24, 450, 291, 39);
                var name = AccessUI.Field(344, 114, 446, 160);
                var account = AccessUI.Field(344, 183, 446, 512);
                var secret = AccessUI.Field(344, 252, 351, 4096, true);
                var notes = AccessUI.Field(344, 321, 446, 12000);
                notes.Multiline = true;
                notes.Height = 107;
                notes.ScrollBars = ScrollBars.Vertical;
                name.ReadOnly = account.ReadOnly = secret.ReadOnly = notes.ReadOnly = true;
                var reveal = Reveal(secret, 709, 247);
                Action<Record> refresh = null;
                Action<Record> edit = old =>
                {
                    var changed = Edit(old, updated =>
                    {
                        var next = new List<Record>(records);
                        if (old == null) next.Add(updated);
                        else next[next.IndexOf(old)] = updated;
                        keys.SaveBook(next);
                        records = next;
                    });
                    if (changed == null) return;
                    search.Clear();
                    refresh(changed);
                };
                Action editCurrent = () =>
                {
                    var selected = list.SelectedItem as Record;
                    if (selected != null) edit(selected);
                };
                var modify = AccessUI.Light("编辑", 344, 451, 94, editCurrent);
                var remove = AccessUI.Light("删除", 450, 451, 94, () =>
                {
                    var selected = list.SelectedItem as Record;
                    if (selected == null || Notice.Show(f, "确认从密码库删除这条记录吗？\r\n" + selected, "删除记录",
                        MessageBoxButtons.OKCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.OK) return;
                    var next = new List<Record>(records);
                    next.Remove(selected);
                    keys.SaveBook(next);
                    records = next;
                    refresh(null);
                });
                Action details = () =>
                {
                    var row = list.SelectedItem as Record;
                    secret.UseSystemPasswordChar = true;
                    reveal.Text = "显示";
                    reveal.Enabled = modify.Enabled = remove.Enabled = row != null;
                    name.Text = row == null ? "" : row.Name;
                    account.Text = row == null ? "" : row.Login;
                    secret.Text = row == null ? "" : row.Secret;
                    notes.Text = row == null ? "" : row.Notes;
                };
                list.SelectedIndexChanged += (s, e) => details();
                list.DoubleClick += (s, e) => UI.Run(editCurrent);
                refresh = selected =>
                {
                    list.BeginUpdate();
                    try
                    {
                        list.Items.Clear();
                        foreach (var r in records.Where(r => r.Matches(search.Text.Trim())).OrderBy(r => r.Name).ThenBy(r => r.Login))
                            list.Items.Add(r);
                        if (selected != null && list.Items.Contains(selected)) list.SelectedItem = selected;
                        else if (list.Items.Count > 0) list.SelectedIndex = 0;
                        count.Text = records.Count == 0 ? "暂无记录，点击「新增记录」开始" :
                            list.Items.Count + " / " + records.Count + " 条记录　·　已加密保存";
                        details();
                    }
                    finally { list.EndUpdate(); }
                };
                search.TextChanged += (s, e) => refresh(null);
                f.Deactivate += (s, e) => { secret.UseSystemPasswordChar = true; reveal.Text = "显示"; };
                var lockNow = UI.Button("锁定密码库", 653, 451, 137, () => f.Close());
                f.Controls.AddRange(new Control[] {
                    UI.Label("密码库", 21, 9, 164, 51, 20),
                    AccessUI.Light("管理解锁密码", 488, 20, 152, () => AccessUI.Manage(keys)),
                    UI.Button("新增记录", 652, 20, 138, () => edit(null)),
                    UI.Label("搜索网站、软件或账号", 22, 80, 292, 29), search, list, count,
                    UI.Label("网站或软件", 342, 80, 440, 29), name,
                    UI.Label("账号", 342, 150, 440, 29), account,
                    UI.Label("密码", 342, 219, 440, 29), secret, reveal,
                    UI.Label("备注", 342, 288, 440, 29), notes,
                    modify, remove, lockNow
                });
                f.CancelButton = lockNow;
                f.Shown += (s, e) => { refresh(null); search.Focus(); };
                f.ShowDialog();
            }
        }
    }
}
