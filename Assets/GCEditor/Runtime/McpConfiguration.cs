using System;
using System.IO;
using Newtonsoft.Json.Linq;

namespace GCEditor
{
    internal sealed class McpConfiguration
    {
        internal bool Enabled;
        internal int Port=18731,Mode;
        internal string Token=Guid.NewGuid().ToString("N")+Guid.NewGuid().ToString("N");
        internal string Endpoint=>"http://127.0.0.1:"+Port+"/mcp/";
        internal static McpConfiguration Load(string path)
        {
            if(!File.Exists(path))return new McpConfiguration();
            var json=JObject.Parse(File.ReadAllText(path));
            var result=new McpConfiguration{Enabled=(bool?)json["enabled"]??false,
                Port=(int?)json["port"]??18731,Mode=(int?)json["mode"]??0,Token=(string)json["token"]??""};
            if(result.Port<1024||result.Port>65535||result.Mode<0||result.Mode>1||result.Token.Length<32)
                throw new InvalidDataException("MCP 配置无效，请在设置中重新保存。");
            return result;
        }
        internal void Save(string path)=>ChartDocument.AtomicWrite(path,System.Text.Encoding.UTF8.GetBytes(
            new JObject{["enabled"]=Enabled,["port"]=Port,["mode"]=Mode,["token"]=Token}.ToString()));
        internal string ClientConfig(int client,string bridge)
        {
            bool stdio=Mode==1||client==2;
            var entry=stdio?new JObject{["command"]=bridge,["args"]=new JArray("--url",Endpoint),
                ["env"]=new JObject{["GCEDITOR_MCP_TOKEN"]=Token}}:
                new JObject{["url"]=Endpoint,["headers"]=new JObject{["Authorization"]="Bearer "+Token}};
            if(client==0)
            {
                string q(string text)=>Newtonsoft.Json.JsonConvert.SerializeObject(text);
                return stdio?"[mcp_servers.gceditor]\ncommand = "+q(bridge)+"\nargs = [\"--url\", "+q(Endpoint)+"]\n\n"+
                    "[mcp_servers.gceditor.env]\nGCEDITOR_MCP_TOKEN = "+q(Token):
                    "[mcp_servers.gceditor]\nurl = "+q(Endpoint)+"\n\n[mcp_servers.gceditor.http_headers]\nAuthorization = "+q("Bearer "+Token);
            }
            if(!stdio&&client==1)entry["type"]="http";
            return new JObject{["mcpServers"]=new JObject{["gceditor"]=entry}}.ToString();
        }
    }
}
