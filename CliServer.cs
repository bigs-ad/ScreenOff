using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Windows.Threading;
using Microsoft.Win32.SafeHandles;

internal sealed partial class RoundApp
{
    [DllImport("kernel32.dll")]
    static extern bool GetNamedPipeClientSessionId(SafePipeHandle pipe,out uint session);

    void StartCli()
    {
        var worker=new Thread(ListenForCommands){Name="ScreenOff CLI",IsBackground=true};
        worker.Start();
    }

    void ListenForCommands()
    {
        try {
            var security=new PipeSecurity();
            security.SetAccessRuleProtection(true,false);
            security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid,null),
                PipeAccessRights.FullControl,AccessControlType.Deny));
            using(var user=WindowsIdentity.GetCurrent())
                security.AddAccessRule(new PipeAccessRule(user.User,PipeAccessRights.FullControl,AccessControlType.Allow));
            int session;
            using(var process=Process.GetCurrentProcess())session=process.SessionId;
            string name=CliProtocol.PipeName(simulation);
            while(!win.Dispatcher.HasShutdownStarted){
                using(var pipe=new NamedPipeServerStream(name,PipeDirection.InOut,1,PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous,4096,4096,security)){
                    pipe.WaitForConnection();
                    try {
                        uint client;
                        if(!GetNamedPipeClientSessionId(pipe.SafePipeHandle,out client)||client!=session)continue;
                        string raw=CliProtocol.Read(pipe,CliProtocol.MaxRequest,1500);
                        string response;
                        CliRequest command=null;
                        try { command=new CliRequest(raw.Split('\0'));response=DispatchCli(command); }
                        catch(CliError e){response=CliProtocol.Reply(command,simulation,null,null,e);}
                        CliProtocol.Send(pipe,response,CliProtocol.MaxReply);
                    } catch(IOException){} catch(TimeoutException){} catch(AggregateException){}
                    catch(Exception ex){RunMonitor.Log("CLI 请求失败："+ex.GetType().Name);}
                }
            }
        } catch(Exception ex){
            // The desktop app and the timers must stay usable even if IPC is unavailable.
            RunMonitor.Log("CLI 监听停止："+ex.GetType().Name);
        }
    }

    string DispatchCli(CliRequest command)
    {
        // Never queue a write indefinitely behind a blocked window. Once execution has
        // started it cannot be rolled back safely: return an indeterminate result instead.
        var op=win.Dispatcher.BeginInvoke(DispatcherPriority.Normal,new Func<string>(()=>HandleCli(command)));
        var status=op.Wait(TimeSpan.FromSeconds(2));
        if(status==DispatcherOperationStatus.Completed)return (string)op.Result;
        if(status==DispatcherOperationStatus.Aborted||op.Abort())
            throw new CliError("主窗口正忙，请稍后再试。","busy",5);
        if(op.Wait(TimeSpan.FromSeconds(2))==DispatcherOperationStatus.Completed)return (string)op.Result;
        throw new CliError("尚未确认结果，请先查询状态，不要重复写入。","result_unknown",7);
    }

    string HandleCli(CliRequest command)
    {
        try {
            if(closing)throw new CliError("息屏助手正在退出。","unavailable",3);
            object data=ExecuteCli(command,DateTime.Now);
            if(command.Apply)RunMonitor.Log("CLI 已执行："+command.Command);
            var response=CliProtocol.Reply(command,simulation,planRevision,data);
            if(CliProtocol.Utf8.GetByteCount(response)>CliProtocol.MaxReply)
                throw new CliError("结果过长，请缩小查询范围。","response_too_large",6);
            return response;
        } catch(CliError e){
            return CliProtocol.Reply(command,simulation,planRevision,null,e);
        } catch(Exception ex){
            RunMonitor.Log("CLI "+command.Command+" 失败："+ex.GetType().Name);
            var error=command.Apply
                ?new CliError("请查询当前状态以确认执行结果。","result_unknown",7)
                :new CliError("无法处理请求，请检查运行日志。","operation_failed",6);
            return CliProtocol.Reply(command,simulation,planRevision,null,error);
        }
    }
}
