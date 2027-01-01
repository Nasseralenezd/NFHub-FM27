using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;

namespace FM27CAPA
{
    /// NFHub's LIST tab (1.0.1; the user: "the tab called list - list on the player i want to scout or buy; when i open player
    /// profile inside nfhub there is button called add to list"). NFHub's own list, one per save: FM's shortlist is never read
    /// or changed. LIST is a mode like CLUB (HubClub.cs) with filters and a sort of its own; "+  Add to list" / "Remove
    /// from list" is on the player page's bar, after "+  Compare".
    ///
    /// Kept in list.txt (ListText.cs, SavedStore.cs) by History's career id, players by unique id + fingerprint (PersonRef,
    /// captured when added), never by name. The id is the one TabsSavedTick settled on (_tabListCareer: after its wait for a new
    /// career's id, and its reset when a list turns out to be another save's), with HubKeepTabs on or off. While the save isn't
    /// known the list is in memory only. Only the user takes a player off: one the player list doesn't have now stays.
    static partial class Hub
    {
        static bool _listMode;
        static Filters _listF = new();
        static PlayerListFile _plFile;                       // list.txt in memory (the source of truth: every write is all of it)
        static readonly List<PersonRef> _plRefs = new();     // the shown save's list
        static readonly Dictionary<int, int> _plIdx = new(); // the ones in the player list read now: Index -> unique id
        static uint? _plOwner;                               // the career _plRefs belongs to (null: not known)
        static int _plVer = -1;                              // the player list (IndexVersion), id and "known" it was last matched with
        static uint _plId;
        static bool _plKnown;
        static bool _plStale;                                // changed while a page covers LIST: asked again once the page closes
        static int _plLogs;

        static Button _modeList, _dListBtn;
        static Label _listEmpty;

        /// Is he on the list? (the unique id too: an Index FM gave to someone else isn't him)
        static bool OnList(PlayerInfo p) => p != null && _plIdx.TryGetValue(p.Index, out int uid) && uid == p.Uid;

        static void ListLog(string s) { if (_plLogs++ < 200) Log.W("NFHub list: " + s); }

        static PlayerListFile ListFile()
        {
            if (_plFile != null) return _plFile;
            var notes = new List<string>();
            _plFile = PlayerListFile.Read(SavedStore.Load(SavedStore.Lists)?.Doc, notes);
            foreach (var n in notes.Take(10)) ListLog("list.txt: " + n);
            return _plFile;
        }

        // ------------------------------------------------------------ whose list, and who of it is in the game

        /// Right after TabsSavedTick (Hub.Tick, also while NFHub is closed, and Open): a new player list, the save's id known
        /// now, or another id. In its own try.
        static void PlayerListTick()
        {
            try
            {
                if (MemReader.All == null) return;
                int ver = MemReader.IndexVersion;
                if (ver != _tabListVer) return;   // TabsSavedTick hasn't taken this one in (it waits for the id, 10 s at most)
                var h = MemReader.Hist;
                uint id = _tabListCareer;
                if ((h?.CareerId ?? 0) != id) return;   // its id came just now: TabsSavedTick first (next frame)
                // no id: "can't be told apart" (the shared list) only when History said so. Not yet, a history file in use or a
                // list from before the save's first day: not known (as TabsSavedTick, S34 / N1)
                bool known = id != 0 || h == null || (h.Saved != 0 && h.SaveWhy != History.WhyLocked && h.Why != History.WhySetUp);
                if (ver == _plVer && id == _plId && known == _plKnown) return;
                _plVer = ver;
                _plId = id;
                _plKnown = known;
                var was = _plOwner;
                int before = _plRefs.Count;
                // from the shared list to the save's own: only who is in this game goes along (the others are another save's)
                var shown = _plOwner == 0 ? _plRefs.Where(r => FindPerson(r, out _, out _) != null).ToList() : _plRefs;
                var next = ListText.Take(ListFile(), _plOwner, known ? id : (uint?)null, shown, out _plOwner, out bool write);
                if (_plOwner != was && !ReferenceEquals(next, _plRefs)) { _plRefs.Clear(); _plRefs.AddRange(next); }
                MatchList();
                if (_plOwner != was)
                    ListLog($"{SavedText.CareerLabel(_plOwner ?? 0)}: {ListText.Count(_plRefs.Count)}, {_plIdx.Count} in the game now" +
                            (write ? $" ({ListText.Count(before)} added before its id was known)" : ""));
                else if (_plRefs.Count > _plIdx.Count) ListLog($"{_plRefs.Count - _plIdx.Count} of {ListText.Count(_plRefs.Count)} not in this player list - kept");
                if (write) SaveList();
                if (_listMode) _autoDirty = true;
                if (IsOpen) PaintListButton();
            }
            catch (Exception e) { Log.ErrOnce("NFHub list tick", e); }
        }

