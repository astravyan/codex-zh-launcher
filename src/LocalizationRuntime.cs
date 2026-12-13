using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace CodexZhLauncher
{
    internal static class LocalizationRuntime
    {
        private static readonly TimeSpan LocaleScriptTimeout = TimeSpan.FromSeconds(30);
        private static readonly TimeSpan BootstrapWaitTimeout = TimeSpan.FromSeconds(20);
        private static readonly TimeSpan VerificationTimeout = TimeSpan.FromSeconds(20);
        private static readonly TimeSpan MenuScriptTimeout = TimeSpan.FromSeconds(20);
        private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(5);
        private static readonly TimeSpan NewDocumentTimeout = TimeSpan.FromSeconds(10);
        private static readonly TimeSpan TargetWaitTimeout = TimeSpan.FromSeconds(25);
        private static readonly TimeSpan MenuTargetWaitTimeout = TimeSpan.FromSeconds(12);
        private static readonly TimeSpan InspectorTargetWaitTimeout = TimeSpan.FromSeconds(5);
        private static readonly TimeSpan CommandQueryTimeout = TimeSpan.FromSeconds(10);
        private static readonly TimeSpan PortOwnershipTimeout = TimeSpan.FromSeconds(25);
        private static readonly TimeSpan ReloadWaitTimeout = TimeSpan.FromSeconds(20);
        private static readonly TimeSpan ServiceReadyTimeout = TimeSpan.FromSeconds(20);
        private static readonly TimeSpan LocaleWriteTimeout = TimeSpan.FromSeconds(10);

        private sealed class MenuResult
        {
            public string Detail;
            public bool UsedInspector;
        }

        public static async Task<LaunchReport> LocalizeRunningAsync(CodexInstall install, Action<string> onProgress = null, string locale = "zh-CN")
        {
            var candidates = CodexProcessManager.Scan(install).Verified.FindAll(delegate(CodexProcessInfo p) { return p.HasMainWindow; });
            foreach (var process in candidates)
            {
                var query = "$ErrorActionPreference='Stop'; $p=Get-CimInstance Win32_Process -Filter 'ProcessId=" + process.Id + "'; if($p){ [pscustomobject]@{commandLine=$p.CommandLine} | ConvertTo-Json -Compress }";
                var result = await ProcessRunner.RunPowerShellAsync(query, CommandQueryTimeout);
                var info = ParseObject(result.Output);
                object line;
                if (!result.Success || info == null || !info.TryGetValue("commandLine", out line)) continue;
                var commandLine = Convert.ToString(line);
                if (commandLine == null || commandLine.IndexOf("--remote-debugging-address=127.0.0.1", StringComparison.Ordinal) < 0) continue;
                var match = System.Text.RegularExpressions.Regex.Match(commandLine, @"(?:^|\s)--remote-debugging-port=(\d+)(?=\s|$)");
                int port;
                if (!match.Success || !Int32.TryParse(match.Groups[1].Value, out port) || port < 1 || port > 65535) continue;
                var listenerPid = await PortInspector.FindListenerPidAsync(port);
                if (listenerPid != process.Id) continue;
                var stillCurrent = CodexProcessManager.Scan(install).Verified.Exists(delegate(CodexProcessInfo p) { return p.Id == process.Id && p.StartTimeUtcTicks == process.StartTimeUtcTicks && String.Equals(p.ExecutablePath, process.ExecutablePath, StringComparison.OrdinalIgnoreCase); });
                if (!stillCurrent) continue;
                var report = new LaunchReport { Started = true, ProcessId = (uint)process.Id, RendererPort = port, InspectorPort = 0 };
                AppLog.Write("localize.running pid=" + process.Id + " port=" + port);
                ReportProgress(onProgress, "Verified running Codex process, starting repair.");
                return await ApplyAndVerifyAsync(report, locale, onProgress, false);
            }
            throw new InvalidOperationException("No verifiable localization interface. Please fully exit Codex (including tray) and double-click the launcher again.");
        }

        public static async Task<LaunchReport> LaunchAsync(CodexInstall install, string locale, Action<string> onProgress = null)
        {
            if (install == null || !install.IsValid) throw new InvalidOperationException("Codex Desktop not detected.");
            var running = CodexDiscovery.CountRunningCodexProcesses(install);
            if (running > 0)
            {
                // 双击时 Codex 往往还在运行（含托盘/后台进程）。直接报错体验很差，
                // 改为就地汉化：只要它是由本启动器启动的（带调试端口），就不需要重启。
                AppLog.Write("launch.running detected=" + running + " locale=" + locale + " -> try in-place");
                ReportProgress(onProgress, "Codex 已在运行，尝试就地应用语言…");
                try
                {
                    var inPlace = await LocalizeRunningAsync(install, onProgress, locale);
                    inPlace.Message = inPlace.Complete
                        ? (locale == "en-US" ? "Codex already running; applied English in place." : "Codex 已在运行，已就地应用中文（未重启）。")
                        : "Codex 已在运行，已就地处理，但菜单/语言未完全确认，见日志。";
                    AppLog.Write("launch.running.inplace ok=" + inPlace.Complete);
                    return inPlace;
                }
                catch (Exception ex)
                {
                    AppLog.Write("launch.running.inplace.failed " + ex.Message);
                    throw new InvalidOperationException(
                        "Codex Desktop 正在运行（" + running + " 个进程），且无法就地应用语言（" + ex.Message +
                        "）。请从托盘完全退出 Codex 后重试。");
                }
            }
            var report = new LaunchReport();
            report.RendererPort = AppActivation.ReserveLoopbackPort();
            do { report.InspectorPort = AppActivation.ReserveLoopbackPort(); } while (report.InspectorPort == report.RendererPort);
            var arguments = AppActivation.BuildArguments(report.RendererPort, report.InspectorPort, locale);
            AppLog.Write("launch.begin kind=" + install.Kind + " locale=" + locale + " renderer_port=" + report.RendererPort + " inspector_port=" + report.InspectorPort);
            ReportProgress(onProgress, "Starting Codex...");
            report.ProcessId = AppActivation.Launch(install, arguments);
            report.Started = true;
            AppLog.Write("launch.started pid=" + report.ProcessId);

            // BUG-07：连接前确认渲染端口确实属于本次启动的 Codex 进程，避免 TOCTOU 连到别人的调试端口。
            ReportProgress(onProgress, "Verifying renderer port ownership...");
            var ownerPid = await PortInspector.WaitForCodexListenerAsync(install, report.RendererPort, PortOwnershipTimeout);
            if (ownerPid == 0)
            {
                AppLog.Write("launch.aborted reason=renderer-port-unowned port=" + report.RendererPort);
                throw new InvalidOperationException(
                    "渲染器调试端口 " + report.RendererPort + " 未被本次启动的 Codex 进程占用（可能被其他程序抢占）。已停止以避免连接错误的调试端口。");
            }
            if (ownerPid < 0)
            {
                // 端口查询机制不可用：保留旧行为并留痕，不能因为安全检查工具本身失败而阻断启动。
                AppLog.Write("port.ownership.skipped reason=query-unavailable port=" + report.RendererPort);
            }
            else
            {
                AppLog.Write("port.owner port=" + report.RendererPort + " pid=" + ownerPid + " launcher_pid=" + report.ProcessId);
            }

            ReportProgress(onProgress, "Codex started, connecting...");
            return await ApplyAndVerifyAsync(report, locale, onProgress, true);
        }

        private static async Task<LaunchReport> ApplyAndVerifyAsync(LaunchReport report, string locale, Action<string> onProgress, bool allowReload)
        {
            DevToolsSession session = null;
            try
            {
                var target = await WaitForRendererTargetAsync(report.RendererPort, TargetWaitTimeout);
                AppLog.Write("renderer.target type=" + target.Type + " title=" + target.Title + " url=" + target.Url);
                session = DevToolsClient.CreateSession(target.WebSocketDebuggerUrl);
                await session.ConnectAsync(LocaleScriptTimeout);
                AppLog.Write("renderer.session connected");
            }
            catch (Exception ex)
            {
                AppLog.Write("renderer.session.failed " + ex);
                report.LocaleDetail = "renderer-error=" + ex.Message;
                report.MenuDetail = "renderer-error=" + ex.Message;
                report.Message = "无法连接 Codex 渲染进程：" + ex.Message;
                return report;
            }

            try
            {
                string settingDetail;
                try { settingDetail = await ApplyLocaleOnSessionAsync(session, locale, allowReload); }
                catch (Exception ex) { settingDetail = "setting-error=" + ex.Message; AppLog.Write("locale.failed " + ex); }
                report.LocaleApplied = HasStatus(settingDetail, "ok");
                report.LocaleDetail = settingDetail;

                if (locale.Equals("zh-CN", StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        var menu = await ApplyMenuAsync(session, report.InspectorPort);
                        report.MenuDetail = menu.Detail;
                        report.MenuApplied = HasStatus(menu.Detail, "ok");
                    }
                    catch (Exception ex) { report.MenuDetail = "menu-error=" + ex.Message; AppLog.Write("menu.failed " + ex); }
                }
                else
                {
                    report.MenuApplied = true;
                    report.MenuDetail = "English mode, menu patch skipped.";
                }

                try
                {
                    var verification = await VerifyLocaleAsync(session, locale);
                    report.LocaleUiConfirmed = HasStatus(verification, "ok");
                    report.LocaleDetail = JoinDetails(report.LocaleDetail, "verification=" + verification);
                }
                catch (Exception ex)
                {
                    report.LocaleDetail = JoinDetails(report.LocaleDetail, "verification-error=" + ex.Message);
                    AppLog.Write("locale.verify.failed " + ex);
                }

                AppLog.Write("locale.detail " + report.LocaleDetail);
                ReportProgress(onProgress, report.LocaleApplied ? "Language setting active." : "Language setting not confirmed, see log.");
                AppLog.Write("menu.detail " + report.MenuDetail);
                ReportProgress(onProgress, report.MenuApplied ? "Menu patched for all tabs." : "Menu not fully verified, see log.");

                // SEC-01：调试端口用完即关，避免长期暴露。
                if (report.InspectorPort > 0) await CloseInspectorAsync(report.InspectorPort);

                report.Message = BuildMessage(report, locale);
                AppLog.Write("launch.complete message=" + report.Message + " locale=" + report.LocaleApplied +
                    " ui=" + report.LocaleUiConfirmed + " menu=" + report.MenuApplied);
                return report;
            }
            finally
            {
                if (session != null) session.Dispose();
            }
        }

        private static string BuildMessage(LaunchReport report, string locale)
        {
            if (report.Complete)
            {
                if (!locale.Equals("zh-CN", StringComparison.OrdinalIgnoreCase)) return "English mode started.";
                if (report.LocaleUiConfirmed) return "Done: Chinese UI and menus active.";
                if (report.LocaleDetail != null && report.LocaleDetail.IndexOf("ui-not-rendered", StringComparison.Ordinal) >= 0)
                    return "Done: Chinese setting active and menus patched (window not painted when checked; reopen Codex if the UI still looks English).";
                return "Done: Chinese setting active and menus patched (UI still looks English; see log).";
            }
            if (report.LocaleApplied) return "Chinese setting active, menu needs review.";
            if (report.MenuApplied && locale.Equals("zh-CN", StringComparison.OrdinalIgnoreCase)) return "Menu patched, language setting not confirmed; see log.";
            return "Language setting and menu not fully verified; see log.";
        }

        private static async Task<string> ApplyLocaleOnSessionAsync(DevToolsSession session, string locale, bool allowReload)
        {
            // 冷启动时渲染进程的 app-services / 设置服务尚未就绪，直接写会得到
            // "Settings persistence is not initialized"，因此先等能力就绪再写。
            var modern = await WaitForAppServicesAsync(session, ServiceReadyTimeout);
            var modernAvailable = HasStatus(modern, "ok");
            AppLog.Write("locale.services " + (modern ?? "<null>"));
            var needsReloadPath = allowReload && locale.StartsWith("zh", StringComparison.OrdinalIgnoreCase) && !modernAvailable;

            if (!needsReloadPath)
            {
                return await ApplyLocaleWithRetryAsync(session, locale, allowReload);
            }

            // 旧版回退路径：必须等待页面 reload 完成，否则后续菜单/验证会落在刷新前的旧页面上。
            var token = Guid.NewGuid().ToString("N");
            try { await session.EvaluateAsync("window.__codexZhReloadToken = " + SerializeString(token) + ";", false, ProbeTimeout); }
            catch (Exception ex) { AppLog.Write("locale.reload.token.failed " + ex.Message); }

            var bootstrap = LocalizationScripts.BuildI18nBootstrap();
            var identifier = await session.InstallNewDocumentScriptAsync(bootstrap, NewDocumentTimeout);
            AppLog.Write("newdocument.installed id=" + (identifier ?? "null"));
            var bootstrapResult = await session.EvaluateAsync(bootstrap + ";\n" + BuildBootstrapWaitScript(), true, BootstrapWaitTimeout);
            AppLog.Write("bootstrap.result " + SafeSerialize(bootstrapResult));

            var setting = await session.EvaluateAsync(LocalizationScripts.BuildLocaleScript(locale), true, LocaleScriptTimeout);
            var settingObject = ParseObject(setting);
            if (ReadBoolean(settingObject, "willReload"))
            {
                var reloaded = await WaitForReloadAsync(session, token, ReloadWaitTimeout);
                AppLog.Write("locale.reload " + (reloaded ? "detected" : "timeout"));
                if (reloaded)
                {
                    var reinjected = await session.EvaluateAsync(bootstrap + ";\n" + BuildBootstrapWaitScript(), true, BootstrapWaitTimeout);
                    AppLog.Write("bootstrap.reinject " + SafeSerialize(reinjected));
                }
            }
            return BuildChineseLocaleDetail(bootstrapResult, identifier, setting);
        }

        private static async Task<string> WaitForAppServicesAsync(DevToolsSession session, TimeSpan timeout)
        {
            var deadline = DateTime.UtcNow.Add(timeout);
            string last = null;
            while (DateTime.UtcNow < deadline)
            {
                try { last = await session.EvaluateAsync(LocalizationScripts.BuildAppServicesProbe(), true, ProbeTimeout); }
                catch (Exception ex) { AppLog.Write("locale.probe.failed " + ex.Message); last = null; }
                if (HasStatus(last, "ok")) return last;
                await Task.Delay(400);
            }
            return last;
        }

        private static async Task<string> ApplyLocaleWithRetryAsync(DevToolsSession session, string locale, bool allowReload)
        {
            var deadline = DateTime.UtcNow.Add(LocaleWriteTimeout);
            var attempt = 0;
            string last = null;
            while (DateTime.UtcNow < deadline)
            {
                attempt++;
                try { last = await session.EvaluateAsync(LocalizationScripts.BuildLocaleScript(locale, allowReload), true, LocaleScriptTimeout); }
                catch (Exception ex) { AppLog.Write("locale.write.failed " + ex.Message); last = "write-error=" + ex.Message; }
                if (HasStatus(last, "ok")) return last;
                if (!IsTransientLocaleFailure(last)) return last;
                AppLog.Write("locale.write.retry attempt=" + attempt + " detail=" + last);
                await Task.Delay(500);
            }
            return last;
        }

        private static bool IsTransientLocaleFailure(string detail)
        {
            if (String.IsNullOrEmpty(detail)) return true;
            return detail.IndexOf("not initialized", StringComparison.OrdinalIgnoreCase) >= 0
                || detail.IndexOf("Settings persistence", StringComparison.OrdinalIgnoreCase) >= 0
                || detail.IndexOf("try again", StringComparison.OrdinalIgnoreCase) >= 0
                || detail.IndexOf("write-error", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static async Task<bool> WaitForReloadAsync(DevToolsSession session, string token, TimeSpan timeout)
        {
            var deadline = DateTime.UtcNow.Add(timeout);
            const string script = "(function(){try{return JSON.stringify({token:(window.__codexZhReloadToken||''),ready:(document.readyState||'')});}catch(e){return '';}})()";
            while (DateTime.UtcNow < deadline)
            {
                await Task.Delay(300);
                try
                {
                    var text = await session.EvaluateAsync(script, false, ProbeTimeout);
                    var values = ParseObject(text);
                    if (values == null) continue;
                    var current = ReadString(values, "token");
                    var ready = ReadString(values, "ready");
                    if (!String.Equals(current, token, StringComparison.Ordinal) && String.Equals(ready, "complete", StringComparison.OrdinalIgnoreCase)) return true;
                }
                catch (Exception ex)
                {
                    // reload 期间执行上下文会被销毁，忽略后继续轮询。
                    AppLog.Write("locale.reload.probe " + ex.Message);
                }
            }
            return false;
        }

        private static string BuildChineseLocaleDetail(string bootstrap, string identifier, string setting)
        {
            var settingObject = ParseObject(setting); object status;
            var result = new Dictionary<string, object>
            {
                { "status", settingObject != null && settingObject.TryGetValue("status", out status) ? status : "partial" },
                { "bootstrap", ParseObject(bootstrap) ?? (object)bootstrap },
                { "newDocument", identifier ?? "unknown" },
                { "setting", settingObject ?? (object)setting }
            };
            return SafeSerialize(result);
        }

        private static string BuildBootstrapWaitScript()
        {
            return @"(async function () {
  var started = Date.now();
  while (Date.now() - started < 10000) {
    var state = window.__codexZhI18nState || {};
    if ((state.patchedClients || 0) > 0 && (state.patchedConfigs || 0) > 0) break;
    await new Promise(function (resolve) { window.setTimeout(resolve, 100); });
  }
  var finalState = window.__codexZhI18nState || {};
  return JSON.stringify({
    status: (finalState.patchedClients || 0) > 0 && (finalState.patchedConfigs || 0) > 0 ? 'ok' : 'partial',
    configId: '" + Constants.StatsigConfigId + @"',
    enable_i18n: true,
    locale_source: 'SYSTEM',
    patchedClients: finalState.patchedClients || 0,
    patchedConfigs: finalState.patchedConfigs || 0
  });
})()";
        }

        private const string InspectorCloseScript = @"(function () {
  try {
    var mod = null;
    if (typeof require === 'function') { mod = require('inspector'); }
    else if (typeof process !== 'undefined' && process.mainModule && process.mainModule.require) { mod = process.mainModule.require('inspector'); }
    if (!mod || typeof mod.close !== 'function') return JSON.stringify({ status: 'unavailable' });
    mod.close();
    return JSON.stringify({ status: 'ok' });
  } catch (error) {
    return JSON.stringify({ status: 'error', error: String(error) });
  }
})()";

        private static async Task<string> VerifyLocaleAsync(DevToolsSession session, string locale)
        {
            return await session.EvaluateAsync(LocalizationScripts.BuildLocaleVerification(locale), true, VerificationTimeout);
        }

        private static bool IsPortListening(int port, int timeoutMs)
        {
            try
            {
                using (var client = new System.Net.Sockets.TcpClient())
                {
                    var task = client.ConnectAsync("127.0.0.1", port);
                    return task.Wait(timeoutMs) && client.Connected;
                }
            }
            catch
            {
                return false;
            }
        }

        private static async Task CloseInspectorAsync(int inspectorPort)
        {
            if (!IsPortListening(inspectorPort, 500))
            {
                AppLog.Write("inspector.close.skipped reason=port-closed port=" + inspectorPort);
                return;
            }
            try
            {
                var target = await DevToolsClient.WaitForTargetAsync(inspectorPort, "node", InspectorTargetWaitTimeout);
                using (var inspector = DevToolsClient.CreateSession(target.WebSocketDebuggerUrl))
                {
                    await inspector.ConnectAsync(InspectorTargetWaitTimeout);
                    var result = await inspector.EvaluateAsync(InspectorCloseScript, false, InspectorTargetWaitTimeout);
                    AppLog.Write("inspector.close " + result);
                }
            }
            catch (Exception ex)
            {
                AppLog.Write("inspector.close.skipped " + ex.Message);
            }
        }

        private static async Task<DevToolsTarget> WaitForRendererTargetAsync(int port, TimeSpan timeout)
        {
            var deadline = DateTime.UtcNow.Add(timeout);
            DevToolsTarget best = null; var bestScore = Int32.MinValue; Exception lastError = null;
            while (DateTime.UtcNow < deadline)
            {
                try
                {
                    var targets = await DevToolsClient.ListTargetsAsync(port);
                    foreach (var target in targets)
                    {
                        if (String.IsNullOrWhiteSpace(target.WebSocketDebuggerUrl) || (target.Type != "page" && target.Type != "iframe" && target.Type != "webview")) continue;
                        string probe;
                        try
                        {
                            using (var session = DevToolsClient.CreateSession(target.WebSocketDebuggerUrl))
                            { await session.ConnectAsync(ProbeTimeout); probe = await session.EvaluateAsync(RendererProbeScript, false, ProbeTimeout); }
                        }
                        catch (Exception ex) { lastError = ex; continue; }
                        var values = ParseObject(probe);
                        if (values == null || !ReadBoolean(values, "codexZhProbe")) continue;
                        var hasBridge = ReadBoolean(values, "hasBridge"); var hasRoot = ReadBoolean(values, "hasAppRoot"); var textLength = ReadInt(values, "textLength");
                        var score = (hasBridge ? 10000 : 0) + (hasRoot ? 1000 : 0) + textLength;
                        if (score > bestScore) { best = target; bestScore = score; }
                        if (hasBridge && (hasRoot || textLength >= 40)) { AppLog.Write("renderer.ready type=" + target.Type + " url=" + target.Url + " bridge=" + hasBridge + " root=" + hasRoot + " text_length=" + textLength); return target; }
                    }
                }
                catch (Exception ex) { lastError = ex; }
                await Task.Delay(300);
            }
            if (best != null && bestScore >= 10000) { AppLog.Write("renderer.fallback type=" + best.Type + " url=" + best.Url); return best; }
            var suffix = lastError == null ? String.Empty : " last error: " + lastError.Message;
            throw new TimeoutException("Renderer page not found." + suffix);
        }

        private const string RendererProbeScript = @"(function () {
  var text = document.body ? document.body.innerText || '' : '';
  return JSON.stringify({
    codexZhProbe: true,
    hasBridge: !!(window.electronBridge && typeof window.electronBridge.sendMessageFromView === 'function'),
    hasAppRoot: !!document.querySelector('#root'),
    textLength: text.length
  });
})()";

        private static async Task<MenuResult> ApplyMenuAsync(DevToolsSession session, int inspectorPort)
        {
            var result = new MenuResult();
            string modern = null;
            try { modern = await session.EvaluateAsync(LocalizationScripts.BuildMenuScript(), true, MenuScriptTimeout); }
            catch (Exception ex) { modern = "application-menu-service-error=" + ex.Message; }

            if (String.IsNullOrWhiteSpace(modern) || !HasStatus(modern, "unavailable") || inspectorPort <= 0)
            {
                result.Detail = String.IsNullOrWhiteSpace(modern) ? SerializeUnavailable("menu-script-empty", null, null) : modern;
                return result;
            }

            try
            {
                var target = await DevToolsClient.WaitForTargetAsync(inspectorPort, "node", InspectorTargetWaitTimeout);
                AppLog.Write("main.target type=" + target.Type + " title=" + target.Title);
                using (var inspector = DevToolsClient.CreateSession(target.WebSocketDebuggerUrl))
                {
                    await inspector.ConnectAsync(MenuScriptTimeout);
                    result.Detail = await inspector.EvaluateAsync(LocalizationScripts.BuildMenuScript(), true, MenuScriptTimeout);
                    result.UsedInspector = true;
                }
            }
            catch (Exception ex)
            {
                result.Detail = SerializeUnavailable("menu-verification-unavailable", modern, ex.Message);
            }
            return result;
        }

        private static string SerializeUnavailable(string reason, string renderer, string inspector)
        {
            var serializer = new JavaScriptSerializer();
            var payload = new Dictionary<string, object> { { "status", "unavailable" }, { "reason", reason } };
            if (!String.IsNullOrWhiteSpace(renderer)) payload["renderer"] = renderer;
            if (!String.IsNullOrWhiteSpace(inspector)) payload["inspector"] = inspector;
            return serializer.Serialize(payload);
        }

        internal static bool HasStatus(string json, string expected)
        {
            if (String.IsNullOrWhiteSpace(json)) return false;
            try
            {
                var serializer = new JavaScriptSerializer();
                var values = serializer.Deserialize<Dictionary<string, object>>(json);
                object status;
                if (values != null && values.TryGetValue("status", out status) && String.Equals(Convert.ToString(status), expected, StringComparison.OrdinalIgnoreCase)) return true;
            }
            catch { }
            return false;
        }

        private static string JoinDetails(string first, string second)
        {
            if (String.IsNullOrWhiteSpace(first)) return second;
            if (String.IsNullOrWhiteSpace(second)) return first;
            return first + "; " + second;
        }

        private static void ReportProgress(Action<string> callback, string message)
        {
            if (callback == null) return;
            try { callback(message); }
            catch { }
        }

        private static Dictionary<string, object> ParseObject(string json)
        {
            if (String.IsNullOrWhiteSpace(json)) return null;
            try
            {
                var serializer = new JavaScriptSerializer();
                return serializer.Deserialize<Dictionary<string, object>>(json);
            }
            catch { return null; }
        }

        private static string SerializeString(string value)
        {
            return new JavaScriptSerializer().Serialize(value ?? String.Empty);
        }

        private static bool ReadBoolean(Dictionary<string, object> values, string key)
        {
            object value;
            return values != null && values.TryGetValue(key, out value) && value is bool && (bool)value;
        }

        private static int ReadInt(Dictionary<string, object> values, string key)
        {
            object value;
            return values != null && values.TryGetValue(key, out value) ? Convert.ToInt32(value) : 0;
        }

        private static string ReadString(Dictionary<string, object> values, string key)
        {
            object value;
            return values != null && values.TryGetValue(key, out value) && value != null ? Convert.ToString(value) : null;
        }

        private static string SafeSerialize(object obj)
        {
            if (obj == null) return "null";
            try
            {
                var serializer = new JavaScriptSerializer();
                return serializer.Serialize(obj);
            }
            catch { return Convert.ToString(obj); }
        }
    }
}
