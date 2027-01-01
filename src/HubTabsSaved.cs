using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using UnityEngine;

namespace FM27CAPA
{
    /// 0.10.28, tabs that come back (Part C of "keep presets + tabs"; the user's picks D1 = one set per save, D2, D9, D10):
    /// NFHub's tabs are kept in tabs.txt (SavedStore; SavedText's format), one set per save by History's career id
    /// (MemReader.Hist.CareerId; 0 = the saves NFHub can't tell apart, which share one set). A save's first player list
    /// brings its set back (SavedText.PlanTabs decides: the saved tabs in place of untouched / carried ones, merged after
    /// the user's own, one plain tab, or the shown tabs kept as the save's set); pages, marked rows and Similar targets
    /// come back by unique id + fingerprint (T13), clubs / leagues / nations by name (T10), never by a bare index.
    ///
    /// Writes: main thread only, through SavedStore (its Tick runs after Hub.Tick) - 2 s after a tab event, at once on
    /// Close, every 60 s while open when something changed, and synchronously at a save switch under the OLD career
    /// (ADDENDUM A). Never before the restore check ran for the career shown (CanWrite: a plain tab never overwrites a
    /// saved set), never while the career is unknown (memory only). The career and the people are cached when they are
    /// seen (ADDENDUM B): at a save switch the old list and its career id are already gone. No names on disk (T15): a page,
    /// a mark or a target is uid + fingerprint; titles are rebuilt from the person found.
    ///
    /// HubKeepTabs=false: tabs.txt is never read or written (the tabs as before 0.10.28); D10's place fix still runs.
    static partial class Hub
    {
        static TabSetFile _tabFile;          // tabs.txt in memory: every write serialises all of it (the source of truth)
        static uint? _tabCareer;             // the career the shown tabs belong to in this save (null: no list yet / a save switch)
        static uint? _restoreCheckedFor;     // the career PlanTabs ran for in this save (T7: CanWrite)
        static int _tabListVer = -1;         // the list (IndexVersion) and career id OnTabList last ran for
        static uint _tabListCareer;
        static int _tabWaitVer = -1;         // 1.0.1 (M6): the list whose career id isn't decided yet, and how long its plan waits for it
        static float _tabWaitUntil;
        static string _tabBaseSig;           // the shown tabs at FM start / right after a save switch (TabStartNow)
        static bool _tabBaseTaken, _tabCarried;   // _tabBaseSig is a save switch's carried tabs (else FM start's untouched ones)
        static bool _tabsLive;               // NFHub is open: the statics are the shown tab (closed: its snapshot is, Close saved it)
        static float _tabCheckAt;            // the 60 s open check
        static int _tabSaveLogs;
        static bool _tabCutLogged;           // review R4-2: "picks of a tab not saved" said once a launch
        static bool _tabUiStale;             // a set brought back while NFHub was closed: Open repaints the tree and FIND
        static string _tabFindPending;       // its FIND text, put in the box by Open (the box isn't touched while closed)
        static bool _tabPageWaits;           // T22: the shown tab's held page waits for the mode's list
        static bool _placeWaits;             // T22: the place PlaceOnOpen was given waits for the mode's list
        static string _placeWaitSig;         // the filters / sort when it started waiting: a user change since drops the place
        static PersonRef _detailRef, _markRef;   // ADDENDUM B: the open page's / marked row's person, captured when set
        /// ADDENDUM B: a Filters' Similar players target as a lasting reference, captured when the target is set (StartSimilar,
        /// ResolveRestored) - it follows the object, shared by the live statics and the shown tab's snapshot.
        static readonly ConditionalWeakTable<Filters, PersonRef> _likeRefs = new();

        static readonly string[] ModeWords = { "players", "staff", "club", "list" };   // SavedText.FilterKinds, in ModeOf's order
        static readonly string[] TabKeys = { "mode", "sort-players", "sort-staff", "sort-club", "sort-list", "gender", "find", "place", "mark", "mark-mode", "page", "page-pos", "list-title", "preset" };

        static bool KeepTabs
        {
            get { try { return Plugin.HubKeepTabs != null && Plugin.HubKeepTabs.Value; } catch { return false; } }
        }

        static string ModeWord(int m) => m >= 0 && m < ModeCount ? ModeWords[m] : "players";
        static int ModeFromWord(string s) => Array.IndexOf(ModeWords, (s ?? "").Trim().ToLowerInvariant());
        static string ModeTitle(int m) => m == 1 ? "Staff" : m == 2 ? "Club" : m == 3 ? "List" : "Players";
        static string TabsText(int n) => n == 1 ? "1 tab" : n.ToString(CultureInfo.InvariantCulture) + " tabs";

        /// "tabs saved (...)" lines: their own cap (they would use up TabLog's 200 in a long session).
        static void TabSaveLog(string s) { if (++_tabSaveLogs <= 60) Log.W("NFHub view tab: " + s); }

        /// tabs.txt as read at this launch (SavedStore.Load keeps the first read), parsed once. Only with HubKeepTabs.
        static TabSetFile TabFile()
        {
            if (_tabFile != null) return _tabFile;
            var notes = new List<string>();
            _tabFile = TabSetFile.Read(SavedStore.Load(SavedStore.Tabs)?.Doc, notes);
            foreach (var n in notes.Take(10)) TabLog("tabs.txt: " + n);
            if (notes.Count > 10) TabLog($"tabs.txt: {notes.Count - 10} more like these");
            return _tabFile;
        }

        // ------------------------------------------------------------ people and targets (T13; captured when set)

        static PersonRef LikeOf(Filters f) =>
            f != null && f.SimIdx >= 0 && f.SimUid > 0 && _likeRefs.TryGetValue(f, out var r) && r != null && r.Uid == f.SimUid ? r : null;

        static void SetLike(Filters f, PersonRef r)
        {
            if (f == null) return;
            if (r == null) _likeRefs.Remove(f);
            else _likeRefs.AddOrUpdate(f, r);
        }

        /// The saved person in the list read now: by unique id (MemReader.ByUid / StaffByUid refuse uid 0 and a uid two people
        /// share) and the same fingerprint (PersonIs). Returns his name (memory only, for logs and titles), idx -1 when not found.
        static string FindPerson(PersonRef r, out int idx, out int uid)
        {
            idx = -1;
            uid = 0;
            if (r == null || r.Uid <= 0) return null;
            if (r.Staff)
            {
                var s = MemReader.StaffByUid(r.Uid);
                if (!PersonIs(r, s)) return null;
                idx = s.Index;
                uid = s.Uid;
                r.IndexHint = s.Index;
                return string.IsNullOrEmpty(s.Name) ? "Staff member" : s.Name;
            }
            var p = MemReader.ByUid(r.Uid);
            if (!PersonIs(r, p)) return null;
            idx = p.Index;
            uid = p.Uid;
            r.IndexHint = p.Index;
            return string.IsNullOrEmpty(p.Name) ? "Player" : p.Name;
        }

        /// The live Filters and every tab's, each once (the shown tab shares the live objects).
        static List<Filters> AllFilters()
        {
            var l = new List<Filters>(ModeCount * (1 + _tabs.Count));
            void Add(Filters f) { if (f != null && !l.Any(x => ReferenceEquals(x, f))) l.Add(f); }
            Add(_playerF);
            Add(_staffF);
            Add(_clubF);
            Add(_listF);
            foreach (var t in _tabs) for (int m = 0; m < ModeCount; m++) Add(t.FiltersOf(m));
            return l;
        }

