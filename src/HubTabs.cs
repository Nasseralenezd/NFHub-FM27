using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;

namespace FM27CAPA
{
    /// NFHub's own tabs (0.10.20; the user: "+" opens a new tab, a click switches, "×" closes; each tab keeps its own
    /// mode, filters, sort, page and the player / staff page open in it - tab 1 a filtered list, tab 2 a coach, tab 3
    /// Haaland). A row above the column titles, outside the results sheet (a detail page hides that sheet).
    ///
    /// The live statics always hold the SHOWN tab; the others are snapshots that hold no FM requests (people kept by
    /// Index and found again on the way back: a re-read replaces the objects). A switch saves the shown tab, closes its
    /// page and requests, loads the other's state straight into the statics (never SetMode / SetGender / SetPageSize:
    /// they reset the page or write the config), repaints in the same click (the name box poll must not copy one tab's
    /// name into the other), queries through the keep-place path of 0.10.17 (_closed* + PlaceOnOpen, which also follows
    /// the marked person when the list moved), then opens the tab's page again. NFHub's Close saves the shown tab the same
    /// way, so its page is back on the next open.
    ///
    /// Not HubTab (that is FM's top-bar NFHUB button). No delegates after the first build: a fixed pool of 8.
    static partial class Hub
    {
        const int MaxTabs = 8, TabTitleMax = 26;

        sealed class ViewTab
        {
            public int Mode;                                     // 0 players, 1 staff, 2 club / nation, 3 list (ModeOf)
            public Filters PlayerF = new(), StaffF = new() { AgeMax = 90 }, ClubF = new(), ListF = new();   // never NewFilters(): it follows the live mode
            public readonly (SortKey key, bool desc)[] Sorts = { (SortKey.PA, true), (SortKey.CA, true), (SortKey.CA, true), (SortKey.PA, true) };
            public int Gender = -1;                              // -1: the config's (HubGender)
            public string Find = "";                             // the filter screen's FIND text
            public bool Panel;                                   // the filter screen was open
            public string PanelOpenSig;                          // _panelSig when it opened: Done compares with it after a switch too
            // the place (RememberPlace's _closed*), at the page size it was saved with
            public int PlaceMode = -1, PlacePage, PlaceIdx = -1, PlaceSize;
            public float PlaceScroll;
            public int MarkIdx = -1, MarkMode = -1;
            public bool MarkStaff;
            // the page open in the tab: the person's Index (+ Uid as a check), never the object. The shown tab's page is the
            // live one (_detail / _sdetail); here only while it isn't on screen yet (Close, a held page: _tabPageHeld)
            public int DetailIdx = -1, DetailUid, DetailK = -1, RolePos = -1;
            public bool DetailStaff;
            public string DetailName;
            public string Title = "Players", ListTitle = "Players";   // its name in the row (saved with it: it reads the live filters)
            // review R5-3: ListTitle without the name box's text (it may be a person's name) - the list-title written to
            // tabs.txt (null: never worked out, the mode's name is written). The name box itself is kept in name= (D2)
            public string SaveTitle;
            public int Used;                                     // when it was last left (_tabUse): FM's NFHUB button prefers the latest
            // 0.10.28, tabs that come back (HubTabsSaved.cs). ADDENDUM B: the page's and the marked row's person as lasting
            // references (uid + fingerprint), captured when the page opened / the row was marked - never at write time (a save
            // switch has no list to look them up in)
            public PersonRef DetailRef, MarkRef;
            public bool PlaceFollow;                             // the place follows the marked row (PlaceIdx == MarkIdx)
            // brought back from tabs.txt and not looked up in a list yet (ResolveRestored): the page / mark refs above, the
            // Similar targets of the PLAYERS / CLUB / LIST filters (index = mode) and the built-in preset its list was
            public bool Unresolved;
            public readonly PersonRef[] Like = new PersonRef[ModeCount];
            public readonly int[] LikePos = { -1, -1, -1, -1 };
            public string Preset;
            // lines and blocks of its record this NFHub doesn't know, written back unchanged (T5); per filters kind too
            public List<SavedEntry> Extra;
            public List<SavedBlock> ExtraBlocks;
            public readonly List<SavedEntry>[] FExtra = new List<SavedEntry>[ModeCount];
            // review R1-1: carried over a save switch (TabsAfterSwitch) and its TabSig then; cleared once the new save's
            // list was handled (TabsSavedTick). A tab made after the switch is never carried; one whose TabSig moved since
            // is the user's (TabStartNow). Never copied (CopyTab): it belongs to this tab object
            public bool Carried;
            public string CarriedSig;

