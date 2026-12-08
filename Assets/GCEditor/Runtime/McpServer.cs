using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace GCEditor
{
    // Transport threads only handle bytes. Tools are drained by GCEditorScene.Update.
    internal sealed class McpServer : IDisposable
    {
        internal const string Protocol="2025-11-25";
        internal sealed class Pending
        {
            internal string Name;
            internal JObject Arguments;
            internal readonly TaskCompletionSource<JToken> Completion=
                new TaskCompletionSource<JToken>(TaskCreationOptions.RunContinuationsAsynchronously);
            int state;
            internal bool Begin()=>Interlocked.CompareExchange(ref state,1,0)==0;
            internal void Cancel()
            {
                if(Interlocked.CompareExchange(ref state,2,0)==0)
                    Completion.TrySetException(new IOException("请求已取消或超时，未执行操作。"));
            }
        }
        readonly ConcurrentQueue<Pending> queue=new ConcurrentQueue<Pending>();
        readonly ConcurrentDictionary<string,Pending> requests=new ConcurrentDictionary<string,Pending>();
        readonly ConcurrentDictionary<string,DateTime> sessions=new ConcurrentDictionary<string,DateTime>();
        readonly SemaphoreSlim clients=new SemaphoreSlim(12);
        readonly JArray tools;
        readonly string token;
        HttpListener listener;
        CancellationTokenSource shutdown;
        Task acceptTask;
        int connections,queued;
        string lastError="";
        internal bool Running=>listener!=null&&listener.IsListening;
        internal int Connections=>Volatile.Read(ref connections);
        internal int Sessions=>sessions.Count;
        internal string LastError=>lastError;
        internal McpServer(JArray tools,string token){this.tools=(JArray)tools.DeepClone();this.token=token;}
        internal void Start(int port)
        {
            if(Running)return;
            if(port<1024||port>65535)throw new ArgumentOutOfRangeException(nameof(port),"端口范围为 1024～65535。");
            var next=new HttpListener();
            next.Prefixes.Add("http://127.0.0.1:"+port+"/mcp/");
            try
            {
                next.Start();listener=next;shutdown=new CancellationTokenSource();
                acceptTask=Accept(next,shutdown.Token);lastError="";
            }
            catch{next.Close();throw;}
        }
        async Task Accept(HttpListener server,CancellationToken cancellation)
        {
            try
            {
                while(!cancellation.IsCancellationRequested)
                {
                    var context=await server.GetContextAsync().ConfigureAwait(false);
                    if(!clients.Wait(0)){context.Response.StatusCode=503;context.Response.Close();continue;}
                    Interlocked.Increment(ref connections);
                    var ignored=Handle(context,cancellation);
                }
            }
            catch(Exception e)
            {
                if(!cancellation.IsCancellationRequested)
                {lastError=e.Message;try{server.Stop();}catch(ObjectDisposedException){}}
            }
        }
        internal int Drain(Func<string,JObject,JToken> execute,int budget=2)
        {
            int count=0;
            while(count<budget&&queue.TryDequeue(out var pending))
            {
                Interlocked.Decrement(ref queued);
                if(!pending.Begin())continue;
                try{pending.Completion.TrySetResult(execute(pending.Name,pending.Arguments));}
                catch(Exception e){pending.Completion.TrySetException(e);}
                count++;
            }
            return count;
        }
        static JObject RpcError(JToken id,int code,string message)=>new JObject{
            ["jsonrpc"]="2.0",["id"]=id?.DeepClone()??JValue.CreateNull(),
            ["error"]=new JObject{["code"]=code,["message"]=message}};
        static JObject Result(JToken id,JToken value)=>new JObject{
            ["jsonrpc"]="2.0",["id"]=id.DeepClone(),["result"]=value};
        static JObject Content(JToken value,bool error=false)
        {
            var image=(value as JObject)?["image"] as JObject;
            var metadata=value as JObject;
            var blocks=new JArray();
            if(!error&&(string)image?["mimeType"]=="image/png"&&image?["data"]?.Type==JTokenType.String)
            {
                metadata=(JObject)metadata.DeepClone();metadata.Remove("image");metadata["mimeType"]="image/png";
                blocks.Add(new JObject{["type"]="image",["mimeType"]="image/png",["data"]=image["data"].DeepClone()});
            }
            blocks.Add(new JObject{["type"]="text",["text"]=(metadata??value).ToString(Formatting.None)});
            return new JObject{["content"]=blocks,["structuredContent"]=(JToken)metadata??new JObject{["data"]=value},
                ["isError"]=error};
        }
        static bool SameSecret(string a,string b)
        {
            if(a==null||b==null)return false;
            int difference=a.Length^b.Length;
            for(int i=0;i<Math.Max(a.Length,b.Length);i++)
                difference|=(i<a.Length?a[i]:0)^(i<b.Length?b[i]:0);
            return difference==0;
        }
        static bool LocalOrigin(string origin)
        {
            if(string.IsNullOrEmpty(origin))return true;
            return Uri.TryCreate(origin,UriKind.Absolute,out var uri)&&
                (uri.Scheme=="http"||uri.Scheme=="https")&&
                (uri.Host=="127.0.0.1"||uri.Host=="localhost"||uri.Host=="[::1]");
        }
        async Task Handle(HttpListenerContext context,CancellationToken stopped)
        {
            try
            {
                var request=context.Request;
                if(!IPAddress.IsLoopback(request.RemoteEndPoint.Address)||!LocalOrigin(request.Headers["Origin"]))
                {await Write(context,403,RpcError(null,-32000,"仅允许本机客户端。"));return;}
                if(!SameSecret(request.Headers["Authorization"],"Bearer "+token))
                {await Write(context,401,RpcError(null,-32000,"MCP 访问密钥不匹配，请重新复制客户端配置。"));return;}
                string sessionId=request.Headers["Mcp-Session-Id"];
                if(request.HttpMethod=="DELETE")
                {
                    if(sessionId==null||!sessions.TryRemove(sessionId,out _))
                    {await Write(context,404,RpcError(null,-32000,"MCP 会话不存在，请重新连接。"));return;}
                    foreach(var pair in requests)
                        if(pair.Key.StartsWith(sessionId+":",StringComparison.Ordinal))pair.Value.Cancel();
                    context.Response.StatusCode=200;context.Response.Close();return;
                }
                if(request.HttpMethod!="POST")
                {
                    // No server-initiated notifications, so an SSE GET stream is unnecessary.
                    context.Response.Headers["Allow"]="POST, DELETE";
                    await Write(context,405,RpcError(null,-32000,"此端点不提供服务端 SSE 推送。"));return;
                }
                if(!(request.ContentType??"").StartsWith("application/json",StringComparison.OrdinalIgnoreCase))
                {await Write(context,415,RpcError(null,-32600,"Content-Type 必须为 application/json。"));return;}
                string version=request.Headers["MCP-Protocol-Version"];
                if(!string.IsNullOrEmpty(version)&&!SupportedVersion(version))
                {await Write(context,400,RpcError(null,-32600,"不支持的 MCP 协议版本："+version));return;}
                string body;
                using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(stopped))
                {
                    timeout.CancelAfter(TimeSpan.FromSeconds(15));
                    using(timeout.Token.Register(()=>{try{request.InputStream.Close();}catch{}}))
                    using(var stream=new MemoryStream())
                    {
                        var buffer=new byte[8192];int read;
                        while((read=await request.InputStream.ReadAsync(buffer,0,buffer.Length,timeout.Token).ConfigureAwait(false))>0)
                        {
                            if(stream.Length+read>8*1024*1024)
                            {await Write(context,413,RpcError(null,-32600,"单次请求最多 8 MB。"));return;}
                            stream.Write(buffer,0,read);
                        }
                        body=new UTF8Encoding(false,true).GetString(stream.ToArray());
                    }
                }
                JObject rpc;
                try
                {
                    using(var reader=new JsonTextReader(new StringReader(body)){MaxDepth=64,DateParseHandling=DateParseHandling.None})
                    {
                        rpc=JObject.Load(reader,new JsonLoadSettings{DuplicatePropertyNameHandling=DuplicatePropertyNameHandling.Error});
                        if(reader.Read())throw new JsonReaderException("多余的 JSON 内容。");
                    }
                }
                catch(JsonException){await Write(context,400,RpcError(null,-32700,"JSON 格式错误。"));return;}
                var id=rpc["id"];
                if(rpc["jsonrpc"]?.Type!=JTokenType.String||(string)rpc["jsonrpc"]!="2.0"||rpc["method"]?.Type!=JTokenType.String||
                    id!=null&&id.Type!=JTokenType.String&&id.Type!=JTokenType.Integer)
                {await Write(context,400,RpcError(null,-32600,"无效的 JSON-RPC 请求。"));return;}
                string method=(string)rpc["method"];
                JObject parameters=rpc["params"] as JObject;
                if(rpc["params"]!=null&&parameters==null)
                {await Write(context,200,RpcError(id,-32602,"params 必须是对象。"));return;}
                if(method!="initialize")
                {
                    if(sessionId==null||!sessions.TryGetValue(sessionId,out var seen)||DateTime.UtcNow-seen>TimeSpan.FromHours(1))
                    {await Write(context,404,RpcError(id,-32000,"MCP 会话不存在或已过期，请重新初始化。"));return;}
                    sessions[sessionId]=DateTime.UtcNow;
                }
                if(id==null)
                {
                    if(method=="notifications/cancelled"&&parameters?["requestId"]!=null&&
                        requests.TryGetValue(sessionId+":"+parameters["requestId"].ToString(Formatting.None),out var cancelled))
                        cancelled.Cancel();
                    context.Response.StatusCode=202;context.Response.Close();return;
                }
                if(method=="initialize")
                {
                    foreach(var pair in sessions)
                        if(DateTime.UtcNow-pair.Value>TimeSpan.FromHours(1))sessions.TryRemove(pair.Key,out _);
                    if(sessions.Count>=64){await Write(context,503,RpcError(id,-32000,"MCP 会话数量达到上限。"));return;}
                    string requested=parameters?["protocolVersion"]?.Type==JTokenType.String?(string)parameters["protocolVersion"]:null;
                    if(requested==null){await Write(context,200,RpcError(id,-32602,"initialize 缺少 protocolVersion。"));return;}
                    sessionId=Guid.NewGuid().ToString("N");sessions[sessionId]=DateTime.UtcNow;
                    context.Response.Headers["Mcp-Session-Id"]=sessionId;
                    await Write(context,200,Result(id,new JObject{
                        ["protocolVersion"]=SupportedVersion(requested)?requested:Protocol,
                        ["capabilities"]=new JObject{["tools"]=new JObject{["listChanged"]=false}},
                        ["serverInfo"]=new JObject{["name"]="gceditor",["version"]="1.0.0"},
                        ["instructions"]="制谱或调整演出前先读取 chart_guidelines（用户制谱规范）和 chart_info（当前格式及能力）。规范是参考材料，具体用户请求优先；不要据此虚构功能或自动修改无关设置。先读取 editor_state，修改时传入 documentId 和 expectedRevision。全部编辑只作用于当前 GCEditor 谱面，可撤销；禁止覆盖游戏工程。新增演出关键帧前需开启录制。"}));return;
                }
                if(method=="ping"){await Write(context,200,Result(id,new JObject()));return;}
                if(method=="tools/list")
                {await Write(context,200,Result(id,new JObject{["tools"]=tools.DeepClone()}));return;}
                if(method!="tools/call"){await Write(context,200,RpcError(id,-32601,"不支持的方法："+method));return;}
                string name=parameters?["name"]?.Type==JTokenType.String?(string)parameters["name"]:"";
                if(!System.Linq.Enumerable.Any(tools,t=>(string)t["name"]==name)||
                    parameters?["arguments"]!=null&&!(parameters["arguments"] is JObject))
                {await Write(context,200,RpcError(id,-32602,"未知工具或参数类型无效。"));return;}
                if(Interlocked.Increment(ref queued)>24)
                {Interlocked.Decrement(ref queued);await Write(context,200,Result(id,Content(new JObject{["error"]="主线程请求队列已满，请稍后重试。"},true)));return;}
                var pending=new Pending{Name=name,Arguments=(JObject)(parameters?["arguments"]?.DeepClone()??new JObject())};
                string key=sessionId+":"+id.ToString(Formatting.None);
                if(!requests.TryAdd(key,pending))
                {Interlocked.Decrement(ref queued);await Write(context,200,RpcError(id,-32600,"请求 ID 正在使用。"));return;}
                queue.Enqueue(pending);
                try
                {
                    using(stopped.Register(pending.Cancel))
                    {
                        if(await Task.WhenAny(pending.Completion.Task,Task.Delay(30000,stopped)).ConfigureAwait(false)!=pending.Completion.Task)
                            pending.Cancel();
                        // An operation already executing on the main thread must return its actual outcome.
                        var value=await pending.Completion.Task.ConfigureAwait(false);
                        await Write(context,200,Result(id,Content(value)));
                    }
                }
                catch(Exception e){await Write(context,200,Result(id,Content(new JObject{["error"]=e.Message,["applied"]=false},true)));}
                finally{requests.TryRemove(key,out _);}
            }
            catch(Exception e)
            {
                if(!stopped.IsCancellationRequested)lastError=e.Message;
                try{context.Response.Abort();}catch{}
            }
            finally{Interlocked.Decrement(ref connections);clients.Release();}
        }
        static bool SupportedVersion(string value)=>value=="2025-11-25"||value=="2025-06-18"||value=="2025-03-26";
        static async Task Write(HttpListenerContext context,int status,JObject json)
        {
            byte[] bytes=Encoding.UTF8.GetBytes(json.ToString(Formatting.None));
            context.Response.StatusCode=status;context.Response.ContentType="application/json; charset=utf-8";
            context.Response.Headers["Cache-Control"]="no-store";context.Response.ContentLength64=bytes.Length;
            try{await context.Response.OutputStream.WriteAsync(bytes,0,bytes.Length).ConfigureAwait(false);}
            finally{context.Response.Close();}
        }
        public void Dispose()
        {
            shutdown?.Cancel();
            var old=listener;listener=null;
            try{old?.Close();}catch{}
            while(queue.TryDequeue(out var pending)){Interlocked.Decrement(ref queued);pending.Cancel();}
            foreach(var request in requests.Values)request.Cancel();
            sessions.Clear();
            // Awaiting workers here would deadlock requests queued for the Unity main thread.
        }
    }
}