        /// T11, from every Requery with a list: the names of every club / league / nation any tab picked, so a save switch
        /// (the list gone by then) can still turn them into names (D10) and a write can still name them.
        static void NoteAllPlaces()
        {
            try
            {
                // 1.0.1 (S14): not for a list TabsSavedTick hasn't handled yet (it notes them itself then): it may be another
                // save's, whose clubs have the same ids under other names
                if (MemReader.All == null || MemReader.IndexVersion != _tabListVer) return;
                foreach (var f in AllFilters())
                {
                    NotePlaces(f);
                    // ADDENDUM B: a Similar target the table doesn't hold (a copy of the filters: a preset, Clear all's undo) -
                    // taken now, while the list is there to check it by (a save switch has none)
                    if (f.SimIdx >= 0 && f.SimUid > 0 && LikeOf(f) == null)
                    {
                        var p = MemReader.ByIndex(f.SimIdx);
                        if (p != null && p.Uid == f.SimUid) SetLike(f, PersonOf(p));
                    }
                }
            }
            catch (Exception e) { Log.ErrOnce("NFHub place book", e); }
        }

        /// T10 / D10 on a new list: picks waiting by name (a save switch, a file) found in it. The shown list is queried again
        /// (keeping its page) when its own filters changed.
        static void ResolveAllPending()
        {
            try
            {
                if (MemReader.All == null) return;
                bool shown = false;
                foreach (var f in AllFilters())
                {
                    if (f.Pending.Count == 0) continue;
                    ResolvePending(f, null);   // (each found or left out is in the log: SavedLog)
                    if (ReferenceEquals(f, F)) shown = true;
                }
                if (!shown) return;
                _autoDirty = true;
                if (_placeWaits) _placeWaitSig = PlaceSig();   // found picks aren't a user change: the waiting place stays
            }
            catch (Exception e) { Log.ErrOnce("NFHub places by name", e); }
        }

        // ------------------------------------------------------------ the shown tab, side-effect free

        /// One tab's whole state into another (no list, no static touched).
        static void CopyTab(ViewTab a, ViewTab b)
        {
            if (ReferenceEquals(a, b)) return;
            b.Mode = a.Mode;
            b.PlayerF = a.PlayerF; b.StaffF = a.StaffF; b.ClubF = a.ClubF; b.ListF = a.ListF;
            Array.Copy(a.Sorts, b.Sorts, ModeCount);
            b.Gender = a.Gender;
            b.Find = a.Find;
            b.Panel = a.Panel;
            b.PanelOpenSig = a.PanelOpenSig;
            b.PlaceMode = a.PlaceMode; b.PlacePage = a.PlacePage; b.PlaceIdx = a.PlaceIdx; b.PlaceSize = a.PlaceSize; b.PlaceScroll = a.PlaceScroll;
            b.PlaceFollow = a.PlaceFollow;
            b.MarkIdx = a.MarkIdx; b.MarkMode = a.MarkMode; b.MarkStaff = a.MarkStaff; b.MarkRef = a.MarkRef;
            b.DetailIdx = a.DetailIdx; b.DetailUid = a.DetailUid; b.DetailK = a.DetailK; b.RolePos = a.RolePos;
            b.DetailStaff = a.DetailStaff; b.DetailName = a.DetailName; b.DetailRef = a.DetailRef;
            b.Title = a.Title; b.ListTitle = a.ListTitle;
            b.SaveTitle = a.SaveTitle;   // review R5-3
            b.Used = a.Used;
            b.Preset = a.Preset;
            b.Unresolved = a.Unresolved;
            Array.Copy(a.Like, b.Like, ModeCount);
            Array.Copy(a.LikePos, b.LikePos, ModeCount);
            Array.Copy(a.FExtra, b.FExtra, ModeCount);
            b.Extra = a.Extra;
            b.ExtraBlocks = a.ExtraBlocks;
        }

        /// Part C: the shown tab as it is now, into `into` - PURE: no static is written, nothing is flushed, repainted or
        /// asked of FM (SaveShownTab does those first, then calls this on the shown tab itself). The save points use it on a
        /// scratch tab: the 60 s check, a write's producer, a save switch. While NFHub is closed the shown tab's snapshot is
        /// the state (Close saved it; a set brought back while closed is only there). titles false: the names aren't worked
        /// out (TabsSig). With no list (a save switch: the old list is gone) the list's name is the one PaintTabs kept, never
        /// worked out again ("club #394" would reach the file).
        static void CaptureShown(ViewTab into, bool titles = true)
        {
            var cur = _tabs.Count > 0 && _tabAt >= 0 && _tabAt < _tabs.Count ? _tabs[_tabAt] : null;
            if (!_tabsLive && cur != null) { CopyTab(cur, into); return; }
            // a staff page / mark brought back and still waiting for the staff list (ResolveRestored): kept as read, so a
            // write meanwhile doesn't lose it (read before `into` is written: it can be cur itself)
            var waitPage = cur != null && cur.Unresolved && cur.DetailIdx < 0 ? cur.DetailRef : null;
            int waitPos = cur?.RolePos ?? -1;
            var waitMark = cur != null && cur.Unresolved && cur.MarkIdx < 0 ? cur.MarkRef : null;
            int waitMarkMode = cur?.MarkMode ?? -1;
            bool waitFollow = cur?.PlaceFollow ?? false;
            int mode = ModeOf;
            Array.Copy(_modeSorts, into.Sorts, ModeCount);
            into.Sorts[mode] = (_sort, _desc);   // the shown mode's slot is only written when the mode is left
            into.Mode = mode;
            into.PlayerF = _playerF;   // the objects themselves (presets and Clear all replace them)
            into.StaffF = _staffF;
            into.ClubF = _clubF;
            into.ListF = _listF;
            // as the Gender getter, without filling its cache
            into.Gender = _gender == NewTabWaits ? NewTabWaits : _gender >= 0 ? _gender : ParseGender(Plugin.HubGender?.Value);
            into.Find = _tabFindPending ?? _filterSearch?.value ?? "";
            into.Panel = _panelOpen;
            into.PanelOpenSig = _panelOpen ? _panelSig : null;
            if (DetailOpen || !_tabPageHeld || cur == null)
            {
                var p = _detail;
                var s = _sdetail;
                into.DetailStaff = s != null;
                into.DetailIdx = p?.Index ?? s?.Index ?? -1;
                into.DetailUid = p?.Uid ?? s?.Uid ?? 0;
                into.DetailName = p?.Name ?? s?.Name;
                into.DetailK = into.DetailIdx >= 0 ? _detailK : -1;
                into.RolePos = p != null ? _rolePos : -1;
                into.DetailRef = into.DetailIdx >= 0 ? _detailRef : null;
            }
            else if (!ReferenceEquals(into, cur))
            {
                // its page was saved before and isn't shown yet (held): it stays
                into.DetailStaff = cur.DetailStaff;
                into.DetailIdx = cur.DetailIdx;
                into.DetailUid = cur.DetailUid;
                into.DetailName = cur.DetailName;
                into.DetailK = cur.DetailK;
                into.RolePos = cur.RolePos;
                into.DetailRef = cur.DetailRef;
            }
            if (_placeOnOpen)
            {
                // T22: a place not applied yet (it waits for the list) stays as it was given, not page 1 of an empty list
                into.PlaceMode = _closedMode;
                into.PlacePage = _closedPage;
                into.PlaceIdx = _closedIdx;
                into.PlaceScroll = _closedScroll;
            }
            else PlaceNow(out into.PlaceMode, out into.PlacePage, out into.PlaceIdx, out into.PlaceScroll);
            into.PlaceSize = PageSize;
            if (_dirty) { into.PlacePage = 0; into.PlaceIdx = -1; into.PlaceScroll = 0f; }   // a filter change not queried yet: page 1, as its query would
            into.PlaceFollow = into.PlaceIdx >= 0 && into.PlaceIdx == _markIdx;
            into.MarkIdx = _markIdx;
            into.MarkMode = _markMode;
            into.MarkStaff = _markStaff;
            into.MarkRef = _markIdx >= 0 ? _markRef : null;
            bool waits = false;
            if (waitPage != null && into.DetailIdx < 0 && !DetailOpen) { into.DetailRef = waitPage; into.DetailStaff = waitPage.Staff; into.RolePos = waitPos; waits = true; }
            if (waitMark != null && into.MarkIdx < 0) { into.MarkRef = waitMark; into.MarkMode = waitMarkMode; into.MarkStaff = waitMark.Staff; into.PlaceFollow = waitFollow; waits = true; }
            into.Unresolved = waits;
            if (titles)
            {
                // review R5-3: SaveTitle (tabs.txt's list-title) never holds the name box's text - kept from the same pass,
                // or as PaintTabs kept it (never worked out from ListTitle, which may quote the name box)
                if (MemReader.All != null) into.ListTitle = ListTitle(out into.SaveTitle);
                else
                {
                    into.SaveTitle = cur?.SaveTitle ?? ModeTitle(mode);
                    into.ListTitle = cur?.ListTitle ?? ModeTitle(mode);
                }
                string page = _detail != null ? _detail.Name ?? "Player"
                    : _sdetail != null ? _sdetail.Name ?? "Staff member"
                    : _tabPageHeld && into.DetailIdx >= 0 ? into.DetailName : null;
                into.Title = page ?? into.ListTitle;
            }
            if (cur != null && !ReferenceEquals(into, cur))
            {
                into.Used = cur.Used;
                into.Extra = cur.Extra;
                into.ExtraBlocks = cur.ExtraBlocks;
                Array.Copy(cur.FExtra, into.FExtra, ModeCount);
            }
        }

