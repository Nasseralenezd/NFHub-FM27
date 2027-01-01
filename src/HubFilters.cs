using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;

namespace FM27CAPA
{
    /// NFHub filters (0.7): a top bar (mode, name, FILTERS, count, paging), a row of active filters
    /// as removable chips, and the big filter screen that opens over the list - four columns
    /// (basics, positions / role, nationality, attributes; staff also TRAINING ROLES after role, 0.10.23) and one search box that narrows all
    /// of them ("pace", "fra", "dc", "wonderkid"). Everything filters the whole database from
    /// memory; results update live behind the screen.
    ///
    /// No delegates are created after the first build (IL2CPP keeps every one alive in _keep):
    /// chips and nation rows are pools whose buttons call by index into plain C# arrays.
    static partial class Hub
    {
        const int AttrSlots = 6, ChipPool = 24;

        static readonly List<VisualElement> _playerOnly = new(), _staffOnly = new(), _notClub = new();
        static Button _modePlayers, _modeStaff, _modeClub, _filtersBtn, _clearAllBtn;
        static VisualElement _filterPanel, _chipsRow;
        static VisualElement _body;   // 0.10.20 (Skin): the paper sheet under the tabs and the list or a page (Hub.Open)
        static TextField _filterSearch;
        static string _filterSearchSeen = "";
        static Label _panelCount, _chipsHint, _attrNote;
        static bool _panelOpen;

        static readonly List<Button> _chips = new();
        static readonly Action[] _chipActions = new Action[ChipPool];
        static int _moreChip = -1;

        static readonly List<(VisualElement e, string keys)> _searchRows = new();
        static readonly List<(VisualElement e, string keys)> _catalogRows = new();
        static readonly List<(Label head, List<string> chipKeys)> _roleHeads = new();

        static Color Gold => Th.Hex("#F5C542");

        public static bool FilterPanelOpen => _panelOpen;

        // ------------------------------------------------------------ top bar

        static VisualElement BuildTopBar()
        {
            var bar = new VisualElement();
            Ui.Row(bar);
            bar.style.justifyContent = new StyleEnum<Justify>(Justify.SpaceBetween);
            Ui.Margin(bar, 0f, 0f, 0f, 8f);

            var left = new VisualElement();
            Ui.Row(left);
            if (Th.Skin)
            {
                var mark = Th.TitleMark();   // "NFHub" on a blue felt-tip mark, "TRUE CA / PA"
                Ui.Margin(mark, 0f, 0f, 18f, 0f);
                left.Add(mark);
            }
            else
            {
                var title = Th.Text("NFHUB", 24f, Gold, true);
                Ui.Margin(title, 0f, 0f, 16f, 0f);
                left.Add(title);
            }
            _modePlayers = Btn("PLAYERS", () => SetMode(0), -1f, 13f);
            _modeStaff = Btn("STAFF", () => SetMode(1), -1f, 13f);
            left.Add(_modePlayers);
            left.Add(_modeStaff);
            _modeClub = Btn("CLUB", () => SetMode(2), -1f, 13f);
            left.Add(_modeClub);
            _modeList = Btn("LIST", () => SetMode(3), -1f, 13f);   // 1.0.1: the user's own list (HubList.cs)
            left.Add(_modeList);
            _modeNote = Btn("NOTE", ToggleNote, -1f, 13f);   // 1.0.1: the user's note, over the list (HubNote.cs)
            left.Add(_modeNote);
            left.Add(BuildGenderTabs());   // MEN / WOMEN / ALL (0.10.8)
            _refreshers.Add(PaintModes);
            _refreshers.Add(PaintPresets);
            _refreshers.Add(ShowModeSections);   // players-only / staff-only parts, column titles

            _name = new TextField { name = "nfhub-name" };
            _name.style.width = new StyleLength(160f);   // 1.0.1: was 260: LIST took 46 px, NOTE 54 (the bar has none to spare with MEN / WOMEN / ALL)
            _name.style.fontSize = new StyleLength(14f);
            _name.style.color = new StyleColor(Txt);
            StyleInput(_name);
            Ui.Margin(_name, 14f, 0f, 0f, 0f);
            left.Add(_name);
            var nameHint = Th.Text("name", 11f, Dim);
            Ui.Margin(nameHint, 6f, 0f, 0f, 0f);
            left.Add(nameHint);

            _filtersBtn = Btn("FILTERS", ToggleFilterPanel, -1f, 14f);
            Ui.Box(_filtersBtn, Th.Hex("#F5C542", 0.18f), 4f, Th.Hex("#F5C542", 0.75f), 1f);
            _filtersBtn.style.color = new StyleColor(Gold);
            Ui.Pad(_filtersBtn, 16f, 5f);
            Th.PrimaryButton(_filtersBtn);
            Ui.Margin(_filtersBtn, 14f, 0f, 0f, 0f);
            left.Add(_filtersBtn);
            // 0.10.28: COMPARE (n) opens / closes the Compare overlay; hidden while nobody is picked (PaintCompareButtons)
            _cmpTopBtn = Btn("COMPARE", ToggleCompare, -1f, 14f);
            Ui.Margin(_cmpTopBtn, 8f, 0f, 0f, 0f);
            _cmpTopBtn.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
            left.Add(_cmpTopBtn);
            _refreshers.Add(PaintCompareButtons);   // NFHub's open shows the picks kept from the last one

            var counts = new VisualElement();
            Ui.Column(counts);
            Ui.Margin(counts, 20f, 0f, 0f, 0f);
            _count = Th.Text("", 20f, Txt, true);
            _status = Th.Text("", 12f, Dim);
            // 0.10.16: one line - "2027" fell onto a line of its own (the column was squeezed with room to spare)
            _status.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.NoWrap);
            // 0.10.28: "Read again" (the user: read the save's list again without loading the save again) beside the match
            // count, not the status line: the count is short, so the column (and the right group) keeps its width. When
            // the list was read ("read today", "read 11 Sep"), "reading…" and a refusal ("again in 8 s") go in a short capped
            // label after it - the status line keeps its pre-0.10.28 text (at 1,920 px it has about 40 px to spare)
            var countRow = new VisualElement();
            Ui.Row(countRow);
            countRow.Add(_count);
            countRow.Add(BuildReadAgainTop());
            countRow.Add(BuildReadAgainNote());
            counts.Add(countRow);
            counts.Add(_status);
            counts.Add(BuildIntakeNote());   // 0.10.28: the intake radar (HubIntake.cs; the user: a short line in the top bar)
            counts.Add(BuildUpdateNote());   // 0.10.9: what the update check found
            left.Add(counts);

            var right = new VisualElement();
            Ui.Row(right);
            // rows per page (0.9.5): the list scrolls; FM is asked only about the rows on screen
            var rowsLabel = Th.Text("ROWS", 11f, Dim, true);
            Ui.Margin(rowsLabel, 0f, 0f, 6f, 0f);
            right.Add(rowsLabel);
            _pagerParts.Clear();
            _pagerDim = false;
            _pagerParts.Add(rowsLabel);
            _pageSizeBtns.Clear();
            foreach (var size in PageSizes)
            {
                int sz = size;
                var b = Btn(sz.ToString(), () => SetPageSize(sz), 44f, 12f);
                Ui.Margin(b, 0f, 0f, 4f, 0f);
                _pageSizeBtns.Add((sz, b));
                _pagerParts.Add(b);
                right.Add(b);
            }
            _refreshers.Add(PaintPageSizes);
            var gap = new VisualElement();
            gap.style.width = new StyleLength(14f);
            right.Add(gap);
            var prevPage = PageArrow(false);
            right.Add(prevPage);
            _pageLabel = Th.Text("1 / 1", 13f, Txt, true);
            _pageLabel.style.width = new StyleLength(80f);
            _pageLabel.style.unityTextAlign = new StyleEnum<TextAnchor>(TextAnchor.MiddleCenter);
            right.Add(_pageLabel);
            var nextPage = PageArrow(true);
            right.Add(nextPage);
            _pagerParts.Add(prevPage);
            _pagerParts.Add(_pageLabel);
            _pagerParts.Add(nextPage);
            Button look = null;   // Skin / Classic, for the next game start (0.10.0)
            look = Btn(Th.LookButtonText(), () => { Th.ToggleLook(); if (!(look is null)) look.text = Th.LookButtonText(); }, -1f, 11f);
            right.Add(BuildUpdateButton());   // 0.10.9: check GitHub for an update now
            // 1.0.1: Faster Continue on / off (ContinueBoost.cs, config FasterContinue): lit while on
            _fastBtn = Btn(FastText(), ToggleFastContinue, -1f, 11f);
            Ui.Margin(_fastBtn, 16f, 0f, 0f, 0f);
            right.Add(_fastBtn);
            _refreshers.Add(PaintFastContinue);
            Ui.Margin(look, 8f, 0f, 0f, 0f);
            right.Add(look);
            var close = Btn("✕  Close", CloseButton);
            Ui.Margin(close, 16f, 0f, 0f, 0f);
            right.Add(close);
            Th.PageButtonsLike(close);   // Skin: the page squares as tall as × Close (0.10.6)

            bar.Add(left);
            bar.Add(right);
            return bar;
        }

        /// ‹ / ›: a page back / on. Skin: a square with FM's own chevron (Th.PageButton, 0.10.6). Classic: as before.
        static Button PageArrow(bool next)
        {
            var b = Btn(next ? "›" : "‹", () => GoPage(next ? 1 : -1), 34f, 18f);
            Th.PageButton(b, next);
            return b;
        }

        static void StyleInput(TextField f)
        {
            var input = Ui.Q(f, null, "unity-text-input") ?? Ui.Q(f, "unity-text-input", null);
            if (input is null) return;
            Ui.Box(input, Th.Hex("#0D1117"), 4f, Th.Hex("#FFFFFF", 0.28f), 1f);
            input.style.color = new StyleColor(Txt);
            Ui.Pad(input, 8f, 4f);
            Th.Input(input);
        }

        static Button _fastBtn;
        // 1.0.1 (S25): the full words only where the top bar has room for them; short at 1,920 px (about 40 px to spare without
        // this button) and while COMPARE (n) shows. FM shows no tooltips of ours, so the short text is the exception
        const float FastWideFrom = 2000f;
        static string FastText() => (FastHasRoom() ? "FAST CONTINUE: " : "FAST: ") + (ContinueBoost.Enabled ? "ON" : "OFF");

        /// NFHub's own width: FM's screen less where NFHub starts (a skin's side column, PagePlace). Unknown: no room.
        static bool FastHasRoom()
        {
            try
            {
                if (_cmpOpen || _cmpN > 0) return false;   // COMPARE (n) shows
                var main = _tree?.parent;
                return !(main is null) && main.worldBound.width - _tree.style.left.value.value >= FastWideFrom;
            }
            catch { return false; }
        }

        static void ToggleFastContinue()
        {
            try
            {
                bool on = !ContinueBoost.Enabled;
                if (Plugin.FasterContinue != null) Plugin.FasterContinue.Value = on;   // SettingChanged switches ContinueBoost
                else ContinueBoost.SetEnabled(on);
            }
            catch (Exception e) { Log.ErrOnce("NFHub fast continue switch", e); }
            PaintFastContinue();
        }

        static void PaintFastContinue()
        {
            if (_fastBtn is null) return;
            bool on = ContinueBoost.Enabled;
            var t = FastText();
            if (_fastBtn.text != t) _fastBtn.text = t;
            if (Th.Skin) Th.Tab(_fastBtn, on); else PaintChip(_fastBtn, on);
            _fastBtn.tooltip = on ? "Faster Continue is on: FM's frame cap is lifted while it processes. Click to turn it off."
                                  : "Faster Continue is off. Click to turn it on.";
        }

