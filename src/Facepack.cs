using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace FM27CAPA
{
    /// Player and staff photos from the user's facepack, read straight from disk (never through FM's image bindings).
    ///
    /// 0.10.8 (the user's friend has another face pack): any pack FM itself can show is found.
    /// - Where (0.10.12): the graphics folder of FM's user folder: Documents\Sports Interactive\Football Manager 27\graphics
    ///   (FM27's own), the user folder of the last save in FM's preferences, and Documents\Football Manager 27\graphics; also the plain
    ///   %USERPROFILE%\Documents and OneDrive's Documents when Windows' Documents is elsewhere), searched down to
    ///   MaxDepth folders deep: FM lets a pack sit anywhere below graphics (graphics\faces\<pack>\<part 1>...).
    /// - What: a folder whose config.xml maps pictures to people ("graphics/pictures/person/<unique id>/portrait",
    ///   the way DF11, Cut-Out, sortitoutsi and other packs map them). The map is read: most packs name each file
    ///   by the unique id ("from" = the id), others use another file name or a subfolder ("from" =
    ///   "faces/messi"), which is looked up through the map. A folder named like a face folder ("faces",
    ///   "portraits", "cutout"...) without a config.xml counts too, its files named by unique id.
    /// - PNG or JPG.
    /// The search runs once on a background thread from the game's start (a pack folder can hold 250,000 files:
    /// a pack's own folders aren't searched for more packs). Config FacepackFolder (folders separated by ';')
    /// replaces the search roots: each named folder is a pack itself or holds packs below it.
    static class Facepack
    {
        sealed class Pack
        {
            public string Dir;
            public Dictionary<int, string> Map;   // unique id -> file (without extension, relative to Dir) where it isn't "<id>"
            public int Mapped;                    // people the config.xml maps (0: a face folder without one)
        }

        const int MaxDepth = 6, MaxFolders = 4000;
        static volatile List<Pack> _packs;        // null while the search runs
        static int _started;
        static readonly ConcurrentQueue<string> _log = new();
        static readonly LinkedList<(int uid, Texture2D tex)> _cache = new();
        const int Keep = 12;   // recently shown photos kept as textures (older ones are destroyed)
        static int _logs;

        static readonly string[] Exts = { ".png", ".jpg", ".jpeg" };
        static readonly Regex RecordRx = new(@"<record\b[^>]*>", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        static readonly Regex FromRx = new(@"\bfrom\s*=\s*[""']([^""']*)[""']", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        static readonly Regex ToRx = new(@"\bto\s*=\s*[""']graphics/pictures/person/(\d+)/portrait[""']", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        static readonly Regex PrefPathRx = new(@"\b(?:value|path)\s*=\s*""([^""]+)""", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        static readonly string[] FaceWords = { "face", "portrait", "cutout", "cut-out", "cut out", "player pictures", "players" };

        public static int FolderCount => _packs?.Count ?? 0;

        /// From Plugin.Load: the search starts at once, so it is done long before NFHub opens.
        public static void Start()
        {
            if (Interlocked.Exchange(ref _started, 1) != 0) return;
            var t = new Thread(Search) { IsBackground = true, Name = "FM27CAPA-facepack", Priority = System.Threading.ThreadPriority.BelowNormal };
            t.Start();
        }

        /// Main thread: the search thread's log lines (Log isn't thread-safe).
        public static void FlushLog()
        {
            while (_log.TryDequeue(out var s)) Log.W(s);
        }

        static void Search()
        {
            var t0 = DateTime.UtcNow;
            var packs = new List<Pack>();
            try
            {
                var roots = new List<string>();
                string setting = (Plugin.FacepackFolder?.Value ?? "").Trim();
                if (setting.Length > 0)
                {
                    foreach (var part in setting.Split(';'))
                    {
                        var d = part.Trim().Trim('"');
                        if (d.Length == 0) continue;
                        if (Directory.Exists(d)) roots.Add(d);
                        else _log.Enqueue($"facepack: folder not found '{d}' (config FacepackFolder)");
                    }
                }
                else
                {
                    var docs = new List<string>();
                    void Doc(string d) { if (!string.IsNullOrEmpty(d) && !docs.Exists(x => string.Equals(x, d, StringComparison.OrdinalIgnoreCase))) docs.Add(d); }
                    Doc(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
                    string home = Environment.GetEnvironmentVariable("USERPROFILE");
                    if (!string.IsNullOrEmpty(home)) Doc(Path.Combine(home, "Documents"));
                    foreach (var od in new[] { "OneDrive", "OneDriveConsumer", "OneDriveCommercial" })
                    {
                        string o = Environment.GetEnvironmentVariable(od);
                        if (!string.IsNullOrEmpty(o)) { Doc(Path.Combine(o, "Documents")); Doc(Path.Combine(o, "Dokumente")); }
                    }
                    // 0.10.12: FM27's own user folder is Documents\Sports Interactive\Football Manager 27 (its saves, and the
                    // graphics folder FM reads); 0.10.8-0.10.11 searched only Documents\Football Manager 27 and missed the
                    // packs of everyone who installed theirs where FM looks. A user folder moved in FM's preferences is
                    // found from FM's own record of the last save (<user folder>\games\<save>.fm).
                    var users = new List<string>();
                    void User(string u) { if (!string.IsNullOrEmpty(u) && !users.Exists(x => string.Equals(x, u, StringComparison.OrdinalIgnoreCase))) users.Add(u); }
                    foreach (var u in UserFoldersFromPrefs()) User(u);
                    foreach (var d in docs) User(Path.Combine(d, "Sports Interactive", "Football Manager 27"));
                    foreach (var d in docs) User(Path.Combine(d, "Football Manager 27"));
                    foreach (var u in users)
                    {
                        var g = Path.Combine(u, "graphics");
                        if (Directory.Exists(g) && !roots.Exists(x => string.Equals(x, g, StringComparison.OrdinalIgnoreCase))) roots.Add(g);
                    }
                    if (roots.Count == 0) _log.Enqueue($"facepack: no graphics folder found (looked in {string.Join(" | ", users)}: \\graphics)");
                }
                int folders = 0;
                bool named = setting.Length > 0;
                foreach (var r in roots) Walk(r, 0, packs, ref folders, named);
                if (folders >= MaxFolders) _log.Enqueue($"facepack: stopped after {MaxFolders} folders - a pack further down may be missed (config FacepackFolder can name it)");
                // 0.10.12: a pack reached twice (FM's folder linking to the pack in another) is kept once
                var keys = new HashSet<string>();
                int twice = packs.RemoveAll(p => !keys.Add(PackKey(p)));
                if (twice > 0) _log.Enqueue($"facepack: {twice} pack(s) reached twice (a link to the same folder) kept once");
                // packs FM maps by config.xml first, plain face folders after them
                packs.Sort((a, b) => (b.Mapped > 0).CompareTo(a.Mapped > 0));
                var parts = new List<string>();
                foreach (var p in packs)
                    parts.Add(p.Mapped == 0 ? $"{p.Dir} (no config.xml: files named by unique id)"
                        : p.Map.Count == 0 ? $"{p.Dir} ({p.Mapped:N0} people, files named by unique id)"
                        : $"{p.Dir} ({p.Mapped:N0} people, {p.Map.Count:N0} under other file names)");
                _log.Enqueue($"facepack: {packs.Count} pack(s) found in {(DateTime.UtcNow - t0).TotalSeconds:0.0} s ({folders} folders searched in {string.Join(" | ", roots)})" +
                             (packs.Count > 0 ? ": " + string.Join(" | ", parts) : ""));
            }
            catch (Exception e) { _log.Enqueue("ERROR facepack search: " + e); }
            _packs = packs;
        }

        /// A pack, or a folder to search below. A folder with a config.xml owns its subfolders (a pack of faces, logos
        /// or kits): nothing below it is searched (a pack folder can hold 250,000 files). named: a folder from config
        /// FacepackFolder - one without a config.xml mapping people is taken as a pack of files named by unique id.
        static void Walk(string dir, int depth, List<Pack> packs, ref int folders, bool named, bool other = false)
        {
            if (depth > MaxDepth || folders >= MaxFolders) return;
            folders++;
            try
            {
                var cfg = Path.Combine(dir, "config.xml");
                bool hasCfg = File.Exists(cfg);
                var pack = hasCfg ? ReadConfig(dir, cfg) : null;
                if (pack != null) { packs.Add(pack); return; }
                string name = Path.GetFileName(dir);
                // 0.10.12: club logos, kits, flags... are named by their own ids: never taken for faces, nor anything below them
                other = other || (depth > 0 && LooksLikeOther(name));
                if ((depth == 0 && named) || (depth > 0 && !hasCfg && !other && (LooksLikeFaces(name) || HasIdFiles(dir))))
                    packs.Add(new Pack { Dir = dir, Map = new Dictionary<int, string>() });   // files named by id; mapped packs may sit below
                if (hasCfg && depth > 0) return;   // logos, kits...: their own folders
                foreach (var sub in Directory.EnumerateDirectories(dir))
                    Walk(sub, depth + 1, packs, ref folders, named, other);
            }
            catch (Exception e) { _log.Enqueue($"facepack: skipped '{dir}' ({e.GetType().Name})"); }
        }

        static readonly string[] OtherWords = { "logo", "badge", "kit", "flag", "club", "competition", "comp", "nation", "background", "stadium", "trophy", "trophies", "city", "cities", "icon" };

        static bool LooksLikeOther(string name)
        {
            name = (name ?? "").ToLowerInvariant();
            if (LooksLikeFaces(name)) return false;
            foreach (var w in OtherWords) if (name.Contains(w)) return true;
            return false;
        }

        /// FM's user folders named in its preferences: the folder above "games" in the last saved game / career
        /// (%LOCALAPPDATA%\Sports Interactive\Football Manager 27\Preferences\version N\last_saved_*.xml).
        static List<string> UserFoldersFromPrefs()
        {
            var found = new List<string>();
            try
            {
                string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                var prefs = Path.Combine(local, "Sports Interactive", "Football Manager 27", "Preferences");
                if (!Directory.Exists(prefs)) return found;
                foreach (var ver in Directory.EnumerateDirectories(prefs))
                    foreach (var f in Directory.EnumerateFiles(ver, "last_saved_*.xml"))
                    {
                        string text;
                        try { text = File.ReadAllText(f); } catch { continue; }
                        foreach (Match m in PrefPathRx.Matches(text))
                        {
                            string p = m.Groups[1].Value.Replace('\\', '/');
                            int i = p.LastIndexOf("/games/", StringComparison.OrdinalIgnoreCase);
                            if (i <= 0) continue;
                            string u = p.Substring(0, i).Replace('/', Path.DirectorySeparatorChar);
                            if (!found.Exists(x => string.Equals(x, u, StringComparison.OrdinalIgnoreCase))) found.Add(u);
                        }
                    }
            }
            catch (Exception e) { _log.Enqueue($"facepack: FM's preferences not read ({e.GetType().Name})"); }
            return found;
        }

        /// A folder of pictures named by unique id ("12345678.png") whatever its name: a pack without a config.xml.
        static bool HasIdFiles(string dir)
        {
            int seen = 0, ids = 0;
            foreach (var f in Directory.EnumerateFiles(dir))
            {
                if (++seen > 60) break;
                string ext = Path.GetExtension(f).ToLowerInvariant();
                if (Array.IndexOf(Exts, ext) < 0) continue;
                string n = Path.GetFileNameWithoutExtension(f);
                if (n.Length >= 4 && n.Length <= 10 && long.TryParse(n, out _)) ids++;
            }
            return ids >= 10 && ids * 2 >= Math.Min(seen, 60);
        }

        /// The same pack reached twice (a junction or shortcut folder into it): the same config.xml.
        static string PackKey(Pack p)
        {
            try
            {
                var cfg = new FileInfo(Path.Combine(p.Dir, "config.xml"));
                if (p.Mapped > 0 && cfg.Exists) return $"{cfg.Length}|{cfg.LastWriteTimeUtc.Ticks}|{p.Mapped}";
                var di = new DirectoryInfo(p.Dir);
                var target = di.LinkTarget != null ? di.ResolveLinkTarget(true)?.FullName : null;
                return (target ?? di.FullName).TrimEnd('\\', '/').ToLowerInvariant();
            }
            catch { return p.Dir.ToLowerInvariant(); }
        }

        static bool LooksLikeFaces(string name)
        {
            name = (name ?? "").ToLowerInvariant();
            foreach (var w in FaceWords) if (name.Contains(w)) return true;
            return false;
        }

        /// The people a config.xml maps; null when it maps none (club logos, kits, backgrounds).
        static Pack ReadConfig(string dir, string cfg)
        {
            string text;
            try { text = File.ReadAllText(cfg); }
            catch (Exception e) { _log.Enqueue($"facepack: couldn't read '{cfg}' ({e.GetType().Name})"); return null; }
            if (text.IndexOf("pictures/person/", StringComparison.OrdinalIgnoreCase) < 0) return null;
            var pack = new Pack { Dir = dir, Map = new Dictionary<int, string>() };
            foreach (Match m in RecordRx.Matches(text))
            {
                var to = ToRx.Match(m.Value);
                if (!to.Success || !int.TryParse(to.Groups[1].Value, out int uid)) continue;
                var from = FromRx.Match(m.Value);
                if (!from.Success) continue;
                pack.Mapped++;
                string f = from.Groups[1].Value.Trim().Replace('\\', '/');
                if (f != to.Groups[1].Value && !pack.Map.ContainsKey(uid)) pack.Map[uid] = f;
            }
            return pack.Mapped > 0 ? pack : null;
        }

        /// The picture file for this unique id in a pack, or null.
        static string FileIn(Pack p, int uid)
        {
            string name = p.Map.TryGetValue(uid, out var f) ? f : uid.ToString();
            try
            {
                if (Path.HasExtension(name))
                {
                    var direct = Path.Combine(p.Dir, name);
                    if (File.Exists(direct)) return direct;
                }
                foreach (var ext in Exts)
                {
                    var file = Path.Combine(p.Dir, name + ext);
                    if (File.Exists(file)) return file;
                }
            }
            catch { }
            return null;
        }

        /// The photo for a person's unique id, or null (why says what to show instead).
        /// Main thread only (creates a texture).
        public static Texture2D Get(int uid, out string why)
        {
            why = "";
            FlushLog();
            try
            {
                if (uid <= 0) { why = "no photo"; return null; }
                for (var node = _cache.First; node != null; node = node.Next)
                    if (node.Value.uid == uid)
                    {
                        if (node != _cache.First) { _cache.Remove(node); _cache.AddFirst(node); }
                        return node.Value.tex;
                    }
                var packs = _packs;
                if (packs == null) { Start(); why = "looking for your facepack…"; return null; }
                string file = null;
                foreach (var p in packs) if ((file = FileIn(p, uid)) != null) break;
                if (file == null)
                {
                    why = packs.Count == 0 ? "no facepack found" : "not in your facepack";
                    if (_logs++ < 8) Log.W($"facepack: uid {uid} - {why}");
                    return null;
                }
                var bytes = File.ReadAllBytes(file);
                var tex = new Texture2D(2, 2);
                tex.hideFlags = HideFlags.DontUnloadUnusedAsset;   // FM's asset unloads must not free it under the UI
                if (!ImageConversion.LoadImage(tex, (Il2CppStructArray<byte>)bytes))
                {
                    UnityEngine.Object.Destroy(tex);
                    why = "photo unreadable";
                    if (_logs++ < 8) Log.W($"facepack: uid {uid} - couldn't decode {file}");
                    return null;
                }
                tex.wrapMode = TextureWrapMode.Clamp;
                tex.filterMode = FilterMode.Bilinear;
                if (_logs++ < 8) Log.W($"facepack: uid {uid} -> {file} ({tex.width}x{tex.height})");
                _cache.AddFirst((uid, tex));
                while (_cache.Count > Keep)   // the newest is the one on screen: only older ones go
                {
                    var old = _cache.Last.Value.tex;
                    _cache.RemoveLast();
                    try { UnityEngine.Object.Destroy(old); } catch { }
                }
                return tex;
            }
            catch (Exception e)
            {
                Log.ErrOnce("facepack load", e);
                why = "no photo";
                return null;
            }
        }
    }
}