        /// The shown tabs in one line: their count, and per tab its mode, MEN / WOMEN / ALL, a page or mark, and each mode's
        /// filters (FilterSig). Not the sorts: a sort goes back by itself when a Similar target goes at a save switch, and a
        /// sort alone isn't worth keeping over a saved set. Not which tab is shown (review R1-1: a tab click is no change).
        /// TabStartNow compares it with FM start's / a switch's.
        static string TabsSig()
        {
            var shown = new ViewTab();
            CaptureShown(shown, false);
            int n = Math.Max(1, _tabs.Count);
            var sb = new StringBuilder(256 * n);
            sb.Append(n).Append(';');   // review R1-1: no "@shown tab" here any more
            for (int i = 0; i < n; i++) sb.Append(TabSig(_tabs.Count == 0 || i == _tabAt ? shown : _tabs[i])).Append(';');
            return sb.ToString();
        }

        /// review R1-1: one tab's part of TabsSig (the shown one from a CaptureShown scratch tab, never its snapshot). MEN /
        /// WOMEN / ALL as CaptureShown has it (-1, the config's, worked out), so a tab read with no gender= line doesn't
        /// "move" by being shown once.
        static string TabSig(ViewTab t)
        {
            int g = t.Gender >= 0 || t.Gender == NewTabWaits ? t.Gender : ParseGender(Plugin.HubGender?.Value);
            return t.Mode.ToString(CultureInfo.InvariantCulture) + "," + g.ToString(CultureInfo.InvariantCulture) + "," +
                   (t.DetailIdx >= 0 ? "P" : "-") + (t.MarkIdx >= 0 ? "M" : "-") +
                   "|" + FilterSig(t.PlayerF) + "|" + FilterSig(t.StaffF) + "|" + FilterSig(t.ClubF) + "|" + FilterSig(t.ListF);
        }

        /// The shown tabs since FM start / the last save switch: untouched, carried from the save before, or changed by the
        /// user (decisions rule 2 + ADDENDUM A). review R1-1: while any shown tab is still carried over a save switch (the
        /// new save's plan not run yet), per tab - yours = the tabs made after the switch or whose TabSig moved since
        /// (in tab order); none -> Carried (the new save's set replaces them, or one plain tab), some -> CarriedEdited (only
        /// those stay: PlanTabs' yours). Closing a tab isn't a change (it's gone). With no carried tab: as before.
        static TabStart TabStartNow(out List<int> yours)
        {
            yours = null;
            if (_tabs.Any(t => t.Carried))
            {
                var shown = new ViewTab();
                CaptureShown(shown, false);
                var mine = new List<int>();
                for (int i = 0; i < _tabs.Count; i++)
                {
                    var t = _tabs[i];
                    if (!t.Carried || TabSig(i == _tabAt ? shown : t) != t.CarriedSig) mine.Add(i);
                }
                if (mine.Count == 0) return TabStart.Carried;
                yours = mine;
                return TabStart.CarriedEdited;
            }
            if (_tabBaseSig != null && TabsSig() == _tabBaseSig) return _tabCarried ? TabStart.Carried : TabStart.Untouched;
            return TabStart.Changed;
        }

        /// review R1-1: the shown tabs are no longer carried (the new save's list was handled; the next switch marks them
        /// afresh).
        static void ClearCarried()
        {
            foreach (var t in _tabs) { t.Carried = false; t.CarriedSig = null; }
        }

        // ------------------------------------------------------------ a save's list: its set (decisions rules 2-5)

