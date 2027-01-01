using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.UIElements;

namespace FM27CAPA
{
    /// 0.10.28, my presets: one of the user's own presets - its filters and sort as presets.txt keeps them (the user's picks
    /// D3-D8: filters + sort only, never the name box, MEN / WOMEN / ALL or a Like <player> target). Kind "players" (PLAYERS,
    /// CLUB / NATION) or "staff". Id: its stable number (a rename keeps its light and the tab names). Block: its [preset]
    /// block in the file, written back as it is while untouched - a value this NFHub couldn't use stays in the file.
    sealed class MyPreset
    {
        public int Id;
        public string Kind = "players", Name = "";
        public string Sort;          // a SortKey name (null: the mode's own sort)
        public bool Desc = true;
        public FilterRec Rec;
        public SavedBlock Block;
        public readonly List<string> Dropped = new List<string>();   // what reading it left out (kept in the file)
    }

    /// 0.10.28, my presets: the presets file's side of own presets, as text and records only (no Unity, FM or Hub code: an
    /// offline check compiles this class with SavedText.cs). The file (SavedStore.Presets, format SavedText.cs):
    ///
    ///   NFHUB PRESETS 1
    ///   written-by=0.10.28
    ///   next=4
    ///
    ///   [preset]
    ///   id=3
    ///   kind=players
    ///   name=U21 strikers
    ///   sort=PA desc
    ///   [filters players]
    ///   age=14-21
    ///   pos=ST
    ///   [end]
    ///   [end]
    ///
    /// A block NFHub can't show (another kind, no name, a name twice, more than 20 of a kind) stays in the file untouched.
    static class MyPresetsText
    {
        /// D7: own presets per kind (players, staff); FILTERS' MY PRESETS pool has as many cells.
        public const int PerKind = 20;

        /// A typed name as it is kept (T19): control characters out, runs of white space one space, trimmed, at most max
        /// characters (24: fits FILTERS' cells and the tab title).
        public static string CleanName(string s, int max = SavedText.PresetNameMax)
        {
            string t = SavedText.Clean(s, 4096);
            if (t.Length == 0) return "";
            var sb = new StringBuilder(t.Length);
            bool space = false;
            foreach (char c in t)
            {
                if (char.IsWhiteSpace(c)) { space = true; continue; }
                if (space && sb.Length > 0) sb.Append(' ');
                space = false;
                sb.Append(c);
            }
            return SavedText.Clean(sb.ToString(), max);
        }

        /// One name for the user whatever its case ("u21 strikers" is "U21 Strikers"); never the culture's rules (Turkish I).
        public static bool SameName(string a, string b) => string.Equals(a ?? "", b ?? "", StringComparison.OrdinalIgnoreCase);

        /// The key of a preset's light (T18): never a bare label - a built-in's _presetSig key is its label.
        public static string SigKey(MyPreset p) => (p.Kind == "staff" ? "my:s:" : "my:p:") + p.Id.ToString(CultureInfo.InvariantCulture);

        /// The block's kind: its kind= line, else its filters block's; null for a kind this NFHub doesn't know.
        public static string KindOf(SavedBlock b)
        {
            var k = (b.Get("kind") ?? "").Trim();
            if (k.Equals("players", StringComparison.OrdinalIgnoreCase)) return "players";
            if (k.Equals("staff", StringComparison.OrdinalIgnoreCase)) return "staff";
            if (k.Length > 0) return null;   // a newer NFHub's kind: kept, not shown
            foreach (var c in b.Children)
            {
                var fk = SavedText.FiltersKindOf(c);
                if (fk == "staff") return "staff";
                if (fk == "players" || fk == "club") return "players";
            }
            return null;
        }

        /// The filters block a preset is read from (and Refill replaces): the one of its kind, else the first one.
        static int FiltersAt(SavedBlock b, string kind)
        {
            int at = b.Children.FindIndex(c => SavedText.FiltersKindOf(c) == kind);
            return at >= 0 ? at : b.Children.FindIndex(c => SavedText.FiltersKindOf(c) != null);
        }

        /// The presets NFHub shows, in file order (players and staff mixed). A preset without a usable id gets the next free
        /// one, set in its block (written with the next save). notes: what was left out of the list, in simple words.
        /// next: the number the next new preset gets (never one used before: header next=, else the largest id + 1).
        public static List<MyPreset> Read(SavedDoc doc, SavedVocab words, List<string> notes, out int next)
        {
            var res = new List<MyPreset>();
            notes ??= new List<string>();
            int maxId = 0;
            foreach (var b in doc.Blocks)
                if (b.Kind == "preset" && SavedText.ParseInt((b.Get("id") ?? "").Trim(), out int id) && id > maxId) maxId = id;
            int fromHead = 0;
            var nx = doc.Keys.FirstOrDefault(e => e.Key == "next");
            if (nx != null && SavedText.ParseInt(nx.Value.Trim(), out int h)) fromHead = h;
            next = Math.Max(1, Math.Max(fromHead, maxId + 1));
            var ids = new HashSet<int>();
            int players = 0, staff = 0, others = 0;
            foreach (var b in doc.Blocks)
            {
                if (b.Kind != "preset") { others++; continue; }   // another NFHub's block: kept as it is
                string kind = KindOf(b);
                string name = CleanName(b.Get("name"));
                if (kind == null) { notes.Add($"a preset of a kind this NFHub doesn't know ('{SavedText.Clean(name, 30)}')"); continue; }
                if (name.Length == 0) { notes.Add($"a {kind} preset without a name"); continue; }
                if (res.Any(p => p.Kind == kind && SameName(p.Name, name))) { notes.Add($"'{name}' a second time ({kind})"); continue; }
                if ((kind == "staff" ? staff : players) >= PerKind) { notes.Add($"'{name}' (more than {PerKind} {(kind == "staff" ? "staff" : "player")} presets)"); continue; }
                if (!SavedText.ParseInt((b.Get("id") ?? "").Trim(), out int pid) || pid <= 0 || !ids.Add(pid))
                {
                    pid = next++;
                    ids.Add(pid);
                    b.Set("id", pid.ToString(CultureInfo.InvariantCulture));
                }
                var p = new MyPreset { Id = pid, Kind = kind, Name = name, Block = b };
                var sv = b.Get("sort");
                if (sv != null)
                {
                    if (SavedText.ParseSort(sv, words, out string key, out bool desc)) { p.Sort = key; p.Desc = desc; }
                    else p.Dropped.Add($"sort '{SavedText.Clean(sv, 20)}' (unknown)");
                }
                int at = FiltersAt(b, kind);
                p.Rec = SavedText.ReadFilters(at >= 0 ? b.Children[at] : null, kind, p.Dropped, words);
                p.Rec.Kind = kind;
                if (kind == "staff") staff++; else players++;
                res.Add(p);
            }
            if (others > 0) notes.Add($"{others} block{(others == 1 ? "" : "s")} of another kind (a newer NFHub's)");
            return res;
        }

        /// A new preset's block: id, kind, name, sort, then its filters (only values that differ from the kind's defaults).
        public static SavedBlock NewBlock(MyPreset p, SavedVocab words)
        {
            var b = new SavedBlock("preset");
            b.Add("id", p.Id);
            b.Add("kind", p.Kind);
            b.Add("name", p.Name);
            if (p.Sort != null) b.Add("sort", SavedText.FormatSort(p.Sort, p.Desc));
            var fb = SavedText.NewFiltersBlock(p.Kind);
            SavedText.WriteFilters(fb, p.Rec ?? FilterRec.For(p.Kind), words);
            b.AddChild(fb);
            return b;
        }

