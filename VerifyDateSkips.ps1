# Only the detached, simulated WPF instance receives commands in this test.
param([switch]$Worker)
$ErrorActionPreference = 'Stop'
if (!$Worker) {
    & "$env:WINDIR/System32/WindowsPowerShell/v1.0/powershell.exe" -NoProfile -NonInteractive -STA -File $PSCommandPath -Worker
    if ($LASTEXITCODE) { throw 'Date skip checks failed' }
    return
}
. (Join-Path $PSScriptRoot 'OfflineWpf.ps1')

function AddRule([string[]]$options) {
    $reply = Request (@('plans','add','--apply') + $options)
    if (!$reply.applied) { throw $reply.error.message }
    $reply.data.after.id
}
function Rule($id) { (Request @('plans','get','--id',$id)).data }
function GoDay($name) {
    Press ((Field $view 'dayTitle').Parent.Children | Where-Object {
        [Windows.Automation.AutomationProperties]::GetName($_) -eq $name
    })
}
function CalendarButton($name) {
    $pane = (Field $view 'overlay').Children[1].Child
    $buttons = @($pane.Children | Where-Object { $_ -is [Windows.Controls.Panel] } |
        ForEach-Object { $_.Children } | Where-Object {
            $_ -is [Windows.Controls.Button] -and
            ([Windows.Automation.AutomationProperties]::GetName($_) -eq $name -or $_.Content -eq $name)
        })
    if ($buttons.Count -ne 1) { throw "日历找不到唯一按钮 $name" }
    $buttons[0]
}
function HasDot($button) {
    @($button.Content.Children | Where-Object {
        $_ -is [Windows.Shapes.Ellipse] -and $_.ActualWidth -gt 0 -and $_.ActualHeight -gt 0
    }).Count -eq 1
}
function Marker($kind,$seconds) {
    $buttons = @((Field $view 'marks').Children | Where-Object {
        $_.Tag.Kind.ToString() -eq $kind -and $_.Tag.Start -eq $seconds
    })
    if ($buttons.Count -ne 1) { throw "时间轴找不到唯一 $kind $seconds" }
    $buttons[0]
}
function PickRow($id) { Press ((Field $view 'rows').Children | Where-Object Tag -eq $id) }
function DayNumber($d) { 1 + (([int]$d.DayOfWeek + 6) % 7) }
function Iso($d) { $d.ToString('yyyy-MM-dd') }

$day = [datetime]::Today.AddDays(2)
$date = Iso $day
$label = $day.ToString('MM/dd')
$week = DayNumber $day
$weekLater = Iso $day.AddDays(7)
. OpenView
$wake = AddRule @('--type','wake','--at','13:20','--repeat','weekly','--days',$week)
$toggle = Field $view 'dateAction'
PickRow $wake
Check (!$toggle.IsEnabled) '没有安排的日期不提供跳过'
GoDay '时间轴后一天'
GoDay '时间轴后一天'
Press (Marker Wake 48000)
Check ($toggle.Content -eq "跳过 $label" -and $toggle.IsEnabled -and (Field $view 'selected') -eq $wake) '从时间轴定位到指定日期和计划'
$skip = @('plans','skip','--id',$wake,'--date',$date)
$preview = Request $skip
Check ($preview.preview -and $preview.data.after.skippedDates[0] -eq $date -and
    $preview.data.after.nextAt -eq ($weekLater+'T13:20:00') -and !(Rule $wake).skippedDates.Count) '预览返回跳过后的下次时间，不改原计划'
$lock = [IO.File]::Open($file,'Open','Read','None')
try { Press $toggle } finally { $lock.Dispose() }
Check ($toggle.Content -eq "跳过 $label" -and !(Rule $wake).skippedDates.Count -and
    (Field $view 'drawerNote').Text -like '计划未保存*') '保存失败可重试，不误报成功'
Press $toggle
$state = Request @('status')
Check ((Rule $wake).enabled -and $toggle.Content -eq "恢复 $label" -and
    $state.data.nextWakeAt -eq ($weekLater+'T13:20:00') -and (Marker Wake 48000).ToolTip.Contains('已跳过')) '跳过不暂停，时间轴和下次亮屏同步更新'
Check ((Request ($skip + @('--apply','--if-revision',$preview.revision))).error.code -eq 'stale_revision' -and
    !(Request ($skip + '--apply')).data.changed) '过时版本被拒绝，同日期重复跳过不累加'
