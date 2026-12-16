using System;
using System.IO;
using System.Text;

namespace UnderrailModFramework
{
    public sealed class ModLogger
    {
        private static readonly object Sync = new object();
        private readonly string _logFilePath;
        private readonly string _scope;

        public ModLogger(string logFilePath, string scope)
        {
            _logFilePath = logFilePath;
            _scope = string.IsNullOrEmpty(scope) ? "Loader" : scope;
        }

        public ModLogger CreateScoped(string scope)
        {
            return new ModLogger(_logFilePath, scope);
        }

        public void Info(string message) { Write("INFO", message); }
        public void Warn(string message) { Write("WARN", message); }
        public void Error(string message) { Write("ERROR", message); }
        public void Error(string message, Exception ex)
        {
            Write("ERROR", message + Environment.NewLine + ex);
        }

        private void Write(string level, string message)
        {
            string line = string.Format("[{0:yyyy-MM-dd HH:mm:ss.fff}] [{1}] [{2}] {3}",
                DateTime.Now, level, _scope, message);

            lock (Sync)
            {
                try
                {
                    string dir = Path.GetDirectoryName(_logFilePath);
                    if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    {
                        Directory.CreateDirectory(dir);
                    }
                    File.AppendAllText(_logFilePath, line + Environment.NewLine, Encoding.UTF8);
                }
                catch
                {
                    // Avoid crashing the game if logging fails.
                }
            }
        }
    }
}
