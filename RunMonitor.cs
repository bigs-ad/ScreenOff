using System;
using System.Diagnostics;
using System.IO;
using System.IO.MemoryMappedFiles;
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
    static MemoryMappedFile pulseFile;
    static MemoryMappedViewAccessor pulse;
    const string PulseName = @"Local\ScreenOff.Pulse.";
    const int PulseSize = 12;
    enum Stage { Startup, Idle, Plans, Reminder, Waiting, Test }
    [DllImport("kernel32.dll")] static extern int GetCurrentThreadId();
    [DllImport("dbghelp.dll", SetLastError=true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern bool MiniDumpWriteDump(IntPtr process, int pid, Microsoft.Win32.SafeHandles.SafeFileHandle file,
        uint flags, IntPtr exception, IntPtr streams, IntPtr callback);
    static bool sessionEnding;
    static string marker;
    const int MaxRetries = 3;
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);
    [DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(IntPtr process, out uint code);
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode, ExactSpelling=true)]
    static extern int RegisterApplicationRestart(string arguments, uint flags);
    [DllImport("advapi32.dll")]
    static extern bool GetTokenInformation(IntPtr token, int kind, byte[] data, int size, out int length);

    // TOKEN_STATISTICS starts with TokenId and AuthenticationId (two LUIDs).
    // Pair the logon with the session and executable so a different installation cannot revive it.
    static string LoginMarker(bool test)
    {
        var data = new byte[128];
        int length;
        using (var identity = System.Security.Principal.WindowsIdentity.GetCurrent()) {
            if (!GetTokenInformation(identity.Token, 10, data, data.Length, out length)) return null;
        }
        return Path.Combine(Folder(test), "running-" + Process.GetCurrentProcess().SessionId +
            "-" + BitConverter.ToInt64(data, 8).ToString("X") + ".flag");
    }

    public static bool CanRecover(bool test)
    {
        if (GetSystemMetrics(0x2000) != 0) return false;
        try {
            string path = LoginMarker(test);
            return File.Exists(path) && String.Equals(File.ReadAllText(path), Exe, StringComparison.OrdinalIgnoreCase);
        } catch (IOException) { return false; } catch (UnauthorizedAccessException) { return false; }
    }

    static void Disarm(string path)
    {
        if (path == null) return;
        try { File.Delete(path); }
        catch (Exception ex) { Error("清除恢复标记失败", ex); }
    }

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
        try {
            marker = LoginMarker(test);
            if (marker == null) Log("无法识别登录会话，计划任务恢复不可用");
            else if (attempt == 0) File.WriteAllText(marker, Exe);
        } catch (Exception ex) { Error("写入恢复标记失败", ex); }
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
            try {
                pulseFile = MemoryMappedFile.CreateNew(PulseName + key, PulseSize);
                pulse = pulseFile.CreateViewAccessor();
                pulse.Write(0, GetCurrentThreadId());
            } catch (Exception ex) { pulse = null; Error("启用界面诊断失败", ex); }
            Start("--watch " + Pid + " " + key + " " + attempt + (test ? " --simulate" : ""));
        } catch (Exception ex) { Error("无法启动退出保护", ex); }
    }

    public static void UiTick(Action idle, Action plans, Action reminder)
    {
        if (pulse != null) {
            pulse.Write(4, Environment.TickCount);
            pulse.Write(8, (int)Stage.Idle);
        }
        idle();
        if (pulse != null) pulse.Write(8, (int)Stage.Plans);
        plans();
        if (pulse != null) pulse.Write(8, (int)Stage.Reminder);
        reminder();
        if (pulse != null) pulse.Write(8, (int)Stage.Waiting);
    }

    public static void SimulateHang()
    {
        if (pulse != null) pulse.Write(8, (int)Stage.Test);
        Thread.Sleep(12000);
    }

    static void Capture(Process parent, bool test)
    {
        string dir = Path.Combine(Folder(test), "Diagnostics");
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, "hang-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + "-" + parent.Id + ".dmp");
        parent.Refresh();
        Log("诊断状态：线程数 " + parent.Threads.Count + "，工作集 " + parent.WorkingSet64 +
            " 字节，CPU 累计 " + parent.TotalProcessorTime);
        // MiniDumpNormal captures thread stacks, not the full process heap.
        using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
            if (!MiniDumpWriteDump(parent.Handle, parent.Id, file.SafeFileHandle, 0, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero)) {
                int error = Marshal.GetLastWin32Error();
                file.Close();
                File.Delete(path);
                throw new System.ComponentModel.Win32Exception(error);
            }
        }
        Log("线程快照已保存：" + path);
        var files = Directory.GetFiles(dir, "hang-*.dmp");
        Array.Sort(files, StringComparer.Ordinal);
        for (int i = 0; i < files.Length - 3; i++) File.Delete(files[i]);
    }

    static void Diagnose(Process parent, string key, bool test)
    {
        try {
            using (var map = MemoryMappedFile.OpenExisting(PulseName + key, MemoryMappedFileRights.Read))
            using (var state = map.CreateViewAccessor(0, PulseSize, MemoryMappedFileAccess.Read)) {
                int last = state.ReadInt32(4), missed = 0;
                // Count missed samples, not elapsed wall time across sleep or hibernation.
                while (!parent.WaitForExit(1000)) {
                    int current = state.ReadInt32(4);
                    if (current != last) {
                        if (missed >= 8) Log("界面已恢复响应，连续未响应采样 " + missed + " 次");
                        last = current;
                        missed = 0;
                    } else if (++missed == 8) {
                        Log("界面无响应，进程 " + parent.Id + "，UI 线程 " + state.ReadInt32(0) +
                            "，最后阶段 " + (Stage)state.ReadInt32(8));
                        try { Capture(parent, test); }
                        catch (Exception ex) { Error("线程快照失败", ex); }
                    }
                }
            }
        } catch (Exception ex) { Error("界面诊断不可用", ex); }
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
        Disarm(marker);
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
                // Keep recovery independent even if the dump writer itself blocks.
                var diagnostic = new Thread(() => Diagnose(parent, key.ToString("N"), test));
                diagnostic.IsBackground = true;
                diagnostic.Start();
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
                if (attempt >= MaxRetries) { Disarm(LoginMarker(test)); Log("连续异常，停止自动恢复"); return; }
                Thread.Sleep((maintenance ? 6000 : 1500) * (1 << attempt));
                if (GetSystemMetrics(0x2000) != 0) { Log("系统正在关机或注销，不恢复"); return; }
                Start("--recover " + (attempt + 1) + (test ? " --simulate --test-monitor" : "") +
                    (maintenance ? " --maintenance" : ""));
            }
        } catch (Exception ex) { Error("退出保护失败", ex); }
    }
}
