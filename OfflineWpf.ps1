# For the isolated Windows PowerShell STA worker only. No window, hotkeys or live user settings.
if (!$Worker -or $PSVersionTable.PSEdition -ne 'Desktop') { throw '请从对应的验证脚本运行' }
Add-Type -AssemblyName PresentationFramework,PresentationCore,WindowsBase,System.Windows.Forms,System.Web.Extensions,UIAutomationProvider,UIAutomationTypes
$asm = [Reflection.Assembly]::LoadFrom((Join-Path $PSScriptRoot 'dist/息屏助手.exe'))
$type = $asm.GetType('RoundApp',$true)
$binding = [Reflection.BindingFlags]'Instance,NonPublic,Public'
function Field($obj,$key) { return ,$obj.GetType().GetField($key,$binding).GetValue($obj) }
function SetField($obj,$key,$value) { $obj.GetType().GetField($key,$binding).SetValue($obj,$value) }
function InvokePart($obj,$name,[object[]]$params=@()) { return ,$obj.GetType().GetMethod($name,$binding).Invoke($obj,$params) }
function Check($ok,$label) {
    if (!$ok) { throw $label }
    Write-Host "通过: $label"
}

$testRoot = Join-Path $env:TEMP ('ScreenOff-NoDesktop-' + [guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $testRoot
$env:SCREENOFF_TEST_DIR = $testRoot
$file = Join-Path $testRoot 'plans.json'
$application = [Windows.Application]::new()
$application.ShutdownMode = 'OnExplicitShutdown'
$asm.GetType('RunMonitor').GetMethod('Begin').Invoke($null,[object[]]@($true,$false,0,$false))

function EnsureQuiet {
    if (!(Field $view 'simulation') -or (Field $view 'folder') -ne $testRoot -or (Field $view 'tick').IsEnabled -or
        (Field $view 'tray').Visible -or [Windows.Interop.WindowInteropHelper]::new($win).Handle -ne [IntPtr]::Zero -or
        (Field (Field $view 'noticeToast') 'window')) { throw '必须在隔离目录内无窗口运行' }
}
function Layout {
    $win.Content.Measure([Windows.Size]::new(1136,617))
    $win.Content.Arrange([Windows.Rect]::new(0,0,1136,617))
    $win.Content.UpdateLayout()
    EnsureQuiet
}
function OpenView {
    $view = [Activator]::CreateInstance($type,$true)
    $null = InvokePart $view Build @($true)
    (Field $view 'tick').Stop()
    SetField $view 'protectFullscreen' $false
    SetField $view 'reminderEnabled' $false
    $win = Field $view 'win'
    EnsureQuiet
    # Attach the drawer directly; the native open animation requires a desktop window.
    $drawer = Field $view 'drawer'
    $drawer.Width = 446
    (Field $view 'drawerSurface').Margin = [Windows.Thickness]::new(8,0,0,0)
    [Windows.Controls.Canvas]::SetLeft((Field $view 'drawerContent'),[double]::NaN)
    [Windows.Controls.Canvas]::SetRight((Field $view 'drawerContent'),14)
    $null = (Field $view 'workspace').Children.Add($drawer)
    $null = InvokePart $view Render
    Layout
}
function Act($control,$pattern,$interface,$method,[object[]]$values=@()) {
    $peer = [Windows.Automation.Peers.UIElementAutomationPeer]::CreatePeerForElement($control)
    $provider = $peer.GetPattern([Windows.Automation.Peers.PatternInterface]$pattern)
    $null = $interface.GetMethod($method).Invoke($provider,$values)
    $null = $control.Dispatcher.Invoke([Windows.Threading.DispatcherPriority]::ApplicationIdle,[Action]{})
    Layout
}
function Press($button) { Act $button Invoke ([Windows.Automation.Provider.IInvokeProvider]) Invoke }
function Request([string[]]$arguments) {
    $request = [Activator]::CreateInstance($asm.GetType('CliRequest'),$binding,$null,[object[]]@(,$arguments),$null)
    $response = InvokePart $view HandleCli @($request)
    $reply = ConvertFrom-Json -InputObject $response.Substring(1)
    if (!$reply.simulation) { throw '非模拟实例' }
    return $reply
}
