using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Forms = System.Windows.Forms;

internal sealed class ScheduledOffToast : IDisposable
{
    const int GwlExStyle = -20, ExTransparent = 0x20, ExToolWindow = 0x80,
              ExAppWindow = 0x40000, ExNoActivate = 0x08000000;
    const uint NoSize = 0x1, NoZOrder = 0x4, NoActivate = 0x10;
    const double ActionInset = 8, SkipWidth = 88, CloseSize = 28, ActionGap = 10;
    const double ActionWidth = SkipWidth + ActionGap + CloseSize;
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    static extern int GetStyle(IntPtr hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    static extern int SetStyle(IntPtr hwnd, int index, int value);
    [DllImport("user32.dll")]
    static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint flags);

    Window window, actionWindow;
    public Action<DateTime> SkipRequested;
    SoftUI.ContinuousBorder surface;
    TextBlock heading, countdown;
    System.Windows.Shapes.Path icon;
    DateTime? deadline, dismissedDeadline;
    bool? darkTheme;
    bool disposed;

    [DllImport("user32")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32")] static extern IntPtr GetShellWindow();
    [DllImport("user32")] static extern bool GetClientRect(IntPtr hwnd, out System.Drawing.Rectangle rect);
    [DllImport("user32")] static extern bool ClientToScreen(IntPtr hwnd, ref System.Drawing.Point point);
    [DllImport("user32", CharSet=CharSet.Unicode)]
    static extern int GetClassName(IntPtr hwnd, System.Text.StringBuilder name, int max);

    public static Forms.Screen ForegroundScreen(out bool full)
    {
        full = false;
        var hwnd = GetForegroundWindow();
        var name = new System.Text.StringBuilder(64);
        if (hwnd == IntPtr.Zero || hwnd == GetShellWindow() ||
            GetClassName(hwnd,name,name.Capacity)==0 || name.ToString()=="WorkerW" || name.ToString()=="Progman")
            return Forms.Screen.FromPoint(Forms.Cursor.Position);
        var screen = Forms.Screen.FromHandle(hwnd);
        var origin = new System.Drawing.Point();
        System.Drawing.Rectangle client;
        // Client coordinates start at zero. A maximized window's frame is not game content.
        if (GetClientRect(hwnd,out client) && ClientToScreen(hwnd,ref origin)) {
            client.Location = origin;
            full = client.Contains(screen.Bounds);
        }
        return screen;
    }

    internal static string LeadTime(int seconds)
    {
        if (seconds < 60) return seconds + " 秒";
        int rest = seconds % 60;
        return seconds / 60 + (rest == 0 ? " 分钟" : " 分 " + rest + " 秒");
    }

    string placedOn;
    public void Update(DateTime due, DateTime now, bool dark, string shortcut, bool protect)
    {
        // The scheduler still owns the shortcut and CLI skip window after the user hides the toast.
        if (disposed || dismissedDeadline == due) return;
        var left = due - now;
        if (left <= TimeSpan.Zero) { Hide(); return; }
        if (window == null) CreateWindow();
        if (darkTheme != dark) Theme(dark);
        int seconds = (int)Math.Ceiling(left.TotalSeconds);
        bool full;
        var screen = ForegroundScreen(out full);
        heading.Text = shortcut;
        if (protect && full) countdown.Text = "保持全屏将跳过本次";
        else countdown.Text = seconds < 60 ? "还有 " + LeadTime(seconds) + "即将息屏" : LeadTime(seconds) + "后息屏";
        if (deadline == due) {
            if (placedOn != screen.DeviceName) Place(screen);
            return;
        }
        deadline = due;
        double from = window.IsVisible ? surface.Opacity : 0;
        SetFade(left, from);
        if (!window.IsVisible) window.Show();
        Place(screen);
        if (!actionWindow.IsVisible) actionWindow.Show();
    }

    internal static Window Popup(string title, UIElement content, double width, double height, bool passThrough = false)
    {
        var popup = new Window {
            Title = title, Width = width, Height = height, FontFamily = new FontFamily("Microsoft YaHei UI"),
            WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent,
            ResizeMode = ResizeMode.NoResize, ShowActivated = false, ShowInTaskbar = false, Topmost = true,
            Focusable = false, WindowStartupLocation = WindowStartupLocation.Manual, Content = content
        };
        if (!passThrough) popup.Resources.MergedDictionaries.Add(Application.Current.MainWindow.Resources);
        popup.SourceInitialized += delegate {
            var hwnd = new WindowInteropHelper(popup).Handle;
            int style = (GetStyle(hwnd, GwlExStyle) | ExNoActivate | ExToolWindow) & ~ExAppWindow;
            SetStyle(hwnd, GwlExStyle, passThrough ? style | ExTransparent : style);
            if (passThrough) return;
            HwndSource.FromHwnd(hwnd).AddHook(delegate(IntPtr h,int msg,IntPtr w,IntPtr l,ref bool handled){
                if(msg!=0x21)return IntPtr.Zero;
                handled=true;return new IntPtr(3); // WM_MOUSEACTIVATE: MA_NOACTIVATE
            });
        };
        return popup;
    }

    void CreateWindow()
    {
        var body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(43) });
        body.ColumnDefinitions.Add(new ColumnDefinition());
        icon = new System.Windows.Shapes.Path {
            Width = 26, Height = 24, HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center, Stretch = Stretch.Uniform,
            StrokeThickness = 1.6, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            Data = Geometry.Parse("M5,3 H23 Q26,3 26,6 V17 Q26,20 23,20 H5 Q2,20 2,17 V6 Q2,3 5,3 Z M14,20 V24 M9,24 H19")
        };
        body.Children.Add(icon);
        var copy = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        heading = new TextBlock { Text = "定时息屏", FontSize = 12 };
        countdown = new TextBlock { FontSize = 18, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0,2,0,0) };
        AutomationProperties.SetAutomationId(countdown, "ScheduledOffCountdown");
        copy.Children.Add(heading); copy.Children.Add(countdown);
        Grid.SetColumn(copy, 1); body.Children.Add(copy);
        surface = new SoftUI.ContinuousBorder {
            CornerRadius = new CornerRadius(18), BorderThickness = new Thickness(1),
            Padding = new Thickness(18,0,ActionWidth + ActionInset + 6,0), Child = body, IsHitTestVisible = false
        };
        // Only the two buttons share an interactive window. The message stays click-through.
        window = Popup("即将息屏提醒", surface, 368, 78, true);
        var actions = new Grid();
        var style = (Style)Application.Current.MainWindow.FindResource(typeof(Button));
        var skip = new Button {
            Content = "暂不息屏", Focusable = false, Margin = new Thickness(0), FontSize = 14,
            Style = style, Width = SkipWidth, Height = 38, Padding = new Thickness(6,0,6,0),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom
        };
        skip.SetResourceReference(Control.BackgroundProperty,"Active");
        skip.SetResourceReference(Control.ForegroundProperty,"ActiveInk");
        skip.Click += delegate {
            if (deadline.HasValue && SkipRequested != null) SkipRequested(deadline.Value);
        };
        actions.Children.Add(skip);
        var close = new Button {
            Content = RoundApp.Glyph("M18 6 6 18 M6 6l12 12", 12, "Mute"),
            Focusable = false, Margin = new Thickness(0), Padding = new Thickness(0),
            Style = style, Width = CloseSize, Height = CloseSize,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
            ToolTip = "仅关闭提醒，到点仍会息屏"
        };
        AutomationProperties.SetName(close, "关闭息屏提醒");
        AutomationProperties.SetHelpText(close, (string)close.ToolTip);
        close.Click += delegate {
            if (!deadline.HasValue) return;
            dismissedDeadline = deadline;
            Hide();
        };
        actions.Children.Add(close);
        actionWindow = Popup("息屏提醒操作", actions, ActionWidth, 50);
        actions.SetBinding(UIElement.OpacityProperty,new System.Windows.Data.Binding("Opacity"){Source=surface});
    }

    static Brush ColorBrush(string hex) { return (Brush)new BrushConverter().ConvertFromString(hex); }

    void Theme(bool dark)
    {
        darkTheme = dark;
        surface.Background = ColorBrush(dark ? "#282D30" : "#F6F8F8");
        surface.BorderBrush = ColorBrush(dark ? "#465254" : "#BAC8C5");
        heading.Foreground = ColorBrush(dark ? "#B7C3C1" : "#4E6660");
        countdown.Foreground = ColorBrush(dark ? "#F0F3F2" : "#172B27");
        icon.Stroke = ColorBrush(dark ? "#94E5CD" : "#187562");
    }

    internal static void PlacePopup(Window popup, Forms.Screen screen, double right, double bottom)
    {
        var area = screen.WorkingArea;
        var src = (HwndSource)PresentationSource.FromVisual(popup);
        // Moving between different DPI monitors can change the window's device transform.
        for (int i = 0; i < 2; i++) {
            var scale = src.CompositionTarget.TransformToDevice;
            int x = Math.Max(area.Left, area.Right - (int)Math.Ceiling((popup.Width + right) * scale.M11));
            int y = Math.Max(area.Top, area.Bottom - (int)Math.Ceiling((popup.Height + bottom) * scale.M22));
            SetWindowPos(src.Handle, IntPtr.Zero, x, y, 0, 0, NoSize | NoZOrder | NoActivate);
            if (scale == src.CompositionTarget.TransformToDevice) break;
        }
    }

    void Place(Forms.Screen screen)
    {
        placedOn = screen.DeviceName;
        PlacePopup(window, screen, 16, 16);
        if(actionWindow.Owner==null)actionWindow.Owner=window;
        var point=window.PointToScreen(new Point(window.Width-actionWindow.Width-ActionInset,ActionInset));
        var actionHandle=new WindowInteropHelper(actionWindow).EnsureHandle();
        SetWindowPos(actionHandle,IntPtr.Zero,(int)Math.Round(point.X),(int)Math.Round(point.Y),0,0,NoSize|NoZOrder|NoActivate);
    }

    void SetFade(TimeSpan left, double from)
    {
        surface.BeginAnimation(UIElement.OpacityProperty, null);
        surface.Opacity = 1;
        if (!SystemParameters.ClientAreaAnimation) return;
        double ms = left.TotalMilliseconds;
        var fade = new DoubleAnimationUsingKeyFrames { Duration = new Duration(left) };
        var enter = TimeSpan.FromMilliseconds(Math.Min(160, ms * .2));
        var exit = TimeSpan.FromMilliseconds(Math.Max(0, ms - Math.Min(570, ms * .4)));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(from, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(enter)));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(exit)));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(left)));
        surface.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    public void Hide()
    {
        if (!deadline.HasValue) return;
        deadline = null;
        if(actionWindow!=null)actionWindow.Hide();
        window.Hide();
        surface.BeginAnimation(UIElement.OpacityProperty, null);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        Hide();
        if (window != null) window.Close();
    }
}
