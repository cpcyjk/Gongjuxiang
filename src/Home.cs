using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
using System.Collections.Generic;

class Home : ThemedWindow
{
    IOptionalTool performance;
    readonly ToolStripMenuItem monitorMenu = new ToolStripMenuItem("性能监测…"){Available=false};
    Panel shelf = new Panel();
    NotifyIcon tray;
    Timer timer = new Timer();
    bool quitting, initialized, asking;
    string current;
    int ticks;
    bool audio;
    ToolStripMenuItem speakerMenu;
    readonly LoginStartup startup;
    readonly MonoCheckBox startupBox = new MonoCheckBox();
    readonly ToolStripMenuItem startupMenu = new ToolStripMenuItem();
    readonly System.Threading.EventWaitHandle showRequest;
    bool startInTray, toolsLoaded, startupReadFailed;
    string installed = Data.Dir("extensions");
    readonly System.Threading.EventWaitHandle uninstallRequest;
    public Home(bool atLogin = false, System.Threading.EventWaitHandle show = null, LoginStartup setting = null,
        System.Threading.EventWaitHandle uninstall = null)
    {
        uninstallRequest = uninstall;
        startInTray = atLogin;
        showRequest = show;
        startup = setting ?? new LoginStartup();
        Text = "工具箱";
        Font = new Font("Microsoft YaHei UI", 10);
        ClientSize = new Size(1080, 514);
        MinimumSize = new Size(500, 410);
        StartPosition = FormStartPosition.CenterScreen;
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        var head = new Panel
        {
            Dock = DockStyle.Top,
            Height = 94,
            Width = ClientSize.Width
        };
        var mark = new BrandMark
        {
            Bounds = new Rectangle(29, 22, 60, 48)
        };
        var title = UI.Label("工具箱", 100, 18, 190, 55, 24);
        title.Font = new Font("Microsoft YaHei UI", 24, FontStyle.Bold);
        var white = UI.Button("白色", 696, 30, 76, () => Theme.Select(false));
        var black = UI.Button("黑色", 771, 30, 76, () => Theme.Select(true));
        white.Tag = "light";
        black.Tag = "dark";
        white.AccessibleName = "白色主题";
        black.AccessibleName = "黑色主题";
        white.Anchor = black.Anchor = AnchorStyles.Right | AnchorStyles.Top;
        white.Left = head.Width - 200;
        black.Left = head.Width - 125;
        head.Controls.AddRange(new Control[] { mark, title, white, black });
        head.Paint += (s, e) =>
        {
            using (var pen = new Pen(Theme.Line))
                e.Graphics.DrawLine(pen, 0, head.Height - 1, head.Width, head.Height - 1);
        };
        var section = new Panel
        {
            Dock = DockStyle.Top,
            Height = 76,
            Width = ClientSize.Width
        };
        var sectionTitle = UI.Label("我的工具", 32, 17, 139, 44, 15);
        var dropHint = UI.Label("拖入 ZIP 即可部署", 172, 18, 230, 42, 9);
        dropHint.Tag = "muted";
        section.Controls.Add(dropHint);
        sectionTitle.Font = new Font("Microsoft YaHei UI", 15, FontStyle.Bold);
        var add = UI.Button("＋  部署扩展包", 704, 20, 145, Import);
        add.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        add.Left = section.Width - 192;
        section.Controls.AddRange(new Control[] { sectionTitle, add });
        section.SizeChanged += (s, e) => dropHint.Visible = dropHint.Right < add.Left;
        shelf.Dock = DockStyle.Fill;
        shelf.AutoScroll = true;
        shelf.SizeChanged += (s, e) => FitCards();
        DpiChanged += (s, e) => BeginInvoke((Action)FitCards);
        var footer = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 52,
            Width = ClientSize.Width
        };
        var status = UI.Label("●   离线模式", 31, 5, 125, 42, 9);
        status.Tag = "muted";
        startupBox.Text = "开机自启动";
        startupBox.AccessibleDescription = "登录当前 Windows 账户后，在通知区域启动工具箱";
        startupBox.AutoCheck = false;
        startupBox.Bounds = new Rectangle(footer.Width - 292, 8, 129, 37);
        startupBox.Anchor = AnchorStyles.Right | AnchorStyles.Bottom;
        startupBox.Click += (s, e) => SetStartup(!startupBox.Checked);
        var exit = UI.Button("退出工具箱", 744, 8, 105, () =>
        {
            quitting = true;
            Close();
        });
        exit.Anchor = AnchorStyles.Right | AnchorStyles.Bottom;
        exit.Left = footer.Width - 152;
        exit.Tag = "secondary";
        footer.Controls.AddRange(new Control[] { status, startupBox, exit });
        footer.SizeChanged += (s, e) => status.Visible = status.Right < startupBox.Left;
        footer.Paint += (s, e) =>
        {
            using (var pen = new Pen(Theme.Line))
                e.Graphics.DrawLine(pen, 0, 0, footer.Width, 0);
        };
        Controls.Add(shelf);
        Controls.Add(section);
        Controls.Add(head);
        Controls.Add(footer);
        tray = new NotifyIcon
        {
            Icon = Icon,
            Text = "工具箱",
            Visible = true
        };
        var menu = new ContextMenuStrip();
        menu.Items.Add("打开工具箱", null, (s, e) => Reveal());
        speakerMenu = (ToolStripMenuItem)menu.Items.Add("扬声器音量…", null, (s, e) => UI.Run(Audio.Panel));
        startupMenu.Click += (s, e) => SetStartup(!startupBox.Checked);
        monitorMenu.Click += (s,e) => UI.Run(() => { if(performance!=null)performance.Show(this); });
        menu.Items.Add(monitorMenu);
        menu.Items.Add(startupMenu);
        menu.Items.Add("安全卸载工具箱…", null, (s, e) => BeginInvoke((Action)BeginUninstall));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("退出工具箱", null, (s, e) =>
        {
            quitting = true;
            Close();
        });
        menu.Opening += (s, e) =>
        {
            if (!timer.Enabled) { e.Cancel = true; return; }
            RefreshStartup();
            Theme.Menu(menu);
        };
        tray.ContextMenuStrip = menu;
        tray.DoubleClick += (s, e) => { if (timer.Enabled) Reveal(); };
        AllowDrop = true;
        DragEnter += (s, e) => e.Effect = Dropped(e.Data) == null ? DragDropEffects.None : DragDropEffects.Copy;
        DragDrop += (s, e) => UI.Run(() =>
        {
            string path = Dropped(e.Data);
            if (path != null) Install(path, true);
        });
        Load += (s, e) => LoadTools();
        Activated += (s, e) => RefreshStartup();
        FormClosing += (s, e) =>
        {
            if (!quitting && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
                tray.ShowBalloonTip(1600, "工具箱", "已收至通知区域，可右键打开工具。", ToolTipIcon.Info);
            }
        };
        FormClosed += (s, e) =>
        {
            if(performance!=null)performance.Dispose();
            timer.Dispose();
            tray.Dispose();
            menu.Dispose();
        };
        timer.Interval = 500;
        timer.Tick += (s, e) => Tick();
        timer.Start();
    }

    void RefreshStartup()
    {
        try
        {
            startupBox.Checked = startup.Enabled();
            startupReadFailed = false;
            startupMenu.Text = startupBox.Checked ? "关闭开机自启动" : "开启开机自启动";
            startupBox.Text = "开机自启动";
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex.Message);
            startupReadFailed = true;
            startupBox.Checked = false;
            startupBox.Text = "自启动异常";
            startupMenu.Text = "检查开机自启动";
        }
    }

    void SetStartup(bool enabled)
    {
        try
        {
            if (startupReadFailed)
            {
                startup.Enabled();
                return;
            }
            startup.Set(enabled);
            if (enabled)
                tray.ShowBalloonTip(1800, "已开启开机自启动", "下次登录 Windows 后，工具箱将在通知区域运行。", ToolTipIcon.Info);
        }
        catch (Exception ex)
        {
            Notice.Show(Visible ? this : null, "无法设置开机自启动。\r\n" + ex.Message, "开机自启动");
        }
        finally { RefreshStartup(); }
    }

    void LoadTools()
    {
        RefreshStartup();
        if (toolsLoaded) return;
        UI.Run(() =>
        {
            Reload();
            if (SafeShell.Installed) SafeShell.Register();

            toolsLoaded = true;
        });
    }

    // Application.Run normally shows the main form. At login create its
    // handle and start the tools without showing a window or taking focus.
    protected override void SetVisibleCore(bool value)
    {
        if (value && startInTray)
        {
            startInTray = false;
            if (!IsHandleCreated) CreateHandle();
            base.SetVisibleCore(false);
            LoadTools();
            return;
        }
        base.SetVisibleCore(value);
    }

    void Reveal()
    {
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
    }

    void BeginUninstall()
    {
        if (quitting || !timer.Enabled) return;
        if (asking || !Enabled || Application.OpenForms.Cast<Form>().Any(f => f != this && f.Visible))
        {
            MessageBox.Show("请先保存并关闭其他工具窗口，再开始卸载。", "安全卸载工具箱");
            return;
        }
        timer.Stop();
        if(performance!=null)performance.Suspend();
        try
        {
            UI.Run(() =>
            {
                if (!Uninstall.Run()) return;
                quitting = true;
                Close();
            });
        }
        finally { if (!quitting) { timer.Start(); if(performance!=null)performance.Pulse(); } }
    }

    string displayWarning="";
    void Tick()
    {
        if(performance!=null){
            performance.Pulse();
            var tip=performance.DisplayNotice??"";
            if(tip!=displayWarning && (tip.StartsWith("检测到独占")||tip.Contains("回退")||tip.Contains("未接受")))
                tray.ShowBalloonTip(4000,"性能监测",tip,ToolTipIcon.Info);
            displayWarning=tip;
        }
        if (uninstallRequest != null && uninstallRequest.WaitOne(0))
        {
            BeginUninstall();
            return;
        }
        if (showRequest != null && showRequest.WaitOne(0))
        {
            if (Enabled) Reveal();
            else if (Form.ActiveForm != null) Form.ActiveForm.Activate();
        }
        if (asking)
            return;
        if (++ticks >= 60)
        {
            ticks = 0;
            try
            {
                Policy.Check();
            }
            catch (Exception ex)
            {
                timer.Stop();
                quitting = true;
                Hide();
                MessageBox.Show(ex.Message, "离线保护");
                Application.Exit();
                return;
            }
        }

        if (!audio)
            return;
        try
        {
            string next = Audio.Current();
            if (!initialized)
            {
                initialized = true;
                current = next;
                return;
            }

            if (next == current)
                return;
            current = next;
            if (next == null)
                return;
            asking = true;
            string name = Audio.Name(next);
            using (var top = new Form
            {
                TopMost = true,
                ShowInTaskbar = false,
                Opacity = 0,
                Size = new Size(1, 1),
                StartPosition = FormStartPosition.CenterScreen
            }

            )
            {
                top.Show();
                if (Notice.Show(top, "声音输出已切换至「" + name + "」。\r\n要将这个设备静音吗？", "声音预警", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
                    UI.Run(() => Audio.Mute(next));
            }
        }
        catch (Exception e)
        {
            tray.Text = "工具箱 · 声音设备暂不可用";
            System.Diagnostics.Debug.WriteLine(e.Message);
        }
        finally
        {
            asking = false;
        }
    }

    void Import()
    {
        using (var d = new OpenFileDialog { Filter = "工具箱扩展包 (*.zip)|*.zip", Title = "选择本地扩展包", RestoreDirectory = true })
            if (d.ShowDialog(this) == DialogResult.OK) Install(d.FileName, false);
    }

    static string Dropped(IDataObject data)
    {
        var files = data.GetData(DataFormats.FileDrop, false) as string[];
        return files != null && files.Length == 1 && string.Equals(Path.GetExtension(files[0]), ".zip", StringComparison.OrdinalIgnoreCase)
            ? files[0] : null;
    }

    void Install(string file, bool dropped)
    {
        SafeStore.LocalPath(file);
        string tmp = Path.Combine(installed, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var incoming = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (incoming.Length > SignedMetrics.Limit) throw new InvalidDataException("扩展包过大。");
                using (var copy = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    incoming.CopyTo(copy);
            }
            var raw=File.ReadAllBytes(tmp);
            var signed=SignedMetrics.Read(raw);
            if(signed!=null){DeploySigned(signed,raw);return;}
            var p = Package.Load(tmp);
            bool safe = p.kind == SafeShell.Feature;
            if (new[] { "vault", "audio", "settings" }.Contains(p.id))
                throw new Exception("此核心工具已随软件部署。");
            if(p.kind==OptionalTool.Kind)
            {
                DeployMonitor(p,tmp,dropped);
                return;
            }
            var dest = safe ? SafeShell.PackagePath : Path.Combine(installed, p.id + ".zip");
            if (!safe && File.Exists(dest) && Package.Load(dest).version >= p.version)
                throw new Exception("已部署相同或更高版本。");
            if (!dropped && Notice.Show(this, "部署「" + p.name + "」 v" + p.version + "？\r\n" + p.description, "部署扩展包", MessageBoxButtons.OKCancel) != DialogResult.OK)
                return;
            if (safe) SafeShell.Register();
            Data.Write(dest, File.ReadAllBytes(tmp));
            Reload();
            if (safe)
            {
                var card = shelf.Controls.OfType<ToolCard>().First(c => c.Text == p.name);
                shelf.ScrollControlIntoView(card);
                card.Focus();
            }
            tray.ShowBalloonTip(2000, "工具箱", "已部署「" + p.name + "」。", ToolTipIcon.Info);
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }


    void DeploySigned(SignedMetrics bundle,byte[] raw)
    {
        string path=OptionalTool.ManifestPath;
        SafeStore.LocalPath(path);
        var previous=OptionalTool.Read();
        if(previous!=null&&previous.version>=bundle.Manifest.version){
            tray.ShowBalloonTip(2200,"工具箱","已安装相同或更新的性能监测。",ToolTipIcon.Info);
            return;
        }
        byte[] backup=previous==null?null:File.ReadAllBytes(path);
        var next=OptionalTool.OpenBundle(bundle);
        bool written=false;
        try{
            DetachMonitor();
            Data.Write(path,raw);
            written=true;
            next.Load(bundle.Manifest,previous==null);
            performance=next;
        }catch{
            next.Dispose();
            if(written){
                if(backup!=null)Data.Write(path,backup);
                else File.Delete(path);
            }
            Reload();
            throw;
        }
        Reload();
        var card=shelf.Controls.OfType<ToolCard>().FirstOrDefault(x=>x.Tag as string==OptionalTool.Kind);
        if(card!=null){shelf.ScrollControlIntoView(card);card.Focus();}
        tray.ShowBalloonTip(2300,"工具箱","性能监测 v"+bundle.Manifest.version+(previous==null?" 已安装，默认关闭。":" 已更新，保留原设置。"),ToolTipIcon.Info);
    }

    void DeployMonitor(Package p,string temp,bool dropped)
    {
        string path=OptionalTool.ManifestPath;
        SafeStore.LocalPath(path);
        if(!dropped && Notice.Show(this,"部署「性能监测」？安装后默认关闭，需自行勾选启用。","部署扩展包",MessageBoxButtons.OKCancel)!=DialogResult.OK)return;
        bool already=performance!=null && File.Exists(path);
        if(already && OptionalTool.Read().version<p.version)
            Data.Write(path,File.ReadAllBytes(temp));
        if(!already)
        {
            if(performance!=null){performance.Dispose();performance=null;}
            var module=OptionalTool.Create();
            try
            {
                module.Load(p,true);
                Data.Write(path,File.ReadAllBytes(temp));
                performance=module;
            }
            catch{module.Dispose();throw;}
        }
        Reload();
        var card=shelf.Controls.OfType<ToolCard>().FirstOrDefault(x=>x.Tag as string==OptionalTool.Kind);
        if(card!=null){shelf.ScrollControlIntoView(card);card.Focus();}
        tray.ShowBalloonTip(2400,"工具箱",already?"性能监测已部署，原设置已保留。":"已部署「性能监测」。打开卡片后勾选启用并保存。",ToolTipIcon.Info);
    }

    void DetachMonitor()
    {
        if(performance!=null){performance.Dispose();performance=null;}
        monitorMenu.Available=false;
    }
    void RemoveMonitor()
    {
        if(Notice.Show(this,"移除「性能监测」并停止本次采样？保留样式和游戏规则，重新拖入后默认关闭。","移除扩展",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
        ClearMonitor();
    }
    void ClearMonitor()
    {
        if(OptionalTool.Read()!=null)File.Delete(OptionalTool.ManifestPath);
        DetachMonitor();Reload();
    }

    void Reload()
    {
        var baseDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "packages");
        var paths = Directory.GetFiles(baseDir, "*.zip").Concat(Directory.GetFiles(installed, "*.zip"));
        if (SafeShell.Installed) paths = paths.Concat(new[] { SafeShell.PackagePath });
        var packages = paths.Select(Package.Load).Where(p=>p.kind!=OptionalTool.Kind).OrderBy(p => p.id == "vault" ? 0 : p.id == "settings" ? 1 : p.id == "audio" ? 2 : p.id == SafeShell.Feature ? 3 : 4).ThenBy(p => p.name).ToList();
        foreach (var safe in packages.Where(p => p.kind == SafeShell.Feature))
            safe.description = "加锁本机文件和文件夹，验证密码后打开。";
        foreach (var doc in packages.Where(p => p.kind == "vault"))
            doc.description = "自由分段书写，加密保存账户笔记。";
        packages.Insert(packages.FindIndex(p => p.kind == "vault") + 1, new Package {
            name = "密码库", kind = "passwordbook", description = "搜索账号、管理密码和解锁提示。"
        });
        try
        {
            var p=OptionalTool.Read();
            if(p==null)DetachMonitor();
            else
            {
                if(performance==null)
                {
                    performance=OptionalTool.Create();
                    performance.Load(p,false);
                }
                monitorMenu.Available=true;
                packages.Add(p);
            }
        }
        catch(Exception ex)
        {
            DetachMonitor();
            tray.ShowBalloonTip(3000,"未加载性能监测",ex.Message,ToolTipIcon.Warning);
        }
        audio = packages.Any(p => p.kind == "audio");
        speakerMenu.Enabled = audio;
        shelf.SuspendLayout();
        try
        {
            while (shelf.Controls.Count > 0)
                shelf.Controls[0].Dispose();
            foreach (var p in packages)
            {
                if(shelf.Width>0 && packages.Count>=6)
                {
                    if(p.kind=="performance")p.description="游戏帧率、温度和资源用量。";
                    if(p.kind=="filesafe")p.description="加锁和还原本机文件。";
                    if(p.kind=="settings")p.description="保存与切换系统及应用设置。";
                    if(p.kind=="audio")p.description="切换设备提醒，独立调节音量。";
                    if(p.kind=="passwordbook")p.description="搜索账号与管理解锁密码。";
                    if(p.kind=="vault")p.description="加密保存账户笔记。";
                }
                var card = new ToolCard(p, () => Open(p))
                {
                    TabIndex = shelf.Controls.Count
                };
                if(p.kind==OptionalTool.Kind)
                {
                    card.Tag=OptionalTool.Kind;
                    var remove=new ContextMenuStrip();
                    remove.Items.Add("移除性能监测扩展…",null,(s,e)=>UI.Run(RemoveMonitor));
                    remove.Opening+=(s,e)=>Theme.Menu(remove);
                    card.ContextMenuStrip=remove;
                    card.Disposed+=(s,e)=>remove.Dispose();
                }
                if (p.kind == "audio")
                {
                    var menu = new ContextMenuStrip();
                    menu.Items.Add("独立调节扬声器音量…", null, (s, e) => UI.Run(Audio.Panel));
                    menu.Opening += (s, e) => Theme.Menu(menu);
                    card.ContextMenuStrip = menu;
                    card.Disposed += (s, e) => menu.Dispose();
                }

                shelf.Controls.Add(card);
            }
        }
        finally
        {
            shelf.ResumeLayout(false);
        }

        FitCards();
        Theme.Apply(this);
    }

    bool fitting;
    void FitCards()
    {
        if (fitting || shelf.Width <= 0)
            return;
        fitting = true;
        try
        {
            float scale = DeviceDpi / 96f;
            Func<int, int> px = n => (int)Math.Round(n * scale);
            int margin = px(32), gap = px(15), height = px(248);
            // Reserve a scrollbar gutter so cards do not jump when a new row is added.
            int available = Math.Max(px(100), shelf.Width - margin * 2 - SystemInformation.VerticalScrollBarWidth);
            int minWidth = shelf.Controls.Count >= 6 ? 150 : shelf.Controls.Count >= 4 ? 184 : 222;
            int cols = Math.Max(1, Math.Min(Math.Min(6, shelf.Controls.Count), (available + gap) / (px(minWidth) + gap)));
            int cell = (available - (cols - 1) * gap) / cols;
            int rows = (shelf.Controls.Count + cols - 1) / cols;
            shelf.AutoScrollMinSize = new Size(0, rows * (height + gap) + px(6));
            var scroll = shelf.AutoScrollPosition;
            for (int i = 0; i < shelf.Controls.Count; i++)
                shelf.Controls[i].SetBounds(margin + (i % cols) * (cell + gap) + scroll.X, (i / cols) * (height + gap) + scroll.Y, cell, height);
        }
        finally
        {
            fitting = false;
        }
    }

    void Open(Package p)
    {
        switch (p.kind)
        {
            case "performance":
                if(performance!=null)performance.Show(this);
                break;
            case "passwordbook":
                PasswordBook.Show();
                break;
            case SafeShell.Feature:
                SafePanel.Show();
                break;
            case "vault":
                Vault.Open();
                break;
            case "settings":
                Profiles.Panel();
                break;
            case "audio":
                Audio.Panel();
                break;
            case "converter":
                Converter.Open(p);
                break;
            default:
                using (var f = UI.Window(p.name, 470, 385))
                {
                    UI.Fixed(f);
                    var box = new MonoCheckedList
                    {
                        Bounds = new Rectangle(20, 24, 430, 280),
                        CheckOnClick = true
                    };
                    string path = Path.Combine(Data.Dir("lists"), p.id + ".json");
                    var old = File.Exists(path) ? Data.Read<string[]>(path) : new string[0];
                    foreach (string i in p.items)
                        box.Items.Add(i, old.Contains(i));
                    f.Controls.Add(box);
                    f.Controls.Add(UI.Button("保存并关闭", 322, 326, 128, () =>
                    {
                        Data.Save(path, box.CheckedItems.Cast<string>().ToArray());
                        f.Close();
                    }));
                    f.ShowDialog(this);
                }

                break;
        }
    }
}
