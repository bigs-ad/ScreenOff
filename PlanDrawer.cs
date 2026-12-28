using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

internal sealed partial class RoundApp
{
    const double AxisStart = 98, AxisWidth = 294, LaneY = 42, LanePitch = 33;
    static readonly int[] planWidths = {96, 96, 82, 73, 43};
    static readonly string[] kindNames = {"息屏", "亮屏", "仅提醒", "分时息屏"};
    static readonly string[] kindBrushes = {"OffColor", "WakeColor", "NoticeColor", "WindowColor"};
    static readonly string[] lightPlanColors = {"#265FA5","#945409","#9D3773","#116954","#D4E6E3","#B5E3D6"};
    // Lucide 0.468.0, converted to WPF path geometry. See Lucide-LICENSE.txt.
    static readonly string[] icons = {
        "M12 3a6 6 0 0 0 9 9 9 9 0 1 1-9-9Z",
        "M12 8a4 4 0 1 0 0 8a4 4 0 1 0 0-8 M12 2v2 M12 20v2 M4.93 4.93l1.41 1.41 M17.66 17.66l1.41 1.41 M2 12h2 M20 12h2 M6.34 17.66l-1.41 1.41 M19.07 4.93l-1.41 1.41",
        "M10.268 21a2 2 0 0 0 3.464 0 M3.262 15.326A1 1 0 0 0 4 17h16a1 1 0 0 0 .74-1.673C19.41 13.956 18 12.499 18 8A6 6 0 0 0 6 8c0 4.499-1.411 5.956-2.738 7.326",
        "M10 2H14 M12 14L15 11 M12 6a8 8 0 1 0 0 16a8 8 0 1 0 0-16"
    };
    readonly Button[] laneButtons = new Button[4];
    Canvas marks;
    ScrollViewer planScroll;
    Button dayTitle, resetFilter, dateAction;
    TextBlock dayCaption;
    long dateActionUntil;
    string carryId;
    DateTime? chartDate;
    DateTime renderedDate;
    PlanKind? kindFilter;
    HashSet<string> clusterIds;

    void DrawerPalette(bool night)
    {
        var colors = night ? new[]{"#9CBFFF","#FFD17A","#F7ABD6","#86E2C6","#394B4A","#315C54"} : lightPlanColors;
        var keys = kindBrushes.Concat(new[]{"PlanSelected","PlanEditing"}).ToArray();
        for(int i=0;i<keys.Length;i++)
            win.Resources[keys[i]]=new SolidColorBrush((Color)ColorConverter.ConvertFromString(colors[i]));
    }