        static readonly List<(int size, Button btn)> _pageSizeBtns = new();

        // 1.0.1 (N2): ROWS and the page arrows are for the list: they do nothing (GoPage, SetPageSize) and look it while a
        // player / staff page, Compare or FILTERS covers it (a page's own ‹ › stay as they are)
        static readonly List<VisualElement> _pagerParts = new();
        static bool _pagerDim;
        static bool ListCovered => DetailOpen || CompareOpen || NoteOpen || FilterPanelOpen;

        /// From Hub.Tick, every frame: the opacity is set only when it changes.
        static void PaintPager()
        {
            bool dim = ListCovered;
            if (dim == _pagerDim) return;
            _pagerDim = dim;
            foreach (var e in _pagerParts) e.style.opacity = new StyleFloat(dim ? 0.4f : 1f);
        }

        static void PaintPageSizes()
        {
            foreach (var (size, btn) in _pageSizeBtns)
                if (!(btn is null)) { if (Th.Skin) Th.Tab(btn, size == PageSize); else PaintChip(btn, size == PageSize); }
        }

        static void PaintModes()
        {
            void Paint(Button b, bool on) { if (b is null) return; if (Th.Skin) Th.Tab(b, on); else PaintChip(b, on); }
            Paint(_modePlayers, ModeOf == 0 && !_noteOpen);   // 1.0.1: NOTE over a list: NOTE is the lit one
            Paint(_modeStaff, ModeOf == 1 && !_noteOpen);
            Paint(_modeClub, ModeOf == 2 && !_noteOpen);
            Paint(_modeList, ModeOf == 3 && !_noteOpen);
            Paint(_modeNote, _noteOpen);
            _paintedNationJob = NationJob;
            if (!(_modeClub is null)) { var t = NationJob ? "NATION" : "CLUB"; if (_modeClub.text != t) _modeClub.text = t; }   // 0.10.19: a national-team manager's list
        }

        // ------------------------------------------------------------ active filters as chips

        static VisualElement BuildChipsRow()
        {
            _chipsRow = new VisualElement();
            _chipsRow.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            _chipsRow.style.flexWrap = new StyleEnum<Wrap>(Wrap.Wrap);
            _chipsRow.style.alignItems = new StyleEnum<Align>(Align.Center);
            _chipsRow.style.minHeight = new StyleLength(30f);
            Ui.Margin(_chipsRow, 0f, 0f, 0f, 6f);
            _chipsHint = Th.Text("No filters  ·  press FILTERS to search by age, ability, nationality, positions, attributes…", 12f, Dim);
            _chipsRow.Add(_chipsHint);
            for (int i = 0; i < ChipPool; i++)
            {
                int ci = i;
                var b = Btn("", () => OnChip(ci), -1f, 12f);
                Ui.Box(b, Th.Hex("#F5C542", 0.14f), 12f, Th.Hex("#F5C542", 0.55f), 1f);
                Th.Chip(b, true);
                Ui.Pad(b, 10f, 3f);
                Ui.Margin(b, 0f, 2f, 6f, 2f);
                b.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
                _chips.Add(b);
                _chipsRow.Add(b);
            }
            _clearAllBtn = Btn("Clear all", ClearAllFilters, -1f, 12f);
            Ui.Margin(_clearAllBtn, 6f, 2f, 0f, 2f);
            _clearAllBtn.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
            Th.Link(_clearAllBtn);
            _chipsRow.Add(_clearAllBtn);
            BuildMyChipsParts(_chipsRow);   // 0.10.28: the note of picks left out or waiting (HubMyPresets.cs; review R2-5: no "Save as preset" link here, D3)
            if (!Th.Skin) return _chipsRow;

            // Skin: the presets on the main screen, right of the active filters
            _chipsRow.style.flexGrow = new StyleFloat(1f);
            _chipsRow.style.flexShrink = new StyleFloat(1f);
            Ui.Margin(_chipsRow, 0f, 0f, 0f, 0f);
            var line = new VisualElement();
            Ui.Row(line, center: false);
            line.style.alignItems = new StyleEnum<Align>(Align.FlexStart);
            Ui.Margin(line, 0f, 2f, 0f, 0f);
            line.Add(_chipsRow);
            var pres = new VisualElement();
            Ui.Row(pres);
            pres.style.flexShrink = new StyleFloat(0f);
            Ui.Margin(pres, 16f, 2f, 0f, 0f);
            var cap = Th.Text("PRESETS", 11f, Dim, true);
            Ui.Margin(cap, 0f, 0f, 8f, 4f);
            pres.Add(cap);
            var pp = PresetRow(PlayerPresets.Where(x => TopPresets.Contains(x.label)).ToArray(), searchable: false);
            pp.style.flexWrap = new StyleEnum<Wrap>(Wrap.NoWrap);
            _playerOnly.Add(pp);
            pres.Add(pp);
            var sp = PresetRow(StaffPresets.Where(x => TopPresets.Contains(x.label)).ToArray(), searchable: false);
            sp.style.flexWrap = new StyleEnum<Wrap>(Wrap.NoWrap);
            _staffOnly.Add(sp);
            pres.Add(sp);
            line.Add(pres);
            return line;
        }

        static void OnChip(int i)
        {
            try
            {
                if (i == _moreChip) { OpenFilterPanel(); return; }
                var a = _chipActions[i];
                if (a == null) return;
                string was = HeadSig();   // 1.0.1 (M3)
                a();
                FiltersChanged("chip");
                HeadChanged(was, "chip");
            }
            catch (Exception e) { Log.Err("NFHub chip", e); }
        }

        /// A filter changed: refresh every control, re-run the query (page 1), redraw the chips.
        static void FiltersChanged(string why)
        {
            MyFiltersChanged();   // 0.10.28: my presets' armed × and last word go
            RefreshAll();
            _dirty = true;
            RebuildChips();
        }

        // 1.0.1 (M3): the head (top bar, presets, chips) stays clickable over a player / staff page and over Compare. A click or
        // a name typed there that changes the list shows the new list, as FILTERS' Done does; before, only the count and
        // the chips moved and the list changed unseen behind the page. (Not in FiltersChanged: FILTERS and the tabs use it too.)
        static int _headLogs;

        /// What the list is made from: the mode, MEN / WOMEN / ALL, the filters and the sort (a preset sets it).
        static string HeadSig() => PanelSig() + "|" + _sort + (_desc ? "d" : "a");

        /// After a click in the head: was = HeadSig() before it. Nothing changed: the page or Compare stays.
        static void HeadChanged(string was, string why)
        {
            if (HeadSig() != was) ShowNewList(why);
        }

        /// Compare and the page in front of the list go. Not while FILTERS is open: DoneFilterPanel decides then (_panelSig).
        static void ShowNewList(string why)
        {
            if (FilterPanelOpen) return;
            CloseCompare(why);
            DropHeldPage();
            if (!DetailOpen) return;
            CloseDetail();
            UpdateStatus();
            if (_headLogs++ < 20) Log.W($"NFHub {why}: the list changed - the new list (the page closed)");
        }

        /// 1.0.1 (M3): the tab's page that still waits for the player list goes too (as JumpTab): it would open over the new list.
        static void DropHeldPage()
        {
            if (!_tabPageHeld || DetailOpen) return;
            _tabPageHeld = false;
            _tabPageWaits = false;
            ShownTab.DetailIdx = -1;
            ShownTab.DetailRef = null;
            PaintTabs();
        }

        static void ClearAllFilters()
        {
            string was = HeadSig();   // 1.0.1 (M3)
            F = NewFilters();
            MyApplied(null);   // review R2-1: no own preset applied any more
            if (_staffMode && _sort is SortKey.Role or SortKey.Training) SetSort(SortKey.CA, true);
            if (!_staffMode && _sort == SortKey.PlayerRole) SetSort(RoleOffSort, true);   // 0.10.23
            if (!_staffMode && _sort == SortKey.Similar) SetSort(RoleOffSort, true);   // 0.10.28: the Similar players target went too
            if (!_staffMode && _sort == SortKey.CaChange) SetSort(RoleOffSort, true);   // 0.10.28: and CA change
            _logQuery = "filters cleared";
            FiltersChanged("clear all");
            HeadChanged(was, "clear all");
        }