            /// Another save: its people are the old save's (the filters stay, as they always have).
            public void ForgetPeople()
            {
                DetailIdx = -1; DetailK = -1; RolePos = -1; DetailName = null; DetailRef = null;
                PlaceMode = -1; PlaceIdx = -1; PlacePage = 0; PlaceScroll = 0f; PlaceFollow = false;
                MarkIdx = -1; MarkMode = -1; MarkStaff = false; MarkRef = null;
                Unresolved = false; Array.Clear(Like, 0, Like.Length);
                Title = ListTitle;
            }

            /// The filters of mode m (ModeOf's numbers).
            public Filters FiltersOf(int m) => m == 1 ? StaffF : m == 2 ? ClubF : m == 3 ? ListF : PlayerF;
        }

        static readonly List<ViewTab> _tabs = new();
        static int _tabAt;          // the shown tab
        static bool _tabPageHeld;   // the shown tab's saved page isn't on screen yet (an open from FM's NFHUB button picks the tab first)
        static int _tabLogs;
        static int _tabUse;         // counts tab leaves (ViewTab.Used)

        static readonly VisualElement[] _tabCell = new VisualElement[MaxTabs];
        static readonly Button[] _tabName = new Button[MaxTabs], _tabX = new Button[MaxTabs];
        static Button _tabNew;
        static Button _tabCloseOthers;   // 0.10.28 (D9): "Close other tabs" at the end of the row, with 2+ tabs
        static VisualElement _tabRow;
        static int _tabsPaintedAt = -1, _tabsPaintedCount = -1;

        static ViewTab ShownTab
        {
            get
            {
                if (_tabs.Count == 0)
                {
                    _tabs.Add(new ViewTab { Mode = ModeOf, PlayerF = _playerF, StaffF = _staffF, ClubF = _clubF, ListF = _listF });
                    _tabAt = 0;
                }
                if (_tabAt < 0 || _tabAt >= _tabs.Count) _tabAt = 0;
                return _tabs[_tabAt];
            }
        }

        static void TabLog(string s) { if (++_tabLogs <= 200) Log.W("NFHub view tab: " + s); }

        static StyleEnum<DisplayStyle> Shown(bool on) => new StyleEnum<DisplayStyle>(on ? DisplayStyle.Flex : DisplayStyle.None);

        // ------------------------------------------------------------ the row (built once, in Open's first build)

