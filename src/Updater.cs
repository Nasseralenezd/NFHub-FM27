using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using UnityEngine;
using UnityEngine.UIElements;

namespace FM27CAPA
{
    /// Updates from GitHub (0.10.9; the user: "check update when fm load if there is update download it and add notif
    /// top right or inside nfhub and say new update available restart the game to be installed").
    ///
    /// - When FM starts (config [Update] CheckForUpdates) and from NFHub's refresh button: the latest release of
    ///   Repo is read from GitHub's API (no account needed: the repo is public).
    /// - A newer version (tag "v0.10.9" against Plugin.VERSION) has its asset "FM27CAPA.dll" downloaded next to the
    ///   running DLL, checked (GitHub's SHA-256 digest when the release has one, size, and that it is an assembly
    ///   named FM27CAPA), and swapped in: Windows lets a loaded DLL be renamed but not overwritten, so the running one
    ///   becomes FM27CAPA.dll.old and the new one FM27CAPA.dll. FM keeps running the old code until it restarts;
    ///   the next start deletes the .old (neither .old nor .download end in .dll, so BepInEx never loads them, and
    ///   the plugins folder keeps one FM27CAPA plugin).
    /// - Then a note sits at the top right of FM's screen (until dismissed), a dot on the NFHUB tab, and a line in
    ///   NFHub's top bar: "restart the game to install it".
    /// All network and file work runs on a background thread; the UI reads Message / ReadyVersion on the main thread.
    static class Updater
    {
        public const string Repo = "Nasseralenezd/NFHub-FM27";
        const string AssetName = "FM27CAPA.dll";
        static readonly ConcurrentQueue<string> _log = new();
        static int _busy;
        static volatile string _message = "", _ready;
        static bool _dismissed;
        static VisualElement _toast;
        static Il2CppSystem.Action _dismiss;

        /// The line for NFHub's top bar ("" = nothing to say).
        public static string Message => _message;
        /// The version downloaded and put in place for the next start (null: none).
        public static string ReadyVersion => _ready;
        public static bool Busy => _busy != 0;

        /// From Plugin.Load: tidy up after an earlier update, then check once FM has had a moment to start.
        public static void Start(bool check)
        {
            try
            {
                string cur = typeof(Plugin).Assembly.Location;
                foreach (var leftover in new[] { cur + ".old", cur + ".download" })
                    if (File.Exists(leftover)) { File.Delete(leftover); Log.W("update: removed " + Path.GetFileName(leftover) + " (left from the last update)"); }
            }
            catch (Exception e) { Log.W("update: couldn't remove the old DLL yet (" + e.Message + ")"); }
            if (check) Run(manual: false, delayMs: 15000);
            else Log.W("update: check at start is off (config CheckForUpdates)");
        }

        /// NFHub's refresh button.
        public static void CheckNow() => Run(manual: true, delayMs: 0);

        static void Run(bool manual, int delayMs)
        {
            if (Interlocked.Exchange(ref _busy, 1) != 0) return;
            if (manual) _message = "checking GitHub for an update...";
            var t = new Thread(() =>
            {
                try { if (delayMs > 0) Thread.Sleep(delayMs); Check(manual); }
                catch (Exception e) { _log.Enqueue("ERROR update check: " + e); if (manual) _message = "update check failed"; }
                finally { Interlocked.Exchange(ref _busy, 0); }
            }) { IsBackground = true, Name = "FM27CAPA-update", Priority = System.Threading.ThreadPriority.BelowNormal };
            t.Start();
        }

        static HttpClient _http;
        static HttpClient Http()
        {
            if (_http != null) return _http;
            var h = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            h.DefaultRequestHeaders.UserAgent.ParseAdd("FM27CAPA-updater/" + Plugin.VERSION);   // GitHub's API wants one
            h.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            return _http = h;
        }

        static Version V(string s)
        {
            s = (s ?? "").Trim().TrimStart('v', 'V');
            int cut = s.IndexOfAny(new[] { '-', '+', ' ' });
            if (cut > 0) s = s.Substring(0, cut);
            return Version.TryParse(s, out var v) ? v : null;
        }

