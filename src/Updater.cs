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
    ///   Repo is read from its release page (github.com/<repo>/releases/latest redirects to the latest tag; no account
    ///   needed and, unlike GitHub's API since 0.10.11, no hourly limit).
    /// - A newer version (tag "v0.10.9" against Plugin.VERSION) has its asset "FM27CAPA.dll" downloaded next to the
    ///   running DLL, checked (the SHA-256 in the release's FM27CAPA.dll.sha256 - required -, size, and that it is an
    ///   assembly named FM27CAPA), and swapped in: Windows lets a loaded DLL be renamed but not overwritten, so the running one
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
        static bool _toastHidden;   // 0.10.28: display None while NFHub is open
        static bool _toastLight;    // 1.0.1 (S24): the paper the note was coloured for (Th.FmLightNow)
        static string _toastFor;    // 1.0.1 (S26): the version it names (a newer one can take its place in the same run)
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

        static HttpClient _http, _noRedirect;
        static HttpClient Http()
        {
            if (_http != null) return _http;
            var h = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            h.DefaultRequestHeaders.UserAgent.ParseAdd("FM27CAPA-updater/" + Plugin.VERSION);
            return _http = h;
        }
        /// For the release page's redirect: it names the latest tag without GitHub's API (0.10.11: the API allows 60
        /// requests an hour per internet connection, shared with everything else there - the user hit its 403).
        static HttpClient NoRedirect()
        {
            if (_noRedirect != null) return _noRedirect;
            var h = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(30) };
            h.DefaultRequestHeaders.UserAgent.ParseAdd("FM27CAPA-updater/" + Plugin.VERSION);
            return _noRedirect = h;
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
            // github.com/<repo>/releases/latest answers with a redirect to .../releases/tag/<latest tag> (no API, no hourly limit)
            string tag;
            using (var resp = NoRedirect().GetAsync($"https://github.com/{Repo}/releases/latest").GetAwaiter().GetResult())
            {
                string loc = resp.Headers.Location?.ToString() ?? "";
                var m = Regex.Match(loc, @"/releases/tag/(v?[0-9]+(?:\.[0-9]+){1,3})$");
                if (!m.Success)
                {
                    int code = (int)resp.StatusCode;
                    bool none = code == 302 || code == 301 ? loc.EndsWith("/releases", StringComparison.OrdinalIgnoreCase) : code == 404;
                    if (none) Say(manual, "no release on GitHub yet", $"update: {Repo} has no release yet");
                    else Say(manual, $"update check failed (GitHub answered {code})", $"update: release page answered {code} {resp.ReasonPhrase}, location '{loc}'");
                    return;
                }
                tag = m.Groups[1].Value;
            }
            var latest = V(tag);
            if (latest == null || mine == null) { Say(manual, "update check failed (no version on the release)", "update: no usable version in tag " + tag); return; }
            if (_ready != null && V(_ready) >= latest) { Say(manual, $"NFHub {_ready} is ready - restart the game to install it", null); return; }
            if (latest <= mine) { Say(manual, $"you have the newest version ({Plugin.VERSION})", $"update: {Plugin.VERSION} is the newest (GitHub: {tag})"); return; }

            // the release's files: the DLL and its SHA-256 (FM27CAPA.dll.sha256, published with every release from 0.10.11)
            string url = $"https://github.com/{Repo}/releases/download/{tag}/{AssetName}";
            string want = null;
            using (var sresp = Http().GetAsync(url + ".sha256").GetAwaiter().GetResult())
            {
                if (sresp.IsSuccessStatusCode)
                {
                    var hm = Regex.Match(sresp.Content.ReadAsStringAsync().GetAwaiter().GetResult(), "[0-9a-fA-F]{64}");
                    if (hm.Success) want = hm.Value.ToLowerInvariant();
                }
            }
            if (want == null) { Say(manual, $"NFHub {tag} is out, but without its checksum - not installed", $"update: {tag} has no {AssetName}.sha256 - refused"); return; }

            if (manual) _message = $"downloading NFHub {tag}...";
            _log.Enqueue($"update: {tag} is out (this is {Plugin.VERSION}) - downloading {url}");
            var bytes = Http().GetByteArrayAsync(url).GetAwaiter().GetResult();
            if (bytes.Length < 100_000 || bytes.Length > 30_000_000)
            { Say(manual, "update download looks wrong - not installed", $"update: {bytes.Length} bytes is not a FM27CAPA.dll"); return; }
            string sha = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant();
            if (sha != want)
            { Say(manual, "update download damaged - not installed", $"update: SHA-256 {sha} but the release says {want}"); return; }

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
            // 1.0.1 (S26): an update is already in place in this run: .old is the DLL FM is running (it can't be deleted), and
            // the one waiting isn't loaded yet, so the newer one simply takes its place
            if (_ready != null) File.Move(dl, cur, true);
            else
            {
                // the running DLL can't be overwritten, but it can be renamed: it waits as .old until the next start
                if (File.Exists(old)) File.Delete(old);
                File.Move(cur, old);
                try { File.Move(dl, cur); }
                catch { try { File.Move(old, cur); } catch { } throw; }
            }
            _ready = tag.TrimStart('v', 'V');
            _message = $"NFHub {_ready} downloaded - restart the game to install it";
            _log.Enqueue($"update: {tag} downloaded ({bytes.Length:N0} bytes, SHA-256 {sha.Substring(0, 16)}..., matches the release's) and put in place - FM runs {Plugin.VERSION} until it restarts");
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
                // 1.0.1 (S24): built again when FM's paper was decided after the build (the note can come before that)
                if (!(Ui.Attached(_toast) && Ui.Same(_toast.parent, root)) || _toastLight != Th.FmLightNow || _toastFor != _ready) BuildToast(root);
                // 0.10.28: NFHub no longer goes over every FM layer (Hub.PlaceRoot), so the note would lie over its top-right
                // buttons (page arrows, Look, × Close): hidden while NFHub is open - its top bar says the same (UpdateNoteTick)
                bool hide = Hub.IsOpen;
                if (hide != _toastHidden)
                {
                    _toastHidden = hide;
                    _toast.style.display = new StyleEnum<DisplayStyle>(hide ? DisplayStyle.None : DisplayStyle.Flex);
                }
            }
            catch (Exception e) { Log.ErrOnce("update note", e); }
        }

        /// The note's colours: FM's paper once it is known, NFHub's own dark ones before (FmLightNow).
        static Color NoteCol(string hex, float a = 1f) => Th.FmLightNow ? Th.Fm(hex, a) : Ui.Hex(hex, a);

        static void BuildToast(VisualElement root)
        {
            try { _toast?.RemoveFromHierarchy(); } catch { }
            string ver = _toastFor = _ready;
            _toastLight = Th.FmLightNow;
            var t = new VisualElement { name = "nfhub-update-note" };
            t.style.position = new StyleEnum<Position>(Position.Absolute);
            t.style.top = new StyleLength(86f);
            t.style.right = new StyleLength(24f);
            t.style.maxWidth = new StyleLength(360f);
            Ui.Box(t, NoteCol("#161B22", 0.97f), 4f, NoteCol("#F5C542"), 2f);   // 1.0.1 (S24): it sits on FM's screen, in the colours of FM's paper
            Ui.Pad(t, 14f, 10f);
            Ui.Row(t);
            var col = new VisualElement();
            Ui.Column(col);
            col.style.flexShrink = new StyleFloat(1f);
            col.Add(Th.Text($"NFHub {ver} is ready", 15f, NoteCol("#F5C542"), true));
            var sub = Th.Text("New update downloaded. Restart the game to install it.", 12f, NoteCol("#E6EDF3"));
            sub.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.Normal);
            col.Add(sub);
            t.Add(col);
            var ok = new Button { text = "OK" };
            _dismiss ??= (Action)Dismiss;
            ok.add_clicked(_dismiss);
            ok.style.fontSize = new StyleLength(12f);
            ok.style.color = new StyleColor(NoteCol("#161B22"));
            Ui.Box(ok, NoteCol("#F5C542"), 3f);
            Ui.Pad(ok, 12f, 3f);
            Ui.Margin(ok, 14f, 0f, 0f, 0f);
            ok.style.alignSelf = new StyleEnum<Align>(Align.Center);
            t.Add(ok);
            root.Add(t);
            _toast = t;
            _toastHidden = false;
            Log.W($"update: note shown at the top right (NFHub {ver} ready)");
        }

        static void Dismiss()
        {
            try { _dismissed = true; _toast?.RemoveFromHierarchy(); } catch { }
        }
    }
}