Check ((Request @('plans','skip','--id',$wake,'--date',(Iso $day.AddDays(1)))).error.code -eq 'invalid_argument' -and
    (Request @('plans','skip','--id',$wake,'--date',(Iso $day.AddDays(-7)))).error.code -eq 'invalid_argument') '拒绝不匹配和过去的日期'
$second = Request @('plans','skip','--id',$wake,'--date',$weekLater,'--apply')
Check ($second.applied -and $second.data.after.skippedDates.Count -eq 2 -and
    $second.data.after.nextAt -eq ((Iso $day.AddDays(14))+'T13:20:00')) '连续跳过两周不会误判过期'
$win.Close()

. OpenView
$toggle = Field $view 'dateAction'
GoDay '时间轴后一天'
GoDay '时间轴后一天'
Press (Marker Wake 48000)
Press (Field $view 'timeHeader')
Check ($toggle.Content -eq "恢复 $label" -and (Rule $wake).skippedDates.Count -eq 2) '重载及排序保留选择和指定日期'
$off = AddRule @('--type','off','--at','13:20','--repeat','once','--date',$date)
$restore = @('plans','unskip','--id',$wake,'--date',$date,'--apply')
Press $toggle
Check ((Request $restore).error.code -eq 'action_conflict' -and (Rule $wake).skippedDates.Count -eq 2 -and
    (Field $view 'drawerNote').Text -like '计划冲突*') '恢复前校验同秒相反动作，失败保持原状态'
Press (Marker Off 48000)
Press $toggle
Check ((Rule $off).enabled -and (Rule $off).state -eq '已跳过' -and !(Request @('status')).data.nextOffAt) '一次性息屏可跳过且不再参与预计息屏'
GoDay '时间轴选择日期'
$marked = CalendarButton $date
$tip = $marked.ToolTip.Text
Check ((HasDot $marked) -and $tip.Contains('已跳过 2 条') -and $tip.Contains('息屏') -and $tip.Contains('亮屏')) '选中日也显示圆点，同秒两种计划均列入提示'
Press (CalendarButton '取消')
Press (Field $view 'pause')
Press (Field $view 'pause')
Check ((Rule $off).enabled -and (Rule $off).skippedDates[0] -eq $date) '暂停再启用不清除日期例外'
$restored = Request $restore
Check ($restored.applied -and $restored.data.after.nextAt -eq ($date+'T13:20:00') -and
    $restored.data.after.skippedDates[0] -eq $weekLater) '指定日期恢复不影响另一天'
Press (Marker Wake 48000)
Press (Field $view 'edit')
Check (!$toggle.IsEnabled -and (Request ($skip + '--apply')).error.code -eq 'busy') '编辑期间禁止并发修改'
Press (Field $view 'save')
Check ((Rule $wake).skippedDates[0] -eq $weekLater) '界面编辑后保留适用的例外'
$null = Request @('plans','update','--id',$wake,'--at','14:20','--apply')
Check ((Rule $wake).skippedDates[0] -eq $weekLater) '只改时刻仍按日期跳过'
Press (Marker Off 48000)
Press $toggle
Check ((Request @('status')).data.nextTimedOffAt -eq ($date+'T13:20:00')) '界面恢复立即更新预计息屏'

$days = (DayNumber $day.AddDays(-1)).ToString()+','+$week
$window = AddRule @('--type','window','--repeat','weekly','--days',$days,'--at','23:00','--end','02:00','--idle-seconds','120')
Press (Marker Window 0)
$prior = $day.AddDays(-1)
Check ($toggle.Content -eq ('跳过 '+$prior.ToString('MM/dd'))) '凌晨横条明确标注前一天的开始日期'
Press $toggle
$plan = (Field $view 'plans') | Where-Object Id -eq $window
Check (!$plan.Active($day.AddMinutes(-1)) -and !$plan.Active($day.AddHours(1)) -and
    $plan.Active($day.AddHours(23)) -and (Rule $window).skippedDates[0] -eq (Iso $prior)) '跨午夜整段跳过，不影响同一计划今晚的时段'
Press (Marker Window 82800)
Check ($toggle.Content -eq "跳过 $label") '两段横条可分别选择'
Press (Marker Window 0)
Press $toggle
Check (!(Rule $window).skippedDates.Count) '跨夜时段可以恢复'

