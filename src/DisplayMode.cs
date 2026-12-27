using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// No input simulation or code in the target. Only explicitly selected, windowed EXEs.
internal sealed class GameFit : IDisposable
{
    const int Style=-16,Frame=0x00c40000;
    const uint Flags=0x0034; // NOZORDER | NOACTIVATE | FRAMECHANGED
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out int id);
    [DllImport("user32.dll")] static extern int GetWindowLongW(IntPtr h,int index);
    [DllImport("user32.dll",SetLastError=true)] static extern int SetWindowLongW(IntPtr h,int index,int value);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h,int cmd);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h,out Rect r);
    [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int width,int height,uint flags);
    [DllImport("user32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)] static extern bool SetPropW(IntPtr h,string name,IntPtr value);
    [DllImport("user32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)] static extern IntPtr GetPropW(IntPtr h,string name);
    [DllImport("user32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)] static extern IntPtr RemovePropW(IntPtr h,string name);
    [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);
    [StructLayout(LayoutKind.Sequential)] struct Rect { public int L,T,R,B; }
    readonly string marker="Gx.Fit."+Guid.NewGuid().ToString("N");
    IntPtr window,blocked;
    int owner,original;
    [StructLayout(LayoutKind.Sequential)] struct Placement { public int length,flags,cmd,minX,minY,maxX,maxY;public Rect normal; }
    [DllImport("user32.dll")] static extern bool GetWindowPlacement(IntPtr h,ref Placement p);
    [DllImport("user32.dll")] static extern bool SetWindowPlacement(IntPtr h,ref Placement p);
    Placement placement;
    Rect saved;
    string exe;
    internal string Note="";
    internal static bool Exclusive(){
        int state;return SHQueryUserNotificationState(out state)==0 && state==3;
    }
    bool Owned(){
        int id;
        return window!=IntPtr.Zero && GetWindowThreadProcessId(window,out id)!=0 &&
            id==owner && GetPropW(window,marker)==new IntPtr(1);
    }
    internal void Restore(){
        if(Owned()){
            var h=window;
            int style=GetWindowLongW(h,Style);
            SetWindowLongW(h,Style,(style&~Frame)|(original&Frame));
            bool minimized=IsIconic(h);
            bool ok=SetWindowPos(h,IntPtr.Zero,saved.L,saved.T,saved.R-saved.L,saved.B-saved.T,Flags|(minimized?3u:0u));
            if(minimized){
                var now=new Placement{length=Marshal.SizeOf(typeof(Placement))};
                if(GetWindowPlacement(h,ref now)){now.normal=placement.normal;ok=SetWindowPlacement(h,ref now);}
            }
            if(!ok)Note="恢复窗口失败，请重新打开游戏。";
            RemovePropW(h,marker);
        }
        window=IntPtr.Zero;exe=null;
    }
    public void Dispose(){Restore();}
    internal void Reset(){blocked=IntPtr.Zero;Note="";}
    internal void Update(PerfConfig cfg,IntPtr h,int id,string path,bool exclusive){
        if(window!=IntPtr.Zero && (!Owned()||!cfg.Expand(exe)||cfg.Exclude.Length>0 && Array.Exists(cfg.Exclude,x=>String.Equals(x,exe,StringComparison.OrdinalIgnoreCase)))){
            Restore();Note="";
        }
        if(id<=0||h==IntPtr.Zero)return;
        if(exclusive){
            Note="检测到独占全屏。请在游戏内关闭全屏，再使用自动无边框。";
            return;
        }
        if(!cfg.Expand(path))return;
        if(window==h && Owned()){
            Rect r;var bounds=Screen.FromHandle(h).Bounds;
            if(GetWindowRect(h,out r) && (Math.Abs(r.L-bounds.Left)>2 || Math.Abs(r.T-bounds.Top)>2 ||
               Math.Abs(r.R-bounds.Right)>2 || Math.Abs(r.B-bounds.Bottom)>2 || (GetWindowLongW(h,Style)&Frame)!=0)){
                Restore();blocked=h;Note="游戏未接受全屏尺寸，已恢复标准窗口。";return;
            }
            Note="自动无边框已生效。";return;
        }
        if(h==blocked||GameWindow.GetForegroundWindow()!=h)return;
        FitWindow(h,id,path);
    }
    void FitWindow(IntPtr h,int id,string path){
        int actual;
        if(GetWindowThreadProcessId(h,out actual)==0||actual!=id||GetWindow(h,4)!=IntPtr.Zero||IsIconic(h))return;
        if(window!=IntPtr.Zero)Restore();
        var bounds=Screen.FromHandle(h).Bounds;
        Rect r;
        if(!GetWindowRect(h,out r))return;
        int style=GetWindowLongW(h,Style);
        if((style&0x40000000)!=0)return;
        if((style&Frame)==0 && r.L==bounds.Left && r.T==bounds.Top && r.R==bounds.Right && r.B==bounds.Bottom){
            Note="游戏已铺满屏幕，沿用原窗口。";return;
        }
        if(IsZoomed(h)){Note="请先将最大化游戏还原为普通窗口。";return;}
        placement=new Placement{length=Marshal.SizeOf(typeof(Placement))};
        if(!GetWindowPlacement(h,ref placement))return;
        if(!SetPropW(h,marker,new IntPtr(1))){blocked=h;Note="无法调整该窗口，已回退到标准悬浮窗。";return;}
        saved=r;original=style;window=h;owner=id;exe=path;
        if((style&Frame)!=0 && SetWindowLongW(h,Style,style&~Frame)==0 ||
           !SetWindowPos(h,IntPtr.Zero,bounds.X,bounds.Y,bounds.Width,bounds.Height,Flags)){
            Restore();blocked=h;Note="游戏拒绝调整，已回退到标准悬浮窗。";return;
        }
        Note="自动无边框已生效。";
    }
}
