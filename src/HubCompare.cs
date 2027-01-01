using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;

namespace FM27CAPA
{
    /// 0.10.28, Compare: up to 3 players side by side, true values from memory only. The picks are global across tabs and
    /// kept by Index + Uid (never the object: a new list read makes new PlayerInfo objects); the first one is the reference
    /// the others are compared with (Similar players puts its target there when Compare is empty).
    ///
    /// An overlay over the list or the page (built once, like the filter screen): the list or page under it is never
    /// touched, so closing it needs nothing restored. No FM request of its own: FM's value is the one a row or the page
    /// already got (CachedValueText / NoteValue). No role numbers: the page shows FM's own for players FM rates itself, and
    /// Compare can't tell which those are without asking FM (CmpRoleRowOn; a dim note points to the pages).
    static partial class Hub
    {
        const int CmpMax = 3;
        static readonly int[] _cmpIdx = { -1, -1, -1 }, _cmpUid = new int[CmpMax];   // the picks, slot 1 first
        static readonly string[] _cmpName = new string[CmpMax];                       // their names, for the log of a lost pick
        static int _cmpN;              // how many slots are in use
        static bool _cmpOpen;          // the Compare overlay is shown
        static int _cmpLogs, _cmpOpenLogs, _cmpCloseLogs, _cmpLostLogs;

        static VisualElement _cmpPanel;
        static Button _cmpTopBtn;
        static PlayerInfo[] _cmpAllSeen;      // the player list the picks were last found in
        static System.DateTime? _cmpDate;     // the in-game date the overlay was drawn at (ages, growth)
        static float _cmpNextPoll;
        static (bool team, int own, int ver, bool shown) _cmpRoleSig;   // what the "As <role>" numbers were worked out with

        // the overlay's widths: the caption column, each player's column, a value box in it
        const float CmpCapW = 190f, CmpSlotW = 250f, CmpCellW = 64f, CmpRowH = 21f;
        /// Skin CA / PA rows: as tall as the list's rows (RowH 28) plus 2, so the value bar sits under the number, not
        /// through it; the number is lifted by CmpNumLift. CmpMarkW: the best box's edge (an outline only: no fill).
        const float CmpNumRowH = 30f, CmpNumLift = 4f, CmpMarkW = 2f;
        /// The heads and the rows: one block this wide, in the middle of the screen (the user: "make them in the middle").
        const float CmpBlockW = CmpCapW + CmpMax * CmpSlotW;
        /// Room right of the rows for the scroll bar (Skin: FM's 8 px; Classic: Unity's ~13 px), so heads and rows share a left edge.
        const float CmpBarRoom = 16f;

        public static bool CompareOpen => _cmpOpen;

        /// One player's column head (built once): photo, name, NEWGEN, age and foot, best positions, club, loan, nation,
        /// contract, value, Open page / Remove.
        sealed class CmpHead
        {
            public Image Img;
            public Label Initials, PhotoNote, Name, Ng, Info, Best, Club, Loan, Nation, Contract, Value;
            public VisualElement Btns;
        }

        enum CmpKind { CA, PA, FmPa, Growth, Like, Role, BestIn, Attr, Pers, CaChange }   // CaChange: 0.10.28, Risers and fallers

        /// One row (built once): its caption and a value box per player.
        sealed class CmpRow
        {
            public CmpKind Kind;
            public int A = -1;          // Attr: the MemReader.AttrOrder index; Pers: the Personality.Names index
            public bool Marks = true;   // the best value(s) get a box
            public bool Lower;          // lower is better (Injury Proneness, Dirtiness, Controversy)
            public bool Plain;          // the value in ink, not in the attribute colours (style or lower-is-better)
            public VisualElement Row;
            public Label Cap;
            public readonly VisualElement[] Box = new VisualElement[CmpMax];
            public readonly Label[] Val = new Label[CmpMax];
            public readonly VisualElement[] Bar = new VisualElement[CmpMax];
        }

        static readonly CmpHead[] _cmpHeads = new CmpHead[CmpMax];
        static readonly List<CmpRow> _cmpRows = new();
        static readonly List<VisualElement> _cmpGk = new();   // the GOALKEEPING heading and rows (shown with a keeper only)
        static CmpRow _cmpLikeRow, _cmpRoleRow, _cmpChgRow;   // _cmpChgRow: 0.10.28, "CA change since <month>"
        static Label _cmpRoleNote;

        // what the last render showed, for the log (Unknown: none)
        static readonly int[] _cmpLikeShown = new int[CmpMax], _cmpRoleShown = new int[CmpMax], _cmpBestShown = new int[CmpMax];
        static int _cmpKeyCount, _cmpValuesKnown;
        static string _cmpRoleCap, _cmpLikeName;

        // ------------------------------------------------------------ the picks

        /// A pick into the next free slot. False: no player, he is in already, or all 3 slots are in use.
        static bool AddCompare(PlayerInfo p, string why)
        {
            if (p == null) return false;
            // the picks so far against the list read now first: a pick made on this list is never "found again" in it
            if (!ReferenceEquals(MemReader.All, _cmpAllSeen)) CmpResolve();
            if (_cmpN >= CmpMax || CmpSlotOf(p) >= 0) return false;
            _cmpIdx[_cmpN] = p.Index;
            _cmpUid[_cmpN] = p.Uid;
            _cmpName[_cmpN] = CmpName(p);
            _cmpN++;
            if (_cmpLogs++ < 100)
                Log.W($"NFHub compare: added {CmpName(p)} (index {p.Index}), {_cmpN} of {CmpMax}");
            PaintCompareButtons();   // the top bar's COMPARE (n) (Similar players adds and then switches tabs)
            return true;
        }

        static string CmpName(PlayerInfo p) => string.IsNullOrEmpty(p?.Name) ? "#" + (p?.Index ?? -1) : p.Name;

        /// His slot (0-2), or -1 when he isn't picked.
        static int CmpSlotOf(PlayerInfo p)
        {
            if (p == null) return -1;
            for (int i = 0; i < _cmpN; i++) if (_cmpIdx[i] == p.Index && SamePerson(p.Uid, _cmpUid[i])) return i;
            return -1;
        }

