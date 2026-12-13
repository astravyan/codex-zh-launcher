using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

// 最小化 Codex 汉化启动器：双击直接以简体中文启动 Codex Desktop。

[assembly: System.Reflection.AssemblyTitle("Codex 汉化启动器（精简版）")]
[assembly: System.Reflection.AssemblyDescription("一键以简体中文启动 Codex Desktop")]
[assembly: System.Reflection.AssemblyProduct("Codex 汉化启动器")]
[assembly: System.Reflection.AssemblyCopyright("Copyright 2026")]

namespace CodexZhLauncher
{
    internal static class Program
    {
        private static readonly string[] KnownCommands =
        {
            "--help", "-h", "--set-path", "--clear-path", "--self-test", "--diagnose",
            "--detect", "--localize-running", "--launch-zh", "--launch-en"
        };

        private static int Main(string[] args)
        {
            AppLog.Write("launcher.version=" + AppLog.Version + " args=" + (args == null ? String.Empty : String.Join(" ", args)));
            bool quiet;
            string command;
            string[] rest;
            ParseArguments(args, out command, out rest, out quiet);

            int exitCode = 0;
            string[] outLines = null;
            string errLine = null;

            if (!IsKnownCommand(command))
            {
                errLine = "error: unknown argument '" + command + "' (use --help)";
                exitCode = 64;
            }
            else
            {
                try
                {
                    outLines = RunCommand(command, rest, out exitCode);
                }
                catch (Exception ex)
                {
                    AppLog.Write("command.failed " + ex);
                    errLine = "error: " + ex.Message;
                    outLines = null;
                    exitCode = 1;
                }
            }

            if (outLines != null)
            {
                foreach (var line in outLines) SafeWriteLine(line, false);
            }
            if (errLine != null)
            {
                SafeWriteLine(errLine, true);
                AppLog.Write("error " + errLine);
            }

            if (exitCode != 0 && !quiet && NativeMethods.GetConsoleWindow() == IntPtr.Zero) ShowErrorDialog(errLine, outLines);
            return exitCode;
        }

        private static void ParseArguments(string[] args, out string command, out string[] rest, out bool quiet)
        {
            quiet = false;
            command = null;
            var remainder = new List<string>();
            if (args != null)
            {
                foreach (var raw in args)
                {
                    var value = raw ?? String.Empty;
                    if (value.Equals("--quiet", StringComparison.OrdinalIgnoreCase)) { quiet = true; continue; }
                    if (command == null) { command = value; continue; }
                    remainder.Add(value);
                }
            }
            if (String.IsNullOrEmpty(command)) command = "--launch-zh";
            if (!command.StartsWith("-", StringComparison.Ordinal)) command = "--launch-zh";
            command = command.ToLowerInvariant();
            rest = remainder.ToArray();
        }

