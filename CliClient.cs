using System;
using System.IO.Pipes;
using System.Linq;
using System.Security.Principal;
using System.Text;

internal static class CliClient
{
    static object Help()
    {
        return new {
            name="ScreenOff.Cli.exe",version=CliProtocol.Version,
            usage="ScreenOff.Cli.exe [--simulate] COMMAND [OPTIONS] [--apply]",
            types=new {off="到点息屏",wake="定时亮屏",notify="仅提醒",window="分时无操作息屏"},
            rules=new[]{
                "默认预览，明确要求执行才加 --apply。计划写入可加 --if-revision REV 避免覆盖其他改动。",
                "只操作已运行的当前用户实例；--simulate 必须放在最前，仅连接隔离测试实例。",
                "使用本机时间 HH:mm[:ss]。日期 yyyy-MM-dd。星期 1 到 7 代表周一到周日，逗号分隔。",
                "先用 plans list 查完整 ID；有多个候选时请用户确认，不按列表位置操作。",
                "一次性必须给 --date，每周必须给 --days。window 必须给 --end 和 --idle-seconds，时段可跨午夜，不能重叠。",
                "仅 notify 支持 --message，选填，最多 60 字。更新时省略则保留，传空字符串则清除。",
                "plans skip / unskip 只跳过或恢复指定日期的一条计划，不改变启停状态。跨午夜时段用开始日期。用 skippedDates 核对。",
                "倒计时 1 至 5187599 秒。手动无操作 1 至 89999 秒，开启时分时计划让位，关闭后恢复。",
                "off 会取消独立倒计时并最小化。只支持定时亮屏。skip 只在到点息屏提醒期间有效，可用 status 的 data.skipDue 校验。",
                "执行后按 ID 或 status 回读。结果未知时不要重复执行。"
            },
            commands=new[]{
                "status",
                "plans list [--type off|wake|notify|window] [--at HH:mm:ss] [--on yyyy-MM-dd]",
                "plans get --id ID",
                "plans add --type off|wake|notify|window --at HH:mm:ss --repeat daily|weekly|once [--days 1,2,3,4,5 | --date yyyy-MM-dd] [--end HH:mm:ss --idle-seconds N] [--message TEXT]",
                "plans update --id ID [仅指定需要修改的新增参数]",
                "plans skip|unskip --id ID --date yyyy-MM-dd",
                "plans pause|resume|delete --id ID",
                "schedule on|off","countdown start --seconds N","countdown cancel",
                "idle on --seconds N","idle off","off","skip [--due yyyy-MM-ddTHH:mm:ss]"
            },
            examples=new[]{
                "plans add --type notify --at 15:30 --repeat weekly --days 1,2,3,4,5 --message \"起身活动一下\"",
                "plans skip --id ID --date 2026-12-26",
                "plans add --type window --at 12:00 --end 13:30 --idle-seconds 120 --repeat daily",
                "plans list --type off --at 18:00:15","countdown start --seconds 900"
            },
            exitCodes=new[]{"0 成功","2 参数错误","3 未连接","4 未找到","5 冲突或正忙","6 操作失败","7 结果未知"}
        };
    }

    static int Main(string[] args)
    {
        Console.OutputEncoding=new UTF8Encoding(false);
        bool simulation=args.Length>0&&args[0]=="--simulate";
        if(simulation)args=args.Skip(1).ToArray();
        string response;
        CliRequest request=null;
        bool sent=false;
        try {
            if(args.Length==0||(args.Length==1&&(args[0]=="help"||args[0]=="--help")))
                response=CliProtocol.Reply(null,simulation,null,Help());
            else {
                request=new CliRequest(args);
                string input=String.Join("\0",args);
                if(CliProtocol.Utf8.GetByteCount(input)>CliProtocol.MaxRequest)throw new CliError("命令过长。");
                using(var pipe=new NamedPipeClientStream(".",CliProtocol.PipeName(simulation),PipeDirection.InOut,
                    PipeOptions.Asynchronous,TokenImpersonationLevel.Identification)){
                    pipe.Connect(1800);
                    sent=true;
                    CliProtocol.Send(pipe,input,CliProtocol.MaxRequest);
                    response=CliProtocol.Read(pipe,CliProtocol.MaxReply,6000);
                    if(response.Length<3||response[0]<'0'||response[0]>'7'||response[1]!='{')throw new FormatException();
                }
            }
        } catch(CliError e){
            response=CliProtocol.Reply(request,simulation,null,null,e);
        } catch(Exception){
            var error=sent?new CliError("未收到完整响应，请先查询状态，不要直接重试写入。","result_unknown",7):
                new CliError(simulation?"未连接到模拟实例。":"无法连接息屏助手，请确认同一用户会话下的新版主程序正在运行。","unavailable",3);
            response=CliProtocol.Reply(request,simulation,null,null,error);
        }
        Console.WriteLine(response.Substring(1));
        return response[0]-'0';
    }
}
