using System;
using System.IO;
using System.Text;

namespace CodexZhLauncher
{
    internal static class AppLog
    {
        private const long MaxLogBytes = 1024 * 1024;
        private static readonly object Sync = new object();
        private static readonly string PrimaryDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CodexZhLauncher",
            "logs");
        private static string _effectivePath;
        private static string _lastError;
        private static bool _consoleReported;

        public static readonly string Version = "1.1.2";

        public static string PrimaryFilePath
        {
            get { return Path.Combine(PrimaryDirectory, "launcher.log"); }
        }

        public static string FilePath
        {
            get { return String.IsNullOrEmpty(_effectivePath) ? PrimaryFilePath : _effectivePath; }
        }

        public static string LastError
        {
            get { return _lastError; }
        }

        /// <summary>写日志；主路径失败时回退到 exe 同目录，保证失败可观测。返回是否写成功。</summary>
        public static bool Write(string message)
        {
            var line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + (message ?? String.Empty);
            lock (Sync)
            {
                if (TryAppend(PrimaryFilePath, line)) return true;

                var baseDir = AppDomain.CurrentDomain.BaseDirectory;
                if (!String.IsNullOrEmpty(baseDir))
                {
                    var fallback = Path.Combine(baseDir, "launcher.log");
                    if (!String.Equals(fallback, PrimaryFilePath, StringComparison.OrdinalIgnoreCase) &&
                        TryAppend(fallback, line))
                    {
                        return true;
                    }
                }

                ReportToConsole();
                return false;
            }
        }

        /// <summary>日志是否可写（用于 --diagnose；会真实追加一行探测）。</summary>
        public static bool CanWrite(out string error)
        {
            error = null;
            var ok = Write("diagnose.log.write-probe");
            if (!ok) error = _lastError;
            return ok;
        }

        private static bool TryAppend(string path, string line)
        {
            try
            {
                var directory = Path.GetDirectoryName(path);
                if (!String.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                RotateIfNeeded(path);
                File.AppendAllText(path, line + Environment.NewLine, new UTF8Encoding(false));
                _effectivePath = path;
                return true;
            }
            catch (Exception ex)
            {
                RecordError(path, ex);
                return false;
            }
        }

        private static void RecordError(string path, Exception ex)
        {
            var text = path + " -> " + ex.GetType().Name + ": " + ex.Message;
            if (String.IsNullOrEmpty(_lastError)) _lastError = text;
            else if (_lastError.IndexOf(text, StringComparison.Ordinal) < 0) _lastError += " | " + text;
            _effectivePath = null;
        }

        private static void ReportToConsole()
        {
            if (_consoleReported) return;
            _consoleReported = true;
            try
            {
                Console.Error.WriteLine("warn: 日志写入失败，诊断信息将只输出到控制台：" + _lastError);
            }
            catch
            {
                // 无控制台（双击）时忽略；stderr 内容由 Program 的弹窗路径兜住。
            }
        }

        private static void RotateIfNeeded(string path)
        {
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists || info.Length < MaxLogBytes) return;
                var backup = Path.Combine(Path.GetDirectoryName(path) ?? ".", "launcher.1.log");
                if (File.Exists(backup)) File.Delete(backup);
                File.Move(path, backup);
            }
            catch
            {
                // 轮转失败不影响本次写入
            }
        }

        /// <summary>把一条信息同时写日志与 stderr（失败路径用，保证可观测）。</summary>
        public static void WriteBoth(string message)
        {
            Write(message);
            try { Console.Error.WriteLine(message); }
            catch { }
        }
    }
}
