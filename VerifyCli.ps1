param(
    [string]$Executable=(Join-Path $PSScriptRoot 'dist/息屏助手.exe'),
    [string]$Client=(Join-Path $PSScriptRoot 'dist/ScreenOff.Cli.exe')
)
$ErrorActionPreference='Stop'
$PSNativeCommandUseErrorActionPreference=$false
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$Client=(Resolve-Path -LiteralPath $Client).Path
$Executable=(Resolve-Path -LiteralPath $Executable).Path
$previousDir=$env:SCREENOFF_TEST_DIR
$fixture=Join-Path $env:TEMP ("ScreenOff-CLI-"+[guid]::NewGuid())
$file=Join-Path $fixture 'plans.json'
$p=$null
$jsonOptions=@{}
if((Get-Command ConvertFrom-Json).Parameters.ContainsKey('DateKind')){$jsonOptions.DateKind='String'}

function Check($condition,$message) {
    if(!$condition){throw $message}
    Write-Host "通过: $message"
}
function Invoke-AppCli([string[]]$arguments,[int]$exitCode=0,[string]$errorCode='') {
    if($p -and $p.HasExited){throw '测试进程已退出'}
    $raw=& $Client --simulate @arguments
    $code=$LASTEXITCODE
    $reply=$raw | ConvertFrom-Json @jsonOptions
    if(!$reply.simulation -or $code -ne $exitCode -or $reply.ok -ne ($exitCode -eq 0) -or
       ($errorCode -and $reply.error.code -ne $errorCode)){
        throw "命令 $arguments 返回 $code : $raw"
    }
    return $reply
}
function Launch {
    $script:p=Start-Process -FilePath $Executable -ArgumentList '--simulate' -WindowStyle Hidden -PassThru
    for($i=0;$i -lt 100;$i++){
        Start-Sleep -Milliseconds 80
        $p.Refresh()
        if($p.HasExited){throw '无法独占模拟实例，请先关闭其他模拟测试。'}
        if($p.MainWindowHandle -and $p.MainWindowTitle -eq '息屏助手 · 测试'){
            $script:root=[System.Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle)
            if($root.Current.ProcessId -eq $p.Id -and (Element '计划列表')){
                Check ((Invoke-AppCli status).data.processId -eq $p.Id) 'CLI 只连接本轮模拟窗口'
                return
            }
        }
    }
    throw "模拟窗口未就绪：PID=$($p.Id) HWND=$($p.MainWindowHandle) Title=$($p.MainWindowTitle)"
}
function CloseTest {
    if($p -and !$p.HasExited){
        $null=$p.CloseMainWindow()
        if(!$p.WaitForExit(3500)){$p.Kill();$p.WaitForExit();throw '测试窗口未正常退出'}
    }
    $script:p=$null
}
function Element($name) {
    $condition=[System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::NameProperty,$name)
    $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$condition)
}
function Click($name) {
    for($i=0;$i -lt 30;$i++){
        $target=Element $name
        if($target -and $target.Current.IsEnabled){
            $target.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
            Start-Sleep -Milliseconds 160
            return
        }
        Start-Sleep -Milliseconds 100
    }
    throw "未找到可用的控件：$name"
}
function Race($revision) {
    $workers=foreach($i in 1..6){
        $info=[Diagnostics.ProcessStartInfo]::new($Client)
        $info.UseShellExecute=$false
        $info.RedirectStandardOutput=$true
        $info.StandardOutputEncoding=[Text.Encoding]::UTF8
        $info.CreateNoWindow=$true
        $info.Arguments="--simulate plans add --type notify --at 10:00:0$i --repeat daily --apply --if-revision $revision"
        [Diagnostics.Process]::Start($info)
    }
    foreach($worker in $workers){
        if(!$worker.WaitForExit(10000)){throw '并发命令超时'}
        $worker.StandardOutput.ReadToEnd() | ConvertFrom-Json @jsonOptions
        $worker.Dispose()
    }
}
function Interrupt-Request([int]$delay) {
    $sid=[Security.Principal.WindowsIdentity]::GetCurrent().User.Value
    $name="ScreenOff.v1.$sid.$($p.SessionId).test"
    $pipe=[IO.Pipes.NamedPipeClientStream]::new('.',$name,[IO.Pipes.PipeDirection]::InOut)
    try {
        $pipe.Connect(1800)
        $bytes=[Text.Encoding]::UTF8.GetBytes("schedule`0off`0--apply")
        $header=[BitConverter]::GetBytes([int]($bytes.Length+1))
        $pipe.Write($header,0,4)
        $pipe.Write($bytes,0,$bytes.Length)
        if($delay){Start-Sleep -Milliseconds $delay}
    }finally{$pipe.Dispose()}
}

