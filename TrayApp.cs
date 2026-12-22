using System.Linq;
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

internal static class Program {
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

    [STAThread] static void Main(string[] args){
        try{
        bool quiet=Array.IndexOf(args,"--quiet")>=0;
        bool first;
        using(var mutex=new Mutex(true,@"Local\TrayGauge.Instance",out first))
        using(var show=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\TrayGauge.Show")){
            if(!first){if(!quiet)show.Set();return;}
            SetProcessDPIAware();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            using(var context=new TrayApp(show,quiet)) Application.Run(context);
        }
        }catch(Exception ex){
            try{System.IO.File.WriteAllText(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"启动错误.txt"),ex.ToString());}catch{}
        }
    }
}

internal sealed class TrayApp : ApplicationContext {
    readonly Dashboard panel=new Dashboard();
    readonly NotifyIcon tray;
    readonly ContextMenuStrip menu=new ContextMenuStrip();
    // Allow the tray button to receive the mouse-down that also deactivates the panel.
    readonly System.Windows.Forms.Timer dismissTimer=new System.Windows.Forms.Timer{Interval=180};
    readonly System.Windows.Forms.Timer batteryTimer=new System.Windows.Forms.Timer();
    readonly PollPlan plan=new PollPlan(new Preferences(System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"TrayGauge","preferences.xml")));
    bool editing;
    BatteryReader.Device pending;

    readonly RegisteredWaitHandle showWait;
    bool trayPressedWhileOpen;
    Icon current;
    bool polling, quitting;
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);

    internal TrayApp(EventWaitHandle show,bool quiet){
        // Create the UI handle even when the dashboard starts hidden.
        var panelHandle=panel.Handle;
        panel.FormClosing+=(s,e)=>{if(e.CloseReason==CloseReason.UserClosing){e.Cancel=true;panel.Hide();}};
        panel.Activated+=(s,e)=>dismissTimer.Stop();
        panel.Deactivate+=(s,e)=>{if(panel.Visible&&!quitting&&!editing)dismissTimer.Start();};
        dismissTimer.Tick+=(s,e)=>{
            dismissTimer.Stop();
            if(!editing&&panel.Visible&&!panel.ContainsFocus)panel.Hide();
        };
        panel.RefreshRequested+=(s,e)=>Refresh(true);
        batteryTimer.Tick+=(s,e)=>Refresh(false);
        panel.Configure+=Configure;
        panel.KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Escape)panel.Hide();};
        menu.Items.Add("查看电量",null,(s,e)=>ShowPanel());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("退出",null,(s,e)=>ExitThread());
        current=DrawIcon(null,false);
        tray=new NotifyIcon{Icon=current,Text="外设电量",ContextMenuStrip=menu,Visible=true};
        tray.MouseDown+=(s,e)=>{
            if(e.Button==MouseButtons.Left)trayPressedWhileOpen=panel.Visible;
        };
        tray.MouseClick+=(s,e)=>{
            if(e.Button!=MouseButtons.Left)return;
            bool shouldHide=trayPressedWhileOpen||panel.Visible;
            trayPressedWhileOpen=false;
            if(shouldHide)panel.Hide();else ShowPanel();
        };
        if(!quiet)ShowPanel();
        showWait=ThreadPool.RegisterWaitForSingleObject(show,(s,t)=>{
            if(!quitting&&panel.IsHandleCreated) try{panel.BeginInvoke(new Action(ShowPanel));}catch(InvalidOperationException){}
        },null,Timeout.Infinite,false);
        Refresh(false);
    }

    void ShowPanel(){
        if(quitting)return;
        dismissTimer.Stop();
        Rectangle area=Screen.FromPoint(Cursor.Position).WorkingArea;
        panel.Location=new Point(area.Right-panel.Width-14,area.Bottom-panel.Height-12);
        panel.Show();
        panel.Activate();
    }

    void Configure(BatteryReader.Device device){
        if(editing||quitting)return;
        if(polling){pending=device;return;}
        editing=true;
        batteryTimer.Stop();dismissTimer.Stop();
        try{
            using(var dialog=new DeviceSettings(device,plan.Settings)){
                var area=Screen.FromControl(panel).WorkingArea;
                dialog.Location=new Point(Math.Max(area.Left,panel.Right-dialog.Width),
                    Math.Max(area.Top,panel.Bottom-dialog.Height));
                dialog.ShowDialog(panel);
            }
        }finally{
            editing=false;
            if(!quitting){
                panel.Activate();
                Refresh(false);
            }
        }
    }

    async void Refresh(bool manual){
        if(polling||quitting||editing)return;
        batteryTimer.Stop();
        int delay=300000;
        polling=true;
        if(manual)panel.SetBusy(true);
        try{
            var peripherals=await Task.Run(()=>BatteryReader.Read(manual,plan));
            if(quitting)return;
            delay=plan.Delay(peripherals.Rows);
            if(plan.Settings.Invalid)peripherals.Errors++;
            panel.Apply(peripherals);
            var result=peripherals.Rows.Select(x=>x.Value).ToArray();
            var details=peripherals.Rows.Select((x,i)=>(string.IsNullOrEmpty(x.Alias)?x.Label:x.Alias)+" "+panel.Tooltip(i));
            string hint="外设电量 · "+string.Join(" · ",details);
            tray.Text=hint.Length>63?hint.Substring(0,62)+"…":hint;
            int? min=null;
            bool charging=false;
            foreach(var item in result) if(item!=null&&item.Level.HasValue){
                if(!min.HasValue||item.Level.Value<min.Value)min=item.Level;
                charging|=item.Charging;
            }
            Icon next=DrawIcon(min,charging);
            tray.Icon=next; current.Dispose(); current=next;
        } finally {
            polling=false;
            if(!quitting){
                if(manual)panel.SetBusy(false);
                batteryTimer.Interval=delay;
                batteryTimer.Start();
                var device=pending;pending=null;
                if(device!=null&&panel.Visible)Configure(device);
            }
        }
    }

    static Icon DrawIcon(int? level,bool charging){
        using(var bmp=new Bitmap(32,32))
        using(var g=Graphics.FromImage(bmp)){
            g.SmoothingMode=SmoothingMode.AntiAlias;
            Color color=charging?Color.FromArgb(106,220,192):level.HasValue&&level.Value<=20?Color.FromArgb(255,138,111):Color.FromArgb(241,235,214);
            using(var border=new Pen(color,2.4f))
            using(var fill=new SolidBrush(color)){
                g.DrawRectangle(border,3,8,23,16);
                g.FillRectangle(fill,27,12,3,8);
                if(level.HasValue)g.FillRectangle(fill,6,11,Math.Max(1,17*level.Value/100),10);
                else g.FillRectangle(fill,12,15,5,2);
            }
            IntPtr h=bmp.GetHicon();
            try{using(var raw=Icon.FromHandle(h))return (Icon)raw.Clone();}
            finally{DestroyIcon(h);}
        }
    }

    protected override void ExitThreadCore(){
        quitting=true;
        showWait.Unregister(null);
        dismissTimer.Stop(); dismissTimer.Dispose();
        batteryTimer.Dispose();
        tray.Visible=false; tray.Dispose(); current.Dispose();
        panel.Dispose(); menu.Dispose();
        base.ExitThreadCore();
    }
}

