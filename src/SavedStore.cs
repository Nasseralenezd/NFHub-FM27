using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace FM27CAPA
{
    /// How a saved file was found at the launch's first read (SavedStore.Load).
    enum SavedState
    {
        Missing,   // no file yet: start empty (nothing logged but "none yet")
        Ok,        // read (BadBlocks: blocks left out; a .bad copy is kept before the first rewrite)
        FromBak,   // damaged: renamed .bad, the last good copy (.bak) loaded (1.0.1: and written as the file again)
        Empty,     // damaged: renamed .bad, no good copy - start empty
        Locked,    // can't be read now (locked, no access, too big): NOT damaged, kept as it is, not written this launch
        Newer,     // a newer NFHub's format: read, never written this launch
    }

    /// SavedStore.Load's answer. Doc is never null (empty when there is nothing to read).
    sealed class SavedLoad
    {
        public string File;
        public SavedState State;
        public SavedDoc Doc;
        /// Where the copy read sits: "the mod folder" / "the local app-data folder"; null when none was read.
        public string Folder;
        /// Locked / Newer / damaged: why, in simple words (never a path).
        public string Why;
        public int BadBlocks;
    }

    /// 0.10.28, saved files: NFHub's own files on disk (presets.txt, tabs.txt, 1.0.1 list.txt and note.txt; SavedText.cs is their format). No Unity, FM
    /// or BepInEx code in here on purpose (the offline harness compiles this very file); the caller passes the time.
    ///
    /// Main thread only: a click or a tab event marks a file dirty with a producer (MarkDirty), and Tick (Runner.Update,
    /// after Hub.Tick, in its own try) writes it when due - presets on the next frame, tabs 2 s after the last change.
    /// Never on a worker thread (an exception there ends FM; the files are a few KB) and never inside an FM binding
    /// callback. Atomic: <file>.tmp, Flush(true), File.Move(tmp, file, true), as History.WriteAtomic.
    ///
    /// Folder (T1): <plugin>\nfhub, else %LOCALAPPDATA%\FM27CAPA\nfhub (History's probe-write rule; logged once, never the
    /// path: it holds the Windows user name). Reads look in both, the mod folder first unless the other copy is newer (a
    /// launch that could only write the other folder must not lose to an older copy). Safety (T7, T8): nothing is written
    /// for a file before its Load ran, or after a Load that found it locked, too big or a newer NFHub's; a damaged file is
    /// kept as .bad and the last good copy (.bak: the copy a clean launch read, made at that launch's first write) is used;
    /// 3 failed writes in a row turn that file's writes off for the launch.
    static class SavedStore
    {
        public const string Presets = "presets.txt", Tabs = "tabs.txt", Lists = "list.txt", Notes = "note.txt";
        /// T9 read caps. The lists: up to 41 of 250 players, about 50 bytes each - TabsCap too.
        /// Tabs: one set per save (D1 = b), up to 40 sets of 8 tabs, so 1 MB (design T9 had 64 KB for one set).
        public const int PresetsCap = 256 * 1024, TabsCap = 1024 * 1024;
        const int MaxFails = 3;
        /// A file marked dirty again and again is still written this long after its first change.
        const float MaxWait = 30f;

        sealed class FileState
        {
            public string Name;
            public SavedLoad Load;
            public string ReadPath;            // the copy read (and after the first write, the one written)
            public bool Off;                   // no writes this launch
            public bool OffFails;              // Off after failed writes, not by what Load found (1.0.1: list.txt tries again)
            public Func<string> Produce;       // the pending write's producer (runs once, when due)
            public string Text;                // a produced text waiting for a retry (the producer never runs twice)
            public string Tag;                 // the pending write's tag (tabs: its career): another tag flushes it first
            public float Due, FirstAt;
            public int Fails, Writes, ProduceErrs;
            public bool BakDone, BadCopy, TooBigLogged, FailLogged, NotReadLogged;
            public bool Pending => Produce != null || Text != null;
            public void Clear() { Produce = null; Text = null; Tag = null; }
        }

        static string _primary, _fallback, _pluginDir;
        static string _dir;                    // the folder written to; null = none this launch
        static int _dirState;                  // 1 the mod folder, 2 the local app-data folder, -1 none
        static Action<string> _log;
        static readonly Dictionary<string, FileState> _files = new Dictionary<string, FileState>(StringComparer.OrdinalIgnoreCase);
        static readonly HashSet<string> _swept = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// The harness: throws between the .tmp write and the move (a crash there must leave the old file).
        internal static Action BeforeMoveForTests;

        /// "the mod folder" / "the local app-data folder" / null (no folder can be written this launch).
        public static string FolderLabel => _dirState == 1 ? "the mod folder" : _dirState == 2 ? "the local app-data folder" : null;

        /// Plugin.Load (main thread): where the files live; the folder to write is chosen now (probe write) and said once.
        public static void Init(string pluginDir, Action<string> log)
        {
            _log = log;
            try
            {
                _pluginDir = pluginDir;
                _primary = Path.Combine(pluginDir, "nfhub");
                _fallback = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FM27CAPA", "nfhub");
            }
            catch { }
            ChooseFolder();
        }

        /// The offline harness: other folders, and every launch-wide state back to its start.
        internal static void ResetForTests(string primary, string fallback, Action<string> log)
        {
            _log = log;
            _pluginDir = null;
            _primary = primary;
            _fallback = fallback;
            _files.Clear();
            _swept.Clear();
            BeforeMoveForTests = null;
            ChooseFolder();
        }

        static void ChooseFolder()
        {
            _dir = null;
            if (Usable(_primary)) { _dir = _primary; _dirState = 1; Say("using the mod folder"); }
            else if (Usable(_fallback)) { _dir = _fallback; _dirState = 2; Say("using the local app-data folder (the mod folder can't be written)"); }
            else { _dirState = -1; Say("off for this launch - no folder can be written"); }
        }

        static bool Usable(string dir)
        {
            if (string.IsNullOrEmpty(dir)) return false;
            try
            {
                Directory.CreateDirectory(dir);
                string probe = Path.Combine(dir, ".probe.tmp");
                File.WriteAllBytes(probe, new byte[] { 1 });
                File.Delete(probe);
                return true;
            }
            catch { return false; }
        }

        static FileState St(string file)
        {
            if (!_files.TryGetValue(file, out var st)) _files[file] = st = new FileState { Name = file };
            return st;
        }

        static string HeaderOf(string file) =>
            string.Equals(file, Presets, StringComparison.OrdinalIgnoreCase) ? SavedText.PresetsHeader
            : string.Equals(file, Tabs, StringComparison.OrdinalIgnoreCase) ? SavedText.TabsHeader
            : IsList(file) ? SavedText.ListHeader
            : IsNote(file) ? SavedText.NoteHeader
            : "NFHUB " + Path.GetFileNameWithoutExtension(file).ToUpperInvariant();

        static bool IsList(string file) => string.Equals(file, Lists, StringComparison.OrdinalIgnoreCase);
        static bool IsNote(string file) => string.Equals(file, Notes, StringComparison.OrdinalIgnoreCase);
        /// Made by hand, and one thing ("your list was", "your note was"): failed writes don't switch it off for the launch.
        static bool ByHand(string file) => IsList(file) || IsNote(file);

        static int CapOf(string file) => string.Equals(file, Tabs, StringComparison.OrdinalIgnoreCase) || IsList(file) ? TabsCap : PresetsCap;

        static string What(string file) =>
            string.Equals(file, Presets, StringComparison.OrdinalIgnoreCase) ? "presets"
            : string.Equals(file, Tabs, StringComparison.OrdinalIgnoreCase) ? "tabs" : Path.GetFileNameWithoutExtension(file);   // "list", "note"

        // ------------------------------------------------------------ read

        /// The file as it was at this launch's first read (later calls return the same result: callers keep their own model
        /// in memory and write it whole). Never throws.
        public static SavedLoad Load(string file)
        {
            var st = St(file);
            if (st.Load != null) return st.Load;
            var res = new SavedLoad { File = file, State = SavedState.Missing, Doc = new SavedDoc(HeaderOf(file)) };
            st.Load = res;
            try
            {
                string path = FindCopy(file, out string folder);
                if (path == null) { Say($"{file} - none yet"); return res; }
                st.ReadPath = path;
                res.Folder = folder;
                int cap = CapOf(file);
                if (new FileInfo(path).Length > cap)
                {
                    Off(st, res, SavedState.Locked, $"bigger than {cap / 1024} KB");
                    Say($"{file} is bigger than {cap / 1024} KB - not read, kept as it is, not written this launch");
                    return res;
                }
                byte[] bytes;
                try { bytes = File.ReadAllBytes(path); }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                {
                    Off(st, res, SavedState.Locked, "can't be read now");
                    Say($"{file} can't be read now ({Err(e)}) - not written this launch");
                    return res;
                }
                var doc = SavedText.Parse(new UTF8Encoding(false).GetString(bytes), HeaderOf(file), out string damage);
                if (doc == null) return Damaged(st, res, path, damage);
                res.Doc = doc;
                res.BadBlocks = doc.BadBlocks;
                if (doc.Version > SavedText.Format)
                {
                    Off(st, res, SavedState.Newer, $"written by a newer NFHub (format {doc.Version})");
                    Say($"{file} was written by a newer NFHub (format {doc.Version}) - read only this launch");
                    return res;
                }
                res.State = SavedState.Ok;
                if (doc.BadBlocks > 0)
                {
                    st.BadCopy = true;
                    Say($"{file}: {doc.BadBlocks} block{(doc.BadBlocks == 1 ? "" : "s")} couldn't be read - left out (the file is kept as {file}.bad at the next save)");
                }
                Say(Describe(file, doc) + (folder != FolderLabel ? $" (from {folder})" : ""));
                return res;
            }
            catch (Exception e)
            {
                Off(st, res, SavedState.Locked, "can't be read");
                Say($"{file} can't be read ({Err(e)}) - not written this launch");
                return res;
            }
        }

        /// The copy to read: the mod folder's, unless only the other folder has one or the other one is newer.
        static string FindCopy(string file, out string folder)
        {
            folder = null;
            string p1 = _primary == null ? null : Path.Combine(_primary, file), p2 = _fallback == null ? null : Path.Combine(_fallback, file);
            bool e1 = p1 != null && File.Exists(p1), e2 = p2 != null && File.Exists(p2);
            if (e1 && e2)
            {
                bool second = false;
                try { second = File.GetLastWriteTimeUtc(p2) > File.GetLastWriteTimeUtc(p1); } catch { }
                if (second) e1 = false;
            }
            if (e1) { folder = "the mod folder"; return p1; }
            if (e2) { folder = "the local app-data folder"; return p2; }
            return null;
        }

        /// A bad header or no readable block (T8): kept as .bad (replacing an older .bad), then the last good copy (.bak, in
        /// that folder first), else empty. A file that can't even be renamed is treated as locked (never written over).
        static SavedLoad Damaged(FileState st, SavedLoad res, string path, string damage)
        {
            string file = st.Name;
            try { File.Move(path, path + ".bad", true); }
            catch (Exception e)
            {
                Off(st, res, SavedState.Locked, $"damaged ({damage}) and can't be renamed now");
                Say($"{file} is damaged ({damage}) and can't be renamed now ({Err(e)}) - not written this launch");
                return res;
            }
            st.ReadPath = null;
            res.Why = damage;
            st.BakDone = true;   // the .bak is the good copy now: never replaced by this launch
            string other = OtherFolderPath(path, file);
            foreach (var bak in other == null ? new[] { path + ".bak" } : new[] { path + ".bak", other + ".bak" })
            {
                try
                {
                    if (!File.Exists(bak) || new FileInfo(bak).Length > CapOf(file)) continue;
                    string text = new UTF8Encoding(false).GetString(File.ReadAllBytes(bak));
                    var doc = SavedText.Parse(text, HeaderOf(file), out _);
                    if (doc == null) continue;
                    res.Doc = doc;
                    res.BadBlocks = doc.BadBlocks;
                    st.ReadPath = bak;
                    if (doc.Version > SavedText.Format)
                    {
                        Off(st, res, SavedState.Newer, $"written by a newer NFHub (format {doc.Version})");
                        Say($"{file} is damaged ({damage}) - kept as {file}.bad; its last good copy (.bak) was written by a newer NFHub - read only this launch");
                        return res;
                    }
                    res.State = SavedState.FromBak;
                    Say($"{file} is damaged ({damage}) - kept as {file}.bad, loaded the last good copy (.bak)");
                    // 1.0.1 (S27): the file itself written again now, with the good copy's whole text (the .bak stays: BakDone).
                    // With no change made this launch nothing else writes it, and the next launch found no file and started empty
                    // (it can't fall back to the .bak then: deleting the file is how a user starts over). A write that fails is
                    // tried again by Tick. Not over a file that is there (the damaged one was the other folder's)
                    if (_dir != null && !File.Exists(Path.Combine(_dir, file))) FlushNow(file, () => text);
                    return res;
                }
                catch { }
            }
            res.State = SavedState.Empty;
            Say($"{file} is damaged ({damage}) - kept as {file}.bad, started empty (no good copy)");
            return res;
        }

        static string OtherFolderPath(string path, string file)
        {
            try
            {
                string dir = Path.GetDirectoryName(path);
                string other = string.Equals(dir, _primary, StringComparison.OrdinalIgnoreCase) ? _fallback : _primary;
                return other == null ? null : Path.Combine(other, file);
            }
            catch { return null; }
        }

        static void Off(FileState st, SavedLoad res, SavedState state, string why)
        {
            res.State = state;
            res.Why = why;
            st.Off = true;
            st.Clear();
        }

        /// "presets.txt - 3 player / 1 staff presets read (written by 0.10.28)", "tabs.txt - 2 tab sets read (...)".
        static string Describe(string file, SavedDoc doc)
        {
            string by = doc.WrittenBy == null ? "" : $" (written by {SavedText.Clean(doc.WrittenBy, 20)})";
            if (string.Equals(file, Presets, StringComparison.OrdinalIgnoreCase))
            {
                var pr = doc.Blocks.Where(b => b.Kind == "preset").ToList();
                if (pr.Count == 0) return $"{file} - none yet{by}";
                // a preset's kind: its kind= line, else its [filters players|staff] block (Part B writes both)
                string KindOf(SavedBlock b) => b.Get("kind") ?? b.Children.Select(SavedText.FiltersKindOf).FirstOrDefault(k => k != null);
                int pl = pr.Count(b => KindOf(b) == "players"), sf = pr.Count(b => KindOf(b) == "staff");
                return $"{file} - {pl} player / {sf} staff preset{(pr.Count == 1 ? "" : "s")} read{by}";
            }
            if (string.Equals(file, Tabs, StringComparison.OrdinalIgnoreCase))
            {
                int n = doc.Blocks.Count(b => b.Kind == "tabset");
                return n == 0 ? $"{file} - none yet{by}" : $"{file} - {n} tab set{(n == 1 ? "" : "s")} read{by}";
            }
            if (IsList(file))
            {
                var ls = doc.Blocks.Where(b => b.Kind == "list").ToList();
                int players = ls.Sum(b => b.Keys.Count(k => k.Key == "player"));
                return ls.Count == 0 ? $"{file} - none yet{by}" : $"{file} - the list{(ls.Count == 1 ? "" : "s")} of {ls.Count} save{(ls.Count == 1 ? "" : "s")} read, {players} player{(players == 1 ? "" : "s")}{by}";
            }
            if (IsNote(file)) return doc.Blocks.Any(b => b.Kind == "note") ? $"{file} - your note read{by}" : $"{file} - empty{by}";
            return $"{file} - {doc.Blocks.Count} block{(doc.Blocks.Count == 1 ? "" : "s")} read{by}";
        }

        // ------------------------------------------------------------ write

        /// True while this file can be written this launch: its Load ran and found nothing that forbids it, a folder can be
        /// written, and fewer than 3 writes in a row failed.
        public static bool WritesOn(string file) => _dir != null && _files.TryGetValue(file, out var st) && st.Load != null && !st.Off;

        /// WritesOn, or off only after failed writes of a file that tries again at its next change (ByHand).
        public static bool CanStillWrite(string file) => WritesOn(file) || (_dir != null && ByHand(file) && _files.TryGetValue(file, out var st) && st.OffFails);

        /// A write waits (MarkDirty, or a failed one waiting for its retry).
        public static bool Pending(string file) => _files.TryGetValue(file, out var st) && st.Pending;

        /// Write the file delaySeconds from now (presets 0: the next frame; tabs 2 s after the last change, at most 30 s after
        /// the first). produce runs ONCE on the main thread when the write is due and returns the whole file (null: nothing
        /// to write); a later MarkDirty replaces it. tag (tabs: the career the producer captured): a pending write with
        /// another tag is written first, at once, so a write captured for the old career never runs as the new one's
        /// (ADDENDUM B). Ignored before Load ran (said once) and while writes are off.
        public static void MarkDirty(string file, Func<string> produce, float delaySeconds, float now, string tag = null)
        {
            if (produce == null) return;
            var st = St(file);
            if (st.Load == null)
            {
                if (!st.NotReadLogged) { st.NotReadLogged = true; Say($"{file} isn't read yet - not written (never before it is read)"); }
                return;
            }
            // 1.0.1: the list (and the note) is made by hand, one click at a time: a file another program had open for a second isn't given up for
            // the launch - the next change writes all of it. (Presets and tabs: as before)
            if (st.OffFails && ByHand(file)) { st.OffFails = st.Off = false; st.Fails = 0; }
            if (!WritesOn(file)) return;
            if (st.Pending && st.Tag != tag) WriteNow(st, now);
            if (!st.Pending) st.FirstAt = now;
            st.Produce = produce;
            st.Text = null;
            st.Tag = tag;
            st.Due = Math.Min(now + Math.Max(0f, delaySeconds), st.FirstAt + MaxWait);
        }

        /// Write now, synchronously (ADDENDUM A: the old save's tabs at a save switch, before anything of the new save is
        /// shown). produce null: the pending write (if any); else this producer replaces it. True when the file was written.
        /// A failed write keeps its text for Tick's retry (the producer never runs twice). Never throws.
        public static bool FlushNow(string file, Func<string> produce = null)
        {
            try
            {
                if (!_files.TryGetValue(file, out var st) || st.Load == null) return false;
                if (produce != null) { st.Produce = produce; st.Text = null; }
                if (!st.Pending) return false;
                return WriteNow(st, float.NegativeInfinity);
            }
            catch { return false; }
        }

        /// Forget the pending write (a producer captured for a career whose tabs are no longer wanted on disk).
        public static void Drop(string file)
        {
            if (_files.TryGetValue(file, out var st)) st.Clear();
        }

        /// Runner.Update, every frame, after Hub.Tick (own try): writes what is due.
        public static void Tick(float now)
        {
            if (_files.Count == 0) return;
            // no list copy (every frame): WriteNow never adds a file
            foreach (var st in _files.Values)
                if (st.Pending && now >= st.Due) WriteNow(st, now);
        }

        /// The note FILTERS shows when the file can't be saved (null: all fine), in simple words.
        public static string Note(string file)
        {
            string what = What(file);
            if (_dir == null) return $"NFHub can't save your {what}: no folder can be written (see capa.log)";
            if (!_files.TryGetValue(file, out var st) || st.Load == null) return null;
            switch (st.Load.State)
            {
                case SavedState.Locked: return $"NFHub can't read your saved {what} right now - changes aren't saved this launch (see capa.log)";
                case SavedState.Newer: return $"Your {what} {(ByHand(file) ? "was" : "were")} saved by a newer NFHub - changes aren't saved this launch";
            }
            if (st.Off) return $"NFHub can't save your {what} right now (see capa.log)";
            if (st.Load.State == SavedState.FromBak) return $"NFHub couldn't read your saved {what}. It kept the file as {file}.bad and loaded the last good copy.";
            if (st.Load.State == SavedState.Empty) return $"NFHub couldn't read your saved {what}. It kept the file as {file}.bad and started without {(ByHand(file) ? "it" : "them")}.";
            return null;
        }

        static bool WriteNow(FileState st, float now)
        {
            string file = st.Name;
            if (!WritesOn(file)) { st.Clear(); return false; }
            string text = st.Text;
            if (text == null)
            {
                var produce = st.Produce;
                st.Produce = null;
                try { text = produce?.Invoke(); }
                catch (Exception e)
                {
                    st.Clear();
                    if (++st.ProduceErrs <= 3) Say($"{file} couldn't be put together ({Err(e)}) - not written");
                    return false;
                }
                if (text == null) { st.Clear(); return false; }
                st.Text = text;
            }
            var bytes = new UTF8Encoding(false).GetBytes(text);
            int cap = CapOf(file);
            if (bytes.Length > cap)
            {
                st.Clear();
                if (!st.TooBigLogged) { st.TooBigLogged = true; Say($"{file} would be bigger than {cap / 1024} KB - not written"); }
                return false;
            }
            string path = Path.Combine(_dir, file);
            var sw = Stopwatch.StartNew();
            try
            {
                Directory.CreateDirectory(_dir);
                if (_swept.Add(_dir)) SweepTmp(_dir);
                if (st.BadCopy || !st.BakDone)
                {
                    // T8: a file read with bad blocks is kept as .bad once before its first rewrite; a clean one as .bak (the
                    // copy this launch read: the last good copy for the next launch, never the previous write)
                    try
                    {
                        if (st.ReadPath != null && File.Exists(st.ReadPath))
                        {
                            if (st.BadCopy) File.Copy(st.ReadPath, path + ".bad", true);
                            else if (st.Load.State == SavedState.Ok && st.Load.BadBlocks == 0) File.Copy(st.ReadPath, path + ".bak", true);
                        }
                    }
                    catch (Exception e)
                    {
                        // review R1-8: the file read with bad blocks IS the one about to be written over: without its .bad copy
                        // that would lose the unread blocks' text (T8). A failed write instead (BadCopy stays set): tried again
                        // 0.25 s / 0.5 s later, off for the launch after 3. Read from the other folder: written as before
                        // (that original isn't touched).
                        if (st.BadCopy && string.Equals(st.ReadPath, path, StringComparison.OrdinalIgnoreCase))
                        {
                            if (!st.FailLogged) Say($"{file}: the .bad copy couldn't be made ({Err(e)}) - not written over without it");
                            throw;
                        }
                        Say($"{file}: the {(st.BadCopy ? ".bad" : ".bak")} copy couldn't be made ({Err(e)})");
                    }
                    st.BadCopy = false;
                    st.BakDone = true;
                }
                WriteAtomic(path, bytes);
                st.ReadPath = path;
                st.Clear();
                st.Fails = 0;
                st.FailLogged = false;
                st.Writes++;
                if (st.Writes <= 20 || st.Writes % 50 == 0)
                    Say($"wrote {file} ({bytes.Length.ToString("N0", CultureInfo.InvariantCulture)} bytes, {sw.ElapsedMilliseconds.ToString(CultureInfo.InvariantCulture)} ms)");
                return true;
            }
            catch (Exception e)
            {
                try { File.Delete(path + ".tmp"); } catch { }
                st.Fails++;
                if (st.Fails >= MaxFails)
                {
                    st.Off = st.OffFails = true;
                    st.Clear();
                    Say($"{file} can't be written ({Err(e)}, {MaxFails} tries) - {(ByHand(file) ? "tried again at the next change" : "not saved again this launch")}");
                }
                else
                {
                    // a sharing violation (an antivirus or indexer has the file open) is usually gone in a moment: 0.25 s, then 0.5 s;
                    // a FlushNow that failed (now = -infinity) is tried again on the next frame
                    st.Due = float.IsNegativeInfinity(now) ? now : now + 0.25f * st.Fails;
                    if (!st.FailLogged) { st.FailLogged = true; Say($"{file} couldn't be written ({Err(e)}) - trying again"); }
                }
                return false;
            }
        }

        static void WriteAtomic(string path, byte[] data)
        {
            string tmp = path + ".tmp";
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                fs.Write(data, 0, data.Length);
                fs.Flush(true);
            }
            BeforeMoveForTests?.Invoke();
            File.Move(tmp, path, true);
        }

        /// Leftover *.tmp files (a write cut off) older than 10 minutes; once per launch, at the first write.
        static void SweepTmp(string dir)
        {
            try
            {
                foreach (var f in Directory.GetFiles(dir, "*.tmp"))
                    if ((DateTime.UtcNow - File.GetLastWriteTimeUtc(f)).TotalMinutes > 10) { try { File.Delete(f); } catch { } }
            }
            catch { }
        }

        // ------------------------------------------------------------ log (T25: never a path or the Windows user name)

        static void Say(string s)
        {
            try { _log?.Invoke(Scrub("NFHub saved files: " + s)); } catch { }
        }

        /// An exception for capa.log: file errors as their type and code only; anything else its type and scrubbed message.
        static string Err(Exception e) =>
            e is IOException || e is UnauthorizedAccessException ? $"{e.GetType().Name} 0x{e.HResult.ToString("X8", CultureInfo.InvariantCulture)}"
            : e.GetType().Name + ": " + Scrub(e.Message);

        internal static string Scrub(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            try
            {
                foreach (var p in new[] { _primary, _fallback, _pluginDir,
                             Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                             Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) })
                {
                    if (string.IsNullOrEmpty(p)) continue;
                    s = s.Replace(p, "<folder>", StringComparison.OrdinalIgnoreCase);
                    s = s.Replace(p.Replace('\\', '/'), "<folder>", StringComparison.OrdinalIgnoreCase);
                }
                string u = Environment.UserName;
                if (!string.IsNullOrEmpty(u) && u.Length >= 3) s = s.Replace(u, "<user>", StringComparison.OrdinalIgnoreCase);
            }
            catch { }
            return s;
        }
    }
}
