using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

// Fixed loopback origin. The host keeps Windows credentials and CSRF cookies
// out of the editor, files and command line.
Console.InputEncoding = Console.OutputEncoding = new UTF8Encoding(false);
if (args is ["microphone" or "dictate",var root,var model,var stamp])
    return await Dictation.Run(args[0]=="microphone",root,model,stamp);
int port = 7143;
if (args.Length > 0 && (!int.TryParse(args[0],out port) || port is < 1024 or > 65535)) return 2;
using var handler = new HttpClientHandler { UseDefaultCredentials = true, UseProxy = false, AllowAutoRedirect = false };
using var http = new HttpClient(handler) { BaseAddress = new($"https://localhost:{port}/api/v1/"), Timeout = TimeSpan.FromMinutes(10) };
try
{
    var request = JsonNode.Parse(await Console.In.ReadToEndAsync())!.AsObject();
    var path = request["path"]!.GetValue<string>();
    var method = request["method"]!.GetValue<string>();
    if (!Regex.IsMatch(path, @"\A(workspaces(/match)?|models|dictation/(start|wait)|chats(/[a-f0-9-]+)?|repos/[a-f0-9]{32}/(tree|context|chat(/stream)?|overview/stream|files/[A-F0-9]{64}|markdown/[A-F0-9]{64}|documentation(/[A-F0-9]{64})?|proposals(/[a-f0-9-]+(/apply)?)?))\z")
        || method is not ("POST" or "GET" or "PUT" or "DELETE")) return 2;
    using var message = new HttpRequestMessage(new HttpMethod(method),path);
    if (method != "GET")
    {
        using var init = await http.GetAsync("workspaces");
        if (!init.IsSuccessStatusCode) { Console.Write((int)init.StatusCode); return 1; }
        var snapshot = await init.Content.ReadFromJsonAsync<JsonObject>();
        message.Headers.Add("X-CSRF",snapshot!["csrf"]!.GetValue<string>());
        if (request["body"] != null) message.Content = JsonContent.Create(request["body"]);
    }
    using var result = await http.SendAsync(message,HttpCompletionOption.ResponseHeadersRead);
    if (!result.IsSuccessStatusCode) { Console.Write((int)result.StatusCode); return 1; }
    if (path.EndsWith("/stream",StringComparison.Ordinal))
    {
        using var reader=new StreamReader(await result.Content.ReadAsStreamAsync());
        while (await reader.ReadLineAsync() is string line) Console.WriteLine(line);
    }
    else Console.Write(await result.Content.ReadAsStringAsync());
    return 0;
}
catch (HttpRequestException e) when (e.InnerException is System.Net.Sockets.SocketException { SocketErrorCode:System.Net.Sockets.SocketError.ConnectionRefused })
{
    return 3;
}
catch (Exception error) when (error is HttpRequestException or TaskCanceledException or JsonException or IOException)
{
    return 2;
}