internal sealed class Dashboard : Form {
    static readonly Color Background=Color.FromArgb(18,20,23);
    static readonly Color Card=Color.FromArgb(28,31,36);
    static readonly Color TextMain=Color.FromArgb(245,246,240);
    static readonly Color Muted=Color.FromArgb(165,174,185);
    static readonly Color KeyboardColor=Color.FromArgb(138,221,200);
    readonly Font model=new Font("Microsoft YaHei UI",9.5f,FontStyle.Regular);
    readonly Font small=new Font("Microsoft YaHei UI",9);
    readonly Font value=new Font("Segoe UI",18,FontStyle.Bold);
    BatteryReader.Device[] devices=new BatteryReader.Device[0];
    BatteryReader.Reading[] latest=new BatteryReader.Reading[0];
    int?[] last=new int?[0];
    bool[] lastWasBand=new bool[0];
    static readonly string[] BandNames={"极低","低","中","高"};
    const int CardHeight=76, RowStep=CardHeight+9, FirstCard=50, Frame=FirstCard+7;
    static readonly Rectangle RefreshBox=new Rectangle(276,10,65,30);
    int firstRow,rowsPerPage=1;
    string empty="正在检测设备…",notice="";
    bool busy;
    internal event EventHandler RefreshRequested;
    internal event Action<BatteryReader.Device> Configure;
    int Hit(Point pos){
        int offset=pos.Y-FirstCard;
        if(offset<0||pos.X<17||pos.X>=341||offset%RowStep>=CardHeight)return -1;
        int row=offset/RowStep;
        return row<rowsPerPage&&firstRow+row<devices.Length?firstRow+row:-1;
    }

