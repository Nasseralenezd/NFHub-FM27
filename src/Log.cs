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
            // 0.10.13: the last two games' logs are kept (capa-1.log = the game before, capa-2.log = the one before that):
            // a problem seen in a game is still in a log after FM is restarted (the user: "it happened twice but I don't
            // remember when")
            try
            {
                string cur = Path.Combine(dir, "capa.log"), p1 = Path.Combine(dir, "capa-1.log"), p2 = Path.Combine(dir, "capa-2.log");
                if (File.Exists(p1)) File.Copy(p1, p2, true);
                if (File.Exists(cur)) File.Copy(cur, p1, true);
            }
            catch { }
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
