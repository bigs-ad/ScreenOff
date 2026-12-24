using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Security.Principal;
using System.Text;
using System.Web.Script.Serialization;

internal sealed class CliError : Exception
{
    internal readonly string Code;
    internal readonly int Exit;
    internal readonly object Details;
    internal CliError(string message,string code="invalid_argument",int exit=2,object details=null) : base(message)
    {
        Code=code; Exit=exit; Details=details;
    }
}

internal sealed class CliRequest
{
    internal readonly string Command;
    internal readonly bool Apply, Write;
    readonly Dictionary<string,string> options=new Dictionary<string,string>();
    internal string this[string key] { get { string v;return options.TryGetValue(key,out v)?v:null; } }

    internal string Require(string key)
    {
        if(this[key]==null)throw new CliError("缺少参数 --"+key);
        return this[key];
    }

    internal CliRequest(string[] args)
    {
        int i=0;
        while(i<args.Length&&!args[i].StartsWith("--",StringComparison.Ordinal))i++;
        Command=String.Join(" ",args.Take(i));
        if(i<1||i>2||args.Take(i).Any(s=>s.Contains(" ")))throw new CliError("请使用 help 查看命令格式。");
        string allowed;
        switch(Command){
            case "status":allowed="";break;
            case "plans list":allowed="type at on";break;
            case "plans get":allowed="id";break;
            case "plans add":allowed="type at repeat date days end idle-seconds message";Write=true;break;
            case "plans update":allowed="id type at repeat date days end idle-seconds message";Write=true;break;
            case "plans skip":case "plans unskip":allowed="id date";Write=true;break;
            case "plans pause":case "plans resume":case "plans delete":allowed="id";Write=true;break;
            case "schedule on":case "schedule off":case "idle off":case "countdown cancel":case "off":
                allowed="";Write=true;break;
            case "skip":allowed="due";Write=true;break;
            case "idle on":case "countdown start":allowed="seconds";Write=true;break;
            default:throw new CliError("未知命令，请使用 help 查看命令格式。");
        }
        var keys=new HashSet<string>(allowed.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries));
        if(Write&&(Command.StartsWith("plans ")||Command.StartsWith("schedule ")))keys.Add("if-revision");
        while(i<args.Length){
            string arg=args[i++];
            if(arg=="--apply"&&Write&&!Apply){Apply=true;continue;}
            if(!arg.StartsWith("--")||!keys.Remove(arg.Substring(2)))throw new CliError("参数未知、重复或不适用于此命令："+arg);
            if(i>=args.Length||args[i]==null||args[i].StartsWith("--")||
                (arg!="--message"&&String.IsNullOrWhiteSpace(args[i])))
                throw new CliError("参数缺少值："+arg);
            options.Add(arg.Substring(2),args[i++]);
        }
    }
}

internal static class CliProtocol
{
    internal const int Version=1;
    internal const int MaxRequest=8192, MaxReply=2097152;
    internal static readonly Encoding Utf8=new UTF8Encoding(false,true);
    internal static string PipeName(bool simulation)
    {
        using(var user=WindowsIdentity.GetCurrent())
        using(var process=Process.GetCurrentProcess())
            return "ScreenOff.v"+Version+"."+user.User.Value+"."+process.SessionId+(simulation?".test":"");
    }

    // Each connection carries one bounded UTF-8 request and one response. NUL separates
    // argv entries without quoting, shell evaluation or JSON object deserialization.
    internal static string Read(PipeStream pipe,int limit,int timeout)
    {
        var watch=Stopwatch.StartNew();
        Func<int,byte[]> receive=size=>{
            var data=new byte[size];
            for(int offset=0;offset<size;){
                var pending=pipe.ReadAsync(data,offset,size-offset);
                int left=timeout-(int)watch.ElapsedMilliseconds;
                if(left<=0||!pending.Wait(left))throw new TimeoutException();
                if(pending.Result==0)throw new EndOfStreamException();
                offset+=pending.Result;
            }
            return data;
        };
        int length=BitConverter.ToInt32(receive(4),0);
        if(length<1||length>limit)throw new InvalidDataException();
        return Utf8.GetString(receive(length));
    }

    internal static void Send(PipeStream pipe,string message,int limit)
    {
        var bytes=Utf8.GetBytes(message);
        if(bytes.Length==0||bytes.Length>limit)throw new InvalidDataException();
        var packet=new byte[4+bytes.Length];
        BitConverter.GetBytes(bytes.Length).CopyTo(packet,0);
        bytes.CopyTo(packet,4);
        if(!pipe.WriteAsync(packet,0,packet.Length).Wait(2000))throw new TimeoutException();
    }

    // The single digit before the JSON is the native process exit code, not part of stdout.
    internal static string Reply(CliRequest request,bool simulation,string revision,object data,CliError failure=null)
    {
        bool ok=failure==null;
        int exit=ok?0:failure.Exit;
        var response=new {
            ok,version=Version,command=request==null?null:request.Command,simulation,
            preview=ok&&request!=null&&request.Write&&!request.Apply,
            applied=ok&&request!=null&&request.Apply, revision, data,
            error=ok?null:new {code=failure.Code,message=failure.Message,details=failure.Details}
        };
        return exit.ToString()+new JavaScriptSerializer{MaxJsonLength=Int32.MaxValue}.Serialize(response);
    }
}