    const int DwmUseImmersiveDarkMode = 20;
    const int DwmBorderColor = 34;
    const int DwmCaptionColor = 35;
    const int DwmTextColor = 36;
    const int DwmWindowCornerPreference = 33;
    const int WS_EX_LAYERED=0x80000;
    const int ULW_ALPHA=2;
    [StructLayout(LayoutKind.Sequential)] struct Blend { public byte Op,Flags,Alpha,Format; }
    [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr hwnd,IntPtr screen,ref Point position,ref Size size,IntPtr memory,ref Point source,int key,ref Blend blend,int flags);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc,IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
    protected override CreateParams CreateParams { get { var p=base.CreateParams;p.ExStyle|=WS_EX_LAYERED;return p; } }

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    protected override void OnHandleCreated(EventArgs e){
        base.OnHandleCreated(e);
        int enabled=1;
        int background=ColorTranslator.ToWin32(Background);
        int foreground=ColorTranslator.ToWin32(TextMain);
        DwmSetWindowAttribute(Handle,DwmUseImmersiveDarkMode,ref enabled,sizeof(int));
        // The layered bitmap owns the rounded edge; suppress DWM's second outline.
        int noBorder=unchecked((int)0xFFFFFFFE);
        DwmSetWindowAttribute(Handle,DwmBorderColor,ref noBorder,sizeof(int));
        Render();
    }

