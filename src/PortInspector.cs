using System;
using System.Threading.Tasks;

namespace CodexZhLauncher
{
    internal static class PortInspector
    {
        private static readonly TimeSpan QueryTimeout = TimeSpan.FromSeconds(10);

        /// <summary>返回监听端口的进程 ID；0 表示无人监听；-1 表示查询机制不可用。</summary>
        public static async Task<int> FindListenerPidAsync(int port)
        {
            if (port <= 0 || port > 65535) return -1;
            var script = "$ErrorActionPreference='Stop'; try { $x = Get-NetTCPConnection -State Listen -LocalPort " + port +
                " | Where-Object { $_.LocalAddress -eq '127.0.0.1' } | Select-Object -First 1; " +
                "if ($x) { Write-Output ('pid:' + $x.OwningProcess) } else { Write-Output 'none' } } " +
                "catch { Write-Output ('error:' + $_.Exception.GetType().Name) }";
            var result = await ProcessRunner.RunPowerShellAsync(script, QueryTimeout).ConfigureAwait(false);
            if (!result.Success) return -1;
            var text = (result.Output ?? String.Empty).Trim();
            if (text.Length == 0) return -1;
            if (String.Equals(text, "none", StringComparison.OrdinalIgnoreCase)) return 0;
            if (text.StartsWith("pid:", StringComparison.OrdinalIgnoreCase))
            {
                int pid;
                return Int32.TryParse(text.Substring(4).Trim(), out pid) ? pid : -1;
            }
            return -1;
        }

        /// <summary>等待渲染端口被本次启动的 Codex 进程占用；-1 表示端口查询不可用。</summary>
        public static async Task<int> WaitForCodexListenerAsync(CodexInstall install, int port, TimeSpan timeout)
        {
            var deadline = DateTime.UtcNow.Add(timeout);
            var failures = 0;
            var sawNone = false;
            while (DateTime.UtcNow < deadline)
            {
                var pid = await FindListenerPidAsync(port).ConfigureAwait(false);
                if (pid < 0)
                {
                    failures++;
                    if (failures >= 3)
                    {
                        AppLog.Write("port.query.unavailable port=" + port);
                        return -1;
                    }
                }
                else if (pid == 0)
                {
                    sawNone = true;
                }
                else if (IsVerifiedProcess(install, pid))
                {
                    return pid;
                }
                await Task.Delay(400).ConfigureAwait(false);
            }
            AppLog.Write("port.unowned port=" + port + " saw_none=" + sawNone);
            return 0;
        }

        public static bool IsVerifiedProcess(CodexInstall install, int processId)
        {
            if (processId <= 0) return false;
            try
            {
                return CodexProcessManager.Scan(install).Verified.Exists(
                    delegate(CodexProcessInfo candidate) { return candidate.Id == processId; });
            }
            catch
            {
                return false;
            }
        }
    }
}
