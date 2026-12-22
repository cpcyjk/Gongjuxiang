using System;
using System.IO;
using System.Diagnostics;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

class Change
{
    public readonly string Name;
    public readonly Action Apply, Undo;
    public Change(string name, Action apply, Action undo)
    {
        Name = name;
        Apply = apply;
        Undo = undo;
    }

    public static void Execute(List<Change> changes, Func<bool> confirm)
    {
        var attempted = new Stack<Change>();
        try
        {
            foreach (var change in changes)
            {
                attempted.Push(change);
                change.Apply();
            }

            if (!confirm())
                throw new OperationCanceledException("未保留新的显示效果。");
        }
        catch (Exception ex)
        {
            var errors = new List<string>();
            foreach (var change in attempted)
            {
                try
                {
                    change.Undo();
                }
                catch (Exception e)
                {
                    errors.Add(change.Name + "：" + e.Message);
                }
            }

            throw new IOException(ex.Message + "\r\n" + (errors.Count == 0 ? "已恢复切换前的设置。" : "部分设置恢复失败，请查看「切换前」方案。\r\n" + string.Join("\r\n", errors.Distinct())), ex);
        }
    }
}

class Snapshot
{
    public string Name;
    public DateTime Time;
    // These fields also appear in the first release.
    public int Mouse, Delay, Speed;
    public Dictionary<string, byte[]> Apps = new Dictionary<string, byte[]>();
    public List<MonitorMode> Displays;
    public Dictionary<string, byte> Brightness;
    public PowerProfile Power;
    public uint? WheelLines, WheelChars;
    public List<string> Notes = new List<string>();
    public override string ToString()
    {
        return Name + " · " + SavedAt();
    }

    public string SavedAt()
    {
        return Time == DateTime.MinValue ? "未记录保存时间" : Time.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
    }

    public IEnumerable<KeyValuePair<string,string>> Overview()
    {
        var rows = new List<KeyValuePair<string,string>>();
        Action<string,string> add = (key,value) => rows.Add(new KeyValuePair<string,string>(key,value));
        add("鼠标速度", Mouse.ToString());
        add("键盘重复", "延迟 " + Delay + "，速度 " + Speed);
        if (WheelLines.HasValue) add("滚轮纵向", Wheel(WheelLines.Value));
        if (WheelChars.HasValue) add("滚轮横向", Wheel(WheelChars.Value));
        add("应用配置", Apps == null || Apps.Count == 0 ? "无" : string.Join("、", Apps.Keys));
        if (Displays != null)
            foreach (var d in Displays)
                add(d.Primary ? "主屏" : "副屏", d.Device + Environment.NewLine + d.Width + " × " + d.Height + "，" + d.Hz + " Hz" + Environment.NewLine + "旋转 " + d.Rotation * 90 + "°，位置 (" + d.X + ", " + d.Y + ")");
        if (Brightness != null)
            foreach (var b in Brightness) add("亮度", b.Value + "%　" + b.Key);
        if (Power != null && Power.Options != null)
        {
            add("电源计划", Power.Name + "（" + Power.Options.Count + " 项）");
            Action<string,string,Func<uint,string>> summary = (id,title,format) =>
            {
                var item = Power.Options.FirstOrDefault(o => o.Setting == new Guid(id));
                if (item != null) add(title, "接电　" + (item.AC.HasValue ? format(item.AC.Value) : "—") + Environment.NewLine + "电池　" + (item.DC.HasValue ? format(item.DC.Value) : "—"));
            };
            summary("3c0bc021-c8a8-4e07-a973-6b14cbcb2b7e", "关闭显示器", Duration);
            summary("29f6c1db-86da-48c5-9fdb-f2b67b1f44da", "进入睡眠", Duration);
            summary("8183ba9a-e910-48da-8769-14ae6dc1170a", "低电量阈值", v => v + "%");
            summary("9a66d8d7-4ff7-4ef9-b5a2-5a326ca2a469", "关键电量阈值", v => v + "%");
        }
        if (Notes != null) foreach (string note in Notes) add("提示", note);
        return rows;
    }

    static string Duration(uint value)
    {
        return value == 0 ? "从不" : value % 60 == 0 ? (value / 60) + " 分钟" : value + " 秒";
    }

    static string Wheel(uint count)
    {
        return count == uint.MaxValue ? "整页" : count.ToString();
    }
}