        /// Slot i's player in the list read now; null when it is empty or he isn't in it.
        static PlayerInfo CmpPlayer(int i)
        {
            if (i < 0 || i >= _cmpN) return null;
            var p = MemReader.ByIndex(_cmpIdx[i]);
            return p != null && p.Rec != null && SamePerson(p.Uid, _cmpUid[i]) ? p : null;
        }

        /// Slot i goes; the ones after it move left (the first one is always the reference).
        static void RemoveCompareAt(int i)
        {
            if (i < 0 || i >= _cmpN) return;
            string name = _cmpName[i];
            for (int k = i; k < _cmpN - 1; k++)
            {
                _cmpIdx[k] = _cmpIdx[k + 1];
                _cmpUid[k] = _cmpUid[k + 1];
                _cmpName[k] = _cmpName[k + 1];
            }
            _cmpN--;
            _cmpIdx[_cmpN] = -1;
            _cmpUid[_cmpN] = 0;
            _cmpName[_cmpN] = null;
            if (_cmpLogs++ < 100) Log.W($"NFHub compare: removed {name}, {_cmpN} of {CmpMax}");
            PaintCompareButtons();
        }

        static void ClearCompare(string why)
        {
            int n = _cmpN;
            for (int i = 0; i < CmpMax; i++) { _cmpIdx[i] = -1; _cmpUid[i] = 0; _cmpName[i] = null; }
            _cmpN = 0;
            if ((n > 0 || why == "Clear button") && _cmpLogs++ < 100) Log.W($"NFHub compare: cleared ({why})");
            PaintCompareButtons();
        }

        /// The picks in the list read now: a pick that isn't in it any more goes (logged). Waits while there is no list.
        static void CmpResolve()
        {
            var all = MemReader.All;
            if (all == null) return;
            bool newList = _cmpAllSeen != null && !ReferenceEquals(all, _cmpAllSeen);
            _cmpAllSeen = all;
            int before = _cmpN;
            for (int i = _cmpN - 1; i >= 0; i--)
            {
                if (CmpPlayer(i) != null) continue;
                if (_cmpLostLogs++ < 40)
                    Log.W($"NFHub compare: slot {i + 1} lost after a new player list ({_cmpName[i] ?? "#" + _cmpIdx[i]}, index {_cmpIdx[i]})");
                for (int k = i; k < _cmpN - 1; k++) { _cmpIdx[k] = _cmpIdx[k + 1]; _cmpUid[k] = _cmpUid[k + 1]; _cmpName[k] = _cmpName[k + 1]; }
                _cmpN--;
                _cmpIdx[_cmpN] = -1; _cmpUid[_cmpN] = 0; _cmpName[_cmpN] = null;
            }
            if (newList && before > 0 && _cmpN == before && _cmpLostLogs++ < 40)
                Log.W($"NFHub compare: {_cmpN} of {before} picks found again after a new player list");
            if (_cmpN != before) PaintCompareButtons();
        }

        // ------------------------------------------------------------ open / close (UI events: each in its own try)

        /// The page's "+  Compare": he goes in (or out, when he is in); with all 3 slots in use Compare opens instead.
        static void ToggleShownInCompare()
        {
            try
            {
                var p = _detail;
                if (p == null || p.Rec == null) return;
                int k = CmpSlotOf(p);
                if (k >= 0) RemoveCompareAt(k);
                else if (_cmpN < CmpMax) AddCompare(p, "page");
                else
                {
                    if (_cmpLogs++ < 100) Log.W($"NFHub compare: full ({CmpMax}): {CmpName(p)} not added - compare opened");
                    OpenCompare("full");
                }
                PaintCompareButtons();
            }
            catch (Exception e) { Log.Err("NFHub compare", e); }
        }

        /// The top bar's COMPARE (n).
        static void ToggleCompare()
        {
            try { if (_cmpOpen) CloseCompare("top bar"); else OpenCompare("top bar"); }
            catch (Exception e) { Log.Err("NFHub compare", e); }
        }

        static void OpenCompare(string why)
        {
            if (_cmpPanel is null) return;
            if (MemReader.All == null)
            {
                if (_cmpOpenLogs++ < 60) Log.W($"NFHub compare: not opened ({why}) - no player list");
                return;
            }
            if (FilterPanelOpen) DoneFilterPanel();
            CloseNote("compare");   // 1.0.1
            _cmpOpen = true;
            _cmpPanel.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.Flex);
            _cmpPanel.BringToFront();
            RenderCompare();
            PaintCompareButtons();
            LogCompareOpen(why);
        }

        /// Back, Esc, the top bar, a tab switch, a mode switch, FILTERS, Open page, NFHub's close, no player list. Never
        /// throws (it runs inside other handlers too).
        static void CloseCompare(string why)
        {
            CloseNote(why);   // 1.0.1: NOTE lies over the list the same way: what closes Compare closes it
            try
            {
                if (!_cmpOpen) return;
                _cmpOpen = false;
                if (!(_cmpPanel is null)) _cmpPanel.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
                PaintCompareButtons();
                if (_cmpCloseLogs++ < 100) Log.W($"NFHub compare: closed - {why}");
            }
            catch (Exception e) { Log.ErrOnce("NFHub compare close", e); }
        }

        static void OnCompareBack()
        {
            try { CloseCompare("Back"); }
            catch (Exception e) { Log.Err("NFHub compare", e); }
        }

        static void OnCompareClear()
        {
            try
            {
                ClearCompare("Clear button");
                if (_cmpOpen) RenderCompare();
            }
            catch (Exception e) { Log.Err("NFHub compare", e); }
        }

        static void OnCompareRemove(int i)
        {
            try
            {
                RemoveCompareAt(i);
                if (_cmpOpen) RenderCompare();
            }
            catch (Exception e) { Log.Err("NFHub compare", e); }
        }

        /// Open page: his player page in the shown tab (PLAYERS when STAFF is shown, or CLUB / NATION / LIST when he isn't
        /// in that list: HubJump's rule). The stepper hides itself when he isn't in the results.
        static void CompareOpenPage(int i)
        {
            try
            {
                var p = CmpPlayer(i);
                if (p == null) return;
                CloseCompare("open page");
                if (_staffMode || (_clubMode && ((_myClub >= 0 || _myNation >= 0 || _noJob) && !InMyList(p))) || (_listMode && !OnList(p))) SetMode(0);   // 1.0.1: LIST too
                ShowDetail(p);
            }
            catch (Exception e) { Log.Err("NFHub compare open page", e); }
        }

