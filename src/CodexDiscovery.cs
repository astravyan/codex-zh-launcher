using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Xml.Linq;

namespace CodexZhLauncher
{
    /// <summary>Store 包查询本身失败（进程起不来/超时/非零退出/JSON 无法解析），与"没装"明确区分。</summary>
    internal sealed class CodexStoreQueryException : Exception
    {
        public readonly int ExitCode;
        public readonly string StdErr;
        public readonly string StdOut;

        public CodexStoreQueryException(string message, int exitCode, string stdout, string stderr, Exception inner)
            : base(message, inner)
        {
            ExitCode = exitCode;
            StdOut = stdout ?? String.Empty;
            StdErr = stderr ?? String.Empty;
        }

        public string Details
        {
            get
            {
                return "exit=" + ExitCode +
                    "; stderr=" + Truncate(StdErr) +
                    "; stdout=" + Truncate(StdOut);
            }
        }

        private static string Truncate(string text)
        {
            if (String.IsNullOrEmpty(text)) return "<empty>";
            var one = text.Replace("\r", " ").Replace("\n", " ").Trim();
            return one.Length > 200 ? one.Substring(0, 200) + "..." : one;
        }
    }

    internal static class CodexDiscovery
    {
        private static readonly string StateDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CodexZhLauncher");
        private static readonly string PortablePathFile = Path.Combine(StateDirectory, "portable-path.txt");
        private static readonly TimeSpan StoreQueryTimeout = TimeSpan.FromSeconds(20);

        /// <summary>最近一次 Store 查询的原始结果（--diagnose 用）。</summary>
        public static int LastStoreExit { get; private set; }
        public static string LastStoreStdout { get; private set; }
        public static string LastStoreStderr { get; private set; }
        /// <summary>Store 查询失败原因；null 表示查询成功（无论是否找到包）。</summary>
        public static string LastStoreError { get; private set; }

        public static async Task<CodexInstall> DetectAsync()
        {
            LastStoreError = null;
            var custom = LoadPortableInstall();
            if (custom != null) return custom;

            CodexInstall store = null;
            try
            {
                store = await DetectStorePackageAsync();
            }
            catch (Exception ex)
            {
                LastStoreError = DescribeStoreFailure(ex);
                AppLog.Write("detect.store.failed " + LastStoreError);
            }
            if (store != null) return store;

            var portable = DetectCommonPortableInstall();
            if (portable != null) return portable;

            if (!String.IsNullOrEmpty(LastStoreError))
            {
                var detail = "Store 包查询失败（并非未安装）：" + LastStoreError;
                AppLog.WriteBoth("detect.failed " + detail);
                throw new InvalidOperationException(detail);
            }
            return null;
        }

        private static string DescribeStoreFailure(Exception ex)
        {
            var query = ex as CodexStoreQueryException;
            if (query != null) return query.Message + " [" + query.Details + "]";
            return ex.GetType().Name + ": " + ex.Message;
        }