        static VisualElement BuildTabRow()
        {
            _ = ShownTab;
            var row = new VisualElement { name = "nfhub-tabs" };
            Ui.Row(row);
            row.style.flexShrink = new StyleFloat(0f);
            row.style.flexWrap = new StyleEnum<Wrap>(Wrap.Wrap);
            Ui.Margin(row, 0f, 0f, 0f, 6f);
            if (Th.Skin)
            {
                // on the body sheet (Hub.Open): the sides follow the column under it (TabRowPad)
                Ui.Margin(row, 0f, 0f, 0f, 0f);
                Ui.Pad(row, 8f, 0f);
                row.style.paddingTop = new StyleLength(8f);
            }
            _tabRow = row;
            for (int i = 0; i < MaxTabs; i++)
            {
                int ti = i;
                var cell = new VisualElement();   // the name and its × side by side (a button inside a button would take both clicks)
                Ui.Row(cell);
                Ui.Margin(cell, 0f, 2f, 6f, 0f);
                var name = Btn("", () => OnTabClick(ti), -1f, 12f);
                Ui.Margin(name, 0f, 0f, 0f, 0f);
                Ui.Pad(name, 10f, 4f);
                var x = Btn("✕", () => OnTabClose(ti), -1f, 11f);
                Ui.Margin(x, 0f, 0f, 0f, 0f);
                Ui.Pad(x, 6f, 4f);
                cell.Add(name);
                cell.Add(x);
                cell.style.display = Shown(false);
                _tabCell[i] = cell;
                _tabName[i] = name;
                _tabX[i] = x;
                row.Add(cell);
            }
            _tabNew = Btn("+  New tab", OnTabNew, -1f, 12f);
            Ui.Margin(_tabNew, 2f, 2f, 0f, 0f);
            row.Add(_tabNew);
            // 0.10.28 (D9): tabs come back from tabs.txt and pile up - one click keeps only the shown one. A text link in Skin
            // (as FILTERS' "Clear all"), Btn's own box in Classic; shown by PaintTabs
            _tabCloseOthers = Btn("Close other tabs", OnCloseOtherTabs, -1f, 12f);
            Ui.Margin(_tabCloseOthers, 8f, 2f, 0f, 0f);
            Th.Link(_tabCloseOthers);
            _tabCloseOthers.style.display = Shown(false);
            row.Add(_tabCloseOthers);
            _tabsPaintedAt = _tabsPaintedCount = -1;
            _refreshers.Add(PaintTabs);
            return row;
        }

        /// Skin: the segmented tab (the PLAYERS / STAFF / CLUB look, a 2px line under the shown one), names in the body
        /// font (mixed case). Classic: one chip round name and ×.
        static void PaintTab(int i, bool on)
        {
            var cell = _tabCell[i];
            var name = _tabName[i];
            var x = _tabX[i];
            if (cell is null || name is null || x is null) return;
            if (Th.Skin)
            {
                Th.Tab(name, on);
                Th.Tab(x, on);
                Th.Font(name, Th.FontStrong);
                x.style.color = new StyleColor(Th.Ink2);
                return;
            }
            Ui.Box(cell, on ? Th.Hex("#F5C542", 0.25f) : Th.Hex("#FFFFFF", 0.07f), 4f, on ? Th.Hex("#F5C542", 0.8f) : Th.Hex("#FFFFFF", 0.16f), 1f);
            Ui.Box(name, Color.clear, 0f);
            Ui.Box(x, Color.clear, 0f);
            name.style.color = new StyleColor(on ? Gold : Txt);
            x.style.color = new StyleColor(Dim);
        }

        /// A refresher, and from UpdateStatus (every query and the top bar's 0.3 s refresh): the shown tab's name follows
        /// what it shows; the others keep the name they were saved with.
        static void PaintTabs()
        {
            if (_tabNew is null) return;
            try
            {
                var shown = ShownTab;
                int n = _tabs.Count;
                bool layout = n != _tabsPaintedCount || _tabAt != _tabsPaintedAt;
                for (int i = 0; i < MaxTabs; i++)
                {
                    if (_tabCell[i] is null) continue;
                    if (layout)
                    {
                        _tabCell[i].style.display = Shown(i < n);
                        _tabX[i].style.display = Shown(n > 1);   // the last tab stays
                        if (i < n) PaintTab(i, i == _tabAt);
                    }
                    if (i >= n) continue;
                    string title;
                    if (i == _tabAt)
                    {
                        shown.ListTitle = ListTitle(out shown.SaveTitle);   // review R5-3: and the title tabs.txt gets
                        title = shown.Title = PageTitle() ?? shown.ListTitle;
                    }
                    else title = _tabs[i].Title;
                    var text = TabText(title);
                    if (_tabName[i].text != text) _tabName[i].text = text;
                }
                if (layout)
                {
                    _tabNew.style.display = Shown(n < MaxTabs);
                    if (!(_tabCloseOthers is null)) _tabCloseOthers.style.display = Shown(n >= 2);   // 0.10.28 (D9)
                }
                _tabsPaintedCount = n;
                _tabsPaintedAt = _tabAt;
            }
            catch (Exception e) { Log.ErrOnce("NFHub tabs paint", e); }
        }

