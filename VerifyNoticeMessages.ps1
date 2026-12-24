# Exercise the compiled WPF controls without showing a window, sending input or using the live CLI.
param([switch]$Worker)
$ErrorActionPreference = 'Stop'
if (!$Worker) {
    & "$env:WINDIR/System32/WindowsPowerShell/v1.0/powershell.exe" -NoProfile -NonInteractive -STA -File $PSCommandPath -Worker
    if ($LASTEXITCODE) { throw 'Reminder checks failed' }
    return
}

. (Join-Path $PSScriptRoot 'OfflineWpf.ps1')
[IO.File]::WriteAllText($file,'[{"Id":"legacy","Mode":1,"Minute":930,"On":true,"NotifyOnly":true}]')
function Editor { (Field $view 'overlay').Children[1].Child }
function EnterText($text) { Act (Editor).Children[1] Value ([Windows.Automation.Provider.IValueProvider]) SetValue @($text) }
function Submit { Press (Editor).Children[3].Children[1] }
function NewReminder {
    $sliders = Field $view 'sliders'
    foreach ($i in 0..2) {
        Act $sliders[$i+3] RangeValue ([Windows.Automation.Provider.IRangeValueProvider]) SetValue @([double]@(15,30,0)[$i])
    }
    Act (Field $view 'pointActions')[2] SelectionItem ([Windows.Automation.Provider.ISelectionItemProvider]) Select
    Press (Field $view 'save')
}

. OpenView
Check ((Field $view 'plans').Count -eq 1 -and !(Field $view 'plans')[0].Message) '旧计划不需要补填内容'
NewReminder
EnterText ('字' * 61)
Check (!(Editor).Children[3].Children[1].IsEnabled -and (Editor).Children[2].Children[2].Text -eq '61 / 60') '超过 60 字禁止提交，提示字数'
$long = ('事' * 59) + [char]::ConvertFromUtf32(0x20000)
EnterText $long
Check ((Editor).Children[3].Children[1].IsEnabled -and (Editor).Children[2].Children[2].Text -eq '60 / 60') '修正为 60 字可提交，生僻字不拆分'
$lock = [IO.File]::Open($file,'Open','Read','None')
try { Submit } finally { $lock.Dispose() }
Check ((Editor).Children[1].Text -ceq $long -and (Field $view 'plans').Count -eq 1 -and (Editor).Children[2].Children[1].Text -like '计划未保存*') '写入失败保留输入并提示'
Submit
$id = Field $view 'selected'
$row = (Field $view 'rows').Children | Where-Object Tag -eq $id
Check ($row.Content.Children[5].Text -ceq $long -and $row.ToolTip.Text.Contains($long)) '重试成功，列表和悬停提示含完整内容'
Press (Field $view 'edit')
Press (Field $view 'save')
Check ((Editor).Children[1].Text -ceq $long) '编辑带回原文'
EnterText '不保存'
Press (Editor).Children[3].Children[0]
Press (Field $view 'cancel')
Check ((Field $view 'plans')[1].Message -ceq $long) '取消不改原计划'
NewReminder
EnterText '   '
Submit
Check ($null -eq (Field $view 'plans')[2].Message) '空白按未填写处理'
$win.Close()

. OpenView
$plans = Field $view 'plans'
Check ($plans.Count -eq 3 -and $plans[1].Message -ceq $long) '重新加载计划保留内容'
$add = @('plans','add','--type','notify','--at','15:30','--repeat','daily','--message')
$text = '提交今天的进度报告'
$preview = Request ($add + $text)
Check ($preview.preview -and $preview.data.after.message -ceq $text -and $plans.Count -eq 3) 'CLI 同秒不同内容可预览且不写入'
$created = Request ($add + @($text,'--apply','--if-revision',$preview.revision))
$other = $created.data.after.id
Check ($created.applied -and (Request @('plans','get','--id',$other)).data.message -ceq $text) 'CLI 新增后可按 ID 查询'
Check ((Request ($add + $text)).error.code -eq 'duplicate') 'CLI 保留同规则同内容防重'
Check ((Request ($add + ('字' * 61))).error.code -eq 'invalid_argument' -and
    (Request @('plans','add','--type','wake','--at','08:00','--repeat','daily','--message','测试')).error.code -eq 'invalid_argument') '拒绝超长和非提醒类型内容'

