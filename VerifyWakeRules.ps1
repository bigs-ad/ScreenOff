$ErrorActionPreference = 'Stop'
Add-Type -Path (Join-Path $PSScriptRoot 'ScreenPlan.cs')
$now = [datetime]'2026-12-02T09:00:00'
$monday = [datetime]'2027-01-18'

function New-Plan([bool]$Wake, [int]$Mode, [int]$Days = 0, [datetime]$Day = $monday) {
    $p = [ScreenPlan]::new()
    $p.Wake = $Wake
    $p.Mode = $Mode
    $p.Days = $Days
    $p.DateTicks = $Day.Date.Ticks
    $p.Minute = 600
    $p.Second = 5
    $p.On = $true
    $p
}
function Check-Pair($a, $b, [bool]$expected, $label) {
    if ($a.IsOppositeConflict($b, $now) -ne $expected -or
        $b.IsOppositeConflict($a, $now) -ne $expected) { throw "Failed: $label" }
}

$legacy = [System.Text.Json.JsonSerializer]::Deserialize('{"Mode":1,"Minute":600,"Second":5,"On":true}', [ScreenPlan])
if ($legacy.Wake) { throw 'Legacy plan changed action' }
$daily = New-Plan $true 1
Check-Pair $daily $legacy $true 'old screen-off plan vs daily wake'
$once = New-Plan $false 0
$weekly = New-Plan $true 2 2
Check-Pair $weekly $once $true 'one-off far beyond next week'
Check-Pair (New-Plan $true 0) $once $true 'same date'
Check-Pair (New-Plan $true 0 0 $monday.AddDays(1)) $once $false 'different dates'
Check-Pair (New-Plan $true 2 4) $once $false 'wrong weekday'
Check-Pair $weekly (New-Plan $false 2 6) $true 'partial weekday overlap'
Check-Pair $weekly (New-Plan $false 2 4) $false 'disjoint weekdays'
Check-Pair $weekly $daily $false 'same action'
Check-Pair $weekly (New-Plan $false 0 0 $now.AddDays(-1)) $false 'expired one-off'
$once.LastDay = $monday.Ticks
Check-Pair $daily $once $false 'already executed one-off'
$once.LastDay = 0
$once.Second++
Check-Pair $daily $once $false 'different seconds'
$once.Second--
$once.On = $false
Check-Pair $daily $once $false 'disabled plan'
$once.On = $true
$once.IdleWindow = $true
Check-Pair $daily $once $false 'idle window is not a fixed-time action'
$once.IdleWindow = $false
$notice = New-Plan $false 1
$notice.NotifyOnly = $true
Check-Pair $daily $notice $false 'a notice does not block wake'
Check-Pair $once $notice $false 'a notice does not block screen off'
$once.SkippedDay = $monday.Ticks
if ($once.Next($now) -ne [datetime]::MaxValue) { throw 'Skipped one-off was rescheduled' }
$weekly.SkippedDay = $monday.Ticks
if ($weekly.Next($monday) -ne $monday.AddDays(7).AddHours(10).AddSeconds(5)) { throw 'Weekly skip affected next week' }
$legacy.SkippedDay = $monday.Ticks
if ($legacy.Next($monday) -ne $monday.AddDays(1).AddHours(10).AddSeconds(5)) { throw 'Daily skip affected tomorrow' }

# The internal activation time is not part of the saved plan. Test the precise
# polling boundary without relying on how quickly a CLI process can start.
$flags = [Reflection.BindingFlags]'Instance,NonPublic'
$armed = [ScreenPlan].GetProperty('ArmedAt',$flags)
$dispatch = [ScreenPlan].GetMethod('NextForTick',$flags)
$due = $monday.AddHours(10).AddSeconds(5)
$interval = @($due.AddMilliseconds(-90),$due.AddMilliseconds(110))
$edited = New-Plan $false 1
$armed.SetValue($edited,$due.AddMilliseconds(25))
if ($dispatch.Invoke($edited,$interval) -ne $due.AddDays(1)) { throw 'New plan caught up an earlier occurrence' }
if ($dispatch.Invoke($daily,$interval) -ne $due) { throw 'Existing plan lost its due occurrence' }
$armed.SetValue($edited,$due.AddMilliseconds(-25))
if ($dispatch.Invoke($edited,$interval) -ne $due) { throw 'Plan armed before due time failed to run' }

# Exceptions are keyed to one local start date, not to the next run or weekday.
$work = New-Plan $true 2 126
$work.Minute = 800
$work.Second = 0
$sat = [datetime]'2026-12-26T13:20:00'
$work.SkippedDates = @($sat.Date.Ticks)
if ($work.Next($sat.AddDays(-2)) -ne $sat.AddDays(-1) -or $work.Next($sat.AddDays(-1)) -ne $sat.AddDays(2)) {
    throw 'A skipped Saturday must not affect Friday or Monday'
}
$series = New-Plan $true 2 2
$series.SkippedDates = @($monday.AddDays(14).Ticks,$monday.Ticks,$monday.AddDays(7).Ticks,$monday.Ticks)
$series.SkippedDay = $monday.AddDays(21).Ticks
if ($series.Next($monday) -ne $due.AddDays(28)) { throw 'Weekly exclusions or separate popup skip lost' }
Check-Pair $series (New-Plan $false 0) $false 'one-off on excluded weekday'
Check-Pair $series (New-Plan $false 0 0 $monday.AddDays(28)) $true 'later non-excluded weekday'
Check-Pair $series (New-Plan $false 2 2) $true 'finite exclusions cannot eliminate recurring conflicts'
$block = New-Plan $false 1
$block.IdleWindow = $true
$block.Minute = 1380
$block.Second = 0
$block.EndSecond = 7200
$block.SkippedDates = @($monday.Ticks)
if (!$block.Active($monday.AddHours(1)) -or $block.Active($monday.AddHours(23)) -or
    $block.Active($monday.AddHours(25)) -or !$block.Active($monday.AddHours(47))) {
    throw 'An overnight exception must cover both halves of exactly one window'
}
$onceOff = New-Plan $false 0
$onceOff.SkippedDates = @($monday.Ticks)
if ($onceOff.Next($now) -ne [datetime]::MaxValue -or !$onceOff.On) { throw 'Skipped once is not a pause' }
if ($dispatch.Invoke($onceOff,$interval) -ne [datetime]::MaxValue) { throw 'Skipped plan reached the dispatcher' }
if ($series.Next([datetime]::MaxValue) -ne [datetime]::MaxValue) { throw 'Date overflow' }
'Scheduled wake/off conflict and compatibility checks passed.'
