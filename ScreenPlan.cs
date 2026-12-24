using System;
using System.Globalization;
using System.Linq;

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
    public string Message { get; set; }
    public long LastDay { get; set; }
    public long SkippedDay { get; set; }
    // User-selected local start dates are independent of the last automatic / popup skip.
    // Always replace this array: a CLI preview or failed save must not change the live plan.
    long[] skippedDates;
    public long[] SkippedDates {
        get { return skippedDates; }
        set {
            if (value != null && value.Any(t => t < 0 || t > DateTime.MaxValue.Date.Ticks || t % TimeSpan.TicksPerDay != 0))
                throw new ArgumentException("跳过日期无效。");
            skippedDates = value == null || value.Length == 0 ? null : value.Distinct().OrderBy(t => t).ToArray();
        }
    }
    public bool IdleWindow { get; set; }
    public int EndSecond { get; set; }
    public int IdleSeconds { get; set; }

    internal int Start { get { return Minute * 60 + Second; } }
    internal const int MessageLimit = 60;
    internal static string CleanMessage(string value)
    {
        if (String.IsNullOrWhiteSpace(value)) return null;
        return value.Trim().Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ')
            .Replace('\u2028', ' ').Replace('\u2029', ' ');
    }

    internal static int MessageLength(string value)
    {
        return String.IsNullOrEmpty(value) ? 0 : new StringInfo(value).LengthInTextElements;
    }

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
            var end = OccurrenceEndTicks(DateTicks);
            if (end > DateTime.MaxValue.Ticks) return "时段结束日期超出范围。";
            if (end <= now.Ticks) return "此时段已经结束，请选择未来的时段。";
        }
        return null;
    }
    internal bool Matches(long day) {
        if (day < 0) return false;
        if (Mode == 0) return day == DateTicks / TimeSpan.TicksPerDay;
        return Mode == 1 || (Days & (1 << (int)((day + 8) % 7))) != 0;
    }
    internal bool DateSkipped(long ticks) {
        return skippedDates != null && Array.BinarySearch(skippedDates, ticks) >= 0;
    }
    internal long OccurrenceEndTicks(long dateTicks) {
        return dateTicks + (Start + (IdleWindow ? Length : 0)) * TimeSpan.TicksPerSecond;
    }
    internal string DateSkipError(DateTime date, DateTime now) {
        if (!Matches(date.Ticks / TimeSpan.TicksPerDay)) return "这一天没有该计划。";
        if (date.Ticks == LastDay || date.Ticks == SkippedDay) return "本次计划已执行或已跳过。";
        if (OccurrenceEndTicks(date.Ticks) <= now.Ticks)
            return IdleWindow ? "该时段已结束。" : "该执行时间已过。";
        return null;
    }
    internal ScreenPlan WithDateSkip(DateTime date, bool skip) {
        var result = Copy();
        var dates = skippedDates ?? new long[0];
        result.SkippedDates = skip ? dates.Concat(new[]{date.Ticks}).ToArray() : dates.Where(t => t != date.Ticks).ToArray();
        return result;
    }
    internal void KeepMatchingSkips(ScreenPlan old) {
        if (old != null && old.SkippedDates != null)
            SkippedDates = old.SkippedDates.Where(t => Matches(t / TimeSpan.TicksPerDay)).ToArray();
    }
    public bool Active(DateTime now) {
        return On && IdleWindow && ActiveForDate(now);
    }
    public bool ActiveForDate(DateTime now) {
        long day = now.Ticks / TimeSpan.TicksPerDay;
        int offset = (int)now.TimeOfDay.TotalSeconds - Start;
        // Both halves of an overnight window belong to the date it started.
        if (offset < 0) { day--; offset += 86400; }
        return offset < Length && Matches(day) && !DateSkipped(day * TimeSpan.TicksPerDay);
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
            return due.Date.Ticks != peer.LastDay && due.Date.Ticks != peer.SkippedDay &&
                !peer.DateSkipped(due.Date.Ticks) && peer.Matches(due.Ticks / TimeSpan.TicksPerDay);
        }
        // Two recurring rules eventually coincide iff they share a weekday.
        int days = Mode == 1 ? 127 : Days;
        int peerDays = other.Mode == 1 ? 127 : other.Days;
        return (days & peerDays & 127) != 0;
    }

    public DateTime Next(DateTime after)
    {
        if (!On || (Mode == 2 && (Days & 127) == 0)) return DateTime.MaxValue;
        // Several successive weekly occurrences may be excluded, not just the next seven days.
        DateTime day = Mode == 0 ? new DateTime(DateTicks) : after.Date;
        while (true) {
            if (Matches(day.Ticks / TimeSpan.TicksPerDay) && day.Ticks != LastDay &&
                day.Ticks != SkippedDay && !DateSkipped(day.Ticks)) {
                DateTime due = day.AddSeconds(Start);
                if (due > after) return due;
            }
            if (Mode == 0 || day == DateTime.MaxValue.Date) return DateTime.MaxValue;
            day = day.AddDays(1);
        }
    }
}