        /// Hub.Tick, every frame, BEFORE its "not open" return (own try): a new list or a new career id (a brand-new career
        /// gets it after its first history write, with no new list) - the plan for the tabs, then the list's people and
        /// places. Also from Open, before the first build, so an open in the same frame sees the set (T21).
        static void TabsSavedTick()
        {
            try
            {
                if (!_tabBaseTaken) { _tabBaseTaken = true; _tabBaseSig = TabsSig(); _tabCarried = false; }   // FM start: untouched
                if (MemReader.All == null) return;
                int ver = MemReader.IndexVersion;
                var hist = MemReader.Hist;
                bool undecided = hist != null && hist.Saved == 0;   // (read before the id: History sets the id first, then this)
                uint career = hist?.CareerId ?? 0;
                if (ver == _tabListVer && career == _tabListCareer) return;
                // 1.0.1 (M6): a new career has no id until its first reading is written (about 0.1 s after the list shows). 0 now
                // means "not known yet", not "can't be told apart": planned at once it got the shared set, another save's tabs,
                // and then kept them as its own. A write that is refused or fails says so (Saved -1) and the shared set comes as
                // before; 10 s at most, should no answer ever come
                if (career == 0 && undecided && ver != _tabListVer)
                {
                    float now = Time.realtimeSinceStartup;
                    if (ver != _tabWaitVer) { _tabWaitVer = ver; _tabWaitUntil = now + 10f; }
                    if (now < _tabWaitUntil) return;
                    TabLog("the save's id didn't come in 10 s - its tabs are chosen without it");
                }
                // 1.0.1 (S14): the tabs are save X's and this list is save Y's: another save was loaded and NFHub hasn't noticed
                // yet (a re-read in a new in-game month or by Read again can come first). A save switch, so the same reset: X's
                // set stays as last saved (TabsWritable), its picks become names, its people go, and the plan sees carried tabs
                uint before = _tabCareer ?? _tabListCareer;
                // (a full list with too few newgens for an id: another save too, the same one never drops below that; 1.0.1 (N1): so
                // is a list read while FM was still making a new game)
                bool setUp = hist?.Why == History.WhySetUp;
                bool other = career != 0 ? career != before : setUp || hist?.State == HistState.FewNewgens && !hist.Partial;
                if (before != 0 && other)
                {
                    TabLog($"this list is another save's ({(career != 0 ? SavedText.CareerLabel(career) : "no id")}, the tabs are of {SavedText.CareerLabel(before)}) - as a save switch");
                    _tabListCareer = 0;   // (once, whatever happens in there)
                    ResetSession();
                }
                bool newList = ver != _tabListVer;
                _tabListVer = ver;
                _tabListCareer = career;
                // 1.0.1 (S34): its history files were in use, so which save this is isn't known: nothing is brought in or written
                // (the shared set would become this save's own at the next list, which decides). 1.0.1 (N1): the same for a list
                // read while FM was still making the game: the real one follows
                if (KeepTabs && career == 0 && !_tabCareer.HasValue && (hist?.SaveWhy == History.WhyLocked || setUp))
                {
                    // the carried tabs' waiting picks are found all the same (the file can stay locked for every list), without
                    // making a tab the user didn't touch look edited
                    if (!_tabs.Any(t => t.Carried)) return;
                    TabStartNow(out var mine);   // tabs the user made or edited since the switch
                    ResolveAllPending();
                    var now = new ViewTab();
                    CaptureShown(now, false);
                    for (int i = 0; i < _tabs.Count; i++)
                        if (_tabs[i].Carried && (mine == null || !mine.Contains(i))) _tabs[i].CarriedSig = TabSig(i == _tabAt ? now : _tabs[i]);
                    return;
                }
                if (KeepTabs)
                {
                    // review R1-1: yours - the shown tabs the user made or edited after a save switch (CarriedEdited)
                    List<int> yours = null;
                    var start = _tabCareer.HasValue ? TabStart.Changed : TabStartNow(out yours);
                    var plan = SavedText.PlanTabs(career, _tabCareer, start, Math.Max(1, _tabs.Count), TabFile().Sets, SavedText.MaxTabsPerSet, yours);
                    ApplyPlan(plan);
                }
                ClearCarried();   // review R1-1: the plan ran for this list (or HubKeepTabs is off): no tab is carried any more
                if (!newList) return;
                ResolveRestored();
                ResolveAllPending();
                NoteAllPlaces();
            }
            catch (Exception e) { Log.ErrOnce("NFHub tab sets", e); }
        }

        /// The plan's UI side (SavedText.PlanTabs is pure). Closed: data only (statics + _tabs; Open paints them). Open: as a
        /// tab switch (LoadTab), in this frame.
        static void ApplyPlan(TabPlan plan)
        {
            switch (plan.Kind)
            {
                case TabPlanKind.Wait:
                case TabPlanKind.Stay:
                    return;
                case TabPlanKind.Flip:
                    _tabCareer = _restoreCheckedFor = plan.Career;
                    TabLog(plan.Log);
                    MarkTabsDirty("the save got its own id");
                    return;
                case TabPlanKind.Adopt:
                    if (plan.KeepTabs != null) { KeepOnly(plan, null, 0, "kept for this save"); return; }   // review R1-1: only the user's tabs
                    _tabCareer = _restoreCheckedFor = plan.Career;
                    TabLog(plan.Log);
                    return;
                case TabPlanKind.Plain:
                    SetTabs(new List<ViewTab> { new ViewTab { Mode = 0, Gender = NewTabGender() } }, 0, plan, "a plain tab for this save");
                    return;
                case TabPlanKind.Replace:
                {
                    var notes = new List<string>();
                    var tabs = TabsFromSet(plan.Set, plan.AddFrom, notes, out int shownAt);
                    foreach (var n in notes.Take(10)) TabLog(n);
                    if (tabs.Count == 0)
                    {
                        // nothing readable: the shown tabs stay, and no write for this career this session (its set stays on disk)
                        _tabCareer = plan.Career;
                        TabLog($"the saved tabs of {SavedText.CareerLabel(plan.Career)} couldn't be read - the shown tabs stay, nothing is saved for it this session");
                        return;
                    }
                    SetTabs(tabs, shownAt, plan, "brought back");
                    return;
                }
                case TabPlanKind.Merge:
                {
                    _ = ShownTab;   // tab 1 made from the statics if it never was
                    var notes = new List<string>();
                    var add = TabsFromSet(plan.Set, plan.AddFrom, notes, out int addShown);
                    foreach (var n in notes.Take(10)) TabLog(n);
                    if (plan.KeepTabs != null)
                    {
                        // review R1-1: only the user's tabs stay (the other carried ones close), the saved ones after them
                        KeepOnly(plan, add, addShown, "tabs merged");
                        MarkTabsDirty("tabs merged");
                        return;
                    }
                    foreach (var t in add.Take(Math.Max(0, MaxTabs - _tabs.Count))) _tabs.Add(t);
                    if (add.Count > 0) _tabUse = Math.Max(_tabUse, add.Max(t => t.Used));
                    _tabCareer = _restoreCheckedFor = plan.Career;
                    TabLog(plan.Log);
                    ResolveRestored();
                    _tabsPaintedCount = -1;
                    if (IsOpen) PaintTabs();
                    MarkTabsDirty("tabs merged");   // nothing saved is lost: the merged tabs are this save's set now
                    return;
                }
            }
        }

        /// Replace / Plain: these tabs in place of the shown ones (untouched or carried: nothing of the user's is lost).
        static void SetTabs(List<ViewTab> tabs, int shownAt, TabPlan plan, string why)
        {
            _tabCareer = _restoreCheckedFor = plan.Career;
            TabLog(plan.Log);
            _tabs.Clear();
            _tabs.AddRange(tabs);
            _tabAt = Math.Max(0, Math.Min(tabs.Count - 1, shownAt));
            _tabUse = Math.Max(_tabUse, tabs.Max(t => t.Used));
            _tabsPaintedCount = -1;
            ResolveRestored();   // people and Similar targets found in the list read now, before the shown tab is loaded
            var shown = _tabs[_tabAt];
            if (IsOpen) LoadTab(shown, why);
            else
            {
                // rule 3: closed - no UI is touched; Open paints them (TabsAfterBuild) and shows the page (ShowShownTabPage)
                LoadTabState(shown);
                _tabFindPending = shown.Find ?? "";
                _tabUiStale = true;
            }
        }

        /// review R1-1: a CarriedEdited plan (Merge / Adopt with KeepTabs) - only the shown tabs plan.KeepTabs names stay, in
        /// that order (the other carried ones close), add (Merge: the saved tabs) after them, 8 max. The shown tab: the one
        /// shown before if it stays (only its place in the row moves: the statics / its snapshot are its state), else the
        /// first kept one, else the saved set's shown one - that one is loaded as SetTabs does (open: as a tab switch;
        /// closed: data only, Open paints it). The dropped shown tab isn't saved first (SaveShownTab): it is gone.
        static void KeepOnly(TabPlan plan, List<ViewTab> add, int addShown, string why)
        {
            var prev = ShownTab;   // (tab 1 made from the statics if it never was)
            var tabs = new List<ViewTab>(MaxTabs);
            foreach (int i in plan.KeepTabs)
                if (i >= 0 && i < _tabs.Count && tabs.Count < MaxTabs && !tabs.Contains(_tabs[i])) tabs.Add(_tabs[i]);
            int kept = tabs.Count;
            if (add != null) foreach (var t in add) if (tabs.Count < MaxTabs) tabs.Add(t);
            if (tabs.Count == 0) tabs.Add(prev);   // (PlanTabs keeps 1 or more) never no tab at all
            int at = tabs.IndexOf(prev);
            bool load = at < 0;
            if (load) at = kept > 0 ? 0 : Math.Max(0, Math.Min(tabs.Count - 1, addShown));
            _tabCareer = _restoreCheckedFor = plan.Career;
            TabLog(plan.Log);
            _tabs.Clear();
            _tabs.AddRange(tabs);
            _tabAt = at;
            if (add != null && add.Count > 0) _tabUse = Math.Max(_tabUse, add.Max(t => t.Used));
            _tabsPaintedCount = -1;
            ResolveRestored();   // the saved tabs' people in the list read now, before a shown one is loaded (as SetTabs)
            if (!load)
            {
                if (IsOpen) PaintTabs();
                return;
            }
            var shown = _tabs[_tabAt];
            if (IsOpen) LoadTab(shown, why);
            else
            {
                LoadTabState(shown);
                _tabFindPending = shown.Find ?? "";
                _tabUiStale = true;
            }
        }

