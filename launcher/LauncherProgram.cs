using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyTitle("Codex 中文启动器")]
[assembly: System.Reflection.AssemblyDescription("双击启动，直接进入简体中文 Codex；代理导致中文门控失效时自动修复")]
[assembly: System.Reflection.AssemblyCompany("Codex Localization Enhancer Community")]
[assembly: System.Reflection.AssemblyProduct("Codex 中文启动器")]
[assembly: System.Reflection.AssemblyCopyright("Copyright 2026")]
[assembly: System.Reflection.AssemblyVersion("1.1.3.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.1.3.0")]

namespace CodexZhLauncher
{
    // 一次性启动器：双击 -> 等待旧进程退净 -> 自动修复 -> 直接进入中文 Codex。
    // 打扰策略：默认静默；修复提示用托盘气泡（非模态）；只有"别人的活动会话需要关闭"
    // 和"最终失败"才用模态弹窗。
    internal static class LauncherProgram
    {
        private static readonly JavaScriptSerializer Serializer = new JavaScriptSerializer();
        private static readonly TimeSpan SettleTimeout = TimeSpan.FromSeconds(25);
        private static bool _headless;
        private static bool _checkOnly;
        private static bool _assumeYes;
        private static bool _verbose;
        private static bool _autoRestart;
        private static bool _autoRestartSet;
        private static string _settingsPath;
        private static string _sessionPath;

        [DllImport("kernel32.dll")]
        private static extern bool AttachConsole(int processId);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int command);

        [STAThread]
        private static void Main(string[] args)
        {
            if (args.Length > 0)
            {
                try { AttachConsole(-1); } catch { }
                try { Console.OutputEncoding = Encoding.UTF8; } catch { }
            }
            ParseArgs(args);
            if (_settingsPath == null)
            {
                _settingsPath = Path.Combine(AppLog.DirectoryPath, "oneclick-settings.json");
                _sessionPath = Path.Combine(AppLog.DirectoryPath, "oneclick-session.json");
            }
            LoadSettings();
            if (_autoRestartSet) SaveSettings();

            for (int i = 0; i < args.Length; i++)
            {
                if (!String.Equals(args[i], "--test-notice", StringComparison.OrdinalIgnoreCase)) continue;
                TrayNotice.Show("Codex 中文启动器", "这是托盘气泡提示：修复完成后几秒自动消失，不抢焦点。");
                return;
            }
            var explain = FindArgValue(args, "--explain-repair");
            if (explain != null)
            {
                var probe = new LaunchReport { LocaleDetail = explain };
                Print("repaired=" + (RepairWasApplied(probe) ? "yes" : "no"));
                Print("failure=" + DescribeFailure(explain));
                return;
            }

            int code;
            try
            {
                code = RunAsync(args).GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                AppLog.Write("launcher.fatal " + ex);
                code = Fail("启动失败", ex.Message + "\n\n日志：" + AppLog.FilePath);
            }
            Environment.ExitCode = code;
        }

        private static void ParseArgs(string[] args)
        {
            for (int i = 0; i < args.Length; i++)
            {
                var arg = (args[i] ?? String.Empty).ToLowerInvariant();
                if (arg == "--no-dialogs") _headless = true;
                else if (arg == "--check") { _headless = true; _checkOnly = true; }
                else if (arg == "--yes") _assumeYes = true;
                else if (arg == "--verbose") _verbose = true;
                else if (arg == "--auto-restart") { _autoRestart = true; _autoRestartSet = true; }
                else if (arg == "--ask") { _autoRestart = false; _autoRestartSet = true; }
            }
        }

