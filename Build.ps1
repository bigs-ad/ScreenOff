$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    $fx = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319'
    if (!(Test-Path "$fx/csc.exe")) { $fx = Join-Path $env:WINDIR 'Microsoft.NET/Framework/v4.0.30319' }
    $w = Join-Path $fx 'WPF'
    New-Item -ItemType Directory -Force dist | Out-Null
    & "$fx/csc.exe" /nologo /target:winexe /codepage:65001 /win32icon:ScreenOff.ico /resource:ScreenOff.ico,ScreenOff.ico /resource:Round.xaml,Round.xaml /resource:Lucide-LICENSE.txt,Lucide-LICENSE.txt /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll /r:System.Drawing.dll /r:System.Xaml.dll "/r:$w/WindowsBase.dll" "/r:$w/PresentationFramework.dll" "/r:$w/PresentationCore.dll" "/r:$w/UIAutomationTypes.dll" '/out:dist/息屏助手.exe' RoundApp.cs NextOff.cs PlanDrawer.cs PlanTimeline.cs ScreenPlan.cs ContinuousBorder.cs ScheduledOffToast.cs NoticeStack.cs RunMonitor.cs CliProtocol.cs CliServer.cs CliCommands.cs
    if ($LASTEXITCODE -ne 0) { throw "csc failed: $LASTEXITCODE" }
    & "$fx/csc.exe" /nologo /target:exe /codepage:65001 /win32icon:ScreenOff.ico /r:System.Web.Extensions.dll '/out:dist/ScreenOff.Cli.exe' CliClient.cs CliProtocol.cs
    if ($LASTEXITCODE -ne 0) { throw "CLI build failed: $LASTEXITCODE" }
} finally { Pop-Location }