        /// From Open, right after its first repaint: a set brought back while NFHub was closed - FIND and the tree.
        static void TabsAfterBuild()
        {
            if (!_tabUiStale) return;
            _tabUiStale = false;
            try
            {
                string find = _tabFindPending ?? "";
                _tabFindPending = null;
                if (!(_filterSearch is null)) _filterSearch.value = find;
                _filterSearchSeen = find;
                RefreshTree();
                ApplyFilterSearch();
            }
            catch (Exception e) { Log.ErrOnce("NFHub tabs after open", e); }
        }

        // ------------------------------------------------------------ tab <-> record (T13-T15, T23)

        /// The saved set's tabs `pick` (in their order), as ViewTabs: filters with their places by name (FromRec: the list is
        /// there), people and targets still to be found (ResolveRestored). shownAt: the saved shown tab among them.
        static List<ViewTab> TabsFromSet(TabSet set, List<int> pick, List<string> notes, out int shownAt)
        {
            var res = new List<ViewTab>();
            shownAt = 0;
            if (set == null || pick == null) return res;
            foreach (int i in pick)
            {
                if (i < 0 || i >= set.Tabs.Count || res.Count >= MaxTabs) continue;
                ViewTab t;
                try { t = TabFromBlock(set.Tabs[i], notes); }
                catch (Exception e)
                {
                    Log.ErrOnce("NFHub tab read", e);
                    notes.Add($"saved tab {i + 1} couldn't be read - left out");
                    continue;
                }
                t.Used = i < set.Used.Count ? Math.Max(0, set.Used[i]) : 0;
                if (i == set.Shown) shownAt = res.Count;
                res.Add(t);
            }
            return res;
        }

        /// One [tab] block as a tab. Every value checked (an unknown mode: PLAYERS; a sort this NFHub hasn't: the default);
        /// lines and blocks it doesn't know kept for the next write (T5). Never throws on a damaged block's values.
        static ViewTab TabFromBlock(SavedBlock b, List<string> notes)
        {
            var words = SavedText.Vocab ?? SavedWords();
            var t = new ViewTab();
            int m = ModeFromWord(b.Get("mode"));
            t.Mode = m < 0 ? 0 : m;
            for (int k = 0; k < ModeCount; k++)
            {
                string v = b.Get("sort-" + ModeWords[k]);
                if (v != null && SavedText.ParseSort(v, words, out var key, out bool desc) && EnumByName(key, out SortKey sk)) t.Sorts[k] = (sk, desc);
            }
            switch ((b.Get("gender") ?? "").Trim().ToLowerInvariant())
            {
                case "men": t.Gender = 1; break;
                case "women": t.Gender = 2; break;
                case "all": t.Gender = 0; break;
            }
            t.Find = SavedText.Clean(b.Get("find"), SavedText.FindMax);
            // the place: mode|page|rows per page|scroll in rows|follows the marked row (T23: RowH differs between the looks)
            var pl = (b.GetRaw("place") ?? "").Split('|');
            if (pl.Length >= 4)
            {
                int pm = ModeFromWord(pl[0]);
                if (pm >= 0 && SavedText.ParseInt(pl[1].Trim(), out int pg) && SavedText.ParseInt(pl[2].Trim(), out int sz)
                    && double.TryParse(pl[3].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double rows) && !double.IsNaN(rows) && !double.IsInfinity(rows))
                {
                    t.PlaceMode = pm;
                    t.PlacePage = Math.Max(0, Math.Min(100000, pg));
                    t.PlaceSize = Array.IndexOf(PageSizes, sz) >= 0 ? sz : 0;
                    t.PlaceScroll = (float)Math.Max(0.0, Math.Min(10000.0, rows)) * RowH;
                    t.PlaceFollow = pl.Length > 4 && pl[4].Trim() == "1";
                }
            }
            var mark = SavedText.ParsePerson(b.GetRaw("mark"));
            int mm = ModeFromWord(b.Get("mark-mode"));
            if (mark != null && mark.Uid > 0 && mm >= 0 && (mm == 1) == mark.Staff) { t.MarkRef = mark; t.MarkMode = mm; t.MarkStaff = mark.Staff; }
            var page = SavedText.ParsePerson(b.GetRaw("page"));
            if (page != null && page.Uid > 0)
            {
                t.DetailRef = page;
                t.DetailStaff = page.Staff;
                int rp = page.Staff ? -1 : words.PosIndex(b.Get("page-pos"));
                t.RolePos = rp >= 0 && rp < 15 && PosMask[rp] != 0 ? rp : -1;
            }
            string lt = SavedText.Clean(b.Get("list-title"), 120);
            // review R5-3: written without the name box's text - shown as read until the tab is shown (PaintTabs then works
            // it out from its filters, the name box's text included)
            t.ListTitle = t.Title = t.SaveTitle = lt.Length > 0 ? lt : ModeTitle(t.Mode);
            string pr = SavedText.Clean(b.Get("preset"), 40);
            t.Preset = pr.Length > 0 ? pr : null;
            var extra = b.Unknown(TabKeys);
            t.Extra = extra.Count > 0 ? extra : null;
            foreach (var c in b.Children)
            {
                string kind = SavedText.FiltersKindOf(c);
                int fm = kind == null ? -1 : Array.IndexOf(ModeWords, kind);
                if (fm < 0) { (t.ExtraBlocks ??= new List<SavedBlock>()).Add(c); continue; }
                var dropped = new List<string>();
                var rec = SavedText.ReadFilters(c, kind, dropped, words);
                var f = FromRec(rec, fm, out var dropped2);   // places by name in the list read now (it is there: a plan needs one)
                dropped.AddRange(dropped2);
                t.FExtra[fm] = rec.Extra.Count > 0 ? new List<SavedEntry>(rec.Extra) : null;
                if (rec.Like != null && fm != 1) { t.Like[fm] = rec.Like; t.LikePos[fm] = rec.LikePos; }
                if (fm == 0) t.PlayerF = f; else if (fm == 1) t.StaffF = f; else if (fm == 2) t.ClubF = f; else t.ListF = f;
                foreach (var d in dropped) notes?.Add($"saved tab '{t.ListTitle}': {d} - left out");
            }
            t.Unresolved = true;
            return t;
        }

