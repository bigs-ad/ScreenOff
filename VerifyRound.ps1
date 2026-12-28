param([string]$Executable=(Join-Path $PSScriptRoot '息屏助手.exe'),[switch]$IdleWindowsOnly,[switch]$HotKeyOnly,[switch]$DrawerResizeOnly,[switch]$ForecastOnly,[switch]$WakeOnly,[switch]$ReminderOnly,[switch]$SkipOnly,[switch]$FullscreenOnly,[switch]$NoticeOnly,[switch]$TimelineOnly,[switch]$PlanIconsOnly)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,System.Drawing
Add-Type @'
using System;using System.Runtime.InteropServices;
public class RoundWindow {
 [DllImport("user32")] public static extern IntPtr WindowFromPoint(System.Drawing.Point point);
 [DllImport("user32")] public static extern void keybd_event(byte key,byte scan,uint flags,UIntPtr extra);
 [DllImport("user32")] public static extern bool RegisterHotKey(IntPtr window,int id,uint modifiers,uint key);
 [DllImport("user32")] public static extern bool UnregisterHotKey(IntPtr window,int id);
 [DllImport("user32")] public static extern bool SetForegroundWindow(IntPtr window);
 [DllImport("user32")] public static extern IntPtr SendMessage(IntPtr h,int msg,IntPtr w,IntPtr l);
 [DllImport("user32")] public static extern bool SetCursorPos(int x,int y);
 [DllImport("user32")] public static extern void mouse_event(uint flags,uint dx,uint dy,uint data,UIntPtr extra);
 [DllImport("user32")] public static extern bool GetCursorPos(out System.Drawing.Point pt);
 [DllImport("user32")] public static extern bool IsIconic(IntPtr h);
 [DllImport("user32")] public static extern bool IsWindowVisible(IntPtr h);
 [DllImport("user32")] public static extern IntPtr GetForegroundWindow();
 [DllImport("user32", CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h,System.Text.StringBuilder title,int size);
 delegate bool WindowVisitor(IntPtr h,IntPtr arg);
 [DllImport("user32")] static extern bool EnumWindows(WindowVisitor visit,IntPtr arg);
 [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr h,out int pid);
 public static bool BelongsTo(IntPtr h,int process) {int pid;return GetWindowThreadProcessId(h,out pid)!=0 && pid==process;}
 public static IntPtr VisibleWindow(int process,string caption){
   IntPtr found=IntPtr.Zero;
   EnumWindows(delegate(IntPtr h,IntPtr arg){
     int pid;GetWindowThreadProcessId(h,out pid);if(pid!=process||!IsWindowVisible(h))return true;
     var title=new System.Text.StringBuilder(80);GetWindowText(h,title,title.Capacity);
     if(title.ToString()!=caption)return true;found=h;return false;
   },IntPtr.Zero);return found;
 }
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
function Launch([switch]$ExpectMinimized) {
 $script:r=$null
 $script:p=Start-Process $Executable '--simulate' -PassThru
 $ae=[System.Windows.Automation.AutomationElement]
 $condition=[System.Windows.Automation.AndCondition]::new(
   [System.Windows.Automation.PropertyCondition]::new($ae::NameProperty,'计划列表'),
   [System.Windows.Automation.PropertyCondition]::new($ae::ControlTypeProperty,[System.Windows.Automation.ControlType]::Button))
 $watch=[Diagnostics.Stopwatch]::StartNew()
 do{
   Start-Sleep -Milliseconds 100
   $p.Refresh()
   if($p.HasExited){throw "模拟程序启动失败：PID=$($p.Id)，ExitCode=$($p.ExitCode)"}
   $hwnd=$p.MainWindowHandle;$title=$p.MainWindowTitle;$iconic=[RoundWindow]::IsIconic($hwnd)
   if($hwnd -eq 0 -or $title -ne '息屏助手 · 测试'){continue}
   try{
     $root=$ae::FromHandle($hwnd)
     if($root.Current.ProcessId -ne $p.Id){continue}
     $ready=$root.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$condition)
     if(($ExpectMinimized -and $iconic) -or (!$ExpectMinimized -and !$iconic -and $ready -and $ready.Current.IsEnabled)){$script:r=$root;return}
   }catch [System.Windows.Automation.ElementNotAvailableException]{}
 }while($watch.Elapsed.TotalSeconds -lt 12)
 throw "模拟窗口未就绪：PID=$($p.Id)，HWND=$hwnd，Title=$title，IsIconic=$iconic，ExpectMinimized=$ExpectMinimized，Fixture=$env:SCREENOFF_TEST_DIR"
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
function DismissOffReminder {
 $buttons=[RoundWindow]::VisibleWindow($p.Id,'息屏提醒操作')
 $hostElement=[System.Windows.Automation.AutomationElement]::FromHandle($buttons)
 $condition=[System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::NameProperty,'关闭息屏提醒')
 $close=$hostElement.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$condition)
 $close.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
 Start-Sleep -Milliseconds 350
 Check ([RoundWindow]::VisibleWindow($p.Id,'即将息屏提醒') -eq 0 -and [RoundWindow]::VisibleWindow($p.Id,'息屏提醒操作') -eq 0) '关闭提醒同时隐藏提示和按钮'
}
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
function SetPlanTime($time){
 foreach($field in 'Hour','Minute','Second'){
   $label=@{Hour='小时';Minute='分钟';Second='秒'}[$field]
   (El ("计划"+$label)).GetCurrentPattern([System.Windows.Automation.RangeValuePattern]::Pattern).SetValue($time.$field)
 }
}
function CloseTest {if($p -and !$p.HasExited){$p.CloseMainWindow()|Out-Null;if(!$p.WaitForExit(3000)){$p.Kill()}}}
function ReadRows {for($i=0;$i -lt 5;$i++){try{return ([IO.File]::ReadAllText($file) | ConvertFrom-Json)}catch [IO.IOException]{if($i -eq 4){throw};Start-Sleep -Milliseconds 100}}}
function NoticeButtons {
 $ae=[System.Windows.Automation.AutomationElement]
 $c=[System.Windows.Automation.AndCondition]::new([System.Windows.Automation.PropertyCondition]::new($ae::NameProperty,'知道了'),[System.Windows.Automation.PropertyCondition]::new($ae::ControlTypeProperty,[System.Windows.Automation.ControlType]::Button))
 $noticeRoot.FindAll([System.Windows.Automation.TreeScope]::Descendants,$c) | Sort-Object {$_.Current.BoundingRectangle.Top}
}
function Acknowledge($button) {
 $box=$button.Current.BoundingRectangle
 $pt=[Drawing.Point]::new([int]($box.X+$box.Width/2),[int]($box.Y+$box.Height/2))
 $target=[IntPtr]$noticeRoot.Current.NativeWindowHandle
 if ($noticeRoot.Current.ProcessId -ne $p.Id -or [RoundWindow]::WindowFromPoint($pt) -ne $target) {throw '提醒按钮未正确命中测试窗口'}
 # Check WM_MOUSEACTIVATE independently: UI Automation can activate a window before invoking its button.
 if ([RoundWindow]::SendMessage($target,33,$target,0x2010001) -ne 3) {throw '提醒未阻止鼠标激活窗口'}
 $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
 Start-Sleep -Milliseconds 450
}
function Snap($name,$root=$r,$windowHandle=$p.MainWindowHandle){[IO.Directory]::CreateDirectory($env:SCREENOFF_TEST_DIR)|Out-Null;$b=$root.Current.BoundingRectangle;$bmp=[Drawing.Bitmap]::new([int]$b.Width,[int]$b.Height);$g=[Drawing.Graphics]::FromImage($bmp);$dc=$g.GetHdc();try{[RoundWindow]::PrintWindow($windowHandle,$dc,2)|Out-Null}finally{$g.ReleaseHdc($dc)};$bmp.Save((Join-Path $env:SCREENOFF_TEST_DIR $name));$g.Dispose();$bmp.Dispose()}
try{
 if($TimelineOnly){
   $null=New-Item -ItemType Directory $env:SCREENOFF_TEST_DIR
   $today=(Get-Date).Date
   function Entry($id,$minute,$type='off',$end=0,$mask=0) {
     @{Id=$id;Mode=$(if($mask){2}else{1});Days=$mask;DateTicks=$today.Ticks;Minute=$minute;Second=0
       On=$true;IdleWindow=$type -eq 'range';EndSecond=$end;IdleSeconds=120;Wake=$type -eq 'wake';NotifyOnly=$type -eq 'notice'}
   }
   $data=@(
     Entry 'morning' 0 range 30600
     Entry 'a' 559
     Entry 'b' 720
     Entry 'n1' 720 notice
     Entry 'lunch' 720 range 48600
     Entry 'n2' 725 notice
     Entry 'w1' 800 wake
     Entry 'n3' 990 notice
     Entry 'c' 1080
     Entry 'weekday' 1080 range 70200 62
     Entry 'saturday' 1080 range 75600 64
     Entry 'w2' 1173 wake
     Entry 'd' 1260
     Entry 'night' 1260 range 86399
   )
   $data[7].Mode=0
   $data[8].Second=15
   $data[11].On=$false
   [IO.File]::WriteAllText($file,(ConvertTo-Json -InputObject $data))
   $original=(Get-FileHash $file).Hash
   function PlanNames {
     (El '计划滚动列表').FindAll([System.Windows.Automation.TreeScope]::Descendants,[System.Windows.Automation.Condition]::TrueCondition) |
       ForEach-Object {$_.Current.Name} | Where-Object {$_ -match '^计划 \d\d:'}
   }
   Write-Output $env:SCREENOFF_TEST_DIR
   Launch
   Click '计划列表'
   Start-Sleep -Milliseconds 450
   Check (@(PlanNames).Count -eq 14) '默认全部计划，暂停和非当天记录保留'
   Snap 'timeline-default.png'
   Click '按时间排序'
   Snap 'timeline-time.png'
   Check ((El '时间轴 息屏 12:00:00') -and (El '时间轴 仅提醒 12:00:00 等 2 条') -and (El '时间轴 分时息屏 12:00:00 至 13:30:00')) '同一时刻分行、相近的提醒合并'
   Click '时间轴后一天'
   Check (!(El '时间轴 仅提醒 16:30:00') -and @(PlanNames).Count -eq 14) '日期切换只影响时间轴'
   Click '时间轴前一天'
   Check ([bool](El '时间轴 仅提醒 16:30:00')) '返回今天显示一次性计划'
   Click '时间轴前一天'
   Click '时间轴选择日期'
   Click '回到今天'
   Click '时间轴 仅提醒 12:00:00 等 2 条'
   Check (@(PlanNames).Count -eq 2 -and !(El '删除').Current.IsEnabled) '聚合图标只显示相关记录，未误选'
   Click '计划 12:05:00 每天 仅提醒'
   Snap 'timeline-cluster.png'
   Click '筛选仅提醒'
   Check (@(PlanNames).Count -eq 3 -and !(El '编辑').Current.IsEnabled) '切换到全部同类型，清理旧选择'
   Click '时间轴 仅提醒 12:00:00 等 2 条'
   Click '显示全部计划'
   Click '筛选亮屏'
   Check (@(PlanNames).Count -eq 2 -and (El '计划 19:33:00 每天 亮屏')) '暂停计划仍可按类型找到'
   Click '筛选亮屏'
   Check (@(PlanNames).Count -eq 14) '再次点击取消筛选'
   Click '时间轴 息屏 21:00:00'
   Check ((El '编辑').Current.IsEnabled -and !(El '计划 21:00:00 每天').Current.IsOffscreen) '图标定位并自动滚动'
   Click '时间轴 分时息屏 12:00:00 至 13:30:00'
   Click '编辑'
   Check ([bool](El '设置时段')) '横条直接选中对应分时记录'
   Click '取消编辑'
   Click '筛选仅提醒'
   Click '计划 12:00:00 每天 仅提醒'
   Act '深色模式' ([System.Windows.Automation.TogglePattern]::Pattern) 'Toggle'
   Snap 'timeline-light.png'
   Check ((Get-FileHash $file).Hash -eq $original) '筛选、日期、排序及定位不修改计划文件'
   Click '暂停'
   Check (!(@(ReadRows | Where-Object Id -eq n1)[0].On) -and @(PlanNames).Count -eq 3) '暂停只作用于所选提醒'
   Click '启用'
   Click '编辑'
   SelectOption '计划动作：息屏'
   Click '保存修改'
   Check (@(PlanNames).Count -eq 14 -and (El '删除').Current.IsEnabled) '编辑改类型后新记录可见'
   Click '删除'
   Click '确认删除'
   Check (@(ReadRows).Count -eq 13 -and !(ReadRows | Where-Object Id -eq n1)) '删除目标正确'
   Click '筛选分时息屏'
   Check (@(PlanNames).Count -eq 5) '分时筛选包含非当天计划'
   $scroll=(El '计划滚动列表').GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern)
   Check (!$scroll.Current.VerticallyScrollable) '五条分时计划可完整显示，不出现多余滚动条'
   Snap 'timeline-filtered.png'
   SetPlanTime $today.AddHours(10)
   SelectOption '计划动作：亮屏'
   Click '添加计划'
   Check (@(PlanNames).Count -eq 14 -and (El '计划 10:00:00 每天 亮屏')) '筛选中添加其他类型自动显示新增记录'
   Click '收起计划列表'
   WaitFold
   [RoundWindow]::SetWindowPos($p.MainWindowHandle,0,0,0,490,438,6)|Out-Null
   Start-Sleep -Milliseconds 250
   Click '计划列表'
   Start-Sleep -Milliseconds 350
   Snap 'timeline-small.png'
   Click '时间轴 亮屏 10:00:00'
   Check ((El '编辑').Current.IsEnabled) '最小比例下时间轴可操作'
   CloseTest

   $yesterday=$today.AddDays(-1)
   $tail=Entry 'previous-day' 1380 range 1800 (1 -shl [int]$yesterday.DayOfWeek)
   $data=@(
     $tail
     Entry 'at-start' 0
     Entry 'at-end' 1439
     Entry 'short' 810 range 48900
     Entry 'near1' 1020 range 61500
     Entry 'near2' 1025 range 61800
     Entry 'max-delay' 90 range 45000 111
     foreach($i in 1..12){Entry "close$i" (480+$i) notice}
   )
   $data[2].Second=59
   $data[6].IdleSeconds=39099
   [IO.File]::WriteAllText($file,(ConvertTo-Json -InputObject $data))
   Launch
   Click '计划列表'
   Start-Sleep -Milliseconds 400
   Click '按时间排序'
   Snap 'timeline-edges.png'
   Check ((El '时间轴 分时息屏 00:00:00 至 00:30:00') -and !(El '时间轴 分时息屏 23:00:00 至 24:00:00')) '跨午夜只取昨天计划延伸到今天的部分'
   Click '时间轴前一天'
   Check ((El '时间轴 分时息屏 23:00:00 至 24:00:00') -and !(El '时间轴 分时息屏 00:00:00 至 00:30:00')) '按起始星期绘制前一天时段'
   Click '时间轴选择日期'
   Click '回到今天'
   Click '时间轴 息屏 23:59:59'
   Click '编辑'
   function SelectedTime {
     $range=[System.Windows.Automation.RangeValuePattern]::Pattern
     (($('计划小时','计划分钟','计划秒') | ForEach-Object {(El $_).GetCurrentPattern($range).Current.Value.ToString('00')}) -join ':')
   }
   Snap 'timeline-last.png'
   Check ((SelectedTime) -eq '23:59:59') "末端图标可以准确选中 $(SelectedTime)"
   Click '取消编辑'
   Click '时间轴 息屏 00:00:00'
   Click '编辑'
   Snap 'timeline-first.png'
   Check ((SelectedTime) -eq '00:00:00') "起点图标可以准确选中 $(SelectedTime)"
   Click '取消编辑'
   Click '筛选亮屏'
   Check ((El '暂无亮屏计划') -and !(El '删除').Current.IsEnabled) '空筛选可恢复且不会误删'
   Click '显示全部计划'
   Check (@(PlanNames).Count -eq 19) '恢复全部后计划齐全'
   Click '时间轴 仅提醒 08:01:00 等 12 条'
   Check (@(PlanNames).Count -eq 12) '密集计划聚合后无丢失'
   Click '时间轴 分时息屏 17:00:00 至 17:10:00 等 2 条'
   Check (@(PlanNames).Count -eq 2) '相邻短时段可分别查找'
   $short='时间轴 分时息屏 13:30:00 至 13:35:00'
   Check ((El $short).Current.BoundingRectangle.Width -ge 24) '短时段命中范围扩展'
   Click $short
   Click '编辑'
   Check ([bool](El '设置时段')) '单个短横条可点击'
   return
 }
 if($ForecastOnly){
   $null=New-Item -ItemType Directory $env:SCREENOFF_TEST_DIR
   $day=(Get-Date).Date.AddDays(1)
   $w=@{Id='w';On=$true;IdleWindow=$true;IdleSeconds=120;EndSecond=48600;DateTicks=$day.Ticks;Mode=0;Minute=720;Second=0}
   $at=@{Id='p';On=$true;DateTicks=$day.Ticks;Mode=0;Minute=720;Second=20}
   [IO.File]::WriteAllText($file,(ConvertTo-Json -InputObject @($at,$w)))
   Launch
   $c=[System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::AutomationIdProperty,'NextScreenOff')
   function ForecastIs($value){
     for($i=0;$i -lt 30;$i++){ $fc=$r.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$c);if($fc -and $fc.Current.Name -like $value){return};Start-Sleep -Milliseconds 100 }
     throw "预计 $value，实际 $($fc.Current.Name)"
   }
   ForecastIs '明天 12:00:20 · 到点计划'
   Click '计划列表'
   Start-Sleep -Milliseconds 350
   Click ('计划 12:00:20 仅一次 '+$day.ToString('yyyy-MM-dd'))
   Click '暂停'
   ForecastIs '明天 12:02:00 · 分时息屏'
   Click '收起计划列表'
   WaitFold
   Act '定时计划总开关' ([System.Windows.Automation.TogglePattern]::Pattern) 'Toggle'
   ForecastIs '暂无'
   Click '开始 5 分钟倒计时'
   ForecastIs '* · 倒计时'
   Act '启用无操作息屏' ([System.Windows.Automation.TogglePattern]::Pattern) 'Toggle'
   (El '无操作分钟').GetCurrentPattern([System.Windows.Automation.RangeValuePattern]::Pattern).SetValue(1)
   ForecastIs '* · 手动无操作'
   [RoundWindow]::SetWindowPos($p.MainWindowHandle,0,0,0,490,438,6)|Out-Null
   Start-Sleep -Milliseconds 250
   $fc=$r.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$c)
   Check ($r.Current.BoundingRectangle.Contains($fc.Current.BoundingRectangle)) '四类来源、暂停重算、跨天和最小窗口'
   return
 }
 Launch
 if($PlanIconsOnly){
   Write-Output $env:SCREENOFF_TEST_DIR
   $options=@('计划动作：息屏','计划动作：亮屏','计划动作：仅提醒')
   $pick=[System.Windows.Automation.SelectionItemPattern]::Pattern
   function ActionBounds {
     foreach($name in ($options+@('分时息屏','立即息屏'))){
       $element=El $name
       if(!$element.Current.IsEnabled -or !$r.Current.BoundingRectangle.Contains($element.Current.BoundingRectangle)){throw "按钮不可用或越界：$name"}
       $element.Current.BoundingRectangle.ToString()
     }
   }
   foreach($theme in 'dark','light'){
     if($theme -eq 'light'){
       Act '深色模式' ([System.Windows.Automation.TogglePattern]::Pattern) 'Toggle'
       [RoundWindow]::SetWindowPos($p.MainWindowHandle,0,0,0,490,438,6)|Out-Null
       Start-Sleep -Milliseconds 250
     }
     $bounds=(ActionBounds) -join ';'
     for($i=0;$i -lt $options.Count;$i++){
       SelectOption $options[$i]
       $selected=@($options | Where-Object {(El $_).GetCurrentPattern($pick).Current.IsSelected})
       Check ($selected.Count -eq 1 -and $selected[0] -eq $options[$i] -and ((ActionBounds) -join ';') -eq $bounds) "$theme $($options[$i]) 单选正确，五个按钮布局稳定"
       Snap "icons-$theme-$i.png"
     }
   }
   Click '分时息屏'
   Check ((El '添加分时息屏计划') -and !(El '保存时段').Current.IsEnabled) '分时入口打开正确的编辑器'
   Click '取消'
   Click '立即息屏'
   Check ([RoundWindow]::IsIconic($p.MainWindowHandle) -and (El '测试：已触发息屏') -and !(Test-Path $file)) '立即息屏仅触发模拟请求并最小化，不变更计划'
   return
 }
 if($NoticeOnly){
   $due=(Get-Date).AddSeconds(14)
   SetPlanTime $due
   SelectOption '计划动作：仅提醒'
   Click '添加计划'
   Check ([bool](El '提醒内容') -and (El '保存提醒').Current.IsEnabled) '提醒内容选填'
   Click '保存提醒'
   Start-Sleep -Milliseconds 400
   $label='计划 '+$due.ToString('HH:mm:ss')+' 每天 仅提醒'
   Check ((ReadRows).NotifyOnly -and (El $label)) '抽屉显示仅提醒'
   Click '编辑'
   Check ((El '计划动作：仅提醒').GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected) '编辑保持仅提醒'
   Snap 'notice-edit.png'
   Write-Output $env:SCREENOFF_TEST_DIR
   Click '保存修改'
   Click '保存提醒'
   foreach($delay in 7,9){
     SetPlanTime $due.AddSeconds($delay)
     SelectOption '计划动作：仅提醒'
     Click '添加计划'
     Click '保存提醒'
   }
   CloseTest
   Launch
   $fc=[System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::AutomationIdProperty,'NextScreenOff')
   Check ($r.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$fc).Current.Name -eq '暂无') '重启后不计入预计息屏'
   $main=$p.MainWindowHandle
   Click '最小化'
   $early=$false
   do {
     Start-Sleep -Milliseconds 150
     if([RoundWindow]::VisibleWindow($p.Id,'即将息屏提醒') -ne 0){$early=$true}
     $h=[RoundWindow]::VisibleWindow($p.Id,'定时提醒')
   }while($h -eq 0 -and (Get-Date) -lt $due.AddSeconds(2))
   Check (!$early -and $h -ne 0 -and [RoundWindow]::VisibleWindow($p.Id,'息屏提醒操作') -eq 0) '到点只弹提醒，无息屏倒数或暂不息屏按钮'
   Start-Sleep -Milliseconds 500
   $noticeRoot=[System.Windows.Automation.AutomationElement]::FromHandle($h)
   Snap 'notice.png' $noticeRoot $h
   $first=@(NoticeButtons)
   Check ($first.Count -eq 1 -and $first[0].Current.HelpText.Contains($due.ToString('HH:mm:ss'))) '到点可逐条确认，按钮对应提醒时间'
   $initial=$first[0].Current.BoundingRectangle
   $point=[Drawing.Point]::new([int]($initial.X+$initial.Width/2),[int]($initial.Y+$initial.Height/2))
   Check ([RoundWindow]::WindowFromPoint($point) -eq $h -and [RoundWindow]::IsIconic($main)) '按钮可点击且未还原主窗口'
   $empty=[Drawing.Point]::new($point.X,[int]$noticeRoot.Current.BoundingRectangle.Top+10)
   Check ([RoundWindow]::WindowFromPoint($empty) -ne $h) '透明空白区域不挡桌面'
   Start-Sleep -Seconds 5
   Check ([RoundWindow]::IsWindowVisible($h) -and @(NoticeButtons).Count -eq 1) '无人确认超过 5 秒仍显示'
   $samples=while((Get-Date) -lt $due.AddSeconds(8)){
     $first[0].Current.BoundingRectangle.Top
     Start-Sleep -Milliseconds 20
   }
   while((Get-Date) -lt $due.AddSeconds(10)){Start-Sleep -Milliseconds 100}
   $buttons=@(NoticeButtons)
   Check ($buttons.Count -eq 3 -and $buttons[0].Current.HelpText.Contains($due.ToString('HH:mm:ss')) -and $buttons[1].Current.HelpText.Contains($due.AddSeconds(7).ToString('HH:mm:ss')) -and $buttons[2].Current.HelpText.Contains($due.AddSeconds(9).ToString('HH:mm:ss'))) '旧提醒依次上移，最新一条位于底部'
   $top=$buttons[0].Current.BoundingRectangle;$mid=$buttons[1].Current.BoundingRectangle;$bottom=$buttons[2].Current.BoundingRectangle
   Check ($top.Bottom -lt $mid.Top -and $mid.Bottom -lt $bottom.Top -and $bottom.Top -eq $initial.Top) '提醒互不遮挡，底部位置固定'
   Write-Output "上移位置采样：$(($samples | Select-Object -Unique) -join ', ')"
   Check ([RoundWindow]::GetForegroundWindow() -ne $h -and [RoundWindow]::IsIconic($main)) '新提醒弹出不抢焦点，不激活最小化的主窗口'
   Snap 'notice-stack.png' $noticeRoot $h
   $before=(Get-FileHash $file).Hash
   Acknowledge $buttons[1]
   $left=@(NoticeButtons)
   Check ($left.Count -eq 2 -and $left[0].Current.BoundingRectangle.Top -eq $mid.Top -and $left[1].Current.BoundingRectangle.Top -eq $bottom.Top -and $left[0].Current.HelpText.Contains($due.ToString('HH:mm:ss'))) '确认中间一条，仅上方提醒下移补位'
   Check ([RoundWindow]::IsIconic($main)) '确认按钮使用不激活窗口的鼠标响应，主窗口仍最小化'
   [RoundWindow]::ShowWindow($main,9)|Out-Null
   Act '深色模式' ([System.Windows.Automation.TogglePattern]::Pattern) 'Toggle'
   Click '设置'
   Click '完成'
   Click '最小化'
   Check (@(NoticeButtons).Count -eq 2 -and [RoundWindow]::IsWindowVisible($h)) '操作其他窗口、切换主题和再次最小化不清除提醒'
   Snap 'notice-light.png' $noticeRoot $h
   Acknowledge $left[1]
   Check (@(NoticeButtons).Count -eq 1 -and $left[0].Current.BoundingRectangle.Top -eq $initial.Top) '确认最新提醒后旧提醒补到底部'
   Acknowledge $left[0]
   Check ([RoundWindow]::VisibleWindow($p.Id,'定时提醒') -eq 0) '全部确认后弹窗关闭'
   Check ((Get-FileHash $file).Hash -eq $before -and @(ReadRows | Where-Object {$_.On -and $_.LastDay}).Count -eq 3) '仅记录三次触发，确认不改变后续重复计划'
   $log=Get-Content (Join-Path $env:SCREENOFF_TEST_DIR 'runtime.log') -Raw
   Check ($log -match '仅提醒' -and $log -notmatch '到点计划') '未执行屏幕动作'

   [RoundWindow]::ShowWindow($main,9)|Out-Null
   $again=(Get-Date).AddSeconds(5)
   SetPlanTime $again
   SelectOption '计划动作：仅提醒'
   Click '添加计划'
   Click '保存提醒'
   SetPlanTime $again.AddSeconds(4)
   SelectOption '计划动作：息屏'
   Click '添加计划'
   Click '最小化'
   while((Get-Date) -lt $again.AddMilliseconds(600)){Start-Sleep -Milliseconds 80}
   $h=[RoundWindow]::VisibleWindow($p.Id,'定时提醒')
   $skipWindow=[RoundWindow]::VisibleWindow($p.Id,'息屏提醒操作')
   $preview=[RoundWindow]::VisibleWindow($p.Id,'即将息屏提醒')
   Check ($h -ne 0 -and $skipWindow -ne 0 -and $preview -ne 0) '确认清空后再次触发，可与即将息屏同时显示'
   $noticeRoot=[System.Windows.Automation.AutomationElement]::FromHandle($h)
   $offRoot=[System.Windows.Automation.AutomationElement]::FromHandle($preview)
   Check ($noticeRoot.Current.BoundingRectangle.Bottom -lt $offRoot.Current.BoundingRectangle.Top) '两种弹窗分开排列'
   Acknowledge @(NoticeButtons)[0]
   Check (![RoundWindow]::IsWindowVisible($h) -and [RoundWindow]::IsWindowVisible($preview)) '知道了不会跳过即将执行的息屏'
   $skipRoot=[System.Windows.Automation.AutomationElement]::FromHandle($skipWindow)
   $skipCondition=[System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::NameProperty,'暂不息屏')
   $skipRoot.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$skipCondition).GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
   Start-Sleep -Milliseconds 400
   Check (@(ReadRows | Where-Object {$_.SkippedDay -and !$_.NotifyOnly}).Count -eq 1) '暂不息屏仍独立可用'

   CloseTest
   Add-Type -AssemblyName System.Windows.Forms
   $many=2+[int](([Windows.Forms.Screen]::AllScreens | ForEach-Object {$_.Bounds.Height} | Measure-Object -Maximum).Maximum/78)
   $last=(Get-Date).AddSeconds(5)
   $stack=@(foreach($i in 1..$many){
     $at=if($i -eq 1){$last.AddSeconds(-1)}else{$last}
     @{Id="notice$i";Mode=1;On=$true;NotifyOnly=$true;Minute=60*$at.Hour+$at.Minute;Second=$at.Second;DateTicks=$at.Date.Ticks}
   })
   [IO.File]::WriteAllText($file,(ConvertTo-Json -InputObject $stack))
   Launch
   Click '最小化'
   while((Get-Date) -lt $last.AddMilliseconds(600)){Start-Sleep -Milliseconds 80}
   $h=[RoundWindow]::VisibleWindow($p.Id,'定时提醒')
   $noticeRoot=[System.Windows.Automation.AutomationElement]::FromHandle($h)
   $barCondition=[System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ControlTypeProperty,[System.Windows.Automation.ControlType]::ScrollBar)
   $range=$noticeRoot.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$barCondition).GetCurrentPattern([System.Windows.Automation.RangeValuePattern]::Pattern)
   $visible=@(NoticeButtons)
   Check ($range.Current.Maximum -gt 0 -and $range.Current.Value -eq $range.Current.Maximum -and $range.Current.Value+$visible.Count -eq $many -and $visible[-1].Current.HelpText.Contains($last.ToString('HH:mm:ss'))) '超出工作区时默认显示最新提醒，同秒到达也不丢失'
   $range.SetValue(0)
   Start-Sleep -Milliseconds 150
   $oldest=@(NoticeButtons)[0]
   Check ($oldest.Current.HelpText.Contains($last.AddSeconds(-1).ToString('HH:mm:ss'))) '向上滚动可找回最早一条'
   Acknowledge $oldest
   Check ($range.Current.Maximum+@(NoticeButtons).Count -eq $many-1 -and @(NoticeButtons)[0].Current.HelpText.Contains($last.ToString('HH:mm:ss'))) '确认旧提醒后仅减少一条'
   Check ($p.CloseMainWindow() -and $p.WaitForExit(3000) -and ![RoundWindow]::IsWindowVisible($h)) '退出程序时待确认窗口一同关闭'
   return
 }
 if($FullscreenOnly){
   Add-Type -AssemblyName System.Windows.Forms
   $toggle=[System.Windows.Automation.TogglePattern]::Pattern
   Click '设置'
   Act '提醒音开关' $toggle 'Toggle'
   Act '全屏时跳过到点息屏开关' $toggle 'Toggle'
   Snap 'settings.png'
   Write-Output $env:SCREENOFF_TEST_DIR
   Click '完成'
   CloseTest
   Launch
   Click '设置'
   Check ((El '提醒音开关').GetCurrentPattern($toggle).Current.ToggleState -eq 'Off' -and (El '全屏时跳过到点息屏开关').GetCurrentPattern($toggle).Current.ToggleState -eq 'On') '重启保留声音和全屏保护设置'
   Click '完成'
   $due=(Get-Date).AddSeconds(7)
   SetPlanTime $due
   Click '添加计划'
   SetPlanTime $due.AddSeconds(7)
   Click '添加计划'
   Start-Sleep -Milliseconds 450
   $main=$p.MainWindowHandle
   [RoundWindow]::SetForegroundWindow($main)|Out-Null
   while((Get-Date) -lt $due.AddSeconds(-3)){Start-Sleep -Milliseconds 100}
   $h=[RoundWindow]::VisibleWindow($p.Id,'即将息屏提醒')
   $root=[System.Windows.Automation.AutomationElement]::FromHandle($h)
   $labels=$root.FindAll([System.Windows.Automation.TreeScope]::Descendants,[System.Windows.Automation.Condition]::TrueCondition) | ForEach-Object {$_.Current.Name}
   Check ($labels -contains '暂不息屏 · Ctrl + Shift + F8' -and [RoundWindow]::GetForegroundWindow() -eq $main) '快捷键注册且未抢焦点'
   DismissOffReminder
   Check (@(ReadRows | Where-Object SkippedDay).Count -eq 0) '关闭弹窗本身不跳过计划'
   [Windows.Forms.SendKeys]::SendWait('^+{F8}')
   Start-Sleep -Milliseconds 500
   Check (@(ReadRows | Where-Object SkippedDay).Count -eq 1) '关闭弹窗后快捷键仍能只跳过本次'
   Check ([RoundWindow]::RegisterHotKey([IntPtr]::Zero,99,6,119)) '跳过后立即释放快捷键'
   [RoundWindow]::UnregisterHotKey([IntPtr]::Zero,99)|Out-Null
   $bounds=[Windows.Forms.Screen]::FromHandle($main).Bounds
   [RoundWindow]::SetWindowPos($main,0,$bounds.X,$bounds.Y,$bounds.Width,$bounds.Height,0)|Out-Null
   while((Get-Date) -lt $due.AddSeconds(8)){Start-Sleep -Milliseconds 100}
   Check (@(ReadRows | Where-Object {$_.On -and $_.SkippedDay -and !$_.LastDay}).Count -eq 2) '前台无边框全屏自动跳过，重复计划仍启用'
   return
 }
 if($SkipOnly){
   $due=(Get-Date).AddSeconds(10)
   SetPlanTime $due
   Click '添加计划'
   Click '添加计划'
   Click '最小化'
   $main=$p.MainWindowHandle
   do{
     Start-Sleep -Milliseconds 100
     $button=[RoundWindow]::VisibleWindow($p.Id,'息屏提醒操作')
   }while(!$button.ToInt64() -and (Get-Date) -lt $due)
   Check ($button -ne 0) '提醒操作窗口已显示'
   Start-Sleep -Milliseconds 450
   $toast=[RoundWindow]::VisibleWindow($p.Id,'即将息屏提醒')
   $frame=[System.Windows.Automation.AutomationElement]::FromHandle($toast).Current.BoundingRectangle
   $action=[System.Windows.Automation.AutomationElement]::FromHandle($button).Current.BoundingRectangle
   Write-Output "提示 $frame 按钮 $action"
   Check ($frame.Contains($action)) '按钮位于提醒框内'
   $pt=[Drawing.Point]::new([int]($action.Left+$action.Width/2),[int]($action.Top+$action.Height/2))
   $other=[Drawing.Point]::new([int]($frame.Left+50),$pt.Y)
   Check ([RoundWindow]::WindowFromPoint($other) -ne $toast -and [RoundWindow]::WindowFromPoint($pt) -eq $button) '非按钮穿透，按钮可点击'
   $pic=[Drawing.Bitmap]::new([int]$frame.Width,[int]$frame.Height)
   $g=[Drawing.Graphics]::FromImage($pic)
   $g.CopyFromScreen([int]$frame.X,[int]$frame.Y,0,0,$pic.Size)
   $pic.Save((Join-Path $env:SCREENOFF_TEST_DIR 'skip.png'));$g.Dispose();$pic.Dispose()
   Write-Output $env:SCREENOFF_TEST_DIR
   $focus=[RoundWindow]::GetForegroundWindow()
   # Hit testing is checked above. Invoke only the test control, without moving the user's mouse.
   $hostElement=[System.Windows.Automation.AutomationElement]::FromHandle($button)
   $condition=[System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::NameProperty,'暂不息屏')
   $skip=$hostElement.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$condition)
   $skip.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
   Start-Sleep -Milliseconds 400
   Check ([RoundWindow]::GetForegroundWindow() -eq $focus -and [RoundWindow]::IsIconic($main)) '跳过不激活主窗口或抢焦点'
   Check ([RoundWindow]::VisibleWindow($p.Id,'即将息屏提醒') -eq 0 -and [RoundWindow]::VisibleWindow($p.Id,'息屏提醒操作') -eq 0) '点击后立即撤窗'
   CloseTest
   Launch
   while((Get-Date) -lt $due.AddSeconds(1)){Start-Sleep -Milliseconds 150}
   $saved=@(ReadRows)
   Check ($saved.Count -eq 2 -and @($saved | Where-Object {$_.On -and $_.SkippedDay -eq $due.Date.Ticks -and !$_.LastDay}).Count -eq 2) '同秒计划本次全部跳过，重启后不误触发，重复计划仍启用'
   return
 }
 if($ReminderOnly){
   $toggle=[System.Windows.Automation.TogglePattern]::Pattern
   $range=[System.Windows.Automation.RangeValuePattern]::Pattern
   $setting='定时息屏前提醒开关';$lead='息屏提醒提前秒数';$caption='即将息屏提醒'
   Click '设置'
   $slider=(El $lead).GetCurrentPattern($range)
   Check ((El $setting).GetCurrentPattern($toggle).Current.ToggleState -eq 'On' -and $slider.Current.Value -eq 5 -and $slider.Current.Minimum -eq 1 -and $slider.Current.Maximum -eq 180) '默认开启提前 5 秒提醒，可选 1 秒至 3 分钟'
   $slider.SetValue(180)
   Act $setting $toggle 'Toggle'
   Click '完成'
   CloseTest
   Launch
   Click '设置'
   Check ((El $setting).GetCurrentPattern($toggle).Current.ToggleState -eq 'Off' -and (El $lead).GetCurrentPattern($range).Current.Value -eq 180) '重启保留关闭状态和 3 分钟提前量'
   Act $setting $toggle 'Toggle'
   (El $lead).GetCurrentPattern($range).SetValue(4)
   Act $setting $toggle 'Toggle'
   Click '完成'
   foreach($mode in 'disabled','foreground','minimized','dismiss','cancel','wake','countdown','idleWindow','tray'){
     if($mode -ne 'disabled'){
       CloseTest
       if(!$p.WaitForExit(5000)){throw '上一个模拟进程尚未退出'}
       $fixture='[]'
       if($mode -eq 'idleWindow'){
         $now=Get-Date;$from=[int]$now.AddMinutes(-1).TimeOfDay.TotalSeconds;$end=[int]$now.AddMinutes(30).TimeOfDay.TotalSeconds
         $fixture=ConvertTo-Json -InputObject @(@{Id='active-idle';On=$true;Mode=1;IdleWindow=$true;Minute=[int][Math]::Floor($from/60);Second=$from%60;EndSecond=$end;IdleSeconds=4})
       }
       [IO.File]::WriteAllText($file,$fixture)
       Launch
     }
     if($mode -in 'countdown','idleWindow'){
       $kind=if($mode -eq 'countdown'){'倒计时'}else{'分时息屏'}
       if($mode -eq 'countdown'){
         (El '倒计时分钟').GetCurrentPattern($range).SetValue(0)
         (El '倒计时秒').GetCurrentPattern($range).SetValue(4)
         Click '开始 4 秒倒计时'
       }
       $key=[System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::AutomationIdProperty,'NextScreenOff')
       $hasPrediction=$false;$until=(Get-Date).AddSeconds(5)
       do{
         if([RoundWindow]::VisibleWindow($p.Id,$caption) -ne 0){throw "纯$kind 不应显示到点计划提醒"}
         $prediction=$r.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$key)
         if($prediction -and $prediction.Current.Name -like "* · $kind"){$hasPrediction=$true}
         Start-Sleep -Milliseconds 100
       }while((Get-Date) -lt $until)
       Check $hasPrediction "仅有$kind 预报时不弹出到点计划提醒"
       continue
     }
     if($mode -eq 'foreground' -or $mode -eq 'tray'){
       Click '设置'
       if($mode -eq 'foreground'){Act $setting $toggle 'Toggle'}else{Act '最小化到托盘开关' $toggle 'Toggle'}
       Click '完成'
     }
     if($mode -eq 'wake'){SelectOption '计划动作：亮屏'}
     $now=Get-Date;$due=$now.AddTicks(-($now.Ticks%[TimeSpan]::TicksPerSecond)).AddSeconds(8)
     SetPlanTime $due
     Click '添加计划'
     Start-Sleep -Milliseconds 300
     $main=$p.MainWindowHandle
     if($mode -in 'minimized','tray'){Click '最小化';Start-Sleep -Milliseconds 250}
     $focus=[RoundWindow]::GetForegroundWindow()
     $samples=@();$handles=@();$fired=$null;$cancelled=$false;$dismissed=$false;$closedByUser=$false
     $want=$mode -notin 'disabled','wake'
     $deadline=$due.AddSeconds(2)
     do{
       $h=[RoundWindow]::VisibleWindow($p.Id,$caption);$now=Get-Date
       if($h -ne 0){
         if(!$want -or $dismissed -or ($now -lt $due.AddSeconds(-4.25)) -or $now -gt $due.AddMilliseconds(350)){throw "$mode 不应显示提醒：$now；执行 $due"}
         $currentFocus=[RoundWindow]::GetForegroundWindow()
         # Switching between unrelated apps isn't focus stolen by the simulated reminder.
         if($h -eq $currentFocus -or ($now -lt $due -and $focus -ne $currentFocus -and [RoundWindow]::BelongsTo($currentFocus,$p.Id))){
           throw "$mode 前台焦点变化 $focus -> $currentFocus，主窗口 $main，提醒 $h，按钮 $([RoundWindow]::VisibleWindow($p.Id,'息屏提醒操作'))"
         }
         $focus=$currentFocus
         if(($mode -eq 'tray' -and [RoundWindow]::IsWindowVisible($main)) -or ($mode -eq 'minimized' -and ![RoundWindow]::IsIconic($main)) -or ($mode -eq 'foreground' -and [RoundWindow]::IsIconic($main))){throw "$mode 提醒改变了主窗口状态"}
         $handles+=$h
         try{
           $root=[System.Windows.Automation.AutomationElement]::FromHandle($h)
           $nodes=$root.FindAll([System.Windows.Automation.TreeScope]::Descendants,[System.Windows.Automation.Condition]::TrueCondition)
           foreach($node in $nodes){if($node.Current.Name -match '^还有\s*(\d+)\s*秒即将息屏$'){$samples+=[int]$Matches[1];break}}
           if($mode -eq 'foreground' -and $samples[-1] -eq 3 -and !(Test-Path -LiteralPath (Join-Path $env:SCREENOFF_TEST_DIR '预提醒.png'))){Snap '预提醒.png' $root $h;Write-Verbose -Verbose "提醒预览：$env:SCREENOFF_TEST_DIR\预提醒.png"}
         }catch [System.Windows.Automation.ElementNotAvailableException]{}
         if($mode -eq 'cancel' -and !$cancelled -and $samples.Count){Click '暂停';$cancelled=$true}
         if($mode -eq 'dismiss' -and !$closedByUser -and @($samples | Select-Object -Unique).Count -ge 2){
           DismissOffReminder
           $closedByUser=$true
           $dismissed=$true
         }
       }elseif($handles.Count){$dismissed=$true}
       $row=ReadRows
       if($row.LastDay -eq $due.Date.Ticks -and !$fired){$fired=Get-Date}
       Start-Sleep -Milliseconds 90
     }while((Get-Date) -lt $deadline -and (!($fired -or ($cancelled -and $dismissed)) -or (Get-Date) -lt $due.AddMilliseconds(550)))
     Check ([RoundWindow]::VisibleWindow($p.Id,$caption) -eq 0) "$mode 执行或取消后无残留浮窗"
     if($want){
       $sequence=@($samples | Select-Object -Unique)
       Check ($handles.Count -gt 0 -and @($handles|Select-Object -Unique).Count -eq 1 -and $sequence.Count -ge $(if($cancelled){1}else{2}) -and $samples[0] -le 4 -and $samples[-1] -ge 1 -and ($sequence -join ',') -eq (($sequence|Sort-Object -Descending) -join ',')) "$mode 同一浮窗倒数，提醒不抢焦点，主窗口状态不变"
     }else{Check ($handles.Count -eq 0) "$mode 不出现息屏预提醒"}
     if($mode -eq 'cancel'){Check ($cancelled -and $dismissed -and !$row.On -and !$fired) '暂停正在提醒的计划立即撤窗，到点不执行'}
     else{Check ($fired -and $fired -ge $due -and $fired -lt $due.AddSeconds(1)) "$mode 仍在计划指定的秒执行"}
     if($mode -eq 'dismiss'){Check ($closedByUser -and $row.On -and !$row.SkippedDay -and !$row.SkippedDates) '关闭后不重弹，不跳过本次或暂停后续计划'}
   }
   return
 }
 if($WakeOnly){
   $pick=[System.Windows.Automation.SelectionItemPattern]::Pattern
   $tog=[System.Windows.Automation.TogglePattern]::Pattern
   $forecast=[System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::AutomationIdProperty,'NextScreenOff')
   $later=(Get-Date).AddMinutes(10)
   Check ((El '计划动作：息屏').GetCurrentPattern($pick).Current.IsSelected) '新增计划默认息屏'
   Check (!(El '立即亮屏') -and !(El '倒计时亮屏')) '未新增即时或倒计时亮屏入口'
   SelectOption '计划动作：亮屏'
   SetPlanTime $later
   Click '添加计划'
   Start-Sleep -Milliseconds 350
   $saved=ReadRows
   Check ($saved.Wake -and $saved.Mode -eq 1 -and (El '收起计划列表') -and (El ('计划 '+$later.ToString('HH:mm:ss')+' 每天 亮屏'))) '创建每天定时亮屏，抽屉内标明动作'
   $nextWakeText='下次亮屏 '+$later.ToString($(if($later.Date -eq (Get-Date).Date){'HH:mm:ss'}else{'yyyy-MM-dd HH:mm:ss'}))
   Check ([bool](El $nextWakeText)) '抽屉单独显示下次亮屏时间'
   Check ($r.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$forecast).Current.Name -eq '暂无') '亮屏不计入预计下次息屏'
   SelectOption '计划动作：息屏'
   SetPlanTime $later
   Click '添加计划'
   $conflict=$r.FindAll([System.Windows.Automation.TreeScope]::Descendants,[System.Windows.Automation.Condition]::TrueCondition) | Where-Object { $_.Current.Name -like '*冲突*' }
   Check ($conflict -and @(ReadRows).Count -eq 1 -and (ReadRows).Id -eq $saved.Id) '显示冲突并拒绝相反动作同一时间执行'
   Click '编辑'
   Check ((El '计划动作：亮屏').GetCurrentPattern($pick).Current.IsSelected) '编辑恢复亮屏动作'
   SelectOption '计划动作：息屏'
   Click '保存修改'
   Start-Sleep -Milliseconds 350
   Check (!(ReadRows).Wake -and $r.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$forecast).Current.Name -like '*到点计划') '编辑改为息屏后重新参与预计'
   Act '定时计划总开关' $tog 'Toggle'
   Click '编辑'
   SelectOption '计划动作：亮屏'
   $missed=(Get-Date).AddSeconds(4)
   SetPlanTime $missed
   Click '保存修改'
   while((Get-Date) -lt $missed.AddSeconds(1)){Start-Sleep -Milliseconds 150}
   Check ((ReadRows).Wake -and (ReadRows).LastDay -eq 0) '计划总暂停不会触发到期亮屏'
   Act '定时计划总开关' $tog 'Toggle'
   Click '编辑'
   $due=(Get-Date).AddSeconds(7)
   OpenRule '仅一次'
   $oldDate=[datetime]::new([long](ReadRows).DateTicks)
   if($oldDate.ToString('yyyy-MM') -ne $due.ToString('yyyy-MM')){Click $(if($oldDate -lt $due){'下个月'}else{'上个月'})}
   Click ($due.ToString('yyyy-MM-dd'))
   SetPlanTime $due
   Click '保存修改'
   Check ((ReadRows).Mode -eq 0 -and (ReadRows).On -and (ReadRows).Wake) '保存指定秒数的一次性亮屏'
   Click '暂停'
   Click '启用'
   Check ((ReadRows).On -and (ReadRows).LastDay -eq 0) '未来的一次性亮屏可单独暂停和恢复'
   $deadline=$due.AddSeconds(3)
   while((Get-Date) -lt $deadline -and (ReadRows).On){Start-Sleep -Milliseconds 150}
   for($i=0;$i -lt 15;$i++){
     $matches=$r.FindAll([System.Windows.Automation.TreeScope]::Descendants,[System.Windows.Automation.Condition]::TrueCondition) | Where-Object { $_.Current.Name -like '*测试：已触发亮屏*' }
     if($matches){break};Start-Sleep -Milliseconds 100
   }
   Check ($matches -and !(ReadRows).On -and (ReadRows).LastDay -eq $due.Date.Ticks) '模拟亮屏真实命中且一次性计划自动执行完毕'
   Check (![RoundWindow]::IsIconic($p.MainWindowHandle) -and (El '收起计划列表')) '亮屏不隐藏或收起原有窗口'
   CloseTest
   Launch
   Start-Sleep -Milliseconds 350
   Check (!(ReadRows).On -and (ReadRows).Wake -and (ReadRows).LastDay -eq $due.Date.Ticks) '重启保留已执行状态，不重复执行'
   return
 }
 if($DrawerResizeOnly){
   Add-Type -AssemblyName System.Windows.Forms
   $area=[Windows.Forms.Screen]::FromHandle($p.MainWindowHandle).WorkingArea
   function DragGrip($delta){
     $frame=$r.Current.BoundingRectangle;$g=(El '等比缩放').Current.BoundingRectangle
     $x=[int]($g.Left-$frame.Left+3);$y=[int]($g.Top-$frame.Top+3)
     $down=[IntPtr]($x+65536*$y);$move=[IntPtr](($x+$delta)+65536*($y+$delta))
     [RoundWindow]::SendMessage($p.MainWindowHandle,513,1,$down)|Out-Null
     [RoundWindow]::SendMessage($p.MainWindowHandle,512,1,$move)|Out-Null
     [RoundWindow]::SendMessage($p.MainWindowHandle,514,0,$move)|Out-Null
     Start-Sleep -Milliseconds 200
   }
   foreach($left in @($false,$true)){
     $x=if($left){$area.Right-694}else{$area.Left+4}
     [RoundWindow]::SetWindowPos($p.MainWindowHandle,0,$x,($area.Top+4),690,617,4)|Out-Null
     Click '计划列表'
     Start-Sleep -Milliseconds 350
     $frame=$r.Current.BoundingRectangle
     Check (!(DrawerHost)) '抽屉与主面板同属一个窗口'
     $a=El '立即息屏';$b=El '收起计划列表'
     $startA=$a.Current.BoundingRectangle.Width;$startB=$b.Current.BoundingRectangle.Width
     $gr=(El '等比缩放').Current.BoundingRectangle
     $gx=[int]($gr.Left-$frame.Left+4);$gy=[int]($gr.Top-$frame.Top+4)
     $gx+=$frame.Left;$gy+=$frame.Top
     function PointerAt($delta){$current=$r.Current.BoundingRectangle;[int]($gx+$delta-$current.Left)+65536*[int]($gy+$delta-$current.Top)}
     $down=PointerAt 0
     [RoundWindow]::SendMessage($p.MainWindowHandle,513,1,$down)|Out-Null
     $peak=0;$minWidth=$startA;$samples=0
     function VisibleEdge($offset) {
       $rect=$frame
       $lo=[int][Math]::Max($area.Left,$(if($left){$rect.Left-6}else{$rect.Right-320}))
       $hi=[int][Math]::Min($area.Right-1,$(if($left){$rect.Left+180}else{$rect.Right+6}))
       $bmp=[Drawing.Bitmap]::new(($hi-$lo+1),1);$graphics=[Drawing.Graphics]::FromImage($bmp)
       try{
         $graphics.CopyFromScreen($lo,[int]($rect.Top+$rect.Height*0.47),0,0,$bmp.Size)
         $pixels=@(for($i=0;$i -lt $bmp.Width;$i++){if(($bmp.GetPixel($i,0).ToArgb() -band 0xffffff) -eq 0x282D30){$lo+$i}})
         if(!$pixels.Count){throw '屏幕采样未找到抽屉背景'}
         if($left){$pixels[0]}else{$pixels[-1]}
       }finally{$graphics.Dispose();$bmp.Dispose()}
     }
     $lastEdge=VisibleEdge 0;$lastOffset=0;$lastDirection=0
     foreach($offset in @(-12,-28,-55,-80,-106,-71,-38,-15,-42,-85,-55,-21,0)){
       $xy=PointerAt $offset
       [RoundWindow]::SendMessage($p.MainWindowHandle,512,1,$xy)|Out-Null
       Start-Sleep -Milliseconds 16
       $edge=VisibleEdge $offset
       $direction=[Math]::Sign($offset-$lastOffset)*$(if($left){-1}else{1})
       # At the exact reversal the compositor may still present the last pre-reversal frame.
       if($direction -eq $lastDirection -and ($edge-$lastEdge)*$direction -lt -2){throw "抽屉可见边缘反跳：$lastEdge -> $edge，拖动 $lastOffset -> $offset"}
       $lastEdge=$edge;$lastOffset=$offset;$lastDirection=$direction
       $aw=$a.Current.BoundingRectangle.Width;$bw=$b.Current.BoundingRectangle.Width
       # UI Automation reads are sequential. Discard pairs that straddle a frame.
       if($aw -ne $a.Current.BoundingRectangle.Width){continue}
       $samples++
       $minWidth=[Math]::Min($minWidth,$aw)
       $peak=[Math]::Max($peak,[Math]::Abs($bw-$startB*$aw/$startA))
     }
     [RoundWindow]::SendMessage($p.MainWindowHandle,514,0,(PointerAt 0))|Out-Null
     Check ($samples -ge 6 -and $minWidth -lt $startA-8 -and $peak -lt 2) "按住反复变向时两个窗口的按钮同步缩放 (左侧=$left, 样本=$samples, 差值=$peak)"
     DragGrip -65
     $small=$r.Current.BoundingRectangle
     function MainX($rect){if($left){$rect.Left+$rect.Width*446/1136}else{$rect.Left}}
     Check ([Math]::Abs((MainX $small)-(MainX $frame)) -lt 2 -and $small.Top -eq $frame.Top -and $small.Width -lt $frame.Width-20) "主面板固定原点，抽屉同步缩小 (左侧=$left)"
     DragGrip 1800
     $big=$r.Current.BoundingRectangle
     Check ($big.Width -gt $small.Width -and [Math]::Abs((MainX $big)-(MainX $frame)) -lt 2 -and $big.Bottom -le $area.Bottom+1 -and $big.Right -le $area.Right+1 -and $big.Left -ge $area.Left-1) '放大在工作区边界停止'
     Click '收起计划列表'
     WaitFold
     $closed=$r.Current.BoundingRectangle
     Check ([Math]::Abs($closed.Width-$big.Width*690/1136) -lt 2 -and [Math]::Abs($closed.Left-(MainX $big)) -lt 2) '收起后保留主面板位置及缩放尺寸'
   }
   return
 }
 if($HotKeyOnly){
   $path=Join-Path $env:SCREENOFF_TEST_DIR 'hotkey.txt'
   Click '设置'
   Check ([bool](El '未设置')) '快捷键默认为空'
   Click '录制'
   [RoundWindow]::SetForegroundWindow($p.MainWindowHandle)|Out-Null
   function Stroke($key,$up){[RoundWindow]::keybd_event($key,0,$(if($up){2}else{0}),[UIntPtr]::Zero)}
   function PressCombo {Stroke 17 0;Stroke 18 0;Stroke 134 0}
   function ReleaseCombo {Stroke 134 1;Stroke 18 1;Stroke 17 1}
   try{PressCombo;Start-Sleep -Milliseconds 250}finally{ReleaseCombo}
   Check ((El 'Ctrl + Alt + F23') -and (Get-Content $path) -eq '3:134') '录制并保存'
   Click '完成'
   CloseTest
   Launch
   Click '设置'
   Check ([bool](El 'Ctrl + Alt + F23')) '重启恢复'
   Click '完成'
   try{
     PressCombo;Start-Sleep -Milliseconds 450
     Check (![RoundWindow]::IsIconic($p.MainWindowHandle)) '按住不触发'
     Stroke 134 1;Start-Sleep -Milliseconds 350
     Check (![RoundWindow]::IsIconic($p.MainWindowHandle)) '修饰键未松开不触发'
   }finally{ReleaseCombo}
   Start-Sleep -Milliseconds 550
   Check ([RoundWindow]::IsIconic($p.MainWindowHandle)) '全部松开后模拟息屏'
   CloseTest
   if(![RoundWindow]::RegisterHotKey([IntPtr]::Zero,110,3,134)){throw '测试键未释放'}
   try{Launch;Click '设置';Check ((El '快捷键不可用，请重新设置') -and (Get-Content $path) -eq '3:134') '占用时提示并保留配置'}finally{[RoundWindow]::UnregisterHotKey([IntPtr]::Zero,110)|Out-Null}
   Click '清除'
   Check ((El '未设置') -and !(Test-Path $path)) '清除快捷键'
   return
 }
 Click '分时息屏'
 Check ((El '未设置') -and !(El '保存时段').Current.IsEnabled) '新计划无默认时间且不能直接保存'
 function SetClockPart($name,$v){(El $name).GetCurrentPattern([System.Windows.Automation.RangeValuePattern]::Pattern).SetValue($v)}
 SetClockPart '开始时间时' 22
 SetClockPart '开始时间分' 0
 SetClockPart '结束时间时' 7
 SetClockPart '结束时间分' 0
 SetClockPart '连续无操作时长分' 2
 Click '保存时段'
 Check ((ReadRows).IdleSeconds -eq 120 -and (ReadRows).EndSecond -eq 25200) '跨午夜时段独立保存'
 Start-Sleep -Milliseconds 350
 Click '分时息屏'
 SetClockPart '开始时间时' 6
 SetClockPart '开始时间分' 0
 SetClockPart '结束时间时' 8
 SetClockPart '结束时间分' 0
 Check (!(El '保存时段').Current.IsEnabled) '再次新建不会沿用上次的无操作时长'
 SetClockPart '连续无操作时长分' 5
 Click '保存时段'
 Check ((El '与已有时段冲突：22:00:00 至 次日 07:00:00。请调整时间。') -and @(ReadRows).Count -eq 1) '凌晨冲突保留表单且不写入'
 SetClockPart '开始时间时' 7
 Click '保存时段'
 Check (@(ReadRows).Count -eq 2 -and 300 -in (ReadRows).IdleSeconds) '首尾相接可保存不同空闲时长'
 Click '删除'
 Click '确认删除'
 Click '计划 22:00:00 每天 分时息屏'
 Click '编辑'
 Click '设置时段'
 SetClockPart '连续无操作时长分' 3
 Click '保存时段'
 Check ((ReadRows).IdleSeconds -eq 180) '编辑自身不误报冲突'
 Click '删除'
 Click '确认删除'
 Click '收起计划列表'
 WaitFold
 if($IdleWindowsOnly){
   CloseTest
   $now=Get-Date
   $from=$now.AddMinutes(-5)
   $until=$now.AddMinutes(5)
   $window=@{Id='active';Mode=1;Minute=$from.Hour*60+$from.Minute;Second=0;IdleWindow=$true;On=$true;IdleSeconds=120;EndSecond=$until.Hour*3600+$until.Minute*60;DateTicks=$now.Date.Ticks}
   $paused=$window.Clone();$paused.Id='paused';$paused.On=$false
   [IO.File]::WriteAllText($file,(ConvertTo-Json -InputObject @($window,$paused)))
   $legacy=Join-Path $env:SCREENOFF_TEST_DIR 'idle-seconds.txt'
   [IO.File]::WriteAllText($legacy,'600')
   $hash=(Get-FileHash $file).Hash
   Launch
   Start-Sleep -Milliseconds 450
   $range=$from.ToString('HH:mm')+'–'+$(if($until.Date -gt $from.Date){'次日'})+$until.ToString('HH:mm')
   Check ((El '当前计划') -and (El $range) -and (El '00:02:00')) '分时模式直接显示当前计划时段和阈值'
   $remaining=$r.FindFirst([System.Windows.Automation.TreeScope]::Descendants,[System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::AutomationIdProperty,'IdleWindowRemaining'))
   Start-Sleep -Milliseconds 2100
   Check ([TimeSpan]::Parse($remaining.Current.Name).TotalSeconds -lt 120) '距息屏按实际空闲时间递减'
   [RoundWindow]::mouse_event(1,1,0,0,[UIntPtr]::Zero)
   Start-Sleep -Milliseconds 350
   Check ($remaining.Current.Name -eq '00:02:00') '鼠标输入重置倒数'
   [RoundWindow]::SetWindowPos($p.MainWindowHandle,0,0,0,490,438,6)|Out-Null
   Start-Sleep -Milliseconds 200
   foreach($name in @('当前计划',$range,'无操作时长','距息屏')){
     $bounds=(El $name).Current.BoundingRectangle
     Check ($r.Current.BoundingRectangle.Contains($bounds) -and $bounds.Height -lt 28) "小窗口单行显示：$name"
   }
   Act '启用无操作息屏' ([System.Windows.Automation.TogglePattern]::Pattern) 'Toggle'
   SetClockPart '无操作分钟' 3
   Start-Sleep -Milliseconds 500
   Check ([bool](El '手动优先 · 无操作时长')) '手动接管'
   CloseTest
   Launch
   Start-Sleep -Milliseconds 450
   Check ((El '手动优先 · 无操作时长') -and (El '00:03:00')) '重启保留手动优先和独立时长'
   Act '启用无操作息屏' ([System.Windows.Automation.TogglePattern]::Pattern) 'Toggle'
   Start-Sleep -Milliseconds 300
   $manualReadout=El '00:03:00'
   Check ((El '当前计划') -and (El '00:02:00') -and (!$manualReadout -or $manualReadout.Current.IsOffscreen)) '关闭手动后恢复分时且不显示手动时长'
   Act '定时计划总开关' ([System.Windows.Automation.TogglePattern]::Pattern) 'Toggle'
   Start-Sleep -Milliseconds 300
   Check ((El '分时计划已暂停') -and (El '距息屏').Current.IsOffscreen) '暂停不显示过期倒数'
   Check ((Get-FileHash $file).Hash -eq $hash) '切换不改写任何分时计划'
   return
 }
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
 Check ($idleControl.Current.ToggleState -eq 'Off' -and (El '当前无生效计划')) '默认关闭且无生效计划'
 CloseTest
 [IO.Directory]::CreateDirectory($env:SCREENOFF_TEST_DIR)|Out-Null
 [IO.File]::WriteAllText((Join-Path $env:SCREENOFF_TEST_DIR 'idle-minutes.txt'),'4')
 Launch
 $idleControl=(El '启用无操作息屏').GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
 $idleSlider=(El '无操作分钟').GetCurrentPattern([System.Windows.Automation.RangeValuePattern]::Pattern)
 Check ($idleControl.Current.ToggleState -eq 'On' -and (El '00:04:00')) '旧设置保留为已开启的四分钟'
 $idleSlider.SetValue(0)
 Check ($idleControl.Current.ToggleState -eq 'Off') '零时长退出手动模式'
 $idleControl.Toggle()
 Start-Sleep -Milliseconds 200
 (El '无操作小时').GetCurrentPattern([System.Windows.Automation.RangeValuePattern]::Pattern).SetValue(1)
 (El '无操作秒').GetCurrentPattern([System.Windows.Automation.RangeValuePattern]::Pattern).SetValue(15)
 $idleSlider.SetValue(1)
 Start-Sleep -Milliseconds 600
 Check ((El '01:01:15') -and (Get-Content (Join-Path $env:SCREENOFF_TEST_DIR 'manual-idle-seconds.txt')) -eq '3675') '时分秒显示与保存一致'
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
 ClickAt '息屏助手设置'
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
 Launch -ExpectMinimized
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
    $weeks=[int][Math]::Ceiling(((([int]$month.DayOfWeek+6)%7)+[DateTime]::DaysInMonth($month.Year,$month.Month))/7)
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
 $extension=$wide.Width-$compact.Width
 function CheckDrawerDialog {
   Click '删除'
   $hostRect=$r.Current.BoundingRectangle
   $foldRect=(El '收起计划列表').Current.BoundingRectangle
   if($foldRect.Left -gt (El '立即息屏').Current.BoundingRectangle.Left){$hostRect.X=$hostRect.Right-$extension}
   $hostRect.Width=$extension
   Check ($hostRect.Contains((El '确认删除').Current.BoundingRectangle) -and $hostRect.Contains((El '取消').Current.BoundingRectangle)) '确认及取消均位于当前计划抽屉内'
   Click '取消'
   Check (!(El '确认删除') -and @(ReadRows).Count -eq 25) '取消后保留列表'
 }
 CheckDrawerDialog
 $drawerX=(El '收起计划列表').Current.BoundingRectangle.Left
 Check ($extension -gt 200 -and $after.Equals($before) -and $drawerX -ge $compact.Right -and (El '添加计划').Current.IsEnabled) "向右展开时主面板保持原位"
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
   Check ($mid -lt $right -and $titleButton.Current.BoundingRectangle.Equals($titleRect)) '空间充足时仅抽屉滑动，主面板和标题按钮保持原位'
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
   if($leftFits){Check ([Math]::Abs($titleButton.Current.BoundingRectangle.Left-$original.Left) -le 1) '左抽屉收起时主面板保持原位'}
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