        /// Replace (the same name saved again): new filters and sort in the same block, at the same place in the file. Its id,
        /// its other lines and blocks and the filters' lines a newer NFHub wrote (Extra, T5) stay.
        public static void Refill(MyPreset p, FilterRec rec, string sort, bool desc, SavedVocab words)
        {
            if (p.Rec != null) foreach (var e in p.Rec.Extra) rec.Extra.Add(e);
            rec.Kind = p.Kind;
            p.Rec = rec;
            p.Sort = sort;
            p.Desc = desc;
            p.Dropped.Clear();
            var b = p.Block;
            if (b == null) { p.Block = NewBlock(p, words); return; }
            if (sort != null) b.Set("sort", SavedText.FormatSort(sort, desc));
            else b.Keys.RemoveAll(e => e.Key == "sort");
            if (b.Get("kind") == null) b.Set("kind", p.Kind);
            var fb = SavedText.NewFiltersBlock(p.Kind);
            SavedText.WriteFilters(fb, rec, words);
            int at = FiltersAt(b, p.Kind);
            if (at >= 0) b.Children[at] = fb;
            else b.Children.Add(fb);
        }

        /// Rename: the name line only (the filters block stays byte for byte).
        public static void Rename(MyPreset p, string name)
        {
            p.Name = name;
            p.Block?.Set("name", name);
        }

        /// The header's next= (unchanged when it already says it, so an untouched file is written back as read).
        public static void SetNext(SavedDoc d, int next)
        {
            string v = next.ToString(CultureInfo.InvariantCulture);
            int at = d.Keys.FindIndex(e => e.Key == "next");
            if (at >= 0 && d.Keys[at].Value.Trim() == v && d.Keys.Count(e => e.Key == "next") == 1) return;
            d.Keys.RemoveAll(e => e.Key == "next");
            var n = new SavedEntry("next", v);
            if (at < 0 || at > d.Keys.Count) d.Keys.Add(n); else d.Keys.Insert(at, n);
        }

        /// D5: a name made from the filters' chip texts ("Age up to 21, PA 160+"), at most 24 characters. Notes in brackets
        /// ("(waits for the in-game date)", "(accomplished)") and symbols the skin's fonts lack go; a built-in preset's name
        /// gets " (mine)"; one of the user's own (taken) a number (" 2"). "" when there are no chips.
        /// 1.0.1 (S22): a chip's date goes too ("New youth since 13 Jul 2026", "Fallers −3 since 1 Aug 2026"): the preset
        /// follows the reading of the day, the date in its name wouldn't.
        public static string AutoName(IEnumerable<string> chips, Func<string, bool> builtIn, Func<string, bool> taken)
        {
            var parts = new List<string>();
            foreach (var c in chips ?? Enumerable.Empty<string>())
            {
                if (string.IsNullOrWhiteSpace(c)) continue;
                string t = c;
                int cut = t.IndexOf(" (", StringComparison.Ordinal);
                if (cut > 0) t = t.Substring(0, cut);
                cut = t.IndexOf(" since ", StringComparison.Ordinal);   // 1.0.1 (S22)
                if (cut > 0) t = t.Substring(0, cut);
                t = t.Replace("≤ ", "up to ").Replace("≤", "up to ").Replace("≥ ", "at least ").Replace("≥", "at least ").Replace("✕", "").Trim();
                if (t.Length > 0) parts.Add(t);
            }
            string s = Fit(string.Join(", ", parts), SavedText.PresetNameMax);
            if (s.Length == 0) return "";
            builtIn ??= _ => false;
            taken ??= _ => false;
            if (builtIn(s)) s = Fit(s, SavedText.PresetNameMax - 7) + " (mine)";
            if (!taken(s) && !builtIn(s)) return s;
            for (int n = 2; n < 100; n++)
            {
                string tail = " " + n.ToString(CultureInfo.InvariantCulture);
                string t = Fit(s, SavedText.PresetNameMax - tail.Length) + tail;
                if (!taken(t) && !builtIn(t)) return t;
            }
            return s;
        }

        /// CleanName at max characters, without a separator left dangling at the cut ("Age up to 21,").
        static string Fit(string s, int max) => CleanName(s, max).TrimEnd(' ', ',', ':', '·', '-', '–');
    }

    /// 0.10.28, my presets (the user's picks D3, D5-D8, D11): the user saves the shown filters + sort as a named preset of
    /// his own, applies, replaces, renames and deletes it, and it survives FM restarts (presets.txt, one list for every save).
    ///
    /// Where (D3): FILTERS only - "Save as preset" in the FILTERS head opens a save strip under it; MY PRESETS sits under
    /// PRESETS in BASICS (both looks). The main screen is unchanged but for the chips row's note of picks left out (D11) or
    /// waiting for the list (T12).
    ///
    /// The rules the built-ins already follow: applying replaces every filter and the sort (MEN / WOMEN / ALL, the mode,
    /// ROWS and the tab stay), and a preset is lit while the shown filters are its filters. Own presets light by their own
    /// keys (my:p:<id>, my:s:<id>: T18) with signatures worked out from the preset's own Filters against the list read now
    /// - clubs, leagues and nations are found again by name in every save (Leeds United is 394 in one save, 426 in
    /// another) - so they light after an FM restart without a click. One-club CLUB doesn't offer presets that use Free
    /// agents only or Too good for club (not applied there, as the built-in Too good for club).
    ///
    /// Pools only (no delegates after the first build): 20 cells built once, each calling by index; one producer for every
    /// write. Every click and key handler has its own try.
    static partial class Hub
    {
        const int MyPool = MyPresetsText.PerKind;

        static readonly List<MyPreset> _myAll = new();   // shown presets of both kinds, in file order
        static SavedDoc _myDoc;                           // presets.txt as read (and changed since): what is written
        static bool _myLoaded;
        static int _myNext = 1, _myVer, _myLogs, _myDriftLogs;
        static readonly Func<string> _myProduce = ProduceMyPresets;   // every write's producer (no delegate per click)

        // lit signatures (T18), worked out again when the list (IndexVersion), the presets or "a list is read" change
        static readonly Dictionary<string, string> _mySig = new();
        static int _mySigsIdx = int.MinValue, _mySigsVer = -1;
        static bool _mySigsListed;

        // MY PRESETS (BASICS): the pool
        static readonly VisualElement[] _myCell = new VisualElement[MyPool];
        static readonly Button[] _myBtn = new Button[MyPool], _myX = new Button[MyPool];
        static readonly MyPreset[] _myAt = new MyPreset[MyPool];   // the preset each cell showed when painted last
        static Label _myHead, _myEmpty, _myFileNote;
        static string _myPaintedKind;

        // the save strip (FILTERS) and the notes
        static VisualElement _myStrip;
        static TextField _myName;
        static Button _mySaveBtn, _myRenameBtn;
        static Label _myPreview, _myHint, _myMsg, _myFlash, _panelPlaceNote, _chipsPlaceNote;
        static bool _myStripOpen;
        static string _myNameSeen, _myAuto = "";
        static int _myEnterFrame = -1;
        static int _myConfirmId = -1;   // the preset whose × reads "Delete?" (by id: FIND or a mode change can move the cells)
        static float _myConfirmAt;

        static string MyKind => _staffMode ? "staff" : "players";

        static void MyLog(string s) { if (++_myLogs <= 200) Log.W("NFHub my preset: " + s); }

        // ------------------------------------------------------------ the file

        /// presets.txt into the model, once (SavedStore read it at FM start; SavedText's names come from the game's tables,
        /// ready by the first build). What couldn't be used is said once in capa.log and stays in the file.
        static void EnsureMyPresets()
        {
            if (_myLoaded) return;
            _myLoaded = true;
            try
            {
                var load = SavedStore.Load(SavedStore.Presets);
                _myDoc = load.Doc ?? new SavedDoc(SavedText.PresetsHeader);
                var notes = new List<string>();
                _myAll.AddRange(MyPresetsText.Read(_myDoc, SavedText.Vocab, notes, out _myNext));
                foreach (var p in _myAll.Where(p => p.Dropped.Count > 0).Take(20))
                    MyLog($"'{p.Name}' - left out of it (kept in the file): {string.Join(", ", p.Dropped.Take(4))}{(p.Dropped.Count > 4 ? $" and {p.Dropped.Count - 4} more" : "")}");
                if (notes.Count > 0)
                    MyLog($"{notes.Count} kept in the file but not shown: {string.Join("; ", notes.Take(5))}{(notes.Count > 5 ? $"; {notes.Count - 5} more" : "")}");
            }
            catch (Exception e)
            {
                Log.ErrOnce("NFHub my presets read", e);
                _myDoc ??= new SavedDoc(SavedText.PresetsHeader);
            }
            _myVer++;
        }

