using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace CodexZhLauncher
{
    internal sealed class DevToolsTarget
    {
        public string Id;
        public string Type;
        public string Title;
        public string Url;
        public string WebSocketDebuggerUrl;
    }

    internal static class DevToolsClient
    {
        private static readonly HttpClient HttpClient;

        static DevToolsClient()
        {
            var handler = new HttpClientHandler { Proxy = null, UseProxy = false };
            HttpClient = new HttpClient(handler);
            HttpClient.Timeout = TimeSpan.FromSeconds(3);
        }

        public static async Task<DevToolsTarget> WaitForTargetAsync(
            int port, string preferredType, TimeSpan timeout)
        {
            var deadline = DateTime.UtcNow.Add(timeout);
            Exception lastError = null;
            while (DateTime.UtcNow < deadline)
            {
                try
                {
                    var targets = await ReadTargetsAsync(port);
                    DevToolsTarget fallback = null;
                    foreach (var target in targets)
                    {
                        if (String.IsNullOrWhiteSpace(target.WebSocketDebuggerUrl)) continue;
                        if (fallback == null) fallback = target;
                        if (target.Type.Equals(preferredType, StringComparison.OrdinalIgnoreCase)) return target;
                    }
                    if (fallback != null && preferredType != "node") return fallback;
                }
                catch (Exception ex) { lastError = ex; }
                await Task.Delay(300);
            }
            var suffix = lastError == null ? String.Empty : " last error: " + lastError.Message;
            throw new TimeoutException("Wait for target timed out (127.0.0.1:" + port + ")." + suffix);
        }

        public static async Task<List<DevToolsTarget>> ListTargetsAsync(int port)
        {
            return await ReadTargetsAsync(port);
        }

        private static async Task<List<DevToolsTarget>> ReadTargetsAsync(int port)
        {
            var url = "http://127.0.0.1:" + port + "/json/list";
            var response = await HttpClient.GetAsync(url);
            response.EnsureSuccessStatusCode();
            var json = await response.Content.ReadAsStringAsync();
            var serializer = new System.Web.Script.Serialization.JavaScriptSerializer
            { MaxJsonLength = 1024 * 1024 * 8, RecursionLimit = 100 };
            var items = serializer.Deserialize<object[]>(json);
            var targets = new List<DevToolsTarget>();
            if (items == null) return targets;
            foreach (var item in items)
            {
                var values = item as Dictionary<string, object>;
                if (values == null) continue;
                targets.Add(new DevToolsTarget
                {
                    Id = ReadString(values, "id"),
                    Type = ReadString(values, "type") ?? String.Empty,
                    Title = ReadString(values, "title") ?? String.Empty,
                    Url = ReadString(values, "url") ?? String.Empty,
                    WebSocketDebuggerUrl = ReadString(values, "webSocketDebuggerUrl")
                });
            }
            return targets;
        }

        public static DevToolsSession CreateSession(string webSocketUrl)
        {
            return new DevToolsSession(webSocketUrl);
        }

        private static string ReadString(Dictionary<string, object> values, string key)
        {
            object value;
            return values.TryGetValue(key, out value) && value != null ? Convert.ToString(value) : null;
        }
    }
}

