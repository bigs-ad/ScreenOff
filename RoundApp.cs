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

internal sealed partial class RoundApp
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
    bool drawerOnLeft;
    bool stationaryDrawer;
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
    bool sortByTime,sortDescending;
    Button timeHeader,nextHeader;
    bool DrawerOpen{get{return drawer!=null&&drawer.Parent!=null;}}
    TextBlock duration, at, status, note, count, nextWake;
    TextBox hours;
    Button start, save, cancel, edit, pause, delete;
    bool plansEnabled;
    CheckBox planSwitch;
    string planRevision=Guid.NewGuid().ToString("N");
    readonly Slider[] sliders = new Slider[6];
    readonly TextBlock[] digits = new TextBlock[3];
    readonly RadioButton[] rules = new RadioButton[3], chips = new RadioButton[7];
    readonly RadioButton[] pointActions = new RadioButton[3];

    readonly int[] presets = {1,5,15,30,60,120,180};
    readonly string[] modes = {"仅一次","每天","每周"};
    readonly Stopwatch elapsed = new Stopwatch();
    readonly JavaScriptSerializer json = new JavaScriptSerializer();
    readonly DispatcherTimer tick = new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(200) };
    readonly ScheduledOffToast offToast = new ScheduledOffToast();
    readonly NoticeStack noticeToast = new NoticeStack();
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
    TextBlock idleCaption;
    StackPanel manualPane, planSummary;
    TextBlock planState, planRule, planRange, planDelay, planRemaining, forecast;
    DateTime? idlePrediction;
    StackPanel planDetails;
    Button windowPlan;
    string idleContext;
    uint lastInput, lastPoll, armedAt;
    bool sampled, idleFired, idleDirty;
    readonly Stopwatch idleSave=new Stopwatch();
    [StructLayout(LayoutKind.Sequential)]
    struct LastInputInfo { public uint Size, Time; }
    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LastInputInfo info);
    [DllImport("user32")] static extern IntPtr SendMessageTimeout(IntPtr h,uint m,UIntPtr w,IntPtr l,uint flags,uint timeout,out UIntPtr result);
    [DllImport("kernel32.dll")] static extern uint SetThreadExecutionState(uint flags);
    const uint ES_DISPLAY_REQUIRED=0x00000002;

    [STAThread] static void Main(string[] args) {
        bool test = args.Contains("--simulate"), first;
        if(args.Length>0&&args[0]=="--watch"){RunMonitor.Watch(args,test);return;}
        bool check=args.Contains("--check");
        int attempt=check?1:0;
        if(args.Length>=2&&args[0]=="--recover")Int32.TryParse(args[1],out attempt);
        using(var signal=new System.Threading.EventWaitHandle(false,System.Threading.EventResetMode.AutoReset,"Local\\ScreenOff.Restore."+test))
        using(var mutex=new System.Threading.Mutex(true,"Local\\ScreenOff.PlanWindow."+test,out first)) {
            if(attempt>0&&(!first||!RunMonitor.CanRecover(test)))return;
            if(!first){signal.Set();foreach(var p in Process.GetProcesses().Where(p=>p.Id!=Process.GetCurrentProcess().Id && p.MainWindowTitle==(test?"息屏助手 · 测试":"息屏助手"))) {ShowWindow(p.MainWindowHandle,9);SetForegroundWindow(p.MainWindowHandle);break;}return;}
            RunMonitor.Begin(test,!test||args.Contains("--test-monitor"),attempt,args.Contains("--maintenance"));
            if(check)RunMonitor.Log("计划任务检查：主程序已恢复");
            var app=new Application(); var view=new RoundApp();view.Build(test);
            view.StartCli();
            if(test&&args.Contains("--test-monitor")&&args.Contains("--test-stall"))
                view.win.Loaded+=delegate{view.win.Dispatcher.BeginInvoke(new Action(RunMonitor.SimulateHang));};
            if(attempt>0)view.win.WindowState=WindowState.Minimized;
            app.SessionEnding+=(s,e)=>RunMonitor.SessionEnding(e.ReasonSessionEnding==ReasonSessionEnding.Logoff);
            view.win.Closed+=delegate{RunMonitor.WindowClosed();};
            var wait=System.Threading.ThreadPool.RegisterWaitForSingleObject(signal,(s,t)=>app.Dispatcher.BeginInvoke(new Action(view.RestoreWindow)),null,-1,false);
            try{app.Run(view.win);}finally{wait.Unregister(null);}
        }
    }
    [DllImport("user32")] static extern bool ShowWindow(IntPtr h,int cmd);
    [DllImport("user32")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32")] static extern IntPtr SetCapture(IntPtr h);
    [DllImport("user32")] static extern bool ReleaseCapture();
    [DllImport("user32")] static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int width,int height,uint flags);
    void DrawerBounds(double left,double top,double width,double height){
        var source=(HwndSource)PresentationSource.FromVisual(win);
        var dpi=source.CompositionTarget.TransformToDevice;
        SetWindowPos(source.Handle,IntPtr.Zero,(int)Math.Round(left*dpi.M11),(int)Math.Round(top*dpi.M22),
            (int)Math.Round(width*dpi.M11),(int)Math.Round(height*dpi.M22),0x14);
    }
    void Theme(bool night) {
        dark=night;
        DrawerPalette(night);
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
        win.ShowInTaskbar=false;win.Hide();RunMonitor.Log("最小化到托盘，继续运行");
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
        menu.Items.Add("立即息屏",null,(s,e)=>ImmediateOff());
        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
        menu.Items.Add("退出",null,(s,e)=>{RunMonitor.Log("用户从托盘退出");win.Close();});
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
        planSwitch=toggle;
        Name(toggle,"定时计划总开关");
        RoutedEventHandler changed=delegate{
            bool enabled=toggle.IsChecked==true;
            if(enabled==plansEnabled)return;
            try{SetFlag(flag,!enabled);plansEnabled=enabled;previous=DateTime.Now;planRevision=Guid.NewGuid().ToString("N");}
            catch(Exception){toggle.IsChecked=plansEnabled;Feedback("总开关未保存，请重试");}
            toggle.Content=plansEnabled?"已开启":"已暂停";
            Render();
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
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hwnd,int id,uint modifiers,uint key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hwnd,int id);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    int hotId,hotMods,hotKey;
    bool recording,waitingRelease,ignoreUntilRelease;
    TextBlock hotValue;
    Button recordButton;
    string hotWarning="";
    IntPtr HotWindow{get{return new WindowInteropHelper(win).Handle;}}
    static bool ValidHotKey(int mods,int key){
        return (mods&3)!=0&&(mods&~7)==0&&((key>=48&&key<=57)||(key>=65&&key<=90)||(key>=112&&key<=135&&key!=123));
    }
    string HotLabel(){
        return hotKey==0?"未设置":((hotMods&2)!=0?"Ctrl + ":"")+((hotMods&1)!=0?"Alt + ":"")+((hotMods&4)!=0?"Shift + ":"")+
            (hotKey<=90?((char)hotKey).ToString():"F"+(hotKey-111));
    }
    void LoadHotKey(){
        var path=Path.Combine(folder,"hotkey.txt");
        try{
            if(!File.Exists(path))return;
            var fields=File.ReadAllText(path).Trim().Split(':');int m,k;
            if(fields.Length!=2||!int.TryParse(fields[0],out m)||!int.TryParse(fields[1],out k)||!ValidHotKey(m,k))throw new InvalidDataException();
            hotMods=m;hotKey=k;
            if(RegisterHotKey(HotWindow,1,(uint)m|0x4000,(uint)k))hotId=1;
            else hotWarning="快捷键不可用，请重新设置";
        }catch(IOException){hotWarning="无法读取快捷键设置";}catch(UnauthorizedAccessException){hotWarning="无权读取快捷键设置";}catch(InvalidDataException){hotWarning="快捷键设置无效";}
        if(hotWarning!="")Feedback(hotWarning);
    }
    bool ChangeHotKey(int m,int k){
        if(hotId!=0&&m==hotMods&&k==hotKey){hotWarning="";return true;}
        int id=hotId==1?2:1;
        if(k!=0&&!RegisterHotKey(HotWindow,id,(uint)m|0x4000,(uint)k)){hotWarning="组合键已被占用或被系统保留，原设置不变";return false;}
        try{
            Directory.CreateDirectory(folder);var path=Path.Combine(folder,"hotkey.txt");
            if(k==0)File.Delete(path);
            else{File.WriteAllText(path+".tmp",m+":"+k);if(File.Exists(path))File.Replace(path+".tmp",path,null);else File.Move(path+".tmp",path);}
        }catch(Exception){if(k!=0)UnregisterHotKey(HotWindow,id);hotWarning="快捷键保存失败，原设置不变";return false;}
        if(hotId!=0)UnregisterHotKey(HotWindow,hotId);
        hotId=k==0?0:id;hotMods=m;hotKey=k;waitingRelease=false;hotWarning="";return true;
    }
    void EndRecording(TextBlock message,string result){
        recording=false;recordButton.Content="录制";hotValue.Text=HotLabel();message.Text=result;
        skipHint.Text=SkipHint();
    }
    void HotKeySettings(StackPanel pane,TextBlock message){
        Put(Row(pane,32,0),0,Text("立即息屏快捷键"));
        var row=Row(pane,40,0,60,60);hotValue=Put(row,0,Text(HotLabel()));
        recordButton=Put(row,1,Btn("录制",()=>{if(recording){EndRecording(message,"已取消录制");return;}
            waitingRelease=false;recording=true;recordButton.Focus();recordButton.Content="取消";message.Text="按 Ctrl 或 Alt 加字母、数字或功能键";}));
        KeyEventHandler capture=(s,e)=>{
            if(!recording)return;
            Key key=e.Key==Key.System?e.SystemKey:e.Key;e.Handled=true;
            if(key==Key.Escape){EndRecording(message,"已取消录制");return;}
            int k=KeyInterop.VirtualKeyFromKey(key),m=(int)Keyboard.Modifiers;
            if(k>=160&&k<=165)return;
            if(!ValidHotKey(m,k)){message.Text="请用 Ctrl 或 Alt 搭配字母、数字或功能键（F12 除外）";return;}
            if(!e.IsRepeat){bool ok=ChangeHotKey(m,k);ignoreUntilRelease=ok;EndRecording(message,ok?"快捷键已保存":hotWarning);}
        };
        recordButton.PreviewKeyDown+=capture;
        // A shortcut owned by another window may consume the key-down message.
        recordButton.PreviewKeyUp+=capture;
        recordButton.LostKeyboardFocus+=(s,e)=>{if(recording)EndRecording(message,"已取消录制");};
        Put(row,2,Btn("清除",()=>{bool ok=ChangeHotKey(0,0);EndRecording(message,ok?"快捷键已清除":hotWarning);}));
        if(hotWarning!="")message.Text=hotWarning;
    }
    void PollHotKey(){
        if(!waitingRelease&&!ignoreUntilRelease)return;
        if(GetAsyncKeyState(hotKey)<0||((hotMods&1)!=0&&GetAsyncKeyState(18)<0)||
            ((hotMods&2)!=0&&GetAsyncKeyState(17)<0)||((hotMods&4)!=0&&GetAsyncKeyState(16)<0))return;
        if(ignoreUntilRelease){ignoreUntilRelease=false;return;}
        waitingRelease=false;ImmediateOff();
    }
    void ImmediateOff(){TryImmediateOff();}
    bool TryImmediateOff(){
        elapsed.Reset();EnableDuration(true);Sync();
        bool sent;
        status.Text=Off(out sent);RunMonitor.Log("立即息屏："+status.Text);
        return sent;
    }
    const string ReminderFile="scheduled-off-reminder.txt";
    const string ProtectFlag="fullscreen-protection.flag", SilentFlag="reminder-silent.flag";
    bool protectFullscreen, silent;
    DateTime? skipDeadline;
    int skipKey;
    const int SkipId=3;
    TextBlock skipHint;
    int PreferredSkipKey { get { return hotMods==6&&hotKey==119?120:119; } }
    string SkipHint(){return "提醒期间按 Ctrl + Shift + F"+(PreferredSkipKey-111)+" 暂不息屏";}
    bool reminderEnabled=true;
    int reminderSeconds=5;
    void LoadReminderSettings(){
        protectFullscreen=File.Exists(Path.Combine(folder,ProtectFlag));
        silent=File.Exists(Path.Combine(folder,SilentFlag));
        try{
            int value;var path=Path.Combine(folder,ReminderFile);
            if(!File.Exists(path)||!Int32.TryParse(File.ReadAllText(path),out value)||
               value==0||value < -30||value>30)return;
            reminderEnabled=value>0;reminderSeconds=Math.Abs(value);
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
    void SaveReminderSettings(bool enabled,int seconds){
        // A negative value keeps the selected lead time while reminders are disabled.
        Directory.CreateDirectory(folder);var path=Path.Combine(folder,ReminderFile);
        File.WriteAllText(path+".tmp",(enabled?seconds:-seconds).ToString());
        if(File.Exists(path))File.Replace(path+".tmp",path,null);else File.Move(path+".tmp",path);
        reminderEnabled=enabled;reminderSeconds=seconds;UpdateTimedStatus(DateTime.Now);
    }
    void ReminderSettings(StackPanel pane,TextBlock message){
        var slider=SliderFor("息屏提醒提前秒数",30,reminderSeconds);
        slider.Minimum=1;slider.IsEnabled=reminderEnabled;
        SettingRow(pane,"定时息屏前提醒",reminderEnabled,on=>{
            SaveReminderSettings(on,reminderSeconds);slider.IsEnabled=on;
        },message);
        var row=Row(pane,32,48,0,52);Put(row,0,Text("提前",13,"Mute"));Put(row,1,slider);
        var value=Put(row,2,Text(reminderSeconds+" 秒",14,"Accent"));value.TextAlignment=TextAlignment.Right;
        slider.ValueChanged+=delegate{
            int seconds=(int)slider.Value;if(seconds==reminderSeconds)return;
            try{SaveReminderSettings(reminderEnabled,seconds);message.Text="设置已保存";}
            catch(Exception){slider.Value=reminderSeconds;message.Text="保存失败，设置未更改";}
            value.Text=reminderSeconds+" 秒";
        };
    }
    void StartupDialog(){
        var pane=Dialog("息屏助手设置");pane.Width=340;var message=Text("",12,"Mute");
        message.Height=36;message.TextWrapping=TextWrapping.Wrap;
        bool login=false,readable=true;
        try{login=LoginEnabled();}catch(Exception){readable=false;message.Text="无法读取当前用户启动项";}
        SettingRow(pane,"开机启动",login,SetLogin,message).IsEnabled=readable;
        SettingRow(pane,"启动后最小化",File.Exists(Path.Combine(folder,"start-minimized.flag")),
            on=>SetFlag("start-minimized.flag",on),message);
        SettingRow(pane,"最小化到托盘",trayMode,on=>{SetFlag("minimize-to-tray.flag",on);trayMode=on;tray.Visible=on;},message);
        ReminderSettings(pane,message);
        SettingRow(pane,"提醒音",!silent,on=>{SetFlag(SilentFlag,!on);silent=!on;},message);
        SettingRow(pane,"全屏时跳过到点息屏",protectFullscreen,on=>{SetFlag(ProtectFlag,on);protectFullscreen=on;},message);
        skipHint=Put(Row(pane,26,0),0,Text(SkipHint(),13,"Mute"));
        HotKeySettings(pane,message);pane.Children.Add(message);pane.Children.Add(Btn("完成",Dismiss));
    }
    CheckBox SettingRow(StackPanel pane,string title,bool initial,Action<bool> persist,TextBlock message){
        var r=Row(pane,39,0,88);Put(r,0,Text(title));var c=Put(r,1,new CheckBox{IsChecked=initial});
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
    static Button KindButton(PlanKind kind,string title,Action click){
        var button=Btn("",click);
        button.Content=KindLabel((int)kind,title);
        button.Padding=new Thickness(6,4,6,4);
        Name(button,title);
        return button;
    }
    static RadioButton PointAction(int index){
        var label=KindLabel(index,kindNames[index]);
        label.MinWidth=64;
        var action=new RadioButton{Content=label,GroupName="pointAction",Padding=new Thickness(6,1,6,1)};
        Name(action,"计划动作："+kindNames[index]);
        // The selected background is light in both themes. Override the icon tint only inside this option.
        string key=kindBrushes[index];
        var selectedInk=new SolidColorBrush((Color)ColorConverter.ConvertFromString(lightPlanColors[index]));
        action.Checked+=delegate{action.Resources[key]=selectedInk;};
        action.Unchecked+=delegate{action.Resources.Remove(key);};
        return action;
    }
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
        folder=RunMonitor.Folder(test);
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
        Put(title,1,KindButton(PlanKind.Off,"立即息屏",ImmediateOff));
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
        var ph=Row(planPane,42,96,88,134,0,16,72,115);Put(ph,0,Text("定时计划",19));BuildPlanSwitch(ph);drawerButton=Put(ph,2,Btn("计划列表",()=>{if(DrawerOpen&&!drawerClosing)CloseDrawer();else OpenDrawer();}));Name(drawerButton,"计划列表");Put(ph,5,Text("执行时间",13,"Mute"));at=Put(ph,6,Clock(25));
        var initial=DateTime.Now.AddMinutes(5);date=initial.Date;
        windowPlan=Put(ph,3,KindButton(PlanKind.Window,"分时息屏",()=>WindowEditor(null)));
        var timing=Row(planPane,90,0,16,100);
        var timeControls=Put(timing,0,new StackPanel());
        for(int i=3;i<6;i++){string label=i==3?"小时":i==4?"分钟":"秒";var r=Row(timeControls,30,52,0);Put(r,0,Text(label,13,"Mute"));sliders[i]=Put(r,1,SliderFor("计划"+label,i==3?23:59,i==3?initial.Hour:i==4?initial.Minute:0));sliders[i].ValueChanged+=delegate{TimePreview();};}TimePreview();
        var actionControls=Put(timing,2,new StackPanel());
        for(int i=0;i<pointActions.Length;i++)
            pointActions[i]=Put(Row(actionControls,30,0),0,PointAction(i));
        pointActions[0].IsChecked=true;
        var rr=Row(planPane,38,168,64,165,0,100,96);
        for(int k=0;k<3;k++){
            int mode=k;var option=rules[k]=Put(rr,k,new RadioButton{Content=modes[k],GroupName="repeat",Padding=new Thickness(5,4,5,4)});
            Name(option,modes[k]);option.Checked+=delegate{RuleChanged();};
            option.Click+=delegate{if(mode==0)Calendar(date);else if(mode==2)WeekPicker();};
        }
        save=Put(rr,4,Btn("添加计划",Save));cancel=Put(rr,5,Btn("取消编辑",EndEdit));cancel.Visibility=Visibility.Hidden;
        weekMask=1<<(int)DateTime.Today.DayOfWeek;rules[1].IsChecked=true;
        BuildDrawer();
        var footer=Row(root,24,0,327);
        Grid.SetRow(footer,1);
        footer.VerticalAlignment=VerticalAlignment.Center;
        footer.Margin=new Thickness(planPanel.Padding.Left+rules[0].Margin.Left,0,32,0);
        note=Put(footer,0,Text("",13,"Mute"));
        var summary=Put(footer,1,new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right});
        summary.Children.Add(Text("预计下次息屏",13,"Mute"));
        forecast=Text("暂无",14,"Accent");forecast.Margin=new Thickness(9,0,0,0);summary.Children.Add(forecast);
        AutomationProperties.SetAutomationId(forecast,"NextScreenOff");
        try{if(File.Exists(file))plans=json.Deserialize<List<ScreenPlan>>(File.ReadAllText(file));if(plans==null||plans.Any(p=>p==null||p.Mode<0||p.Mode>2||p.Minute<0||p.Minute>=1440||p.Second<0||p.Second>59||p.DateTicks<0||p.DateTicks>DateTime.MaxValue.Date.Ticks||(p.IdleWindow&&(p.EndSecond<0||p.EndSecond>=86400||p.EndSecond==p.Minute*60+p.Second||p.IdleSeconds<=0||p.IdleSeconds>=86400))||String.IsNullOrEmpty(p.Id))||plans.GroupBy(p=>p.Id).Any(g=>g.Count()>1))throw new InvalidDataException();}
        catch(Exception){plans=new List<ScreenPlan>();locked=true;windowPlan.IsEnabled=save.IsEnabled=false;SetPlanAction(false,false);Feedback("无法读取计划，已保留原文件。");}
        if(!File.Exists(Path.Combine(folder,ManualIdleFile)) && idleSwitch.IsChecked==true){
            // Older versions ignored the manual switch when any idle window existed.
            if(locked||plans.Any(p=>p.IdleWindow))idleSwitch.IsChecked=false;
            SaveIdle();
        }
        BuildTray();
        if(File.Exists(Path.Combine(folder,"start-minimized.flag")))win.WindowState=WindowState.Minimized;
        LoadReminderSettings();
        offToast.SkipRequested=SkipTimedOff;
        Action idlePoll=PollIdle,planPoll=Tick,reminderPoll=()=>UpdateTimedStatus(DateTime.Now);
        Render();previous=DateTime.Now;tick.Tick+=delegate{RunMonitor.UiTick(idlePoll,planPoll,reminderPoll);};tick.Start();
        win.Closed+=delegate{tick.Stop();offToast.Dispose();noticeToast.Dispose();if(idleDirty)SaveIdle();};
        var grip=Text("◢",14,"Mute");grip.HorizontalAlignment=HorizontalAlignment.Right;grip.VerticalAlignment=VerticalAlignment.Bottom;grip.Cursor=Cursors.SizeNWSE;
        ((Grid)win.FindName("MainSurface")).Children.Add(grip);
        Name(grip,"等比缩放");
        grip.Width=32;grip.Height=30;grip.TextAlignment=TextAlignment.Right;
        grip.Margin=new Thickness(0,0,12,5);grip.Padding=new Thickness(0,8,1,0);grip.Background=Brushes.Transparent;
        Point origin=new Point();double originalScale=1,maxScale=1;bool dragging=false;
        double pendingScale=1,mainLeft=0,mainTop=0;
        bool resizeEnvelope=false;
        Action applyResize=()=>{
            if(!DrawerOpen){win.Width=baseW*pendingScale;win.Height=baseH*pendingScale;return;}
            if(workspaceScale.ScaleX==pendingScale)return;
            shiftLeft=drawerOnLeft?-DrawerWidth*pendingScale:0;shiftTop=0;
            stationaryDrawer=true;
            foldedWidth=baseW*pendingScale;foldedHeight=baseH*pendingScale;
            expandedWidth=(baseW+DrawerWidth)*pendingScale;expandedHeight=foldedHeight;
            workspaceScale.ScaleX=workspaceScale.ScaleY=pendingScale;
            Canvas.SetLeft(workspace,drawerOnLeft?DrawerWidth*(maxScale-pendingScale):0);
        };
        EventHandler resizeFrame=(s,e)=>{if(dragging&&DrawerOpen&&!drawerClosing)applyResize();};
        Action stopResize=()=>{
            CompositionTarget.Rendering-=resizeFrame;dragging=false;
            if(resizeEnvelope){
                resizeEnvelope=false;Canvas.SetLeft(workspace,0);
                double scale=workspaceScale.ScaleX;
                DrawerBounds(mainLeft-(drawerOnLeft?DrawerWidth*scale:0),mainTop,(baseW+DrawerWidth)*scale,baseH*scale);
            }
        };
        win.Closed+=delegate{stopResize();};
        win.SourceInitialized+=delegate {
            var source=(HwndSource)PresentationSource.FromVisual(win);
            LoadHotKey();
            tick.Tick+=delegate{PollHotKey();};
            win.Closing+=delegate{EndReminder();if(hotId!=0)UnregisterHotKey(source.Handle,hotId);};
            source.AddHook(delegate(IntPtr hwnd,int msg,IntPtr wp,IntPtr lp,ref bool handled) {
                if(msg==0x312&&wp.ToInt32()==SkipId){
                    handled=true;
                    if(skipDeadline.HasValue&&skipKey!=0&&!recording)SkipTimedOff(skipDeadline.Value);
                    return IntPtr.Zero;
                }
                if(msg==0x312&&hotId!=0&&wp.ToInt32()==hotId){
                    if(!recording&&!ignoreUntilRelease)waitingRelease=true;
                    handled=true;return IntPtr.Zero;
                }
                if(msg==0x215){stopResize();return IntPtr.Zero;}
                if(msg!=0x201 && !(dragging && (msg==0x200 || msg==0x202)))return IntPtr.Zero;
                long packed=lp.ToInt64();
                var pt=source.CompositionTarget.TransformFromDevice.Transform(new Point((short)packed,(short)(packed>>16)));
                if(msg==0x201) {
                    var local=win.TranslatePoint(pt,grip);
                    if(overlay!=null || drawerClosing || drawerFrame!=null || !new Rect(grip.RenderSize).Contains(local))return IntPtr.Zero;
                    originalScale=workspaceScale.ScaleX;
                    var dpi=source.CompositionTarget.TransformToDevice;
                    var area=System.Windows.Forms.Screen.FromHandle(hwnd).WorkingArea;
                    var anchor=((FrameworkElement)win.FindName("MainSurface")).PointToScreen(new Point());
                    mainLeft=anchor.X/dpi.M11;mainTop=anchor.Y/dpi.M22;
                    origin=source.CompositionTarget.TransformFromDevice.Transform(win.PointToScreen(pt));
                    maxScale=Math.Min((area.Right-anchor.X)/(baseW*dpi.M11),(area.Bottom-anchor.Y)/(baseH*dpi.M22));
                    if(DrawerOpen){
                        double horizontal=drawerOnLeft
                            ? (anchor.X-area.Left)/(DrawerWidth*dpi.M11)
                            : (area.Right-anchor.X)/((baseW+DrawerWidth)*dpi.M11);
                        maxScale=Math.Min(maxScale,horizontal);
                    }
                    pendingScale=originalScale;SetCapture(hwnd);dragging=true;
                    if(DrawerOpen){
                        // Keep the HWND stationary during capture. Only the single visual tree moves.
                        maxScale=Math.Max(originalScale,maxScale);resizeEnvelope=true;
                        Canvas.SetLeft(workspace,drawerOnLeft?DrawerWidth*(maxScale-originalScale):0);
                        DrawerBounds(mainLeft-(drawerOnLeft?DrawerWidth*maxScale:0),mainTop,(baseW+DrawerWidth)*maxScale,baseH*maxScale);
                        CompositionTarget.Rendering+=resizeFrame;
                    }
                } else {
                    if(msg==0x200&&(wp.ToInt64()&1)==0)return IntPtr.Zero;
                    var pointer=source.CompositionTarget.TransformFromDevice.Transform(win.PointToScreen(pt));
                    double dx=(pointer.X-origin.X)/baseW,dy=(pointer.Y-origin.Y)/baseH;
                    pendingScale=Math.Max(Math.Min(minScale,originalScale),Math.Min(Math.Max(originalScale,maxScale),originalScale+(Math.Abs(dx)>Math.Abs(dy)?dx:dy)));
                    if(!DrawerOpen||msg==0x202)applyResize();
                    if(msg==0x202){stopResize();ReleaseCapture();}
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
    string Off(){bool sent;return Off(out sent);}
    string Off(out bool sent){
        UIntPtr result;
        sent=simulation||SendMessageTimeout(new WindowInteropHelper(win).Handle,0x112,new UIntPtr(0xf170),new IntPtr(2),2,1500,out result)!=IntPtr.Zero;
        if(!sent)return "息屏请求失败，请重试";
        if(win.WindowState!=WindowState.Minimized)win.WindowState=WindowState.Minimized;
        return simulation?"测试：已触发息屏":"已发送息屏请求";
    }
    string WakeDisplay(){
        if(simulation)return "测试：已触发亮屏";
        // A single pulse resets the display idle timer without holding a power request.
        return SetThreadExecutionState(ES_DISPLAY_REQUIRED)!=0?"已发送亮屏请求":"亮屏请求失败，请检查系统电源设置";
    }
    const string ManualIdleFile="manual-idle-seconds.txt";
    void BuildIdle(StackPanel pane){
        // A positive value is enabled; a negative value retains the disabled threshold.
        int setting=-600, stored;
        string path=Path.Combine(folder,ManualIdleFile);
        if(!File.Exists(path))path=Path.Combine(folder,"idle-seconds.txt");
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
        var content=Row(pane,173,0);
        manualPane=Put(content,0,new StackPanel());
        planSummary=Put(content,0,new StackPanel());
        planState=Text("",15);planSummary.Children.Add(planState);
        planDetails=new StackPanel();planSummary.Children.Add(planDetails);
        planRule=SummaryRow("当前计划",36,false);
        planRange=SummaryRow("生效时段",35,false);
        planDelay=SummaryRow("无操作时长",35,false);
        planRemaining=SummaryRow("距息屏",52,true);
        AutomationProperties.SetAutomationId(planRemaining,"IdleWindowRemaining");
        var container=pane;pane=manualPane;
        idleCaption=Put(Row(pane,35,0),0,Text("连续无操作时长",13,"Mute"));
        idleValue=Put(Row(pane,42,0),0,Clock(29));
        int duration=Math.Abs(setting);
        for(int i=0;i<3;i++){
            string label=new[]{"小时","分钟","秒"}[i];var row=Row(pane,32,40,0);
            Put(row,0,Text(label,13,"Mute"));
            idleParts[i]=Put(row,1,SliderFor("无操作"+label,i==0?24:59,i==0?duration/3600:i==1?duration/60%60:duration%60));
        }
        idleSwitch=Put(Row(container,43,0),0,new CheckBox{IsChecked=setting>0});
        Name(idleSwitch,"启用无操作息屏");
        Action update=delegate{
            int seconds=IdleSeconds();
            idleSwitch.Content=idleSwitch.IsChecked==true?"关闭手动模式":"开启手动模式";
            bool manual=idleSwitch.IsChecked==true;
            manualPane.Visibility=manual?Visibility.Visible:Visibility.Collapsed;
            planSummary.Visibility=manual?Visibility.Collapsed:Visibility.Visible;
            idleValue.Text=Fmt(seconds);
        };
        update();
        Action change=delegate{update();idleDirty=true;idleSave.Restart();};
        idleSwitch.Checked+=delegate{if(IdleSeconds()==0)idleParts[1].Value=1;change();};
        idleSwitch.Unchecked+=delegate{change();};
        foreach(var part in idleParts)part.ValueChanged+=delegate{if(IdleSeconds()==0)idleSwitch.IsChecked=false;change();};
    }
    int IdleSeconds(){return (int)(idleParts[0].Value*3600+idleParts[1].Value*60+idleParts[2].Value);}
    TextBlock SummaryRow(string label,int height,bool highlight){
        var row=Row(planDetails,height,64,0);
        Put(row,0,Text(label,12,"Mute"));
        var value=highlight?Clock(25):Text("",14);
        var box=new Viewbox{Child=value,Stretch=Stretch.Uniform,StretchDirection=StretchDirection.DownOnly,
            HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Center};
        Put(row,1,box);return value;
    }
    bool PersistIdle(int signedSeconds){
        try{
            Directory.CreateDirectory(folder);string path=Path.Combine(folder,ManualIdleFile);
            File.WriteAllText(path+".tmp",signedSeconds.ToString());
            if(File.Exists(path))File.Replace(path+".tmp",path,null);else File.Move(path+".tmp",path);
            return true;
        }catch(IOException){Feedback("无操作设置未能保存。");}catch(UnauthorizedAccessException){Feedback("无权限保存无操作设置。");}
        return false;
    }
    void SaveIdle(){
        idleDirty=false;
        PersistIdle((idleSwitch.IsChecked==true?1:-1)*IdleSeconds());
    }
    void PollIdle(){
        idlePrediction=null;
        if(idleDirty&&idleSave.ElapsedMilliseconds>=350)SaveIdle();
        bool manual=idleSwitch.IsChecked==true,hasWindows=plans.Any(p=>p.IdleWindow);
        bool scheduled=!manual&&hasWindows;
        DateTime time=DateTime.Now;
        var active=scheduled&&plansEnabled?plans.Find(p=>p.Active(time)):null;
        if(!manual){
            planDetails.Visibility=active==null?Visibility.Collapsed:Visibility.Visible;
            planState.Visibility=active==null?Visibility.Visible:Visibility.Collapsed;
            planState.Text=!plansEnabled?"分时计划已暂停":"当前无生效计划";
            planRule.Text=active==null?"":active.Mode==0?new DateTime(active.DateTicks).ToString("yyyy-MM-dd"):active.Mode==1?"每天":"每周"+String.Concat(Enumerable.Range(1,7).Select(i=>i%7).Where(i=>(active.Days&(1<<i))!=0).Select(i=>"日一二三四五六"[i]));
            if(active!=null){
                int start=active.Minute*60+active.Second,end=active.EndSecond;
                string format=start%60==0&&end%60==0?"hh\\:mm":"hh\\:mm\\:ss";
                planRange.Text=TimeSpan.FromSeconds(start).ToString(format)+"–"+(end<start?"次日":"")+TimeSpan.FromSeconds(end).ToString(format);
                planDelay.Text=Fmt(active.IdleSeconds);
            }
        }
        int seconds=scheduled?(active==null?0:active.IdleSeconds):IdleSeconds();
        string context=manual?"manual:"+seconds:scheduled?(active==null?(plansEnabled?"waiting":"paused"):active.Id+":"+seconds+":"+active.Minute+":"+active.Second):"off";
        if(context!=idleContext){
            if(manual||(idleContext!=null&&idleContext.StartsWith("manual:",StringComparison.Ordinal)))idleFired=false;
            idleContext=context;sampled=false;
            idleCaption.Text="手动优先 · 无操作时长";
            if(DrawerOpen)Render();
        }
        if(!manual&&active==null)return;
        var info=new LastInputInfo{Size=(uint)Marshal.SizeOf(typeof(LastInputInfo))};
        if(!GetLastInputInfo(ref info)){sampled=false;if(active!=null)planRemaining.Text="—";return;}
        uint now=unchecked((uint)Environment.TickCount);
        uint threshold=(uint)seconds*1000U;
        if(IdleDue(now,info.Time,threshold)){
            string result=(manual?"手动无操作息屏：":"分时无操作息屏：")+Off();
            RunMonitor.Log(result);Feedback(result);
        }
        if(!idleFired)idlePrediction=time.AddMilliseconds(IdleRemaining(now,threshold));
        if(active!=null){
            uint left=IdleRemaining(now,threshold);
            var end=time.Date.AddSeconds(active.EndSecond);
            if(end<=time)end=end.AddDays(1);
            if(idlePrediction>=end)idlePrediction=null;
            planRemaining.Text=idleFired?"已触发":left>=(end-time).TotalMilliseconds?"本时段内不触发":Fmt((int)((left+999)/1000));
        }
    }
    List<string> Skippable(DateTime due,DateTime now){
        if(!plansEnabled||!reminderEnabled||now>=due||skipDeadline!=due)return new List<string>();
        return plans.Where(p=>p.On&&!p.Wake&&!p.NotifyOnly&&!p.IdleWindow&&p.Next(now)==due).Select(p=>p.Id).ToList();
    }
    void SkipTimedOff(DateTime due){
        var matches=Skippable(due,DateTime.Now);
        if(matches.Count>0)ApplySkip(due,matches);
    }
    bool ApplySkip(DateTime due,List<string> matches){
        var next=plans.Select(p=>p.Copy()).ToList();
        var ids=new HashSet<string>(matches);
        foreach(var p in next.Where(p=>ids.Contains(p.Id))){
            p.SkippedDay=due.Date.Ticks;
            if(p.Mode==0)p.On=false;
        }
        bool saved=Commit(next);
        if(!saved){
            // A failed disk write must not turn a confirmed skip into an unexpected screen-off.
            SetPlans(next);
            Feedback("本次已跳过，未能保存，重启后可能失效");
        }else Feedback("已跳过本次息屏 "+due.ToString("HH:mm:ss"));
        RunMonitor.Log(note.Text+"，匹配 "+matches.Count+" 条");
        EndReminder();
        sampled=false;idleFired=false;
        PollIdle();UpdateTimedStatus(DateTime.Now);Render();
        return saved;
    }
    void EndReminder(){
        if(skipKey!=0)UnregisterHotKey(HotWindow,SkipId);
        skipKey=0;skipDeadline=null;offToast.Hide();
    }
    void UpdateReminder(DateTime now,DateTime due){
        if(closing||!reminderEnabled||due==DateTime.MaxValue||due<=now||(due-now).TotalSeconds>reminderSeconds){
            EndReminder();return;
        }
        if(skipDeadline!=due){
            EndReminder();
            skipDeadline=due;
            if(RegisterHotKey(HotWindow,SkipId,0x4006,(uint)PreferredSkipKey))skipKey=PreferredSkipKey;
            else RunMonitor.Log("暂不息屏快捷键被占用");
            if(!silent&&!simulation)System.Media.SystemSounds.Exclamation.Play();
        }
        string label=skipKey==0?"快捷键被占用，请点击按钮":"暂不息屏 · Ctrl + Shift + F"+(skipKey-111);
        offToast.Update(due,now,dark,label,protectFullscreen);
    }
    DateTime FindNextOff(DateTime now,out DateTime timedOff,out string bestSource){
        DateTime best=DateTime.MaxValue;timedOff=DateTime.MaxValue;string source="";
        Action<DateTime,string> consider=(t,s)=>{if(t<best){best=t;source=s;}};
        bool manual=idleSwitch.IsChecked==true;
        if(plansEnabled){
            foreach(var p in plans){
                if(!p.On||p.Wake||p.NotifyOnly||(manual&&p.IdleWindow))continue;
                var next=p.Next(now);
                if(next==DateTime.MaxValue)continue;
                if(!p.IdleWindow){
                    if(next<timedOff)timedOff=next;
                    consider(next,"到点计划");
                }else if(p.IdleSeconds>0&&p.IdleSeconds<(p.EndSecond-p.Minute*60-p.Second+86400)%86400)
                    consider(next.AddSeconds(p.IdleSeconds),"分时息屏");
            }
        }
        if(elapsed.IsRunning)consider(now.AddSeconds(Math.Max(0,limit-elapsed.Elapsed.TotalSeconds)),"倒计时");
        if(idlePrediction.HasValue)consider(idlePrediction.Value,manual?"手动无操作":"分时息屏");
        bestSource=source;
        return best;
    }
    void UpdateTimedStatus(DateTime now){
        DateTime timedOff;string source;
        DateTime best=FindNextOff(now,out timedOff,out source);
        string display=best==DateTime.MaxValue?"暂无":(best.Date==now.Date?"":best.Date==now.Date.AddDays(1)?"明天 ":best.ToString("yyyy-MM-dd "))+best.ToString("HH:mm:ss")+" · "+source;
        if(forecast.Text!=display)forecast.Text=display;
        UpdateReminder(now,timedOff);
    }
    uint IdleRemaining(uint now,uint threshold){
        uint elapsed=Math.Min(unchecked(now-armedAt),unchecked(now-lastInput));
        return elapsed>=threshold?0:threshold-elapsed;
    }
    bool IdleDue(uint now,uint input,uint threshold){
        // Arm from startup or resume, never immediately from stale pre-launch inactivity.
        if(!sampled||unchecked(now-lastPoll)>5000)armedAt=now;
        if(input!=lastInput){idleFired=false;armedAt=now;}
        sampled=true;lastPoll=now;lastInput=input;
        if(idleFired||IdleRemaining(now,threshold)>0)return false;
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
    static string WindowRange(ScreenPlan p){
        int start=p.Minute*60+p.Second;
        return Fmt(start)+" 至 "+(p.EndSecond<start?"次日 ":"")+Fmt(p.EndSecond);
    }
    static string IdleDuration(int n){
        return String.Join("",new[]{n>=3600?n/3600+"小时":"",n/60%60>0?n/60%60+"分钟":"",n%60>0?n%60+"秒":""});
    }
    Func<int> WindowTime(StackPanel pane,string label,int? initial,Action changed){
        var title=Row(pane,29,0,100);Put(title,0,Text(label));var clock=Put(title,1,Clock(19));
        var parts=new Slider[3];var numbers=new TextBlock[3];
        int value=initial.GetValueOrDefault();bool chosen=initial.HasValue;
        Func<int> read=()=> (int)(parts[0].Value*3600+parts[1].Value*60+parts[2].Value);
        for(int i=0;i<3;i++){
            var line=Row(pane,27,27,0,34);
            string unit=new[]{"时","分","秒"}[i];Put(line,0,Text(unit,13,"Mute"));
            parts[i]=Put(line,1,SliderFor(label+unit,i==0?23:59,i==0?value/3600:i==1?value/60%60:value%60));
            numbers[i]=Put(line,2,Clock(15));numbers[i].TextAlignment=TextAlignment.Right;
        }
        Action render=()=>{clock.Text=chosen?Fmt(read()):"未设置";for(int i=0;i<3;i++)numbers[i].Text=chosen?parts[i].Value.ToString("00"):"--";};
        Action choose=()=>{chosen=true;render();changed();};
        foreach(var part in parts){
            part.ValueChanged+=delegate{choose();};
            part.PreviewMouseLeftButtonDown+=delegate{choose();};
            part.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Home||e.Key==Key.End||e.Key==Key.Left||e.Key==Key.Right||e.Key==Key.Up||e.Key==Key.Down)choose();};
        }
        render();return ()=>chosen?read():-1;
    }
    void WindowEditor(ScreenPlan old){
        int start=(int)(sliders[3].Value*3600+sliders[4].Value*60+sliders[5].Value);
        var pane=Dialog(old==null?"添加分时息屏计划":"编辑分时息屏计划");
        pane.Children.Add(Text(rules[Mode].Content.ToString(),13,"Mute"));
        pane.Width=420;
        Action refresh=delegate{};
        var from=WindowTime(pane,"开始时间",old==null?(int?)null:start,()=>refresh());
        var to=WindowTime(pane,"结束时间",old==null?(int?)null:old.EndSecond,()=>refresh());
        var idle=WindowTime(pane,"连续无操作时长",old==null?(int?)null:old.IdleSeconds,()=>refresh());
        var msg=Text("",13,"Mute");msg.TextWrapping=TextWrapping.Wrap;msg.Height=45;pane.Children.Add(msg);
        var buttons=Row(pane,42,0,0);Put(buttons,0,Btn("取消",Dismiss));var submit=Put(buttons,1,Btn("保存时段",()=>{
            int a=from(),b=to(),n=idle();
            var p=new ScreenPlan{Id=old==null?Guid.NewGuid().ToString():old.Id,IdleWindow=true,On=old==null||old.On,
                Mode=Mode,Days=weekMask,DateTicks=date.Ticks,Minute=a/60,Second=a%60,EndSecond=b,IdleSeconds=n};
            p.KeepMatchingSkips(old);
            string error=p.WindowError(DateTime.Now);
            if(error!=null){msg.Text=error;return;}
            var conflict=plans.Find(x=>x.Id!=p.Id&&p.Overlaps(x));
            if(conflict!=null){msg.Text="与已有时段冲突："+WindowRange(conflict)+"。请调整时间。";return;}
            var next=plans.Where(x=>x.Id!=p.Id).ToList();next.Add(p);
            if(!Commit(next)){msg.Text="保存失败，请检查文件写入权限后重试。";return;}
            Dismiss();ShowSavedPlan(p);Feedback("已保存时段："+WindowRange(p));OpenDrawer();RevealSelected();
        }));
        refresh=()=>{submit.IsEnabled=from()>=0&&to()>=0&&idle()>=0;};refresh();
    }
    ScreenPlan Pick{get{return plans.Find(x=>x.Id==selected);}}
    void SetPlans(List<ScreenPlan> next){plans=next;planRevision=Guid.NewGuid().ToString("N");}
    bool Commit(List<ScreenPlan> next){if(locked)return false;try{Directory.CreateDirectory(folder);File.WriteAllText(file+".tmp",json.Serialize(next));if(File.Exists(file))File.Replace(file+".tmp",file,null);else File.Move(file+".tmp",file);SetPlans(next);return true;}catch(Exception ex){Feedback("计划未保存："+ex.Message);return false;}}
    void RefreshRows(){foreach(var row in rows.Children.OfType<Button>())PaintRow(row);Actions();}
    void SetPlanAction(bool wake,bool enabled,bool notify=false){pointActions[notify?2:wake?1:0].IsChecked=true;foreach(var option in pointActions)option.IsEnabled=enabled;}
    void EndEdit(){editing=null;windowPlan.IsEnabled=!locked;SetPlanAction(false,!locked);save.Content="添加计划";cancel.Visibility=Visibility.Hidden;RefreshRows();}
    bool ConflictingAction(ScreenPlan candidate,DateTime now){
        var other=plans.Find(x=>x.Id!=candidate.Id&&candidate.IsOppositeConflict(x,now));
        if(other==null)return false;
        Feedback("计划冲突："+Fmt(other.Minute*60+other.Second)+" 已有"+(other.Wake?"亮屏":"息屏")+"计划。");
        return true;
    }
    void Save(){
        var old=plans.Find(x=>x.Id==editing);
        if(old!=null&&old.IdleWindow){WindowEditor(old);return;}
        var p=new ScreenPlan{
            Id=editing??Guid.NewGuid().ToString(),Mode=Mode,DateTicks=date.Ticks,Days=weekMask,
            Minute=(int)(sliders[3].Value*60+sliders[4].Value),Second=(int)sliders[5].Value,
            On=old==null||old.On||(old.Mode==0&&(old.LastDay!=0||old.SkippedDay!=0)),
            Wake=pointActions[1].IsChecked==true,NotifyOnly=pointActions[2].IsChecked==true
        };
        if(p.Mode==2&&p.Days==0){Feedback("请选择至少一个星期。");return;}
        if(p.NotifyOnly){
            if(ExpiredPoint(p,old,DateTime.Now)){Feedback("请选择未来的日期和时间。");return;}
            MessageEditor(p,old);
        }else SavePoint(p);
    }

    // Text distinguishes reminders but does not rearm a time that has already fired.
    static bool SameSchedule(ScreenPlan a,ScreenPlan b){
        return PlanMark.KindOf(a)==PlanMark.KindOf(b)&&a.Start==b.Start&&a.Mode==b.Mode
            &&(a.Mode!=0||a.DateTicks==b.DateTicks)&&(a.Mode!=2||a.Days==b.Days)
            &&(!a.IdleWindow||(a.EndSecond==b.EndSecond&&a.IdleSeconds==b.IdleSeconds));
    }

    static bool ExpiredPoint(ScreenPlan p,ScreenPlan old,DateTime now){
        return p.Mode==0&&new DateTime(p.DateTicks).AddSeconds(p.Start)<=now&&
            !(p.NotifyOnly&&old!=null&&SameSchedule(p,old));
    }

    bool SavePoint(ScreenPlan p){
        var old=plans.Find(x=>x.Id==p.Id);
        var now=DateTime.Now;
        if(ExpiredPoint(p,old,now)){Feedback("请选择未来的日期和时间。");return false;}
        if(p.NotifyOnly&&old!=null&&SameSchedule(p,old)){
            // The reminder may have fired while its text was being edited.
            string message=p.Message;
            p=old.Copy();
            p.Message=message;
        }else{
            p.KeepMatchingSkips(old);
            p.ArmedAt=now;
        }
        if(ConflictingAction(p,now))return false;
        var next=new List<ScreenPlan>(plans);
        if(old==null)next.Add(p);else next[next.IndexOf(old)]=p;
        if(!Commit(next))return false;
        if(p.NotifyOnly)Dismiss();
        ShowSavedPlan(p);
        Feedback(old==null?"计划已添加":"计划已更新");
        if(old==null)OpenDrawer();else if(DrawerOpen&&!drawerClosing)RevealSelected();
        return true;
    }

    void MessageEditor(ScreenPlan p,ScreenPlan old){
        var pane=Dialog("提醒内容（选填）");
        pane.Width=400;
        var input=new TextBox{
            Text=old!=null&&old.NotifyOnly?old.Message??"":"",
            Height=86,FontSize=15,TextWrapping=TextWrapping.Wrap,
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            Margin=new Thickness(0,12,0,0),Padding=new Thickness(11,8,11,8)
        };
        Name(input,"提醒内容");
        pane.Children.Add(input);
        var meta=Row(pane,36,24,0,72);
        Put(meta,0,Glyph(icons[(int)PlanKind.Notice],15,"NoticeColor")).HorizontalAlignment=HorizontalAlignment.Left;
        string context=Fmt(p.Start)+" · "+FullRule(p);
        var hint=Put(meta,1,Text(context,13,"Mute"));
        var counter=Put(meta,2,Text("",13,"Mute"));
        counter.TextAlignment=TextAlignment.Right;
        Name(counter,"提醒字数");
        var buttons=Row(pane,42,0,0);
        Put(buttons,0,Btn("取消",Dismiss));
        var submit=Put(buttons,1,Btn("保存提醒",()=>{
            if(!SavePoint(p)){
                hint.Text=note.Text;
                hint.SetResourceReference(TextBlock.ForegroundProperty,"NoticeColor");
            }
        }));
        submit.IsDefault=true;
        submit.SetResourceReference(Control.BackgroundProperty,"Active");
        submit.SetResourceReference(Control.ForegroundProperty,"ActiveInk");
        Action refresh=()=>{
            p.Message=ScreenPlan.CleanMessage(input.Text);
            int length=ScreenPlan.MessageLength(p.Message);
            bool valid=length<=ScreenPlan.MessageLimit;
            submit.IsEnabled=valid;
            counter.Text=length+" / "+ScreenPlan.MessageLimit;
            hint.Text=valid?context:"提醒内容最多 "+ScreenPlan.MessageLimit+" 字。";
            hint.SetResourceReference(TextBlock.ForegroundProperty,valid?"Mute":"NoticeColor");
            counter.SetResourceReference(TextBlock.ForegroundProperty,valid?"Mute":"NoticeColor");
        };
        input.TextChanged+=delegate{refresh();};
        refresh();
        input.Focus();
        input.CaretIndex=input.Text.Length;
    }
    void Edit(){var p=Pick;if(p==null||editing!=null)return;editing=p.Id;date=new DateTime(p.DateTicks);weekMask=p.Days;rules[p.Mode].IsChecked=true;RuleChanged();sliders[3].Value=p.Minute/60;sliders[4].Value=p.Minute%60;sliders[5].Value=p.Second;SetPlanAction(!p.IdleWindow&&p.Wake,!p.IdleWindow,p.NotifyOnly);windowPlan.IsEnabled=false;save.Content=p.IdleWindow?"设置时段":"保存修改";cancel.Visibility=Visibility.Visible;RefreshRows();win.Activate();sliders[3].Focus();}
    void Pause(){
        var p=Pick;if(p==null)return;
        var next=plans.Select(x=>x.Copy()).ToList();
        var candidate=next.Find(x=>x.Id==p.Id);candidate.On=!p.On;
        var now=DateTime.Now;
        candidate.ArmedAt=now;
        if(candidate.On&&candidate.Mode==0&&candidate.DateSkipError(new DateTime(candidate.DateTicks),now)!=null){Feedback("请选择未来的时间再启用。");return;}
        if(!ConflictingAction(candidate,now)&&Commit(next))Render();
    }
    void Actions(){
        var p=Pick;
        edit.IsEnabled=p!=null&&editing==null;
        pause.IsEnabled=delete.IsEnabled=p!=null;
        pause.Content=p==null||p.On?"暂停":"启用";
        if(DrawerOpen)RefreshDateAction(p,DateTime.Now);
    }
    void SortPlans(bool byTime){
        sortDescending=sortByTime==byTime&&!sortDescending;sortByTime=byTime;Render();
        RevealSelected();
    }
    void Tick(){if(elapsed.IsRunning){int left=(int)Math.Ceiling(limit-elapsed.Elapsed.TotalSeconds);if(left<=0){elapsed.Reset();EnableDuration(true);Sync();status.Text=Off();RunMonitor.Log("倒计时息屏："+status.Text);}else duration.Text=Fmt(left);}
        TickPlans(DateTime.Now,noticeToast.Push);
    }

    void TickPlans(DateTime t,Action<ICollection<NoticeStack.Notice>> showNotices){
        var prev=previous;previous=t;if(prev.Ticks/TimeSpan.TicksPerSecond==t.Ticks/TimeSpan.TicksPerSecond)return;
        bool refresh=prev.Minute!=t.Minute||prev.Date!=t.Date;
        if(plansEnabled&&t>=prev&&(t-prev).TotalSeconds<=3){
            var due=plans.Where(p=>p.On&&!p.IdleWindow).Select(p=>new {Plan=p,At=p.NextForTick(prev,t)}).Where(d=>d.At<=t).ToList();
            if(due.Count>0){
                refresh=true;
                var next=plans.Select(p=>p.Copy()).ToList();
                bool full=false;
                if(protectFullscreen)ScheduledOffToast.ForegroundScreen(out full);
                foreach(var d in due){
                    var p=next.Find(x=>x.Id==d.Plan.Id);
                    if(full&&!p.Wake&&!p.NotifyOnly)p.SkippedDay=d.At.Date.Ticks;
                    else p.LastDay=d.At.Date.Ticks;
                    if(p.Mode==0)p.On=false;
                }
                if(Commit(next)){
                    var notices=due.Where(d=>d.Plan.NotifyOnly).OrderBy(d=>d.At)
                        .Select(d=>new NoticeStack.Notice(d.At,d.Plan.Message)).ToList();
                    if(notices.Count>0){
                        var atTime=notices[notices.Count-1].At;
                        showNotices(notices);
                        if(!silent&&!simulation)System.Media.SystemSounds.Exclamation.Play();
                        Feedback(atTime.ToString("HH:mm:ss")+"  已提醒");
                        RunMonitor.Log("仅提醒 "+atTime.ToString("yyyy-MM-dd HH:mm:ss")+"，命中 "+notices.Count+" 条");
                    }
                    due.RemoveAll(d=>d.Plan.NotifyOnly);
                    if(due.Count==0){Render();return;}
                    // If one dispatch spans several due seconds, only apply the final display state.
                    var last=due.Max(d=>d.At);
                    var actions=due.Where(d=>d.At==last).Select(d=>d.Plan.Wake).Distinct().ToArray();
                    if(actions.Length==1&&!actions[0])EndReminder();
                    string result=actions.Length!=1?"亮屏与息屏计划冲突，已跳过":actions[0]?WakeDisplay():full?"全屏保护，已跳过本次息屏":Off();
                    RunMonitor.Log("到点计划 "+last.ToString("yyyy-MM-dd HH:mm:ss")+"，命中 "+due.Count+" 条："+result);
                    Feedback(last.ToString("HH:mm:ss")+"  "+result);
                }else RunMonitor.Log("计划执行状态保存失败，未执行："+note.Text);
            }
        }
        if(refresh)Render();
        else if(DrawerOpen&&dateAction.IsEnabled&&t.Ticks>=dateActionUntil)Actions();
    }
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
        BuildPlanHeader(top);
        var bottom=new StackPanel();DockPanel.SetDock(bottom,Dock.Bottom);pane.Children.Add(bottom);
        drawerNote=Text("",12,"Mute");bottom.Children.Add(drawerNote);
        var a=Row(bottom,40,0,126,0,0);
        edit=Put(a,0,Btn("编辑",Edit));
        dateAction=Put(a,1,Btn("",ToggleDateSkip));
        ToolTipService.SetShowOnDisabled(dateAction,true);
        pause=Put(a,2,Btn("暂停",Pause));
        delete=Put(a,3,Btn("删除",ConfirmDelete));
        BuildPlanList(pane);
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
        double extension=DrawerWidth*scale;
        bool left=shiftLeft<0 && shiftTop==0 && scale==workspaceScale.ScaleX &&
            anchor.X-extension*dpi.M11>=area.Left && anchor.X+body.Width*scale*dpi.M11<=area.Right+1;
        drawerSurface.Margin=left?new Thickness(0,0,DrawerGap,0):new Thickness(DrawerGap,0,0,0);
        Canvas.SetLeft(drawerContent,left?DrawerPad:double.NaN);
        Canvas.SetRight(drawerContent,left?double.NaN:DrawerPad);
        fold.Content=left?"收起 ›":"‹ 收起";
        expandedWidth=w;expandedHeight=h;
        drawerOnLeft=left;
        stationaryDrawer=left||(shiftLeft==0&&shiftTop==0&&scale==workspaceScale.ScaleX);
        if(left)shiftLeft=-extension;
        workspace.Children.Insert(left?0:1,drawer);
        Render();
        SlideDrawer(true);
        fold.Focus();
        RevealSelected();
    }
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
        else {drawerLeft=win.Left-(drawerOnLeft&&drawerProgress>0?1:drawerProgress)*shiftLeft;drawerTop=win.Top-drawerProgress*shiftTop;}
        double from=drawerProgress,to=opening?1:0;
        var body=(FrameworkElement)win.FindName("MainSurface");
        drawerClosing=!opening;drawer.IsHitTestVisible=opening;
        if(stationaryDrawer&&opening&&from==0){
            Canvas.SetLeft(workspace,-shiftLeft);
            DrawerBounds(drawerLeft+shiftLeft,drawerTop,expandedWidth,expandedHeight);
        }
        Action<double> apply=p=>{
            drawerProgress=p;
            if(stationaryDrawer){
                drawer.Width=DrawerWidth*p;
                Canvas.SetLeft(workspace,(1-p)*(-shiftLeft));
                return;
            }
            double w=foldedWidth+(expandedWidth-foldedWidth)*p,h=foldedHeight+(expandedHeight-foldedHeight)*p;
            workspaceScale.ScaleX=workspaceScale.ScaleY=Math.Min(w/body.Width,h/body.Height);
            drawer.Width=p==1?DrawerWidth:Math.Max(0,w*body.Height/h-body.Width);
            DrawerBounds(drawerLeft+shiftLeft*p,drawerTop+shiftTop*p,w,h);
        };
        Action finish=()=>{
            apply(to);if(opening)return;
            workspace.Children.Remove(drawer);
            if(stationaryDrawer){
                Canvas.SetLeft(workspace,0);
                DrawerBounds(drawerLeft,drawerTop,foldedWidth,foldedHeight);
            }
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
    void Calendar(DateTime selection,bool timeline=false)
    {
        var pane=timeline?Dialog("选择计划日期",true):Dialog("选择执行日期",false,rules[0]);
        KeyboardNavigation.SetTabNavigation(pane,KeyboardNavigationMode.Cycle);
        var first=new DateTime(selection.Year,selection.Month,1);
        var nav=Row(pane,42,48,0,48);
        if(timeline)nav.Margin=new Thickness(0,8,0,0);
        var prev=Put(nav,0,new Button{Content=DateChevron(true)});Name(prev,"上个月");
        var cap=Put(nav,1,Text("",timeline?16:14));cap.TextAlignment=TextAlignment.Center;
        var next=Put(nav,2,new Button{Content=DateChevron(false)});Name(next,"下个月");
        var grid=new UniformGrid{Columns=7,Rows=7,Height=7*(timeline?40:34)};
        pane.Children.Add(grid);

        Action<DateTime> choose=day=>{
            Dismiss();
            if(timeline)SelectChartDay(day);
            else{date=day;RuleChanged();}
        };
        // Keep the dialog, navigation and focus in place when changing months.
        Action<int> showMonth=offset=>{
            first=first.AddMonths(offset);
            prev.IsEnabled=first>DateTime.MinValue;
            next.IsEnabled=first.Year<9999||first.Month<12;
            cap.Text=first.ToString("yyyy 年 M 月");
            grid.Children.Clear();
            foreach(char c in "一二三四五六日"){
                var t=Text(c.ToString(),12,"Mute");
                t.TextAlignment=TextAlignment.Center;
                grid.Children.Add(t);
            }
            int leading=((int)first.DayOfWeek+6)%7;
            int days=DateTime.DaysInMonth(first.Year,first.Month);
            // Only the timeline offers the neighbouring dates in the six-week grid.
            int start=timeline&&prev.IsEnabled?-leading:0;
            int end=timeline&&next.IsEnabled?42-leading:days;
            for(int i=0;i<leading+start;i++)grid.Children.Add(new Border());
            for(int index=start;index<end;index++){
                var day=first.AddDays(index);
                var button=Btn(day.Day.ToString(),()=>choose(day));
                button.Padding=new Thickness(1);
                Name(button,day.ToString("yyyy-MM-dd"));
                if(timeline)TimelineCalendarDay(button,day,day==selection,day.Month!=first.Month);
                else if(day==selection)button.SetResourceReference(Control.BackgroundProperty,"Line");
                grid.Children.Add(button);
            }
        };
        prev.Click+=delegate{showMonth(-1);};
        next.Click+=delegate{showMonth(1);};
        showMonth(0);
        if(timeline){
            var footer=Row(pane,42,0,108,82);
            footer.Margin=new Thickness(0,8,0,0);
            var key=Put(footer,0,new StackPanel{Orientation=Orientation.Horizontal});
            key.Children.Add(SkipDot(false));
            var legend=Text("有跳过记录",13,"Mute");
            legend.Margin=new Thickness(7,0,0,0);
            key.Children.Add(legend);
            Put(footer,1,Btn("回到今天",()=>choose(DateTime.Today)));
            Put(footer,2,Btn("取消",Dismiss));
        }else pane.Children.Add(Btn("取消",Dismiss));
        if(prev.IsEnabled)prev.Focus();else next.Focus();
    }
}
