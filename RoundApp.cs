using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using System.Web.Script.Serialization;

internal sealed class RoundApp
{
    Window win;
    StackPanel main, rows;
    Grid root, overlay;
    Grid drawerLayers,secondaryMask;
    Grid drawer;
    StackPanel workspace;
    double baseH;
    int weekMask;
    readonly ScaleTransform workspaceScale=new ScaleTransform();
    bool fixedDrawerAnchor;
    Window drawerHost;
    bool drawerOnLeft;
    Border drawerSurface;
    DockPanel drawerContent;
    const double DrawerGap=8,DrawerPad=14;
    double foldedWidth,foldedHeight,shiftLeft,shiftTop;
    const double DrawerWidth=446;
    double expandedWidth,expandedHeight,drawerProgress,drawerLeft,drawerTop;
    EventHandler drawerFrame;
    bool drawerClosing;
    Button drawerButton, fold;
    TextBlock drawerNote;
    static readonly int[] planWidths={68,111,151,54};
    bool sortByTime,sortDescending;
    Button timeHeader,nextHeader;
    bool DrawerOpen{get{return drawer!=null&&drawer.Parent!=null;}}
    TextBlock duration, at, status, note, count;
    TextBox hours;
    Button start, save, cancel, edit, pause, delete;
    bool plansEnabled;
    readonly Slider[] sliders = new Slider[6];
    readonly TextBlock[] digits = new TextBlock[3];
    readonly RadioButton[] rules = new RadioButton[3], chips = new RadioButton[7];

