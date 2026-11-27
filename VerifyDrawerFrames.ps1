param([Parameter(Mandatory)][string]$Executable)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,System.Windows.Forms,System.Drawing
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class FrameWindow {
 [DllImport("user32")] public static extern bool SetWindowPos(IntPtr h,IntPtr z,int x,int y,int w,int ht,uint flags);
 [DllImport("user32")] public static extern IntPtr GetDC(IntPtr h);
 [DllImport("user32")] public static extern int ReleaseDC(IntPtr h,IntPtr dc);
 [DllImport("gdi32")] public static extern bool BitBlt(IntPtr d,int x,int y,int w,int h,IntPtr s,int sx,int sy,uint op);
}
'@
$env:SCREENOFF_TEST_DIR=Join-Path $env:TEMP ("DrawerFrames-"+[guid]::NewGuid())
$p=Start-Process $Executable '--simulate' -PassThru
try{
 for($i=0;$i -lt 50;$i++){Start-Sleep -Milliseconds 100;$p.Refresh();if($p.MainWindowHandle -ne 0){break}}
 $r=[System.Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle)
 $toggle=$r.FindFirst([System.Windows.Automation.TreeScope]::Descendants,[System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::NameProperty,'计划列表')).GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
 $area=[Windows.Forms.Screen]::FromHandle($p.MainWindowHandle).WorkingArea
 $frame=$r.Current.BoundingRectangle
 $bmp=[Drawing.Bitmap]::new(160,260)
 $g=[Drawing.Graphics]::FromImage($bmp)
 foreach($x in ($area.Left+2),([int]($area.Right-$frame.Width-2))){
   [FrameWindow]::SetWindowPos($p.MainWindowHandle,-1,$x,[int]$frame.Top,0,0,1)|Out-Null
   $r.SetFocus()
   Start-Sleep -Milliseconds 350
   function Sample {
     $dc=[FrameWindow]::GetDC([IntPtr]::Zero);$dest=$g.GetHdc()
     try{if(![FrameWindow]::BitBlt($dest,0,0,160,260,$dc,$x+16,([int]$frame.Top+16),0x40cc0020)){throw '屏幕采样失败'}}
     finally{$g.ReleaseHdc($dest);[FrameWindow]::ReleaseDC([IntPtr]::Zero,$dc)|Out-Null}
     foreach($j in 0..19){foreach($k in 0..11){$bmp.GetPixel($k*13,$j*13).ToArgb()}}
   }
   $panel=[Drawing.Color]::FromArgb(40,45,48).ToArgb()
   for($i=0;$i -lt 30;$i++){$ref=@(Sample);if(@($ref -eq $panel).Count -gt 60){break};Start-Sleep -Milliseconds 50}
   if(@($ref -eq $panel).Count -le 60){throw '主面板不在采样区前景，无法判断闪烁'}
   "baseline: window=$($r.Current.BoundingRectangle) common=$((($ref|Group-Object|Sort-Object Count -Descending)[0]).Name)"
   if(@($ref|Sort-Object -Unique).Count -lt 3){throw '屏幕采样区未显示主面板'}
   foreach($phase in 'open','close','open','close'){
     $toggle.Invoke()
     $clock=[Diagnostics.Stopwatch]::StartNew();$count=0;$peak=0;$late=0
     do{
       $pixels=@(Sample);$diff=0
       for($j=0;$j -lt $ref.Count;$j++){if($pixels[$j] -ne $ref[$j]){$diff++}}
       $peak=[Math]::Max($diff,$peak)
       if($clock.ElapsedMilliseconds -ge 160){$late=[Math]::Max($diff,$late)}
       $count++
     }while($clock.ElapsedMilliseconds -lt 420)
     "x=$x phase=$phase samples=$count peakChanged=$peak/240 endChanged=$late/240 last=$diff"
   }
 }
}finally{if($g){$g.Dispose();$bmp.Dispose()};if(!$p.HasExited){$p.CloseMainWindow()|Out-Null;if(!$p.WaitForExit(3000)){$p.Kill()}}}
