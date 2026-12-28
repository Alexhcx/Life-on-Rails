/*
    Copyright (C) 2026 alexhcx

    This program is free software: you can redistribute it and/or modify
    it under the terms of the GNU General Public License as published by
    the Free Software Foundation, either version 3 of the License, or
    (at your option) any later version.

    This program is distributed in the hope that it will be useful,
    but WITHOUT ANY WARRANTY; without even the implied warranty of
    MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
    GNU General Public License for more details.

    You should have received a copy of the GNU General Public License
    along with this program.  If not, see <https://www.gnu.org/licenses/>.

    Contact: ale.df.hc@gmail.com
*/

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
