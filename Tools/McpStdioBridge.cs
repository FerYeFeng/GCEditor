using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

// A small standalone .NET Framework bridge. stdout is exclusively MCP JSONL.
internal static class McpStdioBridge
{
    static readonly object output=new object(),sessionLock=new object();
    static string session;
    static readonly List<Task> tasks=new List<Task>();
    static readonly SemaphoreSlim slots=new SemaphoreSlim(8);
    static int Main(string[] args)
    {
        Console.InputEncoding=new UTF8Encoding(false);Console.OutputEncoding=new UTF8Encoding(false);
        string url="http://127.0.0.1:18731/mcp/",token=Environment.GetEnvironmentVariable("GCEDITOR_MCP_TOKEN")??"";
        for(int i=0;i<args.Length;i++)
            if(args[i]=="--url"&&i+1<args.Length)url=args[++i];
            else{Console.Error.WriteLine("Usage: gceditor-mcp.exe --url http://127.0.0.1:18731/mcp/");return 2;}
        Uri endpoint;
        if(!Uri.TryCreate(url,UriKind.Absolute,out endpoint)||endpoint.Scheme!="http"||
            endpoint.Host!="127.0.0.1"||token.Length<32)
        {Console.Error.WriteLine("Invalid local endpoint or missing GCEDITOR_MCP_TOKEN. Copy the configuration from GCEditor.");return 2;}
        ServicePointManager.DefaultConnectionLimit=12;
        try
        {
            string line;
            while((line=Console.ReadLine())!=null)
            {
                if(string.IsNullOrWhiteSpace(line))continue;
                if(line.Length>8*1024*1024){Console.Error.WriteLine("MCP request exceeds 8 MB.");return 2;}
                slots.Wait();string request=line;
                var task=Task.Run(()=>{try{Forward(endpoint,token,request);}finally{slots.Release();}});
                tasks.RemoveAll(t=>t.IsCompleted);tasks.Add(task);
                // Initialize must finish before later calls need its negotiated session.
                if(line.IndexOf("\"initialize\"",StringComparison.Ordinal)>=0)task.Wait();
            }
            Task.WaitAll(tasks.ToArray());CloseSession(endpoint,token);return 0;
        }
        catch(Exception e){Console.Error.WriteLine("MCP bridge failed: "+e.Message);return 1;}
    }
    static void CloseSession(Uri endpoint,string token)
    {
        if(session==null)return;
        try
        {
            var request=(HttpWebRequest)WebRequest.Create(endpoint);
            request.Method="DELETE";request.Timeout=3000;request.Proxy=null;
            request.Headers["Authorization"]="Bearer "+token;
            request.Headers["Mcp-Session-Id"]=session;
            using(request.GetResponse()){}
        }
        catch(WebException){}
    }
    static void Forward(Uri endpoint,string token,string line)
    {
        try
        {
            var request=(HttpWebRequest)WebRequest.Create(endpoint);
            request.Method="POST";request.ContentType="application/json";
            request.Accept="application/json, text/event-stream";request.Timeout=40000;request.ReadWriteTimeout=40000;
            request.AllowAutoRedirect=false;request.Proxy=null;
            request.Headers["Authorization"]="Bearer "+token;request.Headers["MCP-Protocol-Version"]="2025-11-25";
            lock(sessionLock)if(session!=null)request.Headers["Mcp-Session-Id"]=session;
            byte[] bytes=Encoding.UTF8.GetBytes(line);request.ContentLength=bytes.Length;
            using(var body=request.GetRequestStream())body.Write(bytes,0,bytes.Length);
            using(var response=(HttpWebResponse)request.GetResponse())
            {
                if(response.Headers["Mcp-Session-Id"]!=null)lock(sessionLock)session=response.Headers["Mcp-Session-Id"];
                using(var reader=new StreamReader(response.GetResponseStream(),Encoding.UTF8))
                {
                    string text=reader.ReadToEnd();
                    if(text.Length>0)lock(output)Console.WriteLine(text);
                }
            }
        }
        catch(WebException e)
        {
            // HTTP errors carry proper JSON-RPC ids; no parsing or rewriting in the bridge.
            if(e.Response!=null)
            {
                using(var response=e.Response)
                using(var reader=new StreamReader(response.GetResponseStream(),Encoding.UTF8))
                {string text=reader.ReadToEnd();if(text.Length>0)lock(output)Console.WriteLine(text);}
            }
            else
            {
                Console.Error.WriteLine("Cannot reach GCEditor MCP. Start the editor and enable MCP: "+e.Message);
                Environment.Exit(1);
            }
        }
    }
}
