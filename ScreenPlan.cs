using System;

public sealed class ScreenPlan
{
    public string Id { get; set; }
    public int Mode { get; set; }
    public long DateTicks { get; set; }
    public int Minute { get; set; }
    public int Second { get; set; }
    public int Days { get; set; }
    public bool On { get; set; }
    public bool Wake { get; set; }
    public bool NotifyOnly { get; set; }
    public long LastDay { get; set; }
    public long SkippedDay { get; set; }
    public bool IdleWindow { get; set; }
    public int EndSecond { get; set; }
    public int IdleSeconds { get; set; }

    internal int Start { get { return Minute * 60 + Second; } }
    int Length { get { return (EndSecond - Start + 86400) % 86400; } }
    internal ScreenPlan Copy() { return (ScreenPlan)MemberwiseClone(); }
    // A rule changed between two timer samples must not catch up an occurrence
    // from before the change. Other rules still use the full sampling interval.
    internal DateTime ArmedAt { get; set; }
    internal DateTime NextForTick(DateTime previous, DateTime now) {
        return Next(ArmedAt > previous && ArmedAt <= now ? ArmedAt : previous);
    }
    internal string WindowError(DateTime now) {
        if (Length == 0) return "开始和结束时间不能相同。";
        if (IdleSeconds <= 0 || IdleSeconds >= Length) return "无操作时长须大于零，且短于生效时段。";
        if (Mode == 2 && Days == 0) return "请先选择该时段生效的星期。";
        if (Mode == 0) {
            var end = DateTicks + (Start + Length) * TimeSpan.TicksPerSecond;
            if (end > DateTime.MaxValue.Ticks) return "时段结束日期超出范围。";
            if (end <= now.Ticks) return "此时段已经结束，请选择未来的时段。";
        }
        return null;
    }
    internal bool Matches(long day) {
        if (Mode == 0) return day == DateTicks / TimeSpan.TicksPerDay;
        return Mode == 1 || (Days & (1 << (int)((day + 8) % 7))) != 0;
    }
    public bool Active(DateTime now) {
        return On && IdleWindow && ActiveForDate(now);
    }
    public bool ActiveForDate(DateTime now) {
        long day = now.Ticks / TimeSpan.TicksPerDay;
        int offset = (int)now.TimeOfDay.TotalSeconds - Start;
        return offset >= 0 ? Matches(day) && offset < Length :
            Matches(day - 1) && offset + 86400 < Length;
    }
    public bool Overlaps(ScreenPlan other) {
        if (!IdleWindow || !other.IdleWindow) return false;
        // Anchor one-off rules to their date; recurring pairs repeat every seven days.
        if (Mode != 0 && other.Mode == 0) return other.Overlaps(this);
        long first = Mode == 0 ? DateTicks / TimeSpan.TicksPerDay : 7;
        for (long day = first; day < first + (Mode == 0 ? 1 : 7); day++) {
            if (!Matches(day)) continue;
            for (int delta = -1; delta <= 1; delta++) {
                int start = delta * 86400 + other.Start;
                if (other.Matches(day + delta) && Start < start + other.Length && start < Start + Length) return true;
            }
        }
        return false;
    }

    public bool IsOppositeConflict(ScreenPlan other, DateTime now) {
        if (!On || !other.On || IdleWindow || other.IdleWindow || NotifyOnly || other.NotifyOnly || Wake == other.Wake ||
            Start != other.Start) return false;

        if (Mode == 0 || other.Mode == 0) {
            var once = Mode == 0 ? this : other;
            var peer = Mode == 0 ? other : this;
            var due = once.Next(now);
            if (due == DateTime.MaxValue) return false;
            return due.Date.Ticks != peer.LastDay && due.Date.Ticks != peer.SkippedDay && peer.Matches(due.Ticks / TimeSpan.TicksPerDay);
        }
        // Two recurring rules eventually coincide iff they share a weekday.
        int days = Mode == 1 ? 127 : Days;
        int peerDays = other.Mode == 1 ? 127 : other.Days;
        return (days & peerDays & 127) != 0;
    }

    public DateTime Next(DateTime after)
    {
        if (!On) return DateTime.MaxValue;
        for (int i = 0; i <= 7; i++) {
            DateTime day = Mode == 0 ? new DateTime(DateTicks) : after.Date.AddDays(i);
            DateTime due = day.AddMinutes(Minute).AddSeconds(Second);
            if (due > after && day.Ticks != LastDay && day.Ticks != SkippedDay &&
                (Mode != 2 || (Days & (1 << (int)day.DayOfWeek)) != 0)) return due;
            if (Mode == 0) break;
        }
        return DateTime.MaxValue;
    }
}
