param([string]$Executable=(Join-Path $PSScriptRoot 'dist/息屏助手.exe'))
$ErrorActionPreference='Stop'
$exe=(Resolve-Path -LiteralPath $Executable).Path
$temp=Join-Path $env:TEMP ("ScreenOff-Recovery-"+[guid]::NewGuid())
$previous=$env:SCREENOFF_TEST_DIR
$env:SCREENOFF_TEST_DIR=$temp
$log=Join-Path $temp 'runtime.log'
Add-Type @'
using System;
using System.Runtime.InteropServices;
using System.Text;
public static class SessionTest {
    delegate bool Visitor(IntPtr hwnd, IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumWindows(Visitor fn, IntPtr data);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out int pid);
    [DllImport("user32.dll")] static extern int GetClassName(IntPtr hwnd, StringBuilder name, int count);
    [DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr hwnd, uint msg, IntPtr wp, IntPtr lp, uint flags, uint timeout, out IntPtr result);
    public static void Notify(int testPid, int flags) {
        // Only target WPF HWNDs of the isolated test instance. Never broadcast.
        EnumWindows(delegate(IntPtr h, IntPtr unused){
            int id; GetWindowThreadProcessId(h,out id);
            if(id!=testPid)return true;
            var name=new StringBuilder(256);
            GetClassName(h,name,name.Capacity);
            if(!name.ToString().StartsWith("HwndWrapper"))return true;
            IntPtr result;
            SendMessageTimeout(h,0x11,IntPtr.Zero,new IntPtr(flags),2,2000,out result);
            return true;
        },IntPtr.Zero);
    }
}
'@
function Wait-Log([string]$pattern,[int]$count=1){
    for($i=0;$i -lt 100;$i++){
        if((Test-Path $log) -and @(Select-String -Path $log -Pattern $pattern).Count -ge $count){return}
        Start-Sleep -Milliseconds 120
    }
    throw "日志未出现：$pattern"
}
function TestInstance([int]$number){
    $entry=Get-CimInstance Win32_Process -Filter "ProcessId=$number"
    if(!$entry -or $entry.ExecutablePath -ne $exe -or $entry.CommandLine -notmatch '--simulate --test-monitor'){throw '不是本次测试实例'}
    Get-Process -Id $number
}
try {
    $p=Start-Process -FilePath $exe -ArgumentList '--simulate --test-monitor' -PassThru
    Wait-Log "监测进程 $($p.Id)"
    $p=TestInstance $p.Id
    if(!$p.WaitForInputIdle(5000)){throw '模拟主窗口未就绪'}
    $p.Kill()
    $p.WaitForExit()
    Wait-Log '异常后恢复启动'
    Wait-Log '监测进程' 2
    $line=(Select-String -Path $log -Pattern '异常后恢复启动').Line
    $number=[int]([regex]::Match($line,'\[(\d+)\]').Groups[1].Value)
    if($number -eq $p.Id){throw '进程未更换'}
    $p=TestInstance $number
    if(!$p.WaitForInputIdle(5000)){throw '重启未就绪'}
    $restore=Start-Process -FilePath $exe -ArgumentList '--simulate' -PassThru
    if(!$restore.WaitForExit(4000)){throw '单实例失败'}
    Start-Sleep -Milliseconds 500
    $p.Refresh()
    if(!$p.CloseMainWindow() -or !$p.WaitForExit(5000)){throw '无法正常退出'}
    Wait-Log '主窗口正常关闭'
    Start-Sleep -Milliseconds 3600
    if(@(Select-String -Path $log -Pattern '异常后恢复启动').Count -ne 1){throw '主动退出后被重启'}
    '异常恢复、恢复后继续监测、主动退出均通过'
    $p=Start-Process -FilePath $exe -ArgumentList '--simulate --test-monitor' -PassThru
    foreach($step in 1..4){
        Wait-Log '监测进程' ($step+2)
        $idLine=(Select-String -Path $log -Pattern '监测进程 (\d+)' | Select-Object -Last 1)
        $p=TestInstance ([int]$idLine.Matches[0].Groups[1].Value)
        if(!$p.WaitForInputIdle(5000)){throw '循环恢复未就绪'}
        $p.Kill()
        $p.WaitForExit()
    }
    Wait-Log '连续异常，停止自动恢复'
    if(@(Select-String -Path $log -Pattern '异常后恢复启动').Count -ne 4){throw '恢复次数不符'}
    '连续异常最多恢复三次，验证通过'
    foreach($case in 'update','logoff'){
        $p=Start-Process -FilePath $exe -ArgumentList '--simulate --test-monitor' -PassThru
        Wait-Log "监测进程 $($p.Id)"
        $p=TestInstance $p.Id
        if(!$p.WaitForInputIdle(5000)){throw '模拟窗口启动失败'}
        for($i=0;$i -lt 50;$i++){
            $p.Refresh()
            if($p.MainWindowTitle -eq '息屏助手 · 测试'){break}
            Start-Sleep -Milliseconds 100
        }
        if($p.MainWindowTitle -ne '息屏助手 · 测试'){throw '模拟窗口尚未创建'}
        [SessionTest]::Notify($p.Id,$(if($case -eq 'logoff'){[int]::MinValue}else{1}))
        if(!$p.WaitForExit(4000)){[void]$p.CloseMainWindow();throw '系统通知没有触发 WPF 退出'}
        if($case -eq 'logoff'){
            Wait-Log '系统注销，不恢复'
            Start-Sleep -Seconds 7
            if(@(Select-String -Path $log -Pattern '恢复启动').Count -ne 5){throw '注销后意外恢复'}
            '模拟注销后不会重启'
        }else{
            Wait-Log '系统维护后恢复启动'
            $record=Select-String -Path $log -Pattern '\[(\d+)\] 系统维护后恢复启动' | Select-Object -Last 1
            $p=TestInstance ([int]$record.Matches[0].Groups[1].Value)
            Wait-Log "监测进程 $($p.Id)"
            if(!$p.WaitForInputIdle(5000)){throw '更新恢复后启动失败'}
            for($i=0;$i -lt 40;$i++){
                $p.Refresh()
                if($p.MainWindowTitle -eq '息屏助手 · 测试'){break}
                Start-Sleep -Milliseconds 100
            }
            if(!$p.CloseMainWindow() -or !$p.WaitForExit(5000)){throw '更新恢复后退出失败'}
            '模拟更新通知后自动恢复并继续监测'
        }
    }
    function CheckTask {
        Start-Process -FilePath $exe -ArgumentList '--check --simulate --test-monitor' -PassThru
    }
    $probe=CheckTask
    if(!$probe.WaitForExit(3000)){throw '注销后检查意外恢复'}
    $p=Start-Process -FilePath $exe -ArgumentList '--simulate --test-monitor' -PassThru
    Wait-Log "监测进程 $($p.Id)"
    if(!$p.WaitForInputIdle(5000)){throw '双进程测试启动失败'}
    $probe=CheckTask
    if(!$probe.WaitForExit(3000)){throw '重复检查产生额外实例'}
    $watch=Get-CimInstance Win32_Process -Filter "ParentProcessId=$($p.Id)" | Where-Object {
        $_.ExecutablePath -eq $exe -and $_.CommandLine -like "*--watch $($p.Id) * --simulate"
    }
    if(@($watch).Count -ne 1){throw '未找到测试守护进程'}
    Stop-Process -Id $watch.ProcessId
    $p.Kill()
    $p.WaitForExit()
    $p=CheckTask
    Wait-Log '计划任务检查：主程序已恢复'
    Wait-Log "监测进程 $($p.Id)"
    if(!$p.WaitForInputIdle(5000)){throw '双进程恢复未就绪'}
    $restore=Start-Process -FilePath $exe -ArgumentList '--simulate' -PassThru
    if(!$restore.WaitForExit(4000)){throw '恢复后单实例失败'}
    Start-Sleep -Milliseconds 500
    $p.Refresh()
    if(!$p.CloseMainWindow() -or !$p.WaitForExit(5000)){throw '双进程恢复后无法退出'}
    $probe=CheckTask
    if(!$probe.WaitForExit(3000)){throw '主动退出后检查意外恢复'}
    '双进程消失后恢复、单实例、主动退出及注销后检查通过'
    $p=Start-Process -FilePath $exe -ArgumentList '--simulate --test-monitor --test-stall' -PassThru
    Wait-Log '线程快照已保存'
    Wait-Log '界面已恢复响应'
    $dumps=@(Get-ChildItem (Join-Path $temp 'Diagnostics') -Filter 'hang-*.dmp')
    if($dumps.Count -ne 1){throw '卡顿快照数量错误'}
    $ui=(Select-String -Path $log -Pattern "进程 $($p.Id)，UI 线程 (\d+)，最后阶段 Test").Matches[0].Groups[1].Value
    $reader=[IO.BinaryReader]::new([IO.File]::OpenRead($dumps[0].FullName))
    try {
        if($reader.ReadUInt32() -ne 0x504d444d){throw '不是有效的 MDMP'}
        $reader.BaseStream.Position=8
        $streams=$reader.ReadUInt32()
        $directory=$reader.ReadUInt32()
        $found=$false
        for($i=0;$i -lt $streams;$i++){
            $reader.BaseStream.Position=$directory+12*$i
            if($reader.ReadUInt32() -ne 3){continue}
            $null=$reader.ReadUInt32()
            $offset=$reader.ReadUInt32()
            $reader.BaseStream.Position=$offset
            $threads=$reader.ReadUInt32()
            for($j=0;$j -lt $threads;$j++){
                $reader.BaseStream.Position=$offset+4+48*$j
                if($reader.ReadUInt32() -ne [int]$ui){continue}
                $reader.BaseStream.Position+=28
                $size=$reader.ReadUInt32()
                $found=$size -gt 0 -and ($reader.ReadUInt32()+$size) -le $reader.BaseStream.Length
            }
        }
        if(!$found){throw '快照缺少界面线程堆栈'}
    } finally { $reader.Dispose() }
    $p.Refresh()
    if(!$p.CloseMainWindow() -or !$p.WaitForExit(5000)){throw '卡顿恢复后退出失败'}
    '模拟无响应、单次抓取、UI 线程堆栈、恢复响应验证通过'
} finally {
    if(Test-Path $log){Get-Content -LiteralPath $log -Encoding utf8}
    $env:SCREENOFF_TEST_DIR=$previous
}