        public static CodexInstall UsePortableExecutable(string executablePath)
        {
            if (String.IsNullOrWhiteSpace(executablePath))
                throw new ArgumentException("请选择 Codex 可执行文件。", "executablePath");

            var fullPath = Path.GetFullPath(executablePath);
            if (!File.Exists(fullPath))
                throw new FileNotFoundException("找不到所选文件。", fullPath);

            var fileName = Path.GetFileName(fullPath);
            if (!fileName.Equals("Codex.exe", StringComparison.OrdinalIgnoreCase) &&
                !fileName.Equals("ChatGPT.exe", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("请选择 Codex.exe 或 Codex 应用目录中的 ChatGPT.exe。");
            }

            Directory.CreateDirectory(StateDirectory);
            File.WriteAllText(PortablePathFile, fullPath, System.Text.Encoding.UTF8);
            return BuildPortableInstall(fullPath, "手动选择");
        }

        public static void ClearPortableOverride()
        {
            if (File.Exists(PortablePathFile)) File.Delete(PortablePathFile);
        }

        public static int CountRunningCodexProcesses(CodexInstall install)
        {
            var scan = CodexProcessManager.Scan(install);
            if (scan.UnverifiedCandidateIds.Count > 0)
            {
                AppLog.Write("process.unverified candidates=" + scan.UnverifiedCandidateIds.Count +
                    " pids=" + String.Join(",", scan.UnverifiedCandidateIds.Select(delegate(int id) { return id.ToString(); }).ToArray()));
            }
            return scan.Verified.Count;
        }

        public static string BuildStoreQueryCommand(bool requireHealthy)
        {
            return "$ErrorActionPreference='Stop'; $p = Get-AppxPackage -Name '" + Constants.PackageName +
                "' | Where-Object { $_.PackageFamilyName -eq '" + Constants.PackageFamilyName + "'" +
                (requireHealthy ? " -and $_.Status -eq 'Ok'" : "") +
                " } | Sort-Object Version -Descending | Select-Object -First 1; " +
                "if ($null -ne $p) { [pscustomobject]@{ Version=$p.Version.ToString(); PackageFamilyName=$p.PackageFamilyName; InstallLocation=$p.InstallLocation } | ConvertTo-Json -Compress }";
        }

        public static async Task<CodexInstall> DetectStorePackageAsync(bool requireHealthy = false)
        {
            var command = BuildStoreQueryCommand(requireHealthy);
            ProcessResult result;
            try
            {
                result = await ProcessRunner.RunPowerShellAsync(command, StoreQueryTimeout);
            }
            catch (Exception ex)
            {
                LastStoreExit = -1;
                LastStoreStdout = String.Empty;
                LastStoreStderr = ex.Message;
                throw new CodexStoreQueryException("无法执行 powershell.exe：" + ex.Message, -1, String.Empty, ex.Message, ex);
            }

            LastStoreExit = result.ExitCode;
            LastStoreStdout = result.Output ?? String.Empty;
            LastStoreStderr = result.Error ?? String.Empty;

            if (!result.Success)
            {
                throw new CodexStoreQueryException(
                    "Get-AppxPackage 查询失败（exit=" + result.ExitCode + "）",
                    result.ExitCode, LastStoreStdout, LastStoreStderr, null);
            }
            if (String.IsNullOrWhiteSpace(result.Output)) return null;

            Dictionary<string, object> values;
            try
            {
                values = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(result.Output.Trim());
            }
            catch (Exception ex)
            {
                throw new CodexStoreQueryException(
                    "查询输出不是合法 JSON：" + ex.Message, result.ExitCode, LastStoreStdout, LastStoreStderr, ex);
            }
            if (values == null) return null;

            var installLocation = GetString(values, "InstallLocation");
            var familyName = GetString(values, "PackageFamilyName");
            if (String.IsNullOrWhiteSpace(installLocation) || String.IsNullOrWhiteSpace(familyName)) return null;

            var applicationId = ReadApplicationId(Path.Combine(installLocation, "AppxManifest.xml"));
            if (String.IsNullOrWhiteSpace(applicationId)) applicationId = "App";

            var executable = FindPackagedExecutable(installLocation);
            return new CodexInstall
            {
                Kind = "Microsoft Store",
                DisplayName = "Codex Desktop（Microsoft Store）",
                Version = GetString(values, "Version") ?? "-",
                InstallLocation = installLocation,
                ExecutablePath = executable,
                AppUserModelId = familyName + "!" + applicationId
            };
        }

        private static CodexInstall LoadPortableInstall()
        {
            try
            {
                if (!File.Exists(PortablePathFile)) return null;
                var path = File.ReadAllText(PortablePathFile, System.Text.Encoding.UTF8).Trim();
                return File.Exists(path) ? BuildPortableInstall(path, "已保存路径") : null;
            }
            catch
            {
                return null;
            }
        }

        private static CodexInstall DetectCommonPortableInstall()
        {
            var candidates = new[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Codex", "Codex.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Codex", "Codex.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Codex", "Codex.exe")
            };

            foreach (var candidate in candidates)
            {
                if (File.Exists(candidate)) return BuildPortableInstall(candidate, "自动检测");
            }
            return null;
        }

        private static CodexInstall BuildPortableInstall(string executablePath, string source)
        {
            var info = FileVersionInfo.GetVersionInfo(executablePath);
            return new CodexInstall
            {
                Kind = "便携版",
                DisplayName = "Codex Desktop（" + source + "）",
                Version = String.IsNullOrWhiteSpace(info.FileVersion) ? "-" : info.FileVersion,
                InstallLocation = Path.GetDirectoryName(executablePath),
                ExecutablePath = executablePath,
                AppUserModelId = null
            };
        }

        private static string ReadApplicationId(string manifestPath)
        {
            try
            {
                var document = XDocument.Load(manifestPath);
                var application = document.Descendants().FirstOrDefault(
                    delegate(XElement element) { return element.Name.LocalName == "Application"; });
                if (application == null) return null;
                var id = application.Attributes().FirstOrDefault(
                    delegate(XAttribute attribute) { return attribute.Name.LocalName == "Id"; });
                return id == null ? null : id.Value;
            }
            catch
            {
                return null;
            }
        }

        private static string FindPackagedExecutable(string installLocation)
        {
            var candidates = new[]
            {
                Path.Combine(installLocation, "app", "ChatGPT.exe"),
                Path.Combine(installLocation, "app", "Codex.exe"),
                Path.Combine(installLocation, "Codex.exe")
            };
            return candidates.FirstOrDefault(File.Exists);
        }

        private static string GetString(Dictionary<string, object> values, string key)
        {
            object value;
            return values.TryGetValue(key, out value) && value != null ? Convert.ToString(value) : null;
        }
    }
}