        /// Another save (ResetSession): the picks were the old save's people (the same Index is someone else now).
        static void ResetCompare()
        {
            try
            {
                bool was = _cmpOpen;
                _cmpOpen = false;
                if (!(_cmpPanel is null)) _cmpPanel.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
                _cmpAllSeen = null;
                _cmpDate = null;
                if (_cmpN > 0 || was) ClearCompare("another save");
                else PaintCompareButtons();
            }
            catch (Exception e) { Log.ErrOnce("NFHub compare reset", e); }
        }

        /// The page's "+  Compare" and the top bar's COMPARE (n), after every change (never in RenderDetailBody). Also a
        /// refresher: NFHub's open shows the picks kept from the last one.
        static void PaintCompareButtons()
        {
            try
            {
                bool on = SimilarOn;
                if (!(_dCmpBtn is null))
                {
                    _dCmpBtn.style.display = new StyleEnum<DisplayStyle>(on ? DisplayStyle.Flex : DisplayStyle.None);
                    var p = _detail;
                    string t = Th.G(p != null && CmpSlotOf(p) >= 0 ? "Remove from compare" : _cmpN >= CmpMax ? $"Compare is full ({CmpMax})" : "+  Compare");
                    if (_dCmpBtn.text != t) _dCmpBtn.text = t;
                }
                if (!(_cmpTopBtn is null))
                {
                    bool show = _cmpOpen || (on && _cmpN > 0);   // open with nothing picked (Clear): stays, to close it
                    _cmpTopBtn.style.display = new StyleEnum<DisplayStyle>(show ? DisplayStyle.Flex : DisplayStyle.None);
                    string t = Th.G($"COMPARE ({_cmpN})");
                    if (_cmpTopBtn.text != t) _cmpTopBtn.text = t;
                    PaintChip(_cmpTopBtn, _cmpOpen);
                }
                PaintFastContinue();   // 1.0.1 (S25): its text is short while COMPARE (n) shows
            }
            catch (Exception e) { Log.ErrOnce("NFHub compare buttons", e); }
        }

        /// From Hub.Tick. Closed: picks a new player list lost go (the top bar's count). Open: shut with no player list, drawn
        /// again for a new list or in-game date (or when the role numbers can show now), FM's values repainted every second.
        static void CompareTick(float now)
        {
            try
            {
                var all = MemReader.All;
                if (!_cmpOpen)
                {
                    if (all != null && !ReferenceEquals(all, _cmpAllSeen))
                    {
                        if (_cmpN > 0) CmpResolve();
                        else _cmpAllSeen = null;   // nobody picked: the old player list isn't held here (AddCompare finds the new one)
                    }
                    return;
                }
                if (all == null) { CloseCompare("no player list"); return; }
                if (!ReferenceEquals(all, _cmpAllSeen)) { RenderCompare(); return; }   // a new list read (new month, another save)
                if (now < _cmpNextPoll) return;
                _cmpNextPoll = now + 1f;
                // a new in-game day (ages, growth, form), or a page under it found the team / the check moved
                if (GameDate.Today != _cmpDate || (CmpRoleRowOn && !CmpRoleSig().Equals(_cmpRoleSig))) { RenderCompare(); return; }
                PaintCompareValues();
            }
            catch (Exception e) { Log.ErrOnce("NFHub compare tick", e); }
        }

        /// What the "As <role>" numbers depend on besides the players (cheap: no memory read).
        static (bool, int, int, bool) CmpRoleSig() => (_teamStep == 3, _ownTeam, OwnVersion, ShowOwnNumbers);

        // ------------------------------------------------------------ build (once, Hub.Open's first build)

        static VisualElement BuildCompare()
        {
            var p = new VisualElement { name = "nfhub-compare" };
            Ui.Absolute(p, 0f, 0f, 0f, 0f);
            Ui.Column(p);
            // opaque: Skin the skin's paper sheet (never SheetPaint: the body sheet under it keeps its paper), Classic as FILTERS
            if (Th.Skin) Th.Sheet(p);
            else Ui.Box(p, Th.Hex("#10151C", 0.995f), 8f, Th.Hex("#F5C542", 0.35f), 1f);
            Ui.Pad(p, 16f, 14f);
            p.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);

            // bar: ‹ Back, COMPARE, what it shows | Clear
            var bar = new VisualElement();
            Ui.Row(bar);
            bar.style.justifyContent = new StyleEnum<Justify>(Justify.SpaceBetween);
            bar.style.flexShrink = new StyleFloat(0f);
            Ui.Margin(bar, 0f, 0f, 0f, 10f);
            var left = new VisualElement();
            Ui.Row(left);
            left.Add(Btn("‹  Back", OnCompareBack, -1f, 14f));
            var title = Th.Text("COMPARE", 14f, Gold, true);
            Ui.Margin(title, 12f, 0f, 0f, 0f);
            left.Add(title);
            var hint = Th.Text("Up to 3 players, true values from memory  ·  a box marks the best in each row  ·  bright names = key attributes for the first player's roles", 12f, Dim);
            Ui.Margin(hint, 14f, 0f, 0f, 0f);
            left.Add(hint);
            bar.Add(left);
            var right = new VisualElement();
            Ui.Row(right);
            right.Add(Btn("Clear", OnCompareClear, -1f, 13f));
            bar.Add(right);
            p.Add(bar);

            // the players' heads: fixed (outside the scroll), so they stay while the rows scroll
            // one block in the middle of the screen holds the heads and the rows' scroll view, both from its left edge, so the
            // value columns stay under their heads whether or not the scroll bar shows (it takes width beside the rows: the
            // block has CmpBarRoom for it on the right)
            var block = new VisualElement();
            Ui.Column(block);
            block.style.width = new StyleLength(CmpBlockW + CmpBarRoom);
            block.style.flexGrow = new StyleFloat(1f);
            block.style.alignSelf = new StyleEnum<Align>(Align.Center);
            p.Add(block);

