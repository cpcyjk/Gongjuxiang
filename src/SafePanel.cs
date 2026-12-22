using System;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

static class SafePanel
{
    static Form Window(string title, int w, int h)
    {
        var form = UI.Window(title, w, h);
        UI.Fixed(form);
        var icon = Path.Combine(Data.Dir("features"), "safe.ico");
        if (File.Exists(icon))
            form.Icon = new Icon(icon, 32, 32);
        return form;
    }

    static Label Caption(string text, int x, int y, int width, int height)
    {
        var label = UI.Label(text, x, y, width, height, 9.5f);
        label.Tag = "muted";
        label.UseMnemonic = false;
        return label;
    }

    static Button Secondary(string text, int x, int y, int w, Action click)
    {
        var button = UI.Button(text, x, y, w, click);
        button.Tag = "secondary";
        return button;
    }

    static void Work(string text, Action action)
    {
        using (var f = Window("文件保险箱", 440, 125))
        using (var worker = new BackgroundWorker())
        {
            f.ControlBox = false;
            bool finished = false;
            f.FormClosing += (s, e) =>
            {
                if (!finished && e.CloseReason == CloseReason.UserClosing)
                    e.Cancel = true;
            };
            f.Controls.Add(UI.Label(text, 22, 14, 394, 46));
            f.Controls.Add(new ProgressBar { Left = 24, Top = 75, Width = 392, Height = 8, Style = ProgressBarStyle.Marquee });
            Exception error = null;
            worker.DoWork += (s, e) => action();
            worker.RunWorkerCompleted += (s, e) =>
            {
                error = e.Error;
                finished = true;
                f.Close();
            };
            f.Shown += (s, e) => worker.RunWorkerAsync();
            f.ShowDialog();
            if (error != null)
                throw new IOException(error.Message, error);
        }
    }

    static string Folder(string purpose)
    {
        using (var dialog = new FolderBrowserDialog
        {
            Description = purpose,
            ShowNewFolderButton = true
        }

        )
            return dialog.ShowDialog() == DialogResult.OK ? dialog.SelectedPath : null;
    }

    static void Add(bool directory)
    {
        string source;
        if (directory)
            source = Folder("选择要加锁的个人文件夹");
        else
            using (var d = new OpenFileDialog
            {
                Title = "选择要加锁的文件",
                RestoreDirectory = true,
                DereferenceLinks = false
            }

            )
                source = d.ShowDialog() == DialogResult.OK ? d.FileName : null;
        if (source != null)
            LockSelected(source);
    }

