using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace NothingBuds.Services;

internal sealed class StudioRemote : IDisposable
{
    private readonly TcpListener server;
    private readonly CancellationTokenSource stop = new(TimeSpan.FromMinutes(15));
    private readonly string key = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
    internal string Link { get; }
    internal bool Expired => stop.IsCancellationRequested;
    internal StudioRemote(Action<string> send)
    {
        var ip = NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is NetworkInterfaceType.Wireless80211 or NetworkInterfaceType.Ethernet)
            .Select(n => n.GetIPProperties()).Where(p => p.GatewayAddresses.Count > 0)
            .SelectMany(p => p.UnicastAddresses).Select(a => a.Address)
            .First(a => a.GetAddressBytes() is [192, 168, _, _] or [10, _, _, _] or [172, >= 16 and <= 31, _, _]);
        server = new(ip, 0);
        server.Start(4);
        Link = $"http://{server.LocalEndpoint}/#{key}";
        stop.Token.Register(server.Stop);
        _ = Serve(send);
    }
    private async Task Serve(Action<string> send)
    {
        while (!Expired)
        {
            try
            {
                using var client = await server.AcceptTcpClientAsync(stop.Token).ConfigureAwait(false);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                timeout.CancelAfter(2000);
                var stream = client.GetStream();
                var data = new byte[4096];
                string headers = "";
                for (int n = 0; n < data.Length;)
                {
                    int read = await stream.ReadAsync(data.AsMemory(n), timeout.Token);
                    if (read == 0) break;
                    n += read;
                    headers = Encoding.ASCII.GetString(data, 0, n);
                    if (headers.Contains("\r\n\r\n")) break;
                }
                var lines = headers.Split("\r\n\r\n")[0].Split("\r\n");
                if (!headers.Contains("\r\n\r\n") || !lines.Contains($"Host: {server.LocalEndpoint}", StringComparer.OrdinalIgnoreCase)) continue;
                var route = lines[0].Split(' ');
                if (route.Length != 3) continue;
                string body = Page;
                if (route[0] == "POST" && route[1] is "/anc" or "/aware" or "/off" or "/next" or "/play" or "/prev"
                    && lines.Contains("Authorization: Bearer " + key) && !Expired)
                {
                    send(route[1][1..]);
                    body = "OK";
                    await Task.Delay(300, stop.Token);
                }
                else if (lines[0] != "GET / HTTP/1.1") continue;
                var bytes = Encoding.UTF8.GetBytes("HTTP/1.1 200 OK\r\nConnection: close\r\nCache-Control: no-store\r\nX-Frame-Options: DENY\r\nContent-Type: text/html; charset=utf-8\r\n\r\n" + body);
                await stream.WriteAsync(bytes, timeout.Token);
            }
            catch (Exception) when (Expired) { break; }
            catch (Exception) { /* Invalid or abandoned request. */ }
        }
    }
    public void Dispose() => stop.Cancel();
    private const string Page = """
    <meta name=viewport content="width=device-width,initial-scale=1"><title>Buds 2a</title>
    <style>body{background:#090909;color:white;font:18px system-ui;margin:10vh 6vw}main{display:grid;grid-template-columns:repeat(3,1fr);gap:8px}button{color:white;background:#222;border:0;border-radius:28px;height:80px;font:inherit}button:active,#play{background:#c52424}</style>
    <h2>CMF Buds 2a</h2><main></main><p></p>
    <script>const k=location.hash.slice(1);history.replaceState(null,'','/');
    for(let [id,label] of Object.entries({anc:'ANC',aware:'Aware',off:'Off',prev:'Back',play:'Play / II',next:'Next'})){
    let b=document.createElement('button');b.id=id;b.textContent=label;document.querySelector('main').append(b);
    b.onclick=async()=>{let p=document.querySelector('p');try{let r=await fetch('/'+id,{method:'POST',headers:{Authorization:'Bearer '+k}});p.textContent=r.ok?'Sent':'Scan again'}catch{p.textContent='Reconnect'}}}</script>
    """;
}