            var head = new VisualElement();
            Ui.Row(head, center: false);
            head.style.alignItems = new StyleEnum<Align>(Align.FlexStart);
            head.style.flexShrink = new StyleFloat(0f);
            head.style.width = new StyleLength(CmpBlockW);
            head.style.alignSelf = new StyleEnum<Align>(Align.FlexStart);
            Ui.Pad(head, 0f, 0f);
            head.style.paddingBottom = new StyleLength(10f);
            head.style.borderBottomWidth = new StyleFloat(1f);
            head.style.borderBottomColor = new StyleColor(Th.Skin ? Th.Rule : Th.Hex("#FFFFFF", 0.12f));
            var capCol = new VisualElement();
            capCol.style.width = new StyleLength(CmpCapW);
            capCol.style.flexShrink = new StyleFloat(0f);
            head.Add(capCol);
            for (int i = 0; i < CmpMax; i++) head.Add(BuildCmpHead(i));
            block.Add(head);

            // the rows (built once; RenderCompare changes text, colour and boxes only)
            var scroll = new ScrollView(ScrollViewMode.Vertical);
            scroll.style.flexGrow = new StyleFloat(1f);
            Th.Scroll(scroll);   // Skin: FM's thin scroll bar
            try { scroll.mouseWheelScrollSize = CmpRowH * 3f; } catch { }
            block.Add(scroll);
            // as wide as the heads, from the same left edge (the viewport is the block less the bar: still >= CmpBlockW)
            var list = new VisualElement();
            Ui.Column(list);
            list.style.width = new StyleLength(CmpBlockW);
            list.style.flexShrink = new StyleFloat(0f);
            list.style.alignSelf = new StyleEnum<Align>(Align.FlexStart);
            scroll.contentContainer.Add(list);
            _cmpRows.Clear();
            _cmpGk.Clear();

            list.Add(Heading("ABILITY"));
            AddCmpRow(list, CmpKind.CA, "CA");
            AddCmpRow(list, CmpKind.PA, "PA");
            AddCmpRow(list, CmpKind.FmPa, "FM's PA (estimate)").Marks = false;
            AddCmpRow(list, CmpKind.Growth, "Growth");
            _cmpChgRow = AddCmpRow(list, CmpKind.CaChange, "CA change");   // 0.10.28: marks on, the biggest rise is best
            _cmpLikeRow = AddCmpRow(list, CmpKind.Like, "Like the first player");
            _cmpLikeRow.Marks = false;
            _cmpRoleRow = AddCmpRow(list, CmpKind.Role, "As a role");
            AddCmpRow(list, CmpKind.BestIn, "Best in key attributes").Marks = false;
            _cmpRoleNote = Th.Text("", 11f, Dim);
            _cmpRoleNote.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.Normal);
            _cmpRoleNote.style.maxWidth = new StyleLength(CmpCapW + CmpMax * CmpSlotW);
            Ui.Margin(_cmpRoleNote, 0f, 4f, 0f, 0f);
            _cmpRoleNote.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
            list.Add(_cmpRoleNote);

