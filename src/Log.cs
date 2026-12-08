using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using BepInEx.Logging;
using DateTime = System.DateTime;

namespace FM27CAPA
{
    static class Log
    {
        static StreamWriter _w;
        static ManualLogSource _src;
        static readonly Dictionary<string, int> _errCounts = new();

        public static string Dir { get; private set; }

        public static void Init(string dir, ManualLogSource src)
        {
            Dir = dir;
            _src = src;
            Directory.CreateDirectory(dir);
            _w = new StreamWriter(Path.Combine(dir, "capa.log"), false, new UTF8Encoding(false)) { AutoFlush = true };
        }

        public static void W(string s)
        {
            try { _w?.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] {s}"); } catch { }
            try { _src?.LogInfo(s); } catch { }
        }

        public static void Err(string where, Exception e) => W($"ERROR {where}: {e}");

        /// Log an error at most 3 times per location, so per-frame failures don't flood the log.
        public static void ErrOnce(string where, Exception e)
        {
            _errCounts.TryGetValue(where, out var n);
            _errCounts[where] = n + 1;
            if (n < 3) Err(where, e);
        }
    }
}