        private static async Task<int> RunAsync(string[] args)
        {
            var portable = FindArgValue(args, "--exe");
            if (!String.IsNullOrWhiteSpace(portable)) CodexDiscovery.UsePortableExecutable(portable);
            AppLog.Write("launcher.begin autoRestart=" + _autoRestart);

            CodexInstall install;
            try
            {
                install = await CodexDiscovery.DetectAsync();
            }
            catch (Exception ex)
            {
                return Fail("无法检测 Codex", ex.Message + "\n\n日志：" + AppLog.FilePath);
            }
            if (install == null || !install.IsValid)
                return Fail("未检测到 Codex Desktop",
                    "请先安装 Microsoft Store 版 Codex。\n便携版可用 --exe \"路径\\Codex.exe\" 启动本工具。");

            if (_checkOnly)
            {
                Print("codex=found");
                Print("kind=" + install.Kind);
                Print("version=" + install.Version);
                Print("running=" + CodexDiscovery.CountRunningCodexProcesses(install));
                Print("autoRestart=" + _autoRestart);
                Print("gate=" + (LocalizationRuntime.SimulateEnglishGate ? "simulated-english" : "forced-enabled"));
                Print("log=" + AppLog.FilePath);
                return 0;
            }

            var report = await AcquireSessionAsync(install);
            if (report == null && CodexDiscovery.CountRunningCodexProcesses(install) > 0)
            {
                // 25 秒都没退干净，且没有可用的汉化接口：只剩"别人的活动会话"这一种解释。
                var ours = IsOurSessionAlive(install);
                AppLog.Write("launcher.settle.timeout running=" + CodexDiscovery.CountRunningCodexProcesses(install) +
                    " ours=" + ours);
                if (!ours && !_autoRestart)
                {
                    if (!Confirm("Codex 正在运行",
                        "已等待 " + (int)SettleTimeout.TotalSeconds + " 秒，仍有一个不是本启动器打开的 Codex 会话在运行，" +
                        "它没有可用于汉化的本地接口。\n\n是否关闭它并重新以中文启动？\n请先保存正在编辑的内容。"))
                        return Cancelled("未关闭 Codex。稍后关闭它再双击本启动器即可。");
                }
                var shutdown = await ShutdownAsync(install);
                if (shutdown == null) return 2;
            }

            if (report == null || !report.LocaleApplied)
                report = await LocalizationRuntime.LaunchAsync(install, "zh-CN", Progress);

            if (!report.LocaleApplied && ExtractReason(report.LocaleDetail) == "ui-not-rendered")
            {
                for (int attempt = 1; attempt <= 2 && !report.LocaleApplied; attempt++)
                {
                    AppLog.Write("launcher.wait-render attempt=" + attempt);
                    await Task.Delay(10000);
                    try
                    {
                        var again = await LocalizationRuntime.LocalizeRunningAsync(install, Progress);
                        if (again != null) report = again;
                    }
                    catch (Exception ex)
                    {
                        AppLog.Write("launcher.wait-render.failed " + ex.Message);
                    }
                }
            }

            return Finish(report);
        }

        // 先给旧进程一个退出的机会：退出中（文件锁、托盘关闭）时绝不弹窗。
        private static async Task<LaunchReport> AcquireSessionAsync(CodexInstall install)
        {
            var deadline = DateTime.UtcNow + SettleTimeout;
            while (DateTime.UtcNow < deadline)
            {
                var running = CodexDiscovery.CountRunningCodexProcesses(install);
                if (running == 0) return null;
                var attached = await TryAttachAsync(install);
                if (attached != null && attached.LocaleApplied) return attached;
                if (attached != null) return attached; // 已连上但界面没确认：交给后续重试
                await Task.Delay(800);
            }
            return null;
        }

        private static async Task<LaunchReport> TryAttachAsync(CodexInstall install)
        {
            for (int attempt = 1; attempt <= 3; attempt++)
            {
                try
                {
                    var report = await LocalizationRuntime.LocalizeRunningAsync(install, Progress);
                    if (report != null) return report;
                }
                catch (Exception ex)
                {
                    AppLog.Write("launcher.attach.attempt" + attempt + " " + ex.Message);
                }
                if (attempt < 3) await Task.Delay(1000);
            }
            return null;
        }

        private static async Task<CodexShutdownReport> ShutdownAsync(CodexInstall install)
        {
            var shutdown = await CodexProcessManager.ShutdownAsync(
                install, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(8), Progress);
            AppLog.Write("launcher.shutdown graceful=" + shutdown.GracefulExited +
                " forced=" + shutdown.ForceTerminated + " remaining=" + shutdown.RemainingCount);
            if (!shutdown.Success)
            {
                Fail("无法关闭 Codex",
                    "仍有 " + shutdown.RemainingCount + " 个进程未退出。请从托盘完全退出 Codex 后重试。\n\n日志：" + AppLog.FilePath);
                return null;
            }
            await Task.Delay(1200);
            return shutdown;
        }