    readonly int[] presets = {1,5,15,30,60,120,180};
    readonly string[] modes = {"仅一次","每天","每周"};
    readonly Stopwatch elapsed = new Stopwatch();
    readonly JavaScriptSerializer json = new JavaScriptSerializer();
    readonly DispatcherTimer tick = new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(200) };
    List<ScreenPlan> plans = new List<ScreenPlan>();
    string folder, file, editing, selected;
    DateTime date, previous;
    int limit;
    bool dark, simulation, syncing, locked;
    bool trayMode,closing;
    System.Windows.Forms.NotifyIcon tray;
    CheckBox idleSwitch;
    readonly Slider[] idleParts=new Slider[3];
    TextBlock idleValue;
    uint lastInput, lastPoll, armedAt;
    bool sampled, idleFired, idleDirty;
    readonly Stopwatch idleSave=new Stopwatch();
    [StructLayout(LayoutKind.Sequential)]
    struct LastInputInfo { public uint Size, Time; }
    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LastInputInfo info);
    [DllImport("user32")] static extern IntPtr SendMessageTimeout(IntPtr h,uint m,UIntPtr w,IntPtr l,uint flags,uint timeout,out UIntPtr result);

    [STAThread] static void Main(string[] args) {
        bool test = args.Contains("--simulate"), first;
        using(var signal=new System.Threading.EventWaitHandle(false,System.Threading.EventResetMode.AutoReset,"Local\\ScreenOff.Restore."+test))
        using(var mutex=new System.Threading.Mutex(true,"Local\\ScreenOff.PlanWindow."+test,out first)) {
            if(!first){signal.Set();foreach(var p in Process.GetProcesses().Where(p=>p.Id!=Process.GetCurrentProcess().Id && p.MainWindowTitle==(test?"息屏助手 · 测试":"息屏助手"))) {ShowWindow(p.MainWindowHandle,9);SetForegroundWindow(p.MainWindowHandle);break;}return;}
            var app=new Application(); var view=new RoundApp();view.Build(test);
            var wait=System.Threading.ThreadPool.RegisterWaitForSingleObject(signal,(s,t)=>app.Dispatcher.BeginInvoke(new Action(view.RestoreWindow)),null,-1,false);
            try{app.Run(view.win);}finally{wait.Unregister(null);}
        }
    }
    [DllImport("user32")] static extern bool ShowWindow(IntPtr h,int cmd);
    [DllImport("user32")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32")] static extern IntPtr SetCapture(IntPtr h);
    [DllImport("user32")] static extern bool ReleaseCapture();
    void Theme(bool night) {
        dark=night;
        string[] keys={"Base","Surface","Line","Ink","Mute","Accent","Active","ActiveInk","Panel"};
        string[] colors=night?new[]{"#202326","#303639","#465254","#F0F3F2","#B7C3C1","#94E5CD","#A4E7D2","#103D34","#282D30"}:
            new[]{"#F6F8F8","#E5EBEA","#BAC8C5","#172B27","#4E6660","#187562","#BAE9D8","#123F32","#EDF2F0"};
        for(int i=0;i<keys.Length;i++)win.Resources[keys[i]]=new SolidColorBrush((Color)ColorConverter.ConvertFromString(colors[i]));
    }
    void Feedback(string s){note.Text=s;drawerNote.Text=s;}
    void RestoreWindow(){
        if(closing)return;
        win.ShowInTaskbar=true;win.Show();win.WindowState=WindowState.Normal;win.Activate();
    }
    void HideToTray(){
        if(closing||!trayMode||win.WindowState!=WindowState.Minimized)return;
        win.ShowInTaskbar=false;win.Hide();
    }
    void BuildTray(){
        trayMode=File.Exists(Path.Combine(folder,"minimize-to-tray.flag"));
        var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("ScreenOff.ico");
        var icon=new System.Drawing.Icon(stream,16,16);
        stream.Position=0;
        win.Icon=System.Windows.Media.Imaging.BitmapFrame.Create(stream,System.Windows.Media.Imaging.BitmapCreateOptions.PreservePixelFormat,System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
        tray=new System.Windows.Forms.NotifyIcon{Icon=icon,Text=win.Title,Visible=trayMode};
        var menu=new System.Windows.Forms.ContextMenuStrip{ShowImageMargin=false};
        menu.Items.Add("打开主窗口",null,(s,e)=>RestoreWindow());
        menu.Items.Add("立即息屏",null,(s,e)=>{elapsed.Reset();EnableDuration(true);Sync();status.Text=Off();});
        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
        menu.Items.Add("退出",null,(s,e)=>win.Close());
        menu.Opening+=(s,e)=>{menu.BackColor=dark?System.Drawing.Color.FromArgb(40,45,48):System.Drawing.Color.WhiteSmoke;menu.ForeColor=dark?System.Drawing.Color.WhiteSmoke:System.Drawing.Color.Black;};
        tray.ContextMenuStrip=menu;tray.MouseClick+=(s,e)=>{if(e.Button==System.Windows.Forms.MouseButtons.Left)RestoreWindow();};
        win.StateChanged+=delegate{if(win.IsLoaded)HideToTray();};
        win.Loaded+=delegate{win.Dispatcher.BeginInvoke(new Action(HideToTray));};
        win.Closing+=delegate{closing=true;};
        win.Closed+=delegate{tray.Visible=false;tray.Dispose();menu.Dispose();icon.Dispose();stream.Dispose();};
    }
    const string RunKey=@"Software\Microsoft\Windows\CurrentVersion\Run", RunName="ScreenOffAssistant";
    bool LoginEnabled(){
        if(simulation)return File.Exists(Path.Combine(folder,"login-test.flag"));
        using(var k=Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKey))
            return k!=null && String.Equals(k.GetValue(RunName) as string,LoginCommand(),StringComparison.OrdinalIgnoreCase);
    }
    static string LoginCommand(){return "\""+Assembly.GetExecutingAssembly().Location+"\"";}
    void SetFlag(string name,bool on){
        string path=Path.Combine(folder,name);
        if(on){Directory.CreateDirectory(folder);File.WriteAllText(path,"1");}
        else if(File.Exists(path))File.Delete(path);
    }
    void BuildPlanSwitch(Grid header){
        const string flag="plans-paused.flag";
        plansEnabled=!File.Exists(Path.Combine(folder,flag));
        var toggle=Put(header,1,new CheckBox{IsChecked=plansEnabled,Content=plansEnabled?"已开启":"已暂停"});
        Name(toggle,"定时计划总开关");
        RoutedEventHandler changed=delegate{
            bool enabled=toggle.IsChecked==true;
            if(enabled==plansEnabled)return;
            try{SetFlag(flag,!enabled);plansEnabled=enabled;previous=DateTime.Now;}
            catch(Exception){toggle.IsChecked=plansEnabled;Feedback("总开关未保存，请重试");}
            toggle.Content=plansEnabled?"已开启":"已暂停";
        };toggle.Checked+=changed;toggle.Unchecked+=changed;
    }
    void SetLogin(bool on){
        if(simulation){SetFlag("login-test.flag",on);return;}
        using(var k=Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RunKey)){
            if(on)k.SetValue(RunName,LoginCommand(),Microsoft.Win32.RegistryValueKind.String);
            else if(String.Equals(k.GetValue(RunName) as string,LoginCommand(),StringComparison.OrdinalIgnoreCase))
                k.DeleteValue(RunName,false);
        }
    }
    void StartupDialog(){
        var pane=Dialog("启动设置");var message=Text("",12,"Mute");
        bool login=false,readable=true;
        try{login=LoginEnabled();}catch(Exception){readable=false;message.Text="无法读取当前用户启动项";}
        SettingRow(pane,"开机启动",login,SetLogin,message).IsEnabled=readable;
        SettingRow(pane,"启动后最小化",File.Exists(Path.Combine(folder,"start-minimized.flag")),
            on=>SetFlag("start-minimized.flag",on),message);
        SettingRow(pane,"最小化到托盘",trayMode,on=>{SetFlag("minimize-to-tray.flag",on);trayMode=on;tray.Visible=on;},message);
        pane.Children.Add(message);pane.Children.Add(Btn("完成",Dismiss));
    }
    CheckBox SettingRow(StackPanel pane,string title,bool initial,Action<bool> persist,TextBlock message){
        var r=Row(pane,45,0,88);Put(r,0,Text(title));var c=Put(r,1,new CheckBox{IsChecked=initial});
        Name(c,title+"开关");c.Content=initial?"已开启":"已关闭";bool reverting=false;
        RoutedEventHandler change=delegate{
            if(reverting)return;bool on=c.IsChecked==true;
            try{persist(on);message.Text="设置已保存";}
            catch(Exception){reverting=true;c.IsChecked=!on;reverting=false;message.Text="保存失败，设置未更改";}
            c.Content=c.IsChecked==true?"已开启":"已关闭";
        };c.Checked+=change;c.Unchecked+=change;return c;
    }
    static TextBlock Text(string s,double size=14,string color="Ink") {
        var t=new TextBlock{Text=s,FontSize=size,VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};
        t.SetResourceReference(TextBlock.ForegroundProperty,color);return t;
    }
    static TextBlock Clock(double size){var t=Text("",size,"Accent");t.FontFamily=new FontFamily("Consolas");t.FontWeight=FontWeights.Bold;return t;}
    static Grid Row(Panel parent,double height,params double[] widths){
        var g=new Grid{Height=height};foreach(var w in widths)g.ColumnDefinitions.Add(new ColumnDefinition{Width=w==0?new GridLength(1,GridUnitType.Star):new GridLength(w)});
        parent.Children.Add(g);return g;
    }
    static T Put<T>(Grid g,int col,T c) where T:UIElement {Grid.SetColumn(c,col);g.Children.Add(c);return c;}
    static Button Btn(string s,Action f){var b=new Button{Content=s};b.Click+=delegate{f();};return b;}
    static void Name(DependencyObject c,string s){AutomationProperties.SetName(c,s);}
    static Border Shell(UIElement child,double radius,string color,int pad=0){var b=new SoftUI.ContinuousBorder{Child=child,CornerRadius=new CornerRadius(radius),Padding=new Thickness(pad)};b.SetResourceReference(Border.BackgroundProperty,color);return b;}
    void Build(bool test) {
        simulation=test;
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Round.xaml"))win=(Window)XamlReader.Load(stream);
        win.Title=test?"息屏助手 · 测试":"息屏助手"; win.ResizeMode=ResizeMode.CanMinimize;
        double baseW=win.Width; baseH=win.Height;
        double minScale=Math.Max(win.MinWidth/baseW,win.MinHeight/baseH);
        double initialScale=Math.Min(1,Math.Min(SystemParameters.WorkArea.Width/baseW,SystemParameters.WorkArea.Height/baseH));
        minScale=Math.Min(minScale,initialScale);
        win.MinWidth=baseW*minScale;win.MinHeight=baseH*minScale;
        win.Width=baseW*initialScale;win.Height=baseH*initialScale;
        folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),test?"ScreenOff.Simulation":"ScreenOff");
        if(test && !String.IsNullOrEmpty(Environment.GetEnvironmentVariable("SCREENOFF_TEST_DIR")))folder=Environment.GetEnvironmentVariable("SCREENOFF_TEST_DIR");
        file=Path.Combine(folder,"plans.json");bool night=true;try{night=File.ReadAllText(Path.Combine(folder,"theme.txt")).Trim()!="light";}catch(IOException){}catch(UnauthorizedAccessException){}
        Theme(night);main=(StackPanel)win.FindName("Main");root=(Grid)win.FindName("Root");workspace=(StackPanel)win.FindName("Workspace");
        workspace.RenderTransform=workspaceScale;
        win.SizeChanged+=(s,e)=>{
            if(DrawerOpen)return;
            double scale=Math.Min(e.NewSize.Width/baseW,e.NewSize.Height/baseH);
            workspaceScale.ScaleX=workspaceScale.ScaleY=scale;
        };
        var title=Row(main,46,0,112,76,106,38,38);
        var brand=Put(title,0,Text("息屏助手",23));brand.FontWeight=FontWeights.Bold;
        title.Background=Brushes.Transparent; title.MouseLeftButtonDown+=(s,e)=>{if(e.Source==title||e.Source==brand)win.DragMove();};
        var sw=Put(title,3,new CheckBox{Content="深色模式",IsChecked=night});RoutedEventHandler switchTheme=delegate{Theme(sw.IsChecked==true);try{Directory.CreateDirectory(folder);File.WriteAllText(Path.Combine(folder,"theme.txt"),dark?"dark":"light");}catch(Exception ex){Feedback(ex.Message);}};sw.Checked+=switchTheme;sw.Unchecked+=switchTheme;
        Put(title,1,Btn("立即息屏",()=>{elapsed.Reset();EnableDuration(true);Sync();status.Text=Off();}));
        Put(title,2,Btn("设置",StartupDialog));
        var min=Put(title,4,Btn("−",()=>win.WindowState=WindowState.Minimized));min.Padding=new Thickness(0);Name(min,"最小化");
        var close=Put(title,5,Btn("×",()=>{if(trayMode)win.WindowState=WindowState.Minimized;else win.Close();}));close.Padding=new Thickness(0);Name(close,"关闭窗口");
        var zones=Row(main,288,430,12,0);zones.Margin=new Thickness(0,12,0,0);
        var timerPane=new StackPanel();var idlePane=new StackPanel();
        Put(zones,0,Shell(timerPane,18,"Panel",12));Put(zones,2,Shell(idlePane,18,"Panel",12));
        var header=Row(timerPane,39,0,140);Put(header,0,Text("倒计时息屏",18));status=Put(header,1,Text("未开始",13,"Mute"));status.TextAlignment=TextAlignment.Right;
        var quick=Row(timerPane,35,0,0,0,0,0,0,0);
        for(int i=0;i<presets.Length;i++){int n=presets[i];var b=chips[i]=Put(quick,i,new RadioButton{Content=n>=60?n/60+" 小时":n+" 分钟",GroupName="duration",Padding=new Thickness(3)});b.Checked+=delegate{if(start==null||Seconds()==n*60)return;hours.Text=(n/60).ToString();sliders[1].Value=n%60;sliders[2].Value=0;Sync();};}
        var dashboard=Row(timerPane,42,0);duration=Put(dashboard,0,Clock(29));
        var stack=new StackPanel();timerPane.Children.Add(stack);
        for(int i=0;i<3;i++){
            int k=i;var r=Row(stack,32,40,0,58);string label=new[]{"小时","分钟","秒"}[i];Put(r,0,Text(label,13,"Mute"));
            var bar=sliders[i]=Put(r,1,SliderFor("倒计时"+label,i==0?24:59,i==1?5:0));
            if(i==0){hours=Put(r,2,new TextBox{Text="0",MaxLength=4,TextAlignment=TextAlignment.Center,VerticalAlignment=VerticalAlignment.Center});Name(hours,"倒计时小时数");hours.GotKeyboardFocus+=delegate{hours.SelectAll();};}
            else digits[i]=Put(r,2,Clock(16));
            bar.ValueChanged+=delegate{if(syncing)return;if(k==0)hours.Text=((int)bar.Value).ToString();Sync();};
        }
        hours.TextChanged+=delegate{int v;if(Int32.TryParse(hours.Text,out v)&&v>=0&&v<=1440){syncing=true;sliders[0].Value=Math.Min(24,v);syncing=false;}Sync();};
        var commands=Row(timerPane,43,0);start=Put(commands,0,Btn("",StartStop));start.SetResourceReference(Control.BackgroundProperty,"Active");start.SetResourceReference(Control.ForegroundProperty,"ActiveInk");Sync();
        var planPane=new StackPanel();var planPanel=Shell(planPane,18,"Panel",12);
        planPanel.Margin=new Thickness(0,12,0,0);main.Children.Add(planPanel);
        BuildIdle(idlePane);
        var ph=Row(planPane,42,96,88,150,0,72,115);Put(ph,0,Text("定时计划",19));BuildPlanSwitch(ph);drawerButton=Put(ph,2,Btn("计划列表",()=>{if(DrawerOpen&&!drawerClosing)CloseDrawer();else OpenDrawer();}));Name(drawerButton,"计划列表");Put(ph,4,Text("执行时间",13,"Mute"));at=Put(ph,5,Clock(25));
        var initial=DateTime.Now.AddMinutes(5);date=initial.Date;
        for(int i=3;i<6;i++){string label=i==3?"小时":i==4?"分钟":"秒";var r=Row(planPane,30,52,0);Put(r,0,Text(label,13,"Mute"));sliders[i]=Put(r,1,SliderFor("计划"+label,i==3?23:59,i==3?initial.Hour:i==4?initial.Minute:0));sliders[i].ValueChanged+=delegate{TimePreview();};}TimePreview();
        var rr=Row(planPane,38,168,64,165,0,100,96);
        for(int k=0;k<3;k++){
            int mode=k;var option=rules[k]=Put(rr,k,new RadioButton{Content=modes[k],GroupName="repeat",Padding=new Thickness(5,4,5,4)});
            Name(option,modes[k]);option.Checked+=delegate{RuleChanged();};
            option.Click+=delegate{if(mode==0)Calendar(date);else if(mode==2)WeekPicker();};
        }
        save=Put(rr,4,Btn("添加计划",Save));cancel=Put(rr,5,Btn("取消编辑",EndEdit));cancel.Visibility=Visibility.Hidden;
        weekMask=1<<(int)DateTime.Today.DayOfWeek;rules[1].IsChecked=true;
        BuildDrawer();
        note=Text("",13,"Mute");
        note.Margin=new Thickness(planPanel.Padding.Left+rules[0].Margin.Left,6,32,0);
        main.Children.Add(note);
        try{if(File.Exists(file))plans=json.Deserialize<List<ScreenPlan>>(File.ReadAllText(file));if(plans==null||plans.Any(p=>p==null||p.Mode<0||p.Mode>2||p.Minute<0||p.Minute>=1440||p.Second<0||p.Second>59||p.DateTicks<0||p.DateTicks>DateTime.MaxValue.Date.Ticks||String.IsNullOrEmpty(p.Id))||plans.GroupBy(p=>p.Id).Any(g=>g.Count()>1))throw new InvalidDataException();}
        catch(Exception){plans=new List<ScreenPlan>();locked=true;save.IsEnabled=false;Feedback("无法读取计划，已保留原文件。");}
        BuildTray();
        if(File.Exists(Path.Combine(folder,"start-minimized.flag")))win.WindowState=WindowState.Minimized;
        Render();previous=DateTime.Now;tick.Tick+=delegate{PollIdle();Tick();};tick.Start();win.Closed+=delegate{tick.Stop();if(idleDirty)SaveIdle();};
        var grip=Text("◢",14,"Mute");grip.HorizontalAlignment=HorizontalAlignment.Right;grip.VerticalAlignment=VerticalAlignment.Bottom;grip.Cursor=Cursors.SizeNWSE;
        ((Grid)win.FindName("MainSurface")).Children.Add(grip);
        Name(grip,"等比缩放");
        grip.Width=32;grip.Height=30;grip.TextAlignment=TextAlignment.Right;
        grip.Margin=new Thickness(0,0,12,5);grip.Padding=new Thickness(0,8,1,0);grip.Background=Brushes.Transparent;
        Point origin=new Point();double originalScale=1,maxScale=1;bool dragging=false;
        win.SourceInitialized+=delegate {
            var source=(HwndSource)PresentationSource.FromVisual(win);
            source.AddHook(delegate(IntPtr hwnd,int msg,IntPtr wp,IntPtr lp,ref bool handled) {
                if(msg==0x215){dragging=false;return IntPtr.Zero;}
                if(msg!=0x201 && !(dragging && (msg==0x200 || msg==0x202)))return IntPtr.Zero;
                long packed=lp.ToInt64();
                var pt=source.CompositionTarget.TransformFromDevice.Transform(new Point((short)packed,(short)(packed>>16)));
                if(msg==0x201) {
                    var local=win.TranslatePoint(pt,grip);
                    if(overlay!=null || DrawerOpen || !new Rect(grip.RenderSize).Contains(local))return IntPtr.Zero;
                    origin=pt;originalScale=win.ActualWidth/baseW;
                    var dpi=source.CompositionTarget.TransformToDevice;
                    var area=System.Windows.Forms.Screen.FromHandle(hwnd).WorkingArea;
                    var anchor=win.PointToScreen(new Point());
                    maxScale=Math.Min((area.Right-anchor.X)/(baseW*dpi.M11),(area.Bottom-anchor.Y)/(baseH*dpi.M22));
                    SetCapture(hwnd);dragging=true;
                } else {
                    double dx=(pt.X-origin.X)/baseW,dy=(pt.Y-origin.Y)/baseH;
                    double scale=Math.Max(minScale,Math.Min(maxScale,originalScale+(Math.Abs(dx)>Math.Abs(dy)?dx:dy)));
                    win.Width=baseW*scale;win.Height=baseH*scale;
                    if(msg==0x202){dragging=false;ReleaseCapture();}
                }
                handled=true;return IntPtr.Zero;
            });
        };
        win.PreviewKeyDown+=(s,e)=>{if(e.Key!=Key.Escape)return;if(overlay!=null)Dismiss();else if(DrawerOpen)CloseDrawer();else return;e.Handled=true;};
    }
    static Slider SliderFor(string name,int max,int value){var s=new Slider{Minimum=0,Maximum=max,Value=value,IsSnapToTickEnabled=true,TickFrequency=1,SmallChange=1,VerticalAlignment=VerticalAlignment.Center,Height=26};Name(s,name);return s;}
    static string Fmt(int n){return String.Format("{0:00}:{1:00}:{2:00}",n/3600,n/60%60,n%60);}
    int Seconds(){int h;return Int32.TryParse(hours.Text,out h)&&h>=0&&h<=1440?h*3600+(int)sliders[1].Value*60+(int)sliders[2].Value:-1;}
    void Sync(){if(start==null)return;int n=Seconds();if(!elapsed.IsRunning){duration.Text=n<0?"--:--:--":Fmt(n);string[] units={n>=3600?n/3600+" 小时":"",n/60%60>0?n/60%60+" 分钟":"",n%60>0?n%60+" 秒":""};start.Content=n<0?"小时范围：0 至 1440":n==0?"开始倒计时":"开始 "+String.Join(" ",units.Where(x=>x!=""))+"倒计时";start.IsEnabled=n>0;}for(int i=0;i<7;i++)chips[i].IsChecked=n==presets[i]*60;for(int i=1;i<=2;i++)digits[i].Text=((int)sliders[i].Value).ToString("00");}
    void EnableDuration(bool b){hours.IsEnabled=b;foreach(var s in sliders.Take(3))s.IsEnabled=b;foreach(var c in chips)c.IsEnabled=b;}
    void StartStop(){if(elapsed.IsRunning){elapsed.Reset();EnableDuration(true);Sync();status.Text="倒计时已取消";return;}limit=Seconds();if(limit<=0)return;elapsed.Restart();EnableDuration(false);start.Content="取消倒计时";status.Text="倒计时运行中";}
    string Off(){
        UIntPtr result;
        if(!simulation && SendMessageTimeout(new WindowInteropHelper(win).Handle,0x112,new UIntPtr(0xf170),new IntPtr(2),2,1500,out result)==IntPtr.Zero)
            return "息屏请求失败，请重试";
        if(win.WindowState!=WindowState.Minimized)win.WindowState=WindowState.Minimized;
        return simulation?"测试：已触发息屏":"已发送息屏请求";
    }
    void BuildIdle(StackPanel pane){
        // A positive value is enabled; a negative value retains the disabled threshold.
        int setting=-600, stored;
        string path=Path.Combine(folder,"idle-seconds.txt");
        try{
            if(File.Exists(path)){
                if(Int32.TryParse(File.ReadAllText(path),out stored)&&stored>=-89999&&stored<=89999)setting=stored;
            }else{
                string legacy=Path.Combine(folder,"idle-minutes.txt");
                if(File.Exists(legacy)&&Int32.TryParse(File.ReadAllText(legacy),out stored)&&stored>=-120&&stored<=120&&stored!=0)setting=stored*60;
            }
        }
        catch(IOException){}catch(UnauthorizedAccessException){}
        var r=Row(pane,39,0);
        Put(r,0,Text("无操作息屏",18));
        Put(Row(pane,35,0),0,Text("连续无操作时长",13,"Mute"));
        idleValue=Put(Row(pane,42,0),0,Clock(29));
        int duration=Math.Abs(setting);
        for(int i=0;i<3;i++){
            string label=new[]{"小时","分钟","秒"}[i];var row=Row(pane,32,40,0);
            Put(row,0,Text(label,13,"Mute"));
            idleParts[i]=Put(row,1,SliderFor("无操作"+label,i==0?24:59,i==0?duration/3600:i==1?duration/60%60:duration%60));
        }
        idleSwitch=Put(Row(pane,43,0),0,new CheckBox{IsChecked=setting>0});
        Name(idleSwitch,"启用无操作息屏");
        Action update=delegate{
            int seconds=IdleSeconds();
            if(seconds==0)idleSwitch.IsChecked=false;
            idleSwitch.IsEnabled=seconds>0;
            idleSwitch.Content=idleSwitch.IsChecked==true?"关闭无操作息屏":"启用无操作息屏";
            idleValue.Text=Fmt(seconds);
            sampled=false;idleFired=false;
        };
        update();
        Action change=delegate{update();idleDirty=true;idleSave.Restart();};
        idleSwitch.Checked+=delegate{change();};idleSwitch.Unchecked+=delegate{change();};
        foreach(var part in idleParts)part.ValueChanged+=delegate{change();};
    }
    int IdleSeconds(){return (int)(idleParts[0].Value*3600+idleParts[1].Value*60+idleParts[2].Value);}
    void SaveIdle(){
        idleDirty=false;
        try{
            Directory.CreateDirectory(folder);string path=Path.Combine(folder,"idle-seconds.txt");
            File.WriteAllText(path+".tmp",((idleSwitch.IsChecked==true?1:-1)*IdleSeconds()).ToString());
            if(File.Exists(path))File.Replace(path+".tmp",path,null);else File.Move(path+".tmp",path);
        }catch(IOException){Feedback("无操作设置未能保存。");}catch(UnauthorizedAccessException){Feedback("无权限保存无操作设置。");}
    }
    void PollIdle(){
        if(idleDirty&&idleSave.ElapsedMilliseconds>=350)SaveIdle();
        if(idleSwitch.IsChecked!=true)return;
        var info=new LastInputInfo{Size=(uint)Marshal.SizeOf(typeof(LastInputInfo))};
        if(!GetLastInputInfo(ref info)){sampled=false;return;}
        uint now=unchecked((uint)Environment.TickCount);
        if(IdleDue(now,info.Time,(uint)IdleSeconds()*1000U))Feedback("无操作息屏："+Off());
    }
    bool IdleDue(uint now,uint input,uint threshold){
        // Arm from startup or resume, never immediately from stale pre-launch inactivity.
        if(!sampled||unchecked(now-lastPoll)>5000){armedAt=now;idleFired=false;}
        if(sampled&&input!=lastInput){idleFired=false;armedAt=now;}
        sampled=true;lastPoll=now;lastInput=input;
        if(idleFired||unchecked(now-armedAt)<threshold||unchecked(now-input)<threshold)return false;
        idleFired=true;return true;
    }
    void TimePreview(){if(sliders[5]!=null)at.Text=String.Format("{0:00}:{1:00}:{2:00}",sliders[3].Value,sliders[4].Value,sliders[5].Value);}
    int Mode{get{return Array.FindIndex(rules,x=>x.IsChecked==true);}}
    void RuleChanged(){
        if(rules[2]==null)return;
        rules[0].Content=Mode==0?"仅一次 · "+date.ToString("yyyy-MM-dd"):modes[0];
        string summary=String.Concat(Enumerable.Range(1,7).Select(n=>n%7).Where(d=>(weekMask&(1<<d))!=0).Select(d=>"日一二三四五六"[d]));
        rules[2].Content=Mode==2?"每周 · "+(summary.Length==0?"选择星期":summary):modes[2];
    }
    void WeekPicker(){
        var pane=Dialog("选择星期",false,rules[2]);
        var grid=new UniformGrid{Columns=7,Rows=1,Height=38};pane.Children.Add(grid);
        for(int n=1;n<=7;n++){
            int d=n%7,bit=1<<d;string label="周"+"日一二三四五六"[d];
            var c=new CheckBox{Content=label,IsChecked=(weekMask&bit)!=0,Padding=new Thickness(1)};
            c.Checked+=delegate{weekMask|=bit;RuleChanged();};
            c.Unchecked+=delegate{weekMask&=~bit;RuleChanged();};grid.Children.Add(c);
        }
        pane.Children.Add(Btn("完成",Dismiss));
    }
    ScreenPlan Pick{get{return plans.Find(x=>x.Id==selected);}}
    bool Commit(List<ScreenPlan> next){if(locked)return false;try{Directory.CreateDirectory(folder);File.WriteAllText(file+".tmp",json.Serialize(next));if(File.Exists(file))File.Replace(file+".tmp",file,null);else File.Move(file+".tmp",file);plans=next;return true;}catch(Exception ex){Feedback("计划未保存："+ex.Message);return false;}}
    void PaintRow(Button row){
        bool active=Equals(row.Tag,editing);
        row.SetResourceReference(Control.BackgroundProperty,active?"Active":Equals(row.Tag,selected)?"Line":"Panel");
        foreach(var cell in ((Grid)row.Content).Children.OfType<TextBlock>())cell.SetResourceReference(TextBlock.ForegroundProperty,active?"ActiveInk":"Ink");
    }
    void RefreshRows(){foreach(var row in rows.Children.OfType<Button>())PaintRow(row);Actions();}
    void EndEdit(){editing=null;save.Content="添加计划";cancel.Visibility=Visibility.Hidden;RefreshRows();}
    void Save(){var old=plans.Find(x=>x.Id==editing);var p=new ScreenPlan{Id=editing??Guid.NewGuid().ToString(),Mode=Mode,DateTicks=date.Ticks,Minute=(int)(sliders[3].Value*60+sliders[4].Value),Second=(int)sliders[5].Value,On=old==null||old.On||(old.Mode==0&&old.LastDay!=0)};
        p.Days=weekMask;
        if(p.Mode==2&&p.Days==0){Feedback("请选择至少一个星期。");return;}if(p.Mode==0&&date.AddMinutes(p.Minute).AddSeconds(p.Second)<=DateTime.Now){Feedback("请选择未来的日期和时间。");return;}
        var next=plans.Where(x=>x.Id!=p.Id).ToList();next.Add(p);if(Commit(next)){selected=p.Id;EndEdit();Render();Feedback(old==null?"计划已添加":"计划已更新");if(old==null)OpenDrawer();else if(DrawerOpen&&!drawerClosing)RevealSelected();}}
    void Edit(){var p=Pick;if(p==null||editing!=null)return;editing=p.Id;date=new DateTime(p.DateTicks);weekMask=p.Days;rules[p.Mode].IsChecked=true;RuleChanged();sliders[3].Value=p.Minute/60;sliders[4].Value=p.Minute%60;sliders[5].Value=p.Second;save.Content="保存修改";cancel.Visibility=Visibility.Visible;RefreshRows();win.Activate();sliders[3].Focus();}
    void Pause(){var p=Pick;if(p==null)return;if(!p.On&&p.Mode==0&&new DateTime(p.DateTicks).AddMinutes(p.Minute).AddSeconds(p.Second)<=DateTime.Now){Feedback("请选择未来的时间再启用。");return;}p.On=!p.On;if(!Commit(plans))p.On=!p.On;Render();}
    void Actions(){var p=Pick;edit.IsEnabled=p!=null&&editing==null;pause.IsEnabled=delete.IsEnabled=p!=null;pause.Content=p==null||p.On?"暂停":"启用";}
    void SortPlans(bool byTime){
        sortDescending=sortByTime==byTime&&!sortDescending;sortByTime=byTime;Render();
        RevealSelected();
    }
    void Render(){rows.Children.Clear();var t=DateTime.Now;
        string arrow=sortDescending?" ↓":" ↑";
        timeHeader.Content="时间"+(sortByTime?arrow:"");nextHeader.Content="下次执行"+(sortByTime?"":arrow);
        var items=plans.Select(p=>new {Plan=p,Next=p.Next(t)});
        var ordered=items.OrderBy(x=>!sortByTime&&x.Next==DateTime.MaxValue)
            .ThenBy(x=>(sortDescending?-1L:1L)*(sortByTime?x.Plan.Minute*60+x.Plan.Second:x.Next.Ticks)).ThenBy(x=>x.Plan.Minute);
        foreach(var item in ordered){var p=item.Plan;var n=item.Next;string rule=modes[p.Mode];if(p.Mode==0)rule+=" "+new DateTime(p.DateTicks).ToString("yyyy-MM-dd");if(p.Mode==2)rule+=" "+String.Join("、",Enumerable.Range(1,7).Select(x=>x%7).Where(x=>(p.Days&(1<<x))!=0).Select(x=>"日一二三四五六"[x].ToString()));
            var body=new Grid{Width=planWidths.Sum()};foreach(int w in planWidths)body.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(w)});int col=0;foreach(var s in new[]{Fmt(p.Minute*60+p.Second),rule,n==DateTime.MaxValue?"—":n.ToString("yyyy-MM-dd HH:mm:ss"),p.Mode==0&&p.LastDay!=0?"已执行":!p.On?"已暂停":n==DateTime.MaxValue?"已过期":"已启用"}){var cell=Text(s,13);cell.SetResourceReference(TextBlock.ForegroundProperty,"Ink");Put(body,col++,cell);}
            var b=new Button{Content=body,Tag=p.Id,Padding=new Thickness(3),Height=32,HorizontalContentAlignment=HorizontalAlignment.Left};b.Resources["ControlCorner"]=new CornerRadius(20-8-b.Margin.Left);Name(b,"计划 "+Fmt(p.Minute*60+p.Second)+" "+rule);PaintRow(b);b.Click+=delegate{selected=p.Id;RefreshRows();};b.MouseDoubleClick+=delegate{if(editing==null){selected=p.Id;Edit();}};rows.Children.Add(b);}
        if(plans.Count==0){var empty=Text("暂无执行计划",14,"Mute");empty.HorizontalAlignment=HorizontalAlignment.Center;empty.Margin=new Thickness(0,34,0,0);rows.Children.Add(empty);}count.Text=plans.Count+" 条计划";drawerButton.Content="计划列表（"+plans.Count+"）";Actions();}
    void Tick(){if(elapsed.IsRunning){int left=(int)Math.Ceiling(limit-elapsed.Elapsed.TotalSeconds);if(left<=0){elapsed.Reset();EnableDuration(true);Sync();status.Text=Off();}else duration.Text=Fmt(left);}
        var t=DateTime.Now;var prev=previous;previous=t;if(prev.Ticks/TimeSpan.TicksPerSecond==t.Ticks/TimeSpan.TicksPerSecond)return;
        bool refresh=prev.Minute!=t.Minute;
        if(plansEnabled&&t>=prev&&(t-prev).TotalSeconds<=3){var due=plans.Where(p=>p.Next(prev)<=t).Select(p=>p.Id).ToList();if(due.Count>0){refresh=true;var next=json.Deserialize<List<ScreenPlan>>(json.Serialize(plans));foreach(var p in next.Where(p=>due.Contains(p.Id))){p.LastDay=t.Date.Ticks;if(p.Mode==0)p.On=false;}if(Commit(next))Feedback(t.ToString("HH:mm:ss")+"  "+Off());}}if(refresh)Render();}
    IInputElement restore;
    void BuildDrawer(){
        drawer=new Grid{Width=0,Height=((FrameworkElement)workspace.Children[0]).Height,ClipToBounds=true};
        var pane=drawerContent=new DockPanel();
        var slide=new Canvas();
        drawerLayers=new Grid();drawerLayers.Children.Add(slide);
        var shell=(SoftUI.ContinuousBorder)Shell(drawerLayers,20,"Panel");
        drawerSurface=shell;
        shell.SizeChanged+=(s,e)=>shell.Clip=shell.ContentOutline();
        drawer.Children.Add(shell);
        pane.Width=DrawerWidth-DrawerGap-2*DrawerPad;pane.Height=drawer.Height-2*DrawerPad;
        Canvas.SetTop(pane,DrawerPad);slide.Children.Add(pane);
        var top=new StackPanel();DockPanel.SetDock(top,Dock.Top);pane.Children.Add(top);
        var h=Row(top,46,116,0,86);Put(h,0,Text("计划列表",20));count=Put(h,1,Text("",13,"Mute"));fold=Put(h,2,Btn("收起 ›",CloseDrawer));Name(fold,"收起计划列表");
        var th=Row(top,34,Array.ConvertAll(planWidths,x=>(double)x));th.Margin=new Thickness(9,0,0,0);
        timeHeader=Put(th,0,Btn("时间",()=>SortPlans(true)));nextHeader=Put(th,2,Btn("下次执行",()=>SortPlans(false)));
        foreach(var b in new[]{timeHeader,nextHeader}){b.FontSize=12;b.Padding=new Thickness(2,0,2,0);b.Margin=new Thickness(0,3,5,3);}
        Name(timeHeader,"按时间排序");Name(nextHeader,"按下次执行排序");
        Put(th,1,Text("重复规则",12,"Mute"));Put(th,3,Text("状态",12,"Mute"));
        var bottom=new StackPanel();DockPanel.SetDock(bottom,Dock.Bottom);pane.Children.Add(bottom);
        drawerNote=Text("",12,"Mute");bottom.Children.Add(drawerNote);
        var a=Row(bottom,40,0,0,0);edit=Put(a,0,Btn("编辑",Edit));pause=Put(a,1,Btn("暂停",Pause));delete=Put(a,2,Btn("删除",ConfirmDelete));
        rows=new StackPanel();var scroll=new ScrollViewer{Content=rows,Template=(ControlTemplate)win.FindResource("PlanScrollTemplate"),VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};Name(scroll,"计划滚动列表");pane.Children.Add(scroll);
    }
    void OpenDrawer(){
        if(DrawerOpen){if(drawerClosing){SlideDrawer(true);fold.Focus();}RevealSelected();return;}
        var body=(FrameworkElement)workspace.Children[0];
        foldedWidth=win.ActualWidth;foldedHeight=win.ActualHeight;
        var dpi=PresentationSource.FromVisual(win).CompositionTarget.TransformToDevice;
        var area=System.Windows.Forms.Screen.FromHandle(new WindowInteropHelper(win).Handle).WorkingArea;
        var anchor=win.PointToScreen(new Point());
        double combined=body.Width+DrawerWidth;
        double scale=Math.Min(workspaceScale.ScaleX,area.Width/(dpi.M11*combined));
        double w=combined*scale,h=body.Height*scale;
        shiftLeft=(Math.Max(area.Left,Math.Min(anchor.X,area.Right-w*dpi.M11))-anchor.X)/dpi.M11;
        shiftTop=(Math.Max(area.Top,Math.Min(anchor.Y,area.Bottom-h*dpi.M22))-anchor.Y)/dpi.M22;
        fixedDrawerAnchor=shiftLeft==0 && shiftTop==0 && scale==workspaceScale.ScaleX;
        double extension=DrawerWidth*scale;
        bool left=shiftLeft<0 && shiftTop==0 && scale==workspaceScale.ScaleX &&
            anchor.X-extension*dpi.M11>=area.Left && anchor.X+body.Width*scale*dpi.M11<=area.Right+1;
        drawerSurface.Margin=left?new Thickness(0,0,DrawerGap,0):new Thickness(DrawerGap,0,0,0);
        Canvas.SetLeft(drawerContent,left?DrawerPad:double.NaN);
        Canvas.SetRight(drawerContent,left?double.NaN:DrawerPad);
        fold.Content=left?"收起 ›":"‹ 收起";
        expandedWidth=w;expandedHeight=h;
        fixedDrawerAnchor|=left;
        if(fixedDrawerAnchor){
            drawerOnLeft=left;
            var slot=new Grid{Width=DrawerWidth,Height=body.Height};
            drawer.HorizontalAlignment=left?HorizontalAlignment.Right:HorizontalAlignment.Left;
            slot.Children.Add(drawer);
            var host=new Window{Owner=win,Title="计划抽屉",ShowInTaskbar=false,ShowActivated=false,
                WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,AllowsTransparency=true,
                Background=Brushes.Transparent,Width=extension,Height=h,FontFamily=win.FontFamily,
                FontSize=win.FontSize,Content=new Viewbox{Child=slot}};
            host.Resources.MergedDictionaries.Add(win.Resources);
            drawerHost=host;PositionDrawerHost();win.LocationChanged+=FollowOwner;
            host.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Escape){if(overlay!=null)Dismiss();else CloseDrawer();e.Handled=true;}};
            host.Closing+=(s,e)=>{if(!closing && drawerHost==host){e.Cancel=true;CloseDrawer();}};
            host.Show();
        }else workspace.Children.Add(drawer);
        SlideDrawer(true);
        fold.Focus();
        RevealSelected();
    }
    void PositionDrawerHost(){
        drawerHost.Left=drawerOnLeft?win.Left-drawerHost.Width:win.Left+win.ActualWidth;
        drawerHost.Top=win.Top;
    }
    void FollowOwner(object sender,EventArgs e){if(drawerHost!=null && win.WindowState==WindowState.Normal)PositionDrawerHost();}
    void RevealSelected(){
        win.Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(()=>{
            if(!DrawerOpen||drawerClosing)return;
            foreach(var b in rows.Children.OfType<Button>())if(Equals(b.Tag,selected)){b.BringIntoView();break;}
        }));
    }
    void CloseDrawer(){
        if(!DrawerOpen||drawerClosing||overlay!=null)return;
        drawerButton.Focus();SlideDrawer(false);
    }
    void SlideDrawer(bool opening){
        if(drawerFrame!=null){CompositionTarget.Rendering-=drawerFrame;drawerFrame=null;}
        else {drawerLeft=win.Left-drawerProgress*shiftLeft;drawerTop=win.Top-drawerProgress*shiftTop;}
        double from=drawerProgress,to=opening?1:0;
        var body=(FrameworkElement)workspace.Children[0];
        drawerClosing=!opening;drawer.IsHitTestVisible=opening;
        Action<double> apply=p=>{
            drawerProgress=p;
            if(fixedDrawerAnchor){drawer.Width=DrawerWidth*p;return;}
            double w=foldedWidth+(expandedWidth-foldedWidth)*p,h=foldedHeight+(expandedHeight-foldedHeight)*p;
            workspaceScale.ScaleX=workspaceScale.ScaleY=Math.Min(w/body.Width,h/body.Height);
            drawer.Width=p==1?DrawerWidth:Math.Max(0,w*body.Height/h-body.Width);
            win.Left=drawerLeft+shiftLeft*p;win.Top=drawerTop+shiftTop*p;win.Width=w;win.Height=h;
        };
        Action finish=()=>{
            apply(to);if(opening)return;
            if(drawerHost!=null){
                var host=drawerHost;drawerHost=null;win.LocationChanged-=FollowOwner;
                ((Grid)drawer.Parent).Children.Remove(drawer);host.Close();
                drawer.HorizontalAlignment=HorizontalAlignment.Stretch;
            }else workspace.Children.Remove(drawer);
            drawer.Width=0;drawerClosing=false;
        };
        double ms=220*Math.Abs(to-from);
        if(!SystemParameters.ClientAreaAnimation||ms<1){finish();return;}
        var clock=System.Diagnostics.Stopwatch.StartNew();
        drawerFrame=(s,e)=>{
            double t=clock.Elapsed.TotalMilliseconds/ms;
            if(t>=1){CompositionTarget.Rendering-=drawerFrame;drawerFrame=null;finish();}
            else apply(from+(to-from)*t*t*(3-2*t));
        };
        CompositionTarget.Rendering+=drawerFrame;
    }
    Grid ModalMask(Grid surface,double radius){
        var mask=new Grid{Background=Brushes.Transparent};
        mask.Children.Add(new SoftUI.ContinuousBorder{CornerRadius=new CornerRadius(radius),Background=new SolidColorBrush(Color.FromArgb(145,8,14,14)),IsHitTestVisible=false});
        surface.Children.Add(mask);return mask;
    }
    StackPanel Dialog(string title,bool inDrawer=false,FrameworkElement anchor=null){
        if(overlay!=null)Dismiss();
        restore=Keyboard.FocusedElement;main.IsEnabled=false;drawerContent.IsEnabled=false;
        var mainMask=ModalMask((Grid)win.FindName("MainSurface"),30);
        var drawerMask=DrawerOpen?ModalMask(drawerLayers,20):null;
        var layer=overlay=inDrawer?drawerMask:mainMask;
        secondaryMask=inDrawer?mainMask:drawerMask;
        if(secondaryMask!=null)OutsideClick(secondaryMask,null,Dismiss);
        var pane=new StackPanel{Width=310};
        var shell=Shell(pane,26,"Panel",18);
        shell.VerticalAlignment=VerticalAlignment.Center;shell.HorizontalAlignment=HorizontalAlignment.Center;
        if(anchor!=null){
            var surface=(Grid)win.FindName("MainSurface");
            var at=anchor.TranslatePoint(new Point(),surface);
            shell.HorizontalAlignment=HorizontalAlignment.Left;shell.VerticalAlignment=VerticalAlignment.Bottom;
            shell.Margin=new Thickness(Math.Max(6,Math.Min(at.X,surface.Width-pane.Width-42)),0,0,surface.Height-at.Y+4);
        }
        layer.Children.Add(shell);pane.Children.Add(Text(title,18));
        OutsideClick(layer,shell,Dismiss);
        return pane;
    }
    void OutsideClick(Grid layer,Border shell,Action close){
        // Consume the whole outside click before exposing the controls underneath.
        layer.PreviewMouseLeftButtonDown+=(s,e)=>{
            if(shell!=null&&new Rect(shell.RenderSize).Contains(e.GetPosition(shell)))return;
            layer.CaptureMouse();e.Handled=true;
        };
        layer.PreviewMouseLeftButtonUp+=(s,e)=>{
            if(!layer.IsMouseCaptured)return;
            bool outside=shell==null||!new Rect(shell.RenderSize).Contains(e.GetPosition(shell));
            e.Handled=true;layer.ReleaseMouseCapture();
            if(outside)close();
        };
    }
    void Dismiss(){if(overlay==null)return;((Panel)overlay.Parent).Children.Remove(overlay);overlay=null;if(secondaryMask!=null){((Panel)secondaryMask.Parent).Children.Remove(secondaryMask);secondaryMask=null;}drawerContent.IsEnabled=true;main.IsEnabled=true;if(restore!=null)Keyboard.Focus(restore);}
    void ConfirmDelete(){var p=Pick;if(p==null||!DrawerOpen||drawerClosing)return;var pane=Dialog("删除选中的计划？",true);var r=Row(pane,42,0,0);Put(r,0,Btn("取消",Dismiss)).Focus();Put(r,1,Btn("确认删除",()=>{Dismiss();if(Commit(plans.Where(x=>x.Id!=p.Id).ToList())){if(editing==p.Id)EndEdit();selected=null;Render();Feedback("计划已删除");}}));}
    void Calendar(DateTime month){var pane=Dialog("选择执行日期",false,rules[0]);var first=new DateTime(month.Year,month.Month,1);var nav=Row(pane,42,48,0,48);var prev=Put(nav,0,Btn("‹",()=>Calendar(first.AddMonths(-1))));prev.IsEnabled=first.Year>1;Name(prev,"上个月");prev.Focus();var cap=Put(nav,1,Text(first.ToString("yyyy 年 M 月")));cap.TextAlignment=TextAlignment.Center;var next=Put(nav,2,Btn("›",()=>Calendar(first.AddMonths(1))));next.IsEnabled=first.Year<9999;Name(next,"下个月");var grid=new UniformGrid{Columns=7,Rows=7,Height=7*34};pane.Children.Add(grid);foreach(char c in "一二三四五六日"){var t=Text(c.ToString(),12,"Mute");t.TextAlignment=TextAlignment.Center;grid.Children.Add(t);}for(int i=0;i<((int)first.DayOfWeek+6)%7;i++)grid.Children.Add(new Border());for(int i=1;i<=DateTime.DaysInMonth(month.Year,month.Month);i++){var d=first.AddDays(i-1);var b=Btn(i.ToString(),()=>{date=d;RuleChanged();Dismiss();});b.Padding=new Thickness(1);b.Height=30;Name(b,d.ToString("yyyy-MM-dd"));if(d==date)b.SetResourceReference(Control.BackgroundProperty,"Line");grid.Children.Add(b);}pane.Children.Add(Btn("取消",Dismiss));}
}