        /// _plRefs in the player list read now (unique id + fingerprint, FindPerson; an id two players share: neither).
        static void MatchList()
        {
            _plIdx.Clear();
            foreach (var r in _plRefs)
            {
                FindPerson(r, out int idx, out int uid);
                if (idx >= 0) _plIdx[idx] = uid;
            }
        }

        /// From ResetSession (another save): the list is the old save's, already in the file (a write still waiting goes now).
        static void ForgetList()
        {
            try
            {
                if (SavedStore.Pending(SavedStore.Lists)) SavedStore.FlushNow(SavedStore.Lists);
                if (!_plOwner.HasValue && _plRefs.Count > 0) ListLog($"{ListText.Count(_plRefs.Count)} not kept: NFHub never knew which save they were added in");
            }
            catch (Exception e) { Log.ErrOnce("NFHub list before a save switch", e); }
            _plRefs.Clear();
            _plIdx.Clear();
            _plOwner = null;
            _plVer = -1;
            _plId = 0;
            _plKnown = false;
            _plStale = false;
        }

        /// The shown list into the file, written on the next frame (SavedStore.Tick). Nothing while the save isn't known.
        static void SaveList()
        {
            if (!_plOwner.HasValue) return;
            var log = new List<string>();
            ListFile().Put(_plOwner.Value, _plRefs, DateTime.UtcNow, log);
            foreach (var s in log) ListLog(s);
            SavedStore.MarkDirty(SavedStore.Lists, () => SavedText.Write(ListFile().ToDoc()), 0f, Time.realtimeSinceStartup);
        }

        // ------------------------------------------------------------ the page's button

        enum ListCan { Add, Remove, Full, NoId, Wait }

        /// What the button can do for him now. Wait: a new player list isn't taken in yet and may be another save's (as
        /// TabsWritable). NoId: no unique id, or one two players share - he couldn't be found again.
        static ListCan ListCanFor(PlayerInfo p)
        {
            if (p == null || MemReader.All == null) return ListCan.Wait;
            if (_plOwner.HasValue && MemReader.IndexVersion != _plVer && (MemReader.Hist?.CareerId ?? 0) != _plOwner.Value) return ListCan.Wait;
            if (OnList(p)) return ListCan.Remove;
            if (PersonOf(p) == null || MemReader.ByUid(p.Uid)?.Index != p.Index) return ListCan.NoId;
            // who left the game doesn't take one of the 200 places (he can't be taken off: no page), up to what the file holds
            return _plIdx.Count >= ListText.Max || _plRefs.Count >= ListText.HardMax ? ListCan.Full : ListCan.Add;
        }

        /// A click (a UI event): on the list, or off it.
        static void ToggleShownInList()
        {
            try
            {
                var p = _detail;
                if (p?.Rec == null) return;
                var can = ListCanFor(p);
                if (can == ListCan.Add)
                {
                    var r = PersonOf(p);
                    // an entry under an older name of his goes (the same id and birth date). The id alone isn't enough: an older
                    // save of the career can give a newgen's id to another boy, and both are on its one list
                    if (_plOwner.HasValue && _plOwner.Value != 0) _plRefs.RemoveAll(x => HimRenamed(x, p));
                    _plRefs.Add(r);
                    _plIdx[p.Index] = p.Uid;
                }
                else if (can == ListCan.Remove)
                {
                    if (_plRefs.RemoveAll(x => PersonIs(x, p)) == 0) _plRefs.RemoveAll(x => HimRenamed(x, p));   // (a page of an earlier read: another name)
                    _plIdx.Remove(p.Index);
                }
                else { PaintListButton(); return; }
                ListLog($"{(can == ListCan.Add ? "added" : "removed")} {CmpName(p)} (index {p.Index}), {ListText.Count(_plRefs.Count)}" +
                        (_plOwner.HasValue ? "" : " - in memory only until NFHub knows which save this is"));
                // LIST shown behind the page: he stays in it until the page closes, so ‹ › goes on from his place
                _plStale = true;
                SaveList();
                PaintListButton();
                UpdateStatus();
            }
            catch (Exception e) { Log.Err("NFHub list", e); }
        }

        static bool HimRenamed(PersonRef r, PlayerInfo p) => r.Uid == p.Uid && r.DobYear == p.Rec.DobYear && r.DobDay == p.Rec.DobDay;