        /// Skin: the tab row's sides follow the column under it on the body sheet, so the first tab lines up with the NAME
        /// title (the list: 8) or with "‹ Back to results" (a player or staff page: 14). From ShowDetail, ShowStaffDetail
        /// and CloseDetail.
        static void TabRowPad()
        {
            if (!Th.Skin || _tabRow is null) return;
            float h = DetailOpen ? 14f : 8f;
            _tabRow.style.paddingLeft = new StyleLength(h);
            _tabRow.style.paddingRight = new StyleLength(h);
        }

        static string TabText(string s)
        {
            s = Th.G(string.IsNullOrEmpty(s) ? "Tab" : s);
            if (s.Length > TabTitleMax) s = s.Substring(0, TabTitleMax - 1).TrimEnd(' ', ',', ':') + "…";
            return s;
        }

        /// The shown tab's open page: the person's name (also one saved but not shown yet), else null.
        static string PageTitle()
        {
            if (_detail != null) return _detail.Name ?? "Player";
            if (_sdetail != null) return _sdetail.Name ?? "Staff member";
            var t = ShownTab;
            if (_tabPageHeld && t.DetailIdx >= 0) return t.DetailName;
            return null;
        }

        /// The shown tab's list, by its filters: the preset it still is, else the mode and its filters ("Players: Age up to
        /// 21, PA 160+"), else just the mode.
        static string ListTitle() => ListTitle(out _);

        /// review R5-3: saveTitle - the same title without the name box's text (the quoted Name chip: it may be a person's
        /// name), for tabs.txt's list-title (a Like chip stays: T15). One pass for both.
        static string ListTitle(out string saveTitle)
        {
            saveTitle = null;
            try
            {
                string mode = _staffMode ? "Staff" : _clubMode ? (NationJob ? "Nation" : "Club") : _listMode ? "List" : "Players";
                if (!OneClub && !_listMode && Gender != 1) mode += Gender == 2 ? " (women)" : " (all)";
                var f = F;
                string own = null;
                MyPresetTitle(f, _staffMode, ref own);   // 0.10.28: the user's own presets first (Part B, HubSaved.cs hook)
                if (own != null) return saveTitle = own;
                string sig = null;
                foreach (var (label, _) in _staffMode ? StaffPresets : PlayerPresets)
                    if (_presetSig.TryGetValue(label, out var s) && s == (sig ??= FilterSig(f))) return saveTitle = label;
                var parts = new List<string>();
                int named = 0;   // review R5-3: the quoted Name chips at the front of parts
                foreach (var (label, _) in ActiveFilters())
                {
                    if (label.StartsWith("Name: ", StringComparison.Ordinal)) { parts.Insert(0, "\"" + label.Substring(6) + "\""); named++; continue; }
                    int cut = label.IndexOf(" (waits", StringComparison.Ordinal);
                    if (cut < 0) cut = label.IndexOf(" (off on", StringComparison.Ordinal);   // 0.10.23: the role chip's "(off on this FM version)"
                    if (cut < 0) cut = label.IndexOf(" (not found)", StringComparison.Ordinal);   // 0.10.28: the Like chip's missing target
                    parts.Add(cut > 0 ? label.Substring(0, cut) : label);
                }
                string title = parts.Count == 0 ? mode : mode + ": " + string.Join(", ", parts);
                if (named > 0) parts.RemoveRange(0, Math.Min(named, parts.Count));
                saveTitle = parts.Count == 0 ? mode : mode + ": " + string.Join(", ", parts);
                return title;
            }
            catch (Exception e) { Log.ErrOnce("NFHub tab title", e); return saveTitle = "Tab"; }
        }

        // ------------------------------------------------------------ clicks (Btn: a number being typed counts first)

