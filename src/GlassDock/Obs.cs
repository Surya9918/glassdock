using System;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
namespace GlassDock;
public static class Obs
{
    public static async Task<string> Status(string password)
    {
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(8));using var socket=new ClientWebSocket();await socket.ConnectAsync(new Uri("ws://127.0.0.1:4455"),timeout.Token);
        async Task<JsonDocument> Receive(){byte[] buffer=new byte[65536];int count=0;WebSocketReceiveResult result;do{result=await socket.ReceiveAsync(new ArraySegment<byte>(buffer,count,buffer.Length-count),timeout.Token);count+=result.Count;if(count==buffer.Length&&!result.EndOfMessage)throw new Exception("OBS response too large");}while(!result.EndOfMessage);return JsonDocument.Parse(buffer.AsMemory(0,count));}
        async Task Send(object value)=>await socket.SendAsync(JsonSerializer.SerializeToUtf8Bytes(value),WebSocketMessageType.Text,true,timeout.Token);
        using var hello=await Receive();string? auth=null;
        if(hello.RootElement.GetProperty("d").TryGetProperty("authentication",out var a))
        {
            string secret=Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(password+a.GetProperty("salt").GetString())));
            auth=Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(secret+a.GetProperty("challenge").GetString())));
        }
        await Send(new {op=1,d=new {rpcVersion=1,authentication=auth}});using var identified=await Receive();if(identified.RootElement.GetProperty("op").GetInt32()!=2)throw new Exception("OBS authentication failed");
        await Send(new {op=6,d=new {requestType="GetRecordStatus",requestId="glassdock-status"}});
        using var reply=await Receive();var data=reply.RootElement.GetProperty("d");if(!data.GetProperty("requestStatus").GetProperty("result").GetBoolean())throw new Exception("OBS request failed");
        var state=data.GetProperty("responseData");return state.GetProperty("outputActive").GetBoolean()?"● Recording · "+state.GetProperty("outputTimecode").GetString():"OBS connected · not recording";
    }
}
