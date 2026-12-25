# Exercise the real controls and scheduler in a detached simulation, never the running app.
param([switch]$Worker)
$ErrorActionPreference = 'Stop'
if (!$Worker) {
    & "$env:WINDIR/System32/WindowsPowerShell/v1.0/powershell.exe" -NoProfile -NonInteractive -STA -File $PSCommandPath -Worker
    if ($LASTEXITCODE) { throw 'Skip next screen-off checks failed' }
    return
}
. (Join-Path $PSScriptRoot 'OfflineWpf.ps1')

function AddRule([string[]]$options) {
    $reply = Request (@('plans','add','--apply') + $options)
    if (!$reply.applied) { throw $reply.error.message }
    $reply.data.after.id
}
function Rule($id) { (Request @('plans','get','--id',$id)).data }
function State { (Request @('status')).data }
function Refresh {
    $null = InvokePart $view UpdateTimedStatus @([datetime]::Now)
    Layout
}
function PickRow($id) { Press ((Field $view 'rows').Children | Where-Object Tag -eq $id) }
function NextDay {
    Press ((Field $view 'dayTitle').Parent.Children | Where-Object {
        [Windows.Automation.AutomationProperties]::GetName($_) -eq '时间轴后一天'
    })
}
function CheckLayout {
    $button = Field $view skipNext
    $summary = (Field $view forecast).Parent
    $left = Field $view note
    $footer = $button.Parent
    $end = $summary.TranslatePoint([Windows.Point]::new($summary.ActualWidth,0),$footer).X
    $edge = $button.TranslatePoint([Windows.Point]::new(0,0),$footer).X
    Check ($left.ActualWidth -gt 150 -and $end -le $edge-8 -and
        $button.Content.ActualWidth -le $button.ActualWidth-8 -and
        $button.Content.ActualHeight -le $button.ActualHeight-2 -and
        $edge+$button.ActualWidth -le $footer.ActualWidth+1) '日期、操作反馈、按钮和缩放手柄互不遮挡'
}

. OpenView
Refresh
$button = Field $view skipNext
Check (!$button.IsEnabled -and (Field $view forecast).Text -eq '暂无' -and
    [Windows.Automation.AutomationProperties]::GetName($button) -eq '跳过下次息屏') '无待执行息屏时禁用按钮'
$day = [datetime]::Today.AddDays(2)
$date = $day.ToString('yyyy-MM-dd')
$week = 1 + (([int]$day.DayOfWeek + 6) % 7)
$at = $date+'T19:45:15'
$wake = AddRule @('--type','wake','--at','19:45:14','--repeat','once','--date',$date)
$notify = AddRule @('--type','notify','--at','19:45:15','--repeat','once','--date',$date,'--message','喝水')
Check (!$button.IsEnabled -and !(State).nextOffAt) '亮屏与仅提醒不参与预计息屏'
$paused = AddRule @('--type','off','--at','19:45:15','--repeat','daily')
$null = Request @('plans','pause','--id',$paused,'--apply')
$once = AddRule @('--type','off','--at','19:45:15','--repeat','once','--date',$date)
$weekly = AddRule @('--type','off','--at','19:45:15','--repeat','weekly','--days',$week)
$later = AddRule @('--type','off','--at','19:45:16','--repeat','once','--date',$date)
$null = Request @('schedule','off','--apply')
Check (!$button.IsEnabled -and !(State).nextOffAt) '暂停计划总开关后不误跳'
$null = Request @('schedule','on','--apply')
Press (Field $view start)
Check ($button.IsEnabled -and (State).nextOffSource -eq '倒计时') '倒计时优先于更晚的计划'
$old = Field $view displayedOff
Press (Field $view start)
Press (Field $view start)
SetField $view displayedOff $old
Press $button
Check ((State).countdown.running -and (Field $view note).Text -like '*重新确认*') '旧预报不能取消新启动的倒计时'
Press $button
Check (!(State).countdown.running -and (Field $view start).IsEnabled -and
    (State).nextOffAt -eq $at -and !(Rule $once).skippedDates.Count) '取消本次倒计时，计划与预设不变'