# Let the actual scheduler fire while editing. Route its batch to the real card renderer, never Window.Show.
$row = (Field $view 'rows').Children | Where-Object Tag -eq $id
Press $row
Press (Field $view 'edit')
Press (Field $view 'save')
EnterText '下次显示新内容'
$queue = Field $view 'noticeToast'
$list = Field $queue 'pending'
$cards = Field $queue 'cards'
$stamp = [datetime]::Today.AddDays(1).AddHours(15.5)
SetField $view previous ($stamp.AddSeconds(-1))
$consumer = $type.GetMethod('TickPlans',$binding).GetParameters()[1].ParameterType
$receive = {param($batch) $list.AddRange($batch)} -as $consumer
$null = InvokePart $view TickPlans @($stamp,$receive)
Submit
Check ($list.Count -eq 4 -and $list[1].Message -ceq $long -and $list[3].Message -ceq $text) '同秒四条分别保留触发时的内容'
Check ((Field $view 'plans')[1].LastDay -eq $stamp.Date.Ticks -and (Field $view 'plans')[1].Message -eq '下次显示新内容') '触发时编辑只影响后续提醒'
SetField $queue capacity 4
$null = InvokePart $queue Render @($false,0)
$cards.Measure([Windows.Size]::new(368,348))
$cards.Arrange([Windows.Rect]::new(0,0,368,348))
$cards.UpdateLayout()
$copy = $list[1].Card.Child.Children[0].Children[1]
Check ($copy.Children[1].Text -ceq $long -and $copy.ToolTip.Text -ceq $long -and $copy.ActualHeight -le 76 -and
    $list[0].Card.Child.Children[0].Children[1].Children[1].Text -eq '已到 15:30:00') '有内容显示正文和全文提示，旧提醒保留时间'
$render = [EventHandler]{}
[Windows.Media.CompositionTarget]::add_Rendering($render)
try {
    Press $list[1].Card.Child.Children[0].Children[2]
    $limit = [Diagnostics.Stopwatch]::StartNew()
    while ($list.Count -eq 4 -and $limit.ElapsedMilliseconds -lt 1800) {
        Start-Sleep -Milliseconds 15
        $null = $win.Dispatcher.Invoke([Windows.Threading.DispatcherPriority]::ApplicationIdle,[Action]{})
    }
} finally { [Windows.Media.CompositionTarget]::remove_Rendering($render) }
Check ($list.Count -eq 3 -and $cards.Children.Count -eq 3 -and $list[2].Message -ceq $text -and $list.Message -cnotcontains $long) '知道了只关闭目标卡片'

$update = @('plans','update','--id',$other,'--apply')
Check ((Request ($update + @('--at','16:00'))).data.after.message -ceq $text) '只改时间保留原文'
Check ((Request ($update + @('--message',"  下午`r`n开会  "))).data.after.message -eq '下午 开会') '修改内容并规范换行'
Check ((Request ($update + @('--message',''))).applied -and !(Request @('plans','get','--id',$other)).data.message) '可清空提醒'
$null = Request ($update + @('--message',$text))
$wake = Request ($update + @('--type','wake'))
Check ($wake.applied -and !$wake.data.after.message -and !(Field $view 'plans')[-1].Message) '更换类型清除无关内容'
Check (![IO.File]::ReadAllText((Join-Path $testRoot 'runtime.log')).Contains($text)) '运行日志不记录提醒正文'
EnsureQuiet
$win.Close()