        static void OnTabClick(int i)
        {
            try
            {
                if (i < 0 || i >= _tabs.Count) return;
                if (i == _tabAt) { CloseCompare("tab"); return; }   // 1.0.1 (S21): the lit tab over Compare shows its list (or page), like a mode button
                SwitchTab(i, $"tab {i + 1} of {_tabs.Count}");
                MarkTabsDirty("tab switch");   // 0.10.28: tabs.txt 2 s later (HubTabsSaved.cs)
            }
            catch (Exception e) { Log.Err("NFHub tab", e); }
        }

        static void OnTabNew()
        {
            try { NewTab(0, "new tab"); }   // (NewTab marks tabs.txt dirty)
            catch (Exception e) { Log.Err("NFHub new tab", e); }
        }

        static void OnTabClose(int i)
        {
            try
            {
                if (_tabs.Count <= 1 || i < 0 || i >= _tabs.Count) return;
                string title = i == _tabAt ? ShownTab.Title : _tabs[i].Title;
                // the shown tab: the one to its right comes to the front (the left one for the last)
                if (i == _tabAt) SwitchTab(i + 1 < _tabs.Count ? i + 1 : i - 1, $"tab {i + 1} closed, its neighbour");
                _tabs.RemoveAt(i);
                if (_tabAt > i) _tabAt--;
                _tabsPaintedCount = -1;
                PaintTabs();
                TabLog($"closed tab {i + 1} ('{title}'), {_tabs.Count} left");
                MarkTabsDirty("tab closed");   // 0.10.28
            }
            catch (Exception e) { Log.Err("NFHub close tab", e); }
        }

        // ------------------------------------------------------------ save / load

        static void SwitchTab(int k, string why)
        {
            if (k < 0 || k >= _tabs.Count || k == _tabAt) return;
            SaveShownTab();
            _tabAt = k;
            LoadTab(_tabs[k], why);
        }

        /// A fresh tab (default filters and sorts, MEN: NewTabGender) in front. False: all 8 are in use. 0.10.28: init sets the
        /// new tab's filters / sort / gender before its first query (Similar players: one query, no flash of a plain list).
        static bool NewTab(int mode, string why, Action<ViewTab> init = null)
        {
            if (_tabs.Count >= MaxTabs) return false;
            SaveShownTab();
            var t = new ViewTab { Mode = mode, Gender = NewTabGender() };
            init?.Invoke(t);   // before it is added: a throw leaves no half-made tab
            _tabs.Add(t);
            _tabAt = _tabs.Count - 1;
            LoadTab(t, $"{why} (tab {_tabAt + 1} of {_tabs.Count})");
            MarkTabsDirty("new tab");   // 0.10.28: tabs.txt 2 s later (HubTabsSaved.cs)
            return true;
        }

        /// A new tab's MEN / WOMEN / ALL: MEN, a plain list (the user: a new tab didn't copy the last click made in another
        /// tab); WOMEN in a save whose players are all women. The first tab of a game start still takes the config's.
        static int NewTabGender()
        {
            var all = MemReader.All;
            if (all == null) return NewTabWaits;   // no list yet (just after a load): MEN, decided again in Hub.Tick once it is read
            return all.Length > 0 && !all.Any(p => !p.Female) ? 2 : 1;
        }

        const int NewTabWaits = -2;   // _gender of a new tab made before the player list was read (Gender: MEN until then)

        /// The shown tab, as it is now, into its snapshot. From a switch and from Close (before its CloseDetail). 0.10.28: the
        /// side effects here (a number being typed, the name box, the mode's sort slot, the place's statics, the use count),
        /// the state itself by the pure CaptureShown (HubTabsSaved.cs), which the save points use on a scratch tab.
        static void SaveShownTab()
        {
            try
            {
                var t = ShownTab;
                FlushNumBox();   // (Btn did already) a number still being typed counts for this tab
                if (!(_name is null))
                {
                    var v = _name.value ?? "";   // a key typed this frame (Tick copies the box once per frame)
                    if (v != F.Name) { F.Name = v; _dirty = true; }
                }
                _modeSorts[ModeOf] = (_sort, _desc);   // the shown mode's slot is only written when the mode is left
                if (!_placeOnOpen) RememberPlace();    // (0.10.28: a place still waiting for the list stays as it was given)
                CaptureShown(t);   // mode, filters, sorts, MEN / WOMEN / ALL, FIND, its page (a held one stays), place, mark, names
                t.Used = ++_tabUse;
                _tabPageHeld = false;
                _tabPageWaits = false;   // 0.10.28: the next tab gets its own hold (ShowTabPage)
            }
            catch (Exception e) { Log.ErrOnce("NFHub save tab", e); }
        }