        /// One tab as a [tab] block. No name (T15): a page / mark / target is uid + fingerprint (captured when set), the list's
        /// name is its filters' (it may name a Similar target, as the chip does: T15 allows it); the page title never.
        static SavedBlock TabToBlock(ViewTab t)
        {
            var words = SavedText.Vocab ?? SavedWords();
            var b = new SavedBlock("tab");
            b.AddRaw("mode", ModeWord(t.Mode));
            for (int k = 0; k < ModeCount; k++) b.AddRaw("sort-" + ModeWords[k], SavedText.FormatSort(t.Sorts[k].key.ToString(), t.Sorts[k].desc));
            if (t.Gender >= 0 && t.Gender <= 2) b.AddRaw("gender", t.Gender == 2 ? "women" : t.Gender == 0 ? "all" : "men");
            string find = SavedText.Clean(t.Find, SavedText.FindMax);
            if (find.Length > 0) b.Add("find", find);
            // a page / mark still waiting for its list (Unresolved) is written as it was read: not lost by a write meanwhile
            bool mark = (t.MarkIdx >= 0 || t.Unresolved) && t.MarkMode >= 0 && t.MarkMode < ModeCount && t.MarkRef != null && t.MarkRef.Uid > 0;
            if (t.PlaceMode >= 0 && t.PlaceMode < ModeCount)
            {
                float rows = RowH > 0f ? t.PlaceScroll / RowH : 0f;
                if (float.IsNaN(rows) || float.IsInfinity(rows) || rows < 0f) rows = 0f;
                bool follow = mark && (t.MarkIdx >= 0 ? t.PlaceIdx >= 0 && t.PlaceIdx == t.MarkIdx : t.PlaceFollow);
                b.AddRaw("place", ModeWord(t.PlaceMode) + "|" + Math.Max(0, t.PlacePage).ToString(CultureInfo.InvariantCulture) + "|" +
                                  Math.Max(0, t.PlaceSize).ToString(CultureInfo.InvariantCulture) + "|" + rows.ToString("0.##", CultureInfo.InvariantCulture) + "|" + (follow ? "1" : "0"));
            }
            if (mark)
            {
                b.AddRaw("mark", SavedText.FormatPerson(t.MarkRef));
                b.AddRaw("mark-mode", ModeWord(t.MarkMode));
            }
            if ((t.DetailIdx >= 0 || t.Unresolved) && t.DetailRef != null && t.DetailRef.Uid > 0)
            {
                b.AddRaw("page", SavedText.FormatPerson(t.DetailRef));
                if (!t.DetailRef.Staff && t.RolePos >= 0 && t.RolePos < MemReader.PosNames.Length) b.Add("page-pos", MemReader.PosNames[t.RolePos]);
            }
            b.Add("list-title", SavedText.Clean(t.SaveTitle ?? ModeTitle(t.Mode), 120));   // review R5-3: never the name box's text (name= keeps it)
            var preset = PresetOf(t);
            if (preset != null) b.Add("preset", preset);
            if (t.Extra != null) foreach (var e in t.Extra) b.Keys.Add(e);
            for (int m = 0; m < ModeCount; m++)
            {
                var f = t.FiltersOf(m);
                var rec = ToRec(f, m, false, LikeOf(f));
                if (rec.Like == null && m != 1 && t.Unresolved && t.Like[m] != null) { rec.Like = t.Like[m].Copy(); rec.LikePos = t.LikePos[m]; }   // (not looked up yet)
                if (t.FExtra[m] != null) rec.Extra.AddRange(t.FExtra[m]);
                var fb = SavedText.NewFiltersBlock(rec.Kind);
                int cut = SavedText.WriteFilters(fb, rec, words);
                // review R4-2: picks past a block's 256 lines are left out of the file (it would be refused) - said once a launch
                // (this runs on every tab write)
                if (cut > 0 && !_tabCutLogged) { _tabCutLogged = true; TabLog($"{cut} pick{(cut == 1 ? "" : "s")} of a tab not saved - over the 256-line limit of a filter (said once)"); }
                if (fb.Keys.Count > 0) b.AddChild(fb);   // the kind's defaults: no block (read back as the defaults)
            }
            if (t.ExtraBlocks != null) foreach (var x in t.ExtraBlocks) b.AddChild(x);
            return b;
        }

        /// The built-in preset a tab's list still is (T18: preset=, so it lights again when brought back); null for none.
        static string PresetOf(ViewTab t)
        {
            var f = t.FiltersOf(t.Mode);
            if (f == null) return null;
            string sig = null;
            foreach (var (label, _) in t.Mode == 1 ? StaffPresets : PlayerPresets)
                if (label != "Reset" && _presetSig.TryGetValue(label, out var s) && s == (sig ??= FilterSig(f))) return label;
            return null;
        }

        /// T22 / ADDENDUM B: the people of tabs brought back, in the list read now - each page, marked row and Similar target by
        /// unique id + fingerprint (FindPerson); not found = left out (the tab shows its list, the target goes as
        /// ForgetSimilar has it). Then the built-in preset a tab still is lights again (T18). Runs when a set is brought back
        /// (the list is there then), and again on every new list for a tab still waiting.
        static void ResolveRestored()
        {
            try { ResolveRestoredNow(); }
            catch (Exception e) { Log.ErrOnce("NFHub restored people", e); }
        }