class Profiles
{
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
    static extern bool ReadSpi(uint action, uint param, out int value, uint flags);
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
    static extern bool WriteSpi(uint action, uint param, IntPtr value, uint flags);
    static readonly Dictionary<string, string> Files = new Dictionary<string, string>
    {
        {
            "VLC",
            @"vlc\vlcrc"
        },
        {
            "Notepad++",
            @"Notepad++\config.xml"
        },
        {
            "VS Code",
            @"Code\User\settings.json"
        },
        {
            "VSCodium",
            @"VSCodium\User\settings.json"
        }
    };
    static readonly Dictionary<string, string> Processes = new Dictionary<string, string>
    {
        {
            "VLC",
            "vlc"
        },
        {
            "Notepad++",
            "notepad++"
        },
        {
            "VS Code",
            "Code"
        },
        {
            "VSCodium",
            "VSCodium"
        }
    };
    static string AppPath(string app)
    {
        string p = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), Files[app]);
        Data.Local(p);
        return p;
    }

    static int Get(uint action)
    {
        int n;
        if (!ReadSpi(action, 0, out n, 0))
            throw new System.ComponentModel.Win32Exception();
        return n;
    }

    static void Set(uint action, uint value)
    {
        bool mouse = action == 0x71;
        if (!WriteSpi(action, mouse ? 0 : value, mouse ? new IntPtr(value) : IntPtr.Zero, 3))
            throw new System.ComponentModel.Win32Exception();
    }

    static void Closed(string app)
    {
        var ps = Process.GetProcessesByName(Processes[app]);
        try
        {
            if (ps.Length > 0)
                throw new IOException("请先关闭 " + app + "，再备份或切换设置。");
        }
        finally
        {
            foreach (var p in ps)
                p.Dispose();
        }
    }

    static Snapshot ReadBase(string name, IEnumerable<string> apps)
    {
        var s = new Snapshot
        {
            Name = name,
            Time = DateTime.Now,
            Mouse = Get(0x70),
            Delay = Get(0x16),
            Speed = Get(0x0a)
        };
        foreach (var app in apps)
        {
            Closed(app);
            string path = AppPath(app);
            if (!File.Exists(path) || new FileInfo(path).Length > 4 * 1024 * 1024)
                throw new IOException(app + " 配置不存在或超过 4 MB。");
            s.Apps[app] = File.ReadAllBytes(path);
        }

        return s;
    }

    // New backups keep available categories. Preparing a switch instead requires every original category.
    public static Snapshot Capture(string name, IEnumerable<string> apps, bool displays = true, bool power = true)
    {
        var s = ReadBase(name, apps);
        s.WheelLines = unchecked((uint)Get(0x68));
        s.WheelChars = unchecked((uint)Get(0x6c));
        if (displays)
        {
            try
            {
                s.Displays = DisplayProfile.Read();
            }
            catch (Exception e)
            {
                s.Notes.Add("显示模式未保存：" + e.Message);
            }

            try
            {
                var b = DisplayProfile.ReadBrightness();
                if (b.Count > 0)
                    s.Brightness = b;
                else
                    s.Notes.Add("驱动未提供可读取的屏幕亮度。");
            }
            catch (Exception)
            {
                s.Notes.Add("此会话未提供 WMI 屏幕亮度。");
            }
        }

        if (power)
        {
            try
            {
                s.Power = PowerProfile.Capture();
                if (s.Power.Unreadable > 0)
                    s.Notes.Add(s.Power.Unreadable + " 项电源参数缺少接电或电池读数，仅保存可读取值。");
            }
            catch (Exception e)
            {
                s.Notes.Add("电源计划未保存：" + e.Message);
            }
        }

        return s;
    }

    public static Snapshot Before(Snapshot target)
    {
        var b = ReadBase("切换前 · " + DateTime.Now.ToString("MM-dd HH:mm:ss"), target.Apps.Keys);
        if (target.WheelLines.HasValue)
            b.WheelLines = unchecked((uint)Get(0x68));
        if (target.WheelChars.HasValue)
            b.WheelChars = unchecked((uint)Get(0x6c));
        if (target.Displays != null)
            b.Displays = DisplayProfile.Read();
        if (target.Brightness != null)
            b.Brightness = DisplayProfile.ReadBrightness();
        if (target.Power != null)
            b.Power = PowerProfile.Capture();
        return b;
    }

    static void Input(List<Change> changes, string label, uint action, uint? to, uint? from)
    {
        if (to.HasValue && to != from)
            changes.Add(new Change(label, () => Set(action, to.Value), () => Set(action, from.Value)));
    }

    public static List<Change> Plan(Snapshot s, Snapshot b, out bool checkDisplay)
    {
        if (s.Mouse < 1 || s.Mouse > 20 || s.Delay < 0 || s.Delay > 3 || s.Speed < 0 || s.Speed > 31)
            throw new InvalidDataException("方案中的输入参数超出范围。");
        var result = new List<Change>();
        foreach (var pair in s.Apps)
        {
            var previous = b.Apps[pair.Key];
            if (previous.SequenceEqual(pair.Value))
                continue;
            string path = AppPath(pair.Key);
            result.Add(new Change(pair.Key, () =>
            {
                Closed(pair.Key);
                Data.Write(path, pair.Value);
            }, () =>
            {
                Closed(pair.Key);
                Data.Write(path, previous);
            }));
        }

        Input(result, "鼠标速度", 0x71, (uint)s.Mouse, (uint)b.Mouse);
        Input(result, "键盘延迟", 0x17, (uint)s.Delay, (uint)b.Delay);
        Input(result, "键盘速度", 0x0b, (uint)s.Speed, (uint)b.Speed);
        Input(result, "纵向滚动", 0x69, s.WheelLines, b.WheelLines);
        Input(result, "横向滚动", 0x6d, s.WheelChars, b.WheelChars);
        if (s.Power != null)
            s.Power.Plan(b.Power, result);
        int oldCount = result.Count;
        if (s.Displays != null)
            DisplayProfile.Plan(s.Displays, b.Displays, result);
        if (s.Brightness != null)
            DisplayProfile.PlanBrightness(s.Brightness, b.Brightness, result);
        checkDisplay = oldCount != result.Count;
        return result;
    }

    static void Store(Snapshot s)
    {
        Data.Save(Path.Combine(Data.Dir("profiles"), Guid.NewGuid().ToString("N") + ".json"), s);
    }

    public static void Panel()
    {
        using (var f = UI.Window("设置方案", 868, 548))
        {
            f.MinimumSize = new System.Drawing.Size(750,480);
            f.Controls.Add(UI.Label("设置方案", 20, 8, 200, 42, 19));
            f.Controls.Add(UI.Label("备份范围", 22, 55, 88, 30));
            var display = new MonoCheckBox
            {
                Text = "屏幕",
                Left = 114,
                Top = 55,
                Width = 84,
                Checked = true
            };
            var power = new MonoCheckBox
            {
                Text = "电池与电源",
                Left = 210,
                Top = 55,
                Width = 125,
                Checked = true
            };
            f.Controls.AddRange(new Control[] { display, power, UI.Label("鼠标与键盘始终保存", 350, 51, 246, 32) });
            f.Controls.Add(UI.Label("应用配置", 22, 88, 90, 30));
            var checks = new List<CheckBox>();
            int left = 114;
            foreach (var app in Files.Keys)
            {
                var cb = new MonoCheckBox
                {
                    Text = app,
                    Left = left,
                    Top = 91,
                    Width = 127,
                    Enabled = File.Exists(AppPath(app))
                };
                f.Controls.Add(cb);
                checks.Add(cb);
                left += 140;
            }

            f.Controls.Add(UI.Label("已保存的方案", 22, 121, 268, 30));
            f.Controls.Add(UI.Label("方案内容",304,121,370,30));
            var list = new MonoList
            {
                Left = 22,
                Top = 154, Width = 268, Height = 316, Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left
            };
            var detail = new ProfilePreview { Left = 304, Top = 154, Width = 542, Height = 316, Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right };
            Action refresh = () =>
            {
                list.DataSource = Directory.GetFiles(Data.Dir("profiles"), "*.json").Select(p => Data.Read<Snapshot>(p)).OrderByDescending(s => s.Time).ToArray();
            };
            list.SelectedIndexChanged += (o, e) =>
            {
                var s = list.SelectedItem as Snapshot;
                detail.Bind(s);
            };
            var backup = UI.Button("备份当前设置", 22, 489, 157, () =>
            {
                string name = UI.Prompt("备份设置", "为当前设置命名");
                if (name == null)
                    return;
                if (string.IsNullOrWhiteSpace(name))
                    throw new Exception("请输入方案名称。");
                var s = Capture(name.Trim(), checks.Where(c => c.Checked).Select(c => c.Text), display.Checked, power.Checked);
                Store(s);
                refresh();
                if (s.Notes.Count > 0)
                    Notice.Show(f, "方案已保存。\r\n" + string.Join("\r\n", s.Notes), "备份范围");
            });
            var apply = UI.Button("切换到选中方案", 651, 489, 195, () =>
            {
                var s = list.SelectedItem as Snapshot;
                if (s == null)
                    throw new Exception("请先选择一个方案。");
                bool screenChanged;
                var b = Before(s);
                var changes = Plan(s, b, out screenChanged);
                if (changes.Count == 0)
                {
                    Notice.Show(f, "当前设置已与所选方案一致。", "设置方案");
                    return;
                }

                if (Notice.Show(f, "应用「" + s.Name + "」中保存的项目？当前值会先备份。" + (s.Power != null ? "\r\n接电和电池参数将写入当前活动电源计划「" + b.Power.Name + "」。" : ""), "切换设置", MessageBoxButtons.OKCancel) != DialogResult.OK)
                    return;
                // Re-read after the confirmation dialog, so the rollback point reflects the actual switch.
                var latest = Before(s);
                if (b.Power != null && latest.Power.Scheme != b.Power.Scheme)
                    throw new IOException("确认期间活动电源计划已改变，请重新选择切换。");
                b = latest;
                changes = Plan(s, b, out screenChanged);
                if (changes.Count == 0)
                    return;
                Store(b);
                try
                {
                    Change.Execute(changes, () => !screenChanged || DisplayProfile.Keep());
                }
                finally
                {
                    refresh();
                }

                Notice.Show(f, "已应用方案「" + s.Name + "」。", "设置方案");
            });
            backup.Tag="secondary";
            backup.Anchor = AnchorStyles.Left | AnchorStyles.Bottom;
            apply.Anchor = AnchorStyles.Right | AnchorStyles.Bottom;
            f.Controls.AddRange(new Control[] { list, detail, backup, apply });
            refresh();
            if (list.Items.Count == 0)
                detail.Bind(null);
            f.ShowDialog();
        }
    }
}


