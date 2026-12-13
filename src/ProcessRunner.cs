using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace CodexZhLauncher
{
    internal static class ProcessRunner
    {
        private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(30);
        private static string _powerShellPath;

        /// <summary>解析 powershell.exe 的绝对路径；找不到时回退到 PATH 查找。</summary>
        public static string PowerShellPath
        {
            get
            {
                if (!String.IsNullOrEmpty(_powerShellPath)) return _powerShellPath;
                try
                {
                    var systemRoot = Environment.GetEnvironmentVariable("SystemRoot");
                    if (String.IsNullOrEmpty(systemRoot))
                        systemRoot = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                    if (!String.IsNullOrEmpty(systemRoot))
                    {
                        var candidate = Path.Combine(systemRoot, "System32", "WindowsPowerShell", "v1.0", "powershell.exe");
                        if (File.Exists(candidate))
                        {
                            _powerShellPath = candidate;
                            return _powerShellPath;
                        }
                    }
                }
                catch
                {
                    // 回退到 PATH 查找
                }
                _powerShellPath = "powershell.exe";
                return _powerShellPath;
            }
        }

        public static Task<ProcessResult> RunAsync(string fileName, string arguments)
        {
            return RunAsync(fileName, arguments, DefaultTimeout);
        }

        public static async Task<ProcessResult> RunAsync(string fileName, string arguments, TimeSpan timeout)
        {
            if (timeout <= TimeSpan.Zero) timeout = DefaultTimeout;
            var startInfo = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };

            Process process;
            try
            {
                process = Process.Start(startInfo);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(
                    "无法启动进程 " + fileName + "：" + ex.GetType().Name + ": " + ex.Message, ex);
            }
            if (process == null)
                throw new InvalidOperationException("无法启动进程 " + fileName + "：返回句柄为空。");

            using (process)
            {
                var outputTask = process.StandardOutput.ReadToEndAsync();
                var errorTask = process.StandardError.ReadToEndAsync();
                var exitTask = Task.Run(delegate { process.WaitForExit(); });
                var finished = await Task.WhenAny(exitTask, Task.Delay(timeout)).ConfigureAwait(false);
                if (finished != exitTask)
                {
                    try { process.Kill(); } catch { }
                    try { await Task.WhenAny(exitTask, Task.Delay(TimeSpan.FromSeconds(3))).ConfigureAwait(false); } catch { }
                    AppLog.Write("process.timeout file=" + fileName + " timeout_ms=" + (int)timeout.TotalMilliseconds);
                    return new ProcessResult
                    {
                        ExitCode = -1,
                        Output = ReadQuietly(outputTask),
                        Error = "timeout after " + (int)timeout.TotalSeconds + "s"
                    };
                }
                return new ProcessResult
                {
                    ExitCode = process.ExitCode,
                    Output = await ReadQuietlyAsync(outputTask).ConfigureAwait(false),
                    Error = await ReadQuietlyAsync(errorTask).ConfigureAwait(false)
                };
            }
        }

        public static Task<ProcessResult> RunPowerShellAsync(string script)
        {
            return RunPowerShellAsync(script, DefaultTimeout);
        }

        /// <summary>
        /// 执行 PowerShell 脚本。-Command 是旧版本已验证可用的形式，优先使用；
        /// 失败再退回 -EncodedCommand。两种都失败时把两次证据合并返回，避免"查不到原因"。
        /// </summary>
        public static async Task<ProcessResult> RunPowerShellAsync(string script, TimeSpan timeout)
        {
            var text = script ?? String.Empty;
            var quoted = "\"" + text.Replace("\"", "\\\"") + "\"";
            var classic = await RunAsync(PowerShellPath,
                "-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command " + quoted, timeout).ConfigureAwait(false);
            if (classic.Success) return classic;

            var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(text));
            var retry = await RunAsync(PowerShellPath,
                "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + encoded, timeout).ConfigureAwait(false);
            if (retry.Success) return retry;

            return new ProcessResult
            {
                ExitCode = retry.ExitCode,
                Output = retry.Output,
                Error = "command_form: " + Preview(classic.Error) + " || encoded_form: " + Preview(retry.Error)
            };
        }

        private static string Preview(string text)
        {
            if (String.IsNullOrEmpty(text)) return "<empty>";
            var one = text.Replace("\r", " ").Replace("\n", " ").Trim();
            return one.Length > 160 ? one.Substring(0, 160) + "..." : one;
        }

        private static string ReadQuietly(Task<string> task)
        {
            try { return task.Wait(TimeSpan.FromSeconds(2)) ? task.Result : String.Empty; }
            catch { return String.Empty; }
        }

        private static async Task<string> ReadQuietlyAsync(Task<string> task)
        {
            try { return await task.ConfigureAwait(false); }
            catch { return String.Empty; }
        }
    }
}