        static void ResolveRestoredNow()
        {
            if (MemReader.All == null) return;
            int pages = 0, marks = 0, likes = 0, pagesLost = 0, marksLost = 0, likesLost = 0;
            var lostAt = new List<int>();
            for (int i = 0; i < _tabs.Count; i++)
            {
                var t = _tabs[i];
                if (!t.Unresolved) continue;
                // per part: only a staff page / mark waits for the staff list (the players' parts are looked up now)
                bool staffList = MemReader.Staff != null;
                bool pageWaits = t.DetailRef != null && t.DetailIdx < 0 && t.DetailRef.Staff && !staffList;
                bool markWaits = t.MarkRef != null && t.MarkIdx < 0 && t.MarkRef.Staff && !staffList;
                t.Unresolved = pageWaits || markWaits;
                bool pageNow = false, markNow = false;
                if (t.DetailRef != null && t.DetailIdx < 0 && !pageWaits)
                {
                    string name = FindPerson(t.DetailRef, out int idx, out int uid);
                    if (idx >= 0)
                    {
                        t.DetailIdx = idx;
                        t.DetailUid = uid;
                        t.DetailName = name;
                        t.DetailK = -1;
                        t.Title = name;
                        pages++;
                        pageNow = true;
                        TabLog($"tab {i + 1}: its {(t.DetailStaff ? "staff" : "player")} page found again (by unique id)");   // (no name: T15, it may be the manager's own)
                    }
                    else
                    {
                        t.DetailIdx = -1;
                        t.DetailRef = null;
                        t.RolePos = -1;
                        t.Title = t.ListTitle;
                        pagesLost++;
                        lostAt.Add(i + 1);
                    }
                }
                if (t.MarkRef != null && t.MarkIdx < 0 && !markWaits)
                {
                    FindPerson(t.MarkRef, out int idx, out _);
                    if (idx >= 0) { t.MarkIdx = idx; marks++; markNow = true; }
                    else { t.MarkIdx = -1; t.MarkMode = -1; t.MarkRef = null; marksLost++; }
                }
                if (!markWaits) t.PlaceIdx = t.PlaceFollow && t.MarkIdx >= 0 ? t.MarkIdx : -1;
                bool shownTab = i == _tabAt && _tabs.Count > 0;
                if (shownTab)
                {
                    // the shown tab found late (its list came after it was loaded: SetTabs loads it right after this, which
                    // overwrites these): the statics are its state - its mark and waiting place unless the user marked a row
                    // meanwhile, its page held for TabPageWaitTick (closed: Open shows it from the snapshot)
                    if (markNow && _markIdx < 0)
                    {
                        _markIdx = t.MarkIdx; _markMode = t.MarkMode; _markStaff = t.MarkStaff; _markRef = t.MarkRef;
                        if (_placeOnOpen && _closedMode == t.PlaceMode) _closedIdx = t.PlaceIdx;
                    }
                    if (pageNow && IsOpen && !DetailOpen && !_tabPageHeld) { _tabPageHeld = true; _tabPageWaits = true; }
                }
                for (int m = 0; m < ModeCount; m++)   // PLAYERS, CLUB and LIST filters (staff filters have none: TabFromBlock)
                {
                    var r = t.Like[m];
                    if (r == null) continue;
                    t.Like[m] = null;
                    var f = t.FiltersOf(m);
                    var p = r.Staff ? null : MemReader.ByUid(r.Uid);
                    if (f != null && p?.Rec != null && PersonIs(r, p))
                    {
                        int pos = t.LikePos[m];
                        f.SimIdx = p.Index;
                        f.SimUid = p.Uid;
                        f.SimPos = pos >= 0 && pos < 15 && PosMask[pos] != 0 ? pos : BestPosition(p.Rec);
                        f.SimName = SimShortName(p);
                        r.IndexHint = p.Index;
                        SetLike(f, r);
                        likes++;
                        if (shownTab && ReferenceEquals(f, F)) _autoDirty = true;   // the shown list is queried again with its target
                    }
                    else likesLost++;   // FromRec left it unset; its Similar sort goes back when the tab is shown (LoadTab)
                }
                if (t.Preset != null)
                {
                    var f = t.FiltersOf(t.Mode);
                    string label = t.Preset;
                    if (label != "Reset" && f != null && (t.Mode == 1 ? StaffPresets : PlayerPresets).Any(x => x.label == label)) _presetSig[label] = FilterSig(f);
                    t.Preset = null;
                }
            }
            int found = pages + marks + likes, lost = pagesLost + marksLost + likesLost;
            if (found + lost == 0) return;
            var parts = new List<string>();
            if (pages > 0) parts.Add(pages == 1 ? "1 page" : $"{pages} pages");
            if (marks > 0) parts.Add(marks == 1 ? "1 marked row" : $"{marks} marked rows");
            if (likes > 0) parts.Add(likes == 1 ? "1 Similar target" : $"{likes} Similar targets");
            var gone = new List<string>();
            if (pagesLost > 0) gone.Add((pagesLost == 1 ? "1 page" : $"{pagesLost} pages") + $" (tab {string.Join(", ", lostAt)} shows its list)");
            if (marksLost > 0) gone.Add(marksLost == 1 ? "1 marked row" : $"{marksLost} marked rows");
            if (likesLost > 0) gone.Add(likesLost == 1 ? "1 Similar target" : $"{likesLost} Similar targets");
            TabLog("restored people: " + (parts.Count > 0 ? string.Join(", ", parts) + " found" : "none found") +
                   (gone.Count > 0 ? "; not in this save: " + string.Join(", ", gone) : ""));
        }

        // ------------------------------------------------------------ writes (T6, T7, ADDENDUM A / B)

        /// The shown career's tabs may be written now: HubKeepTabs, a known career, and its restore check done (CanWrite).
        static bool TabsWritable(out uint career)
        {
            career = 0;
            if (!KeepTabs || !_tabCareer.HasValue) return false;
            // 1.0.1 (S14): a list that isn't handled yet and isn't known to be this career's: its names must not reach the set
            if (_tabCareer.Value != 0 && MemReader.All != null && MemReader.IndexVersion != _tabListVer && (MemReader.Hist?.CareerId ?? 0) != _tabCareer.Value) return false;
            if (!SavedText.CanWrite(_tabCareer, _restoreCheckedFor, false, TabFile().Sets)) return false;
            career = _tabCareer.Value;
            return true;
        }

        /// The shown tabs as the career's set (pure: CaptureShown for the shown one, the snapshots for the others). Lines and
        /// blocks of the set this NFHub doesn't know are kept (T5).
        static TabSet CaptureSet(uint career)
        {
            var set = new TabSet { Career = career };
            var old = _tabFile?.Get(career);
            if (old != null)
            {
                set.Extra.AddRange(old.Extra);
                set.ExtraBlocks.AddRange(old.ExtraBlocks);
            }
            var shown = new ViewTab();
            CaptureShown(shown);
            int n = Math.Min(Math.Max(1, _tabs.Count), SavedText.MaxTabsPerSet);
            int top = _tabUse;
            foreach (var t in _tabs) top = Math.Max(top, t.Used);
            for (int i = 0; i < n; i++)
            {
                bool isShown = _tabs.Count == 0 || i == _tabAt;
                var t = isShown ? shown : _tabs[i];
                set.Tabs.Add(TabToBlock(t));
                set.Used.Add(isShown ? top + 1 : Math.Max(0, t.Used));   // the shown one is the latest (FM's NFHUB button prefers it)
            }
            set.Shown = _tabs.Count == 0 ? 0 : Math.Max(0, Math.Min(n - 1, _tabAt));
            return set;
        }

        static void PutSet(TabSet set)
        {
            var log = new List<string>();
            TabFile().Put(set, DateTime.UtcNow, log);
            foreach (var l in log) TabLog(l);   // "tab sets: 41 saves, the oldest (last used ...) dropped"
        }

        static string SetText(TabSet s)
        {
            var d = new SavedDoc(SavedText.TabsHeader);
            d.Blocks.Add(s.ToBlock());
            return SavedText.Write(d);
        }

        /// A save point (T6): the shown career's set into tabs.txt in memory now, the file written `delay` s from now (2 s
        /// after a tab event; 0 on Close). The career is captured here, in the producer's closure (ADDENDUM B): a pending write
        /// for another career is written first by SavedStore; the producer refreshes the set only while that career is still
        /// shown. Nothing before the restore check (CanWrite) or while the career is unknown (memory only, rule 5).
        static void MarkTabsDirty(string why, float delay = 2f)
        {
            try
            {
                if (!TabsWritable(out uint career)) return;
                PutSet(CaptureSet(career));
                SavedStore.MarkDirty(SavedStore.Tabs, () => ProduceTabs(career, why), delay, Time.realtimeSinceStartup, SavedText.CareerText(career));
            }
            catch (Exception e) { Log.ErrOnce("NFHub tabs save", e); }
        }

        /// SavedStore's producer (main thread, SavedStore.Tick or a flush): the whole file from memory, this career's set
        /// first refreshed when it is still the one shown (a change in the 2 s is in).
        static string ProduceTabs(uint career, string why)
        {
            if (_tabCareer == career && TabsWritable(out _)) PutSet(CaptureSet(career));
            var file = TabFile();
            int n = file.Get(career)?.Tabs.Count ?? 0;
            TabSaveLog($"tabs saved ({why}), {TabsText(n)} of {SavedText.CareerLabel(career)}");
            return SavedText.WriteTabSets(file);
        }

        /// T6: every 60 s while NFHub is open (the 0.3 s watch block): the shown tabs from a side-effect-free capture, written
        /// when they differ from the set kept (no quit hook: FM closed with NFHub open loses at most a minute).
        static void TabsCheck(string why = "60 s check")   // 0.10.28: also "FM menu opened" (Hub.FmPopupTrack)
        {
            try
            {
                if (!TabsWritable(out uint career)) return;
                var set = CaptureSet(career);
                var old = _tabFile?.Get(career);
                if (old != null)
                {
                    set.Last = old.Last;
                    if (SetText(set) == SetText(old)) return;
                }
                PutSet(set);
                SavedStore.MarkDirty(SavedStore.Tabs, () => ProduceTabs(career, why), 0f, Time.realtimeSinceStartup, SavedText.CareerText(career));
            }
            catch (Exception e) { Log.ErrOnce("NFHub tabs check (" + why + ")", e); }
        }

