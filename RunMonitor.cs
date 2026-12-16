using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;

internal static class RunMonitor
{
    static readonly string Exe = Assembly.GetExecutingAssembly().Location;
    static readonly int Pid = Process.GetCurrentProcess().Id;
    static readonly object LogLock = new object();
    static string logPath;
    static EventWaitHandle stopping, systemClose;
    static bool sessionEnding;
    const int MaxRetries = 3;
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);
    [DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(IntPtr process, out uint code);
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode, ExactSpelling=true)]
    static extern int RegisterApplicationRestart(string arguments, uint flags);

    public static string Folder(bool test)
    {
        string isolated = Environment.GetEnvironmentVariable("SCREENOFF_TEST_DIR");
        if (test && !String.IsNullOrEmpty(isolated)) return isolated;
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                            test ? "ScreenOff.Simulation" : "ScreenOff");
    }

    public static void Log(string message)
    {
        lock (LogLock) {
            try {
                Directory.CreateDirectory(Path.GetDirectoryName(logPath));
                if (File.Exists(logPath) && new FileInfo(logPath).Length >= 1024 * 1024) {
                    File.Delete(logPath + ".old");
                    File.Move(logPath, logPath + ".old");
                }
                File.AppendAllText(logPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") +
                    " [" + Pid + "] " + message + Environment.NewLine);
            } catch (IOException) {} catch (UnauthorizedAccessException) {}
        }
    }

    static void Error(string context, Exception ex)
    {
        var cause = ex.GetBaseException();
        Log(context + " " + cause.GetType().FullName + " " + cause.Message + " " + cause.StackTrace);
    }

    static void Start(string args)
    {
        using (var child = Process.Start(new ProcessStartInfo(Exe, args) {
            UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(Exe)
        })) {}
    }

    public static void Begin(bool test, bool protect, int attempt, bool afterUpdate)
    {
        logPath = Path.Combine(Folder(test), "runtime.log");
        Log(afterUpdate ? "系统维护后恢复启动" : attempt == 0 ? "程序启动" : "异常后恢复启动，次数 " + attempt);
        AppDomain.CurrentDomain.UnhandledException += (s,e) => {
            var ex = e.ExceptionObject as Exception;
            if (ex != null) Error("未处理异常", ex);
        };
        if (!protect) return;
        // Ask Restart Manager for patch recovery only, including when the helper is closed too.
        if (!test) {
            const uint noCrash = 1, noHang = 2, noReboot = 8;
            int hr = RegisterApplicationRestart("--recover 1 --maintenance", noCrash | noHang | noReboot);
            if (hr != 0) Log("系统更新恢复注册失败：0x" + hr.ToString("X8"));
        }
        try {
            string key = Guid.NewGuid().ToString("N");
            stopping = new EventWaitHandle(false, EventResetMode.ManualReset, @"Local\ScreenOff.Stop." + key);
            systemClose = new EventWaitHandle(false, EventResetMode.ManualReset, @"Local\ScreenOff.SystemClose." + key);
            Start("--watch " + Pid + " " + key + " " + attempt + (test ? " --simulate" : ""));
        } catch (Exception ex) { Error("无法启动退出保护", ex); }
    }

    public static void SessionEnding(bool logoff)
    {
        sessionEnding = true;
        if (logoff) Stop("系统注销，不恢复");
        else {
            if (systemClose != null) systemClose.Set();
            Log("收到系统关闭通知，等待确认会话状态");
        }
    }

    public static void WindowClosed()
    {
        if (!sessionEnding) Stop("主窗口正常关闭");
    }

    public static void Stop(string reason)
    {
        if (stopping != null) stopping.Set();
        Log(reason);
    }

    // The helper waits on the original process handle, never on a reusable PID alone.
    public static void Watch(string[] args, bool test)
    {
        int pid, attempt; Guid key;
        if (args.Length < 4 || !Int32.TryParse(args[1], out pid) ||
            !Guid.TryParseExact(args[2], "N", out key) || !Int32.TryParse(args[3], out attempt)) return;
        logPath = Path.Combine(Folder(test), "runtime.log");
        try {
            using (var stop = EventWaitHandle.OpenExisting(@"Local\ScreenOff.Stop." + key.ToString("N")))
            using (var system = EventWaitHandle.OpenExisting(@"Local\ScreenOff.SystemClose." + key.ToString("N")))
            using (var parent = Process.GetProcessById(pid)) {
                if (!String.Equals(parent.MainModule.FileName, Exe, StringComparison.OrdinalIgnoreCase)) return;
                var handle = parent.Handle;
                var uptime = Stopwatch.StartNew();
                Log("退出保护已启动，监测进程 " + pid);
                parent.WaitForExit();
                if (stop.WaitOne(0)) return;
                bool maintenance = system.WaitOne(0);
                if (maintenance) Log("主程序因系统通知关闭，等待维护结束");
                else {
                    uint code;
                    Log("进程异常结束 " + pid + "，退出码 " +
                        (GetExitCodeProcess(handle,out code) ? "0x" + code.ToString("X8") : "未知"));
                }
                if (uptime.Elapsed.TotalMinutes >= 2) attempt = 0;
                if (attempt >= MaxRetries) { Log("连续异常，停止自动恢复"); return; }
                Thread.Sleep((maintenance ? 6000 : 1500) * (1 << attempt));
                if (GetSystemMetrics(0x2000) != 0) { Log("系统正在关机或注销，不恢复"); return; }
                Start("--recover " + (attempt + 1) + (test ? " --simulate --test-monitor" : "") +
                    (maintenance ? " --maintenance" : ""));
            }
        } catch (Exception ex) { Error("退出保护失败", ex); }
    }
}