        /// The whole file, from the model (SavedStore runs it once, on the next frame, on the main thread).
        static string ProduceMyPresets() => _myDoc == null ? null : SavedText.Write(_myDoc);

        static void WriteMyPresets()
        {
            MyPresetsText.SetNext(_myDoc, _myNext);
            SavedStore.MarkDirty(SavedStore.Presets, _myProduce, 0f, Time.realtimeSinceStartup);
        }

        /// " The preset is kept until FM closes." when the file can't be written this launch (locked, newer, 3 failures).
        static string MyWriteNote()
        {
            if (SavedStore.WritesOn(SavedStore.Presets)) return "";
            string n = SavedStore.Note(SavedStore.Presets) ?? "NFHub can't save your presets right now (see capa.log)";
            return " " + n.TrimEnd('.') + ". It is kept until FM closes.";
        }

        /// 1.0.1 (S23): the same for a deleted preset, with its own ending: "kept until FM closes" is the wrong way round for it.
        /// With an "if": one made since the last write that worked (or in a launch that couldn't read the file) is simply gone.
        static string MyDeleteNote()
        {
            if (SavedStore.WritesOn(SavedStore.Presets)) return "";
            string n = SavedStore.Note(SavedStore.Presets) ?? "NFHub can't save your presets right now (see capa.log)";
            return " " + n.TrimEnd('.') + ". If it is in your saved presets file, it comes back the next time FM starts.";
        }

        // ------------------------------------------------------------ which preset, and is it lit

        /// One-club CLUB doesn't apply Free agents only or Too good for club: presets that use them aren't offered there.
        static bool MyHidden(MyPreset p) => p.Kind == "players" && OneClub && (p.Rec.FreeAgents || p.Rec.TooGood);

        static IEnumerable<MyPreset> MyShown(string kind) => _myAll.Where(p => p.Kind == kind && !MyHidden(p));

        static MyPreset FindMy(string kind, string name) => _myAll.FirstOrDefault(p => p.Kind == kind && MyPresetsText.SameName(p.Name, name));

        static bool IsBuiltInPreset(string name, string kind) =>
            MyPresetsText.SameName(name, "Reset") || (kind == "staff" ? StaffPresets : PlayerPresets).Any(x => MyPresetsText.SameName(x.label, name));

        /// The player list (and its nations, clubs, leagues) is read: places can be found by name.
        static bool ListReadNow() => MemReader.All != null && MemReader.Nations != null && MemReader.Clubs != null && MemReader.Leagues != null;

        /// The preset's own Filters (its kind's defaults, its slots), places found by name in the list read now WITHOUT the
        /// log lines and note an apply gets (the signatures are worked out again for every list: that would fill A's log).
        /// The same steps as ResolvePending, so an applied preset and its signature agree.
        static Filters QuietFilters(MyPreset p)
        {
            var rec = p.Rec;
            var places = rec.Places;
            Filters f;
            rec.Places = new List<PlaceRef>();
            try { f = FromRec(rec, p.Kind == "staff" ? 1 : 0, out _); }
            finally { rec.Places = places; }
            if (places.Count == 0 || !ListReadNow()) return f;
            LiveTuples();
            foreach (var r in places)
            {
                var live = r.Kind == "nation" ? _liveNations : r.Kind == "club" ? _liveClubs : r.Kind == "league" ? _liveLeagues : null;
                if (live == null) continue;
                int id = SavedText.ResolvePlace(r, live, MemReader.FoldText, out _, true);
                if (id >= 0) (r.Kind == "nation" ? f.Nations : r.Kind == "club" ? f.Clubs : f.Leagues).Add(id);
            }
            return f;
        }

        /// T18: every preset's signature against the list read now. A preset with places has none (never lit) until the list
        /// is read: its places wait (Pending), FilterSig doesn't see them, and "Leeds players" would light on any club.
        static void EnsureMySigs()
        {
            EnsureMyPresets();
            bool listed = ListReadNow();
            int idx = MemReader.IndexVersion;
            if (idx == _mySigsIdx && _myVer == _mySigsVer && listed == _mySigsListed) return;
            _mySigsIdx = idx;
            _mySigsVer = _myVer;
            _mySigsListed = listed;
            _mySig.Clear();
            foreach (var p in _myAll)
            {
                if (p.Rec.Places.Count > 0 && !listed) continue;
                try { _mySig[MyPresetsText.SigKey(p)] = FilterSig(QuietFilters(p)); }
                catch (Exception e) { Log.ErrOnce("NFHub my preset signature", e); }
            }
        }

        static bool MyLit(MyPreset p, string sigNow) => _mySig.TryGetValue(MyPresetsText.SigKey(p), out var s) && s == sigNow;

        // review R2-1: the own preset applied last (OnMyPreset) or saved / renamed in the strip, and the Filters object it was
        // applied to. Two presets may differ only by their sort (D8), so the signature alone can't tell which one is shown.
        // Cleared by Clear all, a built-in preset, a delete of it and the session reset; a tab or mode switch shows another
        // Filters object (LoadTabState swaps the objects), which MyAppliedFollow sees.
        static int _myAppliedId = -1;
        static Filters _myAppliedF;

        static void MyApplied(MyPreset p)
        {
            _myAppliedId = p?.Id ?? -1;
            _myAppliedF = p == null ? null : F;
        }

        /// review R2-1: F is another object than the one the preset was applied to (a tab switch, a mode switch): forget it.
        static void MyAppliedFollow()
        {
            if (!(_myAppliedF is null) && !ReferenceEquals(F, _myAppliedF)) MyApplied(null);
        }

        /// The own preset (offered here) whose filters f has now, or null: the one applied on f while its signature still
        /// matches, else a matching one whose sort is the shown sort, else the first matching one in file order.
        static MyPreset LitMy(Filters f, string kind)
        {
            EnsureMySigs();
            MyAppliedFollow();
            // review R2-2: picks waiting for the list aren't in FilterSig - no own preset is lit over them
            if (_mySig.Count == 0 || f == null || f.Pending.Count > 0) return null;
            string now = FilterSig(f), sortNow = null;
            var (dk, dd) = (_staffMode || _clubMode ? SortKey.CA : SortKey.PA, true);   // a preset without a sort gets the mode's own
            MyPreset first = null, sorted = null;
            foreach (var p in MyShown(kind))
            {
                if (!MyLit(p, now)) continue;
                if (p.Id == _myAppliedId && ReferenceEquals(f, _myAppliedF)) return p;   // review R2-1
                bool sameSort = p.Sort != null ? p.Sort == (sortNow ??= _sort.ToString()) && p.Desc == _desc : _sort == dk && _desc == dd;
                if (sorted == null && sameSort) sorted = p;
                first ??= p;
            }
            return sorted ?? first;
        }

        // ------------------------------------------------------------ MY PRESETS in BASICS (both looks)

