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
    public long LastDay { get; set; }
    public long SkippedDay { get; set; }
    public bool IdleWindow { get; set; }
    public int EndSecond { get; set; }
    public int IdleSeconds { get; set; }

    int Start { get { return Minute * 60 + Second; } }
    int Length { get { return (EndSecond - Start + 86400) % 86400; } }
    bool Matches(long day) {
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
        if (!On || !other.On || IdleWindow || other.IdleWindow || Wake == other.Wake ||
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
