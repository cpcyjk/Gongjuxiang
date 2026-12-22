using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

class PowerOption
{
    public Guid Group, Setting;
    public string Category, Label;
    public uint? AC, DC;
}

class PowerProfile
{
    public Guid Scheme;
    public string Name;
    public List<PowerOption> Options = new List<PowerOption>();
    public int Unreadable;
    const string Dll = "powrprof.dll";
    [DllImport(Dll)]
    static extern uint PowerGetActiveScheme(IntPtr root, out IntPtr scheme);
    [DllImport("kernel32.dll")]
    static extern IntPtr LocalFree(IntPtr memory);
    [DllImport(Dll)]
    static extern uint PowerEnumerate(IntPtr root, ref Guid scheme, IntPtr group, int accessor, uint index, out Guid id, ref uint size);
    [DllImport(Dll)]
    static extern uint PowerReadACValueIndex(IntPtr root, ref Guid scheme, ref Guid group, ref Guid setting, out uint value);
    [DllImport(Dll)]
    static extern uint PowerReadDCValueIndex(IntPtr root, ref Guid scheme, ref Guid group, ref Guid setting, out uint value);
    [DllImport(Dll)]
    static extern uint PowerWriteACValueIndex(IntPtr root, ref Guid scheme, ref Guid group, ref Guid setting, uint value);
    [DllImport(Dll)]
    static extern uint PowerWriteDCValueIndex(IntPtr root, ref Guid scheme, ref Guid group, ref Guid setting, uint value);
    [DllImport(Dll)]
    static extern uint PowerSetActiveScheme(IntPtr root, ref Guid scheme);
    [DllImport(Dll)]
    static extern uint PowerReadFriendlyName(IntPtr root, ref Guid scheme, IntPtr group, IntPtr setting, [Out] byte[] buffer, ref uint size);
    static void Check(uint code, string operation)
    {
        if (code != 0)
            throw new IOException(operation + "：" + new Win32Exception((int)code).Message);
    }

    static Guid Active()
    {
        IntPtr ptr;
        Check(PowerGetActiveScheme(IntPtr.Zero, out ptr), "读取当前电源计划");
        try
        {
            return (Guid)Marshal.PtrToStructure(ptr, typeof(Guid));
        }
        finally
        {
            LocalFree(ptr);
        }
    }

    // Optional GUID pointers are required here because null and GUID_NULL have different meanings.
    sealed class OptionalGuid : IDisposable
    {
        public readonly IntPtr Ptr;
        public OptionalGuid(Guid? value)
        {
            if (!value.HasValue)
                return;
            Ptr = Marshal.AllocHGlobal(16);
            Marshal.StructureToPtr(value.Value, Ptr, false);
        }

        public void Dispose()
        {
            if (Ptr != IntPtr.Zero)
                Marshal.FreeHGlobal(Ptr);
        }
    }

    static string Friendly(Guid scheme, Guid? group, Guid? setting)
    {
        using (var g = new OptionalGuid(group))
        using (var s = new OptionalGuid(setting))
        {
            uint size = 0;
            PowerReadFriendlyName(IntPtr.Zero, ref scheme, g.Ptr, s.Ptr, null, ref size);
            if (size > 0 && size <= 32768)
            {
                byte[] buffer = new byte[size];
                if (PowerReadFriendlyName(IntPtr.Zero, ref scheme, g.Ptr, s.Ptr, buffer, ref size) == 0)
                    return Encoding.Unicode.GetString(buffer, 0, (int)size).TrimEnd('\0');
            }

            return (setting ?? group ?? scheme).ToString();
        }
    }