        /// The heading, the empty-state and file notes, then a fixed pool of 20 cells: a name button (apply) and its × (delete)
        /// side by side (a button inside a button would take both clicks). Repainted for the shown kind by PaintMyPresets.
        static VisualElement BuildMyPresets()
        {
            _myPaintedKind = null;
            var box = new VisualElement();
            Ui.Column(box);
            _myHead = BasicsCaption("MY PRESETS");   // 0.10.29 (BASICS B): a caption in the PRESETS section, like the personality groups'
            box.Add(_myHead);
            _myEmpty = Th.Text("None yet. Set the filters you want, then press Save as preset (at the top, beside Reset all).", 11f, Dim);
            _myEmpty.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.Normal);
            box.Add(_myEmpty);
            _myFileNote = Th.Text("", 11f, Th.Hex("#F0A04B"));
            _myFileNote.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.Normal);
            _myFileNote.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
            box.Add(_myFileNote);
            var row = new VisualElement();
            row.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            row.style.flexWrap = new StyleEnum<Wrap>(Wrap.Wrap);
            // 0.10.29 (BASICS B): the mockup's cells - 22px tall, 6px apart sideways and 4px down, right under the caption
            Ui.Margin(row, 0f, 0f, 0f, 0f);
            for (int i = 0; i < MyPool; i++)
            {
                int ci = i;
                var cell = new VisualElement();
                Ui.Row(cell);
                Ui.Margin(cell, 0f, 0f, 6f, 4f);
                cell.style.height = new StyleLength(22f);
                var name = Btn("", () => OnMyPreset(ci), -1f, 13f);
                Ui.Margin(name, 0f, 0f, 0f, 0f);
                name.style.paddingLeft = new StyleLength(6f);
                name.style.paddingRight = new StyleLength(4f);
                name.style.paddingTop = new StyleLength(0f);
                name.style.paddingBottom = new StyleLength(0f);
                var x = Btn("✕", () => OnMyPresetX(ci), -1f, 11f);
                Ui.Margin(x, 0f, 0f, 0f, 0f);
                Ui.Pad(x, 6f, 0f);
                cell.Add(name);
                cell.Add(x);
                cell.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
                _myCell[i] = cell;
                _myBtn[i] = name;
                _myX[i] = x;
                row.Add(cell);
            }
            box.Add(row);
            return box;
        }

        /// One cell as one chip: the built-in presets' look (Skin: the blue felt-tip box when lit; Classic: the gold box), the
        /// buttons inside clear. The × that asks "Delete?" in amber.
        static void PaintMyCell(int i, bool on, bool asking)
        {
            var cell = _myCell[i];
            var name = _myBtn[i];
            var x = _myX[i];
            Ui.Box(name, Color.clear, 0f);
            Ui.Box(x, Color.clear, 0f);
            if (Th.Skin)
            {
                Th.ChipBox(cell, on);
                name.style.color = new StyleColor(on ? Th.InkStrong : Th.Ink);
                x.style.color = new StyleColor(asking ? Th.Hex("#F0A04B") : Th.Ink2);
            }
            else
            {
                Ui.Box(cell, on ? Th.Hex("#F5C542", 0.25f) : Th.Hex("#FFFFFF", 0.07f), 4f, on ? Th.Hex("#F5C542", 0.8f) : Th.Hex("#FFFFFF", 0.16f), 1f);
                name.style.color = new StyleColor(Txt);
                x.style.color = new StyleColor(asking ? Th.Hex("#F0A04B") : Dim);
            }
            // 0.10.29 (BASICS B): the user's own presets marked with a 3px accent line at the left (after the box, which resets it)
            cell.style.borderLeftWidth = new StyleFloat(3f);
            cell.style.borderLeftColor = new StyleColor(Gold);   // Skin: the accent blue; Classic: gold
        }

        /// The pool for the shown kind (players in PLAYERS and CLUB / NATION, staff in STAFF): names, lit or not, "Delete?",
        /// FIND ("preset my <name>"; not in _searchRows: an empty FIND would show empty cells), the heading while any cell
        /// shows. From PaintPresets (every filter change and query, the refreshers) and ApplyFilterSearch.
        static void PaintMyPresets()
        {
            try { MyAppliedFollow(); }   // review R2-1: every query and filter change ends here - a tab switch forgets the applied preset
            catch (Exception e) { Log.ErrOnce("NFHub my presets applied", e); }
            if (_myCell[0] is null) return;
            try
            {
                EnsureMySigs();
                string kind = MyKind;
                if (kind != _myPaintedKind) { _myPaintedKind = kind; _myConfirmId = -1; }
                string q = Fold((_filterSearch?.value ?? "").Trim());
                string now = null;
                int n = 0, matching = 0, ofKind = 0;
                foreach (var p in _myAll)
                {
                    if (p.Kind != kind) continue;
                    ofKind++;
                    if (MyHidden(p) || n >= MyPool) continue;
                    _myAt[n] = p;
                    bool asking = p.Id == _myConfirmId;
                    string text = Th.G(p.Name);
                    if (_myBtn[n].text != text) _myBtn[n].text = text;
                    string xt = asking ? "Delete?" : Th.G("✕");
                    if (_myX[n].text != xt) _myX[n].text = xt;
                    bool on = _mySig.Count > 0 && F.Pending.Count == 0 && MyLit(p, now ??= FilterSig(F));   // review R2-2: none lit while picks wait
                    PaintMyCell(n, on, asking);
                    bool match = q.Length == 0 || Fold("preset my own " + p.Name).Contains(q);
                    _myCell[n].style.display = new StyleEnum<DisplayStyle>(match ? DisplayStyle.Flex : DisplayStyle.None);
                    if (match) matching++;
                    n++;
                }
                for (int i = n; i < MyPool; i++)
                {
                    _myAt[i] = null;
                    _myCell[i].style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
                }
                _myHead.style.display = new StyleEnum<DisplayStyle>(q.Length == 0 || matching > 0 ? DisplayStyle.Flex : DisplayStyle.None);
                string empty = n > 0 ? null
                    : ofKind > 0 ? "Your presets here use Free agents only or Too good for club, which CLUB doesn't apply."
                    : "None yet. Set the filters you want, then press Save as preset (at the top, beside Reset all).";
                if (empty != null && _myEmpty.text != empty) _myEmpty.text = empty;
                _myEmpty.style.display = new StyleEnum<DisplayStyle>(empty != null && q.Length == 0 ? DisplayStyle.Flex : DisplayStyle.None);
                string note = SavedStore.Note(SavedStore.Presets);
                if (note != null && _myFileNote.text != note) _myFileNote.text = note;
                _myFileNote.style.display = new StyleEnum<DisplayStyle>(note != null && q.Length == 0 ? DisplayStyle.Flex : DisplayStyle.None);
                // 0.10.29 (BASICS B): the cells count as PRESETS rows under FIND - a preset saved, renamed or deleted while FIND
                // has text shows or hides its sheet now (every query comes here too: RebuildChips -> PaintPresets)
                ShowBasicsSections(q);
            }
            catch (Exception e) { Log.ErrOnce("NFHub my presets paint", e); }
        }

        static MyPreset CellPreset(int i)
        {
            var p = i >= 0 && i < MyPool ? _myAt[i] : null;
            return p != null && _myAll.Contains(p) ? p : null;
        }

        // ------------------------------------------------------------ apply (T17: as a built-in)

        /// A cell's name: its filters (the kind's defaults, places found by name in the list read now: D11) and its sort.
        static void OnMyPreset(int i)
        {
            try
            {
                _myConfirmId = -1;
                var p = CellPreset(i);
                if (p == null || (p.Kind == "staff") != _staffMode) return;   // a cell of the other kind, painted before a mode change
                string tally = PlaceTally(p.Rec);
                F = FromRec(p.Rec, ModeOf, out var dropped);   // a fresh object: editing the list never edits the preset
                // 1.0.1 (S20): the role picker shows the preset's phase (in / out of possession), as when FILTERS opens
                // (OpenFilterPanel): FILTERS is open already here, and the picked role was in the hidden half
                if (F.RolePhase >= 0) _rolePhaseShown = F.RolePhase;
                MyApplied(p);   // review R2-1: this one, not another with the same filters and another sort
                if (!_staffMode && (F.TransferListed || F.LoanListed)) MemReader.RefreshListedIfOlderThan(15);   // as the built-ins
                ApplyMySort(p);
                _logQuery = "my preset " + p.Name;
                FiltersChanged("my preset");
                var other = dropped.Where(d => !d.StartsWith("club '", StringComparison.Ordinal) && !d.StartsWith("league '", StringComparison.Ordinal)
                                               && !d.StartsWith("nation '", StringComparison.Ordinal)).ToList();
                MyLog($"applied '{p.Name}'{(tally != null ? " - " + tally : "")}" +
                      (other.Count > 0 ? $"; left out: {string.Join(", ", other.Take(4))}{(other.Count > 4 ? $" and {other.Count - 4} more" : "")}" : ""));
                // the first run in FM: a preset that doesn't light right after its own apply means its signature drifted
                EnsureMySigs();
                if (_mySig.TryGetValue(MyPresetsText.SigKey(p), out var sig) && sig != FilterSig(F) && _myDriftLogs++ < 3)
                    MyLog($"'{p.Name}' isn't lit after its apply (its signature and the filters shown differ - please report)");
            }
            catch (Exception e) { Log.ErrOnce("NFHub my preset", e); }
        }

        /// The saved sort through LoadTab's guards (HubTabs.cs) + SortableNow: a sort the preset's filters can't use goes to
        /// the mode's own. No saved sort: the mode's own.
        static void ApplyMySort(MyPreset p)
        {
            if (p.Sort != null && EnumByName(p.Sort, out SortKey key)) (_sort, _desc) = (key, p.Desc);
            else (_sort, _desc) = (_staffMode || _clubMode ? SortKey.CA : SortKey.PA, true);
            if (_sort == SortKey.Role && (!_staffMode || F.Role == Staff.Role.Any)) (_sort, _desc) = (_staffMode ? SortKey.CA : SortKey.PA, true);
            if (_sort == SortKey.PlayerRole && (_staffMode || F.RolePhase < 0)) (_sort, _desc) = (_staffMode || _clubMode ? SortKey.CA : SortKey.PA, true);
            if (_sort == SortKey.Similar && (_staffMode || F.SimIdx < 0)) (_sort, _desc) = (_staffMode || _clubMode ? SortKey.CA : SortKey.PA, true);
            if (_sort == SortKey.CaChange && (_staffMode || F.ChangeDir == 0)) (_sort, _desc) = (_staffMode || _clubMode ? SortKey.CA : SortKey.PA, true);
            if (_sort == SortKey.Training && (!_staffMode || F.Train == Staff.Train.None)) (_sort, _desc) = (_staffMode ? SortKey.CA : SortKey.PA, true);
            if (!SortableNow(_sort)) (_sort, _desc) = (SortKey.CA, true);
            SetSort(_sort, _desc);
        }

        /// For the log: how the preset's places fare in the list read now ("1 of 2 clubs found by name, 1 left out (not in this
        /// save)"); null when all are found by id or it has none.
        static string PlaceTally(FilterRec rec)
        {
            if (rec.Places.Count == 0) return null;
            if (!ListReadNow()) return $"{rec.Places.Count} pick{(rec.Places.Count == 1 ? " waits" : "s wait")} for the player list";
            LiveTuples();
            var parts = new List<string>();
            foreach (var kind in new[] { "club", "league", "nation" })
            {
                int total = 0, byId = 0, byName = 0, many = 0;
                foreach (var r in rec.Places.Where(x => x.Kind == kind))
                {
                    total++;
                    var live = kind == "nation" ? _liveNations : kind == "club" ? _liveClubs : _liveLeagues;
                    if (SavedText.ResolvePlace(r, live, MemReader.FoldText, out string how, true) < 0)
                    {
                        if (how.EndsWith(" matches", StringComparison.Ordinal)) many++;   // review R5-2: in this save, more than once
                        continue;
                    }
                    if (how == "id") byId++; else byName++;
                }
                int left = total - byId - byName - many;
                if (total == 0 || (byName == 0 && left == 0 && many == 0)) continue;
                string found = byName == 0 ? $"{byId} of {total} {kind}s found"
                    : byId == 0 ? $"{byName} of {total} {kind}s found by name"
                    : $"{byId + byName} of {total} {kind}s found ({byName} by name)";
                parts.Add(found + (left > 0 ? $", {left} left out (not in this save)" : "") + (many > 0 ? $", {many} left out (the name matches more than one)" : ""));
            }
            return parts.Count == 0 ? null : string.Join("; ", parts);
        }

        // ------------------------------------------------------------ delete (D6: × asks "Delete?" for 4 s)

        static void OnMyPresetX(int i)
        {
            try
            {
                var p = CellPreset(i);
                if (p == null) return;
                float now = Time.realtimeSinceStartup;
                if (_myConfirmId != p.Id || now - _myConfirmAt > 4f)
                {
                    _myConfirmId = p.Id;
                    _myConfirmAt = now;
                    PaintMyPresets();
                    return;
                }
                _myConfirmId = -1;
                if (p.Id == _myAppliedId) MyApplied(null);   // review R2-1
                _myAll.Remove(p);
                _myDoc.Blocks.Remove(p.Block);
                _mySig.Remove(MyPresetsText.SigKey(p));
                _myVer++;
                WriteMyPresets();
                MyLog($"deleted '{p.Name}' ({p.Kind})");
                MyFlash($"Deleted \"{p.Name}\".{MyDeleteNote()}");   // 1.0.1 (S23)
                PaintMyPresets();
                _myNameSeen = null;   // the strip's Save / Replace / Rename again
            }
            catch (Exception e) { Log.ErrOnce("NFHub my preset delete", e); }
        }

        // ------------------------------------------------------------ the save strip (FILTERS, under the head)

        /// FILTERS' head: "Save as preset" (before Reset all) opens / closes the strip.
        static Button BuildMyHeadButton() => Btn("Save as preset", ToggleSaveStrip, -1f, 13f);

        /// SAVE AS PRESET [name box] Save/Replace  Rename  Cancel, then a Dim line on what Replace / Rename do, the preview
        /// ("Saves: ... · sorted by ... . Not saved: ...") and an amber line for a refusal. display None until opened.
        static VisualElement BuildSaveStrip()
        {
            _myStripOpen = false;   // a rebuilt screen starts with the strip closed
            _myEnterFrame = -1;
            var strip = new VisualElement { name = "nfhub-preset-strip" };
            Ui.Column(strip);
            if (Th.Skin) Th.Sheet(strip);
            else Ui.Box(strip, Th.Hex("#161B22"), 8f, Th.Hex("#FFFFFF", 0.08f), 1f);
            Ui.Pad(strip, 14f, 10f);
            Ui.Margin(strip, 0f, 0f, 0f, 12f);
            strip.style.flexShrink = new StyleFloat(0f);
            strip.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
            var row = new VisualElement();
            Ui.Row(row);
            var cap = Th.Text("SAVE AS PRESET", 13f, Gold, true);
            Ui.Margin(cap, 0f, 0f, 10f, 0f);
            row.Add(cap);
            _myName = new TextField { name = "nfhub-preset-name" };
            _myName.maxLength = SavedText.PresetNameMax;
            _myName.style.width = new StyleLength(260f);
            _myName.style.fontSize = new StyleLength(14f);
            _myName.style.color = new StyleColor(Txt);
            StyleInput(_myName);
            row.Add(_myName);
            var hint = Th.Text($"its name (up to {SavedText.PresetNameMax} letters)", 11f, Dim);
            Ui.Margin(hint, 6f, 0f, 12f, 0f);
            row.Add(hint);
            _mySaveBtn = Btn("Save", () => MySave("button"), -1f, 13f);
            Ui.Margin(_mySaveBtn, 0f, 0f, 6f, 0f);
            row.Add(_mySaveBtn);
            _myRenameBtn = Btn("Rename", MyRename, -1f, 13f);
            Ui.Margin(_myRenameBtn, 0f, 0f, 6f, 0f);
            _myRenameBtn.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
            row.Add(_myRenameBtn);
            var cancel = Btn("Cancel", () => CloseSaveStrip("Cancel"), -1f, 13f);
            Th.Link(cancel);
            row.Add(cancel);
            strip.Add(row);
            Label Line(Color c, float top)
            {
                var l = Th.Text("", 11f, c);
                l.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.Normal);
                Ui.Margin(l, 0f, top, 0f, 0f);
                strip.Add(l);
                return l;
            }
            _myHint = Line(Dim, 6f);
            _myHint.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
            _myPreview = Line(Dim, 6f);
            _myMsg = Line(Th.Hex("#F0A04B"), 4f);
            _myMsg.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
            _myStrip = strip;
            return strip;
        }

        /// Under the FILTERS head (outside the columns' scroll): the D11 / T12 note of the shown filters and what the last
        /// save, rename or delete did.
        static VisualElement BuildMyPanelNotes()
        {
            var box = new VisualElement();
            Ui.Column(box);
            box.style.flexShrink = new StyleFloat(0f);
            Label Note()
            {
                var l = Th.Text("", 12f, Dim);
                l.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.Normal);
                Ui.Margin(l, 0f, 0f, 0f, 8f);
                l.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
                box.Add(l);
                return l;
            }
            _panelPlaceNote = Note();
            _myFlash = Note();
            return box;
        }

        /// The main screen's chips row, after Clear all: the note of the shown filters' picks (both looks: D11 / T12). Nothing
        /// else - the user kept the main screen as it was (D3); "Save as preset" is in the FILTERS head only.
        static void BuildMyChipsParts(VisualElement row)
        {
            // review R2-5: no "Save as preset" link on the main screen (D3: "Main screen unchanged")
            _chipsPlaceNote = Th.Text("", 12f, Dim);
            _chipsPlaceNote.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.Normal);
            Ui.Margin(_chipsPlaceNote, 10f, 2f, 0f, 2f);
            _chipsPlaceNote.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
            row.Add(_chipsPlaceNote);
        }

        static void ToggleSaveStrip()
        {
            try { if (_myStripOpen) CloseSaveStrip("the button"); else OpenSaveStrip("the FILTERS head"); }
            catch (Exception e) { Log.ErrOnce("NFHub my preset strip", e); }
        }

        static void OpenSaveStrip(string from)
        {
            if (_myStrip is null || _myName is null || !_panelOpen) return;
            EnsureMyPresets();
            _myConfirmId = -1;
            _myStripOpen = true;
            _myStrip.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.Flex);
            ShowLabel(_myMsg, null);
            MyFlash(null);
            var labels = PresetChips();
            string pre = PrefillName(labels);
            _myName.value = pre;
            _myAuto = pre;
            _myNameSeen = null;
            _myPreview.text = Th.G(PreviewText(labels));
            UpdateStripButtons();
            try { _myName.Focus(); } catch (Exception e) { Log.ErrOnce("NFHub my preset box focus", e); }
            MyLog($"save strip opened (from {from})");
        }

        /// Closed by Cancel, Esc, a save, FILTERS closing: the box lets go of the focus (FM's shortcuts work again) and a
        /// waiting Enter is dropped. why null: no log line.
        static void CloseSaveStrip(string why)
        {
            try
            {
                _myEnterFrame = -1;
                if (!_myStripOpen) return;
                _myStripOpen = false;
                if (HasFocus(_myName)) { try { _myName.Blur(); } catch (Exception e) { Log.ErrOnce("NFHub my preset box blur", e); } }
                if (!(_myStrip is null)) _myStrip.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
                if (why == "Esc") MyLog("save strip closed by Esc (FILTERS stays open)");
                else if (why != null) MyLog($"save strip closed ({why})");
            }
            catch (Exception e) { Log.ErrOnce("NFHub my preset strip close", e); }   // Cancel's click handler too
        }

        /// The chip texts a preset keeps: ActiveFilters without its first chips "Name: ..." and "Like <player>" (never kept,
        /// and a person's name must not reach the file through the made-up preset name: T15). One-club CLUB has no chips for
        /// what it doesn't apply.
        static List<string> PresetChips()
        {
            var f = F;
            int skip = (f.Name.Trim().Length > 0 ? 1 : 0) + (!_staffMode && f.SimIdx >= 0 ? 1 : 0);
            return ActiveFilters().Skip(skip).Select(x => x.label).ToList();
        }

        /// D5: always a name made from the filters (max 24) - Save keeps it (a new preset) or the user types over it. Typing
        /// an own preset's name makes it Replace; with an own preset lit, a new name offers Rename (D6).
        static string PrefillName(List<string> chips)
        {
            // review R2-4: never the lit preset's name (that turned Save / Enter into a one-key Replace)
            string kind = MyKind;
            return MyPresetsText.AutoName(chips, n => IsBuiltInPreset(n, kind), n => FindMy(kind, n) != null);
        }

        /// The sort a preset keeps: the shown one; a Similar players sort (its target isn't kept) the mode's own.
        static (SortKey key, bool desc) SortToKeep() =>
            _sort == SortKey.Similar ? (_staffMode || _clubMode ? SortKey.CA : SortKey.PA, true) : (_sort, _desc);

        static string SortWords(SortKey key, bool desc)
        {
            string what = key switch
            {
                SortKey.Name => "name", SortKey.Age => "age", SortKey.CA => "CA", SortKey.PA => "PA", SortKey.FmPa => "FM PA",
                SortKey.Growth => "growth", SortKey.Role => "job rating", SortKey.Contract => "contract end", SortKey.Pos => "position",
                SortKey.Club => "club", SortKey.Nation => "nation", SortKey.Value => "value", SortKey.PlayerRole => "role ability",
                SortKey.Playing => "playing time", SortKey.Training => "training stars", SortKey.Similar => "how alike",
                SortKey.CaChange => "CA change", _ => key.ToString(),
            };
            string dir = key is SortKey.Name or SortKey.Club or SortKey.Nation ? (desc ? "Z to A" : "A to Z")
                : key == SortKey.Pos ? (desc ? "strikers first" : "goalkeepers first")
                : key == SortKey.Age ? (desc ? "oldest first" : "youngest first")
                : key == SortKey.Contract ? (desc ? "latest first" : "soonest first")
                : desc ? "highest first" : "lowest first";
            return what + ", " + dir;
        }

        /// "Saves: Age up to 21, PA 160+ · sorted by PA, highest first. Not saved: MEN / WOMEN / ALL, the name box, Like Haaland
        /// (he belongs to this save)."
        static string PreviewText(List<string> chips)
        {
            var f = F;
            if (chips.Count == 0 && f.Pending.Count == 0) return "No filters to save yet - pick some first.";
            var (key, desc) = SortToKeep();
            string waits = f.Pending.Count == 0 ? "" : $"{(chips.Count > 0 ? ", " : "")}{f.Pending.Count} pick{(f.Pending.Count == 1 ? "" : "s")} waiting for the player list";
            var not = new List<string> { "MEN / WOMEN / ALL" };
            if (f.Name.Trim().Length > 0) not.Add("the name box");
            if (!_staffMode && f.SimIdx >= 0) not.Add($"Like {f.SimName ?? "#" + f.SimIdx} (the player belongs to this save)");
            return $"Saves: {string.Join(", ", chips)}{waits}  ·  sorted by {SortWords(key, desc)}. Not saved: {string.Join(", ", not)}.";
        }

        /// From FILTERS' tick while the strip is open (typing raises no event): Save or Replace, Rename shown or not, the Dim
        /// line on what they do - set only when the typed name or the lit preset changed (_myNameSeen null: again).
        static void UpdateStripButtons()
        {
            if (_myName is null || _mySaveBtn is null) return;
            string v = _myName.value ?? "";
            if (v == _myNameSeen) return;
            if (_myNameSeen != null) ShowLabel(_myMsg, null);   // typing after a refusal: it was about the old name
            _myNameSeen = v;
            string kind = MyKind, name = MyPresetsText.CleanName(v);
            var same = name.Length > 0 ? FindMy(kind, name) : null;
            var lit = LitMy(F, kind);
            string save = same != null ? "Replace" : "Save";
            if (_mySaveBtn.text != save) _mySaveBtn.text = save;
            bool rename = lit != null && same == null && name.Length > 0 && !IsBuiltInPreset(name, kind);
            _myRenameBtn.style.display = new StyleEnum<DisplayStyle>(rename ? DisplayStyle.Flex : DisplayStyle.None);
            ShowLabel(_myHint, Th.G(same != null ? $"Replace: \"{same.Name}\" gets the filters and sort shown now (its place in MY PRESETS stays)."
                : rename ? $"Rename: \"{lit.Name}\" (lit now) becomes \"{name}\", its filters and sort stay. Save makes a new preset."
                : null));
        }

        /// After every filter change and query (RebuildChips), while the strip is open: the preview, and the pre-filled name
        /// follows the filters until the user types his own.
        static void UpdateSaveStrip(List<string> chips)
        {
            if (!_myStripOpen || _myName is null) return;
            try
            {
                if ((_myName.value ?? "") == _myAuto)
                {
                    string pre = PrefillName(chips);
                    if (pre != _myAuto) { _myName.value = pre; _myAuto = pre; }
                }
                string p = Th.G(PreviewText(chips));
                if (_myPreview.text != p) _myPreview.text = p;
                _myNameSeen = null;   // the lit preset may have changed: Save / Replace / Rename on the next tick
            }
            catch (Exception e) { Log.ErrOnce("NFHub my preset strip update", e); }
        }

        static void ShowLabel(Label l, string text)
        {
            if (l is null) return;
            bool on = !string.IsNullOrEmpty(text);
            if (on && l.text != text) l.text = text;
            l.style.display = new StyleEnum<DisplayStyle>(on ? DisplayStyle.Flex : DisplayStyle.None);
        }

        static void MyFlash(string text) => ShowLabel(_myFlash, text == null ? null : Th.G(text));

        static void MyRefuse(string say, string log)
        {
            ShowLabel(_myMsg, Th.G(say));
            MyLog("refused - " + log);
        }

        // ------------------------------------------------------------ save / replace / rename

        /// Save (or Replace: the same name, same kind, any case - T19). The name box's text, the shown mode's filters (what
        /// the chips show) and its sort. Refused, in the strip: no name, a built-in's name, no filters, 20 already.
        static void MySave(string how)
        {
            try
            {
                _myConfirmId = -1;
                if (!_myStripOpen || _myName is null) return;
                EnsureMyPresets();
                string kind = MyKind, name = MyPresetsText.CleanName(_myName.value);
                var chips = PresetChips();
                if (name.Length == 0) { MyRefuse("Type a name first.", "no name"); return; }
                if (IsBuiltInPreset(name, kind)) { MyRefuse($"\"{name}\" is a built-in preset - pick another name.", $"\"{name}\" is a built-in preset"); return; }
                if (chips.Count == 0 && F.Pending.Count == 0) { MyRefuse("No filters to save yet - pick some first.", "no filters to save"); return; }
                var same = FindMy(kind, name);
                if (same == null && _myAll.Count(x => x.Kind == kind) >= MyPresetsText.PerKind)
                {
                    MyRefuse($"You have {MyPresetsText.PerKind} {(kind == "staff" ? "staff" : "player")} presets - delete one first (✕).", $"{MyPresetsText.PerKind} {(kind == "staff" ? "staff" : "player")} presets already");
                    return;
                }
                var rec = ToRec(F, ModeOf, true);
                var (key, desc) = SortToKeep();
                MyPreset p;
                string verb;
                if (same != null)
                {
                    p = same;
                    // review R2-3: a Replace never writes a reduced preset (design T10). Values this FM couldn't read go with the
                    // old filters block (Refill clears Dropped): said in the log. Its picks that aren't in this save stay in it.
                    if (same.Dropped.Count > 0)
                        MyLog($"'{same.Name}' replaced - what this FM couldn't use in it goes from the file: {string.Join(", ", same.Dropped.Take(6))}" +
                              (same.Dropped.Count > 6 ? $" and {same.Dropped.Count - 6} more" : ""));
                    int carried = MyCarryPlaces(same, rec);
                    if (carried > 0)
                        MyLog($"'{same.Name}' replaced - {carried} club / league / nation pick{(carried == 1 ? "" : "s")} not in this save kept in it (for the saves that have {(carried == 1 ? "it" : "them")})");
                    MyPresetsText.Refill(p, rec, key.ToString(), desc, SavedText.Vocab);
                    if (p.Name != name) MyPresetsText.Rename(p, name);   // the case typed now
                    verb = "replaced";
                }
                else
                {
                    p = new MyPreset { Id = _myNext++, Kind = kind, Name = name, Sort = key.ToString(), Desc = desc, Rec = rec };
                    p.Block = MyPresetsText.NewBlock(p, SavedText.Vocab);
                    _myDoc.Blocks.Add(p.Block);
                    _myAll.Add(p);
                    verb = "saved";
                }
                // review R4-2: WriteFilters left out the picks past a block's 256 lines (the file would be refused) - said here
                // (counted on a scratch block: NewBlock / Refill above write the same record the same way)
                int cut = SavedText.WriteFilters(SavedText.NewFiltersBlock(p.Kind), p.Rec ?? FilterRec.For(p.Kind), SavedText.Vocab);
                if (cut > 0) MyLog($"'{name}': {cut} pick{(cut == 1 ? "" : "s")} not saved - over the 256-line limit of a preset");
                _myVer++;
                WriteMyPresets();
                MyApplied(p);   // review R2-1: the shown filters are this preset's now (title, Rename)
                // lit now unless the shown filters hold what a preset doesn't keep; otherwise a mismatch is a signature drift
                EnsureMySigs();
                bool lit = MyLit(p, FilterSig(F));   // this preset (another one may hold the same filters)
                var f = F;
                bool expectLit = f.Name.Length == 0 && (_staffMode || f.SimIdx < 0) && f.Pending.Count == 0
                                 && !(OneClub && (f.Clubs.Count > 0 || f.Leagues.Count > 0 || f.FreeAgents || f.TooGood));
                MyLog($"{verb} '{name}'{(how == "Enter" ? " by Enter" : "")} ({kind}, {chips.Count} filter{(chips.Count == 1 ? "" : "s")}, sort {SortWords(key, desc)}" +
                      $"{(lit ? ", lit" : expectLit ? ", NOT lit - its signature and the filters shown differ, please report" : ", not lit: the shown filters hold more than it keeps")})");
                CloseSaveStrip(null);
                MyFlash((verb == "saved" ? $"Saved \"{name}\" - it is under MY PRESETS at the bottom of BASICS." : $"Replaced \"{name}\": the filters and sort shown now.") + MyWriteNote());
                PaintMyPresets();
            }
            catch (Exception e) { Log.ErrOnce("NFHub my preset save", e); }
        }

        /// review R2-3: Replace's record gets the old preset's club / league / nation refs that aren't in this save (D11 left
        /// them out of the list, so the user can't see or remove them here) as they were in the file - only tested against
        /// the list read now (as QuietFilters), never resolved here (no log, note or place book). A ref the record holds
        /// already (by kind, name and country) isn't added twice. One-club CLUB keeps no club or league picks (ToRec): nations
        /// only there. Without a list nothing is judged: F.Pending holds the refs that still wait (ToRec copies them). Returns
        /// how many were added.
        static int MyCarryPlaces(MyPreset old, FilterRec rec)
        {
            if (old?.Rec == null || rec == null || old.Rec.Places.Count == 0 || !ListReadNow()) return 0;
            bool oneClub = ModeOf == 2 && !NationJob;
            LiveTuples();
            int before = rec.Places.Count;
            foreach (var r in old.Rec.Places)
            {
                if (r == null || (oneClub && r.Kind != "nation")) continue;
                var live = r.Kind == "nation" ? _liveNations : r.Kind == "club" ? _liveClubs : r.Kind == "league" ? _liveLeagues : null;
                if (live != null && SavedText.ResolvePlace(r, live, MemReader.FoldText, out _, true) >= 0) continue;   // in this save: the shown filters decide
                if (rec.Places.Any(q => q != null && q.Kind == r.Kind && q.Label == r.Label && (q.Code ?? "") == (r.Code ?? ""))) continue;
                rec.Places.Add(r.Copy());
            }
            if (rec.Places.Count == before) return 0;
            SavedText.Normalize(rec);   // (Free agents only keeps no club or league)
            return Math.Max(0, rec.Places.Count - before);
        }

        /// D6: Rename = apply it (it is lit), type the new name, Rename. Its filters, sort, id and place stay.
        static void MyRename()
        {
            try
            {
                _myConfirmId = -1;
                if (!_myStripOpen || _myName is null) return;
                EnsureMyPresets();
                string kind = MyKind, name = MyPresetsText.CleanName(_myName.value);
                var lit = LitMy(F, kind);
                if (lit == null) { MyRefuse("Rename works on the preset that is lit: click it first, then type its new name here.", "rename with no preset lit"); return; }
                if (name.Length == 0) { MyRefuse("Type the new name first.", "rename without a name"); return; }
                if (IsBuiltInPreset(name, kind)) { MyRefuse($"\"{name}\" is a built-in preset - pick another name.", $"\"{name}\" is a built-in preset"); return; }
                var same = FindMy(kind, name);
                if (same != null)
                {
                    MyRefuse(same == lit ? "That is its name already." : $"You have a preset called \"{same.Name}\" already - pick another name.", "rename to a name in use");
                    return;
                }
                string old = lit.Name;
                MyPresetsText.Rename(lit, name);
                MyApplied(lit);   // review R2-1
                _myVer++;
                WriteMyPresets();
                MyLog($"renamed '{old}' -> '{name}'");
                CloseSaveStrip(null);
                MyFlash($"Renamed \"{old}\" to \"{name}\".{MyWriteNote()}");
                PaintMyPresets();
            }
            catch (Exception e) { Log.ErrOnce("NFHub my preset rename", e); }
        }

        // ------------------------------------------------------------ from HubFilters.cs

        /// FILTERS' tick (every frame while it is open): the × that asks "Delete?" goes back after 4 s; the strip's buttons
        /// follow the typed name.
        static void MyPresetsTick()
        {
            try
            {
                if (_myConfirmId >= 0 && Time.realtimeSinceStartup - _myConfirmAt > 4f) { _myConfirmId = -1; PaintMyPresets(); }
                if (_myStripOpen) UpdateStripButtons();
            }
            catch (Exception e) { Log.ErrOnce("NFHub my presets tick", e); }
        }

        /// A filter changed (FiltersChanged): an armed × goes back and the last save's word goes. The D11 note isn't cleared
        /// here by the change's name (Part C may set it and then call FiltersChanged): PaintPlaceNotes drops it once the
        /// filters it was about are edited.
        static void MyFiltersChanged()
        {
            try
            {
                _myConfirmId = -1;
                MyFlash(null);
            }
            catch (Exception e) { Log.ErrOnce("NFHub my presets filters changed", e); }
        }

        /// FILTERS closed (Done, Esc, a tab switch, NFHub's Close): the strip closes and lets go of the focus.
        static void MyPanelClosed()
        {
            try
            {
                CloseSaveStrip(null);
                _myConfirmId = -1;
                MyFlash(null);
            }
            catch (Exception e) { Log.ErrOnce("NFHub my presets panel closed", e); }
        }

        /// RebuildChips, first (every filter change and query ends there): picks that still wait for a list TabsSavedTick has
        /// already planned (an own preset applied before it was read) are found now, so the presets light on this pass, and
        /// the list is asked again with them - through Part C's resolver (_autoDirty: page and waiting place kept).
        static void MyResolveWaiting()
        {
            try
            {
                var f = F;
                // review R2-6 / R4-1 / R3-1(a): a list published mid-frame (index thread) waits for TabsSavedTick's plan first -
                // picks found before it would make carried tabs look changed (Merge / Adopt instead of Replace / one plain tab)
                if (f == null || f.Pending.Count == 0 || !ListReadNow() || MemReader.IndexVersion != _tabListVer || _tabs.Any(t => t.Carried)) return;   // 1.0.1 (S34): carried tabs wait for their save's plan
                ResolveAllPending();   // review R2-6: not ResolvePending(F) + _dirty (page 1 and the waiting place lost)
            }
            catch (Exception e) { Log.ErrOnce("NFHub my presets waiting picks", e); }
        }

        /// RebuildChips, last: the notes and the open strip follow.
        static void MyAfterChips()
        {
            try
            {
                PaintPlaceNotes();
                if (_myStripOpen) UpdateSaveStrip(PresetChips());   // review R2-5: no chips-row link to show or hide any more
            }
            catch (Exception e) { Log.ErrOnce("NFHub my presets after chips", e); }
        }

        static Filters _noteF;          // the Filters and note PaintPlaceNotes saw last, and that Filters' signature then
        static string _noteText, _noteSig;

        /// The shown filters' picks: "2 picks wait for the player list" (Dim) while refs wait (T12), else the D11 note in amber
        /// ("Leeds United isn't in this save - shown without its club filter"), on the chips row and under the FILTERS head.
        /// The note is about the filters as the apply (or the save switch) left them: once they are edited it goes (every
        /// edit ends in RebuildChips); a tab with its own note shows it again when shown.
        static void PaintPlaceNotes()
        {
            var f = F;
            if (f.PlaceNote != null && f.Pending.Count == 0)
            {
                if (!ReferenceEquals(f, _noteF) || f.PlaceNote != _noteText) { _noteF = f; _noteText = f.PlaceNote; _noteSig = FilterSig(f); }
                else if (FilterSig(f) != _noteSig) f.PlaceNote = null;
            }
            int n = f.Pending.Count;
            string text = n > 0 ? (n == 1 ? "1 pick waits for the player list" : $"{n} picks wait for the player list") : f.PlaceNote;
            var color = new StyleColor(n > 0 ? Dim : Th.Hex("#F0A04B"));
            foreach (var l in new[] { _chipsPlaceNote, _panelPlaceNote })
            {
                if (l is null) continue;
                l.style.color = color;
                ShowLabel(l, text == null ? null : Th.G(text));
            }
        }

        // ------------------------------------------------------------ the hooks (HubSaved.cs declares them; Part C calls them)

        /// UpdateTyping: the preset name box has the focus - FM's shortcuts pause while a name is typed ("H" opened FMPedia
        /// in 0.9.1).
        static partial void MyPresetBoxFocused(ref bool focused)
        {
            try { if (!focused && FilterPanelOpen && HasFocus(_myName)) focused = true; }
            catch (Exception e) { Log.ErrOnce("NFHub my preset box focus check", e); }
        }

        /// Hub.Tick, right after NumBoxTick. Esc while the strip is open closes the strip only (FILTERS stays; a second Esc
        /// closes it), decided by "strip open", not by focus: Unity's TextField can take Esc first and move the focus
        /// (0.10.21). A number box's edit owns its Esc (the ladder's first steps): one key, one thing. Enter seen while the
        /// box has the focus saves two frames later (the runner sees a key a frame before UI Toolkit's dispatch: the last
        /// letters typed are in the box by then). Never a save on "edit ended" (Unity ends the edit on Esc too, with the old
        /// text back) or on leaving the box.
        static partial void MyPresetKeys(bool enter, bool esc, ref bool escTaken)
        {
            try
            {
                int frame = Time.frameCount;
                if (_myEnterFrame >= 0 && frame - _myEnterFrame >= 2)
                {
                    _myEnterFrame = -1;
                    if (_myStripOpen && FilterPanelOpen) MySave("Enter");
                }
                if (enter && _myEnterFrame < 0 && _myStripOpen && FilterPanelOpen && HasFocus(_myName)) _myEnterFrame = frame;
                if (esc && !escTaken && _myStripOpen && FilterPanelOpen)
                {
                    int ago = frame - _numEndedFrame;
                    if (_numFocused == null && (ago < 0 || ago > 2))
                    {
                        CloseSaveStrip("Esc");
                        escTaken = true;
                    }
                }
            }
            catch (Exception e) { Log.ErrOnce("NFHub my preset keys", e); }
        }

        /// ListTitle (first): a tab showing an own preset's filters is named after it.
        static partial void MyPresetTitle(Filters f, bool staff, ref string title)
        {
            try
            {
                var p = LitMy(f, staff ? "staff" : "players");
                if (p != null) title = p.Name;
            }
            catch (Exception e) { Log.ErrOnce("NFHub my preset title", e); }
        }

        /// ResetSession (another save): the signatures are worked out again on its first list (its clubs have other ids).
        static partial void MyPresetsSessionReset()
        {
            try
            {
                _mySig.Clear();
                _mySigsIdx = int.MinValue;
                _myConfirmId = -1;
                MyApplied(null);   // review R2-1
            }
            catch (Exception e) { Log.ErrOnce("NFHub my presets new save", e); }
        }
    }
}
