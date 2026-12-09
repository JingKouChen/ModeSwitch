using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ModeSwitch
{
    internal sealed class NvidiaResult
    {
        internal readonly string Text;
        internal readonly bool Retry;
        internal readonly bool Accepted;
        internal readonly bool? Enabled;
        internal NvidiaResult(string text, bool retry = false, bool accepted = false, bool? enabled = null)
        { Text = text; Retry = retry; Accepted = accepted; Enabled = enabled; }
    }

    internal static class NvidiaOverlay
    {
        private const string Stats = "nvapp_overlay_configure_stats";
        private const string Capture = "nvapp_overlay_capture";
        private const string Status = "nvapp_overlay_get_status";

        internal static bool IsTarget(Setting value) { return value == Setting.On || value == Setting.Off; }

        internal static async Task<NvidiaResult[]> Apply(Setting statistics, Setting replay, bool readState, Func<bool> current)
        {
            var results = new NvidiaResult[2];
            Mcp client = null;
            try
            {
                client = Create();
                await client.Connect();
                if (IsTarget(statistics) && current())
                    results[0] = await ApplyOne(client, Stats, statistics, false);
                if (IsTarget(replay) && current())
                    results[1] = await ApplyOne(client, Capture, replay, true);
                if (readState && current())
                {
                    Dictionary<string, object> state = null;
                    if (client.Tools.Contains(Status))
                    {
                        try { state = await client.Call(Status, new { }); }
                        catch (Exception) { }
                    }
                    results[0] = AfterRead(statistics, results[0], GetState(state, "statsOverlayEnabled"));
                    results[1] = AfterRead(replay, results[1], GetState(state, "instantReplayEnabled"));
                }
            }
            catch (Exception ex)
            {
                NvidiaResult failure = Failure(ex);
                if (IsTarget(statistics) && results[0] == null) results[0] = failure;
                if (IsTarget(replay) && results[1] == null) results[1] = failure;
            }
            finally { if (client != null) client.Close(); }
            return results;
        }

        internal static async Task<string> Check()
        {
            Mcp client = null;
            try
            {
                client = Create();
                await client.Connect();
                if (!client.Tools.Contains(Status)) return L.T("已连接 NVIDIA App，此版本未提供状态读取接口。", "Connected to the NVIDIA app. This version does not support reading status.");
                await client.Call(Status, new { });
                return L.T("已连接 NVIDIA App。\r\n数据统计控制：", "Connected to the NVIDIA app.\r\nStatistics controls: ") + (client.Tools.Contains(Stats) ? L.T("可用", "Available") : L.T("未提供", "Unavailable")) +
                    L.T("\r\n即时重放控制：", "\r\nInstant Replay controls: ") + (client.Tools.Contains(Capture) ? L.T("可用", "Available") : L.T("未提供", "Unavailable"));
            }
            catch (Exception ex) { return Failure(ex).Text; }
            finally { if (client != null) client.Close(); }
        }

        private static async Task<NvidiaResult> ApplyOne(Mcp client, string tool, Setting setting, bool capture)
        {
            if (!client.Tools.Contains(tool)) return new NvidiaResult(L.T("当前版本或访问级别未提供此功能", "Unavailable with this version or access level"), true);
            bool enable = setting == Setting.On;
            object args = capture ? (object)new { action = "toggle_instant_replay", enable = enable } : new { enable = enable };
            try
            {
                await client.Call(tool, args);
                return new NvidiaResult(enable ? L.T("已请求开启", "Enable requested") : L.T("已请求关闭", "Disable requested"), accepted: true);
            }
            catch (Exception ex) { return Failure(ex); }
        }

        internal static NvidiaResult AfterRead(Setting target, NvidiaResult result, bool? enabled)
        {
            if (!IsTarget(target)) return new NvidiaResult(L.T("保持不变", "Keep current"), enabled: enabled);
            if (result == null) return null;
            bool matches = enabled.HasValue && enabled.Value == (target == Setting.On);
            return new NvidiaResult(matches ? (enabled.Value ? L.T("已开启", "Enabled") : L.T("已关闭", "Disabled")) : result.Text,
                !matches && (result.Retry || result.Accepted && enabled.HasValue), result.Accepted, enabled);
        }

        internal static bool? GetState(Dictionary<string, object> response, string field)
        {
            var state = Get(response, "structuredContent") as Dictionary<string, object>;
            if (Get(state, field) is bool) return (bool)Get(state, field);
            var content = Get(response, "content") as IEnumerable;
            if (content == null) return null;
            foreach (object entry in content)
            {
                string value = Get(entry as Dictionary<string, object>, "text") as string;
                if (String.IsNullOrWhiteSpace(value) || !value.TrimStart().StartsWith("{", StringComparison.Ordinal)) continue;
                try
                {
                    var json = new JavaScriptSerializer().DeserializeObject(value) as Dictionary<string, object>;
                    if (Get(json, field) is bool) return (bool)Get(json, field);
                }
                catch (ArgumentException) { }
                catch (InvalidOperationException) { }
            }
            return null;
        }

        private static NvidiaResult Failure(Exception ex)
        {
            var error = ex as McpException;
            if (error != null)
            {
                switch (error.Code)
                {
                    case "overlay_not_available": return new NvidiaResult(L.T("请在 NVIDIA App 中开启游戏内覆盖", "Enable the in-game overlay in the NVIDIA app"), true);
                    case "access_level_restricted": return new NvidiaResult(L.T("NVIDIA App 的连接权限仅允许读取，请在应用连接中授予控制权限", "Grant control permission in NVIDIA app connections"), true);
                    case "service_disabled": return new NvidiaResult(L.T("请在 NVIDIA App 中开启 AI 代理和应用连接", "Enable AI Agents and App Connections in the NVIDIA app"), true);
                    case "overlay_timeout": return new NvidiaResult(L.T("NVIDIA 覆盖层未及时响应", "The NVIDIA overlay timed out"), true);
                    case "overlay_command_failed": return new NvidiaResult(L.T("NVIDIA 覆盖层未应用此设置", "The NVIDIA overlay did not apply the setting"), true);
                    case "invalid_params": return new NvidiaResult(L.T("此 NVIDIA App 版本不接受该设置", "This NVIDIA app version does not accept the setting"));
                    case "unsupported_capture_action": return new NvidiaResult(L.T("此 NVIDIA App 版本不支持该即时重放操作", "This NVIDIA app version does not support that Instant Replay action"));
                    case "pipe_only": return new NvidiaResult(L.T("NVIDIA App 未提供本机 HTTP 连接", "The NVIDIA app does not expose a local HTTP connection"), true);
                    case "auth": return new NvidiaResult(L.T("NVIDIA App 拒绝了连接，请检查应用连接权限", "The NVIDIA app refused the connection. Check app connection permissions."), true);
                }
            }
            if (ex is OperationCanceledException || ex is HttpRequestException || ex is IOException || ex is WebException)
                return new NvidiaResult(L.T("连接未就绪 · 请检查 NVIDIA App 的 AI 代理和应用连接", "Connection not ready. Check AI Agents and App Connections in the NVIDIA app."), true);
            if (ex is UnauthorizedAccessException) return new NvidiaResult(L.T("无法读取 NVIDIA App 的本机连接配置", "Could not read the NVIDIA app's local connection settings"), true);
            return new NvidiaResult(L.T("NVIDIA App 未确认此设置，请检查版本和覆盖层状态", "The NVIDIA app did not confirm this setting. Check the version and overlay state."), true);
        }

        private static Mcp Create()
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string[] paths = {
                Path.Combine(appData, @"NVIDIA Corporation\NvAppMcpServer\server.json"),
                Path.Combine(appData, @"NVIDIA Corporation\NVIDIA App\McpServer\server.json")
            };
            string path = paths.FirstOrDefault(File.Exists);
            if (path == null) return new Mcp(new Uri("http://127.0.0.1:13508/mcp/"), null);
            var discovery = new JavaScriptSerializer().DeserializeObject(File.ReadAllText(path)) as Dictionary<string, object>;
            string address = Get(discovery, "http") as string;
            if (String.IsNullOrWhiteSpace(address)) throw new McpException("pipe_only");
            Uri uri;
            IPAddress host;
            if (!Uri.TryCreate(address, UriKind.Absolute, out uri) || uri.Scheme != "http" ||
                !IPAddress.TryParse(uri.DnsSafeHost, out host) || !IPAddress.IsLoopback(host) ||
                !String.IsNullOrEmpty(uri.UserInfo) || !String.IsNullOrEmpty(uri.Query) ||
                (uri.AbsolutePath != "/mcp/" && uri.AbsolutePath != "/mcp"))
                throw new McpException("address");
            return new Mcp(uri, Get(discovery, "token") as string);
        }

        private static object Get(Dictionary<string, object> target, string name)
        {
            object value;
            return target != null && target.TryGetValue(name, out value) ? value : null;
        }

        private sealed class McpException : Exception
        {
            internal readonly string Code;
            internal McpException(string code) { Code = code; }
        }

        internal sealed class Mcp
        {
            private static readonly HttpClient LocalHttp = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false, UseCookies = false });
            private static readonly string[] Errors = { "overlay_not_available", "overlay_timeout", "access_level_restricted",
                "invalid_params", "unsupported_capture_action", "overlay_command_failed", "service_disabled" };
            private readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = 524288 };
            private readonly Uri endpoint;
            private readonly string token;
            private readonly HttpClient transport;
            private string protocol, session;
            private int sequence;
            internal readonly HashSet<string> Tools = new HashSet<string>(StringComparer.Ordinal);

            internal Mcp(Uri endpoint, string token, HttpClient transport = null)
            { this.endpoint = endpoint; this.token = token; this.transport = transport ?? LocalHttp; }

            internal async Task Connect()
            {
                var init = await Request("initialize", new { protocolVersion = "2025-11-25", capabilities = new { }, clientInfo = new { name = "ModeSwitch", version = "1.4.0" } });
                protocol = Get(init, "protocolVersion") as string;
                if (String.IsNullOrEmpty(protocol)) throw new McpException("protocol");
                await Exchange(HttpMethod.Post, new { jsonrpc = "2.0", method = "notifications/initialized" }, null);
                string cursor = null;
                for (int page = 0; page < 12; page++)
                {
                    var list = await Request("tools/list", cursor == null ? (object)new { } : new { cursor = cursor });
                    var tools = Get(list, "tools") as object[];
                    if (tools == null) throw new McpException("tool_list");
                    foreach (var tool in tools)
                    {
                        string name = Get(tool as Dictionary<string, object>, "name") as string;
                        if (name != null) Tools.Add(name);
                    }
                    cursor = Get(list, "nextCursor") as string;
                    if (String.IsNullOrEmpty(cursor)) return;
                }
                throw new McpException("tool_list");
            }

            internal async Task<Dictionary<string, object>> Call(string name, object args)
            {
                var result = await Request("tools/call", new { name = name, arguments = args });
                string encoded = json.Serialize(result);
                string knownError = Errors.FirstOrDefault(code => encoded.IndexOf(code, StringComparison.OrdinalIgnoreCase) >= 0);
                if (knownError != null) throw new McpException(knownError);
                if (Object.Equals(Get(result, "isError"), true) || Object.Equals(Get(result, "success"), false) ||
                    Get(result, "error") != null || Get(result, "content") == null && Get(result, "structuredContent") == null)
                    throw new McpException("tool_error");
                return result;
            }

            internal async void Close()
            {
                if (String.IsNullOrEmpty(session)) return;
                try { await Exchange(HttpMethod.Delete, null, null); }
                catch (Exception) { }
            }

            private async Task<Dictionary<string, object>> Request(string method, object args)
            {
                int id = ++sequence;
                var response = await Exchange(HttpMethod.Post, new { jsonrpc = "2.0", id = id, method = method, @params = args }, id);
                object error = Get(response, "error");
                if (error != null)
                {
                    string encoded = json.Serialize(error);
                    throw new McpException(Errors.FirstOrDefault(code => encoded.IndexOf(code, StringComparison.OrdinalIgnoreCase) >= 0) ?? "rpc_error");
                }
                var result = Get(response, "result") as Dictionary<string, object>;
                if (result == null) throw new McpException("missing_result");
                return result;
            }

            private async Task<Dictionary<string, object>> Exchange(HttpMethod method, object body, int? id)
            {
                using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3)))
                using (var request = new HttpRequestMessage(method, endpoint))
                {
                    request.Headers.Accept.ParseAdd("application/json");
                    request.Headers.Accept.ParseAdd("text/event-stream");
                    if (!String.IsNullOrEmpty(token)) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                    if (protocol != null) request.Headers.Add("MCP-Protocol-Version", protocol);
                    if (session != null) request.Headers.Add("Mcp-Session-Id", session);
                    if (body != null) request.Content = new StringContent(json.Serialize(body), Encoding.UTF8, "application/json");
                    using (HttpResponseMessage response = await transport.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false))
                    {
                        if ((int)response.StatusCode == 401 || (int)response.StatusCode == 403) throw new McpException("auth");
                        response.EnsureSuccessStatusCode();
                        IEnumerable<string> ids;
                        if (session == null && response.Headers.TryGetValues("Mcp-Session-Id", out ids)) session = ids.FirstOrDefault();
                        if (!id.HasValue) return null;
                        using (var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                        using (var reader = new StreamReader(stream))
                        using (timeout.Token.Register(stream.Dispose))
                        {
                            if (response.Content.Headers.ContentType != null && response.Content.Headers.ContentType.MediaType == "text/event-stream")
                            {
                                var data = new StringBuilder();
                                string line;
                                while ((line = await reader.ReadLineAsync().ConfigureAwait(false)) != null)
                                {
                                    if (line.StartsWith("data:", StringComparison.Ordinal)) data.AppendLine(line.Substring(5).TrimStart());
                                    if (data.Length > json.MaxJsonLength) throw new McpException("response_size");
                                    if (line.Length != 0 || data.Length == 0) continue;
                                    var message = Parse(data.ToString(), id.Value);
                                    if (message != null) return message;
                                    data.Clear();
                                }
                                return data.Length == 0 ? null : Parse(data.ToString(), id.Value);
                            }
                            return Parse(await reader.ReadToEndAsync().ConfigureAwait(false), id.Value);
                        }
                    }
                }
            }

            private Dictionary<string, object> Parse(string payload, int id)
            {
                var message = json.DeserializeObject(payload) as Dictionary<string, object>;
                return Object.Equals(Get(message, "id"), id) ? message : null;
            }
        }
    }
}
