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
    public long LastDay { get; set; }

    public DateTime Next(DateTime after)
    {
        if (!On) return DateTime.MaxValue;
        for (int i = 0; i <= 7; i++) {
            DateTime day = Mode == 0 ? new DateTime(DateTicks) : after.Date.AddDays(i);
            DateTime due = day.AddMinutes(Minute).AddSeconds(Second);
            if (due > after && day.Ticks != LastDay &&
                (Mode != 2 || (Days & (1 << (int)day.DayOfWeek)) != 0)) return due;
            if (Mode == 0) break;
        }
        return DateTime.MaxValue;
    }
}