$notice = @('--type','notify','--at','15:30','--repeat','daily','--message')
$one = AddRule ($notice + '提交报告')
$two = AddRule ($notice + '参加会议')
Press (Marker Notice 55800)
Check (!$toggle.IsEnabled) '聚合图标须先选定具体计划'
PickRow $one
Press $toggle
Check ((Rule $one).skippedDates[0] -eq $date -and !(Rule $two).skippedDates.Count -and
    (Field $view 'rows').Children.Count -eq 2) '仅影响聚合组中的一条提醒，保持筛选'

# A matching weekday in the following month, distinct from the already skipped week.
$nextMonth = [datetime]::new($day.Year,$day.Month,1).AddMonths(1)
$target = $nextMonth.AddDays(7 + (7 + [int]$day.DayOfWeek - [int]$nextMonth.DayOfWeek) % 7)
$targetDate = Iso $target
foreach ($id in $wake,$window) {
    $result = Request @('plans','skip','--id',$id,'--date',$targetDate,'--apply')
    if (!$result.applied) { throw $result.error.message }
}
$saved = (Get-FileHash -LiteralPath $file).Hash
$draft = Field $view 'date'
GoDay '时间轴选择日期'
$modal = Field $view 'overlay'
$size = $modal.Children[1].RenderSize
Check ($modal.Parent -eq (Field $view 'drawerLayers') -and
    (CalendarButton $date).ToolTip.Text -like '*仅提醒*提交报告*') '日历在抽屉内打开，提示区分同秒提醒'
Press (CalendarButton '下个月')
$marked = CalendarButton $targetDate
Check ((HasDot $marked) -and $marked.ToolTip.Text -like '*已跳过 2 条*14:20:00*亮屏*23:00:00*次日*分时息屏*' -and
    !(HasDot (CalendarButton (Iso $target.AddDays(1))))) '只看提醒时仍标出所有计划，跨夜只标开始日'
Check ($modal -eq (Field $view 'overlay') -and $modal.Children[1].RenderSize -eq $size -and
    (Field $view 'renderedDate') -eq $day) '翻月不重开或改变弹框大小，不提前切换时间轴'
Press (CalendarButton '取消')
Check (!(Field $view 'overlay') -and (Field $view 'renderedDate') -eq $day -and
    (Field $view 'selected') -eq $one) '取消浏览保留日期和选中计划'
GoDay '时间轴选择日期'
Press (CalendarButton '下个月')
Press (CalendarButton $targetDate)
Check (!(Field $view 'overlay') -and (Field $view 'renderedDate') -eq $target -and
    (Field $view 'kindFilter').ToString() -eq 'Notice' -and (Field $view 'date') -eq $draft -and
    (Get-FileHash -LiteralPath $file).Hash -eq $saved) '跨月选日保留类型筛选，不改编辑日期和计划文件'
Press (Marker Wake 51600)
Press $toggle
GoDay '时间轴选择日期'
$remaining = CalendarButton $targetDate
Check ((HasDot $remaining) -and $remaining.ToolTip.Text -like '*已跳过 1 条*分时息屏*' -and
    $remaining.ToolTip.Text -notlike '*亮屏*') '恢复一条后圆点仍在，提示只列剩余计划'
Press (CalendarButton '取消')
Press (Marker Window 82800)
Press $toggle
GoDay '时间轴选择日期'
Check (!(HasDot (CalendarButton $targetDate)) -and !(CalendarButton $targetDate).ToolTip) '恢复当天最后一条后移除标记与提示'
Press (CalendarButton '上个月')
Check (HasDot (CalendarButton $date)) '回到原月份仍显示另一日期的跳过记录'
Press (CalendarButton (Iso $nextMonth))
Check ((Field $view 'renderedDate') -eq $nextMonth) '可直接选择月末后显示的下月日期'
GoDay '时间轴选择日期'
Press (CalendarButton '回到今天')
Check (!(Field $view 'overlay') -and !(Field $view 'chartDate') -and
    (Field $view 'renderedDate') -eq [datetime]::Today) '回到今天恢复自动跟随日期'

$stamp = $day.AddHours(15.5)
SetField $view previous ($stamp.AddSeconds(-1))
$consumer = $type.GetMethod('TickPlans',$binding).GetParameters()[1].ParameterType
$received = [Collections.Generic.List[string]]::new()
$receive = {param($batch) foreach ($item in $batch) { $received.Add($item.Message) }} -as $consumer
$null = InvokePart $view TickPlans @($stamp,$receive)
Check ($received.Count -eq 1 -and $received[0] -eq '参加会议') '同秒实际分发只收到未跳过的提醒'
EnsureQuiet
$win.Close()