        static void RebuildChips()
        {
            MyResolveWaiting();   // 0.10.28: picks that waited for the list are found first, so the presets light on this pass
            PaintPresets();   // a preset stays lit while the filters are still the ones it set
            UpdateTooGoodNote();   // 0.10.28: every query ends here, so a club found after FILTERS opened shows in its note
            PaintBasicsCounts();   // 0.10.29 (BASICS B): each section's "N active · Clear" (steppers only re-query: this is where they show)
            MyAfterChips();   // 0.10.28: the picks' note (chips row, FILTERS) and the open save strip (review R2-5: no chips-row link)
            if (_chipsRow is null) return;
            var list = ActiveFilters();
            _moreChip = -1;
            for (int i = 0; i < ChipPool; i++)
            {
                var b = _chips[i];
                if (i >= list.Count) { b.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None); _chipActions[i] = null; continue; }
                if (i == ChipPool - 1 && list.Count > ChipPool)
                {
                    _moreChip = i;
                    b.text = $"+{list.Count - ChipPool + 1} more…";
                    _chipActions[i] = null;
                }
                else
                {
                    b.text = Th.G(list[i].label + "   ✕");
                    _chipActions[i] = list[i].clear;
                }
                b.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.Flex);
            }
            _clearAllBtn.style.display = new StyleEnum<DisplayStyle>(list.Count > 0 ? DisplayStyle.Flex : DisplayStyle.None);
            _chipsHint.style.display = new StyleEnum<DisplayStyle>(list.Count > 0 ? DisplayStyle.None : DisplayStyle.Flex);
            if (!(_filtersBtn is null)) _filtersBtn.text = list.Count > 0 ? $"FILTERS  ({list.Count})" : "FILTERS";
        }

        static string RangeText(int min, int max, int lo, int hi) =>
            max >= hi ? $"{min}+" : min <= lo ? $"≤ {max}" : $"{min}–{max}";

        static readonly string[] FootNames = { "Any", "Left", "Right", "Either" };   // as the player detail says it
        static readonly int[] ContractChoices = { 0, 6, 12, 18, 24 };                 // months from the in-game date
        static readonly string[] ContractNames = { "Any", "6 months", "1 year", "18 months", "2 years" };
        static Label _contractNote;

        static string ContractName(int months) { int i = Array.IndexOf(ContractChoices, months); return i >= 0 ? ContractNames[i] : months + " months"; }

        /// The contract filter's cut-off date (the in-game date moves it), or what the column shows.
        static void UpdateContractNote()
        {
            if (_contractNote is null) return;
            var t = GameDate.Today;
            _contractNote.text = F.ContractMonths <= 0
                ? "the contract with his club; for a loanee the one with the club that loaned him out (from memory)"
                : !t.HasValue ? "waits for the in-game date"
                : $"ends by {t.Value.AddMonths(F.ContractMonths).ToString("d MMM yyyy", System.Globalization.CultureInfo.InvariantCulture)}. " +
                  "Free agents and contracts without an end date are left out (free agents: Free agents only).";
        }
        static string PosLevel(int min) => min >= 18 ? "natural" : min >= 15 ? "15+" : "10+";

        /// Every active filter of the shown mode: its chip text and how to remove it.
        static List<(string label, Action clear)> ActiveFilters()
        {
            var l = new List<(string, Action)>();
            var f = F;
            if (f.Name.Trim().Length > 0) l.Add(($"Name: {f.Name.Trim()}", () => F.Name = ""));
            // 0.10.28, Similar players: first, so the tab's name starts with it ("Players: Like Haaland, P…")
            if (!_staffMode && f.SimIdx >= 0) l.Add(("Like " + (f.SimName ?? "#" + f.SimIdx) + (_simMissing ? " (not found)" : ""), ClearSimilar));
            if (f.AgeMin > 14 || f.AgeMax < AgeTop) l.Add(("Age " + RangeText(f.AgeMin, f.AgeMax, 14, AgeTop) + (GameDate.Today.HasValue ? "" : " (waits for the in-game date)"), () => { F.AgeMin = 14; F.AgeMax = AgeTop; }));
            if (f.CaMin > 1 || f.CaMax < 200) l.Add(("CA " + RangeText(f.CaMin, f.CaMax, 1, 200), () => { F.CaMin = 1; F.CaMax = 200; }));
            if (f.PaMin > 1 || f.PaMax < 200) l.Add(("PA " + RangeText(f.PaMin, f.PaMax, 1, 200), () => { F.PaMin = 1; F.PaMax = 200; }));
            if (f.GrowthMin > 0) l.Add(($"Growth +{f.GrowthMin}", () => F.GrowthMin = 0));
            if (!_staffMode)
            {
                if (f.ChangeDir != 0) l.Add((ChangeChip(f), ClearChange));   // 0.10.28: Risers / Fallers / CA change shown
                if (f.Pos.Any(x => x))
                    l.Add(("Pos " + string.Join(", ", Enumerable.Range(0, 15).Where(i => f.Pos[i]).Select(i => MemReader.PosNames[i])) + $" ({PosLevel(f.PosMin)})",
                           () => { for (int i = 0; i < 15; i++) F.Pos[i] = false; }));
                if (f.Foot != 0) l.Add(("Foot: " + FootNames[f.Foot], () => F.Foot = 0));
                if (f.UnderMin > 0) l.Add(($"FM underrates +{f.UnderMin}", () => F.UnderMin = 0));
                if (f.FreeAgents && !OneClub) l.Add(("Free agents", () => F.FreeAgents = false));   // CLUB (one club): not applied, so no chip (0.10.19)
                if (f.TooGood && !OneClub) l.Add((TooGoodChip(), () => F.TooGood = false));   // 0.10.28: says the rule in use (HubTooGood.cs); CLUB: not applied, no chip
                if (f.TransferListed) l.Add(("Transfer listed", () => F.TransferListed = false));
                if (f.LoanListed) l.Add(("Listed for loan", () => F.LoanListed = false));
                if (f.Loans == 1) l.Add(("Out on loan", () => F.Loans = 0));   // 0.10.17
                if (f.Loans == 2) l.Add(("No players out on loan", () => F.Loans = 0));
                if (f.Newgens) l.Add(("Newgens", () => F.Newgens = false));   // 0.10.22
                if (f.Intake) l.Add((IntakeChip(), () => F.Intake = false));   // 0.10.28: New youth since <date> (HubIntake.cs)
                if (f.RolePhase >= 0)   // 0.10.23
                    l.Add(("Role: " + RoleLabel(f.RolePhase == 0, f.RoleBit) + (f.RolePhase == 1 ? " (out of possession)" : "") + (f.RoleMin > 0 ? $" {f.RoleMin}+" : "")
                           + (RoleTablesOff ? " (off on this FM version)" : ""), ClearPlayerRole));
                if (f.PersLabels.Count > 0)
                    l.Add(("Personality: " + (f.PersLabels.Count <= 3 ? string.Join(", ", PersOrder(f.PersLabels)) : $"{f.PersLabels.Count} labels"), () => F.PersLabels.Clear()));
                if (f.ContractMonths > 0)
                    l.Add(($"Contract ends {(Th.Skin ? "within" : "≤")} {ContractName(f.ContractMonths)}" + (GameDate.Today.HasValue ? "" : " (waits for the in-game date)"), () => F.ContractMonths = 0));
                if (OneClub) { }   // CLUB (one club): leagues and clubs aren't applied (picked in NATION, 0.10.19), so no chips
                else if (f.Clubs.Count > 0 && f.Clubs.Count <= 3)
                    foreach (var id in f.Clubs.ToList())
                    {
                        int cid = id;
                        l.Add((MemReader.ClubById(cid)?.Short ?? $"club #{cid}", () => F.Clubs.Remove(cid)));
                    }
                else if (f.Clubs.Count > 3) l.Add(($"{f.Clubs.Count} clubs", () => F.Clubs.Clear()));
                if (OneClub) { }
                else if (f.Leagues.Count > 0 && f.Leagues.Count <= 3)
                    foreach (var id in f.Leagues.ToList())
                    {
                        int lid = id;
                        l.Add((MemReader.LeagueById(lid)?.Short ?? $"league #{lid}", () => F.Leagues.Remove(lid)));
                    }
                else if (f.Leagues.Count > 3) l.Add(($"{f.Leagues.Count} leagues", () => F.Leagues.Clear()));
            }
            else
            {
                if (f.Role != Staff.Role.Any)
                    l.Add(((f.JobMatch ? "Job: " : "Rated as: ") + Staff.RoleName(f.Role), () => { F.Role = Staff.Role.Any; FixStaffSort(); }));
                if (f.Train != Staff.Train.None)   // 0.10.23: TRAINING ROLES
                    l.Add(("Training: " + Staff.TrainName(f.Train) + (f.TrainMinHalves > 0 ? ", " + (f.TrainMinHalves / 2.0).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + "+ stars" : ""),
                        () => { F.Train = Staff.Train.None; F.TrainMinHalves = 0; FixStaffSort(); }));
            }
            if (f.Nations.Count > 0 && f.Nations.Count <= 3)
                foreach (var id in f.Nations.ToList())
                {
                    int nid = id;
                    l.Add((MemReader.NationById(nid)?.Name ?? $"nation #{nid}", () => F.Nations.Remove(nid)));
                }
            else if (f.Nations.Count > 3) l.Add(($"{f.Nations.Count} nations", () => F.Nations.Clear()));
            var keys = _staffMode ? f.StaffAttrKey : f.AttrKey;
            var mins = _staffMode ? f.StaffAttrMin : f.AttrMin;
            for (int j = 0; j < AttrSlots; j++)
            {
                if (keys[j] == null || mins[j] <= 0) continue;
                int sj = j;
                l.Add((AttrName(keys[j]) + (!_staffMode && LowerIsBetter(keys[j]) ? $" ≤ {mins[j]}" : $" {mins[j]}+") + (SlotAtPa(f, j) ? " at PA" : ""),
                       () => ClearSlot(sj)));
            }
            return l;
        }

        /// The active filters in one line, for the log.
        static string DescribeFilters()
        {
            var l = ActiveFilters();
            return l.Count == 0 ? "no filters" : string.Join(" | ", l.Select(x => x.label));
        }

        static string AttrName(string key) => _staffMode && Staff.ByKey.TryGetValue(key, out var a) ? a.Label : Pretty(key);

        // ------------------------------------------------------------ the big filter screen

        static void ToggleFilterPanel() { if (_panelOpen) DoneFilterPanel(); else OpenFilterPanel(); }

        static bool _panelOverPage;    // 0.10.20 check: the screen was opened over a player / staff page (it stays open under it)
        static string _panelSig;       // the mode, MEN / WOMEN / ALL and filters when it opened (PanelSig)

        static string PanelSig() => ModeOf + "|" + Gender + "|" + FilterSig(F);

        /// The user closes the filter screen (Done, FILTERS, Esc). Opened over a page: nothing changed - the page again;
        /// something changed - the new list (the page goes, as a FILTERS click always closed it before 0.10.20). Every
        /// other close (a tab switch, NFHub's Close, FM's NFHUB button) is CloseFilterPanel: the page stays.
        static void DoneFilterPanel()
        {
            // the top bar's name box: Esc typed in it puts back the text it had when it got the focus (this frame or the
            // next, after Tick's poll copied the typed text). Focus off it first, then its text now: the decision is made on
            // the text that stays, not on one Unity is about to throw away
            if (!(_name is null))
            {
                if (HasFocus(_name)) { try { _name.Blur(); } catch (Exception e) { Log.ErrOnce("NFHub name box blur", e); } }
                var v = _name.value ?? "";
                if (v != F.Name) { F.Name = v; _dirty = true; }
            }
            bool back = DetailOpen && PanelSig() == _panelSig;   // 1.0.1 (M3): also a page that came back under the screen (it waited for the list)
            bool changed = PanelSig() != _panelSig;
            CloseFilterPanel();
            if (changed) DropHeldPage();   // 1.0.1 (M3)
            if (!DetailOpen) return;
            if (back) { Log.W("NFHub filters closed, nothing changed: back to the page"); return; }
            CloseDetail();
            UpdateStatus();
            Log.W("NFHub filters closed with a change: the new list (the page closed)");
        }

        static void OpenFilterPanel()
        {
            CloseCompare("filters");   // 0.10.28: one overlay at a time
            if (_filterPanel is null) return;
            // 0.10.20 check: the page stays, under the screen (a tab with a page kept losing it to FILTERS). Already open
            // (the "+N more" chip): the state it opened with stays the one Done compares with
            if (!_panelOpen) { _panelOverPage = DetailOpen; _panelSig = PanelSig(); }
            if (!_panelOpen) _basicsQOpen = -1;   // 0.10.29 (BASICS B): every open starts with BASICS' "?" notes closed (RefreshAll paints them)
            RefreshTree();
            if (F.RolePhase >= 0) _rolePhaseShown = F.RolePhase;   // 0.10.23: the picker opens at the picked role's phase
            _panelOpen = true;
            _layoutSince = -1f;   // 0.10.29 (BASICS B): the width line waits for this open's layout (FiltersLayoutCheck)
            Th.SheetPaint(_body, false);   // Skin: the screen is desk with its own sheets; the tabs above it on the desk too
            _filterPanel.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.Flex);
            _filterPanel.BringToFront();
            RefreshAll();
            ApplyFilterSearch();
            UpdateStatus();
            try { _filterSearch?.Focus(); } catch { }
            Log.W("NFHub filters opened" + (_panelOverPage ? $" (over the page of {_detail?.Name ?? _sdetail?.Name})" : ""));
        }

        static void CloseFilterPanel()
        {
            MyPanelClosed();   // 0.10.28: the save strip closes and lets go of the typing
            _panelOpen = false;
            if (!(_filterPanel is null)) _filterPanel.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
            Th.SheetPaint(_body, true);
        }

        /// From Hub.Tick: the search box narrows the screen as the user types.
        static void FilterPanelTick()
        {
            if (!_panelOpen || _filterSearch is null) return;
            // the index may publish (or refresh) while the screen is open
            if (!ReferenceEquals(MemReader.Nations, _treeNations) || !ReferenceEquals(MemReader.Clubs, _treeClubs)) RefreshTree();
            MyPresetsTick();   // 0.10.28: the save strip follows the typed name; an unanswered "Delete?" goes back
            FiltersLayoutCheck();   // 0.10.29 (BASICS B): one log line per mode with the columns' widths, once laid out
            var v = _filterSearch.value ?? "";
            if (v == _filterSearchSeen) return;
            _filterSearchSeen = v;
            ApplyFilterSearch();
        }

        static void ApplyFilterSearch()
        {
            string q = Fold((_filterSearch?.value ?? "").Trim());
            void Show(VisualElement e, bool on) => e.style.display = new StyleEnum<DisplayStyle>(on ? DisplayStyle.Flex : DisplayStyle.None);
            foreach (var (e, keys) in _searchRows) Show(e, q.Length == 0 || keys.Contains(q));
            foreach (var (e, keys) in _catalogRows) Show(e, q.Length == 0 || keys.Contains(q));
            foreach (var (head, chipKeys) in _roleHeads) Show(head, q.Length == 0 || chipKeys.Any(k => k.Contains(q)));
            ShowRolePhases();   // 0.10.23: the role picker's in / out of possession blocks (not in _searchRows)
            PaintMyPresets();   // 0.10.28: MY PRESETS (not in _searchRows: empty cells of the pool would show)
            ShowBasicsSections(q);   // 0.10.29 (BASICS B): a section sheet hides while FIND shows none of its rows (after the rows and MY PRESETS)
            RefreshTree();   // nations, leagues and clubs that match FIND
        }

        static VisualElement BuildFilterPanel()
        {
            var p = new VisualElement { name = "nfhub-filters" };
            Ui.Absolute(p, left: 0f, top: 0f, right: 0f, bottom: 0f);
            Ui.Column(p);
            Ui.Box(p, Th.Hex("#10151C", 0.995f), 8f, Th.Hex("#F5C542", 0.35f), 1f);
            if (Th.Skin) { Ui.Box(p, Th.Desk, 0f); Th.DeskUnder(p); }
            Ui.Pad(p, 16f, 14f);
            p.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);

            // search + count + buttons
            var head = new VisualElement();
            Ui.Row(head);
            head.style.justifyContent = new StyleEnum<Justify>(Justify.SpaceBetween);
            Ui.Margin(head, 0f, 0f, 0f, 12f);
            var left = new VisualElement();
            Ui.Row(left);
            var find = Th.Text("FIND", 13f, Gold, true);
            Ui.Margin(find, 0f, 0f, 10f, 0f);
            left.Add(find);
            _filterSearch = new TextField { name = "nfhub-filter-search" };
            _filterSearch.style.width = new StyleLength(420f);
            _filterSearch.style.fontSize = new StyleLength(15f);
            _filterSearch.style.color = new StyleColor(Txt);
            StyleInput(_filterSearch);
            left.Add(_filterSearch);
            var hint = Th.Text("an attribute, a nation, a position, a role, a preset…  (\"pace\", \"fra\", \"dc\", \"winger\", \"wonder\")", 12f, Dim);
            Ui.Margin(hint, 12f, 0f, 0f, 0f);
            left.Add(hint);
            var right = new VisualElement();
            Ui.Row(right);
            _panelCount = Th.Text("", 18f, Txt, true);
            Ui.Margin(_panelCount, 0f, 0f, 14f, 0f);
            right.Add(_panelCount);
            right.Add(BuildMyHeadButton());   // 0.10.28: opens the save strip under the head (HubMyPresets.cs)
            right.Add(Btn("Reset all", ClearAllFilters, -1f, 13f));
            var done = Btn("Done", DoneFilterPanel, 90f, 14f);
            Ui.Box(done, Th.Hex("#F5C542", 0.25f), 4f, Th.Hex("#F5C542", 0.85f), 1f);
            done.style.color = new StyleColor(Gold);
            Th.PrimaryButton(done);
            Ui.Margin(done, 8f, 0f, 0f, 0f);
            right.Add(done);
            head.Add(left);
            head.Add(right);
            p.Add(head);
            p.Add(BuildMyPanelNotes());   // 0.10.28: the picks' note and the last save's word, outside the columns' scroll
            p.Add(BuildSaveStrip());      // 0.10.28: SAVE AS PRESET, hidden until opened

            var cols = new VisualElement();
            Ui.Row(cols, center: false);
            cols.style.flexGrow = new StyleFloat(1f);
            cols.style.alignItems = new StyleEnum<Align>(Align.Stretch);
            _filterColsRow = cols;   // 0.10.29 (BASICS B): the width line's "room"
            cols.Add(BuildBasicsColumn());
            cols.Add(BuildPositionsColumn());
            cols.Add(BuildRoleColumn());
            cols.Add(BuildTrainColumn());   // 0.10.23: TRAINING ROLES (staff), between ROLE and NATIONALITY (the user's spot)
            cols.Add(BuildPlaceColumn());   // nationality, league and club in one tree (0.9.6)
            cols.Add(BuildAttributesColumn());
            p.Add(cols);
            return p;
        }

        static VisualElement FilterColumn(string title, float width, bool grow = false)
        {
            var c = new VisualElement();
            Ui.Column(c);
            c.style.width = new StyleLength(width);
            if (grow) { c.style.flexGrow = new StyleFloat(1f); c.style.flexBasis = new StyleLength(0f); c.style.minWidth = new StyleLength(width); c.style.width = StyleKeyword.Auto; }
            else c.style.flexShrink = new StyleFloat(0f);
            if (Th.Skin) Th.Sheet(c);
            else Ui.Box(c, Th.Hex("#161B22"), 8f, Th.Hex("#FFFFFF", 0.08f), 1f);
            Ui.Pad(c, 14f, 12f);
            Ui.Margin(c, 0f, 0f, 12f, 0f);
            c.Add(Th.Text(title, 14f, Gold, true));
            _filterCols.Add((title, c));   // 0.10.29 (BASICS B): for the one-time width line (FiltersLayoutCheck, HubBasics.cs)
            return c;
        }

        static T Searchable<T>(T e, string keys) where T : VisualElement
        {
            _searchRows.Add((e, Fold(keys)));
            return e;
        }

        /// 0.10.29 (BASICS B): compact = BASICS' look - the 116px label column and the compact stepper (Stepper); the row is
        /// returned open, so a caller can put a short tail and a "?" after the stepper.
        static VisualElement LabeledStepper(string label, Func<int> get, Action<int> set, int step, int min, int max, float labelWidth = 130f, bool compact = false)
        {
            var row = new VisualElement();
            Ui.Row(row);
            if (compact) Ui.Margin(row, 0f, BasicsRowGap, 0f, 0f);
            else Ui.Margin(row, 0f, 3f, 0f, 3f);
            var l = Th.Text(label, 13f, Txt);
            l.style.width = new StyleLength(compact ? BasicsLabelW : labelWidth);
            if (compact) l.style.flexShrink = new StyleFloat(0f);
            row.Add(l);
            row.Add(Stepper(get, set, step, min, max, null, compact));
            return row;
        }

        /// fill (0.10.23): the buttons share the row evenly (chipWidth is the least each gets) and wrap only when even that
        /// doesn't fit - for a short row that has to stay on one line in a narrow column ("Stars at least").
        static VisualElement LabeledChoices(string label, string[] options, Func<int> get, Action<int> set, float chipWidth = -1f, bool fill = false)
        {
            var box = new VisualElement();
            Ui.Column(box);
            Ui.Margin(box, 0f, 6f, 0f, 3f);
            box.Add(Th.Text(label, 13f, Txt));
            var row = new VisualElement();
            row.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            row.style.flexWrap = new StyleEnum<Wrap>(Wrap.Wrap);
            Ui.Margin(row, 0f, 4f, 0f, 0f);
            for (int i = 0; i < options.Length; i++)
            {
                int oi = i;
                Button chip = null;
                chip = Btn(options[i], () => { set(oi); FiltersChanged(label); }, fill ? -1f : chipWidth, 12f);
                Ui.Margin(chip, 0f, 0f, i == options.Length - 1 && fill ? 0f : 4f, 4f);
                if (fill)
                {
                    chip.style.flexGrow = new StyleFloat(1f);
                    chip.style.flexShrink = new StyleFloat(0f);
                    chip.style.flexBasis = new StyleLength(chipWidth);
                    chip.style.paddingLeft = new StyleLength(2f);
                    chip.style.paddingRight = new StyleLength(2f);
                }
                _refreshers.Add(() => PaintChip(chip, get() == oi));
                row.Add(chip);
            }
            box.Add(row);
            return box;
        }

        // ---- column 1: basics + presets

        /// 0.10.18: quick minimum buttons under CA and PA
        static readonly int[] AbilityQuick = { 100, 120, 140, 160, 180 };

        /// 0.10.29 (BASICS B, the user's pick "B - New style"): five section sheets in one scroll - AGE · ABILITY, CA CHANGE ·
        /// YOUTH, CLUB · CONTRACT, PERSONALITY (players and CLUB) and PRESETS (HubBasics.cs builds the sheets and their rows).
        /// Every filter, note, FIND key and mode rule is the one from before; only the layout and the look changed. Mode
        /// decides a wrapper, FIND the element in it, a "?" the note in that: never two of them on one element.
        static VisualElement BuildBasicsColumn()
        {
            var col = FilterColumn("BASICS", 388f);
            // the mockup's paper: 10px sides (FilterColumn's 14 left the sheets' bodies about 330px with FM's scroll bar shown;
            // the range rows, quick bars and paired ticks need the room)
            col.style.paddingLeft = new StyleLength(10f);
            col.style.paddingRight = new StyleLength(10f);
            // scrolls when the screen is too short for everything (0.9.6 moved free agents and contract here)
            var basicsScroll = new ScrollView(ScrollViewMode.Vertical);
            basicsScroll.style.flexGrow = new StyleFloat(1f);
            Th.Scroll(basicsScroll);   // Skin: FM's thin scroll bar
            col.Add(basicsScroll);
            var c = basicsScroll.contentContainer;
            c.Add(BuildBasicsAge());
            // 0.10.28, Risers and fallers (HubRisers.cs) and 0.10.22 Newgens only / 0.10.28 New youth (HubIntake.cs)
            c.Add(BasicsModeWrap(_playerOnly, BuildBasicsChange()));
            // club and contract (players; moved here in 0.9.6 - nation, league and club picks are in the tree)
            c.Add(BasicsModeWrap(_playerOnly, BuildBasicsClub()));
            c.Add(BasicsModeWrap(_playerOnly, BuildPersonalitySection()));   // 0.9.22
            c.Add(BuildBasicsPresets());
            _refreshers.Add(PaintBasicsQs);       // the "?" notes (all closed until one is clicked)
            _refreshers.Add(PaintBasicsCounts);   // each section's "N active · Clear" (RebuildChips too)
            return col;
        }

        static readonly (string label, Action apply)[] PlayerPresets =
        {
            ("Wonderkids", () => { F.AgeMax = 21; F.PaMin = 160; SetSort(SortKey.PA, true); }),
            // 0.10.22: the best young players FM made in the save, by true PA (no PA floor: early in a save there are few)
            ("Young newgens", () => { F.Newgens = true; F.AgeMax = 21; SetSort(SortKey.PA, true); }),
            // 0.10.28, the intake radar (HubIntake.cs): newgens of 16 or younger (1.0.1, M1) FM made since last month's reading, best PA first; the top bar's
            // note opens it as a tab (FILTERS only, like the Risers presets; in CLUB the club's own)
            (IntakePreset, () => { F.Intake = true; SetSort(SortKey.PA, true); }),
            ("Hidden gems", () => { F.AgeMax = 23; F.CaMax = 130; F.PaMin = 150; SetSort(SortKey.Growth, true); }),
            ("Best now", () => { F.CaMin = 165; SetSort(SortKey.CA, true); }),
            // 0.10.28: players better than the club that owns them (HubTooGood.cs: CA at least your club's level at a weaker
            // club; with no club of yours 15+ above his own club's), best first; on the Skin main screen too (the user's choice)
            ("Too good for club", () => { F.TooGood = true; SetSort(SortKey.CA, true); }),
            ("FM underrates", () => { F.UnderMin = 15; F.PaMin = 130; SetSort(SortKey.PA, true); }),
            ("Two-footed", () => { F.Foot = 3; F.CaMin = 120; SetSort(SortKey.CA, true); }),
            ("Contract ending", () => { F.ContractMonths = 12; F.CaMin = 120; SetSort(SortKey.CA, true); }),
            ("Transfer listed", () => { F.TransferListed = true; MemReader.RefreshListedIfOlderThan(15); SetSort(SortKey.CA, true); }),
            ("Loan listed", () => { F.LoanListed = true; MemReader.RefreshListedIfOlderThan(15); SetSort(SortKey.CA, true); }),
            // 0.9.22: personality matters most while a player still develops
            ("Pro youngsters", () => { F.AgeMax = 23; F.PaMin = 140; foreach (var x in PersGroups[0].labels) F.PersLabels.Add(x); SetSort(SortKey.PA, true); }),
            // 0.9.22: the hidden attributes FILTERS → ATTRIBUTES already offers, in one click
            ("Reliable", () => { SetAttr(0, "Consistency", 15); SetAttr(1, "ImportantMatches", 15); SetAttr(2, "InjuryProneness", 8); F.CaMin = 120; SetSort(SortKey.CA, true); }),
            // 0.10.28, Risers and fallers (FILTERS only, the user's choice): CA up / down since NFHub's earlier reading of this
            // save, biggest change first; in CLUB the club's own players
            ("Risers", () => { F.ChangeDir = 2; F.ChangeMin = 1; SetSort(SortKey.CaChange, true); }),
            ("Fallers", () => { F.ChangeDir = 3; F.ChangeMin = 1; SetSort(SortKey.CaChange, false); }),
            ("Young risers", () => { F.ChangeDir = 2; F.AgeMax = 21; SetSort(SortKey.CaChange, true); }),
            ("Fading veterans", () => { F.ChangeDir = 3; F.AgeMin = 29; F.CaMin = 120; SetSort(SortKey.CaChange, false); }),
            ("Reset", () => SetSort(SortKey.PA, true)),
        };

        static readonly (string label, Action apply)[] StaffPresets =
        {
            ("Best managers", () => { F.Role = Staff.Role.Manager; SetSort(SortKey.Role, true); }),
            ("Top coaches", () => { F.Role = Staff.Role.Coach; SetSort(SortKey.Role, true); }),
            ("Top scouts", () => { F.Role = Staff.Role.Scout; SetSort(SortKey.Role, true); }),
            ("Young talents", () => { F.AgeMax = 40; F.PaMin = 150; SetSort(SortKey.PA, true); }),
            ("Reset", () => SetSort(SortKey.CA, true)),
        };

        /// Skin: the presets shown on the main screen too (the rest stay in FILTERS).
        static readonly string[] TopPresets = { "Wonderkids", "Young newgens", "Best now", "Too good for club", "Contract ending", "Transfer listed", "Pro youngsters", "Reliable",
                                                "Best managers", "Top coaches", "Top scouts", "Young talents" };

        /// A preset's attribute slot (players): key with its minimum (its maximum for "lower is better" ones).
        static void SetAttr(int slot, string key, int value) { F.AttrKey[slot] = key; F.AttrMin[slot] = value; F.AttrPa[slot] = false; }

        // ---- personality (0.9.22)

        /// The labels NFHub works out (Personality.Label), in groups. The last group only newgens get (PlayerInfo.Newgen,
        /// 0.10.22); it stays last: Pro youngsters reads PersGroups[0].
        static readonly (string group, string[] labels)[] PersGroups =
        {
            ("Driven · professional", new[] { "Model Citizen", "Model Professional", "Professional", "Perfectionist", "Resolute", "Driven", "Determined", "Iron Willed", "Resilient" }),
            ("Leaders", new[] { "Born Leader", "Charismatic Leader", "Leader" }),
            ("Others", new[] { "Fairly Professional", "Fairly Determined", "Fairly Ambitious", "Fairly Loyal", "Fairly Sporting", "Spirited", "Light-Hearted", "Jovial",
                               "Very Ambitious", "Ambitious", "Very Loyal", "Loyal", "Honest", "Sporting", "Balanced" }),
            // 0.10.22: FM gives these only to newgens (Personality.Label with newgen = true), in its rule order
            ("Newgens only", new[] { "Temperamental", "Slack", "Casual", "Mercenary", "Fickle", "Unambitious", "Unsporting", "Realist",
                                     "Easily Discouraged", "Low Determination", "Spineless", "Low Self-Belief" }),
        };

        /// Picked labels in the panel's order (for the chip text).
        static IEnumerable<string> PersOrder(HashSet<string> picked) =>
            PersGroups.SelectMany(g => g.labels).Where(picked.Contains).Concat(picked.Where(x => !PersGroups.Any(g => g.labels.Contains(x))));

        /// BASICS' PERSONALITY section (players; 0.10.29, BASICS B: a section sheet with "N active · Clear", one short lead
        /// with the whole note behind its "?", captions in small caps, smaller chips).
        static VisualElement BuildPersonalitySection()
        {
            var sec = BasicsSheet("PERSONALITY", () => _staffMode ? 0 : F.PersLabels.Count, () => F.PersLabels.Clear());
            var box = sec.Body;
            var note = BasicsNote("FM's personality label, worked out by NFHub from the hidden values (FM shows it only once a player is scouted). " +
                                  "Pick one or more; none = any. Minimums for Professionalism, Ambition...: ATTRIBUTES → Personality.");
            box.Add(Searchable(LeadWithNote("FM's label, worked out from hidden values; none = any.", note), "personality character label hidden professionalism ambition"));
            foreach (var (group, labels) in PersGroups)
            {
                var head = BasicsCaption(group.ToUpperInvariant());   // the FIND keys below keep the group's own spelling
                box.Add(head);
                var keys = new List<string>();
                var row = new VisualElement();
                row.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
                row.style.flexWrap = new StyleEnum<Wrap>(Wrap.Wrap);
                foreach (var label in labels)
                {
                    string lb = label;
                    Button chip = null;
                    chip = Btn(lb, () => { if (!F.PersLabels.Remove(lb)) F.PersLabels.Add(lb); FiltersChanged("personality"); }, -1f, 12f);
                    BasicsChip(chip);
                    _refreshers.Add(() => PaintChip(chip, F.PersLabels.Contains(lb)));
                    string k = "personality " + lb + " " + group;
                    keys.Add(Fold(k));
                    row.Add(Searchable(chip, k));
                }
                _roleHeads.Add((head, keys));   // the group's caption shows while FIND matches one of its labels
                box.Add(row);
            }
            var ng = BasicsHint("Only newgens (N) get the Newgens only labels, so picking one lists newgens.");
            Ui.Margin(ng, 0f, 1f, 0f, 0f);
            box.Add(Searchable(ng, "personality newgen regen slack casual temperamental"));
            return EndBasicsSheet(sec);
        }

        /// compact (0.10.29, BASICS B): BASICS' smaller chips (font 12, 6 x 1 padding, 3px apart); the main screen's row
        /// (TopPresets) keeps the default look.
        static VisualElement PresetRow((string label, Action apply)[] presets, bool searchable = true, bool compact = false)
        {
            var box = new VisualElement();
            box.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            box.style.flexWrap = new StyleEnum<Wrap>(Wrap.Wrap);
            foreach (var (label, apply) in presets)
            {
                var a = apply;
                string lb = label;
                bool lights = label != "Reset";   // Reset only clears: nothing to stay lit for
                var b = Btn(label, () =>
                {
                    F = NewFilters();
                    MyApplied(null);   // review R2-1: a built-in replaces the own preset applied before
                    a();
                    if (lights) _presetSig[lb] = FilterSig(F);
                    _logQuery = "preset " + lb;
                    FiltersChanged("preset");
                    ShowNewList("preset");   // 1.0.1 (M3): clickable over a page; the lit one too - the list goes to page 1 anyway
                });
                if (compact) BasicsChip(b);   // 0.10.29 (BASICS B)
                else Ui.Margin(b, 0f, 0f, 6f, 6f);
                _presets.Add((b, lb));
                if (lb == "Too good for club")   // 0.10.28: not applied in CLUB (one club), so not offered there, like Free agents only
                {
                    var wrap = new VisualElement();   // mode decides the wrapper, FIND the button (FILTERS' copy)
                    wrap.Add(searchable ? Searchable(b, "preset " + label) : b);
                    _notClub.Add(wrap);
                    box.Add(wrap);
                    continue;
                }
                box.Add(searchable ? Searchable(b, "preset " + label) : b);   // the main screen's copies don't hide with FIND
            }
            return box;
        }

        static readonly List<(Button btn, string label)> _presets = new();
        static readonly Dictionary<string, string> _presetSig = new();   // by name: the filters a preset set when clicked last (both copies light)

        /// Gold for the preset whose filters are the shown mode's filters now; plain once any filter is changed.
        static void PaintPresets()
        {
            string now = null;
            foreach (var (b, label) in _presets)
            {
                if (b is null) continue;
                bool on = false;
                if (_presetSig.TryGetValue(label, out var sig)) { now ??= FilterSig(F); on = sig == now; }
                PaintChip(b, on);
            }
            PaintMyPresets();   // 0.10.28: and the user's own (lit by their own keys, HubMyPresets.cs)
        }

        /// Every filter value (not the sort), to compare two filter states.
        static string FilterSig(Filters f)
        {
            var s = new System.Text.StringBuilder();
            s.Append(f.Name).Append('|').Append(f.AgeMin).Append(',').Append(f.AgeMax).Append(',').Append(f.CaMin).Append(',').Append(f.CaMax)
             .Append(',').Append(f.PaMin).Append(',').Append(f.PaMax).Append(',').Append(f.GrowthMin).Append(',').Append(f.FreeAgents)
             .Append(',').Append(f.PosMin).Append(',').Append(f.Foot).Append(',').Append(f.UnderMin).Append(',').Append(f.ContractMonths)
             .Append(',').Append(f.Role).Append(',').Append(f.JobMatch).Append(',').Append(f.LoanListed).Append(',').Append(f.TransferListed).Append(',').Append(f.Loans).Append(',').Append(f.Newgens)
             .Append(',').Append(f.RolePhase >= 0 ? $"{f.RolePhase}.{f.RoleBit}.{f.RoleMin}" : "-")   // 0.10.23: no role = no trace
             .Append(',').Append(f.Train != Staff.Train.None ? $"{f.Train}.{f.TrainMinHalves}" : "-")   // 0.10.23: TRAINING ROLES
             .Append(',').Append(f.SimIdx >= 0 ? $"{f.SimIdx}.{f.SimUid}.{f.SimPos}" : "-")   // 0.10.28: Similar players' target (none = no trace)
             .Append(',').Append(f.ChangeDir != 0 ? $"{f.ChangeDir}.{f.ChangeMin}" : "-")   // 0.10.28: CA change (off = no trace)
             .Append(',').Append(f.TooGood ? "T" : "-")   // 0.10.28: Too good for club - the rule only, never a club or a CA
             .Append(f.Intake ? ",I" : "").Append('|');   // 0.10.28: New youth (the intake radar) - the rule only; off = no trace
            foreach (var x in f.PersLabels.OrderBy(x => x, StringComparer.Ordinal)) s.Append(x).Append(',');
            s.Append('|');
            foreach (var x in f.Nations.OrderBy(x => x)) s.Append(x).Append(',');
            s.Append('|');
            foreach (var x in f.Clubs.OrderBy(x => x)) s.Append(x).Append(',');
            s.Append('|');
            foreach (var x in f.Leagues.OrderBy(x => x)) s.Append(x).Append(',');
            s.Append('|');
            foreach (var x in f.Pos) s.Append(x ? '1' : '0');
            for (int j = 0; j < f.AttrKey.Length; j++) s.Append('|').Append(f.AttrKey[j]).Append(':').Append(f.AttrMin[j]).Append(f.AttrKey[j] != null && f.AttrPa[j] ? "p" : "");   // 1.0.1: at PA (now = no trace)
            for (int j = 0; j < f.StaffAttrKey.Length; j++) s.Append('|').Append(f.StaffAttrKey[j]).Append(':').Append(f.StaffAttrMin[j]);
            return s.ToString();
        }

        // ---- column 2: positions (players) or role (staff)

        static readonly string[][] PitchRows =
        {
            new[] { "ST" }, new[] { "AML", "AMC", "AMR" }, new[] { "ML", "MC", "MR" },
            new[] { "WBL", "DM", "WBR" }, new[] { "DL", "DC", "DR" }, new[] { "SW", "GK" },
        };

        static readonly Dictionary<string, string> PosWords = new()
        {
            ["GK"] = "goalkeeper keeper", ["SW"] = "sweeper libero", ["DL"] = "left back fullback defender", ["DC"] = "centre back center back defender",
            ["DR"] = "right back fullback defender", ["DM"] = "defensive midfielder holding", ["ML"] = "left midfielder wide", ["MC"] = "central midfielder centre",
            ["MR"] = "right midfielder wide", ["AML"] = "left winger attacking", ["AMC"] = "attacking midfielder playmaker number 10",
            ["AMR"] = "right winger attacking", ["ST"] = "striker forward centre forward", ["WBL"] = "left wing back wingback", ["WBR"] = "right wing back wingback",
        };

        static VisualElement BuildPositionsColumn()
        {
            var col = FilterColumn("POSITIONS", 450f);   // 0.10.23: wide enough for the role lines (user's pick, 11 Dec)
            col.style.flexShrink = new StyleFloat(1f);    // a narrower screen: back to the old 330 before ATTRIBUTES runs off it
            col.style.minWidth = new StyleLength(330f);
            _playerOnly.Add(col);
            // 0.10.23: scrolls when the screen is too short for the pitch and the role list (as BASICS)
            var posScroll = new ScrollView(ScrollViewMode.Vertical);
            posScroll.style.flexGrow = new StyleFloat(1f);
            Th.Scroll(posScroll);   // Skin: FM's thin scroll bar
            col.Add(posScroll);
            var c = posScroll.contentContainer;
            c.Add(Th.Text("pick one or more: a player matches if he can play any of them", 11f, Dim));
            var pitch = new VisualElement();
            Ui.Column(pitch);
            Ui.Margin(pitch, 0f, 10f, 0f, 6f);
            Th.Box(pitch, Th.Hex("#1F6F3F", 0.18f), 6f, Th.Hex("#4CD68A", 0.25f), 1f);
            Ui.Pad(pitch, 6f, 8f);
            foreach (var line in PitchRows)
            {
                var row = new VisualElement();
                Ui.Row(row);
                row.style.justifyContent = new StyleEnum<Justify>(Justify.Center);
                foreach (var name in line)
                {
                    int pi = Array.IndexOf(MemReader.PosNames, name);
                    if (pi < 0) continue;
                    Button chip = null;
                    chip = Btn(name, () => { F.Pos[pi] = !F.Pos[pi]; FiltersChanged("position"); }, 64f, 13f);
                    Ui.Margin(chip, 4f, 3f, 4f, 3f);
                    _refreshers.Add(() => PaintChip(chip, F.Pos[pi]));
                    row.Add(Searchable(chip, "position " + name + " " + (PosWords.TryGetValue(name, out var w) ? w : "")));
                }
                pitch.Add(row);
            }
            c.Add(pitch);
            c.Add(Searchable(LabeledChoices("Rating needed for a position", new[] { "Natural 18+", "Accomplished 15+", "Any 10+" },
                () => F.PosMin >= 18 ? 0 : F.PosMin >= 15 ? 1 : 2, v => F.PosMin = v == 0 ? 18 : v == 1 ? 15 : 10), "position rating natural accomplished level"));
            var clear = Btn("Clear positions", () => { for (int i = 0; i < 15; i++) F.Pos[i] = false; FiltersChanged("positions cleared"); }, -1f, 12f);
            Ui.Margin(clear, 0f, 8f, 0f, 0f);
            c.Add(clear);
            BuildRoleSearch(c);   // 0.10.23: players by tactic role (HubRoleSearch)
            return col;
        }

        static VisualElement BuildRoleColumn()
        {
            var c = FilterColumn("ROLE", 365f);   // two 148px chips + margins + a scroller
            _staffOnly.Add(c);
            var note = Th.Text("pick a job: the list is sorted by how good each person is at it (NFHub's own rating; 20 = the best qualified person in the game)", 11f, Dim);
            note.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.Normal);
            c.Add(note);
            Button only = null;
            only = Btn("Only people in this job", () => { F.JobMatch = !F.JobMatch; FiltersChanged("job match"); }, -1f, 12f);
            Ui.Margin(only, 0f, 6f, 0f, 2f);
            _refreshers.Add(() => PaintChip(only, F.JobMatch));
            c.Add(Searchable(only, "only job match same current head coach manager sign"));
            var onlyNote = Th.Text("on: a head coach isn't listed as a coach (as the manager you can't sign him as one); free agents count with the job they want", 10f, Dim);
            onlyNote.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.Normal);
            c.Add(onlyNote);
            var scroll = new ScrollView(ScrollViewMode.Vertical);   // 21 jobs: scrolls on small screens
            scroll.style.flexGrow = new StyleFloat(1f);
            Th.Scroll(scroll);   // Skin: FM's thin scroll bar
            c.Add(scroll);
            foreach (var group in Staff.RoleGroups)
            {
                var head = Th.Text(group.ToUpperInvariant(), 11f, Dim, true);
                Ui.Margin(head, 0f, 8f, 0f, 4f);
                var roles = new VisualElement();
                roles.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
                roles.style.flexWrap = new StyleEnum<Wrap>(Wrap.Wrap);
                var groupChips = new List<string>();
                foreach (var def in Staff.RoleDefs.Where(d => d.Group == group))
                {
                    var rl = def.Role;
                    Button chip = null;
                    chip = Btn(def.Label, () =>
                    {
                        F.Role = F.Role == rl ? Staff.Role.Any : rl;
                        if (F.Role != Staff.Role.Any) SetSort(SortKey.Role, true);
                        else FixStaffSort();
                        FiltersChanged("role");
                    }, 148f, 12f);
                    Ui.Margin(chip, 0f, 0f, 6f, 6f);
                    _refreshers.Add(() => PaintChip(chip, F.Role == rl));
                    string keys = Fold("role job " + def.Label + " " + group + " " + Staff.AliasesOf(def.Role));
                    _searchRows.Add((chip, keys));
                    groupChips.Add(keys);
                    roles.Add(chip);
                }
                // the group title follows its jobs: shown while any of them matches FIND
                _roleHeads.Add((head, groupChips));
                scroll.contentContainer.Add(head);
                scroll.contentContainer.Add(roles);
            }
            var board = Th.Text("Board members (president, owner, chairperson, director) are left out: they can't be signed.", 11f, Dim);
            board.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.Normal);
            Ui.Margin(board, 0f, 10f, 0f, 0f);
            c.Add(board);
            return c;
        }

        // ---- TRAINING ROLES (0.10.23, staff): FM27's nine training categories (Training > Coach Assignments). A pick sorts the
        // list by NFHub's rating for it, best first, with NFHub's stars in the last column; with a job picked too the job
        // stays a filter ("Only people in this job"). The last of the two picked decides the sort (FixStaffSort when one goes).

        static Label _trainTrains;   // what the picked category trains (FM's tooltip)

        static VisualElement BuildTrainColumn()
        {
            var c = FilterColumn("TRAINING ROLES", 280f);
            c.style.flexShrink = new StyleFloat(1f);   // gives way before ATTRIBUTES runs off a narrow screen: down to one
            c.style.minWidth = new StyleLength(140f);   // button a line (116 + margin), so staff fits where it fit before
            _staffOnly.Add(c);
            var note = Th.Text("pick a training: coaches best first, with FM's stars for it as NFHub works them out (a coach given only that training; FM gives fewer to a coach with more) and the 1-20 number behind them", 11f, Dim);
            note.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.Normal);
            c.Add(note);
            var scroll = new ScrollView(ScrollViewMode.Vertical);
            scroll.style.flexGrow = new StyleFloat(1f);
            Th.Scroll(scroll);   // Skin: FM's thin scroll bar
            c.Add(scroll);
            foreach (var group in Staff.TrainGroups)
            {
                var head = Th.Text(group.ToUpperInvariant(), 11f, Dim, true);
                Ui.Margin(head, 0f, 8f, 0f, 4f);
                var chips = new VisualElement();
                chips.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
                chips.style.flexWrap = new StyleEnum<Wrap>(Wrap.Wrap);
                var groupKeys = new List<string>();
                foreach (var def in Staff.TrainDefs.Where(d => d.Group == group))
                {
                    var t = def.T;
                    string label = group == "Other" ? def.Label : def.Label.Substring(group.Length + 1);   // "Tactical" under ATTACKING
                    Button chip = null;
                    chip = Btn(label, () =>
                    {
                        F.Train = F.Train == t ? Staff.Train.None : t;
                        if (F.Train != Staff.Train.None) SetSort(SortKey.Training, true);
                        else { F.TrainMinHalves = 0; FixStaffSort(); }   // as the chip-row x: unpick leaves no star floor behind
                        _logQuery = "training " + (F.Train == Staff.Train.None ? "off" : Staff.TrainName(F.Train));
                        FiltersChanged("training");
                    }, 116f, 12f);
                    Ui.Margin(chip, 0f, 0f, 6f, 6f);
                    _refreshers.Add(() => PaintChip(chip, F.Train == t));
                    string keys = Fold("training role category coach coaching assignment " + def.Label + " " + def.Fm + " " + def.Short + " "
                                       + def.Short.Replace("Tec", "Tech") + " " + def.Trains);
                    _searchRows.Add((chip, keys));
                    groupKeys.Add(keys);
                    chips.Add(chip);
                }
                _roleHeads.Add((head, groupKeys));   // the group title follows its buttons in FIND
                scroll.contentContainer.Add(head);
                scroll.contentContainer.Add(chips);
            }
            _trainTrains = Th.Text("", 11f, Dim);
            _trainTrains.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.Normal);
            Ui.Margin(_trainTrains, 0f, 6f, 0f, 0f);
            _refreshers.Add(() =>
            {
                var d = Staff.TrainDefOf(F.Train);
                _trainTrains.text = d == null ? "" : $"{d.Fm} trains {d.Trains}.";
                _trainTrains.style.display = new StyleEnum<DisplayStyle>(d == null ? DisplayStyle.None : DisplayStyle.Flex);
            });
            scroll.contentContainer.Add(_trainTrains);
            scroll.contentContainer.Add(Searchable(LabeledChoices("Stars at least (with a training picked)", new[] { "Any", "3", "3.5", "4", "4.5", "5" },
                () => F.TrainMinHalves <= 0 ? 0 : Math.Max(1, Math.Min(5, F.TrainMinHalves - 5)), v => F.TrainMinHalves = v == 0 ? 0 : v + 5, 30f, true),
                "training stars at least minimum coach"));
            return c;
        }

        /// A job or training pick went: a sort by the one that went moves to the pick still there, else to CA.
        static void FixStaffSort()
        {
            if (_sort == SortKey.Training && F.Train == Staff.Train.None)
                SetSort(F.Role != Staff.Role.Any ? SortKey.Role : SortKey.CA, true);
            else if (_sort == SortKey.Role && F.Role == Staff.Role.Any)
                SetSort(F.Train != Staff.Train.None ? SortKey.Training : SortKey.CA, true);
        }

        // ---- column 3: NATIONALITY · LEAGUE · CLUB (0.9.6) - one tree instead of the nation and club lists.
        // At every level the name filters and the ▸ arrow opens the next level: a nation's name = players of that
        // nationality, its ▸ = the leagues its country plays in this save; a league's name = every player at its
        // clubs, its ▸ = its clubs; a club's name = that club. FIND narrows it to the matching nations, leagues and
        // clubs. Staff: nations only (staff have no club in memory).
        // Rows are a pool (built as needed, each calling by index), so no delegates are made per refresh.

        enum TreeKind { Nation, League, Club, Note }
        sealed class TreeItem { public TreeKind Kind; public int Id, Depth, Count; public string Text, Sub; public bool CanOpen, Open, Picked; }
        sealed class TreeRow { public VisualElement Box; public Button Arrow, Main; public Label Name, Sub, Count; public TreeItem Item; }
        static readonly List<TreeRow> _treeRows = new();
        static readonly List<TreeItem> _treeItems = new();
        static readonly HashSet<int> _openNations = new(), _openLeagues = new();
        static VisualElement _treeBox;
        static Label _treeHead;
        static NationInfo[] _treeNations;   // the index the tree was drawn from (FilterPanelTick redraws when it changes)
        static ClubInfo[] _treeClubs;
        const int TreeMaxRows = 900, TreeLeagueMatches = 40, TreeClubMatches = 60;

        static VisualElement BuildPlaceColumn()
        {
            var c = FilterColumn("NATIONALITY", 320f, grow: true);
            _treeHead = Th.Text("", 11f, Dim);
            _treeHead.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.Normal);
            c.Add(_treeHead);
            var clear = Btn("Any (clear picks)", () => { F.Nations.Clear(); F.Leagues.Clear(); F.Clubs.Clear(); FiltersChanged("places cleared"); }, -1f, 12f);
            Ui.Margin(clear, 0f, 6f, 0f, 6f);
            c.Add(clear);
            var scroll = new ScrollView(ScrollViewMode.Vertical);
            scroll.style.flexGrow = new StyleFloat(1f);
            Th.Scroll(scroll);   // Skin: FM's thin scroll bar
            c.Add(scroll);
            _treeBox = scroll.contentContainer;
            _refreshers.Add(RefreshTree);
            return c;
        }

        /// The leagues this save plays: this season's start within 400 days before / 200 days after the in-game date
        /// (or, before the date is read, the latest season start of any league). Others keep old or no dates.
        static bool LeagueLoaded(LeagueInfo l, System.DateTime? reference)
        {
            var s = l?.Start;
            return s.HasValue && reference.HasValue && s.Value >= reference.Value.AddDays(-400) && s.Value <= reference.Value.AddDays(200);
        }

        /// A nation's loaded leagues, strongest first (keyed by the country's nation id).
        static Dictionary<int, List<LeagueInfo>> LoadedLeaguesByNation()
        {
            var res = new Dictionary<int, List<LeagueInfo>>();
            var leagues = MemReader.Leagues;
            if (leagues == null) return res;
            var reference = GameDate.Today ?? MemReader.LatestSeasonStart;
            foreach (var l in leagues)   // strongest first already
            {
                if (l.Nation < 0 || !LeagueLoaded(l, reference)) continue;
                if (!res.TryGetValue(l.Nation, out var list)) res[l.Nation] = list = new List<LeagueInfo>();
                list.Add(l);
            }
            return res;
        }

        /// The tree follows MEN / WOMEN / ALL, but for LIST (1.0.1): it can hold both, and has no such switch.
        static bool TreeGenderOk(bool female) => _listMode || GenderOk(female);

        static void BuildTreeItems()
        {
            _treeItems.Clear();
            var nations = MemReader.Nations;
            if (nations == null) return;
            bool players = !_staffMode, places = players && !OneClub;   // CLUB: nations only (one club already); NATION (0.10.19): leagues and clubs too
            var leaguesOf = places ? LoadedLeaguesByNation() : new Dictionary<int, List<LeagueInfo>>();
            // MEN / WOMEN / ALL (0.10.8): only the leagues and clubs of the chosen kind (a nation without any can't open)
            foreach (var key in leaguesOf.Keys.ToList())
            {
                leaguesOf[key].RemoveAll(l => !TreeGenderOk(l.Female));
                if (leaguesOf[key].Count == 0) leaguesOf.Remove(key);
            }
            string q = Fold((_filterSearch?.value ?? "").Trim());
            bool Full() => _treeItems.Count >= TreeMaxRows;
            void Note(string t) { if (!Full()) _treeItems.Add(new TreeItem { Kind = TreeKind.Note, Text = t }); }
            void AddClub(ClubInfo c, int depth, bool withLeague)
            {
                if (c == null || Full() || !TreeGenderOk(c.Female)) return;
                _treeItems.Add(new TreeItem
                {
                    Kind = TreeKind.Club, Id = c.Id, Depth = depth, Count = c.Players, Picked = F.Clubs.Contains(c.Id),
                    Text = c.Short == c.Name ? c.Name : $"{c.Short}   ·   {c.Name}",
                    Sub = withLeague ? MemReader.LeagueById(c.League)?.Short ?? MemReader.NationById(c.Country)?.Name ?? "" : "",
                });
            }
            void AddLeague(LeagueInfo l, int depth, bool withNation)
            {
                if (Full() || !TreeGenderOk(l.Female)) return;
                bool open = _openLeagues.Contains(l.Id);
                _treeItems.Add(new TreeItem
                {
                    Kind = TreeKind.League, Id = l.Id, Depth = depth, Count = l.Players, Picked = F.Leagues.Contains(l.Id),
                    Text = l.Short, Sub = withNation ? MemReader.NationById(l.Nation)?.Name ?? "" : "", CanOpen = l.Clubs.Length > 0, Open = open,
                });
                if (open)
                {
                    foreach (var id in l.Clubs) AddClub(MemReader.ClubById(id), depth + 1, false);
                    if (l.OtherTeamPlayers > 0 && !Full())   // B sides of clubs from other leagues (Jong Ajax in the Eerste Divisie)
                        _treeItems.Add(new TreeItem { Kind = TreeKind.Note, Depth = depth + 1, Text = $"+ {l.OtherTeamPlayers:N0} players of other clubs' B teams (in the league pick)" });
                }
            }
            void AddNation(NationInfo n, int depth)
            {
                if (Full()) return;
                leaguesOf.TryGetValue(n.Id, out var ls);
                bool canOpen = ls != null && ls.Count > 0, open = canOpen && _openNations.Contains(n.Id);
                _treeItems.Add(new TreeItem
                {
                    Kind = TreeKind.Nation, Id = n.Id, Depth = depth, Count = players ? n.Players : n.Staff, Picked = F.Nations.Contains(n.Id),
                    Text = n.Name, CanOpen = canOpen, Open = open,
                });
                if (open) foreach (var l in ls) AddLeague(l, depth + 1, false);
            }
            int Of(NationInfo n) => players ? n.Players : n.Staff;
            if (q.Length == 0)
            {
                // most people of the shown mode first; a nation with nobody (of this mode) only if picked or with a league
                foreach (var n in nations.OrderByDescending(Of).ThenBy(n => n.Name))
                    if (Of(n) > 0 || F.Nations.Contains(n.Id) || leaguesOf.ContainsKey(n.Id)) AddNation(n, 0);
            }
            else
            {
                var ns = nations.Where(n => n.Search.Contains(q)).OrderByDescending(Of).ThenBy(n => n.Name).ToList();
                if (ns.Count > 0) { Note("NATIONS"); foreach (var n in ns) AddNation(n, 0); }
                if (places)
                {
                    var ls = (MemReader.Leagues ?? Array.Empty<LeagueInfo>()).Where(l => l.Search.Contains(q) && leaguesOf.TryGetValue(l.Nation, out var nl) && nl.Contains(l))
                        .Take(TreeLeagueMatches).ToList();
                    if (ls.Count > 0) { Note("LEAGUES"); foreach (var l in ls) AddLeague(l, 0, true); }
                    // strongest first; 1.0.1 (S8): MEN / WOMEN before the cut (the other gender's clubs filled the places)
                    var cs = (MemReader.Clubs ?? Array.Empty<ClubInfo>()).Where(c => c.Search.Contains(q) && TreeGenderOk(c.Female)).Take(TreeClubMatches).ToList();
                    if (cs.Count > 0) { Note("CLUBS"); foreach (var c in cs) AddClub(c, 0, true); }
                }
                if (_treeItems.Count == 0) Note("nothing matches FIND");
            }
            if (Full()) _treeItems.Add(new TreeItem { Kind = TreeKind.Note, Text = Th.Skin ? "… more: close some (−) or type in FIND" : "… more: close some ▾ or type in FIND" });
        }

        /// Pool rows: indent, ▸/▾ arrow, then the name button (name, a grey note, the count).
        static void EnsureTreeRows(int n)
        {
            if (_treeBox is null) return;
            while (_treeRows.Count < n)
            {
                int ri = _treeRows.Count;
                var box = new VisualElement();
                Ui.Row(box);
                Ui.Margin(box, 0f, 0f, 0f, 3f);
                var arrow = Btn("", () => TreeArrow(ri), 28f, 12f);
                Ui.Pad(arrow, 0f, 3f);
                Ui.Margin(arrow, 0f, 0f, 4f, 0f);
                arrow.style.unityTextAlign = new StyleEnum<TextAnchor>(TextAnchor.MiddleCenter);
                var main = Btn("", () => TreePick(ri), -1f, 13f);
                Ui.Row(main);
                main.style.flexGrow = new StyleFloat(1f);
                main.style.justifyContent = new StyleEnum<Justify>(Justify.SpaceBetween);
                Ui.Margin(main, 0f, 0f, 0f, 0f);
                var left = new VisualElement();
                Ui.Row(left);
                left.style.flexShrink = new StyleFloat(1f);
                left.style.overflow = new StyleEnum<Overflow>(Overflow.Hidden);
                var name = Th.Text("", 13f, Txt);
                var sub = Th.Text("", 11f, Dim);
                Ui.Margin(sub, 8f, 0f, 0f, 0f);
                left.Add(name);
                left.Add(sub);
                var count = Th.Text("", 11f, Dim);
                Ui.Margin(count, 8f, 0f, 0f, 0f);
                main.Add(left);
                main.Add(count);
                box.Add(arrow);
                box.Add(main);
                _treeBox.Add(box);
                _treeRows.Add(new TreeRow { Box = box, Arrow = arrow, Main = main, Name = name, Sub = sub, Count = count });
            }
        }

        /// Rebuilds the tree's items (FIND, mode, picks, open arrows, the index) and repaints the pool.
        static void RefreshTree()
        {
            if (_treeBox is null) return;
            _treeNations = MemReader.Nations;
            _treeClubs = MemReader.Clubs;
            BuildTreeItems();
            int shown = Math.Min(_treeItems.Count, TreeMaxRows + 1);
            EnsureTreeRows(shown);
            void Show(VisualElement e, bool on) => e.style.display = new StyleEnum<DisplayStyle>(on ? DisplayStyle.Flex : DisplayStyle.None);
            for (int i = 0; i < _treeRows.Count; i++)
            {
                var r = _treeRows[i];
                var it = i < shown ? _treeItems[i] : null;
                r.Item = it;
                Show(r.Box, it != null);
                if (it == null) continue;
                r.Box.style.marginLeft = new StyleLength(it.Depth * 20f);
                bool note = it.Kind == TreeKind.Note;
                r.Arrow.text = it.CanOpen ? Th.G(it.Open ? "▾" : "▸") : "";
                r.Arrow.style.visibility = new StyleEnum<Visibility>(it.CanOpen ? Visibility.Visible : Visibility.Hidden);
                Show(r.Arrow, !note || it.Depth > 0);   // an indented note keeps the (hidden) arrow slot, so it lines up under its league
                r.Name.text = Th.G(it.Text ?? "");
                r.Name.style.color = new StyleColor(note ? Gold : Txt);
                r.Name.style.fontSize = new StyleLength(note ? 11f : it.Kind == TreeKind.Club ? 12f : 13f);
                r.Sub.text = it.Sub ?? "";
                r.Count.text = note ? "" : it.Count.ToString("N0");
                if (note) Ui.Box(r.Main, Color.clear, 0f);
                else PaintChip(r.Main, it.Picked);
            }
            if (!(_treeHead is null))
            {
                var f = F;
                int picks = f.Nations.Count + (_staffMode || OneClub ? 0 : f.Leagues.Count + f.Clubs.Count);
                _treeHead.text = Th.G(MemReader.Nations == null ? "waiting for the game database…"
                    : _staffMode || OneClub ? (f.Nations.Count > 0 ? $"{f.Nations.Count} picked  ·  click again to remove" : "click a nation to filter by nationality")
                    : picks > 0 ? $"{f.Nations.Count} nation(s), {f.Leagues.Count} league(s), {f.Clubs.Count} club(s) picked  ·  click again to remove"
                    : "a name filters (nation = nationality, league = its clubs' players, club); ▸ opens the leagues this save plays, then their clubs");
            }
        }

        static void TreeArrow(int ri)
        {
            try
            {
                if (ri < 0 || ri >= _treeRows.Count) return;
                var it = _treeRows[ri].Item;
                if (it == null || !it.CanOpen) return;
                var set = it.Kind == TreeKind.Nation ? _openNations : it.Kind == TreeKind.League ? _openLeagues : null;
                if (set == null) return;
                if (!set.Remove(it.Id)) set.Add(it.Id);
                RefreshTree();
            }
            catch (Exception e) { Log.Err("NFHub tree arrow", e); }
        }

        static void TreePick(int ri)
        {
            try
            {
                if (ri < 0 || ri >= _treeRows.Count) return;
                var it = _treeRows[ri].Item;
                if (it == null) return;
                switch (it.Kind)
                {
                    case TreeKind.Nation:
                        if (!F.Nations.Remove(it.Id)) F.Nations.Add(it.Id);
                        FiltersChanged("nation");
                        break;
                    case TreeKind.League:
                        if (!F.Leagues.Remove(it.Id))
                        {
                            F.Leagues.Add(it.Id);
                            F.FreeAgents = false;
                            // the whole league now: separate picks of its own clubs would add nothing
                            var lg = MemReader.LeagueById(it.Id);
                            if (lg != null) foreach (var cid in lg.Clubs) F.Clubs.Remove(cid);
                        }
                        FiltersChanged("league");
                        break;
                    case TreeKind.Club:
                        if (!F.Clubs.Remove(it.Id))
                        {
                            F.Clubs.Add(it.Id);
                            F.FreeAgents = false;
                            // a club inside a picked league narrows to that club (league OR club would change nothing)
                            var club = MemReader.ClubById(it.Id);
                            if (club != null && club.League >= 0) F.Leagues.Remove(club.League);
                        }
                        FiltersChanged("club");
                        break;
                }
            }
            catch (Exception e) { Log.Err("NFHub tree pick", e); }
        }

        // ---- column 4: attributes

        /// FM's attribute groups for the player catalogue (54 = every attribute in memory).
        static readonly (string group, string[] keys)[] PlayerAttrGroups =
        {
            ("Technical", new[] { "Corners", "Crossing", "Dribbling", "Finishing", "FirstTouch", "FreeKicks", "Heading", "LongShots", "LongThrows", "Marking", "Passing", "PenaltyTaking", "Tackling", "Technique" }),
            ("Mental", new[] { "Aggression", "Anticipation", "Bravery", "Composure", "Concentration", "Decisions", "Determination", "Flair", "Leadership", "Movement", "Positioning", "Teamwork", "Vision", "WorkRate" }),
            ("Physical", new[] { "Acceleration", "Agility", "Balance", "JumpingReach", "NaturalFitness", "Pace", "Stamina", "Strength" }),
            ("Goalkeeping", new[] { "AerialReach", "CommandOfArea", "Communication", "Eccentricity", "Handling", "Kicking", "OneOnOnes", "Reflexes", "RushingOut", "TendencyToPunch", "Throwing" }),
            ("Hidden", new[] { "Consistency", "Dirtiness", "ImportantMatches", "InjuryProneness", "Versatility" }),
            ("Feet", new[] { "LeftFoot", "RightFoot" }),
            // 0.9.22: the 8 hidden personality values (person +0x70, 1-20; Controversy: lower is better)
            ("Personality", Personality.Names),
        };

        static VisualElement BuildAttributesColumn()
        {
            var c = FilterColumn("ATTRIBUTES", 440f);
            c.Add(Th.Text("your filters (up to 6) - a minimum on FM's 1-20 scale", 11f, Dim));
            var what = Th.Text("CA = the value now  ·  PA = what the player could reach (an estimate)", 11f, Dim);   // 1.0.1
            _playerOnly.Add(what);
            c.Add(what);
            for (int j = 0; j < AttrSlots; j++) c.Add(AttrSlot(j));
            _attrNote = Th.Text("", 11f, Th.Hex("#F0A04B"));
            c.Add(_attrNote);
            _refreshers.Add(() => _attrNote.text = "");   // a warning is about the click that made it; any change clears it
            c.Add(Heading("ADD AN ATTRIBUTE  (click; type in FIND to narrow)"));
            var scroll = new ScrollView(ScrollViewMode.Vertical);
            scroll.style.flexGrow = new StyleFloat(1f);
            Th.Scroll(scroll);   // Skin: FM's thin scroll bar
            c.Add(scroll);
            var body = scroll.contentContainer;

            var players = new VisualElement();
            Ui.Column(players);
            _playerOnly.Add(players);
            foreach (var (group, keys) in PlayerAttrGroups)
                foreach (var key in keys)
                    players.Add(CatalogItem(key, Pretty(key), group));
            body.Add(players);

            var staff = new VisualElement();
            Ui.Column(staff);
            _staffOnly.Add(staff);
            foreach (var a in Staff.Attrs)
                staff.Add(CatalogItem(a.Key, a.Label, a.Group));
            body.Add(staff);
            return c;
        }

        static VisualElement CatalogItem(string key, string label, string group)
        {
            var b = Btn("", () => AddAttr(key), -1f, 13f);
            Ui.Row(b);
            b.style.justifyContent = new StyleEnum<Justify>(Justify.SpaceBetween);
            Ui.Margin(b, 0f, 0f, 0f, 3f);
            b.Add(Th.Text("+  " + label + (LowerIsBetter(key) ? "  (lower is better)" : ""), 13f, Txt));
            b.Add(Th.Text(group, 11f, Dim));
            _catalogRows.Add((b, Fold(label + " " + key + " " + group + " attribute")));
            return b;
        }

        static VisualElement AttrSlot(int j)
        {
            var row = new VisualElement();
            Ui.Row(row);
            row.style.height = new StyleLength(30f);
            Ui.Margin(row, 0f, 3f, 0f, 0f);
            var name = Th.Text("", 13f, Txt, true);
            name.style.width = new StyleLength(AttrNameW);
            name.style.flexShrink = new StyleFloat(0f);
            row.Add(name);
            // 1.0.1 (the user drew "CA or PA" here): does the minimum count now or at his PA? For players' attributes that grow
            var when = new VisualElement();
            Ui.Row(when, center: false);
            when.style.alignItems = new StyleEnum<Align>(Align.Stretch);   // as ChoiceBar's joined buttons
            when.style.width = new StyleLength(AttrWhenW);
            when.style.flexShrink = new StyleFloat(0f);
            Ui.Margin(when, 0f, 0f, AttrWhenGap, 0f);
            var sides = new Button[2];
            for (int i = 0; i < 2; i++)
            {
                bool pa = i == 1;
                sides[i] = Btn(pa ? "PA" : "CA", () => SetSlotAtPa(j, pa), -1f, 12f);
                JoinedButton(sides[i], -1f, ChoiceBarH);
                when.Add(sides[i]);
            }
            PaintJoined(sides, -1, true);
            row.Add(when);
            var stepper = Stepper(() => SlotMins[j], v => SlotMins[j] = v, 1, 1, 20);
            row.Add(stepper);
            var remove = Btn("✕", () => { ClearSlot(j); FiltersChanged("attribute removed"); }, 30f, 12f);
            Ui.Margin(remove, 8f, 0f, 0f, 0f);
            row.Add(remove);
            _refreshers.Add(() =>
            {
                string k = SlotKeys[j];
                bool on = k != null;
                name.text = on ? AttrName(k) + (!_staffMode && LowerIsBetter(k) ? "  (at most)" : "") : "—";
                name.style.color = new StyleColor(on ? Txt : Dim);
                bool grows = on && !_staffMode && Model.Grows(k);
                when.style.display = new StyleEnum<DisplayStyle>(grows ? DisplayStyle.Flex : DisplayStyle.None);
                name.style.width = new StyleLength(grows ? AttrNameW - AttrWhenW - AttrWhenGap : AttrNameW);   // the − / + stay in line
                if (grows) PaintJoined(sides, F.AttrPa[j] ? 1 : 0, true);
                stepper.style.display = new StyleEnum<DisplayStyle>(on ? DisplayStyle.Flex : DisplayStyle.None);
                remove.style.display = new StyleEnum<DisplayStyle>(on ? DisplayStyle.Flex : DisplayStyle.None);
            });
            return row;
        }

        const float AttrNameW = 220f, AttrWhenW = 76f, AttrWhenGap = 12f;

        /// 1.0.1: slot j's minimum counts at his PA (players, an attribute that grows).
        static bool SlotAtPa(Filters f, int j) => !_staffMode && f.AttrPa[j] && Model.Grows(f.AttrKey[j]);

        static void SetSlotAtPa(int j, bool pa)
        {
            try { F.AttrPa[j] = pa; FiltersChanged(pa ? "attribute at PA" : "attribute now"); }
            catch (Exception e) { Log.ErrOnce("NFHub attribute CA / PA", e); }
        }

        static void ClearSlot(int j)
        {
            SlotKeys[j] = null;
            SlotMins[j] = 0;
            if (!_staffMode) F.AttrPa[j] = false;
        }

        static string[] SlotKeys => _staffMode ? F.StaffAttrKey : F.AttrKey;
        static int[] SlotMins => _staffMode ? F.StaffAttrMin : F.AttrMin;

        static void AddAttr(string key)
        {
            try
            {
                var keys = SlotKeys;
                if (Array.IndexOf(keys, key) >= 0) { _attrNote.text = $"{AttrName(key)} is already in your filters."; return; }
                int free = Array.IndexOf(keys, null);
                if (free < 0) { _attrNote.text = Th.G("All 6 slots are used - remove one first (✕)."); return; }
                keys[free] = key;
                SlotMins[free] = !_staffMode && LowerIsBetter(key) ? 8 : 12;
                if (!_staffMode) F.AttrPa[free] = false;   // now, until the user says PA
                _attrNote.text = "";
                FiltersChanged("attribute added");
            }
            catch (Exception e) { Log.Err("NFHub add attribute", e); }
        }
    }
}