        /// ADDENDUM A, first thing in ResetSession (another save loaded; the old list and its career id are gone): the old
        /// save's tabs written NOW under the career they were cached for - from the snapshots, the captured people and the
        /// PlaceBook, never a list lookup - before anything below forgets their pages. Then the tabs are no one's until the
        /// new save's first list (no write in between: rule 5).
        static void TabsBeforeSwitch()
        {
            try
            {
                if (TabsWritable(out uint career))
                {
                    var set = CaptureSet(career);
                    PutSet(set);
                    var file = TabFile();
                    bool ok = SavedStore.FlushNow(SavedStore.Tabs, () => SavedText.WriteTabSets(file));
                    TabLog($"saved the tabs of {SavedText.CareerLabel(career)} before the save switch ({TabsText(set.Tabs.Count)})" + (ok ? "" : " - not written (see capa.log)"));
                }
                else if (SavedStore.Pending(SavedStore.Tabs)) SavedStore.FlushNow(SavedStore.Tabs);   // one captured earlier goes now, never as the new save's
            }
            catch (Exception e) { Log.ErrOnce("NFHub tabs before a save switch", e); }
            _tabCareer = null;
            _restoreCheckedFor = null;
        }

        /// Last in ResetSession, after the people were forgotten: D10 (every club / league / nation id of the old save becomes
        /// a name from the PlaceBook, found again in the new save's list), the tabs marked carried (ADDENDUM A: a saved set of
        /// the new save takes their place, else one plain tab), and Part B's own presets.
        static void TabsAfterSwitch()
        {
            try
            {
                var lost = new List<string>();
                int moved = 0;
                foreach (var f in AllFilters()) moved += PlacesToPending(f, lost);
                ForgetPlaceBook();
                if (moved > 0 || lost.Count > 0)
                    TabLog($"save switch: {moved} club / league / nation pick{(moved == 1 ? "" : "s")} wait for the new save's list (found there again by name)" +
                           (lost.Count > 0 ? $"; {lost.Count} left out: {string.Join(", ", lost.Take(3))}{(lost.Count > 3 ? " ..." : "")}" : ""));
                _tabListVer = -1;
                _tabListCareer = 0;
                _tabPageWaits = false;
                _placeWaits = false;
                _detailRef = null;
                _markRef = null;
                // review R1-1: every shown tab carried, each with its own TabSig now (TabStartNow: only a tab made after the
                // switch or edited since is the user's - a tab click or a closed tab isn't). Tab 1 made first if NFHub never
                // showed one in this FM run: one made later by Open would count as the user's
                _ = ShownTab;
                var shownNow = new ViewTab();
                CaptureShown(shownNow, false);
                for (int i = 0; i < _tabs.Count; i++)
                {
                    // review: a hidden tab with no gender= line (-1, the config's) gets the config's gender now, so a later
                    // MEN / WOMEN / ALL click on another tab (SetGender writes the config) can't make it look edited
                    if (i != _tabAt && _tabs[i].Gender == -1) _tabs[i].Gender = ParseGender(Plugin.HubGender?.Value);
                    _tabs[i].Carried = true;
                    _tabs[i].CarriedSig = TabSig(i == _tabAt ? shownNow : _tabs[i]);
                }
                _tabBaseSig = TabsSig();   // carried: a user change from here on makes them "changed" (a merge, nothing lost)
                _tabBaseTaken = true;
                _tabCarried = true;
            }
            catch (Exception e) { Log.ErrOnce("NFHub tabs after a save switch", e); }
            try { MyPresetsSessionReset(); }
            catch (Exception e) { Log.ErrOnce("NFHub my presets session reset", e); }
        }

        // ------------------------------------------------------------ waiting for the list (T22)

        /// The list a page needs: players for a player page, staff (and players) for a staff page.
        static bool PageListReady(bool staff) => MemReader.All != null && (!staff || MemReader.Staff != null);

        /// The query PlaceOnOpen runs in had no list (or CLUB doesn't know the manager's club / nation yet, or LIST isn't looked
        /// up in this player list yet: PlayerListTick, 1.0.1): the place waits.
        static bool PlaceListMissing() =>
            _staffMode ? _queriedStaff == null
            : _queriedAll == null || (_clubMode && _myClub < 0 && _myNation < 0 && !_noJob) || (_listMode && _plVer != MemReader.IndexVersion);

        /// What a waiting place belongs to: a user change of the filters, sort or MEN / WOMEN / ALL since drops it (T22).
        static string PlaceSig() => FilterSig(F) + "|" + ModeOf + "|" + _sort + (_desc ? "d" : "a") + "|" + _gender;

        /// From DetailTick / StaffDetailTick: the list went (a re-read, the index dropped) under an open page - the page moves
        /// into the shown tab, held, and comes back with the list (TabPageWaitTick) instead of being lost.
        static void HoldShownPage()
        {
            try
            {
                var p = _detail;
                var s = _sdetail;
                if (p == null && s == null) return;
                var t = ShownTab;
                t.DetailStaff = p == null;
                t.DetailIdx = p != null ? p.Index : s.Index;
                t.DetailUid = p != null ? p.Uid : s.Uid;
                t.DetailName = p != null ? p.Name : s.Name;
                t.DetailK = _detailK;
                t.RolePos = p != null ? _rolePos : -1;
                t.DetailRef = _detailRef;
                _tabPageHeld = true;
                _tabPageWaits = true;
                TabLog($"tab {_tabAt + 1}: the list went while a page was open - the page waits for the list");
            }
            catch (Exception e) { Log.ErrOnce("NFHub hold page", e); }
        }

        /// Hub.Tick (open), before the query: a held page whose list is back opens again.
        static void TabPageWaitTick()
        {
            if (!_tabPageWaits) return;
            try
            {
                var t = ShownTab;
                if (DetailOpen || !_tabPageHeld || t.DetailIdx < 0) { _tabPageWaits = false; return; }
                if (!PageListReady(t.DetailStaff)) return;
                _tabPageWaits = false;
                _tabPageHeld = false;
                if (t.DetailRef != null)
                {
                    // a re-read may number the people differently: found again by unique id + fingerprint when it can be
                    FindPerson(t.DetailRef, out int idx, out int uid);
                    if (idx >= 0) { t.DetailIdx = idx; t.DetailUid = uid; }
                }
                ShowTabPage(t);   // (not found: it says so and the tab shows its list)
                if (DetailOpen) TabLog($"tab {_tabAt + 1}: player list read - its page is open again");
                PaintTabs();
            }
            catch (Exception e) { Log.ErrOnce("NFHub page wait", e); }
        }

        // ------------------------------------------------------------ D9: "Close other tabs"

        /// The tab row's "Close other tabs" (2+ tabs): only the shown tab stays, as it is (its page, filters and place).
        static void OnCloseOtherTabs()
        {
            try
            {
                if (_tabs.Count <= 1) return;
                var keep = ShownTab;
                int n = _tabs.Count - 1;
                _tabs.Clear();
                _tabs.Add(keep);
                _tabAt = 0;
                _tabsPaintedCount = -1;
                PaintTabs();
                TabLog($"closed the other {TabsText(n)} - '{keep.SaveTitle ?? ModeTitle(keep.Mode)}' kept");
                MarkTabsDirty("other tabs closed");
            }
            catch (Exception e) { Log.ErrOnce("NFHub close other tabs", e); }
        }
    }
}
