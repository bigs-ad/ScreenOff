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
$stamp = $day.AddHours(15.5)
SetField $view previous ($stamp.AddSeconds(-1))
$consumer = $type.GetMethod('TickPlans',$binding).GetParameters()[1].ParameterType
$received = [Collections.Generic.List[string]]::new()
$receive = {param($batch) foreach ($item in $batch) { $received.Add($item.Message) }} -as $consumer
$null = InvokePart $view TickPlans @($stamp,$receive)
Check ($received.Count -eq 1 -and $received[0] -eq '参加会议') '同秒实际分发只收到未跳过的提醒'
EnsureQuiet
$win.Close()
