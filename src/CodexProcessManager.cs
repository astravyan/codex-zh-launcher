using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;

namespace CodexZhLauncher
{
    internal sealed class CodexProcessInfo
    {
        public int Id;
        public string Name;
        public string ExecutablePath;
        public long StartTimeUtcTicks;
        public bool HasMainWindow;
    }

    internal sealed class CodexProcessScan
    {
        public readonly List<CodexProcessInfo> Verified = new List<CodexProcessInfo>();
        public readonly List<int> UnverifiedCandidateIds = new List<int>();
    }

    internal static class CodexProcessManager
    {
        private static readonly string[] CandidateNames = { "Codex", "ChatGPT" };

        public static CodexProcessScan Scan(CodexInstall install)
        {
            var scan = new CodexProcessScan();
            if (install == null) return scan;

            var seen = new HashSet<int>();
            foreach (var name in CandidateNames)
            {
                Process[] candidates;
                try
                {
                    candidates = Process.GetProcessesByName(name);
                }
                catch
                {
                    continue;
                }

                foreach (var process in candidates)
                {
                    try
                    {
                        if (!seen.Add(process.Id)) continue;
                        CodexProcessInfo info;
                        bool pathUnavailable;
                        if (TryCreateVerifiedInfo(install, process, out info, out pathUnavailable))
                            scan.Verified.Add(info);
                        else if (pathUnavailable)
                            scan.UnverifiedCandidateIds.Add(process.Id);
                    }
                    finally
                    {
                        process.Dispose();
                    }
                }
            }

            scan.Verified.Sort(delegate(CodexProcessInfo left, CodexProcessInfo right)
            {
                return left.Id.CompareTo(right.Id);
            });
            scan.UnverifiedCandidateIds.Sort();
            return scan;
        }

        internal static bool IsPathOwnedByInstall(CodexInstall install, string executablePath)
        {
            if (install == null || String.IsNullOrWhiteSpace(executablePath)) return false;
            string fullPath;
            try
            {
                fullPath = Path.GetFullPath(executablePath);
            }
            catch
            {
                return false;
            }

            var fileName = Path.GetFileName(fullPath);
            if (!fileName.Equals("Codex.exe", StringComparison.OrdinalIgnoreCase) &&
                !fileName.Equals("ChatGPT.exe", StringComparison.OrdinalIgnoreCase))
                return false;

            if (install.IsStorePackage)
                return IsWithinDirectory(fullPath, install.InstallLocation);

            string root;
            try
            {
                root = !String.IsNullOrWhiteSpace(install.InstallLocation)
                    ? Path.GetFullPath(install.InstallLocation)
                    : Path.GetDirectoryName(Path.GetFullPath(install.ExecutablePath));
            }
            catch
            {
                return false;
            }
            if (String.IsNullOrWhiteSpace(root)) return false;

            var parent = Path.GetDirectoryName(fullPath);
            if (String.Equals(parent, root, StringComparison.OrdinalIgnoreCase)) return true;
            return IsWithinDirectory(fullPath, Path.Combine(root, "resources"));
        }

        private static bool TryCreateVerifiedInfo(
            CodexInstall install,
            Process process,
            out CodexProcessInfo info,
            out bool pathUnavailable)
        {
            info = null;
            pathUnavailable = false;
            try
            {
                if (process.HasExited) return false;
                string path = null;
                try { path = process.MainModule == null ? null : process.MainModule.FileName; }
                catch { path = null; }
                // MainModule 在跨权限/受保护进程上会失败，改用 QueryFullProcessImageNameW 兜底。
                if (String.IsNullOrWhiteSpace(path)) path = NativeMethods.TryGetExecutablePath(process.Id);
                if (String.IsNullOrWhiteSpace(path))
                {
                    pathUnavailable = true;
                    return false;
                }
                if (!IsPathOwnedByInstall(install, path)) return false;
                info = new CodexProcessInfo
                {
                    Id = process.Id,
                    Name = process.ProcessName,
                    ExecutablePath = Path.GetFullPath(path),
                    StartTimeUtcTicks = process.StartTime.ToUniversalTime().Ticks,
                    HasMainWindow = process.MainWindowHandle != IntPtr.Zero
                };
                return true;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
            catch (ArgumentException)
            {
                return false;
            }
            catch
            {
                pathUnavailable = true;
                return false;
            }
        }

        private static bool IsWithinDirectory(string path, string directory)
        {
            if (String.IsNullOrWhiteSpace(path) || String.IsNullOrWhiteSpace(directory)) return false;
            try
            {
                var fullPath = Path.GetFullPath(path);
                var fullDirectory = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
                return fullPath.StartsWith(fullDirectory, StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }
    }
}
