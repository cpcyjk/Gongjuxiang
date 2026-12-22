using System;
using System.IO;
using System.ComponentModel;
using System.Windows.Forms;
using System.Linq;

static class UninstallUI
{
    const string Keep = "加密备份和密钥会保留在本机并继续占用空间。账户文档与密码库保持加密，设置方案也会保留。";
    const string Cleanup = "完成后移除工具箱程序、开机自启动和右键菜单。";

    // Nothing in the installer or command line can opt out of these confirmations.
    public static bool Run(Action<RestoreBatch> commit)
    {
        using (var batch = new RestoreBatch())
        {
            bool hasData = batch.Count > 0;
            string question = hasData
                ? "当前账户有 " + batch.Count + " 个保险箱。卸载会将全部内容还原为普通文件，其他有访问权限的人也能读取。请先验证密码并核对还原位置。"
                : "当前账户没有检测到文件保险箱，无需还原。";
            if (!Prompt("安全卸载工具箱", question, hasData ? "验证并检查" : "确认卸载")) return false;
            using (var keys = hasData ? AccessUI.ForUninstall() : null)
            {
                if (hasData && keys == null) return false;
                try
                {
                    if (hasData)
                    {
                        Work(batch, "正在检查保险箱", progress => batch.Inspect(keys, progress));
                        if (!Review(batch)) return false;
                        Work(batch, "正在还原文件", batch.Restore);
                    }
                    else batch.Restore(s => { });
                    batch.RequireComplete();
                    commit(batch);
                    return true;
                }
                catch (Exception e)
                {
                    string[] created = batch.Items.Where(x => x.Published).Select(x => x.Destination).ToArray();
                    string details = e is OperationCanceledException ? "操作已取消。" : e.Message;
                    if (created.Length > 0)
                        details += "\r\n以下位置已有明文副本，请核对并妥善保管：\r\n" + string.Join("\r\n", created);
                    Notice.Show(null, "已停止卸载。程序和加密备份仍保留。\r\n" + details, "未卸载工具箱");
                    return false;
                }
                finally { batch.Checkpoint = null; }
            }
        }
    }

    static bool Prompt(string title, string question, string action)
    {
        using (var f = AccessUI.Dialog(title, 555, 325))
        {
            var cancel = AccessUI.Cancel(f, 267, 263, 105);
            var proceed = UI.Button(action, 385, 263, 146, () => f.DialogResult = DialogResult.OK);
            f.Controls.AddRange(new Control[] {
                UI.Label(title, 21, 10, 513, 47, 18),
                UI.Label(question, 23, 61, 507, 78, 11),
                AccessUI.Note(Keep, 23, 142, 507, 55),
                AccessUI.Note(Cleanup, 23, 197, 507, 46), cancel, proceed
            });
            f.AcceptButton = cancel;
            f.Shown += (s,e) => cancel.Focus();
            return f.ShowDialog() == DialogResult.OK;
        }
    }

    static bool Review(RestoreBatch batch)
    {
        using (var f = AccessUI.Dialog("核对还原位置", 720, 526))
        {
            var summary = UI.Label(batch.Count + " 个保险箱　·　" + batch.Files + " 个文件　·　" + RestoreBatch.Size(batch.Bytes), 22, 58, 673, 35, 11);
            var list = new TextBox { ReadOnly = true, Multiline = true, ScrollBars = ScrollBars.Vertical, WordWrap = true,
                Left = 24, Top = 138, Width = 672, Height = 219, TabStop = false };
            var info = AccessUI.Note("", 24, 362, 670, 75);
            var cancel = AccessUI.Cancel(f, 409, 462, 106);
            var start = UI.Button("还原并卸载", 527, 462, 169, () => f.DialogResult = DialogResult.OK);
            Action<string> plan = path =>
            {
                start.Enabled = false;
                try
                {
                    batch.Plan(path);
                    list.Text = string.Join("\r\n\r\n", batch.Items.Select((item,i) =>
                        (i+1) + "　" + item.Source.Info.Original +
                        (item.Destination == item.Source.Info.Original ? "" : "\r\n　→ " + item.Destination)));
                    info.Text = "还原的文件可直接打开。所有项目校验成功后才会卸载。加密备份和密钥会保留。";
                    start.Enabled = true;
                }
                catch (Exception e)
                {
                    list.Text = string.Join("\r\n", batch.Items.Select(x => x.Source.Info.Original));
                    info.Text = e.Message + "　可点击「另选位置」将全部文件还原到其他本地文件夹。";
                }
            };
            var choose = AccessUI.Light("另选位置", 24, 462, 128, () =>
            {
                using (var picker = new FolderBrowserDialog { Description = "选择用于还原全部保险箱的本机 NTFS 文件夹" })
                    if (picker.ShowDialog(f) == DialogResult.OK) plan(picker.SelectedPath);
            });
            f.Controls.AddRange(new Control[] {
                UI.Label("核对还原位置", 21, 9, 671, 47, 18), summary,
                AccessUI.Note("默认还原到原位置，遇到同名项目会自动改名。箭头指向新的保存位置。", 24, 95, 672, 35),
                list, info, choose, AccessUI.Light("使用原位置", 164, 462, 134, () => plan(null)), cancel, start
            });
            f.AcceptButton = cancel;
            f.Shown += (s,e) => { plan(null); cancel.Focus(); };
            return f.ShowDialog() == DialogResult.OK;
        }
    }

    static void Work(RestoreBatch batch, string title, Action<Action<string>> work)
    {
        using (var f = AccessUI.Dialog(title, 528, 214))
        using (var worker = new BackgroundWorker { WorkerReportsProgress = true, WorkerSupportsCancellation = true })
        {
            var status = UI.Label(title, 22, 16, 483, 44, 13);
            bool complete = false, stopped = false;
            Exception error = null;
            Button cancel = null;
            Action stop = () =>
            {
                stopped = true;
                worker.CancelAsync();
                cancel.Enabled = false;
                status.Text = "正在安全停止…";
            };
            cancel = AccessUI.Light("取消卸载", 374, 153, 130, stop);
            f.Controls.AddRange(new Control[] {
                status, new ProgressBar { Left = 24, Width = 480, Top = 76, Height = 9, Style = ProgressBarStyle.Marquee },
                AccessUI.Note("请保持磁盘连接。中途取消会保留已还原的完整副本。", 24, 94, 480, 42), cancel
            });
            f.FormClosing += (s,e) =>
            {
                if (!complete) { e.Cancel = true; stop(); }
            };
            batch.Checkpoint = () => { if (worker.CancellationPending) throw new OperationCanceledException(); };
            worker.DoWork += (s,e) => work(message => worker.ReportProgress(0, message));
            worker.ProgressChanged += (s,e) => { if (cancel.Enabled) status.Text = (string)e.UserState; };
            worker.RunWorkerCompleted += (s,e) => { error = e.Error; complete = true; f.Close(); };
            f.Shown += (s,e) => worker.RunWorkerAsync();
            f.ShowDialog();
            batch.Checkpoint = null;
            if (!complete || (stopped && !(error is IOException))) throw new OperationCanceledException();
            if (error != null) throw error;
        }
    }
}
