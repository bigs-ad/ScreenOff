param([string]$Executable=(Join-Path $PSScriptRoot '息屏助手.exe'))
$ErrorActionPreference='Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,System.Drawing
Add-Type @'
using System;using System.Runtime.InteropServices;
public class RoundWindow {
 [DllImport("user32")] public static extern IntPtr SendMessage(IntPtr h,int msg,IntPtr w,IntPtr l);
 [DllImport("user32")] public static extern bool SetCursorPos(int x,int y);
 [DllImport("user32")] public static extern void mouse_event(uint flags,uint dx,uint dy,uint data,UIntPtr extra);
 [DllImport("user32")] public static extern bool GetCursorPos(out System.Drawing.Point pt);
 [DllImport("user32")] public static extern bool IsIconic(IntPtr h);
 delegate bool WindowVisitor(IntPtr h,IntPtr arg);
 [DllImport("user32")] static extern bool EnumWindows(WindowVisitor visit,IntPtr arg);
 [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr h,out int pid);
 [StructLayout(LayoutKind.Sequential)] struct IconIdentifier {public uint size;public IntPtr window;public uint id;public Guid guid;}
 [DllImport("shell32")] static extern int Shell_NotifyIconGetRect(ref IconIdentifier icon,out System.Drawing.Rectangle rect);
 public static bool HasTrayIcon(int process){
   bool found=false;
   EnumWindows(delegate(IntPtr h,IntPtr arg){
     int pid;GetWindowThreadProcessId(h,out pid);if(pid!=process)return true;
     var icon=new IconIdentifier{size=(uint)Marshal.SizeOf(typeof(IconIdentifier)),window=h};
     // The isolated test process creates a single WinForms NotifyIcon.
     for(icon.id=0;icon.id<=1;icon.id++){System.Drawing.Rectangle rect;if(Shell_NotifyIconGetRect(ref icon,out rect)>=0){found=true;return false;}}
     return true;
   },IntPtr.Zero);
   return found;
 }
 [DllImport("user32")] public static extern bool PrintWindow(IntPtr h,IntPtr dc,int flags);
 [DllImport("user32")] public static extern bool ShowWindow(IntPtr h,int cmd);
 [DllImport("user32")] public static extern bool SetWindowPos(IntPtr h,IntPtr a,int x,int y,int w,int ht,uint flags);
}
'@
$env:SCREENOFF_TEST_DIR=Join-Path $env:TEMP ("ScreenOff-"+[guid]::NewGuid())
$file=Join-Path $env:SCREENOFF_TEST_DIR 'plans.json'
function Launch {
 $script:p=Start-Process $Executable '--simulate' -PassThru
 for($i=0;$i -lt 60;$i++){Start-Sleep -Milliseconds 150;$p.Refresh();if($p.MainWindowHandle -ne 0 -and $p.MainWindowTitle -eq '息屏助手 · 测试'){break};if($p.HasExited){throw "启动失败 $($p.ExitCode)"}}
 $script:r=[System.Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle)
}
function DrawerHost {
 $ae=[System.Windows.Automation.AutomationElement]
 $condition=[System.Windows.Automation.AndCondition]::new([System.Windows.Automation.PropertyCondition]::new($ae::NameProperty,'计划抽屉'),[System.Windows.Automation.PropertyCondition]::new($ae::ProcessIdProperty,$p.Id))
 $owned=$r.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$condition)
 if($owned){return $owned}
 $ae::RootElement.FindFirst([System.Windows.Automation.TreeScope]::Children,$condition)
}
function El($name){
 $c=[System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::NameProperty,$name)
 if($name -eq '计划列表'){$c=[System.Windows.Automation.AndCondition]::new($c,[System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ControlTypeProperty,[System.Windows.Automation.ControlType]::Button))}
 $e=$r.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$c)
 if($e){return $e};$hostElement=DrawerHost
 if($hostElement){return $hostElement.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$c)}
}
function Act($name,$pattern,$method){$e=El $name;if(!$e -or !$e.Current.IsEnabled){throw "不可用: $name"};$e.GetCurrentPattern($pattern).$method();Start-Sleep -Milliseconds 90}
function Click($s){Act $s ([System.Windows.Automation.InvokePattern]::Pattern) 'Invoke'}
function WaitFold {for($i=0;$i -lt 30;$i++){if(!(El '收起计划列表')){return};Start-Sleep -Milliseconds 20};throw '抽屉未完成收起'}
function ClickAt($label,$window){
 $target=$p.MainWindowHandle;$frame=$r.Current.BoundingRectangle
 if($window){$target=[IntPtr]$window.Current.NativeWindowHandle;$frame=$window.Current.BoundingRectangle}
 $b=(El $label).Current.BoundingRectangle
 $x=[int]($b.X+$b.Width/2-$frame.X);$y=[int]($b.Y+$b.Height/2-$frame.Y)
 $xy=[IntPtr]($x+65536*$y)
 $old=[Drawing.Point]::Empty;[RoundWindow]::GetCursorPos([ref]$old)|Out-Null
 try{
   [RoundWindow]::SetCursorPos([int]($frame.X+$x),[int]($frame.Y+$y))|Out-Null
   Start-Sleep -Milliseconds 100
   foreach($msg in 512,513,514){[RoundWindow]::SendMessage($target,$msg,[int]($msg -eq 513),$xy)|Out-Null}
 }finally{[RoundWindow]::SetCursorPos($old.X,$old.Y)|Out-Null}
 Start-Sleep -Milliseconds 120
}
function SelectOption($s){Act $s ([System.Windows.Automation.SelectionItemPattern]::Pattern) 'Select'}
function OpenRule($name){
 (El $name).SetFocus()
 [RoundWindow]::SendMessage($p.MainWindowHandle,256,32,1)|Out-Null
 [RoundWindow]::SendMessage($p.MainWindowHandle,257,32,1)|Out-Null
 Start-Sleep -Milliseconds 150
}
function Check($b,$s){if(!$b){throw $s};"通过: $s"}
function CloseTest {if($p -and !$p.HasExited){$p.CloseMainWindow()|Out-Null;if(!$p.WaitForExit(3000)){$p.Kill()}}}
function ReadRows {for($i=0;$i -lt 5;$i++){try{return ([IO.File]::ReadAllText($file) | ConvertFrom-Json)}catch [IO.IOException]{if($i -eq 4){throw};Start-Sleep -Milliseconds 100}}}
function Snap($name){[IO.Directory]::CreateDirectory($env:SCREENOFF_TEST_DIR)|Out-Null;$b=$r.Current.BoundingRectangle;$bmp=[Drawing.Bitmap]::new([int]$b.Width,[int]$b.Height);$g=[Drawing.Graphics]::FromImage($bmp);$dc=$g.GetHdc();try{[RoundWindow]::PrintWindow($p.MainWindowHandle,$dc,2)|Out-Null}finally{$g.ReleaseHdc($dc)};$bmp.Save((Join-Path $env:SCREENOFF_TEST_DIR $name));$g.Dispose();$bmp.Dispose()}
try{
 Launch
 Check ([bool](El '开始 5 分钟倒计时')) '默认时长'
 $frame=$r.Current.BoundingRectangle
 $grip=(El '等比缩放').Current.BoundingRectangle
 $x=[int]($grip.Left-$frame.Left+3);$y=[int]($grip.Top-$frame.Top+3)
 $down=[IntPtr]($x+65536*$y);$move=[IntPtr](($x-55)+65536*($y-52))
 [RoundWindow]::SendMessage($p.MainWindowHandle,513,1,$down)|Out-Null
 [RoundWindow]::SendMessage($p.MainWindowHandle,512,1,$move)|Out-Null
 [RoundWindow]::SendMessage($p.MainWindowHandle,514,0,$move)|Out-Null
 Start-Sleep -Milliseconds 200
 $resized=$r.Current.BoundingRectangle
 Check ($resized.Width -lt $frame.Width-20 -and [Math]::Abs($resized.Height-$resized.Width*$frame.Height/$frame.Width) -lt 2) '透明缩放热区边缘仍可等比拖动'
 $addRect=(El '添加计划').Current.BoundingRectangle
 OpenRule '每周'
 $weekFrame=$r.Current.BoundingRectangle
 Snap '重复规则.png'
 Write-Verbose "弹层截图 $env:SCREENOFF_TEST_DIR；窗口 $resized / $weekFrame" -Verbose
 Check ((El '周一') -and $weekFrame.Equals($resized)) '星期多选框出现时窗口不变'
 foreach($day in '周一','周二','周三','周四','周五','周六','周日'){
   $toggleDay=(El $day).GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
   if($toggleDay.Current.ToggleState -ne 'On'){$toggleDay.Toggle()}
 }
 Click '完成'
 Snap '七天完整标签.png'
 OpenRule '每周'
 Check ([bool](El '选择星期')) '再次点击每周可修改'
 ClickAt '立即息屏'
 OpenRule '仅一次'
 Check ((El '选择执行日期') -and $r.Current.BoundingRectangle.Equals($weekFrame)) '日期弹框不改变窗口大小'
 Click '取消'
 Snap '完整日期标签.png'
 OpenRule '仅一次'
 Click '上个月'
 Click ((Get-Date).AddMinutes(5).AddMonths(-1).ToString('yyyy-MM-01'))
 Click '添加计划'
 $hint=(El '请选择未来的日期和时间。').Current.BoundingRectangle
 $once=(El '仅一次').Current.BoundingRectangle
 Check ([Math]::Abs($hint.Left-$once.Left) -le 1 -and $hint.Top-$once.Bottom -ge 15 -and $hint.Bottom -lt $resized.Bottom) '过期日期提示留出间距并与仅一次按钮左对齐'
 Snap '底部提示间距.png'
 OpenRule '每天'
 Check ($r.Current.BoundingRectangle.Equals($resized) -and (El '添加计划').Current.BoundingRectangle.Equals($addRect)) '每天去除预留行，缩放后的窗口和操作区准确归位'
 $idleControl=(El '启用无操作息屏').GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
 $idleSlider=(El '无操作分钟').GetCurrentPattern([System.Windows.Automation.RangeValuePattern]::Pattern)
 Check ($idleControl.Current.ToggleState -eq 'Off' -and $idleSlider.Current.Value -eq 10) '无操作息屏默认关闭、10分钟'
 CloseTest
 [IO.Directory]::CreateDirectory($env:SCREENOFF_TEST_DIR)|Out-Null
 [IO.File]::WriteAllText((Join-Path $env:SCREENOFF_TEST_DIR 'idle-minutes.txt'),'4')
 Launch
 $idleControl=(El '启用无操作息屏').GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
 $idleSlider=(El '无操作分钟').GetCurrentPattern([System.Windows.Automation.RangeValuePattern]::Pattern)
 Check ($idleControl.Current.ToggleState -eq 'On' -and (El '00:04:00')) '旧设置保留为已开启的四分钟'
 $idleSlider.SetValue(0)
 Check (!(El '启用无操作息屏').Current.IsEnabled -and $idleControl.Current.ToggleState -eq 'Off') '零时长不能启用'
 (El '无操作小时').GetCurrentPattern([System.Windows.Automation.RangeValuePattern]::Pattern).SetValue(1)
 (El '无操作秒').GetCurrentPattern([System.Windows.Automation.RangeValuePattern]::Pattern).SetValue(15)
 $idleSlider.SetValue(1)
 $idleControl.Toggle()
 Start-Sleep -Milliseconds 600
 Check ((El '01:01:15') -and (Get-Content (Join-Path $env:SCREENOFF_TEST_DIR 'idle-seconds.txt')) -eq '3675') '时分秒显示与保存一致'
 $button=(El '启用无操作息屏').Current.BoundingRectangle
 $startRect=(El '开始 5 分钟倒计时').Current.BoundingRectangle
 Check ($button.Top -eq $startRect.Top -and $button.Height -eq $startRect.Height -and $button.Width -gt 100) '底部启用按钮放大并与倒计时按钮对齐'
 Snap '连续圆角深色预览.png'
 Click '设置'
 $tog=[System.Windows.Automation.TogglePattern]::Pattern
 Check ((El '开机启动开关').GetCurrentPattern($tog).Current.ToggleState -eq 'Off' -and (El '启动后最小化开关').GetCurrentPattern($tog).Current.ToggleState -eq 'Off') '启动选项默认关闭'
 Check ((El '最小化到托盘开关').GetCurrentPattern($tog).Current.ToggleState -eq 'Off') '默认保留任务栏最小化'
 Act '最小化到托盘开关' $tog 'Toggle'
 Check ([RoundWindow]::HasTrayIcon($p.Id)) '启用后窗口打开时通知区已有图标'
 ClickAt '启动设置'
 Check ([bool](El '完成')) '点弹框内非按钮区域不关闭'
 ClickAt '立即息屏'
 Check (!(El '完成') -and !(El '测试：已触发息屏')) '设置外侧关闭且未穿透到立即息屏'
 Click '关闭窗口'
 $p.Refresh()
 Check (!$p.HasExited -and $p.MainWindowHandle -eq 0) '开启托盘模式时点关闭仅隐藏主窗口'
 $other=Start-Process $Executable '--simulate' -PassThru
 Check ($other.WaitForExit(3000)) '第二次打开不启动重复实例'
 Start-Sleep -Milliseconds 300
 $p.Refresh()
 Check ($p.MainWindowHandle -ne 0) '从隐藏状态重新显示窗口'
 Check ([RoundWindow]::HasTrayIcon($p.Id)) '恢复主窗口后通知区仍有图标'
 $r=[System.Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle)
 Click '设置'
 Act '最小化到托盘开关' $tog 'Toggle'
 Check (![RoundWindow]::HasTrayIcon($p.Id)) '关闭设置后移除通知区图标'
 Act '开机启动开关' $tog 'Toggle'
 Act '启动后最小化开关' $tog 'Toggle'
 Act '开机启动开关' $tog 'Toggle'
 Click '完成'
 Click '关闭窗口'
 Check ($p.WaitForExit(3000)) '仅开启启动后最小化时关闭按钮正常退出'
 Launch
 Check ([RoundWindow]::IsIconic($p.MainWindowHandle)) '关闭开机启动仍能手动启动后最小化'
 [RoundWindow]::ShowWindow($p.MainWindowHandle,9)|Out-Null
 Click '设置'
 Act '启动后最小化开关' $tog 'Toggle'
 Click '完成'
 SelectOption '2 小时'
 Check ([bool](El '开始 2 小时倒计时')) '快捷时长与滑块联动'
 (El '倒计时小时数').GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('30')
 (El '倒计时分钟').GetCurrentPattern([System.Windows.Automation.RangeValuePattern]::Pattern).SetValue(15)
 Click '开始 30 小时 15 分钟倒计时'
 Act '深色模式' ([System.Windows.Automation.TogglePattern]::Pattern) 'Toggle'
 Click '取消倒计时'
 Click '添加计划'
 Check ((ReadRows).Mode -eq 1) '每日计划保存'
 Check ((El '收起计划列表') -and (El '编辑').Current.IsEnabled) '新增后自动展开并选中计划'
 Click '编辑'
 Start-Sleep -Milliseconds 260
 Check ((El '收起计划列表') -and (El '计划小时').Current.HasKeyboardFocus) '编辑保持抽屉展开并聚焦小时滑块'
 Click '取消编辑'
 Check ((El '收起计划列表') -and (El '编辑').Current.IsEnabled) '取消编辑保持抽屉展开'
 Click '编辑'
 Click '收起计划列表'
 WaitFold
 Click '保存修改'
 Check (!(El '收起计划列表') -and (ReadRows).Mode -eq 1) '手动收起后保存不重开抽屉'
 Click '计划列表'
 Click '编辑'
 OpenRule '仅一次'
 $month=(Get-Date -Day 1).Date
 $seen=@{}
 $anchors=@('选择执行日期','上个月','下个月','取消')
 $baseline=@($anchors | ForEach-Object {(El $_).Current.BoundingRectangle})
 for($i=0;$i -lt 150;$i++){
    $weeks=[Math]::Ceiling(((([int]$month.DayOfWeek+6)%7)+[DateTime]::DaysInMonth($month.Year,$month.Month))/7)
    $seen[$weeks]=$true
    for($j=0;$j -lt $anchors.Length;$j++){if(!(El $anchors[$j]).Current.BoundingRectangle.Equals($baseline[$j])){throw "日历布局变动: $month"}}
    if($seen.Count -eq 3){break}
    Click '下个月'
    $month=$month.AddMonths(1)
 }
 Check ($seen.Count -eq 3) '4、5、6 周月份的标题、翻月和取消按钮位置尺寸一致'
 ClickAt '立即息屏'
 Check (!(El '选择执行日期') -and !(El '测试：已触发息屏')) '日期弹框外侧关闭'
 OpenRule '仅一次'
 Click '下个月'
 $d=(Get-Date -Day 1).AddMonths(1).ToString('yyyy-MM-dd')
 Click $d
 Click '保存修改'
 Check ((ReadRows).Mode -eq 0 -and ([datetime]::new((ReadRows).DateTicks)).ToString('yyyy-MM-dd') -eq $d) '自绘日历选日并保存'
 Click '编辑'
 OpenRule '每周'
 Click '完成'
 Click '保存修改'
 Click '暂停'
 Check (!(ReadRows).On -and (ReadRows).Mode -eq 2) '每周计划和暂停'
 Click '删除'
 ClickAt '立即息屏'
 Check (!(El '确认删除') -and (ReadRows).Mode -eq 2 -and !(El '测试：已触发息屏')) '删除弹框外侧关闭，不删计划或误息屏'
 Click '删除'
 Click '确认删除'
 Check (@(ReadRows|Where-Object {$_}).Count -eq 0) '确认删除与取消'
 $drawerWindow=DrawerHost
 if(!$drawerWindow){$drawerWindow=$r}
 ClickAt '计划滚动列表' $drawerWindow
 Start-Sleep -Milliseconds 250
 Check ([bool](El '收起计划列表')) '点击空列表区域不收起抽屉'
 Click '收起计划列表'
 WaitFold
 SelectOption '每天'
 $now=Get-Date
 $labels=@()
 foreach($offset in 7,2,11){
   $when=$now.AddHours($offset)
   (El '计划小时').GetCurrentPattern([System.Windows.Automation.RangeValuePattern]::Pattern).SetValue($when.Hour)
   Click '添加计划'
   $labels+=('计划 {0:00}:' -f $when.Hour)
 }
 function PlanOrder {
   $all=(El '计划滚动列表').FindAll([System.Windows.Automation.TreeScope]::Descendants,[System.Windows.Automation.Condition]::TrueCondition)
   return @(foreach($e in $all){if($e.Current.Name -match '^计划 [0-9]{2}:'){ $e.Current.Name.Substring(0,6) }})
 }
 Check (((PlanOrder) -join ',') -eq (($labels[1],$labels[0],$labels[2]) -join ',')) '默认按下次执行时间升序'
 Click '按下次执行排序'
 Check (((PlanOrder) -join ',') -eq (($labels[2],$labels[0],$labels[1]) -join ',')) '下次执行降序'
 Click '按时间排序'
 Check (((PlanOrder) -join ',') -eq (($labels|Sort-Object) -join ',')) '时刻升序'
 Click '按时间排序'
 Check (((PlanOrder) -join ',') -eq (($labels|Sort-Object -Descending) -join ',')) '时刻降序'
 Click '按下次执行排序'
 $list=El '计划滚动列表'
 $scrollState=$list.GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern)
 $probe=($list.FindAll([System.Windows.Automation.TreeScope]::Descendants,[System.Windows.Automation.Condition]::TrueCondition) | Where-Object {$_.Current.Name -like "$($labels[0])*"} | Select-Object -First 1).Current.Name
 function ListGeometry {
   $row=El $probe
   $cells=$row.FindAll([System.Windows.Automation.TreeScope]::Descendants,[System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ControlTypeProperty,[System.Windows.Automation.ControlType]::Text))
   (@($row,(El '按下次执行排序'))+@($cells) | ForEach-Object {$rect=$_.Current.BoundingRectangle;"$($rect.Left):$($rect.Width)"}) -join '|'
 }
 $geometry=ListGeometry
 $crossed=$false
 foreach($i in 1..22){
   Click '添加计划'
   if(!$crossed -and $scrollState.Current.VerticallyScrollable){
     Check ((ListGeometry) -eq $geometry) '滚动条出现后表头、列表行和单元格横向位置与宽度不变'
     Click '删除'
     Click '确认删除'
     Check (!$scrollState.Current.VerticallyScrollable -and (ListGeometry) -eq $geometry) '删除临界计划后滚动条消失，列表布局不变'
     Click '添加计划'
     $crossed=$true
   }
 }
 Check $crossed '已跨过滚动条显隐临界点'
 Check ((El '计划滚动列表').GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern).Current.VerticalScrollPercent -gt 90) '抽屉已展开时自动定位新添加的末行'
 Click '收起计划列表'
 WaitFold
 Add-Type -AssemblyName System.Windows.Forms
 $area=[Windows.Forms.Screen]::FromHandle($p.MainWindowHandle).WorkingArea
 [RoundWindow]::SetWindowPos($p.MainWindowHandle,0,($area.Left+4),[int]$r.Current.BoundingRectangle.Top,0,0,5)|Out-Null
 Start-Sleep -Milliseconds 100
 $compact=$r.Current.BoundingRectangle
 $titleButton=El '立即息屏'
 $titleRect=$titleButton.Current.BoundingRectangle
 function CheckAnchor {
   $frame=$r.Current.BoundingRectangle
   if($frame.Left -ne $compact.Left -or $frame.Top -ne $compact.Top -or !$titleButton.Current.BoundingRectangle.Equals($titleRect)){throw '主窗口或标题按钮发生位移'}
 }
 $before=(El '添加计划').Current.BoundingRectangle
 Click '计划列表'
 foreach($i in 1..4){CheckAnchor;Start-Sleep -Milliseconds 12}
 Start-Sleep -Milliseconds 180
 $wide=$r.Current.BoundingRectangle
 $after=(El '添加计划').Current.BoundingRectangle
 $extension=(DrawerHost).Current.BoundingRectangle.Width
 function CheckDrawerDialog {
   Click '删除'
   $hostRect=(DrawerHost).Current.BoundingRectangle
   Check ($hostRect.Contains((El '确认删除').Current.BoundingRectangle) -and $hostRect.Contains((El '取消').Current.BoundingRectangle)) '确认及取消均位于当前计划抽屉内'
   Click '取消'
   Check (!(El '确认删除') -and @(ReadRows).Count -eq 25) '取消后保留列表'
 }
 CheckDrawerDialog
 $drawerX=(El '收起计划列表').Current.BoundingRectangle.Left
 Check ($wide.Equals($compact) -and $extension -gt 200 -and $after.Equals($before) -and $drawerX -ge $wide.Right -and (El '添加计划').Current.IsEnabled) "向右展开时主窗口边界保持不变 ($compact / $wide; $before / $after; drawer=$drawerX width=$extension)"
 $scroll=(El '计划滚动列表').GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern)
 Check ($scroll.Current.VerticallyScrollable) '25条计划可滚动'
 $scroll.SetScrollPercent(-1,100)
 Check ($scroll.Current.VerticalScrollPercent -gt 90) '可滚动到底部'
 $toggle=(El '计划列表').GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
 $foldButton=El '收起计划列表'
 $right=$foldButton.Current.BoundingRectangle.Left
 $toggle.Invoke()
 foreach($i in 1..4){CheckAnchor;Start-Sleep -Milliseconds 12}
 Add-Type -AssemblyName PresentationFramework
 if([Windows.SystemParameters]::ClientAreaAnimation){
   $mid=$foldButton.Current.BoundingRectangle.Left
   Check ($mid -lt $right -and $r.Current.BoundingRectangle.Width -eq $wide.Width) '空间充足时仅抽屉滑动，主窗口和标题按钮保持原位'
 }
 $toggle.Invoke()
 Start-Sleep -Milliseconds 250
 $returned=(El '收起计划列表').Current.BoundingRectangle.Left
 Check ([Math]::Abs($returned-$right) -lt 2) "快速反向展开后列表回到原位 ($right -> $returned)"
 ClickAt '定时计划'
 Start-Sleep -Milliseconds 250
 Check ([bool](El '收起计划列表')) '点击主界面非操作区域不收起抽屉'
 Click '计划列表'
 WaitFold
 Check (!(El '收起计划列表')) '再次点击计划列表主动收起'
 Check ($r.Current.BoundingRectangle.Equals($compact)) '收起后恢复原窗口尺寸位置'
 Add-Type -AssemblyName System.Windows.Forms
 $area=[Windows.Forms.Screen]::FromHandle($p.MainWindowHandle).WorkingArea
 $edge=[int]($area.Right-$compact.Width-2)
 foreach($x in $edge,([int]($edge-0.75*$extension))){
   [RoundWindow]::SetWindowPos($p.MainWindowHandle,0,$x,[int]$compact.Top,0,0,5)|Out-Null
   $leftFits=$x-$area.Left -ge $extension
   $original=$titleButton.Current.BoundingRectangle
   $toggle.Invoke()
   Start-Sleep -Milliseconds 90
   $mid=$r.Current.BoundingRectangle
   $midTitle=$titleButton.Current.BoundingRectangle
   Start-Sleep -Milliseconds 250
   $end=$r.Current.BoundingRectangle
   Check ($end.Right -le $area.Right+2 -and $end.Left -le $x) '主窗口保持在工作区内'
   if($leftFits){Check ($midTitle.Equals($original) -and $titleButton.Current.BoundingRectangle.Equals($original) -and (El '收起计划列表').Current.BoundingRectangle.Right -le $x) '向左展开，主界面保持原位'}
   elseif([Windows.SystemParameters]::ClientAreaAnimation){Check ($mid.Left -lt $x -and $mid.Left -gt $end.Left -and $mid.Width -lt $end.Width) '两侧不足时渐进让位'}
   $toggle.Invoke()
   Start-Sleep -Milliseconds 85
   $mid=$r.Current.BoundingRectangle
   if($leftFits){Check ($titleButton.Current.BoundingRectangle.Equals($original) -and $mid.Equals($end)) '左抽屉收起时不逐帧移动窗口'}
   elseif([Windows.SystemParameters]::ClientAreaAnimation){Check ($mid.Left -gt $end.Left -and $mid.Left -lt $x) '主窗口在收起途中渐进归位'}
   $toggle.Invoke()
   Start-Sleep -Milliseconds 260
   Check ($r.Current.BoundingRectangle.Equals($end)) '贴边快速反向展开不漂移'
   if($leftFits){CheckDrawerDialog}
   Click '收起计划列表'
   WaitFold
   Check ([Math]::Abs($r.Current.BoundingRectangle.Left-$x) -lt 2) '收起后恢复原位置'
 }
 CloseTest
 [IO.File]::WriteAllText($file,'[{"Id":"legacy","Mode":1,"Minute":480,"On":false}]')
 Launch
 Click '计划列表'
 Click '计划 08:00:00 每天'
 Click '编辑'
 Check ((El '计划秒').GetCurrentPattern([System.Windows.Automation.RangeValuePattern]::Pattern).Current.Value -eq 0) '旧计划按 00 秒加载'
 Click '取消编辑'
 Click '收起计划列表'
 WaitFold
 [RoundWindow]::SetWindowPos($p.MainWindowHandle,0,0,0,520,580,6)|Out-Null
 Click '立即息屏'
 Check ([RoundWindow]::IsIconic($p.MainWindowHandle)) '未启用托盘时息屏后最小化到任务栏'
 [RoundWindow]::ShowWindow($p.MainWindowHandle,9)|Out-Null
 Check ([bool](El '测试：已触发息屏')) '小窗口手动触发'
 Check ((El '定时计划总开关').GetCurrentPattern($tog).Current.ToggleState -eq 'On') '总开关默认开启'
 Act '定时计划总开关' $tog 'Toggle'
 CloseTest
 [IO.File]::WriteAllText($file,'[]')
 Launch
 Check ((El '定时计划总开关').GetCurrentPattern($tog).Current.ToggleState -eq 'Off') '重启保留总暂停状态'
 Check ((Get-Content (Join-Path $env:SCREENOFF_TEST_DIR 'theme.txt')) -eq 'light') '浅色偏好保留'
 Check ((El '启用无操作息屏').GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState -eq 'On') '重启恢复空闲监测'
 Snap '连续圆角浅色预览.png'
 Act '启用无操作息屏' $tog 'Toggle'
 Click '设置'
 Act '最小化到托盘开关' $tog 'Toggle'
 Click '完成'
 function SetPlanTime($time){
   foreach($field in 'Hour','Minute','Second'){
     $label=@{Hour='小时';Minute='分钟';Second='秒'}[$field]
     (El ("计划"+$label)).GetCurrentPattern([System.Windows.Automation.RangeValuePattern]::Pattern).SetValue($time.$field)
   }
 }
 $missed=(Get-Date).AddSeconds(5)
 SetPlanTime $missed
 Click '添加计划'
 while((Get-Date) -lt $missed.AddSeconds(1)){Start-Sleep -Milliseconds 200}
 Check ((ReadRows).On -and (ReadRows).LastDay -eq 0) '总暂停不触发到期计划且保留单条启用状态'
 Act '定时计划总开关' $tog 'Toggle'
 Start-Sleep -Milliseconds 1200
 Check ((ReadRows).LastDay -eq 0) '恢复开关不补触发'
 Click '编辑'
 $next=(Get-Date).AddSeconds(6)
 if($next.Second -eq 0){$next=$next.AddSeconds(1)}
 SetPlanTime $next
 Click '保存修改'
 Check ((ReadRows).Second -eq $next.Second) '编辑保存指定秒数'
 Check ((El '收起计划列表') -and ![RoundWindow]::IsIconic($p.MainWindowHandle)) '定时触发前主窗口和抽屉可见'
 $deadline=$next.AddSeconds(3)
 while((Get-Date) -lt $deadline -and (ReadRows).LastDay -eq 0){Start-Sleep -Milliseconds 450}
 Check ((ReadRows).LastDay -eq $next.Date.Ticks) '定时息屏计划已触发'
 Start-Sleep -Milliseconds 300
 $p.Refresh()
 Check (!$p.HasExited -and $p.MainWindowHandle -eq 0) '定时息屏后主界面及抽屉隐藏到托盘，进程继续运行'
}finally{CloseTest}