        private static bool IsKnownCommand(string command)
        {
            foreach (var known in KnownCommands)
            {
                if (String.Equals(known, command, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        private static void ShowErrorDialog(string errLine, string[] outLines)
        {
            var text = new StringBuilder();
            if (!String.IsNullOrEmpty(errLine)) text.AppendLine(errLine);
            if (outLines != null)
            {
                foreach (var line in outLines)
                {
                    if (!String.IsNullOrEmpty(line)) text.AppendLine(line);
                }
            }
            text.AppendLine();
            text.AppendLine("日志：" + AppLog.FilePath);
            if (!String.IsNullOrEmpty(AppLog.LastError)) text.AppendLine("日志写入异常：" + AppLog.LastError);
            text.AppendLine("排查：命令行执行  --diagnose  可输出完整环境报告。");
            NativeMethods.ShowError(text.ToString(), "Codex 汉化启动器");
        }

        private static bool SafeWriteLine(string line, bool isError)
        {
            try
            {
                if (isError) Console.Error.WriteLine(line);
                else Console.WriteLine(line);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static string Preview(string text)
        {
            if (String.IsNullOrEmpty(text)) return "<empty>";
            var one = text.Replace("\r", " ").Replace("\n", " ").Trim();
            return one.Length > 240 ? one.Substring(0, 240) + "..." : one;
        }

        private static string[] RunCommand(string command, string[] args, out int exitCode)
        {
            if (command == "--help" || command == "-h")
            {
                exitCode = 0;
                return new[] {
                    "Codex Chinese Launcher v" + AppLog.Version,
                    "",
                    "Commands:",
                    "  --launch-zh         Launch in Chinese (default)",
                    "  --launch-en         Launch in English",
                    "  --localize-running Apply Chinese to running Codex",
                    "  --detect            Show Codex installation info",
                    "  --diagnose          Print environment/log/Store diagnostics",
                    "  --set-path <exe>    Set custom portable path",
                    "  --clear-path        Clear custom path override",
                    "  --self-test         Run built-in tests",
                    "  --help, -h          Show this help",
                    "  --quiet             Suppress error dialogs"
                };
            }
            if (command == "--set-path")
            {
                if (args.Length < 1 || String.IsNullOrWhiteSpace(args[0]))
                    throw new InvalidOperationException("Usage: --set-path <path-to-Codex.exe>");
                var custom = CodexDiscovery.UsePortableExecutable(args[0]);
                exitCode = 0;
                return new[] { "Path set: " + custom.ExecutablePath };
            }
            if (command == "--clear-path")
            {
                CodexDiscovery.ClearPortableOverride();
                exitCode = 0;
                return new[] { "Path cleared." };
            }
            if (command == "--self-test")
            {
                var result = LocalizationScripts.SelfTest();
                exitCode = 0;
                return new[] { "Self-test: " + result };
            }
            if (command == "--diagnose")
            {
                exitCode = 0;
                return Diagnose();
            }

            var install = CodexDiscovery.DetectAsync().GetAwaiter().GetResult();
            if (install == null)
                throw new InvalidOperationException("未检测到 Codex Desktop（Microsoft Store 或便携版）。");
            AppLog.Write("codex.detected kind=" + install.Kind + " version=" + install.Version + " location=" + install.InstallLocation);

            if (command == "--detect")
            {
                exitCode = 0;
                return new[]
                {
                    "codex=" + install.Kind + "; version=" + install.Version +
                    "; location=" + install.InstallLocation +
                    "; aumid=" + (install.AppUserModelId ?? "-")
                };
            }

            if (command == "--localize-running")
            {
                var rpt = LocalizationRuntime.LocalizeRunningAsync(install).GetAwaiter().GetResult();
                exitCode = rpt.Complete ? 0 : 2;
                return ReportLines(rpt);
            }

            var locale = command == "--launch-en" ? "en-US" : "zh-CN";
            var report = LocalizationRuntime.LaunchAsync(install, locale).GetAwaiter().GetResult();
            exitCode = report.Complete ? 0 : 2;
            return ReportLines(report);
        }

        private static string[] Diagnose()
        {
            var lines = new List<string>();
            lines.Add("version=" + AppLog.Version);
            try { lines.Add("base_dir=" + AppDomain.CurrentDomain.BaseDirectory); } catch { }
            lines.Add("cwd=" + Environment.CurrentDirectory);
            lines.Add("local_appdata=" + Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
            lines.Add("log_primary=" + AppLog.PrimaryFilePath);

            string logError;
            var logOk = AppLog.CanWrite(out logError);
            lines.Add("log_write=" + (logOk ? "ok" : "FAIL " + logError));
            lines.Add("log_effective=" + AppLog.FilePath);

            lines.Add("exe_integrity=" + IntegrityLabel());

            var shell = ProcessRunner.PowerShellPath;
            lines.Add("powershell=" + shell);
            try { lines.Add("powershell_exists=" + File.Exists(shell)); } catch { }

            CodexInstall store = null;
            string storeError = null;
            try { store = CodexDiscovery.DetectStorePackageAsync(false).GetAwaiter().GetResult(); }
            catch (Exception ex) { storeError = ex.Message; }
            lines.Add("store_exit=" + CodexDiscovery.LastStoreExit);
            lines.Add("store_stdout=" + Preview(CodexDiscovery.LastStoreStdout));
            lines.Add("store_stderr=" + Preview(CodexDiscovery.LastStoreStderr));
            if (storeError != null) lines.Add("store_result=ERROR " + storeError);
            else if (store == null) lines.Add("store_result=no-package(not-installed)");
            else lines.Add("store_result=" + store.Kind + " version=" + store.Version + " location=" + store.InstallLocation);

            return lines.ToArray();
        }

        /// <summary>
        /// 读取 exe 的强制完整性标签。沙箱/受限目录（如带 Low Mandatory Level 的工作区）
        /// 会让进程降为低完整性：AppX 查询与 %LOCALAPPDATA% 写入都会被拒绝。
        /// </summary>
        private static string IntegrityLabel()
        {
            try
            {
                var exe = System.Reflection.Assembly.GetExecutingAssembly().Location;
                var result = ProcessRunner.RunAsync("icacls", "\"" + exe + "\"", TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
                var text = (result.Output ?? String.Empty) + " " + (result.Error ?? String.Empty);
                if (text.IndexOf("Low Mandatory Level", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "low (沙箱目录：AppX 与 AppData 会被拒绝，请换普通路径运行)";
                if (text.IndexOf("Medium Mandatory Level", StringComparison.OrdinalIgnoreCase) >= 0) return "medium";
                if (text.IndexOf("High Mandatory Level", StringComparison.OrdinalIgnoreCase) >= 0) return "high";
                return "unlabeled/normal";
            }
            catch (Exception ex)
            {
                return "unknown (" + ex.Message + ")";
            }
        }

        private static string[] ReportLines(LaunchReport report)
        {
            return new[]
            {
                report.Message,
                "pid=" + report.ProcessId + "; renderer_port=" + report.RendererPort +
                    "; inspector_port=" + report.InspectorPort,
                "locale=" + report.LocaleApplied + "; menu=" + report.MenuApplied,
                report.LocaleDetail,
                report.MenuDetail
            };
        }
    }
}