        /// A tab's state into the live statics, its list queried at its place, its page open again.
        static void LoadTab(ViewTab t, string why)
        {
            // the shown tab's page, filter screen and FM requests go (answers already in stay cached for every tab)
            CloseFilterPanel();
            CloseCompare("tab switch");   // 0.10.28: the picks are global, the overlay isn't
            CloseDetail();
            ReleaseBoardAsks();
            ReleaseValueAsks();
            _valueWaitSince = -1f;
            _valueTargets.Clear();
            _enterWait = 0;
            _leftCommit = (int.MinValue, -10f);
            _tabUiStale = false;   // 0.10.28: this repaints the tree and FIND itself
            _tabFindPending = null;
            if (!(_filterSearch is null)) _filterSearch.value = t.Find ?? "";
            LoadTabState(t);
            PlaceFromTab(t);

            // repaint now, in this click: the name box must show this tab's name before the next frame's poll reads it
            RefreshTree();
            RefreshAll();   // name box, steppers, modes, presets, column widths, MEN / WOMEN / ALL, sort headers, tabs
            ApplyFilterSearch();
            _logQuery = "view tab " + (_tabAt + 1);
            Requery();   // page 0, then PlaceOnOpen: the tab's page and scroll, or the marked person's row
            // the list's name (RefreshAll worked it out; the button takes the person's name once ShowTabPage opens his page)
            // and the page the list landed on (PlaceOnOpen ran: the marked person's row at today's ROWS). Before ShowTabPage,
            // which clears the tab's saved page
            TabLog($"{why}: list '{t.ListTitle}' ({ModeWord(t.Mode)}, page {_page + 1}" +
                   (t.DetailIdx >= 0 ? $", page of {t.DetailName} open" : "") + ")");
            ShowTabPage(t);
            if (t.Panel)   // 0.10.20 check: over the tab's page too (FILTERS no longer closes it)
            {
                OpenFilterPanel();
                // the filters as they were when the user opened it, not now: a change made before the switch still
                // closes the page on Done
                if (t.PanelOpenSig != null) _panelSig = t.PanelOpenSig;
            }
            UpdateStatus();   // the stepper's "12 / 240", the tab names
        }

        /// 0.10.28: LoadTab's first half - a tab's state into the live statics only (no UI, no FM request, no query). Also a
        /// tab set brought back while NFHub is closed (HubTabsSaved.cs: rule 3, Open paints it); never SetMode / SetGender /
        /// SetPageSize (they reset the page or write the config).
        static void LoadTabState(ViewTab t)
        {
            _dirty = _autoDirty = false;   // a change pending in the other tab must not send this one to page 1
            _nextQuery = 0f;
            _tabPageHeld = false;
            _tabPageWaits = false;

            _staffMode = t.Mode == 1;
            _clubMode = t.Mode == 2;
            _listMode = t.Mode == 3;
            _playerF = t.PlayerF;   // the backing fields: F's setter writes only the shown mode's slot
            _staffF = t.StaffF;
            _clubF = t.ClubF;
            _listF = t.ListF;
            Array.Copy(t.Sorts, _modeSorts, ModeCount);
            (_sort, _desc) = _modeSorts[t.Mode];
            if (_sort == SortKey.Role && (!_staffMode || F.Role == Staff.Role.Any)) (_sort, _desc) = (_staffMode ? SortKey.CA : SortKey.PA, true);
            if (_sort == SortKey.PlayerRole && (_staffMode || F.RolePhase < 0)) (_sort, _desc) = (_staffMode || _clubMode ? SortKey.CA : SortKey.PA, true);   // 0.10.23
            if (_sort == SortKey.Similar && (_staffMode || F.SimIdx < 0)) (_sort, _desc) = (_staffMode || _clubMode ? SortKey.CA : SortKey.PA, true);   // 0.10.28
            if (_sort == SortKey.CaChange && (_staffMode || F.ChangeDir == 0)) (_sort, _desc) = (_staffMode || _clubMode ? SortKey.CA : SortKey.PA, true);   // 0.10.28
            if (_sort == SortKey.Training && (!_staffMode || F.Train == Staff.Train.None)) (_sort, _desc) = (_staffMode ? SortKey.CA : SortKey.PA, true);   // 0.10.23
            if (!SortableNow(_sort)) (_sort, _desc) = (SortKey.CA, true);   // as SetMode
            // (the list came meanwhile; review R3-1: once TabsSavedTick handled it - else Hub.Tick decides it then)
            _gender = t.Gender == NewTabWaits && MemReader.All != null && MemReader.IndexVersion == _tabListVer ? NewTabGender() : t.Gender;
            _filterSearchSeen = t.Find ?? "";
            _markIdx = t.MarkIdx;
            _markMode = t.MarkMode;
            _markStaff = t.MarkStaff;
            _markRef = t.MarkRef;   // 0.10.28
            _detailK = -1;
        }

