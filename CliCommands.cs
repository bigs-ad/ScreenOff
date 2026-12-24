using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;

internal sealed partial class RoundApp
{
    static readonly string[] cliTypes={"off","wake","notify","window"};
    static readonly string[] cliRepeats={"once","daily","weekly"};
    const string LocalStamp="yyyy-MM-dd'T'HH:mm:ss";

    static string Stamp(DateTime time)
    {
        return time==DateTime.MaxValue?null:time.ToString(LocalStamp,CultureInfo.InvariantCulture);
    }

    static DateTime ParseLocal(string value,string format)
    {
        DateTime result;
        if(!DateTime.TryParseExact(value,format,CultureInfo.InvariantCulture,DateTimeStyles.None,out result))
            throw new CliError("请使用有效的本地日期或时间，格式为 "+format+"。");
        return result;
    }

    static int ParseClock(string value)
    {
        TimeSpan result;
        if(!TimeSpan.TryParseExact(value,new[]{@"hh\:mm",@"hh\:mm\:ss"},CultureInfo.InvariantCulture,out result))
            throw new CliError("时间格式为 HH:mm 或 HH:mm:ss，使用 24 小时制。");
        return (int)result.TotalSeconds;
    }

    static int PositiveSeconds(string value,int max)
    {
        int n;
        if(!Int32.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out n)||n<1||n>max)
            throw new CliError("秒数必须为 1 到 "+max+" 之间的整数。");
        return n;
    }

    static int DayMask(string value)
    {
        int mask=0;
        foreach(string item in value.Split(',')){
            if(item.Length!=1||item[0]<'1'||item[0]>'7')throw new CliError("--days 请用逗号分隔星期 1 至 7，周一为 1。");
            int bit=1<<((item[0]-'0')%7);
            if((mask&bit)!=0)throw new CliError("--days 不能重复指定同一天。");
            mask|=bit;
        }
        return mask;
    }

    static PlanKind ParseKind(string value)
    {
        int index=Array.IndexOf(cliTypes,value);
        if(index<0)throw new CliError("--type 必须是 off、wake、notify 或 window。");
        return (PlanKind)index;
    }

    object DescribePlan(ScreenPlan p,DateTime now)
    {
        if(p==null)return null;
        var next=p.Next(now);
        bool effective=plansEnabled&&p.On&&(!p.IdleWindow||idleSwitch.IsChecked!=true)
            &&(next!=DateTime.MaxValue||p.Active(now));
        return new {
            id=p.Id,type=cliTypes[(int)PlanMark.KindOf(p)],at=Fmt(p.Start),repeat=cliRepeats[p.Mode],
            message=p.NotifyOnly?p.Message:null,
            date=p.Mode==0?new DateTime(p.DateTicks).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture):null,
            days=Enumerable.Range(1,7).Where(d=>p.Mode==2&&(p.Days&(1<<(d%7)))!=0).ToArray(),
            end=p.IdleWindow?Fmt(p.EndSecond):null,idleSeconds=p.IdleWindow?(int?)p.IdleSeconds:null,
            enabled=p.On,effective,active=effective&&p.Active(now),state=PlanState(p,now,next),
            nextAt=effective?Stamp(next):null,
            skippedDates=(p.SkippedDates??new long[0]).Select(t=>new DateTime(t).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture)).ToArray(),
            skippedOn=p.SkippedDay>0&&p.SkippedDay<=DateTime.MaxValue.Ticks
                ?new DateTime(p.SkippedDay).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture):null
        };
    }

    object CliStatus(DateTime now)
    {
        bool manual=idleSwitch.IsChecked==true;
        var active=plansEnabled&&!manual?plans.Find(p=>p.Active(now)):null;
        var wake=plans.Where(p=>plansEnabled&&p.Wake&&!p.NotifyOnly&&!p.IdleWindow)
            .Select(p=>p.Next(now)).DefaultIfEmpty(DateTime.MaxValue).Min();
        string source;DateTime timed;
        var next=FindNextOff(now,out timed,out source);
        int pid;
        using(var process=Process.GetCurrentProcess())pid=process.Id;
        return new {
            processId=pid,now=Stamp(now),timeZone=TimeZoneInfo.Local.Id,
            plansAvailable=!locked,planCount=locked?null:(int?)plans.Count,scheduleEnabled=plansEnabled,
            editingPlanId=editing,
            countdown=new {running=elapsed.IsRunning,remainingSeconds=RemainingSeconds()},
            manualIdle=new {enabled=manual,seconds=IdleSeconds()},
            activeWindow=DescribePlan(active,now),
            idleOffAt=idlePrediction.HasValue?Stamp(idlePrediction.Value):null,
            nextOffAt=Stamp(next),nextOffSource=source,nextTimedOffAt=Stamp(timed),nextWakeAt=Stamp(wake),
            reminder=new {enabled=reminderEnabled,seconds=reminderSeconds},
            skipDue=skipDeadline.HasValue&&skipDeadline.Value>now&&plansEnabled&&reminderEnabled
                ?Stamp(skipDeadline.Value):null
        };
    }

    object ListPlans(CliRequest r,DateTime now)
    {
        IEnumerable<ScreenPlan> matches=plans;
        if(r["type"]!=null){
            var kind=ParseKind(r["type"]);
            matches=matches.Where(p=>PlanMark.KindOf(p)==kind);
        }
        if(r["at"]!=null){
            int start=ParseClock(r["at"]);
            matches=matches.Where(p=>p.Start==start);
        }
        if(r["on"]!=null){
            long day=ParseLocal(r["on"],"yyyy-MM-dd").Ticks/TimeSpan.TicksPerDay;
            matches=matches.Where(p=>p.Matches(day)||(p.IdleWindow&&p.EndSecond>0&&p.EndSecond<p.Start&&p.Matches(day-1)));
        }
        var items=matches.OrderBy(p=>p.Start).ThenBy(PlanMark.KindOf).Select(p=>DescribePlan(p,now)).ToArray();
        return new {count=items.Length,items};
    }

    ScreenPlan RequirePlan(CliRequest r)
    {
        string id=r.Require("id");
        var p=plans.Find(item=>item.Id==id);
        if(p==null)throw new CliError("找不到该计划，请用 plans list 查询完整 ID。","not_found",4);
        return p;
    }

    static bool SamePlan(ScreenPlan a,ScreenPlan b)
    {
        return SameSchedule(a,b)&&(!a.NotifyOnly||a.Message==b.Message);
    }

    static ScreenPlan ReadRule(CliRequest r,ScreenPlan old,DateTime now)
    {
        if(old!=null&&!new[]{"at","type","repeat","days","date","end","idle-seconds","message"}.Any(key=>r[key]!=null))
            throw new CliError("请指定需要修改的计划字段。");
        var p=old==null?new ScreenPlan{On=true,DateTicks=now.Date.Ticks}:old.Copy();
        if(old==null||r["type"]!=null){
            var kind=ParseKind(r.Require("type"));
            p.Wake=kind==PlanKind.Wake;
            p.NotifyOnly=kind==PlanKind.Notice;
            p.IdleWindow=kind==PlanKind.Window;
        }
        if(r["message"]!=null){
            if(!p.NotifyOnly)throw new CliError("只有 notify 计划能指定 --message。");
            p.Message=ScreenPlan.CleanMessage(r["message"]);
            if(ScreenPlan.MessageLength(p.Message)>ScreenPlan.MessageLimit)
                throw new CliError("提醒内容最多 "+ScreenPlan.MessageLimit+" 字。");
        }
        if(!p.NotifyOnly)p.Message=null;
        if(old==null||r["at"]!=null){
            int start=ParseClock(r.Require("at"));
            p.Minute=start/60;p.Second=start%60;
        }
        if(old==null||r["repeat"]!=null){
            p.Mode=Array.IndexOf(cliRepeats,r.Require("repeat"));
            if(p.Mode<0)throw new CliError("--repeat 必须是 once、daily 或 weekly。");
        }
        if(p.Mode!=2&&r["days"]!=null)throw new CliError("只有 weekly 计划能指定 --days。");
        if(p.Mode!=0&&r["date"]!=null)throw new CliError("只有 once 计划能指定 --date。");
        if(p.Mode!=2)p.Days=0;
        else if(old==null||old.Mode!=2||r["days"]!=null)p.Days=DayMask(r.Require("days"));
        if(p.Mode==0&&(old==null||old.Mode!=0||r["date"]!=null))
            p.DateTicks=ParseLocal(r.Require("date"),"yyyy-MM-dd").Ticks;

        if(p.IdleWindow){
            bool newWindow=old==null||!old.IdleWindow;
            if(newWindow||r["end"]!=null)p.EndSecond=ParseClock(r.Require("end"));
            if(newWindow||r["idle-seconds"]!=null)p.IdleSeconds=PositiveSeconds(r.Require("idle-seconds"),86399);
            string error=p.WindowError(now);
            if(error!=null)throw new CliError(error);
        }else{
            if(r["end"]!=null||r["idle-seconds"]!=null)throw new CliError("只有 window 计划能指定 --end 和 --idle-seconds。");
            p.IdleSeconds=p.EndSecond=0;
            if(ExpiredPoint(p,old,now))
                throw new CliError("一次性计划须选择未来的日期和时间。");
        }
        if(old!=null&&!SameSchedule(old,p)){
            p.KeepMatchingSkips(old);
            if(old.Mode==0&&(old.LastDay!=0||old.SkippedDay!=0))p.On=true;
            p.LastDay=p.SkippedDay=0;
        }
        return p;
    }

    void ValidateChange(ScreenPlan p,DateTime now,bool checkDuplicate)
    {
        foreach(var other in plans){
            if(other.Id==p.Id)continue;
            if(checkDuplicate&&SamePlan(p,other))
                throw new CliError("已有相同规则，请核对已有计划。","duplicate",5,DescribePlan(other,now));
            if(p.Overlaps(other))
                throw new CliError("与已有分时计划重叠。","window_conflict",5,DescribePlan(other,now));
            if(p.IsOppositeConflict(other,now))
                throw new CliError("同一时刻不能同时息屏和亮屏。","action_conflict",5,DescribePlan(other,now));
        }
    }

    object ChangePlan(CliRequest r,DateTime now)
    {
        var old=r.Command=="plans add"?null:RequirePlan(r);
        ScreenPlan p=null;
        bool changed=true;
        if(r.Command=="plans add"||r.Command=="plans update"){
            p=ReadRule(r,old,now);
            changed=old==null||!SamePlan(p,old);
            if(changed)ValidateChange(p,now,true);
        }else if(r.Command=="plans skip"||r.Command=="plans unskip"){
            DateTime day=ParseLocal(r.Require("date"),"yyyy-MM-dd");
            string error=old.DateSkipError(day,now);
            if(error!=null)throw new CliError(error);
            bool skip=r.Command=="plans skip";
            changed=old.DateSkipped(day.Ticks)!=skip;
            p=changed?old.WithDateSkip(day,skip):old;
            if(changed&&!skip)ValidateChange(p,now,false);
        }else if(r.Command!="plans delete"){
            p=old.Copy();
            p.On=r.Command=="plans resume";
            changed=p.On!=old.On;
            if(changed&&p.On){
                if(p.Mode==0&&p.DateSkipError(new DateTime(p.DateTicks),now)!=null)
                    throw new CliError("该计划已过期、执行或跳过，请先调整时间。","expired",5);
                ValidateChange(p,now,false);
            }
        }
        if(changed&&r.Apply){
            var next=new List<ScreenPlan>(plans);
            if(p!=null&&(old==null||p.On!=old.On||!SameSchedule(p,old)))p.ArmedAt=now;
            if(old==null){p.Id=Guid.NewGuid().ToString();next.Add(p);}
            else if(p==null)next.Remove(old);
            else next[next.IndexOf(old)]=p;
            if(!Commit(next))throw SaveFailure();
            if(p==null&&selected==old.Id)selected=null;
            Render();
            Feedback("已通过命令行更新计划");
        }
        return new {changed,before=DescribePlan(old,now),after=DescribePlan(p,now)};
    }

    static CliError SaveFailure()
    {
        return new CliError("未能保存设置，请检查本地文件是否可写。","save_failed",6);
    }

    int RemainingSeconds()
    {
        return elapsed.IsRunning?Math.Max(0,(int)Math.Ceiling(limit-elapsed.Elapsed.TotalSeconds)):0;
    }

    object ChangeCountdown(CliRequest r)
    {
        bool run=r.Command=="countdown start";
        int seconds=run?PositiveSeconds(r.Require("seconds"),1440*3600+3599):0;
        int previousSeconds=RemainingSeconds();
        if(run&&elapsed.IsRunning)throw new CliError("倒计时正在运行，请先取消，不能直接覆盖。","countdown_running",5);
        bool changed=run||elapsed.IsRunning;
        if(changed&&r.Apply){
            if(run){
                hours.Text=(seconds/3600).ToString(CultureInfo.InvariantCulture);
                sliders[1].Value=seconds/60%60;sliders[2].Value=seconds%60;
            }
            StartStop();
            UpdateTimedStatus(DateTime.Now);
        }
        return new {changed,previousSeconds,running=run,seconds};
    }

    object ChangeIdle(CliRequest r)
    {
        bool enabled=r.Command=="idle on";
        int previousSeconds=IdleSeconds();
        bool previousEnabled=idleSwitch.IsChecked==true;
        int seconds=enabled?PositiveSeconds(r.Require("seconds"),89999):previousSeconds;
        bool changed=enabled!=previousEnabled||seconds!=previousSeconds;
        if(changed&&r.Apply){
            if(idleDirty)throw new CliError("界面正在调整无操作时长，请稍后再试。","busy",5);
            if(!PersistIdle(enabled?seconds:-seconds))throw SaveFailure();
            idleParts[0].Value=seconds/3600;
            idleParts[1].Value=seconds/60%60;
            idleParts[2].Value=seconds%60;
            idleSwitch.IsChecked=enabled;
            idleDirty=false;
            sampled=false;
            idleFired=false;
            PollIdle();
            UpdateTimedStatus(DateTime.Now);
        }
        return new {changed,previousEnabled,previousSeconds,enabled,seconds,
            windowsSuppressed=enabled||!plansEnabled};
    }

    object SkipOnce(CliRequest r,DateTime now)
    {
        DateTime? guard=r["due"]==null?(DateTime?)null:ParseLocal(r["due"],LocalStamp);
        var due=skipDeadline;
        if(!due.HasValue)throw new CliError("当前没有可跳过的定时息屏提醒。","no_reminder",4);
        if(guard.HasValue&&guard!=due)throw new CliError("提醒时间已经改变，请重新查询。","stale_reminder",5);
        var ids=Skippable(due.Value,now);
        if(ids.Count==0)throw new CliError("本次提醒已失效。","no_reminder",4);
        bool? saved=r.Apply?(bool?)ApplySkip(due.Value,ids):null;
        return new {due=Stamp(due.Value),ids,saved,warning=saved==false?"已跳过本次，但未能保存，重启后可能失效。":null};
    }

    object ExecuteCli(CliRequest r,DateTime now)
    {
        if(r.Command=="status")return CliStatus(now);
        if(r.Command=="countdown start"||r.Command=="countdown cancel")return ChangeCountdown(r);
        if(r.Command=="idle on"||r.Command=="idle off")return ChangeIdle(r);
        if(r.Command=="off"){
            bool cancelsCountdown=elapsed.IsRunning;
            if(r.Apply){
                if(!TryImmediateOff())throw new CliError("息屏请求失败。","off_failed",6,new {cancelsCountdown});
                UpdateTimedStatus(DateTime.Now);
            }
            return new {cancelsCountdown,minimizesWindow=true,requested=r.Apply};
        }

        if(locked)throw new CliError("无法读取计划，已保留原文件。","plans_unavailable",6);
        if(r.Command=="plans list")return ListPlans(r,now);
        if(r.Command=="plans get")return DescribePlan(RequirePlan(r),now);
        if(r.Command=="skip")return SkipOnce(r,now);
        if(r["if-revision"]!=null&&r["if-revision"]!=planRevision)
            throw new CliError("计划已变更，请重新查询和预览。","stale_revision",5);
        if(editing!=null||overlay!=null)throw new CliError("界面正在编辑或确认操作，请完成后再试。","busy",5);

        bool toggle=r.Command=="schedule on"||r.Command=="schedule off";
        object result;
        if(toggle){
            bool enabled=r.Command=="schedule on";
            bool changed=enabled!=plansEnabled;
            if(changed&&r.Apply){
                planSwitch.IsChecked=enabled;
                if(plansEnabled!=enabled)throw SaveFailure();
            }
            result=new {changed,enabled};
        }else result=ChangePlan(r,now);
        if(r.Apply){
            if(idleSwitch.IsChecked!=true)PollIdle();
            UpdateTimedStatus(DateTime.Now);
        }
        return result;
    }
}