        private static int Finish(LaunchReport report)
        {
            var repaired = RepairWasApplied(report);
            AppLog.Write("launcher.finish locale=" + report.LocaleApplied + " menu=" + report.MenuApplied +
                " repaired=" + repaired);
            SaveSession(report);

            if (report.LocaleApplied && report.MenuApplied)
            {
                if (repaired) Notice("已自动修复并进入中文界面",
                    "代理把 Codex 的中文开关（enable_i18n）关掉了，已自动修复。");
                else AppLog.Write("launcher.silent-success");
                BringToFront();
                return 0;
            }
            if (report.LocaleApplied)
            {
                Notice("界面已是中文", "原生菜单有未覆盖的标签，界面与输入不受影响。");
                BringToFront();
                return 0;
            }
            return Fail("中文界面未能确认", DescribeFailure(report.LocaleDetail) + "\n\n日志：" + AppLog.FilePath);
        }

        private static bool RepairWasApplied(LaunchReport report)
        {
            var state = ParseGateState(report == null ? null : report.LocaleDetail);
            if (state == null) return false;
            object patched;
            if (!state.TryGetValue("patchedClients", out patched) || Convert.ToInt32(patched) <= 0) return false;
            object observed;
            return state.TryGetValue("observedEnableI18n", out observed) &&
                observed != null && !Convert.ToBoolean(observed);
        }

        private static Dictionary<string, object> ParseGateState(string detail)
        {
            if (String.IsNullOrWhiteSpace(detail)) return null;
            var index = detail.LastIndexOf("gateState=", StringComparison.Ordinal);
            if (index < 0) return null;
            var json = detail.Substring(index + "gateState=".Length).Trim();
            try { return Serializer.Deserialize<Dictionary<string, object>>(json); }
            catch { return null; }
        }

        private static string DescribeFailure(string detail)
        {
            var reason = ExtractReason(detail);
            if (reason == "ui-not-rendered")
                return "Codex 首屏没有渲染出来（常见于网络/代理不稳定）。请确认网络通畅后重试。";
            if (reason == "ui-language-not-confirmed")
                return "界面已渲染但仍是英文。请把日志发给开发者，日志里包含服务端的原始开关值。";
            if (String.IsNullOrWhiteSpace(reason)) return "未能确认中文界面，详见运行日志。";
            return "原因：" + reason;
        }

        private static string ExtractReason(string detail)
        {
            if (String.IsNullOrWhiteSpace(detail)) return null;
            var start = detail.IndexOf("verification=", StringComparison.Ordinal);
            if (start < 0) return null;
            start += "verification=".Length;
            var end = detail.IndexOf("; gateState=", start, StringComparison.Ordinal);
            var json = end < 0 ? detail.Substring(start) : detail.Substring(start, end - start);
            try
            {
                var values = Serializer.Deserialize<Dictionary<string, object>>(json);
                object reason;
                if (values != null && values.TryGetValue("reason", out reason) && reason != null)
                    return Convert.ToString(reason);
            }
            catch { }
            return null;
        }

        private static void SaveSession(LaunchReport report)
        {
            try
            {
                if (report == null || !report.Started || report.ProcessId == 0) return;
                var state = new Dictionary<string, object>();
                state["pid"] = report.ProcessId;
                state["rendererPort"] = report.RendererPort;
                state["inspectorPort"] = report.InspectorPort;
                state["startTicks"] = report.SessionProcess == null ? 0 : report.SessionProcess.StartTimeUtcTicks;
                state["exe"] = report.SessionProcess == null ? "" : (report.SessionProcess.ExecutablePath ?? "");
                File.WriteAllText(_sessionPath, Serializer.Serialize(state), new UTF8Encoding(false));
            }
            catch (Exception ex) { AppLog.Write("launcher.session.save.failed " + ex.Message); }
        }

        private static bool IsOurSessionAlive(CodexInstall install)
        {
            try
            {
                if (!File.Exists(_sessionPath)) return false;
                var state = Serializer.Deserialize<Dictionary<string, object>>(File.ReadAllText(_sessionPath));
                if (state == null) return false;
                object pidValue;
                if (!state.TryGetValue("pid", out pidValue) || pidValue == null) return false;
                var pid = Convert.ToInt32(pidValue);
                foreach (var process in CodexProcessManager.Scan(install).Verified)
                {
                    if (process.Id != pid) continue;
                    object ticks;
                    if (state.TryGetValue("startTicks", out ticks) && ticks != null &&
                        Convert.ToInt64(ticks) != 0 && Convert.ToInt64(ticks) != process.StartTimeUtcTicks)
                        return false; // PID 被复用
                    return true;
                }
            }
            catch (Exception ex) { AppLog.Write("launcher.session.read.failed " + ex.Message); }
            return false;
        }