try {
    $env:SCREENOFF_TEST_DIR=$fixture
    $null=New-Item -ItemType Directory -Path $fixture
    [IO.File]::WriteAllText((Join-Path $fixture 'scheduled-off-reminder.txt'),'20')
    Write-Host "模拟数据: $fixture"
    Check ((Invoke-AppCli help).data.version -eq 1) '离线帮助'
    $null=Invoke-AppCli status 3 unavailable
    $null=Invoke-AppCli @('status','--apply') 2 invalid_argument
    $null=Invoke-AppCli @('wake','--apply') 2 invalid_argument
    $null=Invoke-AppCli @('off','--apply','--apply') 2 invalid_argument
    $null=Invoke-AppCli @('plans','list','--at','09:00','--at','18:00') 2 invalid_argument
    Check (!(Test-Path $file)) '未运行时不自动启动，未知或重复参数被拒绝'
    Launch
    $initial=Invoke-AppCli status
    Interrupt-Request 0
    Interrupt-Request 1800
    $recovered=Invoke-AppCli status
    Check ($recovered.data.scheduleEnabled -and $recovered.revision -eq $initial.revision) '中断或超时的半条写命令不生效，后续连接正常'
    $day=(Get-Date).Date.AddDays(2)
    $date=$day.ToString('yyyy-MM-dd')
    $daily=(Get-Date).AddHours(3).ToString('HH:mm')
    $rules=[ordered]@{
        off=@('--at',$daily,'--repeat','daily')
        notify=@('--at',$daily,'--repeat','weekly','--days','1,2,3,4,5')
        wake=@('--at','07:05:19','--repeat','once','--date',$date)
        window=@('--at','23:30','--end','01:30','--idle-seconds','120','--repeat','weekly','--days','7')
    }
    if($daily -eq '07:05'){$rules.wake[1]='07:08:19'}
    $ids=@{}
    foreach($kind in $rules.Keys){
        $add=@('plans','add','--type',$kind)+$rules[$kind]
        $before=Invoke-AppCli status
        $preview=Invoke-AppCli $add
        Check ($preview.preview -and !$preview.applied -and !$preview.data.after.id -and
            $preview.revision -eq $before.revision -and (Invoke-AppCli status).data.planCount -eq $ids.Count) "$kind 预览不写入"
        $created=Invoke-AppCli ($add+@('--apply','--if-revision',$preview.revision))
        $id=$ids[$kind]=$created.data.after.id
        $get=Invoke-AppCli @('plans','get','--id',$id)
        Check ($created.applied -and $get.data.type -eq $kind -and $get.data.enabled -and $get.data.id -eq $id) "$kind 新增并按 ID 回读"
        $null=Invoke-AppCli ($add+'--apply') 5 duplicate
        $null=Invoke-AppCli @('plans','pause','--id',$id,'--apply')
        Check (!(Invoke-AppCli @('plans','get','--id',$id)).data.enabled) "$kind 暂停"
        $null=Invoke-AppCli @('plans','resume','--id',$id,'--apply')
        $updated=$get.data.at.Substring(0,6)+'26'
        $change=Invoke-AppCli @('plans','update','--id',$id,'--at',$updated,'--apply')
        Check ($change.data.before.at -ne $updated -and $change.data.after.enabled -and
            $change.data.after.at -eq $updated -and $change.data.after.repeat -eq $get.data.repeat) "$kind 启用和局部修改"
    }
    $null=Invoke-AppCli @('schedule','off','--apply','--if-revision',$initial.revision) 5 stale_revision
    $null=Invoke-AppCli @('plans','delete','--id','missing','--apply') 4 not_found
    $null=Invoke-AppCli @('plans','update','--id',$ids.wake,'--apply') 2 invalid_argument
    $at=$daily+':26'
    Check ((Invoke-AppCli @('plans','list','--at',$at)).data.count -eq 2 -and
        (Invoke-AppCli @('plans','list','--at',$at,'--type','notify')).data.items[0].id -eq $ids.notify) '同一秒的动作按类型区分'
    $monday=$day.AddDays((8-[int]$day.DayOfWeek)%7).ToString('yyyy-MM-dd')
    Check ((Invoke-AppCli @('plans','list','--type','window','--on',$monday)).data.count -eq 1) '周日跨夜分时计划在周一也能查到'
    $hash=(Get-FileHash $file).Hash
    $null=Invoke-AppCli @('plans','add','--type','wake','--at',$at,'--repeat','once','--date',$date,'--apply') 5 action_conflict
    $null=Invoke-AppCli @('plans','update','--id',$ids.wake,'--at',$at,'--apply') 5 action_conflict
    $null=Invoke-AppCli @('plans','pause','--id',$ids.wake,'--apply')
    $null=Invoke-AppCli @('plans','update','--id',$ids.wake,'--at',$at,'--apply')
    $null=Invoke-AppCli @('plans','resume','--id',$ids.wake,'--apply') 5 action_conflict
    Check (!(Invoke-AppCli @('plans','get','--id',$ids.wake)).data.enabled) '修改暂停中的亮屏计划不会启用它，恢复时再次检查冲突'
    $restore=$rules.wake[1].Substring(0,6)+'26'
    $null=Invoke-AppCli @('plans','update','--id',$ids.wake,'--at',$restore,'--apply')
    $null=Invoke-AppCli @('plans','resume','--id',$ids.wake,'--apply')
    Check ((Get-FileHash $file).Hash -eq $hash) '仅改动指明字段，恢复原时间后存储内容一致'
    $null=Invoke-AppCli @('plans','add','--type','window','--at','00:20','--end','02:30','--idle-seconds','90','--repeat','weekly','--days','1','--apply') 5 window_conflict
    $null=Invoke-AppCli @('plans','add','--type','window','--at','01:30','--end','02:30','--idle-seconds','90','--repeat','weekly','--days','1')
    foreach($bad in @(
        'plans add --type off --at 24:00 --repeat daily',
        'plans add --type wake --at 23:59:60 --repeat daily',
        'plans add --type notify --at 13:30 --repeat weekly',
        'plans add --type notify --at 13:30 --repeat weekly --days 1,1',
        'plans add --type off --at 13:30 --repeat daily --days 1',
        'plans add --type off --at 13:30 --repeat once --date 2025-02-29',
        'plans add --type off --at 13:30 --repeat once --date 2000-01-01',
        'plans add --type window --at 11:00 --end 12:00 --idle-seconds 3600 --repeat daily',
        'plans add --type window --at 11:00 --end 11:00 --idle-seconds 60 --repeat daily',
        'plans add --type window --at 11:00 --end 10:00 --idle-seconds 1 --repeat once --date 9999-12-31',
        'countdown start --seconds 0','countdown start --seconds 5187600','idle on --seconds 90000',
        'idle on --seconds -1','idle on --seconds 3.5','idle on --seconds 2m'
    )){$null=Invoke-AppCli ($bad.Split(' ')+'--apply') 2 invalid_argument}
    Check ((Get-FileHash $file).Hash -eq $hash) '相反动作、时段重叠、非法时间或秒数均不写入，紧邻时段可用'

    Click '计划列表'
    Start-Sleep -Milliseconds 380
    Click "计划 $at 每天"
    Click '编辑'
    $null=Invoke-AppCli @('plans','delete','--id',$ids.off,'--apply') 5 busy
    Check ((Invoke-AppCli status).data.editingPlanId -eq $ids.off) '编辑期间禁止覆盖界面未保存的计划'
    Click '取消编辑'
    $guard=(Invoke-AppCli @('plans','delete','--id',$ids.off)).revision
    Click '暂停'
    $null=Invoke-AppCli @('plans','delete','--id',$ids.off,'--if-revision',$guard,'--apply') 5 stale_revision
    Check (!(Invoke-AppCli @('plans','get','--id',$ids.off)).data.enabled) '界面操作更新版本，旧预览不能覆盖新状态'
    $null=Invoke-AppCli @('plans','resume','--id',$ids.off,'--apply')
    Check ((Element '暂停').Current.IsEnabled) 'CLI 启用后抽屉按钮同步更新'

    $start=(Get-Date).AddMinutes(-15).ToString('HH:mm')
    $end=(Get-Date).AddMinutes(30).ToString('HH:mm')
    $null=Invoke-AppCli @('plans','update','--id',$ids.window,'--repeat','daily','--at',$start,'--end',$end,'--apply')
    Check ((Invoke-AppCli status).data.activeWindow.id -eq $ids.window) '当前分时计划生效'
    $null=Invoke-AppCli @('idle','on','--seconds','3675')
    Check (!(Invoke-AppCli status).data.manualIdle.enabled) '手动模式预览不切换'
    $null=Invoke-AppCli @('idle','on','--seconds','3675','--apply')
    $state=(Invoke-AppCli status).data
    Check ($state.manualIdle.enabled -and $state.manualIdle.seconds -eq 3675 -and !$state.activeWindow -and
        (Element '01:01:15') -and !(Invoke-AppCli @('plans','get','--id',$ids.window)).data.effective) '手动模式优先且界面时分秒同步'
    $null=Invoke-AppCli @('idle','off','--apply')
    Check ((Invoke-AppCli status).data.activeWindow.id -eq $ids.window) '关闭手动模式后分时计划恢复'
    $null=Invoke-AppCli @('schedule','off','--apply')
    Check (!(Invoke-AppCli status).data.activeWindow -and !(Invoke-AppCli status).data.nextWakeAt -and
        (Element '定时计划总开关').GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState -eq 'Off') '总开关暂停计划并同步界面'
    $null=Invoke-AppCli @('countdown','start','--seconds','900','--apply')
    $null=Invoke-AppCli @('countdown','start','--seconds','10','--apply') 5 countdown_running
    Check ((Invoke-AppCli status).data.countdown.remainingSeconds -gt 890 -and (Element '取消倒计时')) '总开关不影响倒计时，不覆盖正在运行的倒计时'
    $null=Invoke-AppCli @('countdown','cancel','--apply')
    Check (!(Invoke-AppCli status).data.countdown.running) '取消倒计时'
    $null=Invoke-AppCli @('countdown','start','--seconds','90','--apply')
    Check ((Invoke-AppCli off).data.cancelsCountdown -and (Invoke-AppCli status).data.countdown.running) '立即息屏预览说明副作用，不触发'
    $null=Invoke-AppCli @('off','--apply')
    Check (!(Invoke-AppCli status).data.countdown.running -and
        (Select-String -Quiet -LiteralPath (Join-Path $fixture 'runtime.log') -Pattern '立即息屏：测试：已触发息屏')) '模拟立即息屏复用界面行为'
    CloseTest
    Launch
    $state=(Invoke-AppCli status).data
    Check (!$state.scheduleEnabled -and $state.planCount -eq 4 -and !$state.manualIdle.enabled -and
        $state.manualIdle.seconds -eq 3675) '重启后计划、总开关、手动设置均保留'
    $null=Invoke-AppCli @('schedule','on','--apply')
    foreach($kind in $ids.Keys){
        $null=Invoke-AppCli @('plans','delete','--id',$ids[$kind],'--apply')
        Check ((Invoke-AppCli @('plans','list','--type',$kind)).data.count -eq 0) "$kind 按 ID 删除"
    }
    $race=Race (Invoke-AppCli status).revision
    Check (@($race | Where-Object applied).Count -eq 1 -and
        @($race | Where-Object {$_.error.code -eq 'stale_revision'}).Count -eq 5 -and
        (Invoke-AppCli status).data.planCount -eq 1) '并发写同一版本只有一条能生效'

    $null=Invoke-AppCli @('skip','--apply') 4 no_reminder
    $due=(Get-Date).AddSeconds(9)
    $when=$due.ToString('HH:mm:ss')
    $stamp=$due.ToString('yyyy-MM-ddTHH:mm:ss')
    $repeat=Invoke-AppCli @('plans','add','--type','off','--at',$when,'--repeat','daily','--apply')
    $once=Invoke-AppCli @('plans','add','--type','off','--at',$when,'--repeat','once','--date',$due.ToString('yyyy-MM-dd'),'--apply')
    $notice=Invoke-AppCli @('plans','add','--type','notify','--at',$when,'--repeat','daily','--apply')
    $null=Invoke-AppCli @('skip','--due',$due.AddSeconds(-1).ToString('yyyy-MM-ddTHH:mm:ss'),'--apply') 5 stale_reminder
    Check ((Invoke-AppCli @('skip','--due',$stamp)).data.ids.Count -eq 2 -and (Invoke-AppCli status).data.skipDue) '预览仅匹配同一秒的息屏提醒'
    $skipped=Invoke-AppCli @('skip','--due',$stamp,'--apply')
    $next=(Invoke-AppCli @('plans','get','--id',$repeat.data.after.id)).data
    Check ($skipped.data.saved -and !(Invoke-AppCli status).data.skipDue -and $next.enabled -and
        ([datetime]$next.nextAt).Date -eq $due.Date.AddDays(1) -and
        !(Invoke-AppCli @('plans','get','--id',$once.data.after.id)).data.enabled) '仅跳过本次，次日仍保留'
    while((Get-Date) -lt $due.AddSeconds(1)){Start-Sleep -Milliseconds 200}
    $rows=Get-Content -LiteralPath $file -Raw | ConvertFrom-Json
    Check (@($rows | Where-Object {$_.Id -eq $notice.data.after.id -and $_.LastDay}).Count -eq 1 -and
        @($rows | Where-Object {$_.SkippedDay -and !$_.LastDay}).Count -eq 2) '实际到点后仅提醒照常执行，已跳过的两条未执行'
    $due=(Get-Date).AddSeconds(15)
    $null=Invoke-AppCli @('plans','add','--type','off','--at',$due.ToString('HH:mm:ss'),'--repeat','daily','--apply')
    $before=Invoke-AppCli status
    $hash=(Get-FileHash $file).Hash
    foreach($blocked in 'plans.json.tmp','manual-idle-seconds.txt.tmp','plans-paused.flag'){
        $null=New-Item -ItemType Directory -Path (Join-Path $fixture $blocked)
    }
    $null=Invoke-AppCli @('plans','delete','--id',$repeat.data.after.id,'--apply') 6 save_failed
    $null=Invoke-AppCli @('idle','on','--seconds','64','--apply') 6 save_failed
    $null=Invoke-AppCli @('schedule','off','--apply') 6 save_failed
    $after=Invoke-AppCli status
    Check ($before.revision -eq $after.revision -and $after.data.scheduleEnabled -and
        !$after.data.manualIdle.enabled -and $after.data.manualIdle.seconds -eq $before.data.manualIdle.seconds -and
        (Get-FileHash $file).Hash -eq $hash) '写入失败不改变计划、总开关、手动时长或版本号'
    $skip=Invoke-AppCli @('skip','--apply')
    Check ($skip.applied -and $skip.data.saved -eq $false -and $skip.data.warning -and
        !(Invoke-AppCli status).data.skipDue) '跳过无法保存时仍在内存生效，并明确返回警告'
    CloseTest
    [IO.File]::WriteAllText($file,'{broken')
    Launch
    $null=Invoke-AppCli @('plans','list') 6 plans_unavailable
    $null=Invoke-AppCli @('plans','add','--type','off','--repeat','daily','--at','12:00','--apply') 6 plans_unavailable
    Check (!(Invoke-AppCli status).data.plansAvailable -and [IO.File]::ReadAllText($file) -eq '{broken') '损坏的计划文件不可覆盖，也不误报空列表'
} finally {
    try { CloseTest } finally { $env:SCREENOFF_TEST_DIR=$previousDir }
}
