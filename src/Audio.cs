using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Linq;

[ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
class Enumerator
{
}

[ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IEnum
{
    void EnumAudioEndpoints(int flow, int mask, out IDevices list);
    [PreserveSig]
    int GetDefaultAudioEndpoint(int flow, int role, out IDevice device);
    void GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IDevice device);
}

[ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IDevices
{
    void GetCount(out uint n);
    void Item(uint index, out IDevice d);
}

[ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IDevice
{
    void Activate(ref Guid iid, int clsctx, IntPtr args, [MarshalAs(UnmanagedType.IUnknown)] out object target);
    void OpenPropertyStore(int mode, out IProps store);
    void GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    void GetState(out int state);
}

[StructLayout(LayoutKind.Sequential)]
struct Key
{
    public Guid fmt;
    public uint pid;
    public Key(string g, uint i)
    {
        fmt = new Guid(g);
        pid = i;
    }
}

[StructLayout(LayoutKind.Explicit, Size = 24)]
struct Value
{
    [FieldOffset(0)]
    public ushort type;
    [FieldOffset(8)]
    public IntPtr ptr;
    [FieldOffset(8)]
    public uint number;
}

[ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IProps
{
    void GetCount(out uint n);
    void GetAt(uint i, out Key key);
    void GetValue(ref Key k, out Value val);
}

[ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IVolume
{
    void Register(IntPtr p);
    void Unregister(IntPtr p);
    void Channels(out uint n);
    void SetDb(float db, ref Guid c);
    void SetScalar(float v, ref Guid c);
    void GetDb(out float db);
    void GetScalar(out float v);
    void SetChDb(uint i, float v, ref Guid c);
    void SetChScalar(uint i, float v, ref Guid c);
    void GetChDb(uint i, out float v);
    void GetChScalar(uint i, out float v);
    void SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid c);
}

class Endpoint
{
    public string Id, Name;
    public override string ToString()
    {
        return Name;
    }
}

class Audio
{
    static Guid volume = typeof(IVolume).GUID;
    [DllImport("ole32.dll")]
    static extern int PropVariantClear(ref Value v);
    static void Release(object c)
    {
        if (c != null)
            Marshal.ReleaseComObject(c);
    }

    static string Id(IDevice d)
    {
        string id;
        d.GetId(out id);
        return id;
    }

    public static string Current()
    {
        var e = (IEnum)new Enumerator();
        try
        {
            IDevice d;
            int hr = e.GetDefaultAudioEndpoint(0, 1, out d);
            if (hr == unchecked((int)0x80070490))
                return null;
            Marshal.ThrowExceptionForHR(hr);
            try
            {
                return Id(d);
            }
            finally
            {
                Release(d);
            }
        }
        finally
        {
            Release(e);
        }
    }

    static object Prop(IDevice d, Key k)
    {
        IProps p;
        d.OpenPropertyStore(0, out p);
        try
        {
            Value v;
            p.GetValue(ref k, out v);
            try
            {
                if (v.type == 31)
                    return Marshal.PtrToStringUni(v.ptr);
                if (v.type == 19)
                    return v.number;
                return null;
            }
            finally
            {
                PropVariantClear(ref v);
            }
        }
        finally
        {
            Release(p);
        }
    }

    static string Name(IDevice d)
    {
        return (string)Prop(d, new Key("A45C254E-DF1C-4EFD-8020-67D146A850E0", 14)) ?? "播放设备";
    }

    public static string Name(string id)
    {
        var e = (IEnum)new Enumerator();
        try
        {
            IDevice d;
            e.GetDevice(id, out d);
            try
            {
                return Name(d);
            }
            finally
            {
                Release(d);
            }
        }
        finally
        {
            Release(e);
        }
    }

    public static List<Endpoint> Speakers()
    {
        var result = new List<Endpoint>();
        var e = (IEnum)new Enumerator();
        try
        {
            IDevices list;
            e.EnumAudioEndpoints(0, 1, out list);
            try
            {
                uint n;
                list.GetCount(out n);
                for (uint i = 0; i < n; i++)
                {
                    IDevice d;
                    list.Item(i, out d);
                    try
                    {
                        object form = Prop(d, new Key("1DA5D803-D492-4EDD-8C23-E0C0FFEE7F0E", 0));
                        if (object.Equals(form, (uint)1))
                            result.Add(new Endpoint { Id = Id(d), Name = Name(d) });
                    }
                    finally
                    {
                        Release(d);
                    }
                }
            }
            finally
            {
                Release(list);
            }
        }
        finally
        {
            Release(e);
        }

        return result;
    }

    static void WithVolume(string id, Action<IVolume> action)
    {
        var e = (IEnum)new Enumerator();
        try
        {
            IDevice d;
            e.GetDevice(id, out d);
            try
            {
                object o;
                d.Activate(ref volume, 23, IntPtr.Zero, out o);
                try
                {
                    action((IVolume)o);
                }
                finally
                {
                    Release(o);
                }
            }
            finally
            {
                Release(d);
            }
        }
        finally
        {
            Release(e);
        }
    }

    public static float Level(string id)
    {
        float level = 0;
        WithVolume(id, v => v.GetScalar(out level));
        return level;
    }

    public static void Mute(string id)
    {
        if (Current() != id)
            throw new Exception("输出设备已再次改变。");
        WithVolume(id, v =>
        {
            Guid g = Guid.Empty;
            v.SetMute(true, ref g);
        });
    }

    public static void Panel()
    {
        using (var f = UI.Window("扬声器音量", 460, 228))
        {
            UI.Fixed(f);
            var choices = Speakers();
            f.Controls.Add(UI.Label("直接调节选中的扬声器端点。", 20, 12, 426, 36));
            if (choices.Count == 0)
            {
                f.Controls.Add(UI.Label("驱动当前没有提供可独立调节的扬声器端点。", 20, 75, 425, 70));
                f.ShowDialog();
                return;
            }

            var note = UI.Label("", 20, 170, 420, 52, 9);
            note.Tag="muted";
            f.Controls.Add(note);
            var box = new MonoCombo
            {
                Left = 20,
                Top = 65,
                Width = 420,
                DropDownStyle = ComboBoxStyle.DropDownList,
                DataSource = choices
            };
            var track = new MonoVolume
            {
                Left = 16,
                Top = 124,
                Width = 325,
                Maximum = 100,
                TickStyle = TickStyle.None
            };
            var level = UI.Label("", 350, 120, 92, 40);
            Action refresh = () =>
            {
                note.Text = Current() == ((Endpoint)box.SelectedItem).Id ? "这是当前输出。如驱动合并了耳机和扬声器，此操作会同时影响耳机。" : "此调节保留当前输出设备。";
                float current = Level(((Endpoint)box.SelectedItem).Id);
                track.Value = (int)Math.Round(current * 100);
                level.Text = track.Value + " %";
            };
            track.Scroll += (s, e) => UI.Run(() =>
            {
                Guid g = Guid.Empty;
                int requested = track.Value;
                WithVolume(((Endpoint)box.SelectedItem).Id, v =>
                {
                    v.SetScalar(requested / 100f, ref g);
                    float actual;
                    v.GetScalar(out actual);
                    int confirmed = (int)Math.Round(actual * 100);
                    if (confirmed != requested)
                        track.Value = confirmed;
                    level.Text = confirmed + " %";
                });
            });
            box.SelectedIndexChanged += (s, e) =>
            {
                if (box.SelectedItem != null)
                    UI.Run(refresh);
            };
            f.Controls.AddRange(new Control[] { box, track, level });
            f.Shown += (s, e) => UI.Run(refresh);
            f.ShowDialog();
        }
    }
}