    internal Dashboard(){
        Text="外设电量";
        ClientSize=new Size(358,Frame+RowStep);
        AutoScaleMode=AutoScaleMode.None;
        FormBorderStyle=FormBorderStyle.None;
        StartPosition=FormStartPosition.Manual;
        ShowInTaskbar=false;
        TopMost=true;
        BackColor=Background;
        KeyPreview=true;
        MouseMove+=(s,e)=>Cursor=Hit(e.Location)>=0||RefreshBox.Contains(e.Location)?Cursors.Hand:Cursors.Default;
        MouseClick+=(s,e)=>{
            if(e.Button!=MouseButtons.Left)return;
            if(busy)return;
            int hit=Hit(e.Location);
            if(hit>=0)Configure?.Invoke(devices[hit]);
            else if(RefreshBox.Contains(e.Location))RefreshRequested?.Invoke(this,EventArgs.Empty);
        };
        MouseWheel+=(s,e)=>{firstRow=Math.Max(0,Math.Min(devices.Length-rowsPerPage,firstRow-Math.Sign(e.Delta)));Render();};
        LocationChanged+=(s,e)=>Render();
        Shown+=(s,e)=>Render();
    }
    static Region RoundedRegion(Size size,int radius){
        int d=radius*2;
        var path=new GraphicsPath();
        path.AddArc(0,0,d,d,180,90);path.AddArc(size.Width-d,0,d,d,270,90);
        path.AddArc(size.Width-d,size.Height-d,d,d,0,90);path.AddArc(0,size.Height-d,d,d,90,90);
        path.CloseFigure();
        var region=new Region(path);path.Dispose();return region;
    }
    internal void Apply(BatteryReader.Batch batch){
        var old=devices;
        var values=last;
        var bands=lastWasBand;
        devices=batch.Rows.ToArray();
        int count=devices.Length;
        latest=new BatteryReader.Reading[count];
        last=new int?[count];
        lastWasBand=new bool[count];
        for(int i=0;i<count;i++){
            var item=devices[i];
            int prev=Array.FindIndex(old,x=>x.Key==item.Key);
            if(prev>=0){
                last[i]=values[prev];lastWasBand[i]=bands[prev];
                if(item.Keep){
                    item.Value=old[prev].Value;
                    item.Model=old[prev].Model;item.Brand=old[prev].Brand;
                }
            }
            latest[i]=item.Value;
            int? value=item.Value.Level??item.Value.BatteryBand;
            if(value.HasValue){
                last[i]=value;
                lastWasBand[i]=item.Value.BatteryBand.HasValue;
            }
        }
        empty=batch.Loaded==0?"未加载协议，请检查 protocols 目录":"未发现支持的设备";
        var area=Screen.FromControl(this).WorkingArea;
        rowsPerPage=Math.Max(1,(area.Height-Frame-24)/RowStep);
        firstRow=Math.Max(0,Math.Min(firstRow,count-rowsPerPage));
        notice=batch.Errors>0?"有 "+batch.Errors+" 项读取异常":count>rowsPerPage?"滚轮查看更多设备":"";
        int bottom=Bottom;
        Height=Frame+RowStep*Math.Max(1,Math.Min(count,rowsPerPage));
        if(Visible)Top=Math.Max(area.Top,bottom-Height);
        Render();
    }
    internal void SetBusy(bool b){busy=b;Render();}
    internal string Tooltip(int i){
        if(!last[i].HasValue)return "未读取";
        return DisplayValue(i)+(IsLive(i)?"":"（上次）");
    }
    bool IsLive(int i){
        return latest[i]!=null&&(latest[i].Level.HasValue||latest[i].BatteryBand.HasValue);
    }
    string DisplayValue(int i){
        if(!last[i].HasValue)return "—";
        return lastWasBand[i]?BandNames[last[i].Value]:last[i]+"%";
    }

    void Render(){
        if(!IsHandleCreated)return;
        using(var bmp=new Bitmap(Width,Height,System.Drawing.Imaging.PixelFormat.Format32bppArgb))
        using(var g=Graphics.FromImage(bmp)){
        g.SmoothingMode=SmoothingMode.AntiAlias;
        g.InterpolationMode=InterpolationMode.HighQualityBicubic;
        Round(g,new Rectangle(0,0,Width,Height),22,Color.FromArgb(224,18,20,23));
        Round(g,RefreshBox,9,Color.FromArgb(42,46,52));
        Draw(g,busy?"读取中":"刷新",small,busy?Muted:TextMain,RefreshBox,TextFormatFlags.HorizontalCenter);
        Draw(g,notice,small,Muted,new Rectangle(21,12,235,26));
        int row=0;
        for(int i=firstRow;i<Math.Min(latest.Length,firstRow+rowsPerPage);i++){
            var info=devices[i];
            string kind=DeviceIcons.Kind(info.Icon,info.Label);
            Device(g,i,FirstCard+RowStep*row++,info.Title,DeviceIcons.Accent(kind),kind);
        }
        if(row==0)Draw(g,busy?"正在检测设备…":empty,model,Muted,new Rectangle(16,FirstCard,326,CardHeight),TextFormatFlags.HorizontalCenter);
        IntPtr screen=IntPtr.Zero,dc=CreateCompatibleDC(screen),hbitmap=bmp.GetHbitmap(Color.FromArgb(0,0,0,0)),old=SelectObject(dc,hbitmap);
        try { var pos=Location;var size=Size;var source=new Point(0,0);var blend=new Blend{Op=0,Flags=0,Alpha=255,Format=1};
            if(!UpdateLayeredWindow(Handle,screen,ref pos,ref size,dc,ref source,0,ref blend,ULW_ALPHA))throw new System.ComponentModel.Win32Exception();
        } finally {SelectObject(dc,old);DeleteObject(hbitmap);DeleteDC(dc);}
        }
    }