CheckLayout
PickRow $once
Press (Field $view edit)
Check (!$button.IsEnabled) '编辑中不并发修改计划'
Press (Field $view cancel)
Press (Field $view dayTitle)
Check (!$button.IsEnabled -and (Field $view overlay)) '选择日期时不能误触底部操作'
$null = InvokePart $view Dismiss
NextDay
Press (Field $view laneButtons)[1]
PickRow $wake
Check ($button.IsEnabled -and (State).nextOffAt -eq $at -and
    (Request @('skip')).error.code -eq 'no_reminder') '无需开启提醒或等到弹窗，CLI 的弹窗跳过语义不变'
$lock = [IO.File]::Open($file,'Open','Read','None')
try { Press $button } finally { $lock.Dispose() }
Check ((State).nextOffAt -eq $at -and !(Rule $weekly).skippedDates.Count -and
    !(Rule $once).skippedDates.Count -and (Field $view note).Text -like '计划未保存*') '保存失败不跳过、不误报成功且能重试'
$old = Field $view displayedOff
SetField $view skipDeadline ([datetime]$at)
Press $button
Check ((Rule $once).state -eq '已跳过' -and (Rule $weekly).enabled -and
    (Rule $weekly).nextAt -eq ($day.AddDays(7).ToString('yyyy-MM-dd')+'T19:45:15') -and
    !(Field $view skipDeadline) -and (State).nextOffAt -eq ($date+'T19:45:16') -and
    (Field $view forecast).Text -like '*19:45:16*' -and (Field $view note).Text -like '已跳过*19:45:15*') '同秒息屏一起跳过，提醒状态清除，后一秒继续有效'
Check ((Field $view selected) -eq $wake -and (Field $view renderedDate) -eq $day.AddDays(-1) -and
    !(Rule $paused).skippedDates.Count -and !(Rule $notify).skippedDates.Count -and
    (State).nextWakeAt -eq ($date+'T19:45:14')) '不受筛选、所选日期和行影响，不改暂停项、亮屏及仅提醒'
# Route only the second mouse-down through this detached button. Do not send desktop input.
$double = [Windows.Input.MouseButtonEventArgs]::new([Windows.Input.Mouse]::PrimaryDevice,0,[Windows.Input.MouseButton]::Left)
$double.RoutedEvent = [Windows.UIElement]::PreviewMouseLeftButtonDownEvent
$double.GetType().GetProperty('ClickCount').SetValue($double,[int]2)
$button.RaiseEvent($double)
Check ($double.Handled -and !(Rule $later).skippedDates.Count) '双击时拦截第二次按下'
SetField $view displayedOff $old
Press $button
Check (!(Rule $later).skippedDates.Count -and (State).nextOffAt -eq ($date+'T19:45:16')) '过期操作不会跳过后一条'
$win.Close()

. OpenView
Refresh
$button = Field $view skipNext
NextDay
NextDay
PickRow $once
$restore = Field $view dateAction
Check ($restore.Content -like '恢复*' -and (Rule $weekly).skippedDates[0] -eq $date) '重新打开后仍可按日期恢复'
Press $restore
Check ((State).nextOffAt -eq $at -and (Rule $weekly).skippedDates.Count -eq 1) '单独恢复一条不影响同秒其他计划'
Press $button
$stamp = [datetime]$at
SetField $view previous ($stamp.AddSeconds(-1))
$consumer = $type.GetMethod('TickPlans',$binding).GetParameters()[1].ParameterType
$received = [Collections.Generic.List[string]]::new()
$receive = {param($batch) foreach ($item in $batch) { $received.Add($item.Message) }} -as $consumer
$null = InvokePart $view TickPlans @($stamp,$receive)
Check ($received.Count -eq 1 -and $received[0] -eq '喝水' -and
    $win.WindowState -eq 'Normal' -and (Rule $once).enabled) '实际分发时仅提醒照常送达，不触发模拟息屏'
