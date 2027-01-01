using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using SI.Bindable;
using SI.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace FM27CAPA
{
    /// NFHub: Genie-Scout-style search over every player in the game database,
    /// shown as a full screen under FM's top navigation bar.
    static partial class Hub
    {
        // ------------------------------------------------------------ state

        class Filters
        {
            public string Name = "";
            public int AgeMin = 14, AgeMax = 45, CaMin = 1, CaMax = 200, PaMin = 1, PaMax = 200;
            public int GrowthMin;                  // PA - CA at least (0 = off)
            public readonly HashSet<int> Nations = new();   // NationInfo ids; empty = any
            public readonly HashSet<int> Clubs = new();     // players: ClubInfo ids; empty = any
            public readonly HashSet<int> Leagues = new();   // players: LeagueInfo ids (any club of it); with Clubs a player at either matches
            public bool FreeAgents;                         // players: only those without a club contract
            public bool LoanListed;                         // players: only those their club has listed for loan
            public bool TransferListed;                     // players: only those their club has transfer listed (0.9.22)
            public int Loans;                               // players: 0 any, 1 only players out on loan, 2 no loan players (0.10.17)
            public bool Newgens;                            // players: only newgens, the players FM made in the save (PlayerInfo.Newgen; 0.10.22)
            /// 0.10.28, players: Too good for club (HubTooGood.cs) - the rule only, never a club id or a CA: tabs keep their
            /// Filters across a save switch, so every query works out your club and its level again.
            public bool TooGood;
            /// 0.10.28, players: New youth, the intake radar (HubIntake.cs) - newgens FM made since the reading MemReader.Hist
            /// names (IntakeSince). The rule only, never a date or a unique id: those are the shown save's.
            public bool Intake;
            /// 0.10.23, players: a tactic role as (RolePhase 0 in / 1 out of possession, -1 none; RoleBit = RoleData bit), never
            /// its name: the list keeps the players FM would rate in it, best first. RoleMin = role ability at least (0 off).
            public int RolePhase = -1, RoleBit, RoleMin;
            /// 0.10.28, players: Similar players' target (HubSimilar.cs) by Index + Uid, never the object (-1: none); SimPos =
            /// the position he is compared at, SimName = his short name for the Like chip.
            public int SimIdx = -1, SimUid, SimPos = -1;
            public string SimName;
            /// 0.10.28, players, Risers and fallers (HubRisers.cs): ChangeDir 0 off, 1 the CHANGE column only, 2 risers, 3 fallers
            /// (PlayerInfo.CaChg up / down by at least ChangeMin since NFHub's earlier reading of this save).
            public int ChangeDir, ChangeMin = 1;
            public readonly HashSet<string> PersLabels = new();   // players: personality labels (NFHub's from memory); empty = any
            // players
            public readonly bool[] Pos = new bool[15];
            public int PosMin = 15;                // a position counts from this rating: 18 natural, 15 accomplished, 10 any
            public int Foot;                       // 0 any, 1 left, 2 right, 3 two-footed
            public int UnderMin;                   // true PA - FM's perceived PA at least (0 = off)
            public int ContractMonths;             // contract (the parent club's for a loanee) ends within N months of the in-game date (0 = off)
            public readonly string[] AttrKey = new string[AttrSlots];   // null = empty slot
            public readonly int[] AttrMin = new int[AttrSlots];         // a minimum (a maximum for "lower is better" attributes)
            public readonly bool[] AttrPa = new bool[AttrSlots];        // 1.0.1: the minimum counts at his PA (the player page's estimate), not now
            // staff mode
            public readonly string[] StaffAttrKey = new string[AttrSlots];
            public readonly int[] StaffAttrMin = new int[AttrSlots];
            public Staff.Role Role = Staff.Role.Any;
            public bool JobMatch = true;           // with a Role: only people whose job is that job (or who want it, as free agents)
            public Staff.Train Train = Staff.Train.None;   // TRAINING ROLES (0.10.23): a training category, the list best first
            public int TrainMinHalves;             // with a category: NFHub's stars at least, in half stars (0 = any)
            /// 0.10.28, saved files (HubSaved.cs): nation / club / league picks known by name only - read from a saved file,
            /// or kept by name across a save switch (D10: club ids are the save's) - waiting for a player list to be found
            /// in (ResolvePending). Never in FilterSig: until found they filter nothing (no "club #394" chip, no empty list).
            public readonly List<PlaceRef> Pending = new();
            /// 0.10.28: what the last ResolvePending left out, in simple words (D11: "Leeds United isn't in this save - shown
            /// without its club filter"); null when nothing was. Not in FilterSig.
            public string PlaceNote;
        }

        enum SortKey { Name, Age, CA, PA, FmPa, Growth, Role, Contract, Pos, Club, Nation, Value, PlayerRole, Playing, Training, Similar, CaChange }   // Role: staff jobs; PlayerRole: the role search, Playing: PLAYING TIME, Training: TRAINING ROLES (0.10.23); Similar: SIMILAR, CaChange: CHANGE (0.10.28)

        class RowUi
        {
            public VisualElement Box;
            public Label Name, Age, Pos, Club, Nation, CA, PA, FmPa, Growth, Contract, Playing, Value;   // Playing: PLAYING TIME (0.10.23)
            public VisualElement CaBar, PaBar;   // Skin: the 3px value bars under CA / PA (null in Classic)
            public Label Ng;                     // the N stamp after a newgen's name (0.10.22; hidden for staff)
            public VisualElement PlayingBox;     // PLAYING TIME's cell: the text, then the L stamp of a loanee (Ln)
            public Label Ln;
            public bool LnMem, LnGone;           // L: memory's loan (PaintPlaying), FM's club says he's back (FetchExtras)
            public VisualElement RoleBox, RoleBar;   // 0.10.23: the ROLE cell (shown while a role is picked) and its Skin value bar
            public Label RoleAb, RolePos, RoleNum;   // role ability, where, NFHub's 1-20 number
            public VisualElement ValueBox;          // VALUE's cell: staff with a training category picked get stars before the text
            public Th.StarRow Stars;
            public Label Sim;                       // 0.10.28: SIMILAR (shown while a Similar players target is set)
            public VisualElement SimBar;            // and its Skin value bar (null in Classic)
            public Label Chg;                       // 0.10.28: CHANGE (shown while FILTERS' CA change is on: HubRisers.cs)
        }

        /// Contract end as a sortable number (year * 400 + day of year); int.MaxValue = none (free agent, or no end date).
        static int ContractKey(PlayerInfo p) => p.EndYear > 0 ? p.EndYear * 400 + p.EndDay : int.MaxValue;
        static int ContractKey(System.DateTime d) => d.Year * 400 + d.DayOfYear;
        static System.DateTime? ContractEnd(PlayerInfo p) => p.EndYear > 0 ? new System.DateTime(p.EndYear, 1, 1).AddDays(p.EndDay - 1) : (System.DateTime?)null;

        /// Out on loan (0.10.17): he plays for one club while another holds his contract (memory: Club / ContractClub).
        /// A reserve / B team FM keeps as a club of its own (Castilla, Stuttgart II, Tacoma) counts as its parent club:
        /// a Real Madrid player at Castilla is Real Madrid's own, not a loan (ClubInfo.Parent, MemReader.ClubRoot).
        static bool OnLoan(PlayerInfo p) =>
            !p.Released && p.Club >= 0 && p.ContractClub >= 0 && p.Club != p.ContractClub && MemReader.ClubRoot(p.Club) != MemReader.ClubRoot(p.ContractClub);

        /// The club that loaned him out, as FM names it in lists ("Man City"); null when he isn't on loan.
        static string LoanFrom(PlayerInfo p)
        {
            if (!OnLoan(p)) return null;
            var c = MemReader.ClubById(p.ContractClub);
            if (c == null) return "another club";
            return string.IsNullOrEmpty(c.Short) ? c.Name ?? "another club" : c.Short;
        }

        /// What the CLUB cell adds after the club for a loanee: "  (loan from Man City)"; "" otherwise.
        static string LoanTail(PlayerInfo p)
        {
            var from = LoanFrom(p);
            return from == null ? "" : $"  (loan from {from})";
        }

        /// Does the player play in one of these leagues: his club's (its first team's), or his own team's when that is
        /// a B side in a senior league (Jong Ajax: Eerste Divisie)? (no club and no own league: never)
        static bool InLeagues(PlayerInfo p, HashSet<int> leagues)
        {
            if (p.TeamLeague >= 0 && leagues.Contains(p.TeamLeague)) return true;
            if (p.Club < 0) return false;
            var c = MemReader.ClubById(p.Club);
            return c != null && c.League >= 0 && leagues.Contains(c.League);
        }

        // each mode keeps its own filters and sort; F is the shown mode's
        static Filters _playerF = new(), _staffF = new() { AgeMax = 90 }, _clubF = new();
        static Filters F
        {
            get => _staffMode ? _staffF : _clubMode ? _clubF : _listMode ? _listF : _playerF;
            set { if (_staffMode) _staffF = value; else if (_clubMode) _clubF = value; else if (_listMode) _listF = value; else _playerF = value; }
        }
        /// Oldest age on the age stepper; an age range reaching it is "no age filter".
        static int AgeTop => _staffMode ? 90 : 45;
        static Filters NewFilters() => new Filters { AgeMax = AgeTop };
        static SortKey _sort = SortKey.PA;
        static bool _desc = true;
        static readonly (SortKey key, bool desc)[] _modeSorts = { (SortKey.PA, true), (SortKey.CA, true), (SortKey.CA, true), (SortKey.PA, true) };   // each mode's sort while another is shown
        static List<PlayerInfo> _results = new();
        static PlayerInfo[] _queriedAll;
        static int _page;

        /// Rows per page (config HubRowsPerPage, ROWS in the top bar). The rows sit in a scroll view and ask FM
        /// for their club / value / job only once they are on screen (FetchVisibleRows), so a long page costs
        /// FM no more requests than a short one.
        static readonly int[] PageSizes = { 20, 50, 100, 200 };
        static int _pageSize;
        static int PageSize
        {
            get
            {
                if (_pageSize <= 0)
                {
                    int want = 100;
                    try { if (Plugin.HubRowsPerPage != null) want = Plugin.HubRowsPerPage.Value; } catch { }
                    _pageSize = PageSizes.OrderBy(s => Math.Abs(s - want)).First();   // nearest offered size
                }
                return _pageSize;
            }
        }
        static float RowH => Th.Skin ? 28f : 34f;   // fixed for the game session (the look is chosen at start)

        static VisualElement _root;
        static Label _status, _pageLabel, _count;
        static TextField _name;
        static readonly List<RowUi> _rows = new();
        static readonly List<Action> _refreshers = new();
        static readonly Dictionary<SortKey, Label> _sortLabels = new();
        static readonly Dictionary<SortKey, Label> _sortArrows = new();   // Skin: ↓ / ↑ in the body font (the caption font has no ▼ ▲)
        static readonly List<object> _keep = new();
        static readonly HashSet<IntPtr> _panelsAtOpen = new();
        static readonly List<Bindings.Key> _rowKeys = new();
        static int _fetchGen;
        static bool _selfTested, _dirty;
        static int _listedAtQuery;   // MemReader.ListedStamp the results were built from
        static float _nextWatch, _nextQuery;

        public static bool IsOpen => Ui.Attached(_root);

        // ------------------------------------------------------------ open / close

        public static void Toggle()
        {
            try { if (IsOpen) Close("NFHUB tab clicked"); else Open(); }
            catch (Exception e) { Log.Err("Hub toggle", e); }
        }

        static void CloseButton() => Close("close button");

        public static void Close(string reason)
        {
            FlushNumBox();   // 0.10.18: a number still being typed counts (in this mode)
            UnblockFmShortcuts();   // FM shortcuts work again at once
            SaveShownTab();   // 0.10.20: the shown tab as it is - its place (0.10.17) and the page open in it - for the next open
            CloseDetail();   // its page goes now (FM's requests); the next open shows it again (ShowShownTabPage)
            CloseFilterPanel();
            CloseCompare("NFHub closed");   // 0.10.28: the picks stay for the next open
            _closeAfterOpen = false;
            ReleaseRowKeys();
            ReleaseBoardAsks();   // the board check's requests in flight (its answers so far stay cached)
            ReleaseValueAsks();   // the VALUE sort's too (asked again on the next open)
            ReleaseNewgenAsks();   // 0.10.22 check: the rest is asked on the next open
            ReleasePlayingLearn();   // 0.10.23: PLAYING TIME's background questions (asked again on the next open)
            if (_selfTestAt > 0) { _selfTested = false; _selfTestAt = -1; }   // cancelled unanswered: run it again on the next page
            ForgetTeam();   // asked again on the next open (the manager may have moved)
            StopNationAsk();   // 0.10.19: a nation lookup in flight is asked again on the next open
            ReleaseSelfTest();
            try { _root?.RemoveFromHierarchy(); } catch { }
            _root = null;
            _tabsLive = false;   // 0.10.28: from here the shown tab's snapshot (SaveShownTab, above) is its state
            Log.W("NFHub closed - " + reason);
            MarkTabsDirty("NFHub closed", 0f);   // 0.10.28: tabs.txt on the next frame (no quit hook: FM may close next)
        }

        /// Another save was loaded: re-check the person references on the next page shown.
        public static void ResetSession()
        {
            TabsBeforeSwitch();   // 0.10.28 (ADDENDUM A): the old save's tabs written now, under its own career - before anything below forgets their pages
            CloseDetail();   // its references and link belong to the old save
            ReleaseRowKeys();   // so do the rows' requests (an open hub asks again on its next query)
            _fetchGen++;
            ResetJobDiagnostics();
            ResetBoard();   // who sits on a board is per save
            ResetValues();  // and FM's values
            ResetPlaying();   // and the contracts' playing times (0.10.23)
            ResetLabelCheck();
            ResetOwnCheck();   // NFHub's role numbers are checked against FM's own again (0.10.19)
            ForgetListNumbers();   // 0.10.23: and the role list's ≈ numbers are worked out again
            ForgetTeam();   // the manager's team is per save
            ForgetMyClub();   // and so is his club (club ids are the save's)
            ForgetList();     // 1.0.1: and the user's list (in its file already)
            ForgetPlace(); _markIdx = -1; _markMode = -1; _detailK = -1; _markRef = null; _detailRef = null;   // the place and the mark were the old save's people (0.10.17)
            ForgetTabPeople();   // 0.10.20: in every tab (their filters stay, as they always have)
            ForgetSimilar();   // 0.10.28: but not a Similar players target: the same Index is someone else in the new save
            ResetCompare();   // 0.10.28: nor Compare's picks (the same reason)
            _clubChecked.Clear(); _clubChecks = _clubMismatches = _clubMismatchLogs = 0;   // the club check again for the new save
            ResetNewgenCheck();   // 0.10.22 check: asked again for the new save
            _selfTested = false;
            _selfTestOk = false;
            _selfTestAt = -1;
            _selfTestTimeouts = 0;
            ReleaseSelfTest();
            TabsAfterSwitch();   // 0.10.28: D10 (club / league / nation picks by name), the tabs carried into the new save, own presets
        }

        static VisualElement _tree;   // built once, re-attached on every open

        static float _openedAt;
        static bool _refsAtRender;
        static System.DateTime? _dateAtQuery;   // the in-game date the shown results were queried at (ages, growth from 28)
        static int _nameLogs;
        static string _logQuery;
        static Label _ageNote;

        /// showTabPage false: from FM's NFHUB button (HubJump), which picks the tab before any page is shown.
        static void Open(bool showTabPage = true)
        {
            _closeAfterOpen = false;   // a stale "close after opening a profile" must not close this open
            var main = Ui.MainRoot();
            if (main is null) return;
            Projection.Close();
            ForgetTeam();   // FM's profile may have asked for it under an earlier job (HubProfile)
            ForgetListNumbers();   // 0.10.23: the role list's ≈ numbers again (a match may have been played since: form)
            _dLiveAt = 0f;   // 0.10.28: a page left open is read live again at once (FM's NFHUB button can land on a tab already showing him)
            _clubRetries = 0; _clubRetryAt = 0f;   // CLUB: a few more tries to find the manager's club
            if (_natStep == 9) _natStep = 0; _natKeptLogged = false;   // NATION (0.10.19): FM is asked again after a timeout
            Game.CheckSessionNow();   // another save loaded since the last look? reset before the first page
            TabsSavedTick();          // 0.10.28 (T21): a save's tab set due this frame is brought back before the first build
            PlayerListTick();         // 1.0.1: and its list (LIST), for the first query
            _tabsLive = true;         // from here the statics are the shown tab (CaptureShown)
            Game.KickDiscovery();     // 0.10.19: no player list yet - search again now
            ExpireJobs();             // the game moved on since jobs were learned: ask again (board seats stay)
            PagePlace(main, out float left, out float top);   // 1.0.1 (M7): under FM's top bar, or beside a skin's side column

            if (_tree is null)
            {
                Th.Decide(main);   // Skin: light or dark paper, from FM's own text colours (before any colour is asked)
                _refreshers.Clear(); _rows.Clear(); _rowFetch.Clear(); _sortLabels.Clear(); _sortArrows.Clear(); _pageSizeBtns.Clear(); _repeatBtns.Clear(); _numBoxes.Clear(); _numFocused = null;
                _tree = new VisualElement { name = "nfhub" };
                Ui.Absolute(_tree, left: left, top: top, right: 0f, bottom: 0f);
                Ui.Column(_tree);
                _tree.style.backgroundColor = new StyleColor(Th.Hex("#0E1217", 0.985f));
                Th.DeskUnder(_tree);          // Skin: the skin's desk under the sheets
                Ui.Pad(_tree, 16f, 14f);
                if (Th.Skin)
                {
                    // Skin: the top bar and the active filters on one paper sheet
                    var head = new VisualElement { name = "nfhub-head" };
                    Ui.Column(head);
                    Th.Sheet(head);
                    Ui.Pad(head, 14f, 10f);
                    Ui.Margin(head, 0f, 0f, 0f, 10f);
                    head.style.flexShrink = new StyleFloat(0f);
                    head.Add(BuildTopBar());
                    head.Add(BuildChipsRow());
                    _tree.Add(head);
                }
                else
                {
                    _tree.Add(BuildTopBar());     // mode, name, FILTERS, count, paging, close
                    _tree.Add(BuildChipsRow());   // the active filters, each removable
                }
                // 0.10.20: NFHub's own tabs, right above the column titles (and above a detail page). Skin: the tabs and the
                // list (or the page) on one paper sheet, not the tabs on the desk between two sheets
                var body = new VisualElement { name = "nfhub-body" };
                Ui.Column(body);
                body.style.flexGrow = new StyleFloat(1f);
                Th.Sheet(body);   // off while the filter screen is open (Open/CloseFilterPanel): the desk, as it was
                _body = body;
                body.Add(BuildTabRow());
                var content = new VisualElement { name = "nfhub-content" };
                Ui.Row(content, center: false);
                content.style.flexGrow = new StyleFloat(1f);
                _resultsCol = BuildResults();
                content.Add(_resultsCol);
                _detailCol = BuildDetail();   // shown in place of the results when a row is clicked
                content.Add(_detailCol);
                _sdetailCol = BuildStaffDetail();   // the same, for a staff row
                content.Add(_sdetailCol);
                _filterPanel = BuildFilterPanel();   // the big filter screen, over the list
                content.Add(_filterPanel);
                _cmpPanel = BuildCompare();   // 0.10.28: Compare, over the list or the page (HubCompare.cs)
                content.Add(_cmpPanel);
                AddNote(content);   // 1.0.1 (own try): NOTE, the same way (HubNote.cs)
                body.Add(content);
                _tree.Add(body);
                ShowModeSections();
            }
            else ResetRepeatButtons();   // 0.10.18: a hold cut short by the last close must not carry over
            _tree.style.left = new StyleLength(left);   // 1.0.1 (M7): both, on every open (the skin may have changed since)
            _tree.style.top = new StyleLength(top);
            _root = _tree;
            PlaceRoot(main);   // 0.10.28: right above FM's screens, under FM's menus, dropdowns and dialogs (was: over everything)
            _layerChecked = false;
            RefreshAll();   // name box, chips, steppers and sort headers show the remembered filters
            TabsAfterBuild();   // 0.10.28: a tab set brought back while closed - its FIND text and the tree

            _panelsAtOpen.Clear();
            foreach (var p in VisiblePanels(main)) _panelsAtOpen.Add(p);
            _settlePasses = 0;   // 0.10.28: the screen watcher settles again (FmNavigated)
            _overBaseTaken = false;
            _overBase.Clear();
            _overMissing = 0;
            _fmPopupWas = false;   // an FM menu already open at this open counts as opening (its log line, TabsCheck)
            _openedAt = Time.realtimeSinceStartup;
            _overLoggedSig = null;   // the base is logged once per open (and again when it changes)
            _overRetake = null;
            _tabCheckAt = _openedAt + 60f;   // 0.10.28: the 60 s tabs check (T6)
            PlaceFromTab(ShownTab);   // 0.10.17: back on the page of the row opened last (a trip to FM's profile kept your place); per tab (0.10.20)
            MemReader.RefreshIndexIfOlderThan(300);
            MemReader.RereadIfNewMonth(GameDate.Today);   // 0.10.14: new youth players join in a new in-game month
            MemReader.RefreshListedIfOlderThan(60);   // transfer / loan listings move on while the save plays
            Log.W($"NFHub opened ({MemReader.All?.Length ?? 0} players indexed, memory {MemReader.State}, " +
                  $"in-game date {(GameDate.Today.HasValue ? GameDate.Today.Value.ToString("yyyy-MM-dd") : "unknown")}, references {(Game.CanMakeReferences ? "on" : "off")})");
            Requery();
            ShowShownTabPage(showTabPage);   // 0.10.20: the page open in the tab when NFHub closed
        }

        static volatile bool _typing;
        static int _typingLogs;

        /// An NFHub text box (name, or the filter screen's FIND) has the keyboard focus: FM's shortcuts pause.
        /// Kept by UpdateTyping (first thing every frame); false whenever NFHub is closed.
        public static bool Typing => _typing;

        // NFHub's own block on FM's shortcut action maps (its own key: FM's blocks and NFHub's never undo each other)
        static Il2CppSystem.Object _typingOwner;
        static SI.Input.InputRequestKey _typingKey;
        static SI.Input.InputManager _blockedOn;   // the InputManager the maps were blocked on
        static string[] _blockedMaps;              // null = NFHub holds no block

        /// From the runner, first thing every frame, in its own try (an exception elsewhere can't freeze it).
        /// Typing in NFHub must not trigger FM's keyboard shortcuts ("H" opened FMPedia in 0.9.1). FM's own edit boxes
        /// call InputManager.OnExclusiveInputBegin/End (native disassembly of BindableEditBox.OnEditStarted / OnEditEnded),
        /// which in FM's GameInputManager block / unblock the action maps in m_actionMapsToDisableOnExclusiveInput
        /// ("GameWorld" - FMPedia and the page shortcuts - and "Navigation") under ONE shared key and flag. NFHub must
        /// not share that switch (its End would clear FM's own block and vice versa), so it blocks the same maps
        /// under its own InputRequestKey; FM keeps a set of keys per action, and an action stays disabled while any
        /// key blocks it. FM's input dispatcher also checks FMNavigationManager.IsEditingText() (Hooks.cs TypingHooks).
        public static void UpdateTyping()
        {
            bool mp = false;
            MyPresetBoxFocused(ref mp);   // 0.10.28: the own-preset name box (Part B, HubSaved.cs hook)
            if (IsOpen && CaretInName()) _nameTypeFrame = Time.frameCount;   // 1.0.1 (S18)
            bool t = IsOpen && (HasFocus(_name) || (FilterPanelOpen && (HasFocus(_filterSearch) || FocusedNumBox() != null)) || mp || NoteHasFocus());   // 1.0.1: the note
            if (t == _typing) return;
            _typing = t;
            if (t) BlockFmShortcuts(); else UnblockFmShortcuts();
        }

        static void BlockFmShortcuts()
        {
            if (_blockedMaps != null) return;
            try
            {
                var im = SI.Core.ManualSingleton<SI.Input.InputManager>.Instance;
                if (im is null) return;
                if (_typingOwner is null) _typingOwner = new Il2CppSystem.Object();
                if (_typingKey is null) _typingKey = new SI.Input.InputRequestKey(_typingOwner, "NFHubTyping");
                string[] names = null;
                try { var arr = im.TryCast<FM.Input.GameInputManager>()?.m_actionMapsToDisableOnExclusiveInput; if (!(arr is null)) names = arr.ToArray(); }
                catch { }
                if (names == null || names.Length == 0) names = new[] { "GameWorld", "Navigation" };
                var done = new List<string>();
                _blockedOn = im;
                foreach (var n in names)
                {
                    if (string.IsNullOrEmpty(n)) continue;
                    try { im.BlockActionMap(_typingKey, n); done.Add(n); _blockedMaps = done.ToArray(); }   // recorded at once: an
                    catch (Exception e) { Log.ErrOnce("NFHub block action map " + n, e); }                  // exception later can't orphan it
                }
                if (_typingLogs++ < 3) Log.W($"NFHub typing: FM shortcuts paused (action maps blocked: {string.Join(", ", done)})");
            }
            catch (Exception e) { Log.ErrOnce("NFHub typing block", e); }
        }

        static void UnblockFmShortcuts()
        {
            _typing = false;
            var maps = _blockedMaps;
            var im = _blockedOn;
            _blockedMaps = null;
            _blockedOn = null;
            if (maps == null || im is null || _typingKey is null) return;
            foreach (var n in maps)
            {
                try { im.UnblockActionMap(_typingKey, n); }
                catch (Exception e) { Log.ErrOnce("NFHub unblock action map " + n, e); }
            }
        }

        static bool HasFocus(TextField f)
        {
            try
            {
                if (f is null || f.panel is null) return false;
                var fe = f.focusController?.focusedElement;
                var ve = fe?.TryCast<VisualElement>();
                for (int i = 0; i < 8 && !(ve is null); i++, ve = ve.parent)   // the focus sits on the box's inner text element
                    if (Ui.Same(ve, f)) return true;
            }
            catch { }
            return false;
        }

        // 1.0.1 (S18): Esc while typing in the name box only leaves the box and keeps the text; it closed the page or NFHub, and
        // Unity's TextField put back the text the box had when it got the focus. Either can see the key first (the number
        // boxes: Unity did, in the same frame; NumBoxTick), so the frames around it count.
        static int _nameTypeFrame = -100;   // the last frame the caret was in the name box
        static int _nameEscFrame = -100;    // the frame an Esc left it
        static int _nameEscLogs;

        /// The caret is in the name box: the focus is on its inner text element (Enter and Esc move it to the box itself).
        static bool CaretInName() => CaretIn(_name);

        static bool CaretIn(TextField f)
        {
            try
            {
                if (!HasFocus(f)) return false;
                Focusable leaf = null;
                try { leaf = f.focusController.GetLeafFocusedElement(); }
                catch { return true; }   // not readable (FocusedNumBox logs it): the box has the focus
                var ve = leaf?.TryCast<VisualElement>();
                return ve is null || !Ui.Same(ve, f);
            }
            catch { return false; }
        }

        /// This frame's Esc, when the caret is in the name box or was up to 2 frames ago: leave the box, keep what was typed.
        static bool EscLeftNameBox()
        {
            int ago = Time.frameCount - _nameTypeFrame;
            if (_name is null || ago < 0 || ago > 2) return false;
            _nameTypeFrame = -100;
            _nameEscFrame = Time.frameCount;
            try
            {
                var v = _name.value ?? "";
                if (v != F.Name)
                {
                    if (ago == 0) { F.Name = v; _dirty = true; }   // typed since the last look; Unity hasn't seen the key yet
                    else _name.value = F.Name;                     // Unity saw it first and put the old text back
                }
                _name.Blur();
            }
            catch (Exception e) { Log.ErrOnce("NFHub name box Esc", e); }
            if (_nameEscLogs++ < 4) Log.W($"NFHub name box: Esc left the box, the text stays ({(ago == 0 ? "NFHub saw the key first" : $"FM's text box saw the key first: the caret was gone for {ago} frame(s)")})");
            return true;
        }

        /// Called every frame from the plugin's runner.
        public static void Tick(bool escPressed, bool enterPressed = false)
        {
            FaceDropsTick();   // 0.10.23: FM pictures the pages let go of are unbound here, never inside FM's callbacks
            TabsSavedTick();   // 0.10.28 (own try): a save's first list brings its tab set back - open (a tab switch) or closed (data only)
            PlayerListTick();   // 1.0.1 (own try): and the user's list (HubList.cs), by the career id settled there
            if (!IsOpen)
            {
                // FM dropped our tree without a Close (e.g. its root was rebuilt): release what the
                // open hub still holds. After a normal Close all of these are already empty.
                if (_rowKeys.Count > 0 || DetailOpen || _selfTestKey.m_key != 0 || _boardAsks.Count > 0 || _valueAsks.Count > 0 || _natKeys.Count > 0 || _ngAsks.Count > 0 || _ptLearnKeys.Count > 0
                    || _noteOpen   // 1.0.1: its text is taken and saved
                    || _cmpOpen)   // 0.10.28: Compare left open (Close closes it, so this runs once)
                {
                    try { Close("NFHub detached by FM"); }
                    catch (Exception e) { Log.ErrOnce("Hub detach", e); }
                }
                return;
            }
            try
            {
                // 0.10.28: FM's menus, dropdowns and dialogs show over NFHub now (PlaceRoot): an Esc while one is open - or
                // was, a frame or two ago (FM closes it on the key before this runs) - is FM's, not NFHub's
                FmPopupTrack();
                if (escPressed && _layerAfter != null)
                {
                    int ago = Time.frameCount - _fmPopupFrame;   // 0: open now (FmPopupTrack just looked)
                    if (ago <= 2)
                    {
                        escPressed = false;
                        if (_escToFmLogs++ < 3)
                            Log.W(ago == 0 ? $"key: Esc left to FM's open {_fmPopupWhat} (NFHub stays as it is)"
                                           : $"key: Esc left to FM - its {_fmPopupWhat} closed on the key {ago} frame(s) before NFHub saw it (NFHub stays as it is)");
                    }
                }
                NumBoxTick(enterPressed, escPressed);   // 0.10.18: the steppers' number boxes, before Esc (it cancels an edit in a box)
                bool taken = false;
                MyPresetKeys(enterPressed, escPressed, ref taken);   // 0.10.28: the own-preset save strip's keys (Part B, HubSaved.cs hook)
                if (escPressed)
                {
                    if (CancelNumBoxEdit()) { }   // 0.10.18: Esc in a number box drops the edit
                    else if (EscEndedNumBoxEdit()) { }   // 0.10.21: ...also when Unity's box took the key first
                    else if (taken) { }   // 0.10.28: Esc closed the save strip only
                    else if (EscLeftNameBox()) { }   // 1.0.1 (S18): Esc while typing a name leaves the name box only
                    else if (EscLeftNote()) { }   // 1.0.1: Esc while typing the note leaves its box only
                    else if (FilterPanelOpen) DoneFilterPanel();   // Esc closes the filter screen first (over a page: back to it)
                    else if (NoteOpen) CloseNote("Esc");   // 1.0.1
                    else if (CompareOpen) CloseCompare("Esc");   // 0.10.28: then Compare (back to the page or the list under it)
                    else if (DetailOpen) CloseDetail();       // then the player detail (back to the results)
                    else { Close("Esc"); return; }
                    // 0.10.28: FM gets the same key (its Esc is Navigation/CloseCardPC, Global/Cancel): if it closes the
                    // profile under NFHub on it, that's not the user moving FM - the screen watcher settles again
                    ReSettle();
                }
                float now = Time.realtimeSinceStartup;
                NoteTick();   // 1.0.1 (own try): what is typed in NOTE is kept
                FilterPanelTick();   // the filter screen's search box narrows it as the user types
                CompareTick(now);   // 0.10.28: Compare follows a new player list / in-game date; FM's values as rows and pages get them
                RoleCellsTick(now);   // 0.10.23: the ROLE column's ≈ numbers follow the team, FM's date and the check
                BoardTick(now);   // staff mode: who on the next pages sits on a board (they drop out of the list)
                ValueTick(now);   // VALUE sort: FM's values for the whole list, then the list sorted by them
                PlayingTick(now);   // 0.10.23: PLAYING TIME answers against the contract in memory
                NewgenTick(now);   // 0.10.22 check: FM's "Regenerated" for a sample, for diag/newgen_check_*.tsv
                FaceTick(now);   // 0.10.23: FM's own picture on a page whose person the face pack has no photo of
                UpdateNoteTick();   // 0.10.9: the update check's word in the top bar
                ClubTick(now);    // CLUB mode: which club the manager runs
                if (DetailTick(now)) return;   // closed after opening a profile
                if (!(_name is null))
                {
                    var v = _name.value ?? "";
                    // 1.0.1 (S18): the caret has just left the box: the text may be the old one Unity put back on an Esc that
                    // NFHub sees a frame later (EscLeftNameBox) - read 2 frames on; right after that Esc, it is Unity's
                    int typed = Time.frameCount - _nameTypeFrame, esc = Time.frameCount - _nameEscFrame;
                    if (v != F.Name && esc >= 0 && esc <= 2) _name.value = F.Name;
                    else if (v != F.Name && typed != 1 && typed != 2)
                    {
                        bool other = v.Trim() != (F.Name ?? "").Trim();
                        F.Name = v;
                        _dirty = true;
                        if (++_nameLogs <= 5) Log.W($"NFHub name box: '{v}'");
                        if (other) ShowNewList("name box");   // 1.0.1 (M3): a page or Compare in front of the list goes
                    }
                }
                // 0.10.20: a new tab made before the list was read gets WOMEN now if every player is a woman (else MEN stays).
                // review R3-1: only once TabsSavedTick handled this list (it can be published mid-frame, after the top of
                // Tick): the tabs' plan sees them as they were, not with this frame's gender
                if (_gender == NewTabWaits && MemReader.All != null && MemReader.IndexVersion == _tabListVer)
                {
                    _gender = NewTabGender();
                    if (_gender != 1) { PaintGender(); RefreshTree(); _dirty = true; }
                }
                // data changes re-run the query but keep the page; filter changes go back to page 1
                if (!ReferenceEquals(MemReader.All, _queriedAll)) _autoDirty = true;
                if (_staffMode && !ReferenceEquals(MemReader.Staff, _queriedStaff)) _autoDirty = true;
                // listings read again (1.0.1 (M4): the contract end dates with them; (S11): a shown player FM gives no club)
                if (MemReader.ListedStamp != _listedAtQuery && (MemReader.ListedEnds || F.LoanListed || F.TransferListed || _sort == SortKey.Playing || F.ContractMonths > 0 || _sort == SortKey.Contract || _clubless.Count > 0) && !_staffMode) _autoDirty = true;
                if (!_staffMode && F.TooGood && !OneClub && TooGoodKey() != _tgKeyQ) _autoDirty = true;   // 0.10.28: your club, its level or the rule changed (HubTooGood.cs)
                if (GameDate.Today != _dateAtQuery) _autoDirty = true;      // ages became available or moved on (age filter, growth from 28)
                if (Game.CanMakeReferences != _refsAtRender && !_dirty && !_autoDirty) RenderPage(); // club/nation/value on or off
                ListStaleTick();   // 1.0.1: LIST again once the page that changed it is closed
                TabPageWaitTick();   // 0.10.28 (T22): a page held while the list was read opens again now it is there
                if ((_dirty || _autoDirty) && now >= _nextQuery)
                {
                    bool keepPage = !_dirty;
                    _dirty = _autoDirty = false;
                    _nextQuery = now + 0.15f;
                    Requery(keepPage);
                }
                ScrollToRowIfAsked();   // 0.10.17: the row opened last, once the list is laid out
                FetchVisibleRows();   // rows scrolled into view ask FM for their club / value / job now
                if (Th.Skin && now - _openedAt > 1.5f && _rows.Count > 0)
                    Th.LookCheck(("text", _status), ("names", _rows[0].Name), ("numbers", _rows[0].CA), ("captions", _hdrPos), ("count", _count));
                Th.ScrollTick();   // Skin: once a bar is shown, FM's style sheet or NFHub draws them
                PaintPager();   // 1.0.1 (N2)
                if (now >= _nextWatch)
                {
                    _nextWatch = now + 0.3f;
                    var main = Ui.MainRoot();
                    if (now - _openedAt < 0.75f || _settlePasses < 3)
                    {
                        // panels can still be finishing a transition right after the click: re-snapshot (0.10.28: at
                        // least 3 passes too, so a slow frame can't skip it)
                        _settlePasses++;
                        if (!(main is null)) foreach (var p in VisiblePanels(main)) _panelsAtOpen.Add(p);
                    }
                    else
                    {
                        var moved = FmNavigated();
                        if (moved != null) { Close("FM navigated: " + moved); return; }
                    }
                    UpdateStatus();
                    CheckSelfTestTimeout(now);
                    if (!_layerChecked && now - _openedAt >= 1f)   // 0.10.28: laid out by now - do clicks on NFHub reach it?
                    {
                        try { LayerClickCheck(); }
                        catch (Exception e) { _layerChecked = true; Log.ErrOnce("NFHub layer click check", e); }
                    }
                    if (now >= _tabCheckAt) { _tabCheckAt = now + 60f; TabsCheck(); }   // 0.10.28 (T6): tabs.txt when the tabs changed (own try)
                    // 0.10.28: the FILTERS note of Too good for club follows the club / rule also with the switch off (no
                    // query then re-runs it); its own text check keeps an unchanged note from being set again
                    if (FilterPanelOpen)
                    {
                        try { UpdateTooGoodNote(); }
                        catch (Exception e) { Log.ErrOnce("NFHub too good note tick", e); }
                    }
                }
            }
            catch (Exception e) { Log.ErrOnce("Hub tick", e); }
        }

        /// FM's shown screens: the panels in FM's screen layers (FmWatchLayers) that are on screen. Since FM's 9 Dec 2026
        /// update FM no longer marks them '.panel--visible' (0 of the 10 UI dumps after it have the class; every one before
        /// it does), so NFHub looks at the layers' own children (FM keeps one Panel per layer there: #SquadScreen in
        /// #MenuBody, #PlayerReport in #ReportBody, ...; a hidden one sits at x -50000 with no size). Before 0.10.28 the
        /// old class test found nothing after that update, and FM moving to another screen no longer closed NFHub.
        static List<IntPtr> VisiblePanels(VisualElement main)
        {
            var res = new List<IntPtr>();
            foreach (var s in ScreenPanels(main)) if (s.Shown) res.Add(s.Ptr);
            return res;
        }

        /// The screen layers watched: FM's screens and profiles (all under NFHub). Not FM's top bar, its pop-up layers
        /// (a menu, the Save processing card, a Quit? dialog, a loading screen don't close NFHub) or the watermark.
        static readonly string[] FmWatchLayers = { "FullscreenMatchSimulation", "MenuBody", "MenuBodyMatch", "Menu", "ReportBody", "Report", "CardBody", "Card" };
        /// Of those, the ones FM opens over a screen and closes again (a profile, a tool): one closing while NFHub is open
        /// is the user moving FM too (FM's Back, a top-bar tab of the screen under it). Not #CardBody / #Card: empty in
        /// every UI dump, so what FM shows there (and whether it goes away by itself) isn't known.
        static readonly string[] FmOverLayers = { "ReportBody", "Report" };

        struct ScreenPanel { public IntPtr Ptr; public string Name, Layer; public bool Shown, Over; }

        /// FM's screen panels now: the '.panel' children of the watched layers that are there (displayed, visible, 50 px
        /// or bigger, not parked off screen). Shown: also not faded out (opacity) - FM cross-fades screens.
        static List<ScreenPanel> ScreenPanels(VisualElement main)
        {
            var res = new List<ScreenPanel>();
            if (main is null) return res;
            try
            {
                int n = main.hierarchy.childCount;
                for (int i = 0; i < n; i++)
                {
                    var layer = main.hierarchy.ElementAt(i);
                    if (layer is null || Ui.Same(layer, _root)) continue;
                    string ln = null;
                    try { ln = layer.name; } catch { }
                    if (ln == null || Array.IndexOf(FmWatchLayers, ln) < 0) continue;
                    bool over = Array.IndexOf(FmOverLayers, ln) >= 0;
                    int m = layer.hierarchy.childCount;
                    for (int j = 0; j < m; j++)
                    {
                        var c = layer.hierarchy.ElementAt(j);
                        // only FM's screen panels (every child of these layers in the 17 UI dumps is 'Panel .panel'):
                        // a menu or tip FM might put in one of them must not count as a new screen
                        if (c is null || !c.ClassListContains("panel") || !Present(c, 50f)) continue;
                        string cn = null;
                        try { cn = c.name; } catch { }
                        res.Add(new ScreenPanel
                        {
                            Ptr = c.Pointer,
                            Name = string.IsNullOrEmpty(cn) ? "(unnamed in #" + ln + ")" : cn,
                            Layer = ln,
                            Shown = Shown(c, 50f),
                            Over = over,
                        });
                    }
                }
            }
            catch { }
            return res;
        }

        /// e is on screen: displayed, visible, at least min px each way, not parked off screen (FM's hidden panels sit at
        /// x -50000). Opacity not looked at.
        static bool Present(VisualElement e, float min)
        {
            if (e is null) return false;
            try
            {
                var b = e.worldBound;
                if (float.IsNaN(b.width) || float.IsNaN(b.x) || b.width < min || b.height < min || b.x < -10000f || b.y < -10000f) return false;
                var rs = e.resolvedStyle;
                return rs.display != DisplayStyle.None && rs.visibility != Visibility.Hidden;
            }
            catch { return false; }
        }

        /// Present and not faded out.
        static bool Shown(VisualElement e, float min)
        {
            if (!Present(e, min)) return false;
            try { return e.resolvedStyle.opacity > 0.01f; }
            catch { return false; }
        }

        static int _settlePasses;   // watch passes since open that re-took the snapshot (at least 3, and 0.75 s)
        static float _overHoldUntil;   // the base is taken again after this (FM's processing card, an Esc NFHub used)
        static string _overRetake;   // why the base is being taken again, for its log line (null: first one this open)
        static string _overLoggedSig;   // the base logged last in this open
        static int _overBaseLogs;

        /// NFHub used an Esc and stays open (FM got the key too): the base is taken again 0.9 s later, so a profile FM
        /// closes on that key just drops out of it. The new-panel rule keeps running (an FM tab clicked meanwhile
        /// still closes NFHub). Not known: whether FM's Esc can bring up a new FM screen under NFHub (it would close it).
        static void ReSettle()
        {
            _overBaseTaken = false;
            _overBase.Clear();
            _overMissing = 0;
            _overHoldUntil = Math.Max(_overHoldUntil, Time.realtimeSinceStartup + 0.9f);
            _overRetake = "after an Esc";
        }
        static readonly List<ScreenPanel> _overBase = new();   // the profiles / tools over FM's screen once settled
        static bool _overBaseTaken;
        static int _overMissing;   // watch passes in a row a _overBase panel was gone

        /// The user moved FM to another screen (an FM tab, link, menu item, search result, Back): a new screen panel
        /// appeared, or a profile / tool NFHub was opened over has closed (gone or parked on 2 watch passes in a row - a
        /// fade alone doesn't count). Returns what happened (for the log), or null.
        static string FmNavigated()
        {
            var main = Ui.MainRoot();
            if (main is null) return null;
            try
            {
                var now = ScreenPanels(main);
                foreach (var s in now)
                    if (s.Shown && !_panelsAtOpen.Contains(s.Ptr)) return "new panel " + s.Name;
                // FM's processing card (Continue, Save) or a loading screen up: FM may close a profile itself then - the
                // base is taken again 0.6 s after it is gone (a profile closed meanwhile just drops out)
                float t0 = Time.realtimeSinceStartup;
                FindPopupLayers(main);
                if (AnyShownChild(_procLayer) || AnyShownChild(_loadLayer))
                {
                    _overHoldUntil = Math.Max(_overHoldUntil, t0 + 0.6f);
                    _overRetake = "after FM's processing card";
                }
                if (t0 < _overHoldUntil) { _overBaseTaken = false; _overBase.Clear(); _overMissing = 0; return null; }
                // FM's whole screen gone (window minimized, display change): not the user moving FM - wait (and take no
                // base then: it would be empty and watch nothing)
                bool under = false;
                foreach (var s in now) if (!s.Over) { under = true; break; }
                if (!under) return null;
                if (!_overBaseTaken)
                {
                    _overBaseTaken = true;
                    _overBase.Clear();
                    foreach (var s in now) if (s.Over && s.Shown) _overBase.Add(s);   // one the user can see (not one fading out)
                    _overMissing = 0;
                    string sig = string.Join(",", _overBase.Select(b => b.Ptr.ToString()));
                    if (_overBase.Count > 0 && sig != _overLoggedSig && _overBaseLogs++ < 30)
                        Log.W("NFHub watch: over " + string.Join(", ", _overBase.Select(b => b.Name + " (#" + b.Layer + ")"))
                            + (_overRetake != null ? " (taken again " + _overRetake + ")" : "") + " - NFHub closes when FM closes it (FM's Back)");
                    _overLoggedSig = sig;
                    _overRetake = null;
                    return null;
                }
                string gone = null;
                foreach (var b in _overBase)
                {
                    bool there = false;
                    foreach (var s in now) if (s.Ptr == b.Ptr) { there = true; break; }
                    if (!there) { gone = b.Name; break; }
                }
                if (gone == null) { _overMissing = 0; return null; }
                if (++_overMissing < 2) return null;
                return gone + " closed (FM's Back or another screen)";
            }
            catch { }
            return null;
        }

        // ------------------------------------------------------------ where NFHub sits among FM's layers (0.10.28)

        /// FM's main screen is a stack of layers, bottom to top (the UI dumps): ... #MenuTitle (the top bar), #MenuBody (a
        /// screen), #MenuBodyMatch, #Menu, #ReportBody / #Report (a profile), #CardBody / #Card, then FM's pop-up layers:
        /// #Overlay, #Tooltip, #Ribbon, #Tutorial, #ModalDialog (Quit game?), #Notification, #ProcessingCard, the loading
        /// screens, #Watermark / #Version and #FloatingElement (the top-bar menus - the gear's Save / Quit -, dropdowns and
        /// hover cards). NFHub goes right above the highest screen layer found, so FM's pop-ups stay over it. Before 0.10.28
        /// it went over everything: the gear's menu opened behind it (you had to close NFHub to see it).
        static readonly string[] FmScreenLayers = { "MenuTitle", "MenuBody", "MenuBodyMatch", "Menu", "ReportBody", "Report", "CardBody", "Card" };
        /// FM's short-lived layers over NFHub: while one is up FM blocks its own screens too, on purpose. The click check
        /// only logs them; FmPopupFind looks at two of them.
        static readonly string[] FmPopupLayers = { "FloatingElement", "ModalDialog", "Notification", "ProcessingCard", "LoadingScreen", "ProfanityLoadingScreen", "Tutorial" };
        static bool _layerLogged, _layerOkLogged;
        static int _layerTopLogs;
        static bool _layerChecked;   // this open: LayerClickCheck ran
        static string _layerAfter;   // the FM layer NFHub went right above on this open (null: over everything)

        static int _smallLogs;
        static bool _sideLogged;

        /// 1.0.1 (M7): where NFHub's page starts in FM's main root. FM's top bar (#MainNav) across the top: under it, from
        /// the left edge (as always). A skin can turn #MainNav into a full-height side column (NF Sky's sidebar): its
        /// bottom edge is the bottom of the screen, and NFHub opened below it. Then the page takes FM's screen area
        /// (#MenuBody), else it starts right of the column. A place that can't be right: 54 px down, as without #MainNav.
        static void PagePlace(VisualElement main, out float left, out float top)
        {
            left = 0f;
            top = 54f;
            try
            {
                var nav = Ui.Q(main, "MainNav", null);
                if (nav is null) return;
                Rect m = main.worldBound, n = nav.worldBound;
                bool Fits(float x, float y) => x >= 0f && x <= m.width * 0.5f && y >= 0f && y <= m.height * 0.5f;   // (NaN: no)
                if (!(n.height > n.width * 1.5f))
                {
                    float y = n.yMax - m.y;
                    if (Fits(0f, y)) top = y;
                    return;
                }
                float sx = n.xMax - m.x, sy = 0f;
                string by = "beside #MainNav";
                var body = Ui.Q(main, "MenuBody", null);
                if (!(body is null))
                {
                    Rect b = body.worldBound;
                    // (right of the column: a body that also lies under it isn't the free area)
                    if (b.width >= 200f && b.height >= 200f && b.x >= n.xMax - 1f && Fits(b.x - m.x, b.y - m.y)) { sx = b.x - m.x; sy = b.y - m.y; by = "FM's #MenuBody"; }
                }
                bool ok = Fits(sx, sy);
                if (ok) { left = sx; top = sy; }
                if (_sideLogged) return;
                _sideLogged = true;
                Log.W($"NFHub place: FM's #MainNav is a side column ({n.width:0} x {n.height:0} of {m.width:0} x {m.height:0}) - NFHub starts at {left:0},{top:0} ({(ok ? by : "no sane place beside it")})");
            }
            catch (Exception e) { Log.ErrOnce("NFHub page place", e); }
        }

        /// 1.0.1 (M7): NFHub laid out too small to use (it can look as if NFHUB did nothing): say so, the first few times.
        static void SmallPageLog()
        {
            var r = _root.worldBound;
            if (r.width >= 200f && r.height >= 200f) return;
            if (_smallLogs++ < 5) Log.W($"NFHub place: NFHub is only {r.width:0} x {r.height:0} px, at {r.x:0},{r.y:0} - a skin may have moved FM's top bar (#MainNav)");
        }

        /// Where the highest of FM's screen layers is among the main root's parts (-1: none there), and its name.
        static int TopScreenLayer(VisualElement main, out string name)
        {
            int at = -1, n = main.hierarchy.childCount;
            name = null;
            for (int i = 0; i < n; i++)
            {
                string nm = null;
                try { nm = main.hierarchy.ElementAt(i).name; } catch { }
                if (nm != null && Array.IndexOf(FmScreenLayers, nm) >= 0) { at = i; name = nm; }
            }
            return at;
        }

        /// 1.0.1 (N4): puts a pop-up of NFHub's right above FM's screens, under FM's menus, dropdowns and dialogs (as PlaceRoot), and
        /// leaves it when it is there already, with nothing of FM's between. No screen layer found, or another parent: on top of it.
        internal static void PlaceAboveScreens(VisualElement parent, VisualElement pop)
        {
            int at = TopScreenLayer(parent, out _), n = parent.hierarchy.childCount;
            if (at < 0)
            {
                if (pop.hierarchy.parent is null) parent.hierarchy.Add(pop);
                else if (!Ui.Same(parent.hierarchy.ElementAt(n - 1), pop)) pop.BringToFront();
                return;
            }
            for (int i = at + 1; i < n; i++)
            {
                var c = parent.hierarchy.ElementAt(i);
                if (Ui.Same(c, pop)) return;
                string nm = null;
                try { nm = c.name; } catch { }
                if (nm == null || !(nm.StartsWith("nfhub") || nm.StartsWith("capa"))) break;
            }
            if (!(pop.hierarchy.parent is null)) pop.RemoveFromHierarchy();   // (it may have been below that layer: the place is looked up again)
            parent.hierarchy.Insert(TopScreenLayer(parent, out _) + 1, pop);
        }

        /// Attaches _root to FM's main root at its place (above). No screen layer found (another FM build): over everything,
        /// as before.
        static void PlaceRoot(VisualElement main)
        {
            try { if (!(_root.hierarchy.parent is null)) _root.RemoveFromHierarchy(); } catch { }
            int at = -1;
            try
            {
                at = TopScreenLayer(main, out _layerAfter);
                if (at >= 0) main.hierarchy.Insert(at + 1, _root);
            }
            catch (Exception e) { Log.ErrOnce("NFHub layer place", e); at = -1; _layerAfter = null; }
            if (at < 0 || !Ui.Attached(_root))
            {
                _layerAfter = null;
                try { if (!(_root.hierarchy.parent is null)) _root.RemoveFromHierarchy(); } catch { }
                main.Add(_root);
                _root.BringToFront();
            }
            if (_layerLogged) return;
            _layerLogged = true;
            if (_layerAfter == null)
            {
                Log.W("NFHub layer: none of FM's screen layers found - over every FM layer, as before 1.0.0 (FM's menus open behind NFHub)");
                return;
            }
            var above = new List<string>();
            var own = new List<string>();
            try
            {
                int n = main.hierarchy.childCount;
                bool past = false;
                for (int i = 0; i < n; i++)
                {
                    var c = main.hierarchy.ElementAt(i);
                    if (Ui.Same(c, _root)) { past = true; continue; }
                    if (!past) continue;
                    string nm = null;
                    try { nm = c.name; } catch { }
                    if (!string.IsNullOrEmpty(nm) && (nm.StartsWith("nfhub") || nm.StartsWith("capa"))) own.Add("#" + nm);
                    else above.Add(string.IsNullOrEmpty(nm) ? "(unnamed)" : "#" + nm);
                }
            }
            catch { }
            Log.W($"NFHub layer: right above FM's #{_layerAfter}, under {above.Count} layers ({string.Join(" ", above.Take(14))}{(above.Count > 14 ? " ..." : "")})"
                + (own.Count > 0 ? $" and NFHub's own {string.Join(" ", own)}" : "") + " - FM's menus, dropdowns and dialogs show over NFHub");
        }

        /// Once per open, 1 s in (laid out; put off while an FM menu, tip or dialog is up): do clicks on NFHub reach it?
        /// Five points - the middle and the four corners 12 px in (NFHub's own padding there). When one FM layer over NFHub
        /// (not a short-lived pop-up layer) takes 3 or more of them, NFHub goes over every FM layer for this open (FM's
        /// menus then open behind it, as before 0.10.28); anything smaller is only logged.
        static void LayerClickCheck()
        {
            if (_layerAfter == null || _root?.panel is null)
            {
                _layerChecked = true;
                if (!(_root?.panel is null)) SmallPageLog();   // 1.0.1 (M7)
                return;
            }
            var main = Ui.MainRoot();
            if (main is null) { _layerChecked = true; return; }
            if (FmPopupBusy(main)) return;   // again at the next 0.3 s watch
            _layerChecked = true;
            var r = _root.worldBound;
            if (float.IsNaN(r.width) || r.width < 200f || r.height < 200f) { SmallPageLog(); return; }   // 1.0.1 (M7): not silently
            int rootAt = LayerIndex(main, _root);
            if (rootAt < 0) return;
            var pts = new[]
            {
                r.center, new Vector2(r.xMin + 12f, r.yMin + 12f), new Vector2(r.xMax - 12f, r.yMin + 12f),
                new Vector2(r.xMin + 12f, r.yMax - 12f), new Vector2(r.xMax - 12f, r.yMax - 12f),
            };
            var notes = new List<string>();
            var byLayer = new Dictionary<int, int>();
            string topWho = null;
            int topLayer = -1, reached = 0;
            foreach (var p in pts)
            {
                var hit = _root.panel.Pick(p);
                if (hit is null || Within(hit, _root)) { reached++; continue; }
                string who = Who(hit);
                int li = LayerIndex(main, hit);
                if (li < 0) { notes.Add($"{who} at ({p.x:0},{p.y:0}), in another UI document drawn over FM's"); continue; }
                if (li < rootAt) { notes.Add($"{who} at ({p.x:0},{p.y:0}), under NFHub"); continue; }
                string ln = null;
                try { ln = main.hierarchy.ElementAt(li).name; } catch { }
                if (ln != null && Array.IndexOf(FmPopupLayers, ln) >= 0) { notes.Add($"{who} at ({p.x:0},{p.y:0}), an FM pop-up layer (left as it is)"); continue; }
                notes.Add($"{who} at ({p.x:0},{p.y:0})");
                byLayer[li] = byLayer.TryGetValue(li, out int k) ? k + 1 : 1;
                if (byLayer[li] >= 3 && topLayer < 0) { topLayer = li; topWho = who; }
            }
            if (topLayer >= 0)
            {
                _layerAfter = null;
                _root.BringToFront();
                if (_layerTopLogs++ < 3)
                    Log.W($"NFHub layer: FM's {topWho} lies over NFHub and takes its clicks at {byLayer[topLayer]} of {pts.Length} points - NFHub goes over every FM layer for this open (FM's menus open behind it until it is closed)");
                return;
            }
            if (notes.Count > 0) Log.W($"NFHub layer check: {reached} of {pts.Length} points reach NFHub; over it: {string.Join("; ", notes)}");
            else if (!_layerOkLogged) { _layerOkLogged = true; Log.W($"NFHub layer check: clicks reach NFHub at all {pts.Length} points (it sits right above FM's #{_layerAfter})"); }
        }

        // ------------------------------------------------------------ FM's menus and dialogs over NFHub (0.10.28)

        static VisualElement _floatLayer, _modalLayer;   // FM's #FloatingElement and #ModalDialog, found by name
        static VisualElement _procLayer, _loadLayer;   // and #ProcessingCard, #LoadingScreen (FmNavigated)
        static IntPtr _popupLayersOf;   // the main root they were looked up in
        static int _popupLayersCount = -1;   // and its child count then
        static int _fmPopupFrame = -1000;   // the last frame an FM menu, dropdown or dialog was seen open
        static bool _fmPopupWas;
        static string _fmPopupWhat;   // "Type #name .class (in #layer)" of the one open last, for the log
        static int _escToFmLogs, _popupSeenLogs;

        /// Every frame while NFHub is open, before its Esc rule: notes the frame an FM menu / dropdown / dialog is open.
        /// FM closes its menu on Esc in its input update, before NFHub's Update sees the key (FM took Esc first 3 of 3
        /// and 5 of 5 times in the number-box tests): the frame before tells NFHub the Esc was FM's.
        static void FmPopupTrack()
        {
            if (_layerAfter == null) { _fmPopupWas = false; return; }
            var open = FmPopupFind();
            if (!(open is null))
            {
                _fmPopupFrame = Time.frameCount;
                if (!_fmPopupWas)
                {
                    _fmPopupWhat = Who(open);   // the text only when it opens, not every frame it stays open
                    if (_popupSeenLogs++ < 5) Log.W($"NFHub: FM's {_fmPopupWhat} opened over NFHub");
                    // the gear's Quit Game is two clicks away now: the shown tab goes to tabs.txt first (only when it changed;
                    // TabsCheck has its own try)
                    TabsCheck("FM menu opened");
                }
            }
            _fmPopupWas = !(open is null);
        }

        /// An FM menu, dropdown or dialog open over NFHub: a child of a .floating-element-root in #FloatingElement that
        /// is not a hover tip (.sitooltip-floating-element), or anything shown in #ModalDialog. Cheap when none is open
        /// (two child counts). Null: none.
        static VisualElement FmPopupFind()
        {
            try
            {
                var main = Ui.MainRoot();
                if (main is null) return null;
                FindPopupLayers(main);
                if (!(_floatLayer is null) && _floatLayer.hierarchy.childCount > 0)
                {
                    int n = _floatLayer.hierarchy.childCount;
                    for (int i = 0; i < n; i++)
                    {
                        var c = _floatLayer.hierarchy.ElementAt(i);
                        if (c is null) continue;
                        if (c.ClassListContains("floating-element-root"))
                        {
                            if (!Shown(c, 4f)) continue;   // a root fading out: its menu is closing
                            int m = c.hierarchy.childCount;
                            for (int j = 0; j < m; j++)
                            {
                                var g = c.hierarchy.ElementAt(j);
                                if (g is null || g.ClassListContains("sitooltip-floating-element") || !Shown(g, 4f)) continue;
                                return g;
                            }
                        }
                        else if (!c.ClassListContains("sitooltip-floating-element") && Shown(c, 4f)) return c;
                    }
                }
                if (!(_modalLayer is null) && _modalLayer.hierarchy.childCount > 0)
                {
                    int n = _modalLayer.hierarchy.childCount;
                    for (int i = 0; i < n; i++)
                    {
                        var c = _modalLayer.hierarchy.ElementAt(i);
                        if (Shown(c, 4f)) return c;
                    }
                }
            }
            catch (Exception e) { Log.ErrOnce("NFHub FM popup check", e); }
            return null;
        }

        /// Anything shown in FM's menu / dialog layers now (a hover tip too), or a menu open a moment ago: the click check
        /// waits. A dialog FM keeps parked there (x -50000, like its processing card) doesn't count.
        static bool FmPopupBusy(VisualElement main)
        {
            try
            {
                if (Time.frameCount - _fmPopupFrame <= 10) return true;
                FindPopupLayers(main);
                return AnyShownChild(_floatLayer) || AnyShownChild(_modalLayer);
            }
            catch { }
            return false;
        }

        static bool AnyShownChild(VisualElement layer)
        {
            if (layer is null) return false;
            int n = layer.hierarchy.childCount;
            for (int i = 0; i < n; i++)
                if (Shown(layer.hierarchy.ElementAt(i), 4f)) return true;
            return false;
        }

        /// Looks the two layers up again only when FM's main root or its child count changed, or one of them left it.
        static void FindPopupLayers(VisualElement main)
        {
            int count = main.hierarchy.childCount;
            if (main.Pointer == _popupLayersOf && count == _popupLayersCount
                && (_floatLayer is null || Ui.Same(_floatLayer.hierarchy.parent, main))
                && (_modalLayer is null || Ui.Same(_modalLayer.hierarchy.parent, main))
                && (_procLayer is null || Ui.Same(_procLayer.hierarchy.parent, main))
                && (_loadLayer is null || Ui.Same(_loadLayer.hierarchy.parent, main))) return;
            _popupLayersOf = main.Pointer;
            _popupLayersCount = count;
            _floatLayer = null; _modalLayer = null; _procLayer = null; _loadLayer = null;
            for (int i = 0; i < count; i++)
            {
                var c = main.hierarchy.ElementAt(i);
                string nm = null;
                try { nm = c.name; } catch { }
                if (nm == "FloatingElement") _floatLayer = c;
                else if (nm == "ModalDialog") _modalLayer = c;
                else if (nm == "ProcessingCard") _procLayer = c;
                else if (nm == "LoadingScreen") _loadLayer = c;
            }
        }

        /// The place among main's children of the layer e is in (e itself when it is one); -1: not under main.
        static int LayerIndex(VisualElement main, VisualElement e)
        {
            if (main is null || e is null) return -1;
            VisualElement layer = null;
            for (var x = e; !(x is null); x = x.hierarchy.parent)
                if (Ui.Same(x.hierarchy.parent, main)) { layer = x; break; }
            if (layer is null) return -1;
            int n = main.hierarchy.childCount;
            for (int i = 0; i < n; i++)
                if (Ui.Same(main.hierarchy.ElementAt(i), layer)) return i;
            return -1;
        }

        static bool Within(VisualElement e, VisualElement root)
        {
            for (var x = e; !(x is null); x = x.hierarchy.parent)
                if (Ui.Same(x, root)) return true;
            return false;
        }

        /// "Type #name .class (in #layer)" of an FM element, for the log.
        static string Who(VisualElement e)
        {
            var sb = new StringBuilder();
            try { sb.Append(e.GetIl2CppType().Name); } catch { sb.Append("element"); }
            try { if (!string.IsNullOrEmpty(e.name)) sb.Append(" #").Append(e.name); } catch { }
            try
            {
                var cl = e.classList;
                if (!(cl is null) && cl.Count > 0) sb.Append(" .").Append(cl[0]);
            }
            catch { }
            try
            {
                var main = Ui.MainRoot();
                VisualElement layer = null;
                for (var x = e; !(x is null); x = x.hierarchy.parent)
                {
                    if (Ui.Same(x.hierarchy.parent, main)) { layer = x; break; }
                }
                if (!(layer is null) && !Ui.Same(layer, e)) sb.Append(" (in #").Append(layer.name).Append(')');
            }
            catch { }
            return sb.ToString();
        }

        // ------------------------------------------------------------ query

        static bool _autoDirty;

        static void Requery(bool keepPage = false)
        {
            if (_staffMode) { RequeryStaff(keepPage); return; }
            var all = MemReader.All;
            _queriedAll = all;
            _dateAtQuery = GameDate.Today;
            _listedAtQuery = MemReader.ListedStamp;
            var tg = TooGoodPrepare(all);   // 0.10.28, Too good for club: your club and its level, once per query (null: off, CLUB, no list)
            // 0.10.28, Similar players: the shown list's target (built again, with every score, when he, his position, the
            // list or the role tables' state changed). Its sort goes when the target went or isn't in the list read now -
            // not while the list is still being read
            var sim = SimPrepare(all);
            // 0.10.28, Risers and fallers: CHANGE sorts while FILTERS' CA change is on; off, the sort goes back first (ChgOffSort
            // may give SIMILAR or ROLE: the two lines below check those again)
            if (_sort == SortKey.CaChange && (_staffMode || F.ChangeDir == 0)) SetSort(ChgOffSort, true);
            if (_sort == SortKey.Similar && (F.SimIdx < 0 || (all != null && sim == null))) SortBack(SimOffSort);
            // 0.10.23, before sorting: the role went (a chip, a preset, a tab) or the tables don't match this FM - not while the
            // list is still being read (no list: RoleModelOk is false then, and the sort would be lost for good)
            if (_sort == SortKey.PlayerRole && (F.RolePhase < 0 || RoleTablesOff)) SortBack(RoleOffSort);
            var res = new List<PlayerInfo>(4096);
            bool natList = NationList;   // 0.10.19: CLUB for a national-team manager = his nation's players
            bool myList = _listMode;     // 1.0.1: LIST = the players the user put on it, men and women
            if (myList)
            {
                // the user took someone off (or put him on) while a page covered LIST: the place follows the marked row, or stays
                // (_results is still the old list here). keepPage: not after a filter change, a mode or a tab switch
                if (_plStale && keepPage && !_placeOnOpen) { RememberPlace(); _placeOnOpen = true; }
                _plStale = false;
            }
            int onlyClub = _clubMode && !natList ? _myClub : -2;   // CLUB: the manager's club; none until it is known (-1 would be the free agents)
            int onlyNation = natList ? _myNation : -1;
            if (all != null && onlyClub != -1)
            {
                string q = MemReader.FoldText(F.Name.Trim());
                // personality keys (0.9.22) aren't in the attribute table: pers = their index in Personality.Names, the
                // value is the stored 1-20 itself; attribute keys: idx into the record, shown on FM's scale (Display)
                var attrs = Enumerable.Range(0, AttrSlots).Where(j => F.AttrKey[j] != null && F.AttrMin[j] > 0)
                    .Select(j => (key: F.AttrKey[j], min: F.AttrMin[j], pa: F.AttrPa[j]))
                    .Where(a => MemReader.AttrIndex.ContainsKey(a.key) || PersIndex(a.key) >= 0)   // an unknown key filters nothing
                    .Select(a => (idx: MemReader.AttrIndex.TryGetValue(a.key, out var ai) ? ai : -1, pers: PersIndex(a.key), min: a.min, max: LowerIsBetter(a.key),
                                  atPa: a.pa && Model.Grows(a.key) ? Model.WeightTable(a.key) : null))   // 1.0.1: "at PA" (null: the value now)
                    .ToArray();
                bool anyAtPa = attrs.Any(a => a.atPa != null);
                bool anyPos = F.Pos.Any(x => x);
                bool ageKnown = GameDate.Today.HasValue;
                bool ageFilter = ageKnown && (F.AgeMin > 14 || F.AgeMax < AgeTop);
                var persLabels = F.PersLabels.Count > 0 ? F.PersLabels : null;
                var persBuf = new byte[8];
                int detIdx = MemReader.AttrIndex["Determination"], leadIdx = MemReader.AttrIndex["Leadership"];
                // growth counts only below FM's "done growing" age (Model.GrowthEndAge), so the growth filter,
                // "FM underrates" and the growth sort need each player's age too; so do the personality labels
                // (Model Professional and the leader labels only from 23)
                bool needAge = ageFilter || F.GrowthMin > 0 || F.UnderMin > 0 || _sort == SortKey.Growth || persLabels != null || anyAtPa;
                var grow = _sort == SortKey.Growth ? new Dictionary<PlayerInfo, int>(4096) : null;
                // contract ends within N months of the in-game date (waits for the date, like the age filter);
                // free agents and contracts without an end date are left out
                int contractBy = F.ContractMonths > 0 && ageKnown ? ContractKey(GameDate.Today.Value.AddMonths(F.ContractMonths)) : 0;
                var nations = F.Nations.Count > 0 ? F.Nations : null;
                var clubs = !OneClub && F.Clubs.Count > 0 ? F.Clubs : null;     // CLUB: one club already (the tree offers nations only)
                var leagues = !OneClub && F.Leagues.Count > 0 ? F.Leagues : null;   // a club's league = its first team's (MemIndex)
                int lfIdx = MemReader.AttrIndex["LeftFoot"], rfIdx = MemReader.AttrIndex["RightFoot"];
                // 0.10.23, the role search: each player's score in the role, worked out once per role and positions (kept on
                // PlayerInfo) and only for players every other filter keeps - so typing a name costs one compare each
                bool roleOn = RoleSearchOn(F), roleIp = F.RolePhase == 0;
                int roleBit = F.RoleBit, roleMask = roleOn ? RoleMaskOf(F) : 0, roleKey = roleOn ? RoleKeyOf(F, roleMask) : 0, roleMin = F.RoleMin, scored = 0;
                var roleSw = roleOn ? System.Diagnostics.Stopwatch.StartNew() : null;
                int simScored = 0;   // 0.10.28: Similar players, scored the role search's way (last test, kept on PlayerInfo)
                var simSw = sim != null ? System.Diagnostics.Stopwatch.StartNew() : null;
                // 0.10.28, Risers / Fallers: CA up / down by at least ChangeMin since the earlier reading (PlayerInfo.CaChg, set
                // when the list was read). No earlier reading: every player is NoChg, so the list is empty (the note says why)
                int chgDir = F.ChangeDir, chgMin = Math.Max(1, F.ChangeMin);
                // 0.10.28, New youth (the intake radar, HubIntake.cs): above the anchor reading's newest newgen; no anchor (no
                // earlier reading, history off...): nobody - the chip and FILTERS' note say why
                var intakeRule = F.Intake ? IntakeNow() : null;
                foreach (var p in all)
                {
                    if (onlyClub >= 0 && p.Club != onlyClub && p.ContractClub != onlyClub) continue;   // at the club, or its own player out on loan
                    if (onlyNation >= 0 && p.Nation != onlyNation) continue;   // NATION: his first nationality
                    if (myList && !OnList(p)) continue;   // 1.0.1
                    if (!OneClub && !myList && !GenderOk(p.Female)) continue;   // MEN / WOMEN / ALL (0.10.8)
                    if (F.Newgens && !p.Newgen) continue;   // 0.10.22: Newgens only (CLUB too: the club's own intake)
                    if (intakeRule != null && !IntakeKeep(p, intakeRule)) continue;   // 0.10.28: New youth (CLUB too: the club's own)
                    var r = p.Rec;
                    if (r.CA < F.CaMin || r.CA > F.CaMax || r.PA < F.PaMin || r.PA > F.PaMax) continue;
                    var age = needAge ? GameDate.AgeOf(r) : null;
                    int room = Model.GrowthRoom(r.CA, r.PA, age);
                    if (F.GrowthMin > 0 && room < F.GrowthMin) continue;
                    if (chgDir >= 2)
                    {
                        int c = p.CaChg;
                        if (c == PlayerInfo.NoChg || (chgDir == 2 ? c < chgMin : c > -chgMin)) continue;
                    }
                    // past growing age FM's estimate is just the current ability: true PA minus it would only
                    // repeat PA - CA (ability lost or never reached), not something FM's scouts miss
                    if (F.UnderMin > 0 && (Model.PastGrowth(age) || r.PerceivedPA <= 0 || r.PA - r.PerceivedPA < F.UnderMin)) continue;
                    if (nations != null && !nations.Contains(p.Nation)) continue;
                    if ((clubs != null || leagues != null) && !(clubs != null && clubs.Contains(p.Club)) && !(leagues != null && InLeagues(p, leagues))) continue;
                    if (F.FreeAgents && !OneClub && p.Club >= 0 && !p.Released) continue;   // 1.0.1 (S11): released since the list was read
                    if (tg != null && !TooGoodKeeps(tg, p)) continue;   // 0.10.28: Too good for club (HubTooGood.cs)
                    if (F.LoanListed && (p.Listed & PlayerInfo.ListedLoan) == 0) continue;
                    if (F.TransferListed && (p.Listed & PlayerInfo.ListedTransfer) == 0) continue;
                    if (F.Loans != 0)   // 0.10.17; CLUB: only the club's own players out on loan (not those it borrowed)
                    {
                        bool outLoan = OnLoan(p) && (onlyClub < 0 || p.ContractClub == onlyClub);
                        if (F.Loans == 1 ? !outLoan : outLoan) continue;
                    }
                    if (contractBy > 0 && ContractKey(p) > contractBy) continue;
                    // 1.0.1 (S2): a maximum at the top of the scale is no maximum ("40+" keeps a 46-year-old)
                    if (ageFilter && age.HasValue && (age < F.AgeMin || (F.AgeMax < AgeTop && age > F.AgeMax))) continue;
                    if (anyPos)
                    {
                        bool ok = false;
                        for (int i = 0; i < 15 && !ok; i++) ok = F.Pos[i] && r.Positions[i] >= F.PosMin;
                        if (!ok) continue;
                    }
                    if (F.Foot != 0 && !FootOk(r.Attrs[lfIdx], r.Attrs[rfIdx], F.Foot)) continue;
                    bool attrsOk = true;
                    double share = -1;   // 1.0.1: how much of his headroom is still to come, and his position group: once per player
                    int grp = 0;
                    foreach (var a in attrs)
                    {
                        // personality: the 1-20 value itself; not known (0) fails the slot either way
                        int v = a.pers >= 0 ? p.PersAt(a.pers) : MemReader.Display(r.Attrs[a.idx]);
                        if (a.pers >= 0 && v == 0) { attrsOk = false; break; }
                        if (a.max ? v <= a.min : v >= a.min) continue;
                        // 1.0.1, "at PA": not there now, but could he be at his PA? The number NFHub's player page shows after its
                        // arrow (HubDetail: the same group, age, growth and formula)
                        if (a.atPa != null)
                        {
                            if (share < 0) { share = Model.Growth(r.CA, r.PA, age); grp = (int)Model.GroupFromRatings(r.Positions); }
                            if (share > 0 && Model.ProjectAttr(r.Attrs[a.idx], share, a.atPa[grp, Math.Clamp(age ?? 24, 0, Model.GrowthEndAge - 1)]) >= a.min) continue;
                        }
                        attrsOk = false;
                        break;
                    }
                    if (!attrsOk) continue;
                    if (persLabels != null)
                    {
                        if (!p.PersInto(persBuf)) continue;
                        // 0.10.22: newgens (PlayerInfo.Newgen) get FM's newgen-only labels too
                        string lbl = Personality.Label(persBuf, MemReader.Display(r.Attrs[detIdx]), MemReader.Display(r.Attrs[leadIdx]), age, p.Newgen);
                        if (lbl == null || !persLabels.Contains(lbl)) continue;
                    }
                    if (q.Length > 0 && (p.Search == null || p.Search.IndexOf(q, StringComparison.Ordinal) < 0)) continue;
                    if (roleOn)   // last: only the players every other filter keeps are scored
                    {
                        if (p.RoleKey != roleKey)
                        {
                            p.RoleScore = RoleModel.ScoreBest(_rp.Set(r), null, roleIp, roleBit, roleMask, out int rp);
                            p.RolePos = (sbyte)rp;
                            p.RoleKey = roleKey;
                            scored++;
                        }
                        if (p.RoleScore < 0 || (roleMin > 0 && RoleModel.Ability(p.RoleScore) < roleMin)) continue;
                    }
                    if (sim != null)   // 0.10.28, the very last test: only the players every other filter keeps are scored
                    {
                        if (p.Index == sim.Index) continue;   // not himself (he is Compare's first player)
                        if (p.SimKey != _simStamp)
                        {
                            p.SimScore = Similar.Score10(sim, r, p.Female);
                            p.SimKey = _simStamp;
                            simScored++;
                        }
                        if (p.SimScore < 0) continue;   // a keeper and an outfielder, a man and a woman
                    }
                    res.Add(p);
                    if (grow != null) grow[p] = room;
                }
                int roleKept = res.Count;   // 0.10.28: the role search's line gives what the filters kept, not the Similar cap
                double capMs = 0;           // ...nor the cap's time
                if (sim != null)
                {
                    double t0 = roleSw?.Elapsed.TotalMilliseconds ?? 0;
                    CapSimilar(res, sim, all.Length, simScored, simSw);   // 0.10.28: the most alike kept (HubSimilarTop), then the user's sort
                    if (roleSw != null) capMs = roleSw.Elapsed.TotalMilliseconds - t0;
                }
                res.Sort(Comparer(grow));
                if (roleOn) LogRoleQuery(roleKey, roleMask, roleKept, all.Length, scored, roleSw.Elapsed.TotalMilliseconds - capMs);
                if (tg != null) LogTooGood(tg);   // 0.10.28: once per new reference, with this query's tallies
            }
            _results = res;
            if (all != null) NoteAllPlaces();   // 0.10.28 (T11): every tab's club / league / nation picks by name, for a save switch
            ValueQueried(res);   // VALUE sort: which values FM still has to give (the list is sorted again once they are in)
            if (!keepPage) { _page = 0; _scrollTop = true; }   // RenderPage clamps a kept page to the new result count
            if (_placeOnOpen) PlaceOnOpen();
            RenderPage();
            UpdateStatus();
            RebuildChips();
            UpdateContractNote();   // its cut-off date moves with the in-game date
            if (_logQuery != null)
            {
                Log.W($"NFHub {_logQuery}: {res.Count} matches (age filter {(GameDate.Today.HasValue ? "on" : "WAITING for in-game date")}, " +
                      $"age {F.AgeMin}-{F.AgeMax}, CA {F.CaMin}-{F.CaMax}, PA {F.PaMin}-{F.PaMax}; {DescribeFilters()})");
                _logQuery = null;
            }
        }

        static int _clubChecks, _clubMismatches, _clubMismatchLogs;
        static readonly HashSet<int> _clubChecked = new();   // player indexes already compared (one answer each)

        /// FM's club for a shown player against the club read from memory (the layout check, and how
        /// loans look): mismatches are logged, plus a tally after 100 and 400 answers. Logs only.
        static void NoteClubAnswer(PlayerInfo p, string fm)
        {
            if (_clubChecks >= 400 || p == null || !_clubChecked.Add(p.Index)) return;
            _clubChecks++;
            var c = MemReader.ClubById(p.Club);
            string f = Fold(fm);
            bool same = c == null ? f.Length == 0 : f == Fold(c.Short) || f == Fold(c.Name);
            if (!same)
            {
                _clubMismatches++;
                if (_clubMismatchLogs++ < 30) Log.W($"NFHub club check: {p.Name} - FM says '{fm}', memory says '{(c == null ? "no club" : c.Short)}'");
            }
            if (_clubChecks == 100 || _clubChecks == 400) Log.W($"NFHub club check: {_clubChecks - _clubMismatches} of {_clubChecks} shown players agree with FM");
        }

        /// Attributes where a lower value is better: their slot is a maximum ("Injury Proneness 8 or less").
        static bool LowerIsBetter(string key) => key == "InjuryProneness" || key == "Dirtiness" || key == "Controversy";

        /// A personality key's index in Personality.Names (its byte in PlayerInfo.Pers), or -1 for any other key.
        static int PersIndex(string key) => key == null ? -1 : Array.IndexOf(Personality.Names, key);

        /// Preferred foot, the same rule as the player detail: "Either" = both feet 15+ on FM's 1-20
        /// scale (or exactly equal); otherwise left / right = the stronger foot.
        static bool FootOk(byte left, byte right, int foot)
        {
            int lf = MemReader.Display(left), rf = MemReader.Display(right);
            bool either = (lf >= 15 && rf >= 15) || left == right;
            return foot switch { 1 => !either && left > right, 2 => !either && right > left, 3 => either, _ => true };
        }

        /// grow: each result's growth room (Model.GrowthRoom at today's date), worked out once by the query -
        /// the age is too slow to work out inside a sort of 99,000 players.
        static Comparison<PlayerInfo> Comparer(Dictionary<PlayerInfo, int> grow)
        {
            int Dob(PlayerInfo p) => p.Rec.DobYear * 400 + p.Rec.DobDay;
            int Grow(PlayerInfo p) => grow != null && grow.TryGetValue(p, out var g) ? g : Model.GrowthRoom(p.Rec.CA, p.Rec.PA, GameDate.AgeOf(p.Rec));
            var sort = _sort;
            EnsureRanks();   // club / nation A-Z places, once per club / nation list
            if (sort == SortKey.Playing) EnsurePlayKeys();   // 0.10.23: FM's order for each playing time code
            Comparison<PlayerInfo> c = sort switch
            {
                SortKey.Contract => (a, b) => ContractKey(a).CompareTo(ContractKey(b)),
                SortKey.Name => (a, b) => string.Compare(a.Name, b.Name, CultureInfo.InvariantCulture, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace),
                SortKey.Age => (a, b) => Dob(b).CompareTo(Dob(a)),
                SortKey.CA => (a, b) => a.Rec.CA.CompareTo(b.Rec.CA),
                SortKey.FmPa => (a, b) => a.Rec.PerceivedPA.CompareTo(b.Rec.PerceivedPA),
                SortKey.Growth => (a, b) => Grow(a).CompareTo(Grow(b)),
                SortKey.Pos => (a, b) => PosRank(a.Rec).CompareTo(PosRank(b.Rec)),
                SortKey.Club => (a, b) => ClubRank(a.Released ? -1 : a.Club).CompareTo(ClubRank(b.Released ? -1 : b.Club)),
                SortKey.Nation => (a, b) => NationRank(a.Nation).CompareTo(NationRank(b.Nation)),
                SortKey.Value => (a, b) => ValueKey(a).CompareTo(ValueKey(b)),
                SortKey.PlayerRole => (a, b) => a.RoleScore.CompareTo(b.RoleScore),   // 0.10.23: the score, not the rounded ability (fewer ties)
                SortKey.Playing => (a, b) => PlayKey(a).CompareTo(PlayKey(b)),   // 0.10.23: FM's order, Star Player highest
                SortKey.Similar => (a, b) => a.SimScore.CompareTo(b.SimScore),   // 0.10.28: the score, not the rounded %
                SortKey.CaChange => (a, b) => a.CaChg.CompareTo(b.CaChg),   // 0.10.28: CHANGE (no value: last, Missing)
                _ => (a, b) => a.Rec.PA.CompareTo(b.Rec.PA),
            };
            return (a, b) =>
            {
                // nothing to sort by (no contract end date, free agent, no nation, no value from FM): last, in either direction
                bool ma = Missing(sort, a), mb = Missing(sort, b);
                if (ma != mb) return ma ? 1 : -1;
                int r = c(a, b);
                if (_desc) r = -r;
                if (r != 0) return r;
                r = b.Rec.CA.CompareTo(a.Rec.CA);
                // a total order: List.Sort is unstable, and equal keys (thousands share a CA) must not swap
                // places between queries - keepPage paging relies on the order before the page staying put
                return r != 0 ? r : a.Index.CompareTo(b.Index);
            };
        }

        static string Fold(string s) => MemReader.FoldText(s);

        // ------------------------------------------------------------ POSITION / CLUB / NATION sort keys (0.10.7)

        /// A player with nothing to sort by in this column: sorted last, whichever way the column is sorted.
        static bool Missing(SortKey sort, PlayerInfo p) => sort switch
        {
            SortKey.Contract => p.EndYear <= 0,
            SortKey.Club => p.Released || ClubRank(p.Club) == int.MaxValue,   // 1.0.1 (S11): his row says "Free agent"
            SortKey.Nation => NationRank(p.Nation) == int.MaxValue,
            SortKey.Value => ValueKey(p) < 0,
            SortKey.PlayerRole => p.RoleScore < 0,
            SortKey.Playing => PlayKey(p) < 0,   // free agent, or a code FM hasn't named yet
            SortKey.Similar => p.SimKey != _simStamp || p.SimScore < 0,   // 0.10.28: not scored for this target
            SortKey.CaChange => p.CaChg == PlayerInfo.NoChg,   // 0.10.28: '–' (new since, not in that reading)
            _ => false,
        };

        // POSITION sorts in this order: goalkeeper first, the back line right to left, wing-backs, DM, midfield,
        // attacking midfield, striker last (MemReader.PosNames is memory's own order)
        static readonly string[] PosSortOrder = { "GK", "SW", "DR", "DC", "DL", "WBR", "WBL", "DM", "MR", "MC", "ML", "AMR", "AMC", "AML", "ST" };
        static int[] _posRankOf;

        /// The place of the position the POSITION cell shows first: the best rating, the first one on a tie (PosString).
        static int PosRank(PlayerRecord r)
        {
            var rankOf = _posRankOf ??= MemReader.PosNames.Select(n => Array.IndexOf(PosSortOrder, n)).ToArray();
            var pos = r.Positions;
            int best = 0;
            for (int i = 1; i < 15; i++) if (pos[i] > pos[best]) best = i;
            return rankOf[best];
        }

        static ClubInfo[] _rankedClubs;
        static NationInfo[] _rankedNations;
        static Dictionary<int, int> _clubRank = new(), _nationRank = new();

        /// The A-Z places of clubs (the short name the CLUB column shows) and nations (the nationality the NATION column
        /// shows), worked out once per list: culture-aware compares inside a sort of 112,000 players would be slow.
        static void EnsureRanks()
        {
            var clubs = MemReader.Clubs;
            if (!ReferenceEquals(clubs, _rankedClubs))
            {
                _rankedClubs = clubs;
                _clubRank = Ranks(clubs, c => c.Id, c => c.Short ?? c.Name);
            }
            var nations = MemReader.Nations;
            if (!ReferenceEquals(nations, _rankedNations))
            {
                _rankedNations = nations;
                _nationRank = Ranks(nations, n => n.Id, n => n.Adj ?? n.Name);
            }
        }

        static Dictionary<int, int> Ranks<T>(T[] items, Func<T, int> id, Func<T, string> name) where T : class
        {
            var d = new Dictionary<int, int>();
            if (items == null) return d;
            var list = items.Where(x => x != null).Select(x => (id: id(x), name: name(x) ?? "")).ToList();
            list.Sort((x, y) =>
            {
                int r = string.Compare(x.name, y.name, CultureInfo.InvariantCulture, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace);
                return r != 0 ? r : x.id.CompareTo(y.id);
            });
            for (int i = 0; i < list.Count; i++) d[list[i].id] = i;
            return d;
        }

        /// int.MaxValue: no club (a free agent) / no nation known.
        static int ClubRank(int id) => id >= 0 && _clubRank.TryGetValue(id, out var r) ? r : int.MaxValue;
        static int NationRank(int id) => id >= 0 && _nationRank.TryGetValue(id, out var r) ? r : int.MaxValue;

        /// Header clicks that sort the shown mode: staff have no position, transfer value, FM PA or contract here, and
        /// their job and club come from FM row by row (nothing to sort the whole list by).
        static bool SortableNow(SortKey key) =>
            key == SortKey.PlayerRole ? !_staffMode && F.RolePhase >= 0   // 0.10.23: ROLE sorts while a role is picked
            : key == SortKey.Similar ? !_staffMode && F.SimIdx >= 0   // 0.10.28: SIMILAR, while a Similar players target is set
            : key == SortKey.CaChange ? !_staffMode && F.ChangeDir != 0   // 0.10.28: CHANGE, while FILTERS' CA change is on
            : key == SortKey.Training ? _staffMode && F.Train != Staff.Train.None   // 0.10.23: TRAINING ROLES, while a category is picked
            : !_staffMode || !(key is SortKey.Pos or SortKey.Club or SortKey.Value or SortKey.FmPa or SortKey.Contract or SortKey.Playing);

        /// The first click on a header: A-Z for names, clubs, nations, positions (goalkeepers first), the soonest contract
        /// end first; highest first for the rest.
        static bool AscFirst(SortKey key) => key is SortKey.Name or SortKey.Contract or SortKey.Pos or SortKey.Club or SortKey.Nation;

        // ------------------------------------------------------------ results page

        static void RenderPage()
        {
            if (_rows.Count == 0) return;
            if (_staffMode) { RenderStaffPage(); return; }
            if (_talliedPages < 2 && _extrasAsked > 0) { _talliedPages++; Log.W($"NFHub extras: {_extrasAnswered}/{_extrasAsked} answered (page shown before this one)"); _extrasAsked = _extrasAnswered = 0; }
            ReleaseRowKeys();
            int gen = ++_fetchGen;
            _refsAtRender = Game.CanMakeReferences;
            EnsureRows(PageSize);
            ClearRowFetches();
            _clubless.Clear();   // 1.0.1 (S11): the rows ask again
            int pages = Math.Max(1, (_results.Count + PageSize - 1) / PageSize);
            _page = Math.Max(0, Math.Min(_page, pages - 1));
            int start = _page * PageSize;
            bool roleCol = SyncRoleColumn();   // 0.10.23: the ROLE column while a role is picked
            bool simCol = SyncSimilarColumn();   // 0.10.28: SIMILAR while a Similar players target is set
            bool chgCol = SyncChangeColumn();   // 0.10.28: CHANGE while FILTERS' CA change is on
            SyncOptionalColumns();   // 0.10.28: CLUB's width and PLAYING TIME for the extra columns shown (after the three above)
            // the name self-test (once): whichever row with a name to compare asks FM first - rows ask once on screen
            for (int i = 0; i < _rows.Count; i++)
            {
                var row = _rows[i];
                int k = start + i;
                if (i >= PageSize || k >= _results.Count) { row.Box.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None); continue; }
                row.Box.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.Flex);
                var p = _results[k];
                var r = p.Rec;
                row.Name.text = string.IsNullOrEmpty(p.Name) ? "#" + p.Index : p.Name;
                row.Ng.style.display = new StyleEnum<DisplayStyle>(p.Newgen ? DisplayStyle.Flex : DisplayStyle.None);   // 0.10.22, set on and off
                var age = GameDate.AgeOf(r);
                row.Age.text = age.HasValue ? age.Value.ToString() : (r.DobYear > 1900 ? "b." + r.DobYear : "");
                row.Pos.text = PosString(r);
                row.CA.text = r.CA.ToString();
                row.CA.style.color = new StyleColor(Th.Tier(r.CA));
                row.PA.text = r.PA.ToString();
                row.PA.style.color = new StyleColor(Th.Tier(r.PA));
                Th.ValueBar(row.CaBar, r.CA);
                Th.ValueBar(row.PaBar, r.PA);
                PaintMark(row, !_markStaff && p.Index == _markIdx);
                if (roleCol) PaintRoleCell(row, p);
                if (simCol) PaintSimilarCell(row, p);   // 0.10.28
                if (chgCol) PaintChangeCell(row, p);   // 0.10.28
                // FM's own potential estimate (what its scouts and wonderkid lists go by), dim next to the true PA
                row.FmPa.text = r.PerceivedPA > 0 ? r.PerceivedPA.ToString() : "–";
                row.FmPa.style.color = new StyleColor(Dim);
                // growth: none from FM's "done growing" age ("–"), else PA - CA
                bool past = Model.PastGrowth(age);
                int g = Model.GrowthRoom(r.CA, r.PA, age);
                row.Growth.text = past ? "–" : g > 0 ? "+" + g : "0";
                row.Growth.style.color = new StyleColor(past ? Dim : g >= 20 ? Th.Hex("#4CD68A") : g > 0 ? Th.Hex("#A8DE6E") : Dim);
                // contract end from memory (a loanee's parent-club contract); amber within 12 months of the in-game date
                var end = ContractEnd(p);
                row.Contract.text = end.HasValue ? end.Value.ToString("MMM yyyy", CultureInfo.InvariantCulture) : "–";
                bool soon = end.HasValue && GameDate.Today.HasValue && end.Value <= GameDate.Today.Value.AddMonths(12);
                row.Contract.style.color = new StyleColor(!end.HasValue ? Dim : soon ? Th.Hex("#F0A04B") : Txt);
                row.Club.text = ""; row.Value.text = CachedValueText(p) ?? "";   // FM's value if a VALUE sort or an earlier page asked it
                Th.ShowStars(row.Stars, -1);   // 0.10.23: the stars are staff's (TRAINING ROLES); the rows are shared
                PaintPlaying(row, p);   // 0.10.23: the contract's playing time, FM's earlier answer until it answers again
                row.Nation.text = MemReader.NationById(p.Nation)?.Adj ?? "";   // from memory (no FM request)
                row.Pos.style.color = new StyleColor(Txt); row.Club.style.color = new StyleColor(Txt);   // staff mode dims some
                // from memory; FM's answer replaces it if it differs (loans?). 1.0.1 (S11): released since the list was read: none,
                // until FM names one (it may give no answer at all for "no club")
                var club = p.Released ? null : MemReader.ClubById(p.Club);
                row.Club.text = (club?.Short ?? "Free agent") + (p.Released ? "" : LoanTail(p));   // 0.10.17: a loanee's own club after it
                if (club == null) row.Club.style.color = new StyleColor(Dim);
                bool test = ExpectedName(p).Length > 0;
                var rw = row; var pl = p;
                _rowFetch[i] = () => FetchExtras(rw, pl, gen, test);   // asked once the row is on screen
            }
            if (!(_pageLabel is null)) _pageLabel.text = $"{_page + 1} / {pages}";
            if (roleCol) RolePagePainted();
            ScrollTopIfAsked();
            FetchVisibleRows();
        }

        // ------------------------------------------------------------ long pages: scroll, ask FM for the rows on screen only

        static ScrollView _rowsScroll;
        static VisualElement _rowsBox;
        static readonly List<Action> _rowFetch = new();   // per row: its FM requests, until the row has been on screen
        static bool _scrollTop;                           // a new query or page: show its first row

        static void ClearRowFetches() { for (int i = 0; i < _rowFetch.Count; i++) _rowFetch[i] = null; }

        // ------------------------------------------------------------ keep the place (0.10.17)

        static bool _placeOnOpen;      // Open: the first query lands where the list was when NFHub closed
        static int _scrollToRow = -1;  // a row of the shown page to bring into view once the list is laid out
        static float _scrollToY = -1f; // or an exact scroll offset (the one NFHub closed with)

        // where the list was when NFHub closed: its mode, page and scroll, and the person opened last when his row was in
        // view (then the place follows him, should the list have moved meanwhile; 1.0.1 (S19): in view, not just on that page)
        static int _closedMode = -1, _closedPage, _closedIdx = -1;
        static float _closedScroll;

        /// From Close: remember the place (only what the user saw last - a sort or filter change since the last
        /// opened row means that row is no longer the place).
        static void RememberPlace()
        {
            try { PlaceNow(out _closedMode, out _closedPage, out _closedIdx, out _closedScroll); }
            catch (Exception e) { Log.ErrOnce("NFHub remember place", e); }
        }

        /// 0.10.28: RememberPlace's place, without keeping it (CaptureShown: the save points must not move the statics).
        static void PlaceNow(out int mode, out int page, out int idx, out float scroll)
        {
            mode = ModeOf;
            page = _page;
            idx = -1;
            float y = 0f;
            try { y = _rowsScroll?.scrollOffset.y ?? 0f; } catch { }
            scroll = float.IsNaN(y) || y < 0f ? 0f : y;
            if (_scrollToY >= 0f) scroll = _scrollToY;   // a restore not applied yet (the list was hidden behind a detail)
            if (_markIdx < 0 || _markMode != ModeOf) return;
            int start = _page * PageSize, end = Math.Min(start + PageSize, ResultCount);
            for (int k = start; k < end; k++)
                if ((_staffMode ? _staffResults[k].Index : _results[k].Index) == _markIdx)
                {
                    if (RowWasInView(k - start, scroll)) idx = _markIdx;   // 1.0.1 (S19): scrolled on past him: the scroll is the place
                    break;
                }
        }

        /// 1.0.1 (S19): is that row of the page whole inside the list at this scroll? Also yes while his page is open or the list
        /// is still to be scrolled to him (he is the place then), and when the list's height isn't known.
        static bool RowWasInView(int row, float scroll)
        {
            if (DetailOpen || _scrollToRow >= 0) return true;
            float h = 0f;
            try { h = _rowsScroll.contentViewport.layout.height; } catch { }
            if (float.IsNaN(h) || h < 1f) return true;
            float y = row * RowH;
            return y >= scroll - 1f && y + RowH <= scroll + h + 1f;
        }

        static void ForgetPlace() { _closedMode = -1; _closedIdx = -1; _placeOnOpen = false; _placeWaits = false; _scrollToRow = -1; _scrollToY = -1f; }

        /// From the query Open runs: back where the list was when NFHub closed (same mode only). Every NFHub open
        /// used to start on page 1 - after a look at FM's profile the place was lost. 0.10.28 (T22): a query without the
        /// mode's list (Locating…, a re-read, right after a load; CLUB before the manager's club is known) keeps the place
        /// for the query that has it - unless the user changed the filters, sort or MEN / WOMEN / ALL meanwhile.
        static void PlaceOnOpen()
        {
            if (_closedMode != ModeOf) { _placeOnOpen = false; _placeWaits = false; return; }   // no place in this mode (or the mode changed)
            if (PlaceListMissing())
            {
                if (!_placeWaits)
                {
                    _placeWaits = true;
                    _placeWaitSig = PlaceSig();
                    if (_tabs.Count > 0 && ShownTab.DetailIdx < 0) TabLog($"tab {_tabAt + 1}: its place waits for the player list");   // (a page: ShowTabPage says both)
                }
                return;   // _placeOnOpen stays
            }
            _placeOnOpen = false;
            if (_placeWaits)
            {
                _placeWaits = false;
                if (PlaceSig() != _placeWaitSig)
                {
                    TabLog($"tab {_tabAt + 1}: the list changed while its place waited - it starts at the top");
                    return;
                }
            }
            if (_closedIdx >= 0)
            {
                int idx = _closedIdx;
                int k = _staffMode ? _staffResults.FindIndex(s => s.Index == idx) : _results.FindIndex(p => p.Index == idx);
                if (k >= 0)
                {
                    _page = k / PageSize;
                    _scrollTop = false;
                    _scrollToRow = k - _page * PageSize;
                    return;
                }
            }
            _page = _closedPage;   // RenderPage clamps it to the pages there are now
            _scrollTop = false;
            _scrollToY = _closedScroll;
        }

        /// Every frame while open: scroll the asked row into view (a third down the list) once the list and its rows
        /// are laid out; waits while a detail covers the list.
        static void ScrollToRowIfAsked()
        {
            if ((_scrollToRow < 0 && _scrollToY < 0f) || _rowsScroll is null || DetailOpen) return;
            float h = 0f, content = 0f;
            try { h = _rowsScroll.contentViewport.layout.height; content = _rowsScroll.contentContainer.layout.height; } catch { return; }
            if (float.IsNaN(h) || float.IsNaN(content) || h < 1f) return;
            if (_scrollToRow < 0)
            {
                // the offset NFHub closed with, once the page's rows are laid out (a shorter page: as far as it goes)
                float want = _scrollToY;
                int shown = Math.Max(0, Math.Min(PageSize, ResultCount - _page * PageSize));
                if (content + 1f < Math.Min(shown * RowH, want + h)) return;
                _scrollToY = -1f;
                try { _rowsScroll.scrollOffset = new Vector2(0f, Math.Max(0f, Math.Min(want, content - h))); } catch { }
                return;
            }
            _scrollToY = -1f;
            float y = _scrollToRow * RowH;
            if (content + 1f < y + RowH) return;   // the rows aren't laid out yet
            _scrollToRow = -1;
            try
            {
                float off = _rowsScroll.scrollOffset.y;
                if (!float.IsNaN(off) && y >= off && y + RowH <= off + h) return;   // already in view: don't move the list
                _rowsScroll.scrollOffset = new Vector2(0f, Math.Max(0f, Math.Min(y - h / 3f, content - h)));
            }
            catch { }
        }

        static void ScrollTopIfAsked()
        {
            if (!_scrollTop || _rowsScroll is null) return;
            _scrollTop = false;
            _scrollToRow = -1;   // a new query or page wins over an older "scroll to that row"
            _scrollToY = -1f;    // and over a scroll restore still waiting (e.g. behind a detail)
            try { _rowsScroll.scrollOffset = Vector2.zero; } catch { }
        }

        /// Every frame while open, and after a page is drawn: rows within (or near) the visible part of the list
        /// ask FM for their club / value (players) or job / club (staff). Before the first layout the viewport is
        /// unknown: the first rows a screen holds are asked then.
        static void FetchVisibleRows()
        {
            if (_rowsScroll is null || _rowFetch.Count == 0) return;
            if (DetailOpen || CompareOpen || NoteOpen) return;   // the list is hidden behind a detail (0.10.28: or Compare; 1.0.1: or NOTE)
            float off = 0f, h = 0f, screen = 0f;
            try { off = _rowsScroll.scrollOffset.y; h = _rowsScroll.contentViewport.layout.height; } catch { }
            try { screen = _rowsScroll.panel?.visualTree?.layout.height ?? 0f; } catch { }
            bool laidOut = !float.IsNaN(h) && h >= 1f;
            if (float.IsNaN(off) || off < 0f) off = 0f;
            if (!laidOut) h = 1100f;
            if (!float.IsNaN(screen) && screen > 1f && h > screen) h = screen;   // never more than a screen's worth
            int first = Math.Max(0, (int)(off / RowH) - 3);
            int last = Math.Min(_rowFetch.Count - 1, (int)((off + h) / RowH) + 3);
            int ran = 0;
            for (int i = first; i <= last; i++)
            {
                var a = _rowFetch[i];
                if (a == null) continue;
                _rowFetch[i] = null;
                ran++;
                try { a(); } catch (Exception e) { Log.ErrOnce("NFHub row fetch", e); }
            }
            // the list's size on screen, the first few times rows ask FM after layout (checks "only rows on screen")
            if (ran > 0 && laidOut && _listGeoLogs < 6)
            {
                _listGeoLogs++;
                float content = 0f;
                try { content = _rowsScroll.contentContainer.layout.height; } catch { }
                int shownRows = Math.Max(0, Math.Min(PageSize, ResultCount - _page * PageSize));
                Log.W($"NFHub list: viewport {h:0}px (screen {screen:0}px), scrolled {off:0}px of {content:0}px -> rows {first + 1}-{Math.Min(last + 1, shownRows)} " +
                      $"of {shownRows} in range, {ran} asked FM now");
            }
        }

        static int _listGeoLogs;

        /// Rows are built as the page size needs them (200 rows = 200 buttons, built once).
        static void EnsureRows(int n)
        {
            if (_rowsBox is null || _rows.Count >= n) return;
            while (_rows.Count < n) MakeRow(_rows.Count);
            while (_rowFetch.Count < _rows.Count) _rowFetch.Add(null);
            ShowModeSections();   // the new rows get the shown mode's column widths and players-only cells
        }

        static void SetPageSize(int size)
        {
            if (size == PageSize) return;
            if (ListCovered) return;   // 1.0.1 (M3, N2): the list is hidden: turned there, Back landed on a page without that person
            int firstShown = _page * PageSize;   // keep the first result shown on the page shown
            _pageSize = size;
            try { if (Plugin.HubRowsPerPage != null) Plugin.HubRowsPerPage.Value = size; } catch { }
            _page = firstShown / size;
            _scrollTop = true;
            Log.W($"NFHub rows per page: {size}");
            PaintPageSizes();
            // staff: a page start that moved back passes people the board check found after they were paged past (kept
            // in place so far): query again, as going back a page does
            if (_staffMode && WantJobs && _page * size < firstShown) { RequeryStaff(keepPage: true); return; }
            RenderPage();
        }

        static readonly HashSet<int> _clubless = new();   // 1.0.1 (S11): shown players without a club by FM, with one (and a contract) in memory
        static int _clublessLogs;

        /// Club and value come from the game itself, for the visible rows only (nationality is in memory).
        static void FetchExtras(RowUi row, PlayerInfo p, int gen, bool selfTest)
        {
            var tv = Game.MakePersonValue(p.Index);
            if (tv is null) return;
            bool tally = _talliedPages < 2;
            string loanTail = LoanTail(p);   // worked out here, not inside FM's callback
            var memClub = loanTail.Length > 0 ? MemReader.ClubById(p.Club) : null;   // the tail only while FM's club is still this one
            string memShort = memClub == null ? null : Fold(memClub.Short ?? ""), memName = memClub == null ? null : Fold(memClub.Name ?? "");
            void Req(string path, Action<string> set, Action none = null)
            {
                if (tally) _extrasAsked++;
                bool first = true;
                var key = Game.RequestValue(tv, path, s =>
                {
                    if (tally && first) { first = false; _extrasAnswered++; }
                    if (gen == _fetchGen && IsOpen) set(s);
                }, none == null ? null : () => { if (gen == _fetchGen && IsOpen) none(); });
                if (key.m_key != 0) _rowKeys.Add(key);
            }
            // 1.0.1 (S11): FM gives him no club (an empty name or "no value") where memory has one: released since the list was
            // read, once his contract is gone in memory too. While memory still has it FM may only be late: the club stays, and
            // the rows ask again when the contracts have been read again (Tick)
            void NoClub()
            {
                if (p.Club < 0) return;   // the row says "Free agent" already
                if (p.EndYear != 0) { _clubless.Add(p.Index); return; }
                if (!p.Released) return;   // no contract date in memory from the start: FM may only be late, the club stays
                row.Club.text = "Free agent";
                row.Club.style.color = new StyleColor(Dim);
                PaintLoanStamp(row, p);   // no contract: no L stamp
                if (_clublessLogs++ < 10) Log.W($"NFHub club: index {p.Index} has no club by FM and no contract in memory now - shown as Free agent (the list still has club {p.Club})");
            }
            Req("Club.Name", s =>
            {
                string fm = Clean(s);
                NoteClubAnswer(p, fm);
                if (fm.Length == 0) { NoClub(); return; }   // 1.0.1 (S11)
                _clubless.Remove(p.Index);
                // FM's live club differs from memory (recalled, made permanent since the list was read): no loan tail
                string tail = "";
                try { string f = Fold(fm); if (memClub != null && (f == memShort || f == memName)) tail = loanTail; } catch { }
                row.Club.text = fm + tail;
                // memory's loanee back at his club by FM's word: no L stamp either (unless FM says "Out On Loan")
                if (memClub != null && tail.Length == 0) { row.LnGone = true; PaintLoanStamp(row, p); }
                row.Club.style.color = new StyleColor(Txt);
            }, NoClub);
            {
                if (tally) _extrasAsked++;
                bool firstV = true;
                var vk = Game.RequestRaw(tv, "TransferValueRange", v =>
                {
                    if (tally && firstV) { firstV = false; _extrasAnswered++; }
                    string text = ValueRead(v, out double num);
                    if (gen == _fetchGen) NoteValue(p.Index, num, text);   // the VALUE sort needn't ask again
                    if (gen == _fetchGen && IsOpen) row.Value.text = text;
                });
                if (vk.m_key != 0) _rowKeys.Add(vk);
            }
            // personality label check (0.9.22): FM's own label where FM knows it (the user's players, scouted ones)
            // against the PERSONALITY filter's rules on the stored values - logging only, for the first 400 players
            if (_listLabelChecks < 400 && p.Pers != 0 && !_listLabelChecked.Contains(p.Index))
                Req("Personality", s => NoteListLabel(p, s));
            // media handling check (0.10.19): the same for FM's media style against NFHub's guess (Personality.Media) -
            // logging only, for the first 400 players, to tune its rules (0.10.23: hot heads tuned from these lines)
            if (_listMediaChecks < 400 && p.Pers != 0 && !_listMediaChecked.Contains(p.Index))
                Req("MediaHandling", s => NoteListMedia(p, s));

            FetchPlaying(row, p, gen, tv);   // 0.10.23: PLAYING TIME (HubPlaying)

            if (selfTest) StartSelfTest(tv, p.Name, p.Last, p.Search);
        }

        static readonly HashSet<int> _listMediaChecked = new();
        static int _listMediaChecks, _listMediaAgree, _listMediaLogs, _listMediaSamples;

        /// FM's media handling style for a listed player against NFHub's guess: mismatches and the first 40 agreements
        /// logged with the values, plus a tally. Inside FM's callback: logging only, no exceptions.
        static void NoteListMedia(PlayerInfo p, string raw)
        {
            try
            {
                string fm = Clean(raw).Trim();
                if (fm.Length == 0 || fm.Equals("Scouting Required", StringComparison.OrdinalIgnoreCase) || _listMediaChecks >= 400) return;
                var v = new byte[8];
                if (!p.PersInto(v) || !_listMediaChecked.Add(p.Index)) return;
                string mine = Personality.Media(v);
                if (string.IsNullOrEmpty(mine)) return;
                var r = p.Rec;
                int det = MemReader.Display(r.Attrs[MemReader.AttrIndex["Determination"]]), lead = MemReader.Display(r.Attrs[MemReader.AttrIndex["Leadership"]]);
                var age = GameDate.AgeOf(r);
                bool same = Personality.SameLabel(fm, mine);
                _listMediaChecks++;
                if (same) _listMediaAgree++;
                if ((!same && _listMediaLogs++ < 60) || (same && _listMediaSamples++ < 40))
                    Log.W($"NFHub mediahandling {(same ? "sample" : "check")} (list): {p.Name}: FM '{fm}'{(same ? " = NFHub" : $", NFHub '{mine}'")} ({Personality.Describe(v, det, lead)}, age {(age.HasValue ? age.Value.ToString() : "?")})");
                if (_listMediaChecks <= 3 || _listMediaChecks % 20 == 0)
                    Log.W($"NFHub mediahandling check (list): {_listMediaAgree} of {_listMediaChecks} FM styles agree with NFHub's");
            }
            catch (Exception e) { Log.ErrOnce("NFHub mediahandling check (list)", e); }
        }

        static readonly HashSet<int> _listLabelChecked = new();
        static int _listLabelChecks, _listLabelAgree, _listLabelLogs;

        /// FM's personality label for a listed player against NFHub's (Personality.Label on PlayerInfo.Pers, with the
        /// newgen-only labels for newgens since 0.10.22, as the PERSONALITY filter uses them): mismatches logged with the
        /// values, plus a tally.
        /// Inside FM's callback: logging only, no exceptions.
        static void NoteListLabel(PlayerInfo p, string raw)
        {
            try
            {
                string fm = Clean(raw).Trim();
                if (fm.Length == 0 || fm.Equals("Scouting Required", StringComparison.OrdinalIgnoreCase) || _listLabelChecks >= 400) return;
                var v = new byte[8];
                if (!p.PersInto(v) || !_listLabelChecked.Add(p.Index)) return;
                var r = p.Rec;
                int det = MemReader.Display(r.Attrs[MemReader.AttrIndex["Determination"]]), lead = MemReader.Display(r.Attrs[MemReader.AttrIndex["Leadership"]]);
                var age = GameDate.AgeOf(r);
                string mine = Personality.Label(v, det, lead, age, p.Newgen);   // 0.10.22: newgen from memory
                _listLabelChecks++;
                if (Personality.SameLabel(fm, mine)) _listLabelAgree++;
                else if (_listLabelLogs++ < 40)
                    Log.W($"NFHub label check (list): {p.Name}: FM '{fm}', NFHub '{mine}' ({Personality.Describe(v, det, lead)}, age {(age.HasValue ? age.Value.ToString() : "?")}, newgen {p.Newgen})");
                if (_listLabelChecks <= 3 || _listLabelChecks % 20 == 0)
                    Log.W($"NFHub label check (list): {_listLabelAgree} of {_listLabelChecks} FM labels agree with NFHub's");
            }
            catch (Exception e) { Log.ErrOnce("NFHub label check (list)", e); }
        }

        /// The reference self-test (once per session): FM's name for a reference built from a memory
        /// index must be that person. Used by the player and the staff lists alike.
        static void StartSelfTest(TypedValue tv, string name, string last, string search)
        {
            if (_selfTested) return;
            // kept out of _rowKeys so paging can't cancel it before it answers; released from Tick
            ReleaseSelfTest();   // an earlier, cancelled test's node
            _selfTested = true;
            _selfTestAt = Time.realtimeSinceStartup;
            string expectLast = Fold(!string.IsNullOrEmpty(last) ? last : name ?? "");
            int memGen = MemReader.Generation;
            _selfTestKey = Game.RequestValue(tv, "Name", s =>
            {
                if (_selfTestAt < 0) return;
                _selfTestAt = -1;
                if (memGen != MemReader.Generation)
                {
                    // the memory table changed meanwhile (e.g. another save): this row's name says nothing
                    _selfTested = false;
                    Log.W("reference self-test: memory table changed while waiting - will run again");
                    return;
                }
                string got = Fold(Clean(s));
                bool ok = expectLast.Length > 0 && got.Length > 0 && (got.Contains(expectLast) || Fold(search ?? "").Contains(got));
                Log.W($"reference self-test: memory '{name}' vs game '{Clean(s)}' -> {(ok ? "OK" : "MISMATCH")}");
                if (ok) _selfTestOk = true;   // 0.10.22: the newgen check asks FM only after this
                if (!ok)
                {
                    _fetchGen++;   // every pending row callback is now stale and can't refill the cells
                    _detailGen++;  // and the open detail's (its keys are released when it closes)
                    Game.DisableReferences("name self-test failed");
                    // FM's answers only: in staff mode JOB is FM's, BEST AT is from memory; for players it's the reverse
                    foreach (var rw in _rows)
                    {
                        rw.Club.text = "";   // (nationality is from memory: it stays)
                        if (_staffMode) rw.Pos.text = ""; else rw.Value.text = "";
                        if (!(rw.Playing is null)) rw.Playing.text = "";   // 0.10.23
                    }
                    // answers kept from before the mismatch may be other people's: the next render must not paint them
                    // back (plain dictionaries: nothing is released here, inside FM's callback)
                    _valueOf.Clear();
                    ForgetPlayingAnswers();
                    BlankDetailReferenceData();
                }
            });
        }

        static float _selfTestAt = -1;
        static bool _selfTestOk;   // 0.10.22: this save's self-test answered with the right name
        static Bindings.Key _selfTestKey;
        static int _extrasAsked, _extrasAnswered, _talliedPages, _selfTestTimeouts;

        /// Last name (or the shown name) folded for comparing with the game's answer; "" = nothing to compare.
        static string ExpectedName(PlayerInfo p) => Fold(!string.IsNullOrEmpty(p.Last) ? p.Last : p.Name ?? "");

        static void CheckSelfTestTimeout(float now)
        {
            if (_selfTestAt > 0 && now - _selfTestAt > 5f)
            {
                _selfTestAt = -1;
                bool again = ++_selfTestTimeouts <= 3;
                if (again) _selfTested = false;   // nothing was verified: try again on the next page shown
                Log.W($"reference self-test: no answer from the game in 5 s{(again ? " - will try again" : "")}");
            }
            if (_selfTestAt < 0) ReleaseSelfTest();   // answered or timed out: remove its binding node
        }

        static void ReleaseSelfTest()
        {
            if (_selfTestKey.m_key == 0) return;
            var k = _selfTestKey;
            _selfTestKey = default;
            Game.Release(k);
        }

        static string Clean(string s) => Ui.StripTags(Game.CleanName(s ?? ""));

        static bool _valueLogged;

        /// FM's transfer value is a small record (lower / upper value...). Show the money-looking parts.
        static string ValueText(TypedValue v) => ValueRead(v, out _);

        /// ValueText, plus a number to sort by (sortValue): the middle of the amounts shown ("$600K - $6M" -> 3.3M);
        /// -1 when FM gives none ("No information from agent", scouting needed). Runs inside FM's callbacks: no throws.
        /// 1.0.1 (M8): _readRec gets the same range from the record's own numbers (RecordMid), for NoteValue right after.
        static string ValueRead(TypedValue v, out double sortValue)
        {
            sortValue = -1;
            _readRec = -1;
            string type = "";
            try { type = v.DataType?.Name ?? ""; } catch { }
            if (type == "String")
            {
                string s = Clean(v.AsString());
                if (LooksMoney(s)) sortValue = MoneyMid(new[] { s });
                return s;
            }
            var entries = Game.RecordEntries(v);
            if (!_valueLogged && entries.Count > 0)
            {
                _valueLogged = true;
                Log.W("NFHub value record: " + string.Join(" | ", entries.Select(e => e.name + "=" + Clean(e.text))));
            }
            var money = entries.Select(e => Clean(e.text)).Where(LooksMoney)
                .Distinct().OrderBy(MoneyValue).ToList();   // low to high, whatever order the record keeps
            sortValue = MoneyMid(money);
            // 1.0.1 (M8): an amount the text reading can't be sure of (another language's endings, a sign it doesn't know):
            // from now on the VALUE sort goes by the record's numbers, for every player (HubValues.cs, ValueNum)
            string range = entries.Where(e => e.name == "TransferValueRangeString").Select(e => Clean(e.text)).FirstOrDefault() ?? "";
            if (range.Any(char.IsDigit))   // ("Not for Sale" has no amount: no number either)
            {
                _readRec = RecordMid(entries);
                if (_readRec >= 0 && !_valueByRecord && !MoneySure(range, sortValue, _readRec))
                {
                    _valueByRecord = true;
                    if (_valueRecLogs++ < 5) Log.W($"NFHub values: '{range}' can't be read as an amount for certain - the VALUE sort goes by the numbers in FM's record");
                }
            }
            if (money.Count >= 2) return money[0] + " – " + money[money.Count - 1];
            if (money.Count == 1) return money[0];
            // 0.10.17: no amount - FM's own line for the value box ("Not for Sale"); the first wordy entry was the
            // agent's line ("No information from agent.") for players FM won't sell
            var shown = entries.Where(e => e.name == "TransferValueRangeString").Select(e => Clean(e.text)).FirstOrDefault(t => !string.IsNullOrWhiteSpace(t));
            if (shown != null) return shown;
            var words = entries.Select(e => Clean(e.text)).FirstOrDefault(t => !string.IsNullOrEmpty(t) && t.Length > 3 && t.Contains(' '));
            return words ?? "";
        }

        static double _readRec = -1;   // 1.0.1 (M8): ValueRead's second answer: the range's middle by the record's numbers (-1: none)
        static int _valueRecLogs;

        /// 1.0.1 (M8): the middle of the range by the numbers in FM's record: no language, no currency sign, one scale for every
        /// player (FM's own currency). SortValue holds both ends, low * 1,000,000,000 + high: 79399293093498233 beside
        /// "$107M - $126M" and a highest value of 93786026, 45265018057137809 beside "$61M - $77M" and 57463948 (the ranges
        /// logged so far). Not built like that, or no low end: the highest value alone (the same scale). -1: no value ("Not for
        /// Sale").
        static double RecordMid(List<(string name, string text)> entries)
        {
            long both = -1, max = -1;
            foreach (var (name, text) in entries)
            {
                if (name != "SortValue" && name != "TransferValueRangeMaxValue") continue;
                if (!long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n)) continue;
                if (name == "SortValue") both = n; else max = n;
            }
            if (max < 0) return -1;
            long lo = both / 1000000000, hi = both % 1000000000;
            if (lo > 0 && lo <= hi && Math.Abs(hi - max) <= max * 0.05 + 1) return (lo + hi) / 2.0;
            return max;
        }

        /// 1.0.1 (M8): does the text read for certain (mid = MoneyMid's number for it)? Every amount has FM's English ending -
        /// a capital K, M or B - or none, and mid is an exchange rate's distance from the record's number: a Turkish "B" is a
        /// thousand, read as a billion it is over 500,000 times the record's, no currency's rate. "500m", "61 Mio.", "77 М"
        /// (Cyrillic), "5 Jt", "900천" aren't certain.
        static bool MoneySure(string t, double mid, double rec)
        {
            if (mid < 0 || (rec >= 1 && mid / rec > 1e5)) return false;
            foreach (System.Text.RegularExpressions.Match m in MoneyRx.Matches(t))
            {
                string end = m.Groups[2].Value;
                if (end.Length > 0 && end != "K" && end != "M" && end != "B") return false;
                int i = m.Index + m.Length;   // (without an ending the match took the spaces after the number too)
                if (i < t.Length && char.IsLetter(t[i])) return false;
            }
            return true;
        }

        /// An amount of money as FM writes it: digits with a currency sign or a K / M / B ending (1.0.1 (M8): B, for a currency
        /// without one of the four signs that reaches billions: "₩900M - ₩1.2B").
        static bool LooksMoney(string t) => !string.IsNullOrEmpty(t) && t.Any(char.IsDigit) &&
            (t.IndexOfAny(new[] { '$', '£', '€', '¥' }) >= 0 || t.EndsWith("M") || t.EndsWith("K") || t.EndsWith("m") || t.EndsWith("k") ||
             (t.EndsWith("B") && t.Length > 1 && (char.IsDigit(t[t.Length - 2]) || char.IsWhiteSpace(t[t.Length - 2]))));

        static readonly System.Text.RegularExpressions.Regex MoneyRx = new(@"(\d+(?:[.,]\d+)?)\s*([KkMmBb]?)");

        /// "$75M", "£500K", "€1.2B" -> comparable number (for ordering only; the first amount in the text).
        static double MoneyValue(string t)
        {
            var m = MoneyRx.Match(t ?? "");
            return m.Success ? Amount(m) : 0;
        }

        /// The middle of the lowest and highest amount in these texts (every amount, also two in one text); -1: none.
        static double MoneyMid(IEnumerable<string> texts)
        {
            double lo = double.MaxValue, hi = -1;
            foreach (var t in texts)
                foreach (System.Text.RegularExpressions.Match m in MoneyRx.Matches(t ?? ""))
                {
                    double n = Amount(m);
                    if (n < lo) lo = n;
                    if (n > hi) hi = n;
                }
            return hi < 0 ? -1 : (lo + hi) / 2;
        }

        static double Amount(System.Text.RegularExpressions.Match m)
        {
            double.TryParse(m.Groups[1].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var n);
            switch (m.Groups[2].Value.ToUpperInvariant())
            {
                case "K": n *= 1e3; break;
                case "M": n *= 1e6; break;
                case "B": n *= 1e9; break;
            }
            return n;
        }

        static int ResultCount => _staffMode ? _staffResults.Count : _results.Count;

        static void GoPage(int delta)
        {
            if (ListCovered) return;   // 1.0.1 (M3, N2): not the hidden list (a page has its own arrows)
            int pages = Math.Max(1, (ResultCount + PageSize - 1) / PageSize);
            int target = Math.Max(0, Math.Min(_page + delta, pages - 1));
            if (target == _page) return;   // already at the first/last page: nothing to re-request
            bool back = target < _page;
            _page = target;
            _scrollTop = true;   // another page: start at its first row
            // staff, going back: board members / other jobs found on the pages passed were kept in place so far; drop them now
            if (_staffMode && back && WantJobs) { RequeryStaff(keepPage: true); return; }
            RenderPage();
        }

        static void ReleaseRowKeys()
        {
            foreach (var k in _rowKeys) Game.Release(k);
            _rowKeys.Clear();
        }

        static string PosString(PlayerRecord r)
        {
            var best = Enumerable.Range(0, 15).Where(i => r.Positions[i] >= 15)
                .OrderByDescending(i => r.Positions[i]).Take(3).Select(i => MemReader.PosNames[i]);
            var s = string.Join(" / ", best);
            return s.Length > 0 ? s : MemReader.PosNames[Array.IndexOf(r.Positions, r.Positions.Max())];
        }

        /// The self-check's reason, cut to fit the status line ("for Name (8/24: ...)" -> its first 60 characters).
        static string Short(string s)
        {
            s = s ?? "";
            int i = s.IndexOf(" for ", StringComparison.Ordinal);
            if (i >= 0) s = s.Substring(i + 5);
            return s.Length > 60 ? s.Substring(0, 60) + "…" : s;
        }

        static void UpdateStatus()
        {
            if (_status is null) return;
            if (!(_ageNote is null)) _ageNote.style.display = new StyleEnum<DisplayStyle>(GameDate.Today.HasValue ? DisplayStyle.None : DisplayStyle.Flex);
            var all = MemReader.All;
            var staff = MemReader.Staff;
            string state = all != null
                ? (_staffMode ? (staff != null && staff.Length > 0
                                    ? $"{staff.Length:N0} staff in the database" + (_boardHidden > 0 ? $"   ·   {_boardHidden:N0} board members hidden" : "") + (_jobHidden > 0 ? $"   ·   {_jobHidden:N0} in another job hidden" : "")
                                    : "Staff not recognised in this game's database")
                              : _clubMode ? ClubStatus()
                              : _listMode ? ListStatus()
                              : $"{all.Length:N0} players in the database")
                : MemReader.State == MemReader.Status.Ready ? "Reading the game database…"
                : MemReader.State == MemReader.Status.Searching ? "Locating the game database…"
                // 0.10.13: the three states that used to share one line, so a screenshot tells which one it is
                : MemReader.Disabled ? "Switched off for this game: memory didn't match FM's screen (" + Short(MemReader.DisabledWhy) + ") - restart FM, and send capa.log"
                : MemReader.State == MemReader.Status.Failed && MemReader.Attempts >= 5 ? "Couldn't find the game database yet - it tries again every 2 minutes while you look at players"
                : MemReader.State == MemReader.Status.Failed ? "Game database not found with that person - trying another"
                : "Waiting for the game database — open any player once if this stays";
            // FM's own top-bar date is exact: shown as it is; the age-based estimate keeps its ≈ (~ in Skin) (0.10.5)
            string date = !GameDate.Today.HasValue ? "   ·   ages appear once FM has shown a few players"
                : GameDate.FromFm ? $"   ·   in-game date {GameDate.Today:d MMM yyyy}"
                : $"   ·   in-game date ≈ {GameDate.Today:d MMM yyyy}";
            _status.text = Th.G(state + date + ValueStatus());
            PaintReadAgainNote();   // 0.10.28: beside Read again - when the list was read, reading, or why not now
            if (!(_count is null)) _count.text = all == null ? "" : $"{ResultCount:N0} match";
            if (!(_panelCount is null)) _panelCount.text = all == null ? "" : $"{ResultCount:N0} match";
            if (DetailOpen) UpdateStepper();   // 0.10.17: the results changed under an open detail (every re-query ends here)
            PaintListButton();   // 1.0.1: the page's "+  Add to list" (a new player list, a full list)
            PaintListEmpty();    // 1.0.1: LIST with nobody on it says how
            PaintTabs();   // 0.10.20: the shown tab's name follows its filters / open page
            ChangeNotesTick();   // 0.10.28: Read again's button, the CHANGE note and FILTERS' readings note follow the CA history
            IntakeNoteTick();   // 0.10.28: the intake radar's line in the top bar (HubIntake.cs)
        }

        // ------------------------------------------------------------ building blocks

        static Color Txt => Th.Hex("#E6EDF3");
        static Color Dim => Th.Hex("#8B949E");

        // 0.10.18: a held − / + keeps stepping (Unity's repeating Clickable: one step on press, then
        // every HoldEveryMs after HoldDelayMs while the pointer stays on the button)
        const long HoldDelayMs = 400, HoldEveryMs = 80;
        const float QuerySettleS = 0.25f;   // the search runs once the number has stopped for this long
        static bool _holdLogged;
        static readonly List<(Button b, Il2CppSystem.Action a)> _repeatBtns = new();

        static Button Btn(string text, Action onClick, float width = -1f, float fontSize = 13f, bool repeat = false)
        {
            var b = new Button { text = text };
            Action run = () => { FlushNumBox(); onClick(); };   // 0.10.18: a number being typed counts first
            Il2CppSystem.Action a = run;
            _keep.Add(a);
            if (repeat)
            {
                b.clickable = new Clickable(a, HoldDelayMs, HoldEveryMs);   // replaces the Button's own Clickable
                _repeatBtns.Add((b, a));
            }
            else b.add_clicked(a);
            Ui.Box(b, Th.Hex("#FFFFFF", 0.07f), 4f, Th.Hex("#FFFFFF", 0.16f), 1f);
            b.style.color = new StyleColor(Txt);
            b.style.fontSize = new StyleLength(fontSize);
            Ui.Pad(b, 8f, 3f);
            Ui.Margin(b, 0f, 0f, 4f, 0f);
            if (width > 0) b.style.width = new StyleLength(width);
            Th.Button(b, text);   // Skin: cream outline, 3px corners, the skin's font
            return b;
        }

        static Label Heading(string t)
        {
            var l = Th.Text(t, 11f, Dim, true);
            Ui.Margin(l, 0f, 12f, 0f, 5f);
            return l;
        }

        static VisualElement Stepper(Func<int> get, Action<int> set, int step, int min, int max, Action after = null, bool compact = false) =>
            Stepper(get, set, step, min, () => max, after, compact);

        /// − [n] + . Hold a button to keep stepping (0.10.18); steps land on the step's grid. The number is a
        /// box you can type into (NumBoxTick). `after` runs when the number changed.
        /// 0.10.29 (BASICS B): compact = FILTERS' BASICS look - an 84px "well" (− 20, number 44, + 20) with a line under it,
        /// borderless − / + (CompactStepper, HubBasics.cs); the logic below is the same for both looks.
        static VisualElement Stepper(Func<int> get, Action<int> set, int step, int min, Func<int> maxOf, Action after = null, bool compact = false)
        {
            var row = new VisualElement();
            Ui.Row(row);
            var nb = new NumBox { Get = get };
            var box = NewNumBox(get());
            nb.Box = box;
            // the one way a number changes, for the buttons and for typing: clamped, then searched once it settles
            bool Use(int raw)
            {
                int v = get();
                int n = Math.Max(min, Math.Min(maxOf(), raw));
                if (n == v) return false;   // held at the end, or typed the number in use: no search to run
                set(n);
                _dirty = true;
                _nextQuery = Math.Max(_nextQuery, Time.realtimeSinceStartup + QuerySettleS);   // held or typing: search once it stops
                after?.Invoke();
                return true;
            }
            nb.Apply = n => Use(n);
            Button minus = null, plus = null;
            int held = 0;   // steps in a row from a held button's repeater
            void Change(int dir)
            {
                // runs from Unity's panel scheduler while held: nothing may throw out of here
                try
                {
                    if (FromRepeater(dir < 0 ? minus : plus))
                    {
                        if (++held == 3 && !_holdLogged)
                        {
                            _holdLogged = true;
                            Log.W($"NFHub stepper: hold repeat works (3 repeats after the press, every {HoldEveryMs} ms after {HoldDelayMs} ms)");
                        }
                    }
                    else held = 0;
                    if (Use(StepTo(get(), dir, step)) && !ReferenceEquals(_numFocused, nb))
                        box.value = get().ToString();   // a box being typed in keeps its text: leaving it shows the number
                }
                catch (Exception e) { Log.ErrOnce("NFHub stepper", e); }
            }
            minus = Btn("−", () => Change(-1), compact ? 20f : 26f, compact ? 15f : 13f, repeat: true);
            plus = Btn("+", () => Change(1), compact ? 20f : 26f, compact ? 15f : 13f, repeat: true);
            row.Add(minus);
            row.Add(box);
            row.Add(plus);
            if (compact) CompactStepper(row, minus, box, plus);   // 0.10.29 (BASICS B): the look only
            _numBoxes.Add(nb);
            _refreshers.Add(() => { if (!ReferenceEquals(_numFocused, nb)) box.value = get().ToString(); });
            return row;
        }

        // 0.10.18: the steppers' numbers are boxes to type into
        const string NumBoxName = "nfhub-num";

        sealed class NumBox
        {
            public TextField Box;
            public Func<int> Get;
            public Action<int> Apply;
            public bool Editing;  // the focus was seen on its inner text element (typing), since it got the focus
            public bool Guarded;  // FM's shortcuts were paused while it had the focus (for the log)
        }

        static readonly List<NumBox> _numBoxes = new();
        static NumBox _numFocused;   // the box being typed in (kept by NumBoxTick)
        static bool _typedLogged;
        static int _numEndedFrame = -100;   // 0.10.21: the frame a box's edit last ended without NFHub's Esc (Unity ended it, or the focus went off it)
        static int _escLogs;                // 0.10.21: which side saw Esc in a box first, logged a few times per session

        static TextField NewNumBox(int value)
        {
            var box = new TextField { name = NumBoxName };
            box.maxLength = 3;
            box.value = value.ToString();
            box.style.width = new StyleLength(44f);
            box.style.fontSize = new StyleLength(13f);
            box.style.color = new StyleColor(Txt);
            StyleInput(box);
            var input = Ui.Q(box, null, "unity-text-input") ?? Ui.Q(box, "unity-text-input", null);
            if (!(input is null))
            {
                Ui.Pad(input, 3f, 2f);
                input.style.unityTextAlign = new StyleEnum<TextAnchor>(TextAnchor.MiddleCenter);
            }
            return box;
        }

        /// The number box with the keyboard focus, if the filter screen is open (null otherwise).
        static NumBox FocusedNumBox() => FocusedNumBox(out _);

        static bool _leafLogged;

        /// onBox: the focus is on the TextField itself, not on its inner text element. Typing happens on the
        /// inner element; Unity's TextField moves the focus to the field itself when Enter or Esc ends the edit
        /// (KeyboardTextEditor: Enter applies the text, Esc puts back the text from when it got the focus).
        /// Needs the LEAF focus: focusController.focusedElement is retargeted to the outermost composite root,
        /// so it names the TextField even while its inner element is being typed in.
        static NumBox FocusedNumBox(out bool onBox)
        {
            onBox = false;
            try
            {
                if (!FilterPanelOpen || _root?.panel is null || _numBoxes.Count == 0) return null;
                var fc = _root.focusController;
                if (fc is null) return null;
                Focusable leaf = null;
                bool leafKnown = true;
                try { leaf = fc.GetLeafFocusedElement(); }
                catch (Exception e)
                {
                    leafKnown = false;
                    if (!_leafLogged) { _leafLogged = true; Log.W($"NFHub number box: leaf focus not readable ({e.GetType().Name}); Enter falls back to the key"); }
                }
                var ve = (leaf ?? fc.focusedElement)?.TryCast<VisualElement>();
                for (int i = 0; i < 8 && !(ve is null); i++, ve = ve.parent)
                {
                    if (ve.name != NumBoxName) continue;
                    foreach (var nb in _numBoxes)
                        if (Ui.Same(ve, nb.Box)) { onBox = leafKnown && i == 0; return nb; }
                    return null;
                }
            }
            catch { }
            return null;
        }

        static int _enterWait;   // frames since Enter went down while a box was being typed in (0: none)

        /// Every frame NFHub is open, before Esc is looked at. A box that gets the focus is emptied, so what
        /// you type replaces the number. Nothing counts while you type. The box is read when the edit ends:
        /// Enter (Unity ends the edit itself after every key of that frame; the Enter key seen by the runner is
        /// a backup used two frames late: a key the runner sees in frame E can reach UI Toolkit only in frame
        /// E+1's dispatch, after the runner of E+1), leaving the box (another box, the filter screen closing),
        /// or any NFHub button (FlushNumBox, before its action).
        /// A whole number is used (clamped); empty or anything else leaves the number as it was.
        /// 0.10.21: escPressed is this frame's Esc. Unity's TextField can take Esc BEFORE the runner sees the key (in game,
        /// 10 Dec, two of two tries): it puts the old text back and ends the edit, so this lets go of the box before Tick
        /// looks at Esc. The frame is noted (_numEndedFrame) for EscEndedNumBoxEdit, and an edit ending in the frame
        /// Esc is seen is dropped outright, whatever text Unity left in the box.
        static void NumBoxTick(bool enterPressed, bool escPressed)
        {
            int enterWait = _enterWait;
            _enterWait = 0;
            var f = FocusedNumBox(out bool onBox);
            bool changed = !ReferenceEquals(f, _numFocused);
            if (changed)
            {
                var left = _numFocused;
                _numFocused = f;
                if (left != null)
                {
                    _numEndedFrame = Time.frameCount;   // Unity's Esc may have taken the focus off it
                    if (escPressed) DropNumBoxEdit(left);
                    else CommitNumBox(left, true);   // left by a click or Tab: the frame's keys are all in
                }
                if (f != null)
                {
                    f.Editing = false;
                    try
                    {
                        // emptied when typing focus lands in it, unless typing already began that frame
                        if (!onBox && (f.Box.value ?? "") == f.Get().ToString()) f.Box.value = "";
                    }
                    catch (Exception e) { Log.ErrOnce("NFHub number box", e); }
                }
            }
            if (f == null) return;
            if (_typing) f.Guarded = true;
            if (!onBox)
            {
                f.Editing = true;
                if (enterWait >= 2 && !changed) { CommitNumBox(f); LeaveNumBox(f); return; }   // backup: Unity didn't end it
                _enterWait = enterPressed ? 1 : enterWait > 0 && !changed ? enterWait + 1 : 0;
                return;
            }
            if (!f.Editing) return;   // on the field itself before any typing was seen: not an ended edit
            // Unity ended the edit (Enter keeps what was typed, Esc put the old number back): use it, let go
            _numEndedFrame = Time.frameCount;
            if (escPressed) DropNumBoxEdit(f);   // 0.10.21: Unity took this frame's Esc first
            else CommitNumBox(f);
            LeaveNumBox(f);
        }

        /// Before any NFHub button acts: a number still being typed counts first. Unity runs a button's
        /// action on the press (−/+) or release, before NFHub's next frame would see the box left, so
        /// without this the late commit would undo the button (+ after typing, a preset, Reset all).
        static void FlushNumBox()
        {
            var nb = _numFocused;
            if (nb == null) return;
            _numFocused = null;   // the next frame sees the focus on the button: nothing more to do
            CommitNumBox(nb, true);
        }

        /// The last number a box got because it was LEFT (a click elsewhere, a button), and when. A quick
        /// "140+" button clicked right after typing 140 must not read it as already on and switch it off:
        /// leaving the box puts 140 in use just before the button's own action runs.
        static (int value, float at) _leftCommit = (int.MinValue, -10f);

        internal static bool JustTyped(int value) =>
            _leftCommit.value == value && Time.realtimeSinceStartup - _leftCommit.at < 0.8f;

        /// Use the number typed into the box (clamped), or keep the old one for an empty box or letters,
        /// then show the number in use.
        static void CommitNumBox(NumBox nb, bool byLeaving = false)
        {
            try
            {
                string t = (nb.Box.value ?? "").Trim();
                int before = nb.Get();
                if (int.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out int n)) nb.Apply(n);
                if (byLeaving && nb.Get() != before) _leftCommit = (nb.Get(), Time.realtimeSinceStartup);
                nb.Box.value = nb.Get().ToString();
                if (t.Length > 0 && t != before.ToString() && !_typedLogged)
                {
                    _typedLogged = true;
                    Log.W($"NFHub number box: typed '{t}' -> {nb.Get()} in use (was {before}), FM shortcuts were {(nb.Guarded ? "paused" : "NOT paused")}");
                }
                nb.Guarded = false;
            }
            catch (Exception e) { Log.ErrOnce("NFHub number box", e); }
        }

        /// Take the focus off a box (Enter, Esc). _numFocused is cleared first, so the next frame
        /// doesn't treat it as left (and commit again).
        static void LeaveNumBox(NumBox nb)
        {
            if (ReferenceEquals(_numFocused, nb)) _numFocused = null;
            try { nb.Box.Blur(); }
            catch (Exception e) { Log.ErrOnce("NFHub number box blur", e); }
        }

        /// Esc while typing in a number box: the edit is dropped and the old number comes back.
        static bool CancelNumBoxEdit()
        {
            var nb = _numFocused;
            if (nb == null) return false;
            DropNumBoxEdit(nb);
            LeaveNumBox(nb);
            if (_escLogs++ < 4) Log.W("NFHub number box: Esc dropped the edit (NFHub saw the key first)");
            return true;
        }

        /// The typed text is thrown away: the number in use goes back into the box.
        static void DropNumBoxEdit(NumBox nb)
        {
            try { nb.Box.value = nb.Get().ToString(); }
            catch (Exception e) { Log.ErrOnce("NFHub number box", e); }
            nb.Guarded = false;
        }

        /// 0.10.21: Esc that a box's edit already took. When Unity's TextField sees Esc first, NumBoxTick has let go of
        /// the box before Tick looks at the key, CancelNumBoxEdit finds no box, and that Esc closed the filter screen
        /// too (with a page under it, the page as well: in game 10 Dec). An edit that ended without NFHub in this
        /// frame or the two before owns this Esc; nobody ends an edit and then presses Esc that fast.
        static bool EscEndedNumBoxEdit()
        {
            int ago = Time.frameCount - _numEndedFrame;
            if (ago < 0 || ago > 2) return false;
            _numEndedFrame = -100;
            if (_escLogs++ < 4) Log.W($"NFHub number box: Esc dropped the edit (FM's text box saw the key first, {ago} frame(s) before NFHub); the filter screen stays");
            return true;
        }

        /// True when this step comes from the button's repeater (held down), not from a press or a key.
        /// Unity's Clickable steps on the press before it starts or resumes its repeater, and pauses the
        /// repeater on release, so the repeater only runs between those: exact at any frame rate.
        static bool FromRepeater(Button b)
        {
            try { return b?.clickable?.m_Repeater?.isActive == true; }
            catch { return false; }   // only the log line depends on it
        }

        /// A hold cut short by NFHub leaving the screen (Esc, FM navigating) never gets its release: Unity's
        /// Clickable stays pressed with its repeater armed, and back on screen it would step on mouse-over alone.
        /// Every reopen (the tree is off FM's panel then) pauses such a repeater and gives the button a fresh
        /// Clickable. Only when the pause took: the old Clickable without its button would throw in Unity's
        /// scheduler every frame if its repeater still ran, which is far worse than stepping on mouse-over.
        static void ResetRepeatButtons()
        {
            foreach (var (b, a) in _repeatBtns)
            {
                try
                {
                    var rep = b.clickable?.m_Repeater;
                    if (rep is null || !rep.isActive) continue;   // released normally: nothing armed
                    rep.Pause();
                    if (rep.isActive)
                    {
                        Log.W($"NFHub stepper: a held '{b.text}' was cut short and its repeat did not stop; kept as it is");
                        continue;
                    }
                    b.clickable = new Clickable(a, HoldDelayMs, HoldEveryMs);
                    Log.W($"NFHub stepper: a held '{b.text}' was cut short by NFHub closing; its button starts fresh");
                }
                catch (Exception e) { Log.ErrOnce("NFHub stepper reset", e); }
            }
        }

        /// The next value on the step's grid in that direction: up from 1 or 4 is 5, down from 7 is 5, down from 5 is 0.
        static int StepTo(int v, int dir, int step)
        {
            if (step <= 0) return v;
            int below = (int)Math.Floor((double)v / step) * step;   // the grid value at or under v
            return dir > 0 ? below + step : below == v ? v - step : below;
        }

        static VisualElement Range(string label, Func<int> getMin, Action<int> setMin, Func<int> getMax, Action<int> setMax, int step, int min, int max, int[] quick = null,
                                   bool compact = false) =>
            Range(label, getMin, setMin, getMax, setMax, step, min, () => max, quick, compact);

        /// 0.10.29 (BASICS B): compact = BASICS' look - a 116px label column, the compact steppers (Stepper), a centred
        /// 16px dash, and the quick minimums as one joined bar (QuickMins). Same steppers, same quick-button logic.
        static VisualElement Range(string label, Func<int> getMin, Action<int> setMin, Func<int> getMax, Action<int> setMax, int step, int min, Func<int> max, int[] quick = null,
                                   bool compact = false)
        {
            var row = new VisualElement();
            Ui.Row(row);
            if (compact) Ui.Margin(row, 0f, BasicsRowGap, 0f, 0f);
            else Ui.Margin(row, 0f, 3f, 0f, 3f);
            var l = Th.Text(label, 13f, Txt);
            l.style.width = new StyleLength(compact ? BasicsLabelW : 44f);
            if (compact) l.style.flexShrink = new StyleFloat(0f);
            row.Add(l);
            Action paint = null;   // the quick buttons, built below: the lit one follows the minimum
            // 1.0.1 (S10): the two boxes push each other, as the quick minimums do: a minimum over the maximum lifts the
            // maximum to the top, a maximum under the minimum drops the minimum to the bottom ("CA 140–130" listed nobody)
            NumBox minBox = null, maxBox = null;
            void Push(NumBox other, Func<int> get, Action<int> set, int to)
            {
                string was = get().ToString();
                set(to);
                // (also a box that has just got the focus and still shows the old number: NumBoxTick empties it for typing)
                if (other != null && (!ReferenceEquals(_numFocused, other) || other.Box.value == was)) other.Box.value = get().ToString();
            }
            row.Add(Stepper(getMin, v => { setMin(v); if (getMax() < v) Push(maxBox, getMax, setMax, max()); }, step, min, max, () => paint?.Invoke(), compact));
            minBox = _numBoxes[_numBoxes.Count - 1];   // (Stepper adds its box last)
            var dash = Th.Text("–", 13f, Dim);
            if (compact)
            {
                dash.style.width = new StyleLength(16f);
                dash.style.flexShrink = new StyleFloat(0f);
                dash.style.unityTextAlign = new StyleEnum<TextAnchor>(TextAnchor.MiddleCenter);
            }
            else Ui.Margin(dash, 2f, 0f, 6f, 0f);
            row.Add(dash);
            row.Add(Stepper(getMax, v => { setMax(v); if (getMin() > v) Push(minBox, getMin, setMin, min); }, step, min, max, () => paint?.Invoke(), compact));
            maxBox = _numBoxes[_numBoxes.Count - 1];
            if (quick == null || quick.Length == 0) return row;
            var box = new VisualElement();
            Ui.Column(box);
            box.Add(row);
            box.Add(QuickMins(label, quick, getMin, setMin, getMax, setMax, min, max, out paint, compact));
            return box;
        }

        /// 0.10.18: one click for a usual minimum ("140+"). The lit one is the current minimum; clicking it
        /// again clears the minimum. A minimum above the maximum lifts the maximum to the top.
        /// 0.10.29 (BASICS B): compact = one joined bar (JoinedButton / PaintJoined, HubBasics.cs) under the steppers, past
        /// the 116px label column; the click logic is the same.
        static VisualElement QuickMins(string label, int[] values, Func<int> getMin, Action<int> setMin, Func<int> getMax, Action<int> setMax,
                                       int min, Func<int> maxOf, out Action paint, bool compact = false)
        {
            var row = new VisualElement();
            row.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            if (compact)
            {
                row.style.flexWrap = new StyleEnum<Wrap>(Wrap.NoWrap);
                row.style.width = new StyleLength(QuickBarW);
                row.style.flexShrink = new StyleFloat(0f);
                Ui.Margin(row, BasicsLabelW, 3f, 0f, 0f);   // under the steppers, past the label column
            }
            else
            {
                row.style.flexWrap = new StyleEnum<Wrap>(Wrap.Wrap);
                Ui.Margin(row, 44f, 0f, 0f, 4f);   // under the steppers, past the label
            }
            var chips = new Button[values.Length];
            for (int i = 0; i < values.Length; i++)
            {
                int v = values[i];
                chips[i] = Btn(v + "+", () =>
                {
                    try
                    {
                        // a lit button switches off - unless it is lit only because the box was just left with
                        // the same number typed in (0.10.18): then the click means "this one", it stays on
                        if (getMin() == v && !JustTyped(v)) setMin(min);
                        else
                        {
                            setMin(v);
                            if (getMax() < v) setMax(maxOf());
                        }
                        FiltersChanged(label + " " + v + "+");   // steppers, these buttons and the filter chips
                    }
                    catch (Exception e) { Log.ErrOnce("NFHub quick minimum", e); }
                }, -1f, 12f);
                if (compact)   // 0.10.29 (BASICS B): joined, in the skin's Barlow SemiBold as the mockup's (digits and "+")
                {
                    JoinedButton(chips[i], QuickBarW / values.Length, QuickBarH);
                    Th.Font(chips[i], Th.FontCaps);
                }
                else Ui.Margin(chips[i], 0f, 0f, 4f, 0f);
                row.Add(chips[i]);
            }
            void Paint()
            {
                int m = getMin();
                if (compact)   // 0.10.29 (BASICS B): one painter for the joined bar (shared edges depend on the lit one)
                {
                    PaintJoined(chips, Array.IndexOf(values, m), false);
                    return;
                }
                for (int i = 0; i < chips.Length; i++) PaintChip(chips[i], m == values[i]);
            }
            _refreshers.Add(Paint);
            Paint();
            paint = Paint;
            return row;
        }

        static string Pretty(string key) => key switch
        {
            "Movement" => "Off The Ball",
            "TendencyToPunch" => "Punching",
            "RushingOut" => "Rushing Out",
            "OneOnOnes" => "One On Ones",
            "FreeKicks" => "Free Kicks",
            _ => string.Concat(key.Select((c, i) => i > 0 && char.IsUpper(c) ? " " + c : c.ToString())),
        };

        /// Show the filter sections and column titles that belong to the current mode.
        static void ShowModeSections()
        {
            void Show(VisualElement e, bool on) { if (!(e is null)) e.style.display = new StyleEnum<DisplayStyle>(on ? DisplayStyle.Flex : DisplayStyle.None); }
            foreach (var e in _playerOnly) Show(e, !_staffMode);
            foreach (var e in _notClub) Show(e, !_staffMode && !OneClub);
            foreach (var e in _staffOnly) Show(e, _staffMode);
            // job titles ("Head of Youth Development") need more room than position lists
            // and "Director of football 16 · Recruitment analyst 15" more than a transfer value
            float pos = _staffMode ? 250f : ColWidth("POSITION"), club = _staffMode ? 200f : ColWidth("CLUB"), nation = _staffMode ? 130f : ColWidth("NATION"),
                  value = _staffMode ? 340f : ColWidth("VALUE");
            void W(VisualElement e, float w) { if (!(e is null)) e.style.width = new StyleLength(w); }
            // the header cells (sort buttons since 0.10.7: their width, not their label's)
            W(HdrCell("POSITION"), pos); W(HdrCell("CLUB"), club); W(HdrCell("NATION"), nation); W(HdrCell("VALUE"), value);
            foreach (var r in _rows) { W(r.Pos, pos); W(r.Club, club); W(r.Nation, nation); W(r.ValueBox, value); if (!_staffMode) Th.ShowStars(r.Stars, -1); }
            // FM's potential estimate and the contract end: players only
            Show(_hdrFmPa, !_staffMode);
            Show(_hdrContract, !_staffMode);
            Show(HdrCell("PLAYING TIME"), !_staffMode);   // 0.10.23: players only
            foreach (var r in _rows) { Show(r.FmPa, !_staffMode); Show(r.Contract, !_staffMode); Show(r.PlayingBox, !_staffMode); }
            SyncRoleColumn();   // 0.10.23: ROLE while a role is picked (players)
            SyncSimilarColumn();   // 0.10.28: SIMILAR while a target is set
            SyncChangeColumn();   // 0.10.28: CHANGE while FILTERS' CA change is on
            SyncOptionalColumns();   // 0.10.28: after the lines above, which it overrides for players: CLUB narrower, PLAYING TIME may hide
            PaintSortHeaders();   // the titles of the mode (JOB, BEST AT / ROLE RATING) and its sort
            // 0.10.29 (BASICS B): a BASICS section sheet shown by FIND follows its rows' mode wrappers set above (CLUB <-> NATION,
            // the refreshers' order); nothing to do before BASICS is built
            ShowBasicsSections(Fold((_filterSearch?.value ?? "").Trim()));
        }

        static float ColWidth(string title) => Cols.First(c => c.title == title).width;

        /// 0 PLAYERS, 1 STAFF, 2 CLUB (the players of the manager's club: HubClub), 3 LIST (the user's own list: HubList, 1.0.1).
        static int ModeOf => _staffMode ? 1 : _clubMode ? 2 : _listMode ? 3 : 0;
        const int ModeCount = 4;   // every array kept per mode has this many places

        /// PLAYERS / STAFF / CLUB / LIST. Each mode keeps its own filters and sort; the page starts at 1.
        static void SetMode(int mode)
        {
            CloseCompare("mode");   // 0.10.28: a mode button over Compare shows that mode's list (or page)
            if (ModeOf == mode) return;
            FlushNumBox();   // 0.10.18: a number still being typed goes to the mode it was typed in
            CloseDetail();
            DropHeldPage();   // 1.0.1 (M3): a page still waiting for the list goes too
            _modeSorts[ModeOf] = (_sort, _desc);
            _staffMode = mode == 1;
            _clubMode = mode == 2;
            _listMode = mode == 3;
            bool staff = _staffMode;
            (_sort, _desc) = _modeSorts[mode];
            if (_sort == SortKey.Role && (!staff || F.Role == Staff.Role.Any)) (_sort, _desc) = (staff ? SortKey.CA : SortKey.PA, true);
            if (_sort == SortKey.PlayerRole && (staff || F.RolePhase < 0)) (_sort, _desc) = (staff || _clubMode ? SortKey.CA : SortKey.PA, true);   // 0.10.23
            if (_sort == SortKey.Similar && (staff || F.SimIdx < 0)) (_sort, _desc) = (staff || _clubMode ? SortKey.CA : SortKey.PA, true);   // 0.10.28
            if (_sort == SortKey.CaChange && (staff || F.ChangeDir == 0)) (_sort, _desc) = (staff || _clubMode ? SortKey.CA : SortKey.PA, true);   // 0.10.28
            if (_sort == SortKey.Training && (!staff || F.Train == Staff.Train.None)) (_sort, _desc) = (staff ? SortKey.CA : SortKey.PA, true);   // 0.10.23
            if (!SortableNow(_sort)) (_sort, _desc) = (SortKey.CA, true);   // staff: no position / club / value sort
            RefreshTree();   // most people of the mode now shown first; leagues and clubs only for players
            RefreshAll();
            ApplyFilterSearch();   // the attribute list changes with the mode
            Log.W("NFHub mode: " + (staff ? "staff" : _clubMode ? (NationJob ? "club (nation list)" : "club") : _listMode ? "list" : "players"));
            // now, not on the next tick: until then the rows would still show the other mode's
            // people while a row click already reads this mode's results
            _dirty = _autoDirty = false;
            Requery();
        }

        static void PaintChip(Button chip, bool on)
        {
            if (Th.Skin) { Th.Chip(chip, on); return; }
            Ui.Box(chip, on ? Th.Hex("#F5C542", 0.25f) : Th.Hex("#FFFFFF", 0.07f), 4f,
                   on ? Th.Hex("#F5C542", 0.8f) : Th.Hex("#FFFFFF", 0.16f), 1f);
        }

        static void RefreshAll()
        {
            if (!(_name is null)) _name.value = F.Name;
            foreach (var r in _refreshers) r();
            PaintSortHeaders();
        }

        // ------------------------------------------------------------ right: results

        static readonly (string title, float width, SortKey? sort)[] Cols =
        {
            ("NAME", 330f, SortKey.Name), ("AGE", 64f, SortKey.Age), ("POSITION", 190f, SortKey.Pos),
            ("CLUB", 260f, SortKey.Club), ("NATION", 180f, SortKey.Nation), ("CA", 70f, SortKey.CA), ("PA", 70f, SortKey.PA),
            ("CHANGE", 72f, SortKey.CaChange),   // 0.10.28: shown while FILTERS' CA change is on (SyncChangeColumn); 72: "CHANGE" + the sort arrow
            ("SIMILAR", 72f, SortKey.Similar),   // 0.10.28: shown while a Similar players target is set (SyncSimilarColumn)
            ("ROLE", 136f, SortKey.PlayerRole),   // 0.10.23: shown while a role is picked (SyncRoleColumn)
            ("FM PA", 76f, SortKey.FmPa), ("+/-", 60f, SortKey.Growth), ("CONTRACT", 104f, SortKey.Contract),
            ("PLAYING TIME", 190f, SortKey.Playing),   // 0.10.23: the contract's agreed playing time (HubPlaying); 190: "First-Choice Goalkeeper" and a loanee's L stamp fit
            ("VALUE", 180f, SortKey.Value),
        };
        static VisualElement _hdrFmPa, _hdrContract;   // players only (staff: no FM estimate; contracts not read)
        static readonly Dictionary<string, VisualElement> _hdrCells = new();   // each column's header cell, by its Cols title (widths per mode)

        static VisualElement HdrCell(string title) => _hdrCells.TryGetValue(title, out var e) ? e : null;

        /// The result list: column headers and the 20 rows (the bar above it is BuildTopBar).
        static VisualElement BuildResults()
        {
            var col = new VisualElement();
            Ui.Column(col);
            col.style.flexGrow = new StyleFloat(1f);
            if (Th.Skin) Ui.Pad(col, 8f, 6f);   // on the body sheet with the tabs (Open, 0.10.20)

            // column headers (click to sort)
            var hdr = new VisualElement();
            Ui.Row(hdr);
            Ui.Margin(hdr, 0f, 4f, 0f, 2f);
            Ui.Pad(hdr, 10f, 6f);
            hdr.style.backgroundColor = new StyleColor(Th.Hex("#161B22"));
            if (Th.Skin)
            {
                Ui.Margin(hdr, 0f, 0f, 0f, 0f);
                hdr.style.borderBottomWidth = new StyleFloat(1f);
                hdr.style.borderBottomColor = new StyleColor(Th.Rule);
            }
            foreach (var (title, width, sort) in Cols)
            {
                if (sort.HasValue)
                {
                    var key = sort.Value;
                    var b = new Button { text = "" };
                    // first click: A-Z / soonest first or highest first (AscFirst); a click again turns it round. Staff:
                    // JOB / CLUB / BEST AT don't sort (SortableNow)
                    Il2CppSystem.Action a = (Action)(() =>
                    {
                        if (!SortableNow(key)) return;
                        SetSort(key, _sort == key ? !_desc : !AscFirst(key));
                        _dirty = true;
                    });
                    _keep.Add(a);
                    b.add_clicked(a);
                    Ui.Box(b, Color.clear, 0f);
                    Ui.Pad(b, 0f, 0f);
                    Ui.Margin(b, 0f, 0f, 0f, 0f);
                    b.style.width = new StyleLength(width);
                    b.style.alignItems = new StyleEnum<Align>(Align.FlexStart);
                    var l = Th.Text(title, 11f, Dim, true);
                    b.Add(l);
                    _sortLabels[key] = l;
                    if (Th.Skin)
                    {
                        // the skin's caption font has no ▼ ▲ (0.10.0 showed nothing): the arrow is a label of its own in
                        // the body font, which has ↓ ↑
                        Ui.Row(b);
                        b.style.justifyContent = new StyleEnum<Justify>(Justify.FlexStart);
                        var arrow = Th.Text("", 11f, Dim);
                        Ui.Margin(arrow, 3f, 0f, 0f, 0f);
                        b.Add(arrow);
                        _sortArrows[key] = arrow;
                    }
                    hdr.Add(b);
                    _hdrCells[title] = b;
                    if (key == SortKey.FmPa) _hdrFmPa = b;
                    if (key == SortKey.Contract) _hdrContract = b;
                    if (key == SortKey.Pos) _hdrPos = l;   // "JOB" in staff mode (HeaderTitle); a caption-font sample (LookCheck)
                }
                else
                {
                    var l = Th.Text(title, 11f, Dim, true);
                    l.style.width = new StyleLength(width);
                    hdr.Add(l);
                    _hdrCells[title] = l;
                }
            }
            col.Add(hdr);
            col.Add(BuildRoleNote());   // 0.10.23: what the ROLE column shows, while a role is picked
            col.Add(BuildSimilarNote());   // 0.10.28: what the SIMILAR column shows, while a target is set
            col.Add(BuildChangeNote());   // 0.10.28: what CHANGE compares with (or why there is nothing yet) + Read again
            col.Add(BuildListEmpty());   // 1.0.1: LIST with nobody on it

            // rows, in a scroll view (a page holds up to 200; the column's height is fixed by the screen)
            _rowsScroll = new ScrollView(ScrollViewMode.Vertical);
            _rowsScroll.style.flexGrow = new StyleFloat(1f);
            Th.Scroll(_rowsScroll);   // Skin: FM's thin scroll bar
            try { _rowsScroll.mouseWheelScrollSize = RowH * 3f; } catch { }   // 3 rows per wheel step
            col.Add(_rowsScroll);
            _rowsBox = _rowsScroll.contentContainer;
            if (Th.Skin) col.Add(Th.Legend());   // what the CA / PA colours mean
            EnsureRows(PageSize);
            PaintSortHeaders();
            return col;
        }

        /// Result row i: a button (a click opens that row's detail) with one label per column.
        static void MakeRow(int i)
        {
            var box = new Button { text = "" };
            int ri = i;
            Il2CppSystem.Action open = (Action)(() => OpenDetail(ri));
            _keep.Add(open);
            box.add_clicked(open);
            Ui.Row(box);
            box.style.height = new StyleLength(RowH);
            box.style.flexShrink = new StyleFloat(0f);
            Ui.Margin(box, 0f, 0f, 0f, 0f);
            Ui.Pad(box, 10f, 0f);
            Ui.Box(box, i % 2 == 0 ? Th.Hex("#FFFFFF", 0.025f) : Color.clear, 0f);
            if (Th.Skin)
            {
                Ui.Box(box, Color.clear, 0f);
                box.style.borderBottomWidth = new StyleFloat(1f);
                box.style.borderBottomColor = new StyleColor(Th.Rule2);
            }
            Label Cell(string title, float size = 13f, bool bold = false)
            {
                var l = Th.Text("", size, Txt, bold);
                l.style.width = new StyleLength(ColWidth(title));
                l.style.overflow = new StyleEnum<Overflow>(Overflow.Hidden);
                l.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.NoWrap);
                box.Add(l);
                return l;
            }
            // in Cols order
            var row = new RowUi { Box = box };
            // 0.10.22: NAME = the name, then an N stamp for a newgen; a long name shortens (…) before the stamp
            var nameBox = new VisualElement { pickingMode = PickingMode.Ignore };
            Ui.Row(nameBox);
            nameBox.style.width = new StyleLength(ColWidth("NAME"));
            nameBox.style.overflow = new StyleEnum<Overflow>(Overflow.Hidden);
            var nm = Th.Text("", 14f, Txt, true);
            nm.style.flexShrink = new StyleFloat(1f);
            nm.style.minWidth = new StyleLength(0f);
            nm.style.overflow = new StyleEnum<Overflow>(Overflow.Hidden);
            nm.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.NoWrap);
            nm.style.textOverflow = new StyleEnum<TextOverflow>(TextOverflow.Ellipsis);
            nameBox.Add(nm);
            row.Ng = Th.Stamp("N", 10f);
            Ui.Margin(row.Ng, 6f, 0f, 10f, 0f);
            nameBox.Add(row.Ng);
            box.Add(nameBox);
            row.Name = nm;
            row.Age = Cell("AGE");
            row.Pos = Cell("POSITION");
            row.Club = Cell("CLUB");
            row.Club.style.textOverflow = new StyleEnum<TextOverflow>(TextOverflow.Ellipsis);   // "(loan from …)" can be long (0.10.17)
            row.Nation = Cell("NATION");
            row.CA = Cell("CA", 14f, true);
            row.PA = Cell("PA", 14f, true);
            if (Th.Skin) { row.CaBar = SkinNumber(row.CA); row.PaBar = SkinNumber(row.PA); }
            // 0.10.28: CHANGE (hidden until FILTERS' CA change is on): "+6" / "-3" / "–" in the change colours (Skin: the number font)
            row.Chg = Cell("CHANGE", 14f, true);
            if (Th.Skin)
            {
                Th.Font(row.Chg, Th.FontTitle);
                row.Chg.style.alignSelf = new StyleEnum<Align>(Align.Stretch);
                row.Chg.style.unityTextAlign = new StyleEnum<TextAnchor>(TextAnchor.MiddleLeft);
            }
            row.Chg.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
            // 0.10.28: SIMILAR (hidden until a Similar players target is set): the % in the tier colour, Skin: number font + bar
            row.Sim = Cell("SIMILAR", 14f, true);
            if (Th.Skin) row.SimBar = SkinNumber(row.Sim);
            row.Sim.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
            MakeRoleCell(row);   // 0.10.23: ROLE (hidden until a role is picked)
            row.FmPa = Cell("FM PA");
            row.Growth = Cell("+/-");
            row.Contract = Cell("CONTRACT");
            // PLAYING TIME = the contract's playing time, then an L stamp for a loanee (11 Dec, as NAME's N); a long text
            // shortens (…) before the stamp
            var ptBox = new VisualElement { pickingMode = PickingMode.Ignore };
            Ui.Row(ptBox);
            ptBox.style.width = new StyleLength(ColWidth("PLAYING TIME"));
            ptBox.style.overflow = new StyleEnum<Overflow>(Overflow.Hidden);
            var pt = Th.Text("", 13f, Txt, false);
            pt.style.flexShrink = new StyleFloat(1f);
            pt.style.minWidth = new StyleLength(0f);
            pt.style.overflow = new StyleEnum<Overflow>(Overflow.Hidden);
            pt.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.NoWrap);
            pt.style.textOverflow = new StyleEnum<TextOverflow>(TextOverflow.Ellipsis);
            ptBox.Add(pt);
            row.Ln = Th.Stamp("L", 10f);
            Ui.Margin(row.Ln, 6f, 0f, 10f, 0f);
            ptBox.Add(row.Ln);
            box.Add(ptBox);
            row.Playing = pt;
            row.PlayingBox = ptBox;
            // VALUE = the text; staff with a training category picked get NFHub's stars before it (0.10.23, TRAINING ROLES)
            var valBox = new VisualElement { pickingMode = PickingMode.Ignore };
            Ui.Row(valBox);
            valBox.style.width = new StyleLength(ColWidth("VALUE"));
            valBox.style.overflow = new StyleEnum<Overflow>(Overflow.Hidden);
            row.Stars = Th.NewStars(15f);
            Ui.Margin(row.Stars.Root, 0f, 0f, 8f, 0f);
            valBox.Add(row.Stars.Root);
            var val = Th.Text("", 13f, Txt, false);
            val.style.flexShrink = new StyleFloat(1f);
            val.style.minWidth = new StyleLength(0f);
            val.style.overflow = new StyleEnum<Overflow>(Overflow.Hidden);
            val.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.NoWrap);
            val.style.textOverflow = new StyleEnum<TextOverflow>(TextOverflow.Ellipsis);
            valBox.Add(val);
            box.Add(valBox);
            row.Value = val;
            row.ValueBox = valBox;
            _rows.Add(row);
            _rowsBox.Add(box);
        }

        /// Skin: a CA / PA cell as tall as the row, in the skin's number font, with its value bar under the number.
        static VisualElement SkinNumber(Label l)
        {
            Th.Font(l, Th.FontTitle);
            l.style.alignSelf = new StyleEnum<Align>(Align.Stretch);
            l.style.unityTextAlign = new StyleEnum<TextAnchor>(TextAnchor.MiddleLeft);
            return Th.NewValueBar(l);
        }

        // Skin: the row opened last keeps a blue mark (players and staff apart: their indexes are different lists)
        static int _markIdx = -1;
        static int _markMode = -1;
        static bool _markStaff;

        static void PaintMark(RowUi row, bool on)
        {
            if (!Th.Skin || row?.Box is null) return;
            row.Box.style.backgroundColor = new StyleColor(on ? Th.Sel : Color.clear);
        }

        static void MarkOpened(int ri, int index, bool staff)
        {
            _markIdx = index;   // in both looks: NFHub opens again at this row (0.10.17); only Skin paints the mark
            _markStaff = staff;
            _markMode = ModeOf;   // PLAYERS, CLUB and LIST share _markStaff = false: the place is per mode
            // 0.10.28 (ADDENDUM B): his lasting reference now, while his row is in the list (a save switch can't look him up)
            int k = _page * PageSize + ri;
            _markRef = staff ? (k >= 0 && k < _staffResults.Count && _staffResults[k].Index == index ? PersonOf(_staffResults[k]) : null)
                             : (k >= 0 && k < _results.Count && _results[k].Index == index ? PersonOf(_results[k]) : null);
            if (!Th.Skin) return;
            for (int i = 0; i < _rows.Count; i++) PaintMark(_rows[i], i == ri);
        }

        static void SetSort(SortKey key, bool desc)
        {
            _sort = key;
            _desc = desc;
            PaintSortHeaders();
        }

        /// A column's title in the mode shown: staff mode has JOB for POSITION and BEST AT / ROLE RATING for VALUE.
        static string HeaderTitle(SortKey key)
        {
            string t = Cols.First(c => c.sort == key).title;
            if (!_staffMode) return t;
            if (key == SortKey.Value && F.Train != Staff.Train.None)   // 0.10.23: the title names the sort (the last of job / training picked)
                return _sort == SortKey.Role && F.Role != Staff.Role.Any
                    ? "ROLE RATING  ·  " + Staff.TrainDefOf(F.Train).Short.ToUpperInvariant() + " STARS"
                    : "TRAINING: " + Staff.TrainName(F.Train).ToUpperInvariant();
            return key == SortKey.Pos ? "JOB" : key == SortKey.Value ? (F.Role != Staff.Role.Any ? "ROLE RATING" : "BEST AT") : t;
        }

        /// Every header's title (by mode) and the sort shown (gold, ↓ / ↑) - the one place header texts are set.
        static void PaintSortHeaders()
        {
            foreach (var kv in _sortLabels)
            {
                string title = HeaderTitle(kv.Key);
                bool on = kv.Key == _sort && SortableNow(kv.Key);
                var color = new StyleColor(on ? Th.Hex("#F5C542") : Dim);
                if (_sortArrows.TryGetValue(kv.Key, out var arrow))
                {
                    kv.Value.text = title;
                    arrow.text = on ? (_desc ? "↓" : "↑") : "";
                    arrow.style.color = color;
                }
                else kv.Value.text = on ? $"{title} {(_desc ? "▼" : "▲")}" : title;
                kv.Value.style.color = color;
            }
        }
    }
}