    void Device(Graphics g,int i,int y,string name,Color accent,string kind){
        Round(g,new Rectangle(17,y,324,CardHeight),13,Card);
        bool live=IsLive(i);
        Color active=live?(last[i].Value<=(lastWasBand[i]?1:20)?Color.FromArgb(255,138,111):accent):Muted;
        DeviceIcons.Paint(g,kind,29,y+11,54,active);
        Draw(g,name,model,TextMain,new Rectangle(96,y+8,232,24));
        Draw(g,DisplayValue(i),value,active,new Rectangle(238,y+30,92,35),TextFormatFlags.Right);
        if(!live){
            Draw(g,latest[i].Status??"未读取",small,Muted,new Rectangle(96,y+36,144,24));
            return;
        }
        bool charging=latest[i].Charging;
        int width=charging?116:140;
        if(charging)DrawBolt(g,222,y+38);
        Color track=Color.FromArgb(56,62,72);
        if(lastWasBand[i]){
            int step=(width+4)/4;
            for(int j=0;j<4;j++)
                Round(g,new Rectangle(98+j*step,y+45,step-4,6),3,j<=last[i].Value?active:track);
        }else{
            Round(g,new Rectangle(98,y+45,width,6),3,track);
            if(last[i].Value>0)Round(g,new Rectangle(98,y+45,Math.Max(5,width*last[i].Value/100),6),3,active);
        }
    }
    static void DrawBolt(Graphics g,int x,int y){
        using(var brush=new SolidBrush(KeyboardColor)){
            g.FillPolygon(brush,new[]{
                new Point(x+8,y),new Point(x,y+11),new Point(x+5,y+11),
                new Point(x+3,y+20),new Point(x+13,y+8),new Point(x+7,y+8)
            });
        }
    }

    static void Draw(Graphics g,string s,Font f,Color c,Rectangle bounds,TextFormatFlags a=TextFormatFlags.Left){
        using(var brush=new SolidBrush(c))using(var format=new StringFormat{Alignment=(a&TextFormatFlags.Right)!=0?StringAlignment.Far:(a&TextFormatFlags.HorizontalCenter)!=0?StringAlignment.Center:StringAlignment.Near,LineAlignment=StringAlignment.Center,Trimming=StringTrimming.EllipsisCharacter,FormatFlags=StringFormatFlags.NoWrap})g.DrawString(s,f,brush,bounds,format);
    }
    static void Round(Graphics g,Rectangle r,int rad,Color c){
        int d=Math.Min(rad*2,Math.Min(r.Width,r.Height));
        using(var path=new GraphicsPath())
        using(var b=new SolidBrush(c)){
            path.AddArc(r.Left,r.Top,d,d,180,90);path.AddArc(r.Right-d,r.Top,d,d,270,90);
            path.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);path.AddArc(r.Left,r.Bottom-d,d,d,90,90);
            path.CloseFigure();g.FillPath(b,path);
        }
    }
    protected override void Dispose(bool disposing){
        if(disposing){model.Dispose();small.Dispose();value.Dispose();}
        base.Dispose(disposing);
    }
}
