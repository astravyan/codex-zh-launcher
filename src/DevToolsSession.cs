using System;
using System.Collections.Generic;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace CodexZhLauncher
{
    internal sealed class DevToolsSession : IDisposable
    {
        private readonly ClientWebSocket _socket;
        private readonly CancellationTokenSource _lifecycle;
        private readonly object _lock = new object();
        private int _nextId;
        private readonly Dictionary<int, TaskCompletionSource<Dictionary<string, object>>> _pending =
            new Dictionary<int, TaskCompletionSource<Dictionary<string, object>>>();
        private readonly JavaScriptSerializer _serializer = new JavaScriptSerializer
        {
            MaxJsonLength = 1024 * 1024 * 8,
            RecursionLimit = 100
        };
        private bool _disposed;

        public DevToolsSession(string webSocketUrl)
        {
            if (String.IsNullOrWhiteSpace(webSocketUrl))
                throw new ArgumentNullException("webSocketUrl");
            _socket = new ClientWebSocket();
            _socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(10);
            _lifecycle = new CancellationTokenSource();
            WebSocketUrl = webSocketUrl;
        }

        public string WebSocketUrl { get; private set; }

        public async Task ConnectAsync(TimeSpan timeout)
        {
            using (var cts = new CancellationTokenSource(timeout))
            using (var linked = CancellationTokenSource.CreateLinkedTokenSource(cts.Token, _lifecycle.Token))
            {
                await _socket.ConnectAsync(new Uri(WebSocketUrl), linked.Token);
            }
            StartReceiveLoop();
        }

        public async Task<Dictionary<string, object>> SendCommandAsync(
            string method, Dictionary<string, object> parameters, TimeSpan timeout)
        {
            ThrowIfDisposed();
            int id;
            var tcs = new TaskCompletionSource<Dictionary<string, object>>();
            lock (_lock) { id = ++_nextId; _pending[id] = tcs; }

            var message = new Dictionary<string, object>();
            message["id"] = id; message["method"] = method; message["params"] = parameters;
            var payload = Encoding.UTF8.GetBytes(_serializer.Serialize(message));

            // 发送与等待共用一个 deadline，最坏总耗时不超过 timeout。
            var deadline = DateTime.UtcNow.Add(timeout);
            using (var sendCts = CancellationTokenSource.CreateLinkedTokenSource(_lifecycle.Token))
            {
                sendCts.CancelAfter(timeout);
                try { await _socket.SendAsync(new ArraySegment<byte>(payload), WebSocketMessageType.Text, true, sendCts.Token); }
                catch (Exception) { lock (_lock) { _pending.Remove(id); } throw; }
            }

            var remaining = deadline - DateTime.UtcNow;
            if (remaining <= TimeSpan.Zero) remaining = TimeSpan.FromMilliseconds(1);
            using (var waitCts = CancellationTokenSource.CreateLinkedTokenSource(_lifecycle.Token))
            using (waitCts.Token.Register(delegate { tcs.TrySetCanceled(); }))
            {
                waitCts.CancelAfter(remaining);
                try
                {
                    var response = await tcs.Task;
                    object error;
                    if (response.TryGetValue("error", out error))
                        throw new InvalidOperationException("DevTools error: " + _serializer.Serialize(error));
                    return response;
                }
                catch (TaskCanceledException)
                {
                    lock (_lock) { _pending.Remove(id); }
                    throw new TimeoutException("DevTools command timed out (" + method + ").");
                }
            }
        }

        public async Task<string> EvaluateAsync(string expression, bool awaitPromise, TimeSpan timeout)
        {
            var response = await SendCommandAsync("Runtime.evaluate",
                new Dictionary<string, object> {
                    { "expression", expression }, { "awaitPromise", awaitPromise },
                    { "returnByValue", true }, { "userGesture", true },
                    { "allowUnsafeEvalBlockedByCSP", true } }, timeout);
            return ExtractEvaluationValue(response) ?? _serializer.Serialize(response);
        }

        public async Task<string> InstallNewDocumentScriptAsync(string script, TimeSpan timeout)
        {
            var response = await SendCommandAsync("Page.addScriptToEvaluateOnNewDocument",
                new Dictionary<string, object> { { "source", script } }, timeout);
            object resultObject;
            var result = response != null && response.TryGetValue("result", out resultObject)
                ? resultObject as Dictionary<string, object> : null;
            object identifier;
            return result != null && result.TryGetValue("identifier", out identifier)
                ? Convert.ToString(identifier) : null;
        }

        private void StartReceiveLoop() { Task.Run(delegate { return ReceiveLoopAsync(); }); }

        private async Task ReceiveLoopAsync()
        {
            var buf = new byte[16384];
            try
            {
                while (_socket.State == WebSocketState.Open && !_lifecycle.IsCancellationRequested)
                {
                    var responseText = await ReceiveTextAsync(_lifecycle.Token);
                    if (responseText == null) break;
                    Dictionary<string, object> response;
                    try { response = _serializer.Deserialize<Dictionary<string, object>>(responseText); }
                    catch { continue; }
                    if (response == null) continue;
                    object idObj;
                    if (!response.TryGetValue("id", out idObj)) continue;
                    int id; try { id = Convert.ToInt32(idObj); } catch { continue; }
                    TaskCompletionSource<Dictionary<string, object>> tcs;
                    lock (_lock) { if (!_pending.TryGetValue(id, out tcs)) continue; _pending.Remove(id); }
                    tcs.TrySetResult(response);
                }
            }
            catch (OperationCanceledException) { } catch (ObjectDisposedException) { } catch (WebSocketException) { }
            catch (Exception ex) { AppLog.Write("devtools.receive.failed " + ex.GetType().Name + ": " + ex.Message); }
            finally
            {
                lock (_lock) {
                    foreach (var pair in _pending)
                        pair.Value.TrySetException(new InvalidOperationException("DevTools WebSocket disconnected."));
                    _pending.Clear();
                }
            }
        }

        private async Task<string> ReceiveTextAsync(CancellationToken cancellationToken)
        {
            using (var output = new MemoryStream())
            {
                WebSocketReceiveResult result; var buf = new byte[16384];
                do {
                    result = await _socket.ReceiveAsync(new ArraySegment<byte>(buf), cancellationToken);
                    if (result.MessageType == WebSocketMessageType.Close) return null;
                    output.Write(buf, 0, result.Count);
                    if (output.Length > 8 * 1024 * 1024) throw new InvalidOperationException("Response too large.");
                } while (!result.EndOfMessage);
                return Encoding.UTF8.GetString(output.ToArray());
            }
        }

        private string ExtractEvaluationValue(Dictionary<string, object> response)
        {
            object resultObject;
            if (!response.TryGetValue("result", out resultObject)) return null;
            var result = resultObject as Dictionary<string, object>;
            if (result == null) return null;
            object exception;
            if (result.TryGetValue("exceptionDetails", out exception))
                throw new InvalidOperationException("Script failed: " + _serializer.Serialize(exception));
            object innerObject;
            if (!result.TryGetValue("result", out innerObject)) return null;
            var inner = innerObject as Dictionary<string, object>;
            if (inner == null) return null;
            object value;
            return inner.TryGetValue("value", out value) && value != null ? Convert.ToString(value) : null;
        }

        private void ThrowIfDisposed() { if (_disposed) throw new ObjectDisposedException("DevToolsSession"); }

        public void Dispose()
        {
            if (_disposed) return; _disposed = true;
            try { _lifecycle.Cancel(); } catch { }
            try { if (_socket.State == WebSocketState.Open) { var t = _socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "closed", CancellationToken.None); t.Wait(TimeSpan.FromSeconds(2)); } } catch { }
            try { _lifecycle.Dispose(); } catch { }
            try { _socket.Dispose(); } catch { }
        }
    }
}