    static List<Guid> Enumerate(Guid scheme, Guid? group)
    {
        var ids = new List<Guid>();
        using (var g = new OptionalGuid(group))
        {
            for (uint i = 0;; ++i)
            {
                Guid id;
                uint size = 16;
                uint result = PowerEnumerate(IntPtr.Zero, ref scheme, g.Ptr, group.HasValue ? 18 : 17, i, out id, ref size);
                if (result == 259 || (group.HasValue && i == 0 && (result == 2 || result == 1168)))
                    break;
                Check(result, "枚举电源参数");
                ids.Add(id);
            }
        }

        return ids;
    }

    public static PowerProfile Capture()
    {
        Guid scheme = Active();
        var p = new PowerProfile
        {
            Scheme = scheme,
            Name = Friendly(scheme, null, null)
        };
        var groups = Enumerate(scheme, null);
        // Windows exposes a separate container for settings directly under the plan.
        groups.Add(new Guid("fea3413e-7e05-4911-9a71-700331f1c294"));
        foreach (var groupId in groups.Distinct())
        {
            Guid group = groupId;
            string category = Friendly(scheme, group, null);
            foreach (var settingId in Enumerate(scheme, group))
            {
                Guid setting = settingId;
                uint value;
                var o = new PowerOption
                {
                    Group = group,
                    Setting = setting,
                    Category = category,
                    Label = Friendly(scheme, group, setting)
                };
                if (PowerReadACValueIndex(IntPtr.Zero, ref scheme, ref group, ref setting, out value) == 0)
                    o.AC = value;
                if (PowerReadDCValueIndex(IntPtr.Zero, ref scheme, ref group, ref setting, out value) == 0)
                    o.DC = value;
                if (o.AC.HasValue || o.DC.HasValue)
                    p.Options.Add(o);
                if (!o.AC.HasValue || !o.DC.HasValue)
                    p.Unreadable++;
            }
        }

        if (p.Options.Count == 0 || Active() != scheme)
            throw new IOException("当前计划没有可读取的电源设置，或读取期间计划已改变。");
        return p;
    }

    static void Activate(Guid scheme)
    {
        if (Active() != scheme)
            throw new IOException("当前电源计划已被其他程序更改。");
        Check(PowerSetActiveScheme(IntPtr.Zero, ref scheme), "使电源参数生效");
    }

    static void Write(Guid scheme, PowerOption o, bool plugged, uint value)
    {
        var result = plugged ? PowerWriteACValueIndex(IntPtr.Zero, ref scheme, ref o.Group, ref o.Setting, value) : PowerWriteDCValueIndex(IntPtr.Zero, ref scheme, ref o.Group, ref o.Setting, value);
        Check(result, o.Label + (plugged ? "（接电）" : "（电池）"));
    }

    public void Plan(PowerProfile before, List<Change> changes)
    {
        var current = before.Options.ToDictionary(o => Tuple.Create(o.Group, o.Setting));
        var writes = new List<Change>();
        foreach (var o in Options)
        {
            PowerOption old;
            if (!current.TryGetValue(Tuple.Create(o.Group, o.Setting), out old))
                throw new IOException("当前计划缺少「" + o.Label + "」，无法完整切换。");
            foreach (bool plugged in new[]
            {
                true,
                false
            }

            )
            {
                uint? from = plugged ? old.AC : old.DC, to = plugged ? o.AC : o.DC;
                if (!to.HasValue || from == to)
                    continue;
                if (!from.HasValue)
                    throw new IOException("无法备份「" + o.Label + "」的当前值。");
                writes.Add(new Change(o.Label, () => Write(before.Scheme, o, plugged, to.Value), () => Write(before.Scheme, o, plugged, from.Value)));
            }
        }

        if (writes.Count == 0)
            return;
        // Undo runs in reverse. Broadcast the restored plan only after all restored values are written.
        changes.Add(new Change("电源计划", () =>
        {
            if (Active() != before.Scheme)
                throw new IOException("当前电源计划已改变。");
        }, () => Activate(before.Scheme)));
        changes.AddRange(writes);
        changes.Add(new Change("应用电源计划", () => Activate(before.Scheme), () =>
        {
        }));
    }
}