        static void Check(bool manual)
        {
            var mine = V(Plugin.VERSION);
            string json;
            using (var resp = Http().GetAsync($"https://api.github.com/repos/{Repo}/releases/latest").GetAwaiter().GetResult())
            {
                if ((int)resp.StatusCode == 404) { Say(manual, "no release on GitHub yet", $"update: {Repo} has no release yet"); return; }
                if (!resp.IsSuccessStatusCode) { Say(manual, $"update check failed (GitHub answered {(int)resp.StatusCode})", $"update: GitHub answered {(int)resp.StatusCode} {resp.ReasonPhrase}"); return; }
                json = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            }
            var tagM = Regex.Match(json, "\"tag_name\"\\s*:\\s*\"([^\"]+)\"");
            var latest = tagM.Success ? V(tagM.Groups[1].Value) : null;
            if (latest == null || mine == null) { Say(manual, "update check failed (no version on the release)", "update: no usable tag_name in the latest release"); return; }
            string tag = tagM.Groups[1].Value;
            if (_ready != null && V(_ready) >= latest) { Say(manual, $"NFHub {_ready} is ready - restart the game to install it", null); return; }
            if (latest <= mine) { Say(manual, $"you have the newest version ({Plugin.VERSION})", $"update: {Plugin.VERSION} is the newest (GitHub: {tag})"); return; }

            // the DLL asset: its download address, size and GitHub's digest sit between its "name" and the next asset
            int at = json.IndexOf("\"name\":\"" + AssetName + "\"", StringComparison.Ordinal);
            if (at < 0) at = Regex.Match(json, "\"name\"\\s*:\\s*\"" + Regex.Escape(AssetName) + "\"").Index;
            var urlM = at > 0 ? Regex.Match(json.Substring(at), "\"browser_download_url\"\\s*:\\s*\"([^\"]+)\"") : Match.Empty;
            if (!urlM.Success) { Say(manual, $"NFHub {tag} is out, but its release has no {AssetName}", $"update: {tag} has no asset {AssetName}"); return; }
            string part = json.Substring(at, urlM.Index + urlM.Length);
            var sizeM = Regex.Match(part, "\"size\"\\s*:\\s*(\\d+)");
            var digM = Regex.Match(part, "\"digest\"\\s*:\\s*\"sha256:([0-9a-fA-F]{64})\"");
            string url = urlM.Groups[1].Value;
            if (!url.StartsWith("https://github.com/" + Repo + "/releases/download/", StringComparison.OrdinalIgnoreCase))
            { Say(manual, "update check failed (unexpected download address)", "update: refused download address " + url); return; }

            if (manual) _message = $"downloading NFHub {tag}...";
            _log.Enqueue($"update: {tag} is out (this is {Plugin.VERSION}) - downloading {url}");
            var bytes = Http().GetByteArrayAsync(url).GetAwaiter().GetResult();
            if (sizeM.Success && long.TryParse(sizeM.Groups[1].Value, out long size) && size != bytes.Length)
            { Say(manual, "update download incomplete - try again", $"update: got {bytes.Length} bytes, the release says {size}"); return; }
            if (bytes.Length < 100_000 || bytes.Length > 30_000_000)
            { Say(manual, "update download looks wrong - not installed", $"update: {bytes.Length} bytes is not a FM27CAPA.dll"); return; }
            string sha = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant();
            if (digM.Success && !string.Equals(sha, digM.Groups[1].Value, StringComparison.OrdinalIgnoreCase))
            { Say(manual, "update download damaged - not installed", $"update: SHA-256 {sha} but GitHub says {digM.Groups[1].Value}"); return; }

            string cur = typeof(Plugin).Assembly.Location, dl = cur + ".download", old = cur + ".old";
            File.WriteAllBytes(dl, bytes);
            string name = null;
            try { name = AssemblyName.GetAssemblyName(dl).Name; } catch { }
            if (name != "FM27CAPA")
            {
                try { File.Delete(dl); } catch { }
                Say(manual, "update download is not NFHub - not installed", $"update: the download is '{name ?? "not an assembly"}', not FM27CAPA");
                return;
            }
            // the running DLL can't be overwritten, but it can be renamed: it waits as .old until the next start
            if (File.Exists(old)) File.Delete(old);
            File.Move(cur, old);
            try { File.Move(dl, cur); }
            catch { try { File.Move(old, cur); } catch { } throw; }
            _ready = tag.TrimStart('v', 'V');
            _message = $"NFHub {_ready} downloaded - restart the game to install it";
            _log.Enqueue($"update: {tag} downloaded ({bytes.Length:N0} bytes, SHA-256 {sha.Substring(0, 16)}...{(digM.Success ? ", matches GitHub's" : "")}) and put in place - FM runs {Plugin.VERSION} until it restarts");
        }

        static void Say(bool manual, string note, string log)
        {
            if (manual) _message = note;
            if (log != null) _log.Enqueue(log);
        }

        // ------------------------------------------------------------ main thread: log, top-right note

        /// From Runner.Update.
        public static void Tick()
        {
            while (_log.TryDequeue(out var s)) Log.W(s);
            if (_ready == null || _dismissed) return;
            try
            {
                var root = Ui.MainRoot();
                if (root is null) return;
                if (!(Ui.Attached(_toast) && Ui.Same(_toast.parent, root))) BuildToast(root);
            }
            catch (Exception e) { Log.ErrOnce("update note", e); }
        }

        static void BuildToast(VisualElement root)
        {
            try { _toast?.RemoveFromHierarchy(); } catch { }
            var t = new VisualElement { name = "nfhub-update-note" };
            t.style.position = new StyleEnum<Position>(Position.Absolute);
            t.style.top = new StyleLength(86f);
            t.style.right = new StyleLength(24f);
            t.style.maxWidth = new StyleLength(360f);
            Ui.Box(t, Ui.Hex("#161B22", 0.97f), 4f, Ui.Hex("#F5C542"), 2f);
            Ui.Pad(t, 14f, 10f);
            Ui.Row(t);
            var col = new VisualElement();
            Ui.Column(col);
            col.style.flexShrink = new StyleFloat(1f);
            col.Add(Th.Text($"NFHub {_ready} is ready", 15f, Ui.Hex("#F5C542"), true));
            var sub = Th.Text("New update downloaded. Restart the game to install it.", 12f, Ui.Hex("#E6EDF3"));
            sub.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.Normal);
            col.Add(sub);
            t.Add(col);
            var ok = new Button { text = "OK" };
            _dismiss ??= (Action)Dismiss;
            ok.add_clicked(_dismiss);
            ok.style.fontSize = new StyleLength(12f);
            ok.style.color = new StyleColor(Ui.Hex("#161B22"));
            Ui.Box(ok, Ui.Hex("#F5C542"), 3f);
            Ui.Pad(ok, 12f, 3f);
            Ui.Margin(ok, 14f, 0f, 0f, 0f);
            ok.style.alignSelf = new StyleEnum<Align>(Align.Center);
            t.Add(ok);
            root.Add(t);
            _toast = t;
            Log.W($"update: note shown at the top right (NFHub {_ready} ready)");
        }

        static void Dismiss()
        {
            try { _dismissed = true; _toast?.RemoveFromHierarchy(); } catch { }
        }
    }
}
