using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

internal sealed partial class RoundApp
{
    Button skipNext;
    OffForecast displayedOff;
    int countdownRun;

    void BuildForecast(double left)
    {
        var footer=Row(root,30,0,0,126);
        Grid.SetRow(footer,1);
        footer.Margin=new Thickness(left,0,26,0);
        footer.ColumnDefinitions[1].Width=GridLength.Auto;
        note=Put(footer,0,Text("",13,"Mute"));
        note.Margin=new Thickness(0,0,8,0);
        var summary=Put(footer,1,new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center});
        summary.Children.Add(Text("预计下次息屏",13,"Mute"));
        forecast=Text("暂无",14,"Accent");
        forecast.Margin=new Thickness(8,0,0,0);
        summary.Children.Add(forecast);
        AutomationProperties.SetAutomationId(forecast,"NextScreenOff");

        skipNext=Put(footer,2,Btn("",SkipNextOff));
        Name(skipNext,"跳过下次息屏");
        skipNext.Margin=new Thickness(10,2,0,1);
        skipNext.Padding=new Thickness(4,0,4,0);
        var label=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
        label.Children.Add(Glyph("M21 4v16 M3 4l12 8-12 8z",13,"Accent"));
        var caption=Text("跳过下次息屏",13,"Accent");
        caption.Margin=new Thickness(6,0,0,0);
        label.Children.Add(caption);
        skipNext.Content=label;
        skipNext.IsEnabled=false;
        ToolTipService.SetShowOnDisabled(skipNext,true);
        // The next occurrence immediately takes the previous one's place.
        skipNext.PreviewMouseLeftButtonDown+=(s,e)=>{if(e.ClickCount>1)e.Handled=true;};
        skipNext.PreviewKeyDown+=(s,e)=>{if(e.IsRepeat&&(e.Key==Key.Space||e.Key==Key.Enter))e.Handled=true;};
    }

    // Bind a temporary idle skip to one actual window, including its overnight tail.
    // A manual threshold has no plan ID or end date.
    struct IdlePeriod
    {
        public readonly string Id;
        public readonly DateTime Start;
        public readonly long EndTicks;
        public readonly int Seconds;

        public IdlePeriod(ScreenPlan plan,DateTime when,int seconds)
        {
            Id=plan==null?null:plan.Id;
            Seconds=seconds;
            Start=plan==null?DateTime.MinValue:when.Date.AddSeconds(plan.Start);
            if(Start>when)Start=Start.AddDays(-1);
            EndTicks=plan==null?DateTime.MaxValue.Ticks:plan.OccurrenceEndTicks(Start.Date.Ticks);
        }
    }

    IdlePeriod currentPeriod;
    readonly Dictionary<IdlePeriod,int> idleSkips=new Dictionary<IdlePeriod,int>();

    bool PeriodValid(IdlePeriod period,bool manual,DateTime now)
    {
        if(manual)return period.Id==null&&period.Seconds==IdleSeconds();
        if(period.Id==null||!plansEnabled||now.Ticks>=period.EndTicks)return false;
        return plans.Any(p=>p.Id==period.Id&&p.Active(period.Start)&&
            period.Equals(new IdlePeriod(p,period.Start,p.IdleSeconds)));
    }

    long ExtraIdleMs(IdlePeriod period)
    {
        int count;
        return idleSkips.TryGetValue(period,out count)?1000L*period.Seconds*count:0;
    }

    bool ShouldFireIdle(uint now,uint input,IdlePeriod period)
    {
        if(!IdleDue(now,input,(uint)period.Seconds*1000U))return false;
        int count;
        if(!idleSkips.TryGetValue(period,out count))return true;
        if(count==1)idleSkips.Remove(period);
        else idleSkips[period]=count-1;
        idleFired=false;
        armedAt=now;
        return false;
    }

    sealed class OffForecast
    {
        public DateTime Timed=DateTime.MaxValue, Countdown=DateTime.MaxValue, Idle=DateTime.MaxValue;
        public string Revision;
        public int Run;
        public IdlePeriod Period;

        public DateTime At {
            get {
                var first=Timed<Countdown?Timed:Countdown;
                return first<Idle?first:Idle;
            }
        }
        // Multiple sources in the same displayed second form one screen-off.
        bool Due(DateTime t) { return t!=DateTime.MaxValue&&t.Ticks/TimeSpan.TicksPerSecond==At.Ticks/TimeSpan.TicksPerSecond; }
        public bool HasTimed { get { return Due(Timed); } }
        public bool HasCountdown { get { return Due(Countdown); } }
        public bool HasIdle { get { return Due(Idle); } }
        public bool Combined { get { return HasTimed?(HasCountdown||HasIdle):HasCountdown&&HasIdle; } }
        public string Source {
            get {
                if(Combined)return "多项同时";
                if(HasTimed)return "到点计划";
                if(HasCountdown)return "倒计时";
                return HasIdle?(Period.Id==null?"手动无操作":"分时息屏"):"";
            }
        }

        public bool SameTarget(OffForecast other)
        {
            return HasTimed==other.HasTimed&&HasCountdown==other.HasCountdown&&HasIdle==other.HasIdle&&
                (!HasTimed||(Timed==other.Timed&&Revision==other.Revision))&&
                (!HasCountdown||Run==other.Run)&&
                (!HasIdle||(Period.Equals(other.Period)&&(Period.Id==null||Revision==other.Revision)));
        }
    }

    OffForecast FindNextOff(DateTime now)
    {
        var result=new OffForecast{Revision=planRevision,Run=countdownRun};
        bool manual=idleSwitch.IsChecked==true;
        if(idlePrediction.HasValue&&currentPeriod.Start<=now&&PeriodValid(currentPeriod,manual,now)){
            result.Idle=idlePrediction.Value;
            result.Period=currentPeriod;
        }
        if(elapsed.IsRunning)result.Countdown=now.AddSeconds(Math.Max(0,limit-elapsed.Elapsed.TotalSeconds));
        if(!plansEnabled)return result;
        foreach(var p in plans){
            if(!p.On||p.Wake||p.NotifyOnly||(manual&&p.IdleWindow))continue;
            var next=p.Next(now);
            if(!p.IdleWindow){
                if(next<result.Timed)result.Timed=next;
                continue;
            }
            if(p.IdleSeconds<=0||p.IdleSeconds>=(p.EndSecond-p.Start+86400)%86400)continue;
            // A skipped threshold may no longer fit before this window ends.
            while(next<result.Idle){
                var period=new IdlePeriod(p,next,p.IdleSeconds);
                long delay=p.IdleSeconds*1000L+ExtraIdleMs(period);
                if(delay<(period.EndTicks-next.Ticks)/TimeSpan.TicksPerMillisecond){
                    var due=next.AddMilliseconds(delay);
                    if(due<result.Idle){result.Idle=due;result.Period=period;}
                    break;
                }
                next=p.Next(next);
            }
        }
        return result;
    }

    void RefreshSkipButton()
    {
        if(displayedOff==null)return;
        var next=displayedOff;
        string reason=next.At==DateTime.MaxValue?"暂无待执行的息屏":editing!=null||overlay!=null?"请先完成当前操作":
            next.HasTimed&&locked?"无法保存计划":null;
        skipNext.IsEnabled=reason==null;
        string hint=reason??(next.Combined?"跳过同一秒内的所有息屏":
            next.HasTimed?"只跳过这次到点息屏，可在计划列表中恢复":
            next.HasCountdown?"取消本次倒计时":"跳过下一次无操作息屏，到时重新计时");
        if(!Equals(skipNext.ToolTip,hint))skipNext.ToolTip=hint;
    }

    void UpdateTimedStatus(DateTime now)
    {
        var next=FindNextOff(now);
        if(!skipNext.IsPressed&&!skipNext.IsMouseCaptured){
            displayedOff=next;
            var at=next.At;
            string display=at==DateTime.MaxValue?"暂无":(at.Date==now.Date?"":at.Date==now.Date.AddDays(1)?"明天 ":at.ToString("yyyy-MM-dd "))+at.ToString("HH:mm:ss")+" · "+next.Source;
            if(forecast.Text!=display)forecast.Text=display;
            RefreshSkipButton();
        }
        UpdateReminder(now,next.Timed);
    }

    void SkipNextOff()
    {
        var now=DateTime.Now;
        var shown=displayedOff;
        if(shown==null||shown.At==DateTime.MaxValue||editing!=null||overlay!=null||closing)return;
        var next=FindNextOff(now);
        if(now>=shown.At||!shown.SameTarget(next)){
            UpdateTimedStatus(now);
            Feedback("预计息屏已变化，请重新确认");
            return;
        }
        // Commit all matching point rules together before changing temporary timers.
        if(next.HasTimed){
            var updated=plans.Select(p=>!p.IdleWindow&&!p.Wake&&!p.NotifyOnly&&p.Next(now)==next.Timed
                ?p.WithDateSkip(next.Timed.Date,true):p).ToList();
            if(!Commit(updated))return;
            EndReminder();
            Render();
        }
        if(next.HasIdle){
            int count;
            idleSkips.TryGetValue(next.Period,out count);
            idleSkips[next.Period]=count+1;
            if(next.Period.Equals(currentPeriod)){
                sampled=false;
                idleFired=false;
                PollIdle();
            }
        }
        if(next.HasCountdown)StartStop();
        else UpdateTimedStatus(DateTime.Now);
        Feedback("已跳过 "+shown.At.ToString(shown.At.Date==now.Date?"HH:mm:ss":"MM/dd HH:mm:ss")+" 息屏");
        RunMonitor.Log("跳过下次息屏 "+shown.At.ToString("yyyy-MM-dd HH:mm:ss")+"，"+shown.Source);
    }
}