        /// The tab's place for the next query (Requery runs PlaceOnOpen while _placeOnOpen).
        static void PlaceFromTab(ViewTab t)
        {
            _closedMode = t.PlaceMode;
            _closedIdx = t.PlaceIdx;
            _closedPage = t.PlacePage;
            _closedScroll = t.PlaceScroll;
            if (t.PlaceSize > 0 && t.PlaceSize != PageSize)
            {
                // ROWS changed while the tab was hidden: the same first row, on the page it is on now
                float first = t.PlacePage * t.PlaceSize + t.PlaceScroll / RowH;
                _closedPage = (int)(first / PageSize);
                _closedScroll = Math.Max(0f, (first - _closedPage * PageSize) * RowH);
            }
            _scrollToRow = -1;
            _scrollToY = -1f;
            _placeOnOpen = true;
            _placeWaits = false;   // 0.10.28: a new place, not waiting yet (PlaceOnOpen)
        }

        /// The tab's open page again: the person found by Index (Uid as a check where both are known: FM-made youth read
        /// 0 there). Not found (another read of the database): the tab shows its list. 0.10.28 (T22): while the list it needs
        /// isn't read (Locating…, a re-read, right after a load) the page is held, not dropped - Hub.Tick opens it when the
        /// list is there (TabPageWaitTick). This covers Open, a tab switch and FM's NFHUB button alike.
        static void ShowTabPage(ViewTab t)
        {
            int idx = t.DetailIdx;
            if (idx < 0) return;
            if (!PageListReady(t.DetailStaff))
            {
                _tabPageHeld = true;
                if (!_tabPageWaits)
                {
                    _tabPageWaits = true;
                    TabLog($"tab {_tabAt + 1}: its page{(_placeWaits ? " and place" : "")} wait{(_placeWaits ? "" : "s")} for the player list");
                }
                return;
            }
            bool ok = false;
            if (t.DetailStaff)
            {
                var s = _staffMode ? MemReader.StaffByIndex(idx) : null;   // a staff page only in STAFF
                if (s != null && SamePerson(s.Uid, t.DetailUid)) { _detailK = t.DetailK; ShowStaffDetail(s); ok = true; }
            }
            else if (!_staffMode)
            {
                var p = MemReader.ByIndex(idx);
                if (p != null && SamePerson(p.Uid, t.DetailUid))
                {
                    _detailK = t.DetailK;
                    ShowDetail(p);
                    if (t.RolePos >= 0 && t.RolePos != _rolePos) SelectRolePosition(t.RolePos);   // the pitch dot picked in it
                    ok = true;
                }
            }
            // shown: from now on the live page is the tab's page (SaveShownTab writes it back). The snapshot's copy goes, so
            // a page closed with ‹ Back can't come back from it (an open after FM dropped NFHub without a Close)
            t.DetailIdx = -1;
            t.DetailK = -1;
            t.DetailRef = null;   // 0.10.28: the live page's is _detailRef now
            if (ok) return;
            TabLog($"the page of {t.DetailName} (index {idx}) isn't in the database read now - the tab shows its list");
            t.Title = t.ListTitle;
        }

