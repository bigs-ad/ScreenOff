using System;
using System.Collections.Generic;
using System.Linq;

internal enum PlanKind { Off, Wake, Notice, Window }

// A calendar projection, not the execution queue. Paused and past entries remain discoverable.
internal sealed class PlanMark
{
    public const int DaySeconds = 86400;
    public const double IconWidth = 30;
    public readonly PlanKind Kind;
    public readonly List<ScreenPlan> Plans = new List<ScreenPlan>();
    public readonly int Start;
    // The midnight fragment of an overnight window belongs to yesterday's occurrence.
    public string CarryId { get; private set; }
    public int End { get; private set; }
    public double Center { get { return (Start + End) / 2.0; } }

    PlanMark(ScreenPlan plan, int start, int end)
    {
        Kind = KindOf(plan);
        Plans.Add(plan);
        Start = start;
        End = end;
    }

    public static PlanKind KindOf(ScreenPlan p)
    {
        return p.IdleWindow ? PlanKind.Window : p.NotifyOnly ? PlanKind.Notice :
            p.Wake ? PlanKind.Wake : PlanKind.Off;
    }

    public static IEnumerable<PlanMark> ForDay(IEnumerable<ScreenPlan> plans, DateTime date, double width)
    {
        long day = date.Date.Ticks / TimeSpan.TicksPerDay;
        foreach (var lane in plans.GroupBy(KindOf)) {
            var marks = new List<PlanMark>();
            foreach (var p in lane.OrderBy(p => p.Start)) {
                if (p.IdleWindow) {
                    bool overnight = p.EndSecond < p.Start;
                    if (overnight && p.EndSecond > 0 && p.Matches(day - 1))
                        marks.Add(new PlanMark(p, 0, p.EndSecond) { CarryId = p.Id });
                    if (p.Matches(day))
                        marks.Add(new PlanMark(p, p.Start, overnight ? DaySeconds : p.EndSecond));
                } else if (p.Matches(day)) {
                    var last = marks.LastOrDefault();
                    // Compare against the cluster centre, not the previous event: a dense
                    // chain of reminders must not collapse the entire day into one icon.
                    if (last != null && (p.Start - last.Center) * width / DaySeconds < IconWidth) {
                        last.Plans.Add(p);
                        last.End = p.Start;
                    } else marks.Add(new PlanMark(p, p.Start, p.Start));
                }
            }
            if (lane.Key != PlanKind.Window) {
                foreach (var mark in marks) yield return mark;
                continue;
            }

            // Adjacent minute-long windows can be narrower than a single pixel.
            // Group those slivers rather than letting the last one cover its neighbours.
            PlanMark previous = null;
            foreach (var mark in marks.OrderBy(m => m.Start)) {
                if (previous != null && (mark.Center - previous.Center) * width / DaySeconds < 12) {
                    previous.Plans.AddRange(mark.Plans);
                    previous.End = Math.Max(previous.End,mark.End);
                } else {
                    if (previous != null) yield return previous;
                    previous = mark;
                }
            }
            if (previous != null) yield return previous;
        }
    }
}