foreach ($id in @($paused,$wake,$notify,$once,$weekly,$later)) {
    $null = Request @('plans','delete','--id',$id,'--apply')
}
Check (!(State).planCount -and !$button.IsEnabled) '最后一项移除后无目标'

$null = Request @('idle','on','--seconds','60','--apply')
Press $button
$s = State
Check ($s.manualIdle.enabled -and $s.nextOffSource -eq '手动无操作' -and
    ([datetime]$s.nextOffAt-[datetime]$s.now).TotalSeconds -ge 118) '手动模式只跳过一次，预报顺延一个阈值'
$period = Field $view currentPeriod
SetField $view sampled $false
function Due([int]$ms,[int]$last) {
    InvokePart $view ShouldFireIdle @([uint32]$ms,[uint32]$last,$period)
}
for ($ms=0;$ms -lt 130000;$ms+=1000) {
    if (Due $ms ([Math]::Min($ms,10000))) { throw "无操作过早触发: $ms" }
}
Check ((Due 130000 10000) -and !(Due 131000 10000) -and !(Field $view idleSkips).Count) '输入重置计时，跳过第一次阈值，第二次正常触发且不连发'
$null = Request @('idle','off','--apply')

$start = [datetime]::Now.AddMinutes(-2)
$end = $start.AddMinutes(45)
$active = AddRule @('--type','window','--at',$start.ToString('HH:mm:ss'),'--end',$end.ToString('HH:mm:ss'),'--repeat','daily','--idle-seconds','600')
Press $button
$s = State
Check ($s.activeWindow.id -eq $active -and !$s.activeWindow.skippedDates.Count -and
    (Field $view planRemaining).Text -eq '00:20:00' -and
    ([datetime]$s.nextOffAt-[datetime]$s.now).TotalSeconds -ge 1198) '当前分时只延后一次，右侧倒计时与底部预报一致'
$null = Request @('plans','delete','--id',$active,'--apply')
Check (!(Field $view idleSkips).Count) '删除时段清除临时跳过'
$window = AddRule @('--type','window','--at','23:59:00','--end','00:04:00','--repeat','weekly','--days',$week,'--idle-seconds','120')
$tomorrow = $day.AddDays(1).ToString('yyyy-MM-dd')
Check ((State).nextOffAt -eq ($tomorrow+'T00:01:00')) '预报跨午夜时段的首次无操作触发'
Press $button
Check ((State).nextOffAt -eq ($tomorrow+'T00:03:00') -and !(Rule $window).skippedDates.Count) '跨午夜仍属于同一时段，没有跳过整段'
Press $button
Check ((State).nextOffAt -eq ($day.AddDays(8).ToString('yyyy-MM-dd')+'T00:01:00')) '延后超出时段时正确显示下周，临时跳过不跨时段'
$null = Request @('schedule','off','--apply')
$null = Request @('schedule','on','--apply')
Check ((State).nextOffAt -eq ($tomorrow+'T00:01:00')) '暂停并恢复计划后不沿用失效的临时跳过'
$fix = AddRule @('--type','off','--at','00:01:00','--repeat','once','--date',$tomorrow)
$toggle = (Field $view main).Children[0].Children | Where-Object Content -eq '深色模式'
Act $toggle Toggle ([Windows.Automation.Provider.IToggleProvider]) Toggle
$scale = Field $view workspaceScale
$scale.ScaleX = $scale.ScaleY = 490.0/690
Check ((State).nextOffSource -eq '多项同时') '同一秒多种来源只显示一次'
$lock = [IO.File]::Open($file,'Open','Read','None')
try { Press $button } finally { $lock.Dispose() }
Check ((State).nextOffSource -eq '多项同时' -and !(Field $view idleSkips).Count) '写入失败不单独消耗同秒的无操作触发'
Press $button
Check ((Rule $fix).skippedDates[0] -eq $tomorrow -and (State).nextOffAt -eq ($tomorrow+'T00:03:00') -and
    !(Field $view dark)) '浅色最小缩放下同时跳过到点和分时息屏'
CheckLayout
EnsureQuiet
$win.Close()
