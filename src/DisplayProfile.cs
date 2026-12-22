using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Windows.Forms;

class MonitorMode
{
    public string Device, Identity;
    public int Width, Height, Hz, Rotation, X, Y;
    public bool Primary;
    public bool Same(MonitorMode m)
    {
        return Width == m.Width && Height == m.Height && Hz == m.Hz && Rotation == m.Rotation && X == m.X && Y == m.Y && Primary == m.Primary;
    }
}

class DisplayProfile
{
    // Offsets in the fixed Unicode DEVMODEW display union, per wingdi.h.
    [StructLayout(LayoutKind.Explicit, Size = 220)]
    struct Mode
    {
        [FieldOffset(68)]
        public ushort Size;
        [FieldOffset(72)]
        public uint Fields;
        [FieldOffset(76)]
        public int X;
        [FieldOffset(80)]
        public int Y;
        [FieldOffset(84)]
        public int Orientation;
        [FieldOffset(172)]
        public int Width;
        [FieldOffset(176)]
        public int Height;
        [FieldOffset(184)]
        public int Frequency;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DeviceInfo
    {
        public int Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string Friendly;
        public int Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string Id;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string Key;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool EnumDisplaySettings(string device, int index, ref Mode mode);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool EnumDisplayDevices(string device, int index, ref DeviceInfo result, int flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int ChangeDisplaySettingsEx(string device, ref Mode mode, IntPtr window, uint flags, IntPtr args);
    [DllImport("user32.dll", EntryPoint = "ChangeDisplaySettingsExW")]
    static extern int Commit(IntPtr device, IntPtr mode, IntPtr window, uint flags, IntPtr args);
    static Mode Current(string device)
    {
        var mode = new Mode
        {
            Size = 220
        };
        if (!EnumDisplaySettings(device, -1, ref mode))
            throw new IOException("无法读取显示设备 " + device);
        return mode;
    }

    public static List<MonitorMode> Read()
    {
        var result = new List<MonitorMode>();
        foreach (var screen in Screen.AllScreens)
        {
            string device = screen.DeviceName.TrimEnd('\0');
            var mode = Current(device);
            var ids = new List<string>();
            for (int i = 0;; i++)
            {
                var info = new DeviceInfo
                {
                    Size = Marshal.SizeOf(typeof(DeviceInfo))
                };
                if (!EnumDisplayDevices(device, i, ref info, 1))
                    break;
                if ((info.Flags & 1) != 0)
                    ids.Add(info.Id);
            }

            result.Add(new MonitorMode { Device = device, Identity = string.Join("|", ids.OrderBy(x => x)), Width = mode.Width, Height = mode.Height, Hz = mode.Frequency, Rotation = mode.Orientation, X = mode.X, Y = mode.Y, Primary = screen.Primary });
        }

        if (result.Count == 0)
            throw new IOException("当前会话没有活动显示设备。");
        return result;
    }

    static void Check(int result, string name)
    {
        if (result != 0)
            throw new IOException(name + " 的显示模式未获驱动接受（" + result + "）。");
    }

    static void Modes(List<MonitorMode> screens, uint flags)
    {
        foreach (var s in screens.OrderByDescending(x => x.Primary))
        {
            if (s.Width <= 0 || s.Height <= 0 || s.Rotation < 0 || s.Rotation > 3)
                throw new IOException("方案中的显示模式无效。");
            var mode = Current(s.Device);
            mode.Width = s.Width;
            mode.Height = s.Height;
            mode.Orientation = s.Rotation;
            mode.Frequency = s.Hz;
            mode.X = s.X;
            mode.Y = s.Y;
            mode.Fields = 0x80000 | 0x100000 | 0x400000 | 0x80 | 0x20;
            Check(ChangeDisplaySettingsEx(s.Device, ref mode, IntPtr.Zero, flags | (s.Primary && flags != 2 ? 16u : 0u), IntPtr.Zero), s.Device);
        }

        if (flags != 2)
            Check(Commit(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, IntPtr.Zero), "应用布局");
    }

    public static bool Plan(List<MonitorMode> target, List<MonitorMode> old, List<Change> changes)
    {
        var current = old.ToDictionary(s => s.Device, StringComparer.OrdinalIgnoreCase);
        if (target.Count != old.Count || target.Select(s => s.Device).Distinct(StringComparer.OrdinalIgnoreCase).Count() != target.Count || target.Count(s => s.Primary) != 1 || target.Any(s => !current.ContainsKey(s.Device) || current[s.Device].Identity != s.Identity))
            throw new IOException("当前显示器组合或连接端口与方案不同，请接回备份时的显示器再切换。");
        if (target.All(s => s.Same(current[s.Device])))
            return false;
        Modes(target, 2); // CDS_TEST performs validation without writing registry or display state.
        changes.Add(new Change("显示器布局", () => Modes(target, 0x10000001), () => Modes(old, 0x10000001)));
        return true;
    }

    public static Dictionary<string, byte> ReadBrightness()
    {
        var result = new Dictionary<string, byte>();
        using (var search = new ManagementObjectSearcher(@"root\wmi", "SELECT InstanceName,CurrentBrightness FROM WmiMonitorBrightness WHERE Active=TRUE"))
        using (var rows = search.Get())
        {
            foreach (ManagementObject row in rows)
                using (row)
                    result[(string)row["InstanceName"]] = (byte)row["CurrentBrightness"];
        }

        return result;
    }

    static void Brightness(string instance, byte value)
    {
        using (var search = new ManagementObjectSearcher(@"root\wmi", "SELECT * FROM WmiMonitorBrightnessMethods WHERE Active=TRUE"))
        using (var rows = search.Get())
        {
            foreach (ManagementObject row in rows)
                using (row)
                {
                    if (!string.Equals((string)row["InstanceName"], instance, StringComparison.OrdinalIgnoreCase))
                        continue;
                    using (var args = row.GetMethodParameters("WmiSetBrightness"))
                    {
                        args["Timeout"] = 0u;
                        args["Brightness"] = value;
                        using (var result = row.InvokeMethod("WmiSetBrightness", args, null))
                            if (Convert.ToUInt32(result["ReturnValue"]) != 0)
                                throw new IOException("驱动未能调节屏幕亮度。");
                    }

                    return;
                }
        }

        throw new IOException("找不到支持亮度调节的原显示器。");
    }

    public static void PlanBrightness(Dictionary<string, byte> target, Dictionary<string, byte> old, List<Change> changes)
    {
        foreach (var item in target)
        {
            byte from;
            if (item.Value > 100 || !old.TryGetValue(item.Key, out from))
                throw new IOException("无法匹配方案中的亮度设备。");
            if (from != item.Value)
                changes.Add(new Change("屏幕亮度", () => Brightness(item.Key, item.Value), () => Brightness(item.Key, from)));
        }
    }

    public static bool Keep()
    {
        using (var f = UI.Window("确认显示效果", 380, 160))
        using (var timer = new Timer
        {
            Interval = 250
        }

        )
        {
            UI.Fixed(f);
            f.TopMost = true;
            f.StartPosition = FormStartPosition.CenterScreen;
            var label = UI.Label("", 20, 14, 345, 56);
            var until = DateTime.UtcNow.AddSeconds(15);
            Action tick = () =>
            {
                int sec = (int)Math.Ceiling((until - DateTime.UtcNow).TotalSeconds);
                label.Text = "保留当前显示效果吗？\r\n" + sec + " 秒后将恢复切换前的方案。";
                if (sec <= 0)
                    f.Close();
            };
            f.Controls.AddRange(new Control[] { label, UI.Button("恢复原方案", 22, 95, 138, () => f.Close()), UI.Button("保留", 222, 95, 137, () => f.DialogResult = DialogResult.OK) });
            timer.Tick += (s, e) => tick();
            tick();
            timer.Start();
            return f.ShowDialog() == DialogResult.OK;
        }
    }
}