        static bool SamePerson(int uidNow, int uidSaved) => uidNow == 0 || uidSaved == 0 || uidNow == uidSaved;

        /// From Open, after its query: the shown tab's page again (Close saved it), or held for FM's NFHUB button, which
        /// picks the tab first (JumpTab).
        static void ShowShownTabPage(bool show)
        {
            var t = ShownTab;
            if (show) ShowTabPage(t);
            else _tabPageHeld = t.DetailIdx >= 0;
            PaintTabs();
        }

        /// From ResetSession (another save): no tab keeps the old save's people, pages or places.
        static void ForgetTabPeople()
        {
            foreach (var t in _tabs) t.ForgetPeople();
            _tabPageHeld = false;
            _tabPageWaits = false;   // 0.10.28
            _tabsPaintedCount = -1;
        }

        /// FM's NFHUB button (HubJump, NFHub just opened): a tab already on this person comes to the front (true: done) -
        /// the shown tab if it is one of them, else the one left last (not simply the leftmost). Otherwise he gets a new
        /// tab, unless the shown tab has nothing to lose (a PLAYERS list for a player, a STAFF list for a staff member, with
        /// no page and no filter: never a CLUB / NATION / LIST list, which would turn into another mode) or all 8 are in use: then
        /// the shown tab takes him, as before tabs.
        static bool JumpTab(int idx, int uid, bool staff)
        {
            ResolveRestored();   // 0.10.28: tabs brought back look for their people first (nothing to do once found)
            var shown = ShownTab;
            if (idx >= 0)
            {
                // by Index, with the Uid as a check (an index FM gave to someone new must not pick the old person's tab)
                bool On(ViewTab t) => t.DetailIdx == idx && t.DetailStaff == staff && SamePerson(uid, t.DetailUid);
                int k = -1;
                bool onShown = DetailOpen ? (staff ? _sdetail?.Index == idx : _detail?.Index == idx)
                                          : _tabPageHeld && On(shown);
                if (onShown) k = _tabAt;
                else
                    for (int i = 0; i < _tabs.Count; i++)
                        if (i != _tabAt && On(_tabs[i]) && (k < 0 || _tabs[i].Used > _tabs[k].Used)) k = i;
                if (k >= 0)
                {
                    if (k == _tabAt)
                    {
                        if (!DetailOpen) { _tabPageHeld = false; ShowTabPage(shown); }
                        TabLog($"FM's NFHUB button: tab {k + 1} shows him already");
                    }
                    else
                    {
                        // the button means his page: not the filter screen it may have left open over it (HubJump closes
                        // the shown tab's the same way)
                        _tabs[k].Panel = false;
                        SwitchTab(k, $"FM's NFHUB button: tab {k + 1} of {_tabs.Count} shows him already");
                    }
                    PaintTabs();
                    MarkTabsDirty("FM's NFHUB button");   // 0.10.28
                    return DetailOpen;   // (not found again: shown on this tab by the caller)
                }
            }
            bool held = _tabPageHeld && shown.DetailIdx >= 0;
            bool plain = !DetailOpen && !held && ActiveFilters().Count == 0 && ModeOf == (staff ? 1 : 0);
            if (!plain && NewTab(staff ? 1 : 0, "FM's NFHUB button")) return false;   // (NewTab marks tabs.txt dirty)
            if (held) { _tabPageHeld = false; _tabPageWaits = false; shown.DetailIdx = -1; shown.DetailRef = null; }   // all 8 in use: the shown tab's saved page goes
            MarkTabsDirty("FM's NFHUB button");   // 0.10.28: the caller shows him on this tab (the write's producer takes the page then)
            return false;
        }
    }
}