    internal static FrameworkElement Glyph(string path, double size, string color)
    {
        var icon = new System.Windows.Shapes.Path {
            Data=Geometry.Parse(path), Width=size, Height=size, Stretch=Stretch.Uniform,
            StrokeThickness=1.7, StrokeLineJoin=PenLineJoin.Round, StrokeStartLineCap=PenLineCap.Round,
            StrokeEndLineCap=PenLineCap.Round, VerticalAlignment=VerticalAlignment.Center
        };
        icon.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty,color);
        return icon;
    }

    static StackPanel KindLabel(int index,string actionText=null)
    {
        var label=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
        label.Children.Add(Glyph(icons[index],16,kindBrushes[index]));
        var caption=actionText==null ? Text(kindNames[index],13,kindBrushes[index]) :
            new TextBlock{Text=actionText,VerticalAlignment=VerticalAlignment.Center};
        caption.Margin=new Thickness(6,0,0,0);
        label.Children.Add(caption);
        return label;
    }

    static Button FlatButton(string name, Action click)
    {
        var button=Btn("",click);
        button.Margin=new Thickness(0);
        button.Padding=new Thickness(0);
        button.Background=Brushes.Transparent;
        Name(button,name);
        return button;
    }

    static void At(Canvas canvas,FrameworkElement child,double x,double y,double width,double height)
    {
        child.Width=width;
        child.Height=height;
        Canvas.SetLeft(child,x);
        Canvas.SetTop(child,y);
        canvas.Children.Add(child);
    }

    static FrameworkElement DateChevron(bool previous)
    {
        return Glyph(previous?"M15 18l-6-6 6-6":"M9 18l6-6-6-6",13,"Mute");
    }

    void BuildPlanHeader(StackPanel top)
    {
        var h=Row(top,46,100,32,150,32,0,84);
        Put(h,0,Text("计划列表",20)).FontWeight=FontWeights.SemiBold;
        var prev=Put(h,1,FlatButton("时间轴前一天",()=>MoveDay(-1)));
        var next=Put(h,3,FlatButton("时间轴后一天",()=>MoveDay(1)));
        prev.Content=DateChevron(true);
        next.Content=DateChevron(false);
        prev.ToolTip="前一天";next.ToolTip="后一天";
        dayTitle=Put(h,2,FlatButton("时间轴选择日期",()=>{
            if(DrawerOpen&&!drawerClosing)Calendar(chartDate??DateTime.Today,true);
        }));
        dayTitle.Margin=new Thickness(1,5,1,5);
        dayTitle.SetResourceReference(Control.BackgroundProperty,"Surface");
        var title=new StackPanel{Orientation=Orientation.Horizontal};
        title.Children.Add(Glyph("M8 2v4 M16 2v4 M3 10h18 M5 4h14a2 2 0 0 1 2 2v14a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V6a2 2 0 0 1 2-2Z",14,"Mute"));
        dayCaption=Text("",13);
        dayCaption.Margin=new Thickness(5,0,0,0);
        title.Children.Add(dayCaption);
        dayTitle.Content=title;
        fold=Put(h,5,Btn("收起 ›",CloseDrawer));Name(fold,"收起计划列表");

        var axis=new Canvas{Height=165};
        top.Children.Add(axis);
        for(int hour=0;hour<=24;hour+=6){
            double x=AxisStart+AxisWidth*hour/24;
            var label=Text(hour.ToString("00"),13,"Mute");
            label.TextAlignment=TextAlignment.Center;
            label.FontFamily=new FontFamily("Consolas");
            At(axis,label,x-16,4,32,20);
            At(axis,Shell(null,0,"Line"),x,29,1,125);
        }
        for(int i=0;i<4;i++){
            int lane=i;
            double y=LaneY+LanePitch*i;
            var button=laneButtons[i]=FlatButton("筛选"+kindNames[i],()=>FilterByKind((PlanKind)lane));
            var label=KindLabel(i);
            label.Width=84;
            button.Content=label;
            At(axis,button,-3,y-14,94,28);
            At(axis,Shell(null,1,"Line"),AxisStart,y-1,AxisWidth,2);
        }
        marks=new Canvas();
        At(axis,marks,0,0,410,165);
        var divider=Shell(null,0,"Line");divider.Height=1;top.Children.Add(divider);
        var summary=Row(top,40,0,70,205);
        count=Put(summary,0,Text("",14));count.FontWeight=FontWeights.SemiBold;
        resetFilter=Put(summary,1,FlatButton("显示全部计划",()=>SetFilter(null,null)));
        resetFilter.Content=Text("显示全部",13,"Accent");
        nextWake=Put(summary,2,Text("",13,"Accent"));
        nextWake.TextAlignment=TextAlignment.Right;
        var th=Row(top,32,Array.ConvertAll(planWidths,x=>(double)x));
        th.Margin=new Thickness(5,0,0,0);
        timeHeader=Put(th,0,FlatButton("按时间排序",()=>SortPlans(true)));
        nextHeader=Put(th,3,FlatButton("按下次执行排序",()=>SortPlans(false)));
        foreach(var b in new[]{timeHeader,nextHeader}){
            b.HorizontalAlignment=HorizontalAlignment.Left;
            b.Padding=new Thickness(5,0,5,0);
            b.Margin=new Thickness(-5,1,0,1);
            b.ToolTip=b==timeHeader?"按时间排序":"按下次执行排序";
        }
        Put(th,1,Text("类型",12,"Mute"));
        Put(th,2,Text("重复",12,"Mute"));
        Put(th,4,Text("状态",12,"Mute"));
        var line=Shell(null,0,"Line");line.Height=1;line.Margin=new Thickness(3,0,9,0);top.Children.Add(line);
    }

    void MoveDay(int offset)
    {
        var day=chartDate??DateTime.Today;
        if((offset<0&&day==DateTime.MinValue)||(offset>0&&day==DateTime.MaxValue.Date))return;
        SelectChartDay(day.AddDays(offset));
    }

    void SelectChartDay(DateTime day)
    {
        chartDate=day==DateTime.Today?(DateTime?)null:day;
        Render();
    }

    static FrameworkElement SkipDot(bool chosen)
    {
        var dot=new System.Windows.Shapes.Ellipse{Width=6,Height=6};
        dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty,chosen?"ActiveInk":"WakeColor");
        return dot;
    }

    void TimelineCalendarDay(Button button,DateTime day,bool chosen,bool adjacent)
    {
        var cell=new Grid{Height=27};
        bool today=day==DateTime.Today;
        bool boundary=adjacent&&(day.Day==1||day.Day==DateTime.DaysInMonth(day.Year,day.Month));
        string ink=chosen?"ActiveInk":today?"Accent":adjacent?"Mute":"Ink";
        var number=Text(boundary?day.ToString("M/d"):day.Day.ToString(),adjacent?12:14,ink);
        number.Margin=new Thickness(0,0,0,6);
        if(chosen||today)number.FontWeight=FontWeights.SemiBold;
        if(chosen)button.SetResourceReference(Control.BackgroundProperty,"Active");
        else if(adjacent)button.Background=Brushes.Transparent;
        if(adjacent)button.ToolTip=day.ToString("yyyy-MM-dd");
        cell.Children.Add(number);
        button.Content=cell;

        // Use every plan's explicit start-date exceptions, not the filtered rows or overnight tails.
        var skipped=plans.Where(p=>p.DateSkipped(day.Ticks)).OrderBy(p=>p.Start).ToList();
        if(skipped.Count==0)return;
        var dot=SkipDot(chosen);
        dot.VerticalAlignment=VerticalAlignment.Bottom;
        cell.Children.Add(dot);
        string details=String.Join("\n",skipped.Take(6).Select(p=>
            (p.IdleWindow?WindowRange(p):Fmt(p.Start))+"  "+kindNames[(int)PlanMark.KindOf(p)]+
            (p.NotifyOnly&&!String.IsNullOrWhiteSpace(p.Message)?" · "+p.Message:"")));
        MessageTip(button,day.ToString("yyyy-MM-dd")+" · 已跳过 "+skipped.Count+" 条\n"+details+
            (skipped.Count>6?"\n另有 "+(skipped.Count-6)+" 条":""));
    }

    void FilterByKind(PlanKind kind)
    {
        SetFilter(kindFilter==kind&&clusterIds==null?(PlanKind?)null:kind,null);
    }

    void SetFilter(PlanKind? kind, HashSet<string> ids)
    {
        kindFilter=kind;
        clusterIds=ids;
        if(ids==null)carryId=null;
        selected=null;
        Render();
        planScroll.ScrollToTop();
    }

    void SelectMark(PlanMark mark)
    {
        carryId=mark.CarryId;
        if(mark.Plans.Count>1){
            SetFilter(mark.Kind,new HashSet<string>(mark.Plans.Select(p=>p.Id)));
            return;
        }
        if(kindFilter!=mark.Kind)kindFilter=null;
        clusterIds=null;
        selected=mark.Plans[0].Id;
        Render();
        RevealSelected();
    }

    void ShowSavedPlan(ScreenPlan plan)
    {
        if(kindFilter!=PlanMark.KindOf(plan))kindFilter=null;
        clusterIds=null;
        carryId=null;
        selected=plan.Id;
        EndEdit();
        Render();
    }

    DateTime OccurrenceDate(ScreenPlan p,string carry)
    {
        // A single row can have two bars today. Prefer the bar explicitly selected;
        // otherwise address today's start, or yesterday's if only its tail is shown.
        if(p!=null&&p.IdleWindow&&p.EndSecond>0&&p.EndSecond<p.Start){
            long day=renderedDate.Ticks/TimeSpan.TicksPerDay;
            if((p.Id==carry||!p.Matches(day))&&p.Matches(day-1))return renderedDate.AddDays(-1);
        }
        return renderedDate;
    }

    void RefreshDateAction(ScreenPlan p,DateTime now)
    {
        var day=OccurrenceDate(p,carryId);
        bool skipped=p!=null&&p.DateSkipped(day.Ticks);
        string reason=p==null?"请先选择一条计划。":editing!=null?"请先完成编辑。":p.DateSkipError(day,now);
        dateAction.Content=(skipped?"恢复 ":"跳过 ")+day.ToString("MM/dd");
        dateAction.IsEnabled=reason==null&&!locked;
        dateActionUntil=p==null?0:p.OccurrenceEndTicks(day.Ticks);
        dateAction.SetResourceReference(Control.BackgroundProperty,skipped?"Active":"Surface");
        dateAction.SetResourceReference(Control.ForegroundProperty,skipped?"ActiveInk":"Ink");
        dateAction.ToolTip=reason??((skipped?"恢复 ":"只跳过 ")+day.ToString("yyyy-MM-dd")+" "+
            (p.IdleWindow?WindowRange(p):Fmt(p.Start))+" 的"+kindNames[(int)PlanMark.KindOf(p)]);
    }

    void ToggleDateSkip()
    {
        var p=Pick;
        if(p==null||locked||editing!=null)return;
        var now=DateTime.Now;
        var day=OccurrenceDate(p,carryId);
        string reason=p.DateSkipError(day,now);
        if(reason!=null){Feedback(reason);Actions();return;}
        bool skip=!p.DateSkipped(day.Ticks);
        var change=p.WithDateSkip(day,skip);
        if(!skip&&ConflictingAction(change,now))return;
        var next=new List<ScreenPlan>(plans);
        next[next.IndexOf(p)]=change;
        if(!Commit(next))return;
        if(p.IdleWindow&&idleSwitch.IsChecked!=true)PollIdle();
        UpdateTimedStatus(DateTime.Now);
        Render();
        RevealSelected();
        Feedback((skip?"已跳过 ":"已恢复 ")+day.ToString("MM/dd")+" "+Fmt(p.Start)+" 的"+kindNames[(int)PlanMark.KindOf(p)]);
    }

    static double AxisX(double seconds)
    {
        return AxisStart+seconds*AxisWidth/PlanMark.DaySeconds;
    }

    static double Boundary(PlanMark left,PlanMark right)
    {
        // Share unused space between neighbours while keeping their hit areas disjoint.
        double mid=AxisX((left.End+right.Start)/2.0);
        return Math.Max(AxisX(left.Center)+6,Math.Min(mid,AxisX(right.Center)-6));
    }

    static TextBlock BadgeText(int n)
    {
        var number=Text(n>99?"99+":n.ToString(),n>99?9:10,"Panel");
        number.TextAlignment=TextAlignment.Center;
        number.FontWeight=FontWeights.Bold;
        return number;
    }

    void PlaceRange(Button button,List<PlanMark> ranges,int i,double y,int excluded)
    {
        var mark=ranges[i];
        double center=AxisX(mark.Center),span=AxisX(mark.End)-AxisX(mark.Start);
        double half=Math.Max(13,span/2);
        double left=Math.Max(center-half,i==0?AxisStart-6:Boundary(ranges[i-1],mark));
        double right=Math.Min(center+half,i+1==ranges.Count?AxisX(PlanMark.DaySeconds)+13:Boundary(mark,ranges[i+1]));
        var face=new Canvas{Width=right-left-3,Height=22};
        bool grouped=mark.Plans.Count>1;
        bool skipped=excluded==mark.Plans.Count;
        double width=Math.Min(face.Width,Math.Max(grouped?20:4,span-3));
        double x=Math.Max(0,Math.Min(face.Width-width,center-left-1.5-width/2));
        var bar=Shell(grouped?BadgeText(mark.Plans.Count):null,5,skipped?"Mute":"WindowColor");
        At(face,bar,x,grouped?3:5,width,grouped?16:12);
        if(grouped&&excluded>0){
            // Keep the count readable even on a very short group of windows.
            At(face,Glyph("M22 2 2 22",9,"Ink"),x+width/2-4.5,-5,9,9);
        }else if(skipped){
            bar.Opacity=0.6;
            double size=Math.Min(16,face.Width);
            double start=Math.Max(0,Math.Min(face.Width-size,x+(width-size)/2));
            At(face,Glyph("M22 2 2 22",size,"Ink"),start,(22-size)/2,size,size);
        }
        button.Content=face;
        At(marks,button,left,y-13,right-left,26);
    }

    void PlaceIcon(Button button,PlanMark mark,double y,int excluded)
    {
        int lane=(int)mark.Kind,n=mark.Plans.Count;
        var icon=new Canvas{Width=26,Height=26};
        double size=n==1?17:n<10?15:13;
        bool skipped=excluded==n;
        string color=skipped?"Mute":kindBrushes[lane];
        var glyph=Glyph(icons[lane],size,color);
        At(icon,glyph,n==1?4.5:-1,n==1?4.5:7,size,size);
        if(skipped){
            glyph.Opacity=0.6;
            At(icon,Glyph("M22 2 2 22",size+3,"Ink"),n==1?3:-2.5,n==1?3:5.5,size+3,size+3);
        }
        if(n>1){
            double w=n>9?18:14;
            At(icon,Shell(BadgeText(n),7,color),28-w,-1,w,14);
            if(!skipped&&excluded>0)At(icon,Glyph("M22 2 2 22",9,"Mute"),17,15,9,9);
        }
        button.Content=icon;
        At(marks,button,AxisX(mark.Center)-PlanMark.IconWidth/2,y-15,PlanMark.IconWidth,30);
    }

    void DrawTimeline(DateTime now)
    {
        var day=chartDate??now.Date;
        string dateLabel=(day==now.Date?"今天  ":day.Year!=now.Year?day.ToString("yyyy/"):"")+
            day.ToString("MM/dd")+"  周"+"日一二三四五六"[(int)day.DayOfWeek];
        dayCaption.Text=dateLabel;
        dayTitle.ToolTip=day.ToString("yyyy-MM-dd")+" · 选择日期";
        AutomationProperties.SetHelpText(dayTitle,dateLabel);
        marks.Children.Clear();
        for(int i=0;i<4;i++){
            bool chosen=kindFilter==(PlanKind)i;
            var lane=laneButtons[i];
            lane.SetResourceReference(Control.BackgroundProperty,chosen?"PlanSelected":"Panel");
            lane.Opacity=!kindFilter.HasValue||chosen?1:0.68;
            lane.ToolTip=chosen&&clusterIds==null?"显示全部计划":"筛选"+kindNames[i];
        }
        var entries=PlanMark.ForDay(plans,day,AxisWidth).ToList();
        var ranges=entries.Where(m=>m.Kind==PlanKind.Window).ToList();
        int rangeIndex=0;
        foreach(var mark in entries){
            int lane=(int)mark.Kind;
            bool range=mark.Kind==PlanKind.Window;
            string caption=kindNames[lane]+" "+Fmt(mark.Start);
            if(range)caption+=" 至 "+(mark.End==PlanMark.DaySeconds?"24:00:00":Fmt(mark.End));
            if(mark.Plans.Count>1)caption+=" 等 "+mark.Plans.Count+" 条";
            int excluded=mark.Plans.Count(p=>p.DateSkipped(OccurrenceDate(p,mark.CarryId).Ticks));
            bool skipped=excluded==mark.Plans.Count;
            if(excluded>0)caption+=skipped?" 已跳过":" 已跳过 "+excluded+" 条";
            var button=FlatButton("时间轴 "+caption,()=>SelectMark(mark));
            button.Tag=mark;
            string tip=String.Join("\n",mark.Plans.Take(6).Select(p=>PlanDescription(p,now,OccurrenceDate(p,mark.CarryId))))+
                (mark.Plans.Count>6?"\n共 "+mark.Plans.Count+" 条":"");
            if(excluded>0&&mark.Plans.Count>1)tip="已跳过 "+excluded+" / "+mark.Plans.Count+" 条\n"+tip;
            if(mark.Kind==PlanKind.Notice&&mark.Plans.Any(p=>!String.IsNullOrWhiteSpace(p.Message)))MessageTip(button,tip);
            else button.ToolTip=tip;
            ToolTipService.SetInitialShowDelay(button,150);
            double y=LaneY+lane*LanePitch;
            if(range)PlaceRange(button,ranges,rangeIndex++,y,excluded);
            else PlaceIcon(button,mark,y,excluded);
            ((UIElement)button.Content).Opacity=(!plansEnabled||!mark.Plans.Any(p=>p.On)||(range&&idleSwitch.IsChecked==true))?0.45:
                kindFilter.HasValue&&kindFilter!=mark.Kind?0.58:1;
        }
        PaintMarks();
    }

    void PaintMarks()
    {
        foreach(Button b in marks.Children){
            var mark=(PlanMark)b.Tag;
            bool active=mark.Plans.Any(p=>(p.Id==selected||(clusterIds!=null&&clusterIds.Contains(p.Id)))
                &&OccurrenceDate(p,mark.CarryId)==OccurrenceDate(p,carryId));
            if(!active&&mark.Kind==PlanKind.Window)b.Background=Brushes.Transparent;
            else b.SetResourceReference(Control.BackgroundProperty,active?"PlanSelected":"Panel");
        }
    }

    static string Weekdays(ScreenPlan plan)
    {
        return String.Concat(Enumerable.Range(1,7).Select(i=>i%7)
            .Where(i=>(plan.Days&(1<<i))!=0).Select(i=>"日一二三四五六"[i]));
    }

    string FullRule(ScreenPlan p)
    {
        if(p.Mode==0)return "仅一次 "+new DateTime(p.DateTicks).ToString("yyyy-MM-dd");
        if(p.Mode==1)return "每天";
        return "每周 "+String.Join("、",Weekdays(p).ToCharArray());
    }

    string ShortRule(ScreenPlan p)
    {
        if(p.Mode!=2)return modes[p.Mode];
        var days=Weekdays(p);
        const string week="一二三四五六日";
        if(days.Length>=3&&week.Contains(days))return "周"+days[0]+"至周"+days[days.Length-1];
        if(days.Length==6)return "除周"+week.Except(days).First()+"外";
        return "周"+days;
    }

    string PlanState(ScreenPlan p,DateTime now,DateTime next)
    {
        if(p.Mode==0&&(p.SkippedDay!=0||p.DateSkipped(p.DateTicks)))return "已跳过";
        if(p.Mode==0&&p.LastDay!=0)return "已执行";
        if(!p.On||!plansEnabled)return "已暂停";
        if(p.IdleWindow){
            if(idleSwitch.IsChecked==true)return "让位中";
            if(p.Active(now))return "生效中";
        }
        if(next==DateTime.MaxValue)return "已过期";
        return p.IdleWindow?"待生效":"已启用";
    }

    string PlanDescription(ScreenPlan p,DateTime now,DateTime day)
    {
        string when=p.IdleWindow?WindowRange(p)+" · 无操作 "+Fmt(p.IdleSeconds):Fmt(p.Start);
        string summary=kindNames[(int)PlanMark.KindOf(p)]+"  "+when+" · "+FullRule(p)+" · "+PlanState(p,now,p.Next(now));
        if(p.DateSkipped(day.Ticks))summary+="\n已跳过 "+day.ToString("yyyy-MM-dd");
        else if(day!=renderedDate)summary+="\n开始日期 "+day.ToString("yyyy-MM-dd");
        return p.NotifyOnly&&!String.IsNullOrWhiteSpace(p.Message)?summary+"\n"+p.Message:summary;
    }

    static void MessageTip(FrameworkElement target,string text)
    {
        target.ToolTip=new TextBlock{Text=text,TextWrapping=TextWrapping.Wrap,MaxWidth=380,FontSize=14};
        ToolTipService.SetInitialShowDelay(target,250);
        ToolTipService.SetShowDuration(target,30000);
        AutomationProperties.SetHelpText(target,text);
    }

    static string NextDay(DateTime now,DateTime next)
    {
        if(next==DateTime.MaxValue)return "—";
        if(next.Date==now.Date)return "今天";
        if(next.Date==now.Date.AddDays(1))return "明天";
        return next.ToString(next.Year==now.Year?"MM/dd":"yyyy/MM/dd");
    }

    void PaintRow(Button row)
    {
        row.SetResourceReference(Control.BackgroundProperty,Equals(row.Tag,editing)?"PlanEditing":
            Equals(row.Tag,selected)?"PlanSelected":"Panel");
    }

    void BuildPlanList(DockPanel pane)
    {
        rows=new StackPanel();
        planScroll=new ScrollViewer {
            Content=rows, Template=(ControlTemplate)win.FindResource("PlanScrollTemplate"),
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto, HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled
        };
        Name(planScroll,"计划滚动列表");
        var top=new GradientStop(Colors.Black,0);
        var bottom=new GradientStop(Colors.Black,1);
        var mask=new LinearGradientBrush{StartPoint=new Point(0,0),EndPoint=new Point(0,1)};
        mask.GradientStops.Add(top);
        mask.GradientStops.Add(new GradientStop(Colors.Black,0.05));
        mask.GradientStops.Add(new GradientStop(Colors.Black,0.95));
        mask.GradientStops.Add(bottom);
        planScroll.ScrollChanged+=delegate{
            bool before=planScroll.VerticalOffset>0.5;
            bool after=planScroll.ScrollableHeight-planScroll.VerticalOffset>0.5;
            top.Color=before?Colors.Transparent:Colors.Black;
            bottom.Color=after?Colors.Transparent:Colors.Black;
            planScroll.OpacityMask=before||after?mask:null;
        };
        pane.Children.Add(planScroll);
    }

    void AddPlanRow(ScreenPlan p,DateTime now,DateTime next)
    {
        var body=new Grid{Width=planWidths.Sum()};
        foreach(int w in planWidths)body.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(w)});
        var times=Put(body,0,new StackPanel{VerticalAlignment=VerticalAlignment.Center});
        var clock=Text(Fmt(p.Start),16);
        clock.FontFamily=new FontFamily("Consolas");clock.FontWeight=FontWeights.Bold;
        times.Children.Add(clock);
        int kind=(int)PlanMark.KindOf(p);
        var type=Put(body,1,new StackPanel{VerticalAlignment=VerticalAlignment.Center});
        type.Children.Add(KindLabel(kind));
        if(p.IdleWindow){
            times.Children.Add(Text((p.EndSecond<p.Start?"次日 ":"至 ")+Fmt(p.EndSecond),12,"Mute"));
            var delay=IdleDuration(p.IdleSeconds);
            type.Children.Add(Text("无操作 "+(delay.Length<=4?delay:Fmt(p.IdleSeconds)),12,"Mute"));
        }
        var repeat=Put(body,2,new StackPanel{VerticalAlignment=VerticalAlignment.Center});
        string rule=ShortRule(p);
        repeat.Children.Add(Text(rule,rule.Length>=6?11.5:13));
        if(p.Mode==0)repeat.Children.Add(Text(new DateTime(p.DateTicks).ToString("yyyy-MM-dd"),11,"Mute"));
        var day=OccurrenceDate(p,carryId);
        bool skipped=p.DateSkipped(day.Ticks);
        string state=PlanState(p,now,next);
        bool suppressed=!plansEnabled||!p.On||(p.IdleWindow&&idleSwitch.IsChecked==true);
        bool active=!suppressed&&p.Active(now);
        string upcoming=suppressed?"—":active?"当前时段":NextDay(now,next);
        Put(body,3,Text(upcoming,upcoming.Length>6?12:13));
        if(skipped){
            var status=Put(body,4,new StackPanel{VerticalAlignment=VerticalAlignment.Center});
            status.Children.Add(Text(day.ToString("MM/dd"),11,"Mute"));
            status.Children.Add(Text("已跳过",12,"Mute"));
        }else Put(body,4,Text(state,12,active?"Accent":"Mute"));
        int height=p.IdleWindow||p.Mode==0||skipped?47:34;
        bool custom=p.NotifyOnly&&!String.IsNullOrWhiteSpace(p.Message);
        if(custom){
            body.RowDefinitions.Add(new RowDefinition{Height=new GridLength(height-3)});
            body.RowDefinitions.Add(new RowDefinition{Height=new GridLength(23)});
            var message=Put(body,0,Text(p.Message,14));
            Grid.SetColumnSpan(message,planWidths.Length);
            Grid.SetRow(message,1);
            message.Margin=new Thickness(0,0,4,4);
            height+=23;
        }
        if(!p.On||!plansEnabled)body.Opacity=0.68;
        var button=new Button{Content=body,Tag=p.Id,Padding=new Thickness(0),Margin=new Thickness(0,1,0,1),
            Height=height};
        button.Resources["ControlCorner"]=new CornerRadius(10);
        string tip=PlanDescription(p,now,day)+(next==DateTime.MaxValue||suppressed?"":"\n下次执行  "+next.ToString("yyyy-MM-dd HH:mm:ss"));
        if(custom)MessageTip(button,tip);else button.ToolTip=tip;
        Name(button,"计划 "+Fmt(p.Start)+" "+FullRule(p)+(kind==0?"":" "+kindNames[kind])+
            (custom?" "+p.Message:"")+(skipped?" "+day.ToString("MM/dd")+" 已跳过":""));
        PaintRow(button);
        button.Click+=delegate{selected=p.Id;RefreshRows();PaintMarks();};
        button.MouseDoubleClick+=delegate{if(editing==null){selected=p.Id;Edit();PaintMarks();}};
        rows.Children.Add(button);
    }

    void SortCaption(Button button,string text,bool active)
    {
        var caption=new StackPanel{Orientation=Orientation.Horizontal};
        caption.Children.Add(Text(text,12,active?"Accent":"Mute"));
        if(active){
            var arrow=Glyph(sortDescending?"M12 5v14 M19 12l-7 7-7-7":"M5 12l7-7 7 7 M12 19V5",12,"Accent");
            arrow.Margin=new Thickness(4,0,0,0);
            caption.Children.Add(arrow);
        }
        button.Content=caption;
    }

    void Render()
    {
        drawerButton.Content="计划列表（"+plans.Count+"）";
        if(!DrawerOpen)return;
        rows.Children.Clear();
        var now=DateTime.Now;
        if(renderedDate!=(chartDate??now.Date)){
            renderedDate=chartDate??now.Date;
            carryId=null;
            clusterIds=null;
        }
        SortCaption(timeHeader,"时间",sortByTime);
        SortCaption(nextHeader,"下次执行",!sortByTime);
        var items=plans.Select(p=>new {Plan=p,Next=p.Next(now)}).ToList();
        if(clusterIds!=null&&!plans.Any(p=>clusterIds.Contains(p.Id)))clusterIds=null;
        var visible=items.Where(x=>(!kindFilter.HasValue||PlanMark.KindOf(x.Plan)==kindFilter)
            &&(clusterIds==null||clusterIds.Contains(x.Plan.Id))).ToList();
        if(selected!=null&&!visible.Any(x=>x.Plan.Id==selected))selected=null;
        var ordered=visible.OrderBy(x=>!sortByTime&&x.Next==DateTime.MaxValue)
            .ThenBy(x=>(sortDescending?-1L:1L)*(sortByTime?x.Plan.Start:x.Next.Ticks)).ThenBy(x=>x.Plan.Minute);
        foreach(var item in ordered)AddPlanRow(item.Plan,now,item.Next);
        if(visible.Count==0){
            var empty=Text(kindFilter.HasValue?"暂无"+kindNames[(int)kindFilter.Value]+"计划":"暂无执行计划",14,"Mute");
            empty.HorizontalAlignment=HorizontalAlignment.Center;empty.Margin=new Thickness(0,34,0,0);rows.Children.Add(empty);
        }
        int kind=kindFilter.HasValue?(int)kindFilter.Value:-1;
        string total=clusterIds==null?"":" / "+items.Count(x=>PlanMark.KindOf(x.Plan)==kindFilter);
        count.Text=(kind<0?"全部计划":kindNames[kind])+"   "+visible.Count+total+" 条";
        count.SetResourceReference(TextBlock.ForegroundProperty,kind<0?"Ink":kindBrushes[kind]);
        resetFilter.Visibility=kind<0?Visibility.Collapsed:Visibility.Visible;
        var wakeAt=items.Where(x=>plansEnabled&&PlanMark.KindOf(x.Plan)==PlanKind.Wake)
            .Select(x=>x.Next).DefaultIfEmpty(DateTime.MaxValue).Min();
        nextWake.Visibility=wakeAt==DateTime.MaxValue?Visibility.Collapsed:Visibility.Visible;
        if(wakeAt!=DateTime.MaxValue)nextWake.Text="下次亮屏 "+wakeAt.ToString(wakeAt.Date==now.Date?"HH:mm:ss":"yyyy-MM-dd HH:mm:ss");
        DrawTimeline(now);
        Actions();
    }
}