        private static void LoadSettings()
        {
            try
            {
                if (!_autoRestartSet && File.Exists(_settingsPath))
                {
                    var values = Serializer.Deserialize<Dictionary<string, object>>(File.ReadAllText(_settingsPath));
                    object auto;
                    if (values != null && values.TryGetValue("autoRestart", out auto) && auto != null)
                        _autoRestart = Convert.ToBoolean(auto);
                }
            }
            catch (Exception ex) { AppLog.Write("launcher.settings.failed " + ex.Message); }
            if (_autoRestartSet) return;
            var env = Environment.GetEnvironmentVariable("CODEX_ZH_AUTO_RESTART");
            if (String.Equals(env, "1", StringComparison.Ordinal)) _autoRestart = true;
        }

        private static void SaveSettings()
        {
            try
            {
                var values = new Dictionary<string, object>();
                values["autoRestart"] = _autoRestart;
                File.WriteAllText(_settingsPath, Serializer.Serialize(values), new UTF8Encoding(false));
                AppLog.Write("launcher.settings.saved autoRestart=" + _autoRestart);
            }
            catch (Exception ex) { AppLog.Write("launcher.settings.save.failed " + ex.Message); }
        }

        private static void BringToFront()
        {
            try
            {
                foreach (var process in Process.GetProcessesByName("ChatGPT"))
                {
                    if (process.MainWindowHandle == IntPtr.Zero) continue;
                    ShowWindow(process.MainWindowHandle, 9);
                    SetForegroundWindow(process.MainWindowHandle);
                    return;
                }
            }
            catch (Exception ex) { AppLog.Write("launcher.focus.failed " + ex.Message); }
        }

        private static string FindArgValue(string[] args, string name)
        {
            for (int i = 0; i + 1 < args.Length; i++)
                if (String.Equals(args[i], name, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
            return null;
        }

        private static void Progress(string message)
        {
            AppLog.Write("launcher.progress " + message);
            if (_verbose) Print(message);
        }

        private static void Print(string message) { Console.WriteLine(message); }

        private static int Cancelled(string message)
        {
            AppLog.Write("launcher.cancelled " + message);
            if (_headless) Print("cancelled: " + message);
            return 3;
        }

        private static int Fail(string title, string message)
        {
            AppLog.Write("launcher.fail " + title + " :: " + message);
            if (_headless) { Print("error: " + title + " :: " + message); return 2; }
            System.Windows.MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Error);
            return 2;
        }

        // 非模态提示：托盘气泡，几秒后自己消失，不抢焦点。
        private static void Notice(string title, string message)
        {
            AppLog.Write("launcher.notice " + title);
            if (_headless || _verbose) Print("notice: " + title + " :: " + message);
            TrayNotice.Show(title, message);
        }

        private static bool Confirm(string title, string message)
        {
            AppLog.Write("launcher.confirm " + title);
            if (_headless) { Print("confirm: " + title + " -> " + (_assumeYes ? "yes" : "no")); return _assumeYes; }
            return System.Windows.MessageBox.Show(message, title, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
        }
    }

    internal static class TrayNotice
    {
        public static void Show(string title, string message)
        {
            try
            {
                var thread = new Thread(delegate()
                {
                    try
                    {
                        using (var notify = new NotifyIcon())
                        using (var timer = new System.Windows.Forms.Timer())
                        {
                            notify.Icon = Icon.ExtractAssociatedIcon(System.Windows.Forms.Application.ExecutablePath);
                            notify.Text = "Codex 中文启动器";
                            notify.Visible = true;
                            notify.BalloonTipTitle = title;
                            notify.BalloonTipText = message;
                            notify.BalloonTipIcon = ToolTipIcon.Info;
                            notify.ShowBalloonTip(5000);
                            var context = new System.Windows.Forms.ApplicationContext();
                            timer.Interval = 6500;
                            timer.Tick += delegate { timer.Stop(); context.ExitThread(); };
                            timer.Start();
                            System.Windows.Forms.Application.Run(context);
                            notify.Visible = false;
                        }
                    }
                    catch (Exception ex) { AppLog.Write("launcher.notice.failed " + ex.Message); }
                });
                thread.IsBackground = true;
                thread.SetApartmentState(ApartmentState.STA);
                thread.Start();
                thread.Join(TimeSpan.FromSeconds(8));
            }
            catch (Exception ex) { AppLog.Write("launcher.notice.thread.failed " + ex.Message); }
        }
    }
}