        /// Hub.Tick (open), before the query: the list changed and no page covers LIST any more. (Requery clears _plStale: it
        /// needs it to follow the marked row into the shorter list.)
        static void ListStaleTick()
        {
            if (_plStale && _listMode && !DetailOpen) _autoDirty = true;
        }

        /// The page's button for the player shown: ShowDetail, a click, UpdateStatus (0.3 s: a new list, a full list).
        static void PaintListButton()
        {
            try   // (its own: UpdateStatus and ShowDetail go on after it)
            {
                if (_dListBtn is null || _detail == null) return;
                var can = ListCanFor(_detail);
                string t = Th.G(can switch
                {
                    ListCan.Remove => "Remove from list",
                    ListCan.Full => "List is full",
                    ListCan.NoId => "Can't be listed (no ID)",
                    _ => "+  Add to list",
                });
                if (_dListBtn.text != t) _dListBtn.text = t;
                _dListBtn.style.opacity = new StyleFloat(can == ListCan.Add || can == ListCan.Remove ? 1f : 0.5f);
            }
            catch (Exception e) { Log.ErrOnce("NFHub list button", e); }
        }

        // ------------------------------------------------------------ the tab's words

        /// This player list was taken in and still doesn't say which save it is (PlayerListTick: a history file in use, a list
        /// from before the save's first day). Not the moment a new career's id takes: nothing is wrong then.
        static bool ListSaveUnknown => !_plOwner.HasValue && MemReader.All != null && _plVer == MemReader.IndexVersion;

        /// The status line in LIST (short: one line at 1,920 px).
        static string ListStatus()
        {
            if (ListSaveUnknown && _plRefs.Count == 0) return "Your list isn't loaded: press Read again";   // (its players are safe in the file)
            string whose = _plOwner == 0 ? "Shared list" : "Your list";   // shared: the saves NFHub can't tell apart
            int n = _plIdx.Count, gone = _plRefs.Count - n;
            string s = _plRefs.Count == 0 ? whose + " is empty" : $"{whose}: {ListText.Count(n)}";
            if (gone > 0) s += $", {gone:N0} more not in the game now";
            if (ListSaveUnknown) return s + "   ·   not saved yet: press Read again";
            return SavedStore.WritesOn(SavedStore.Lists) ? s : s + "   ·   not saved (see capa.log)";
        }

        /// In LIST with nobody on it: how players get on it - or why the list can't be shown.
        static string ListEmptyText()
        {
            if (ListSaveUnknown) return "NFHub couldn't tell which save this is, so your list can't be shown now. Press Read again (next to the match count).";
            string t = "Your list is empty. Open a player in NFHub and press  +  Add to list.";
            string note = SavedStore.Note(SavedStore.Lists);   // the file couldn't be read, or can't be written: said here in full
            if (note != null) t = note + "\n\n" + t;
            // players added while NFHub couldn't tell this save apart (a new career on a new FM version...) are on the shared list:
            // named here, so they can be added again (never moved by itself: they can be another save's)
            var shared = _plOwner.HasValue && _plOwner.Value != 0 ? ListFile().Get(0) : null;
            var names = shared?.Players.Select(r => FindPerson(r, out _, out _)).Where(x => x != null).ToList();
            if (names != null && names.Count > 0)
                t += "\n\nOn the shared list (saves NFHub couldn't tell apart) and in this game: " + string.Join(", ", names.Take(5)) + (names.Count > 5 ? $" and {names.Count - 5} more" : "");
            return t;
        }

        /// In the list's place while it is empty: how players get on it. Built once, shown by PaintListEmpty.
        static VisualElement BuildListEmpty()
        {
            _listEmpty = Th.Text("", 14f, Dim);
            _listEmpty.style.unityTextAlign = new StyleEnum<TextAnchor>(TextAnchor.MiddleCenter);
            _listEmpty.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.Normal);
            Ui.Margin(_listEmpty, 0f, 40f, 0f, 0f);
            _listEmpty.style.display = Shown(false);
            return _listEmpty;
        }

        static void PaintListEmpty()
        {
            try
            {
                if (_listEmpty is null) return;
                bool on = _listMode && MemReader.All != null && _plRefs.Count == 0;
                _listEmpty.style.display = Shown(on);
                if (!on) return;
                string t = Th.G(ListEmptyText());
                if (_listEmpty.text != t) _listEmpty.text = t;
            }
            catch (Exception e) { Log.ErrOnce("NFHub empty list", e); }
        }
    }
}
