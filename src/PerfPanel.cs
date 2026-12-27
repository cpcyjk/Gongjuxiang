using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Forms;
using System.Collections.Generic;

static class PerfPanel
{
    internal static void Show(Form owner,PerfHost host)
    {
        var prior=Application.OpenForms.Cast<Form>().FirstOrDefault(x=>x.Name=="MonitorPanel");
        if(prior!=null){prior.Activate();return;}
        using(var dialog=new Editor(host))dialog.Display(owner);
    }
    sealed class Preview:Control
    {
        internal PerfConfig Config;
        internal PerfReport Report=new PerfReport();
        internal Preview(){DoubleBuffered=true;}
        protected override void OnPaint(PaintEventArgs e)
        {
            var g=e.Graphics;var c=Config;
            g.Clear(Theme.Inset);
            int grid=LogicalToDeviceUnits(14);
            using(var dot=new SolidBrush(Theme.Line))
                for(int x=grid/2;x<Width;x+=grid)
                for(int y=grid/2;y<Height;y+=grid)g.FillEllipse(dot,x,y,2,2);
            if(c==null)return;
            float scale=DeviceDpi/96f;
            var size=Hud.Measure(c,scale);
            float k=Math.Min(1f,Math.Min((Width-24f)/size.Width,(Height-20f)/size.Height));
            if(k<=0)return;
            int w=(int)(k*size.Width),h=(int)(k*size.Height);
            int dx=Math.Min(Width-w,LogicalToDeviceUnits(c.X)),dy=Math.Min(Height-h,LogicalToDeviceUnits(c.Y));
            var rect=new Rectangle((c.Corner&1)==0?dx:Width-w-dx,c.Corner<2?dy:Height-h-dy,w,h);
            using(var bitmap=new Bitmap(size.Width,size.Height))
            using(var attrs=new ImageAttributes())
            {
                using(var gfx=Graphics.FromImage(bitmap))Hud.Draw(gfx,new Rectangle(Point.Empty,size),c,Report,scale);
                attrs.SetColorMatrix(new ColorMatrix{Matrix33=c.Alpha/100f});
                g.DrawImage(bitmap,rect,0,0,size.Width,size.Height,GraphicsUnit.Pixel,attrs);
            }
        }
    }
    sealed class Editor:IDisposable
    {
        readonly PerfHost host;
        readonly Form f=UI.Window("性能监测",832,580);
        readonly Timer timer=new Timer{Interval=500};
        readonly PerfConfig draft;
        readonly Preview view=new Preview();
        readonly MonoCheckedList metrics=new MonoCheckedList{CheckOnClick=true,IntegralHeight=false};
        readonly MonoCheckBox enabled=new MonoCheckBox{Text="启用性能监测"};
        readonly Panel[] pages=new Panel[4];
        readonly Button[] tabs=new Button[4];
        readonly ListBox rules=new ListBox{IntegralHeight=false,HorizontalScrollbar=true};
        readonly Label state=AccessUI.Note("",25,67,500,32);
        readonly Label saveState=AccessUI.Note("",26,510,524,41);
        readonly TextBox diagnosis=new TextBox{ReadOnly=true,Multiline=true,WordWrap=true,ScrollBars=ScrollBars.Vertical};
        readonly List<Rule> paths=new List<Rule>();
        Button auth;
        int selected;
        bool populating;
        sealed class Rule
        {
            internal bool allow,fit; internal string path;
            public override string ToString(){return (fit?"无边框　":allow?"包含　":"排除　")+path;}
        }
        public Editor(PerfHost h)
        {
            host=h;draft=PerfConfig.Decode<PerfConfig>(PerfConfig.Encode(host.Config));
            f.Name="MonitorPanel";UI.Fixed(f);f.AutoScroll=true;
            f.Controls.Add(UI.Label("性能监测",23,13,370,52,20));
            f.Controls.Add(state);
            enabled.Checked=draft.Enabled;
            enabled.Bounds=new Rectangle(622,26,188,44);
            f.Controls.Add(enabled);
            enabled.CheckedChanged+=(s,e)=>saveState.Text=enabled.Checked?"保存后开始采样。关闭主窗口可在托盘继续运行。":"保存后关闭悬浮窗和全部采样进程。";
            string[] titles={"悬浮窗","游戏识别","传感器诊断","显示模式"};
            for(int i=0;i<4;i++)
            {
                int j=i;
                tabs[i]=UI.Button(titles[i],25+i*137,111,131,()=>Select(j));
                var page=new Panel{Bounds=new Rectangle(24,163,784,326),Visible=i==0};
                pages[i]=page; f.Controls.Add(tabs[i]);f.Controls.Add(page);
            }
            Options(pages[0]);Rules(pages[1]);Health(pages[2]);Modes(pages[3]);
            var close=AccessUI.Cancel(f,560,513,106);close.Text="关闭";
            var save=UI.Button("保存设置",678,513,130,Save);
            f.Controls.AddRange(new Control[]{saveState,close,save});
            saveState.Text="可在「显示模式」测试悬浮窗，在「游戏识别」设置无边框。";
            f.Shown+=(s,e)=>{
                Select(0);Refresh();
                var area=Screen.FromControl(f).WorkingArea;
                if(f.Height>area.Height||f.Width>area.Width)
                {
                    f.Size=new Size(Math.Min(area.Width,f.Width+SystemInformation.VerticalScrollBarWidth),Math.Min(area.Height,f.Height));
                    f.Location=new Point(area.Left+(area.Width-f.Width)/2,area.Top+(area.Height-f.Height)/2);
                }
                timer.Start();
            };
            timer.Tick+=(s,e)=>Refresh();
        }
        void Select(int index)
        {
            selected=index;
            for(int i=0;i<4;i++){pages[i].Visible=i==index;tabs[i].Tag=i==index?"active":"secondary";}
            Theme.Apply(f);Refresh();
        }
        void Save()
        {
            draft.Enabled=enabled.Checked;
            draft.Include=paths.Where(a=>a.allow).Select(a=>a.path).ToArray();
            draft.Exclude=paths.Where(a=>!a.allow).Select(a=>a.path).ToArray();
            draft.Borderless=paths.Where(a=>a.allow&&a.fit).Select(a=>a.path).ToArray();
            draft.Validate();
            bool changed=PerfConfig.Encode(host.Config)!=PerfConfig.Encode(draft);
            if(changed||host.Fault!=""||host.Config.Enabled && host.WorkerId==0)
                host.Apply(PerfConfig.Decode<PerfConfig>(PerfConfig.Encode(draft)));
            else draft.Save();
            saveState.Text=draft.Enabled?"已保存。可在「传感器诊断」中查看帧率权限。":"已保存，性能监测已关闭。";
            Refresh();
        }
        void Options(Panel page)
        {
            page.Controls.Add(UI.Label("显示项目",0,0,143,30,11));
            metrics.Bounds=new Rectangle(1,39,189,235);page.Controls.Add(metrics);
            LoadMetrics(0);
            metrics.ItemCheck+=(s,e)=>{
                if(!populating){draft.Show[draft.Order[e.Index]]=e.NewValue==CheckState.Checked;view.Invalidate();}
            };
            page.Controls.Add(AccessUI.Light("上移",1,284,89,()=>Move(-1)));
            page.Controls.Add(AccessUI.Light("下移",100,284,90,()=>Move(1)));
            page.Controls.Add(UI.Label("位置与样式",214,0,190,30,11));
            view.Config=draft;view.Bounds=new Rectangle(479,39,304,232);
            page.Controls.Add(UI.Label("实时预览",478,0,220,30,11));
            page.Controls.Add(view);
            var clear=new MonoCheckBox{Text="透明背景",Checked=draft.TransparentBackground,Bounds=new Rectangle(479,281,152,42)};
            page.Controls.Add(clear);
            var outline=new MonoCheckBox{Text="文字描边",Checked=draft.TextOutline,Enabled=clear.Checked,Bounds=new Rectangle(636,281,145,42)};
            page.Controls.Add(outline);
            outline.CheckedChanged+=(s,e)=>{
                draft.TextOutline=outline.Checked;
                view.Invalidate();
                saveState.Text=outline.Checked?"已开启文字描边。请保存设置。":"透明背景下只显示文字和数值。请保存设置。";
            };
            clear.CheckedChanged+=(s,e)=>outline.Enabled=clear.Checked;
            Combo(page,"停靠",40,PerfConfig.Corners,draft.Corner,i=>draft.Corner=i);
            Combo(page,"刷新",80,new[]{"0.5 秒","1 秒","1.5 秒","2 秒"},draft.Refresh/500-1,i=>draft.Refresh=(i+1)*500);
            Num(page,"字号",120,9,26,draft.Size,n=>draft.Size=n);
            Num(page,"不透明度 %",160,25,100,draft.Alpha,n=>draft.Alpha=n);
            Num(page,"水平边距",200,0,500,draft.X,n=>draft.X=n);
            Num(page,"垂直边距",240,0,500,draft.Y,n=>draft.Y=n);
            for(int i=0;i<2;i++)
            {
                bool ink=i==0;
                var btn=AccessUI.Light(ink?"文字色":"背景色",216+i*125,284,117,()=>{
                    using(var choose=new ColorDialog{FullOpen=true,Color=PerfConfig.ColorOf(ink?draft.Ink:draft.Paper)})
                    {
                        if(choose.ShowDialog(f)!=DialogResult.OK)return;
                        if(ink)draft.Ink=choose.Color.ToArgb()&0xffffff;else draft.Paper=choose.Color.ToArgb()&0xffffff;
                        view.Invalidate();
                    }
                });
                if(!ink){
                    btn.Enabled=!clear.Checked;
                    clear.CheckedChanged+=(s,e)=>{
                        draft.TransparentBackground=clear.Checked;
                        btn.Enabled=!clear.Checked;
                        view.Invalidate();
                        saveState.Text=clear.Checked?"可取消「文字描边」，仅保留文字和数值。":"已恢复原有背景色。请保存设置。";
                    };
                }
                page.Controls.Add(btn);
            }
        }
        void Num(Panel p,string name,int y,int low,int high,int initial,Action<int> set)
        {
            p.Controls.Add(UI.Label(name,215,y,111,31));
            var n=new NumericUpDown{Minimum=low,Maximum=high,Value=initial,Bounds=new Rectangle(332,y+2,126,28),BorderStyle=BorderStyle.FixedSingle};
            n.ValueChanged+=(s,e)=>{set((int)n.Value);view.Invalidate();};
            p.Controls.Add(n);
        }
        void Combo(Panel p,string name,int y,string[] items,int initial,Action<int> set)
        {
            p.Controls.Add(UI.Label(name,215,y,108,31));
            var combo=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Bounds=new Rectangle(332,y+1,126,32)};
            combo.FlatStyle=FlatStyle.Flat;
            combo.DrawMode=DrawMode.OwnerDrawFixed;
            combo.DrawItem+=(sender,e)=>{
                if(e.Index<0)return;
                bool hilite=(e.State&DrawItemState.Selected)!=0 && combo.DroppedDown;
                using(var fill=new SolidBrush(hilite?Theme.Primary:Theme.Surface))e.Graphics.FillRectangle(fill,e.Bounds);
                TextRenderer.DrawText(e.Graphics,items[e.Index],combo.Font,e.Bounds,hilite?Theme.OnPrimary:Theme.Text,TextFormatFlags.VerticalCenter|TextFormatFlags.Left);
            };
            combo.Items.AddRange(items);combo.SelectedIndex=initial;
            combo.SelectedIndexChanged+=(s,e)=>{set(combo.SelectedIndex);view.Invalidate();};
            p.Controls.Add(combo);
        }
        void LoadMetrics(int i)
        {
            populating=true;metrics.BeginUpdate();metrics.Items.Clear();
            foreach(var id in draft.Order)metrics.Items.Add(PerfConfig.Names[id],draft.Show[id]);
            metrics.SelectedIndex=i;metrics.EndUpdate();populating=false;view.Invalidate();
        }
        void Move(int offset)
        {
            int i=metrics.SelectedIndex,k=i+offset;
            if(i<0||k<0||k>=9)return;
            var a=draft.Order[i];draft.Order[i]=draft.Order[k];draft.Order[k]=a;LoadMetrics(k);
        }
        void Rules(Panel p)
        {
            p.Controls.Add(UI.Label("自动识别前台游戏",0,0,620,32,12));
            p.Controls.Add(AccessUI.Note("选中已包含的游戏，点「切换自动无边框」并保存。请先在游戏中关闭全屏。再次点击可取消适配。",1,36,775,45));
            rules.Bounds=new Rectangle(1,92,781,170);p.Controls.Add(rules);
            paths.AddRange(draft.Include.Select(x=>new Rule{path=x,allow=true,fit=draft.Expand(x)}));
            paths.AddRange(draft.Exclude.Select(x=>new Rule{path=x,allow=false}));
            foreach(var r in paths)rules.Items.Add(r);
            p.Controls.Add(AccessUI.Light("添加包含",1,284,130,()=>AddRule(true)));
            p.Controls.Add(AccessUI.Light("添加排除",141,284,130,()=>AddRule(false)));
            p.Controls.Add(AccessUI.Light("切换自动无边框",285,284,182,()=>{
                int i=rules.SelectedIndex;
                if(i<0||!paths[i].allow){saveState.Text="请先选中一条包含规则。";return;}
                paths[i].fit=!paths[i].fit;rules.Items[i]=paths[i];
                saveState.Text=paths[i].fit?"保存后，该游戏的普通窗口将自动铺满屏幕。":"保存后恢复标准窗口。";
            }));
            p.Controls.Add(AccessUI.Light("移除选中规则",624,284,158,()=>{
                int i=rules.SelectedIndex;if(i>=0){paths.RemoveAt(i);rules.Items.RemoveAt(i);}
            }));
        }
        void AddRule(bool allow)
        {
            using(var picker=new OpenFileDialog{Title=allow?"选择要包含的游戏":"选择要排除的程序",Filter="本机应用 (*.exe)|*.exe",RestoreDirectory=true})
            {
                if(picker.ShowDialog(f)!=DialogResult.OK)return;
                SafeStore.LocalPath(picker.FileName);
                if(!PerfConfig.LocalExe(picker.FileName))throw new IOException("请选择本机的 EXE 文件。");
                int prior=paths.FindIndex(q=>string.Equals(q.path,picker.FileName,StringComparison.OrdinalIgnoreCase));
                if(prior>=0){paths.RemoveAt(prior);rules.Items.RemoveAt(prior);}
                var r=new Rule{allow=allow,path=picker.FileName};paths.Add(r);rules.SelectedIndex=rules.Items.Add(r);
            }
        }
        PerfOverlay testHud;
        long testStart;
        readonly Label info=AccessUI.Note("",2,213,770,55);
        void Modes(Panel p)
        {
            p.Controls.Add(UI.Label("显示范围",1,0,260,34,12));
            var mode=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Bounds=new Rectangle(1,42,300,36)};
            mode.Items.AddRange(new[]{"自动识别游戏","仅包含的游戏","始终显示（含桌面）"});
            mode.SelectedIndex=draft.DisplayMode;
            mode.SelectedIndexChanged+=(s,e)=>draft.DisplayMode=mode.SelectedIndex;
            p.Controls.Add(mode);
            p.Controls.Add(AccessUI.Note("自动识别结合帧提交与 3D 活动。仅包含模式只看「游戏识别」中的包含规则。始终显示会在普通桌面上显示硬件读数。",1,89,770,53));
            p.Controls.Add(AccessUI.Note("土豆兄弟：在游戏中关闭全屏，在「游戏识别」选中 Brotato.exe，切换自动无边框并保存。关闭监测或取消该规则可还原窗口。",1,151,770,58));
            p.Controls.Add(info);
            p.Controls.Add(AccessUI.Light("测试显示 5 秒",1,282,180,()=>{
                if(testHud!=null)testHud.Dispose();
                testHud=new PerfOverlay(draft);
                var preview=new PerfReport{Values=new[]{"60","16.7 ms","55","32%","52 °C","46%","60 °C","8/16 GiB","2/8 GiB"}};
                testHud.Place(f.Handle,Screen.FromControl(f).Bounds,preview);
                testStart=System.Diagnostics.Stopwatch.GetTimestamp();
            }));
            p.Controls.Add(AccessUI.Note("测试显示示例读数，不启动采样。",198,278,555,45));
        }
        void Health(Panel p)
        {
            p.Controls.Add(UI.Label("采样状态",0,0,552,34,12));
            diagnosis.Bounds=new Rectangle(1,46,781,172);
            p.Controls.Add(diagnosis);
            p.Controls.Add(AccessUI.Note("没有帧跟踪权限时仅显示硬件数据。可单独授权本次 DXGI 读取，本次授权随采样进程结束而失效。",0,223,780,45));
            auth=AccessUI.Light("本次授权读取帧率…",1,284,204,()=>{
                if(Notice.Show(f,"将请求 Windows 授权。独立读帧进程只跟踪前台目标的 DXGI 提交。不会修改账户权限、安装服务或保存密码。继续吗？",
                  "授权帧率采样",MessageBoxButtons.OKCancel,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.OK)host.Authorize();
            });
            p.Controls.Add(auth);
            p.Controls.Add(AccessUI.Note("普通用户已具备权限时，无需额外授权。",215,280,550,44));
        }
        void Refresh()
        {
            if(testHud!=null && (PerfWorker.Age(testStart)>=5000||GameWindow.GetForegroundWindow()!=f.Handle)){testHud.Dispose();testHud=null;}
            string text=host.Status;
            state.Text="●  "+text;
            var v=host.Last;
            if(PerfWorker.Age(host.LastAt)>3200)v=new PerfReport();
            if(view.Report!=v){view.Report=v;view.Invalidate();}
            auth.Enabled=host.Config.Enabled&&host.LastAt!=0&&!v.Trace.Contains("已获")&&!v.Trace.Contains("等待 Windows")&&!v.Trace.Contains("就绪")&&!v.Trace.Contains("已筛选");
            info.Text=String.IsNullOrEmpty(v.DisplayInfo)?"独占全屏可能遮挡悬浮窗。自动无边框只调整已指定的窗口。":v.DisplayInfo;
            if(selected!=2)return;
            var a=v.Values;
            string details=
              "帧率　"+v.Trace+"　·　5 秒窗口，1% Low 需 100 个帧间隔\r\n"+
              "处理器　"+a[3]+"　"+a[4]+"　"+v.Heat+"\r\n"+
              "显卡　"+v.Gpu+"　"+a[5]+"　"+a[6]+"\r\n"+
              "内存　"+a[7]+"　　 显存　"+a[8]+"\r\n"+
              "最近提示　"+(host.Fault!=""?host.Fault:v.Issue!=""?v.Issue:"无")+
              (host.Config.Enabled && (a[5]=="—"||a[6]=="—"||a[8]=="—")?"\r\n缺失的显卡项目未由当前驱动或计数器提供。":"");
            if(diagnosis.Text!=details)diagnosis.Text=details;
        }
        public void Display(Form owner){if(owner.Visible)f.ShowDialog(owner);else f.ShowDialog();}
        public void Dispose(){timer.Dispose();if(testHud!=null)testHud.Dispose();f.Dispose();}
    }
}