    public static void LockSelected(string selected)
    {
        string source = SafeFiles.ValidateSelection(selected);
        using (var keys = AccessUI.Ask("验证后加锁"))
        {
            if (keys == null)
                return;
            SafeArchive.Index index = null;
            Work("正在检查所选项目…", () => index = SafeFiles.Inspect(source));
            long size = index.Items.Sum(i => i.Size);
            string message = "加密校验后将移除所选原件，原位置改为保险箱入口。确认移入本机保险箱吗？\r\n" + index.Items.Count(i => !i.Directory) + " 个文件，共 " + size.ToString("N0") + " 字节。\r\n" + index.Original;
            if (Notice.Show(null, message, "确认移入保险箱", MessageBoxButtons.OKCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.OK)
                return;
            Work("正在加密并逐个核对文件，请保持文件关闭…", () => SafeStore.Exclusive(() => SafeFiles.Seal(index, keys)));
            Notice.Show(null, "加锁完成。双击原位置的保险箱图标即可验证密码。", "文件保险箱");
        }
    }

    sealed class Row
    {
        public Guid Id;
        public string Path;
        public override string ToString()
        {
            return Path;
        }
    }

    public static void Show()
    {
        using (var f = Window("文件保险箱", 740, 470))
        {
            var title = UI.Label("文件保险箱", 22, 12, 309, 49, 19);
            var manage = Secondary("管理解锁密码", 564, 20, 152, AccessUI.Manage);
            var info = Caption("加锁会将原件移入本机保险箱。双击原位置的保险箱图标，输入密码查看内容。", 24, 66, 692, 37);
            var rows = new ListBox
            {
                Left = 24,
                Top = 183,
                Width = 692,
                Height = 187,
                IntegralHeight = false,
                HorizontalScrollbar = true
            };
            var status = Caption("验证密码后可查看已加锁项目。", 24, 144, 689, 32);
            Action hide = () =>
            {
                rows.Items.Clear();
                status.Text = "验证密码后可查看已加锁项目。";
            };
            var load = Secondary("查看已加锁项目", 327, 107, 181, () =>
            {
                using (var keys = AccessUI.Ask("查看保险箱列表", true))
                {
                    if (keys == null)
                        return;
                    hide();
                    var list = new System.Collections.Generic.List<Row>();
                    Work("正在校验保险箱目录…", () =>
                    {
                        foreach (string file in Directory.GetFiles(SafeStore.Folder, "*.box"))
                        {
                            Guid id;
                            if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(file), "N", out id))
                                continue;
                            try
                            {
                                using (var archive = new SafeArchive(id, keys))
                                    list.Add(new Row { Id = id, Path = archive.Info.Original });
                            }
                            catch (Exception)
                            {
                                list.Add(new Row { Id = id, Path = "无法读取　" + Path.GetFileName(file) });
                            }
                        }
                    });
                    rows.Items.AddRange(list.OrderBy(x => x.Path).Cast<object>().ToArray());
                    status.Text = "已加锁 " + rows.Items.Count + " 项。选择项目后可以打开、恢复入口或删除。";
                    if (rows.Items.Count > 0)
                        rows.SelectedIndex = 0;
                }
            });
            Func<Guid> current = () =>
            {
                if (rows.SelectedItem == null)
                    throw new IOException("请先验证并选择一个已加锁项目。");
                return ((Row)rows.SelectedItem).Id;
            };
            Action open = () => Access(current(), false);
            rows.DoubleClick += (s, e) =>
            {
                if (rows.SelectedItem != null)
                    UI.Run(open);
            };
            var repair = Secondary("恢复入口图标", 24, 405, 142, () =>
            {
                Guid id = current();
                using (var keys = AccessUI.Ask("恢复保险箱入口", true))
                {
                    if (keys == null)
                        return;
                    SafeStore.Exclusive(() =>
                    {
                        using (var archive = new SafeArchive(id, keys))
                            SafeFiles.MakeMarker(archive.Info.Original, id);
                    });
                    Notice.Show(f, "已恢复原位置的入口图标。", "文件保险箱");
                }
            });
            f.Controls.AddRange(new Control[] { title, manage, info, UI.Button("加锁文件", 24, 107, 134, () =>
            {
                Add(false);
                hide();
            }), UI.Button("加锁文件夹", 170, 107, 145, () =>
            {
                Add(true);
                hide();
            }), load, status, rows, repair, Secondary("隐藏列表", 179, 405, 112, hide), Secondary("删除保险箱", 437, 405, 135, () =>
            {
                Access(current(), true);
                hide();
            }), UI.Button("打开", 584, 405, 132, open) });
            f.ShowDialog();
        }
    }

    public static void Access(Guid id, bool remove)
    {
        using (var keys = AccessUI.Ask(remove ? "验证后删除保险箱" : "打开保险箱", true))
        {
            if (keys == null)
                return;
            SafeArchive saved = null;
            try
            {
                Work("正在验证文件完整性…", () => saved = new SafeArchive(id, keys));
                if (!remove)
                {
                    Browse(saved);
                    return;
                }

                string original = saved.Info.Original;
                saved.Dispose();
                saved = null;
                if (Notice.Show(null, "永久删除下列保险箱的加密内容和入口？\r\n" + original + "\r\n此操作无法撤销。", "确认永久删除", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.OK)
                    return;
                Work("正在删除已验证的保险箱…", () => SafeStore.Exclusive(() => SafeFiles.Delete(id, keys)));
                Notice.Show(null, "已删除保险箱。", "文件保险箱");
            }
            finally
            {
                if (saved != null)
                    saved.Dispose();
            }
        }
    }

    static void Browse(SafeArchive saved)
    {
        var index = saved.Info;
        using (var f = Window("保险箱 · " + Path.GetFileName(index.Original), 736, 482))
        {
            string folder = "";
            var title = UI.Label(Path.GetFileName(index.Original), 22, 14, 690, 41, 16);
            title.UseMnemonic = false;
            var path = Caption("", 24, 57, 685, 34);
            var rows = new ListBox
            {
                Left = 24,
                Top = 104,
                Width = 688,
                Height = 260,
                IntegralHeight = false,
                HorizontalScrollbar = true,
                DisplayMember = "Text"
            };
            Action refresh = () =>
            {
                path.Text = folder == "" ? index.Original : folder;
                rows.Items.Clear();
                foreach (var entry in index.Items.Where(x => !index.Folder() || (x.Relative != "" && Path.GetDirectoryName(x.Relative) == folder)).OrderByDescending(x => x.Directory).ThenBy(x => x.Relative))
                {
                    string name = entry.Relative == "" ? Path.GetFileName(index.Original) : Path.GetFileName(entry.Relative);
                    rows.Items.Add(new BrowserItem { Item = entry, Text = entry.Directory ? "[文件夹]　" + name : name + "　 ·　" + entry.Size.ToString("N0") + " 字节" });
                }

                if (rows.Items.Count > 0)
                    rows.SelectedIndex = 0;
            };
            Action select = () =>
            {
                var row = rows.SelectedItem as BrowserItem;
                if (row == null)
                    return;
                if (row.Item.Directory)
                {
                    folder = row.Item.Relative;
                    refresh();
                    return;
                }

                string filename = Path.GetFileName(row.Item.Relative == "" ? index.Original : row.Item.Relative);
                using (var dialog = new SaveFileDialog
                {
                    FileName = filename,
                    Title = "另存为明文副本",
                    RestoreDirectory = true,
                    OverwritePrompt = false
                }

                )
                {
                    if (dialog.ShowDialog() != DialogResult.OK)
                        return;
                    Work("正在导出明文副本…", () => saved.Export(dialog.FileName, row.Item));
                    Notice.Show(f, "已导出明文副本到\r\n" + dialog.FileName, "导出文件");
                }
            };
            rows.DoubleClick += (s, e) => UI.Run(select);
            rows.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter)
                {
                    e.SuppressKeyPress = true;
                    UI.Run(select);
                }
            };
            var up = Secondary("上一级", 24, 419, 97, () =>
            {
                if (folder != "")
                {
                    folder = Path.GetDirectoryName(folder);
                    refresh();
                }
            });
            up.Visible = index.Folder();
            var restore = Secondary("还原全部", 134, 419, 123, () =>
            {
                string destination = index.Original;
                if (Notice.Show(f, "将完整明文副本还原到原位置？保险箱会保留，已有文件不会被覆盖。\r\n" + destination, "还原全部", MessageBoxButtons.OKCancel) != DialogResult.OK)
                    return;
                if (File.Exists(destination) || Directory.Exists(destination) || !Directory.Exists(Path.GetDirectoryName(destination)))
                {
                    string parent = Folder("原位置已占用或不可用，请选择其他目标文件夹");
                    if (parent == null)
                        return;
                    destination = Path.Combine(parent, Path.GetFileName(index.Original));
                }

                Work("正在还原，请保持窗口打开…", () => saved.Export(destination, null));
                Notice.Show(f, "已还原到\r\n" + destination, "文件保险箱");
            });
            f.Controls.AddRange(new Control[] { title, path, rows, Caption("双击子文件夹浏览，双击文件导出明文副本。关闭窗口即上锁。", 23, 373, 685, 31), up, restore, Secondary("进入 / 导出所选", 385, 419, 167, select), UI.Button("锁定并关闭", 564, 419, 148, () => f.Close()) });
            refresh();
            f.ShowDialog();
        }
    }

    class BrowserItem
    {
        public SafeArchive.Entry Item;
        public string Text { get; set; }

        public override string ToString()
        {
            return Text;
        }
    }
}