            void Section(string heading, IEnumerable<int> attrs, bool gk = false)
            {
                var h = Heading(heading);
                list.Add(h);
                if (gk) _cmpGk.Add(h);
                foreach (var a in attrs)
                {
                    var r = AddCmpRow(list, CmpKind.Attr, CmpAttrLabel(a), a);
                    bool tendency = Array.IndexOf(Similar.Tendencies, a) >= 0, foot = a == Similar.LeftFoot || a == Similar.RightFoot;
                    r.Lower = Similar.LowerIsBetter(a);
                    r.Marks = !tendency && !foot;   // style, not quality: never "best"
                    r.Plain = tendency || r.Lower;
                    if (gk) _cmpGk.Add(r.Row);
                }
            }
            Section("TECHNICAL", Similar.Technical);
            Section("GOALKEEPING", Similar.KeeperOnly, gk: true);
            Section("MENTAL", Similar.Mental);
            Section("PHYSICAL", Similar.Physical);
            Section("HIDDEN", Similar.Hidden);
            Section("FEET", new[] { Similar.LeftFoot, Similar.RightFoot });
            list.Add(Heading("PERSONALITY"));
            for (int i = 0; i < Personality.Names.Length; i++)
            {
                var r = AddCmpRow(list, CmpKind.Pers, Personality.Labels[i], i);
                r.Lower = Personality.Names[i] == "Controversy";
                r.Plain = r.Lower;
            }
            return p;
        }

        /// The caption of an attribute: the player page's (Model: "Off The Ball", "Punching (Tendency)"), else its key spaced.
        static string CmpAttrLabel(int a)
        {
            if (a < 0 || a >= MemReader.AttrOrder.Length) return "#" + a;
            string key = MemReader.AttrOrder[a];
            var m = Model.AllAttributes.FirstOrDefault(x => x.Key == key);
            return m != null ? m.Label : Pretty(key);
        }

        static VisualElement BuildCmpHead(int i)
        {
            var h = new CmpHead();
            _cmpHeads[i] = h;
            var cell = new VisualElement();
            Ui.Column(cell);
            cell.style.width = new StyleLength(CmpSlotW);
            cell.style.flexShrink = new StyleFloat(0f);
            cell.style.paddingRight = new StyleLength(14f);

            var top = new VisualElement();
            Ui.Row(top, center: false);
            top.style.alignItems = new StyleEnum<Align>(Align.FlexStart);
            var photo = PhotoBox("nfhub-compare-photo", out h.Img, out h.Initials, out h.PhotoNote);
            photo.style.width = new StyleLength(96f);
            photo.style.height = new StyleLength(96f);
            h.Initials.style.fontSize = new StyleLength(34f);
            h.PhotoNote.style.fontSize = new StyleLength(9f);
            h.PhotoNote.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.Normal);
            Ui.Absolute(h.PhotoNote, 4f, null, 4f, 4f);
            top.Add(photo);
            var txt = new VisualElement();
            Ui.Column(txt);
            txt.style.flexGrow = new StyleFloat(1f);
            txt.style.flexShrink = new StyleFloat(1f);
            txt.style.minWidth = new StyleLength(0f);
            Ui.Margin(txt, 10f, 0f, 0f, 0f);
            h.Name = Th.Text("", 16f, Txt, true);
            h.Name.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.Normal);
            txt.Add(h.Name);
            h.Ng = Th.Stamp("NEWGEN", 11f);
            h.Ng.style.alignSelf = new StyleEnum<Align>(Align.FlexStart);
            Ui.Margin(h.Ng, 0f, 3f, 0f, 0f);
            txt.Add(h.Ng);
            h.Info = Th.Text("", 12f, Dim);
            h.Info.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.Normal);
            Ui.Margin(h.Info, 0f, 3f, 0f, 0f);
            txt.Add(h.Info);
            h.Best = Th.Text("", 13f, Txt, true);
            h.Best.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.Normal);
            Ui.Margin(h.Best, 0f, 3f, 0f, 0f);
            txt.Add(h.Best);
            top.Add(txt);
            cell.Add(top);

            Label Line(float size, bool dim, float topGap = 2f)
            {
                var l = Th.Text("", size, dim ? Dim : Txt);
                l.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.NoWrap);
                l.style.overflow = new StyleEnum<Overflow>(Overflow.Hidden);
                l.style.textOverflow = new StyleEnum<TextOverflow>(TextOverflow.Ellipsis);
                Ui.Margin(l, 0f, topGap, 0f, 0f);
                cell.Add(l);
                return l;
            }
            h.Club = Line(13f, false, 8f);
            h.Loan = Line(12f, true);
            h.Nation = Line(13f, false);
            h.Contract = Line(12f, true);
            h.Value = Line(13f, false);

            h.Btns = new VisualElement();
            Ui.Row(h.Btns);
            Ui.Margin(h.Btns, 0f, 8f, 0f, 0f);
            int si = i;
            h.Btns.Add(Btn("Open page", () => CompareOpenPage(si), -1f, 12f));
            h.Btns.Add(Btn("Remove", () => OnCompareRemove(si), -1f, 12f));
            cell.Add(h.Btns);
            return cell;
        }

        static CmpRow AddCmpRow(VisualElement list, CmpKind kind, string caption, int a = -1)
        {
            var r = new CmpRow { Kind = kind, A = a };
            bool num = Th.Skin && (kind == CmpKind.CA || kind == CmpKind.PA);   // the skin's number font + value bar (as the list)
            float rowH = num ? CmpNumRowH : CmpRowH;
            var row = new VisualElement();
            Ui.Row(row);
            row.style.height = new StyleLength(rowH);
            row.style.flexShrink = new StyleFloat(0f);
            if (Th.Skin)
            {
                row.style.borderBottomWidth = new StyleFloat(1f);
                row.style.borderBottomColor = new StyleColor(Th.Rule2);
            }
            else if (_cmpRows.Count % 2 == 0) row.style.backgroundColor = new StyleColor(Th.Hex("#FFFFFF", 0.025f));
            r.Row = row;
            r.Cap = Th.Text(caption, 13f, Txt);
            r.Cap.style.width = new StyleLength(CmpCapW);
            r.Cap.style.flexShrink = new StyleFloat(0f);
            r.Cap.style.overflow = new StyleEnum<Overflow>(Overflow.Hidden);
            r.Cap.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.NoWrap);
            r.Cap.style.textOverflow = new StyleEnum<TextOverflow>(TextOverflow.Ellipsis);
            if (num) r.Cap.style.paddingBottom = new StyleLength(CmpNumLift);   // lifted as the numbers are: one line
            row.Add(r.Cap);
            for (int i = 0; i < CmpMax; i++)
            {
                var col = new VisualElement();
                Ui.Row(col);
                col.style.width = new StyleLength(CmpSlotW);
                col.style.flexShrink = new StyleFloat(0f);
                var box = new VisualElement();
                Ui.Row(box);
                box.style.width = new StyleLength(CmpCellW);
                box.style.height = new StyleLength(rowH - 2f);
                box.style.justifyContent = new StyleEnum<Justify>(Justify.Center);
                Ui.Box(box, Color.clear, 3f, Color.clear, CmpMarkW);   // the same edge as a marked one: no jitter
                var v = Th.Text("", 14f, Txt, true);
                v.style.flexGrow = new StyleFloat(1f);
                v.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.NoWrap);
                v.style.unityTextAlign = new StyleEnum<TextAnchor>(TextAnchor.MiddleCenter);
                box.Add(v);
                if (num)
                {
                    // the list's CA / PA look: the skin's number font and the value bar (3 px from the label's foot) under
                    // the number. The row is taller and the number lifted, so the bar clears the digits (it crossed them
                    // in a 21 px row); RenderCompare centres the bar under the number by its width
                    r.Bar[i] = SkinNumber(v);
                    v.style.unityTextAlign = new StyleEnum<TextAnchor>(TextAnchor.MiddleCenter);
                    v.style.paddingBottom = new StyleLength(CmpNumLift);
                    r.Bar[i].style.left = new StyleLength((CmpCellW - 2f * CmpMarkW - 40f) / 2f);
                }
                r.Box[i] = box;
                r.Val[i] = v;
                col.Add(box);
                row.Add(col);
            }
            list.Add(row);
            _cmpRows.Add(r);
            return r;
        }

        // ------------------------------------------------------------ fill (text, colour and style only)

        /// Slot 1's Similar target, built as the Similar list builds it (HubSimilar.SimPrepare): at the position a Similar
        /// tab of his compares at (the shown tab first), else his best one; so "Like" agrees with that list's %.
        static Similar.Target CmpTarget(PlayerInfo p1)
        {
            int pos = -1;
            bool Of(Filters f) => f != null && f.SimIdx == p1.Index && SamePerson(p1.Uid, f.SimUid) && f.SimPos >= 0;
            if (Of(_playerF)) pos = _playerF.SimPos;
            else
                for (int i = 0; i < _tabs.Count; i++)
                    if (i != _tabAt && Of(_tabs[i].PlayerF)) { pos = _tabs[i].PlayerF.SimPos; break; }
            if (pos < 0) pos = BestPosition(p1.Rec);
            bool roles = RoleModelOk();
            var s = _simNow;
            if (s != null && s.Index == p1.Index && s.Uid == p1.Uid && s.Pos == pos && s.RolesOk == roles && ReferenceEquals(_simAll, MemReader.All)) return s;
            return Similar.Build(p1.Index, p1.Uid, p1.Rec, p1.Female, pos, roles, roles ? null : SimFallbackKey(pos));
        }

        static void RenderCompare()
        {
            if (_cmpPanel is null) return;
            CmpResolve();
            _cmpDate = GameDate.Today;
            _cmpNextPoll = Time.realtimeSinceStartup + 1f;
            var ps = new PlayerInfo[CmpMax];
            for (int i = 0; i < CmpMax; i++) ps[i] = CmpPlayer(i);
            var p1 = ps[0];
            var t1 = p1 == null ? null : CmpTarget(p1);
            var key = t1?.Key;

            for (int i = 0; i < CmpMax; i++) FillCmpHead(_cmpHeads[i], ps[i]);
            bool keeper = ps.Any(p => p != null && BestPosition(p.Rec) == 0);
            foreach (var e in _cmpGk) e.style.display = new StyleEnum<DisplayStyle>(keeper ? DisplayStyle.Flex : DisplayStyle.None);

            // "Like <slot 1>": his Similar score against each of the others
            _cmpLikeName = p1 == null ? null : SimShortName(p1);
            for (int i = 0; i < CmpMax; i++)
                _cmpLikeShown[i] = i > 0 && t1 != null && ps[i] != null ? Similar.Percent(Similar.Score10(t1, ps[i].Rec, ps[i].Female)) : Similar.Unknown;

            // "As <role> (<pos>)": off (CmpRoleRowOn); the note says where the role numbers are
            string roleNote = CmpRoleNumbers(ps, t1, out bool roleRow);
            _cmpRoleSig = CmpRoleSig();   // after RateBoth (it notes the team): what the next poll compares with

            var vals = new int[CmpMax];
            var mark = new bool[CmpMax];
            var best = new int[CmpMax];
            byte[][] pers = new byte[CmpMax][];
            for (int i = 0; i < CmpMax; i++)
            {
                if (ps[i] == null) continue;
                pers[i] = Personality.Read(ps[i].Ptr, ps[i].Uid);   // fresh, like the page; the snapshot when it can't be read
                if (pers[i] == null) { var b = new byte[8]; if (ps[i].PersInto(b)) pers[i] = b; }
            }
            CmpRow bestRow = null;
            foreach (var r in _cmpRows)
            {
                if (r.Kind == CmpKind.BestIn) { bestRow = r; continue; }   // after the attribute rows' marks
                for (int i = 0; i < CmpMax; i++)
                {
                    var p = ps[i];
                    vals[i] = Similar.Unknown;
                    string text = "";
                    Color col = Txt;
                    int bar = 0;
                    if (p != null) CmpValue(r, i, p, pers[i], out vals[i], out text, out col, out bar);
                    r.Val[i].text = Th.G(text);
                    r.Val[i].style.color = new StyleColor(col);
                    if (r.Bar[i] != null)
                    {
                        Th.ValueBar(r.Bar[i], bar);
                        // centred under the centred number (Th.ValueBar's width: 40 px at 200, at least 2)
                        float w = Math.Max(2f, Math.Min(200, bar) / 200f * 40f);
                        r.Bar[i].style.left = new StyleLength((CmpCellW - 2f * CmpMarkW - w) / 2f);
                    }
                }
                if (r.Marks) Similar.MarkBest(vals, CmpMax, r.Lower, mark);
                else Array.Clear(mark, 0, mark.Length);
                for (int i = 0; i < CmpMax; i++) CmpMark(r.Box[i], mark[i]);
                if (r.Kind == CmpKind.Attr)
                {
                    bool isKey = key != null && key.Contains(r.A);
                    r.Cap.style.color = new StyleColor(key == null || isKey ? Txt : Dim);   // colour only: the font is fixed at creation
                    if (isKey) for (int i = 0; i < CmpMax; i++) if (mark[i]) best[i]++;
                }
            }

            // captions that follow the picks
            _cmpLikeRow.Cap.text = Th.G(p1 == null ? "Like the first player" : "Like " + _cmpLikeName);
            if (_cmpChgRow != null) _cmpChgRow.Cap.text = Th.G(ChangeCaption());   // 0.10.28
            _cmpRoleRow.Row.style.display = new StyleEnum<DisplayStyle>(roleRow ? DisplayStyle.Flex : DisplayStyle.None);
            if (roleRow) _cmpRoleRow.Cap.text = Th.G(_cmpRoleCap);
            _cmpRoleNote.style.display = new StyleEnum<DisplayStyle>(roleNote != null ? DisplayStyle.Flex : DisplayStyle.None);
            if (roleNote != null) _cmpRoleNote.text = Th.G(roleNote);

            // "Best in": the key attributes each player has the (shared) best value in
            // K: only the key attributes a row can mark (a tendency such as Sweeper Keeper's Rushing Out is never "best")
            _cmpKeyCount = key == null ? 0 : _cmpRows.Count(r => r.Kind == CmpKind.Attr && r.Marks && key.Contains(r.A));
            for (int i = 0; i < CmpMax; i++)
            {
                _cmpBestShown[i] = ps[i] != null && _cmpKeyCount > 0 ? best[i] : Similar.Unknown;
                if (bestRow == null) continue;
                bestRow.Val[i].text = Th.G(ps[i] == null ? "" : _cmpKeyCount > 0 ? $"{best[i]} of {_cmpKeyCount}" : "–");
                bestRow.Val[i].style.color = new StyleColor(ps[i] != null && _cmpKeyCount > 0 ? Txt : Dim);
                CmpMark(bestRow.Box[i], false);
            }
            PaintCompareValues();
        }

        /// One value of a row for one player: what is shown, its colour, the number the marks compare (Unknown: none) and
        /// the Skin value bar (0: none).
        static void CmpValue(CmpRow r, int i, PlayerInfo p, byte[] pers, out int v, out string text, out Color col, out int bar)
        {
            var rec = p.Rec;
            v = Similar.Unknown;
            text = "–";
            col = Dim;
            bar = 0;
            switch (r.Kind)
            {
                case CmpKind.CA:
                    v = rec.CA; text = Ui.Num(rec.CA); col = Th.Tier(rec.CA); bar = rec.CA;
                    break;
                case CmpKind.PA:
                    if (rec.PA > 0) { v = rec.PA; text = rec.PA.ToString(); col = Th.Tier(rec.PA); bar = rec.PA; }
                    break;
                case CmpKind.FmPa:   // FM's own estimate: dim, as in the list; never "best"
                    if (rec.PerceivedPA > 0) text = rec.PerceivedPA.ToString();
                    break;
                case CmpKind.Growth:
                {
                    var age = GameDate.AgeOf(rec);
                    bool past = Model.PastGrowth(age);
                    int g = Model.GrowthRoom(rec.CA, rec.PA, age);
                    v = past ? 0 : g;
                    text = past ? "none" : g > 0 ? "+" + g : "0";
                    col = past ? Dim : g >= 20 ? Th.Hex("#4CD68A") : g > 0 ? Th.Hex("#A8DE6E") : Dim;
                    break;
                }
                case CmpKind.CaChange:   // 0.10.28: since NFHub's earlier reading of this save; '–' none (new since, no earlier reading)
                {
                    int c = p.CaChg;
                    if (c != PlayerInfo.NoChg) { v = c; text = ChgText(c); col = ChgColor(c); }
                    break;
                }
                case CmpKind.Like:   // the first player's own column: "–"
                {
                    int pct = _cmpLikeShown[i];
                    if (pct != Similar.Unknown && pct >= 0) { text = pct + "%"; col = Th.Tier(pct * 2); }
                    break;
                }
                case CmpKind.Role:
                {
                    int n = _cmpRoleShown[i];
                    if (n != Similar.Unknown && n > 0) { v = n; text = n.ToString(); col = ComputedHub; }   // blue: NFHub's number (CmpRoleRowOn)
                    break;
                }
                case CmpKind.Attr:
                {
                    if (r.A < 0 || r.A >= rec.Attrs.Length) break;
                    int d = MemReader.Display(rec.Attrs[r.A]);
                    v = d; text = d.ToString(); col = r.Plain ? Txt : Th.Attr(d);
                    break;
                }
                case CmpKind.Pers:
                {
                    int d = pers != null && r.A >= 0 && r.A < pers.Length ? pers[r.A] : 0;
                    if (d > 0) { v = d; text = d.ToString(); col = r.Plain ? Txt : Th.Attr(d); }
                    break;
                }
            }
        }

        /// The best cell(s) of a row: an outline only (Skin: MarkerEdge, the skin's blue; Classic: gold), no fill, so the
        /// number keeps its own colour on the paper (a filled Marker box made red / orange numbers hard to read). Others get
        /// the same edge, clear.
        static void CmpMark(VisualElement box, bool on)
        {
            if (box is null) return;
            Ui.Box(box, Color.clear, 3f, on ? Th.Hex("#F5C542", 0.9f) : Color.clear, CmpMarkW);
        }

        /// 0.10.28: the "As <role> (<pos>)" row is off. For a player FM rates itself (one the manager's club knows well, a
        /// national team's pool) the player page shows FM's own gold number or range, not NFHub's blue one, and Compare
        /// can't tell which players those are without asking FM: the row could disagree with the page. True brings it back
        /// (NFHub's number worked out the page's way, RateBoth), with a note that FM's own number can differ.
        static readonly bool CmpRoleRowOn = false;

        /// The "As <role> (<pos>)" row: slot 1's role (the one his Similar weights start from) at his compared position, rated
        /// for each player the way the page works out its blue numbers (RateBoth: the manager's team, form, FM's judges and
        /// play style). The page shows those only where FM has no number of its own, so the row is off (CmpRoleRowOn) and
        /// only the note says where the numbers are. Returns the note under the row (null: none).
        static string CmpRoleNumbers(PlayerInfo[] ps, Similar.Target t1, out bool row)
        {
            for (int i = 0; i < CmpMax; i++) _cmpRoleShown[i] = Similar.Unknown;
            _cmpRoleCap = null;
            row = false;
            if (t1 == null || t1.Roles.Count == 0 || !Plugin.HubRoleRatings.Value || !RoleModelOk()) return null;
            var role = t1.Roles.FirstOrDefault(x => x.ip);
            if (!role.ip) role = t1.Roles[0];
            int pos = t1.Pos;
            string name = RoleLabel(role.ip, role.bit) + (role.ip ? "" : ", out of possession");
            if (!CmpRoleRowOn)
                return "Role numbers: on each player's page (not here: for a player FM rates itself the page shows FM's own number, which Compare can't read without asking FM)";
            string head = $"As {name}: NFHub's 1-20 role number against your team, worked out the player page's way (blue)  ·  where FM rates a player itself, their page shows FM's own gold number or range, which can differ";
            if (_teamStep == 9) return head + "  ·  none: NFHub doesn't know your team (no club?)";
            int team = _teamStep == 3 ? Game.TeamIdOf(_teamTv) : -1;
            // only for the team the page's own check holds (RateBoth would start another team's check otherwise)
            if (_teamStep != 3 || team < 0 || team != _ownTeam) return head + "  ·  open a player's page once (NFHub learns your team there), then Compare shows it";
            if (!ShowOwnNumbers) return head + "  ·  hidden, as on the player pages, until NFHub's numbers agree with FM's own on this FM build";
            row = true;   // only once the numbers can be worked out (the gates above leave the row hidden, the note says why)
            _cmpRoleCap = $"As {name} ({MemReader.PosNames[pos]})";
            int ownClub = MemReader.Clubs?.FirstOrDefault(c => c != null && c.FirstTeam != 0 && c.FirstTeamId == team)?.Id ?? -1;
            bool own = false, unrated = false;
            string why = null;
            for (int i = 0; i < CmpMax; i++)
            {
                var p = ps[i];
                if (p == null) continue;
                // the manager's own players: FM rates them itself (the list's ≈ numbers leave them out too)
                if (ownClub >= 0 && (p.Club == ownClub || p.ContractClub == ownClub)) { own = true; continue; }
                var rates = RateBoth(p, pos, out _, out string w);
                if (rates == null) { why ??= w; continue; }
                foreach (var x in rates[role.ip ? 0 : 1]) if (x.Bit == role.bit) _cmpRoleShown[i] = x.Number;
                if (_cmpRoleShown[i] == Similar.Unknown) unrated = true;
            }
            var notes = new List<string>();
            if (own) notes.Add("none for your own players: FM rates them itself (see their page)");
            if (unrated) notes.Add($"– = not rated at {MemReader.PosNames[pos]} (not familiar enough there, as on their page)");
            if (why != null) notes.Add("no number: " + why);
            return notes.Count == 0 ? head : head + "  ·  " + string.Join("  ·  ", notes);   // always: the row's numbers are NFHub's, not FM's
        }

        static void FillCmpHead(CmpHead h, PlayerInfo p)
        {
            if (h == null) return;
            void Set(Label l, string t) { if (!(l is null)) l.text = Th.G(t); }
            void Show(VisualElement e, bool on) { if (!(e is null)) e.style.display = new StyleEnum<DisplayStyle>(on ? DisplayStyle.Flex : DisplayStyle.None); }
            if (p == null)
            {
                if (!(h.Img is null)) h.Img.image = null;
                Set(h.Initials, "?");
                Set(h.PhotoNote, "");
                Set(h.Name, "Empty");
                h.Name.style.color = new StyleColor(Dim);
                Show(h.Ng, false);
                Set(h.Info, "Open a player's page and press + Compare");
                Set(h.Best, "");
                foreach (var l in new[] { h.Club, h.Loan, h.Nation, h.Contract, h.Value }) { Set(l, ""); Show(l, false); }
                Show(h.Btns, false);
                return;
            }
            var r = p.Rec;
            SetPhoto(h.Img, h.Initials, h.PhotoNote, p.Uid, p.Name, p.Index, null);   // the face pack or initials (no FM picture here)
            Set(h.Name, CmpName(p));
            h.Name.style.color = new StyleColor(Txt);
            Show(h.Ng, p.Newgen);
            // age and foot (the page's foot rule: on the exact 1-100 values)
            var age = GameDate.AgeOf(r);
            byte lRaw = r.Attrs[Similar.LeftFoot], rRaw = r.Attrs[Similar.RightFoot];
            int lf = MemReader.Display(lRaw), rf = MemReader.Display(rRaw);
            string foot = (lf >= 15 && rf >= 15) || lRaw == rRaw ? "Either foot" : lRaw > rRaw ? "Left foot" : "Right foot";
            Set(h.Info, (age.HasValue ? $"Age {age.Value}" : "Age –") + "  ·  " + foot);
            // the best positions (15+, the page's rule), up to 4
            int bestV = r.Positions.Max();
            var top = Enumerable.Range(0, 15).Where(i => r.Positions[i] >= 15).OrderByDescending(i => r.Positions[i]).ToList();
            if (top.Count == 0) top = Enumerable.Range(0, 15).Where(i => r.Positions[i] == bestV).ToList();
            Set(h.Best, string.Join("  ·  ", top.Take(4).Select(i => $"{MemReader.PosNames[i]} {r.Positions[i]}")));
            Set(h.Club, MemClubName(p.Released ? -1 : p.Club));   // 1.0.1 (S11)
            Show(h.Club, true);
            var loan = LoanFrom(p);
            Set(h.Loan, loan == null ? "" : "on loan from " + loan);
            Show(h.Loan, loan != null);
            Set(h.Nation, MemReader.NationById(p.Nation)?.Name ?? "–");
            Show(h.Nation, true);
            var end = ContractEnd(p);
            Set(h.Contract, end.HasValue ? "Contract to " + end.Value.ToString("d MMM yyyy", CultureInfo.InvariantCulture)
                : p.EndYear == 0 ? "No contract" : "Contract with no end date");
            Show(h.Contract, true);
            Show(h.Value, true);
            Show(h.Btns, true);
        }

        /// FM's values as a row or the page got them (no FM request here); "–" until one of them has been seen.
        static void PaintCompareValues()
        {
            int known = 0, n = 0;
            for (int i = 0; i < CmpMax; i++)
            {
                var h = _cmpHeads[i];
                if (h?.Value is null) continue;
                var p = CmpPlayer(i);
                if (p == null) continue;
                n++;
                string v = CachedValueText(p);
                bool has = !string.IsNullOrEmpty(v);
                if (has) known++;
                string t = Th.G("Value: " + (has ? v : "–"));
                if (h.Value.text != t) h.Value.text = t;
                h.Value.style.color = new StyleColor(has ? Txt : Dim);
            }
            _cmpValuesKnown = known;
        }

        /// capa.log line 8: what the overlay showed when it opened.
        static void LogCompareOpen(string why)
        {
            if (_cmpOpenLogs++ >= 60) return;
            string over = DetailOpen ? "the page" : "the list";
            if (_cmpN == 0) { Log.W($"NFHub compare: opened ({why}) over {over}: no players picked"); return; }
            var names = Enumerable.Range(0, _cmpN).Select(i => { var p = CmpPlayer(i); return p == null ? _cmpName[i] ?? "#" + _cmpIdx[i] : SimShortName(p); });
            string N(int x, string suffix = "") => x == Similar.Unknown || x < 0 ? "-" : x + suffix;
            string like = $"like {_cmpLikeName ?? "-"} " + string.Join(", ", Enumerable.Range(0, _cmpN).Select(i => N(_cmpLikeShown[i], "%")));
            bool anyRole = Enumerable.Range(0, _cmpN).Any(i => _cmpRoleShown[i] != Similar.Unknown);   // the own players only: none worked out
            string role = _cmpRoleCap != null && anyRole
                ? $"{_cmpRoleCap.Substring(0, 1).ToLowerInvariant()}{_cmpRoleCap.Substring(1)} " + string.Join(", ", Enumerable.Range(0, _cmpN).Select(i => N(_cmpRoleShown[i])))
                : "no role numbers";
            string best = $"best in {string.Join(" / ", Enumerable.Range(0, _cmpN).Select(i => N(_cmpBestShown[i])))} of {_cmpKeyCount} key attributes";
            // 0.10.28: the CA change row (numbers only)
            string chg = "ca change " + string.Join(", ", Enumerable.Range(0, _cmpN).Select(i =>
            {
                var p = CmpPlayer(i);
                return p == null || p.CaChg == PlayerInfo.NoChg ? "-" : (p.CaChg > 0 ? "+" : "") + p.CaChg;
            }));
            Log.W($"NFHub compare: opened ({why}) over {over}: {string.Join(" | ", names)}; {like}; {role}; {best}; {chg}; values {_cmpValuesKnown} of {_cmpN} known");
        }
    }
}
