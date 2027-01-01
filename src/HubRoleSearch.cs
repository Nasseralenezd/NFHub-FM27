using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;

namespace FM27CAPA
{
    /// The role search (0.10.23): pick a tactic role (FILTERS, under POSITIONS) and the list keeps the players FM would
    /// rate in it, best first, with a ROLE column.
    ///
    /// The order and the filter use NFHub's role score WITHOUT form (RoleModel.ScoreBest, s = null): it comes from the
    /// player record alone, so the query reads no memory and the order doesn't jump with the team, the date or a match.
    /// ROLE shows that score on the CA scale ("role ability", score / 220) and the position he is best at in the role.
    /// The same numbers as the player page's (checked on 107 million rows against RoleModel.Rate, 11 Dec 2026).
    ///
    /// Next to it a blue "≈17": NFHub's 1-20 role number against the manager's club, worked out as on the player page
    /// (with form, FM's date, the club's reference) for the rows on screen only. Shown as an estimate from the start (the
    /// user's choice, 11 Dec 2026), not only once the page's check against FM's own numbers accepted them; hidden when
    /// that check finds them more than 1 off too often, for the manager's own club players (FM rates them itself, the
    /// young ones on its youth scale) and for a national team until FM's numbers on the player pages pin its reference
    /// down (the best fit, not only an accepted one: Norway's fit 0.2% wide, 30 of 30 within 1, never 95% exact).
    static partial class Hub
    {
        static readonly RoleModel.Player _rp = new();            // one reused player for the query (no garbage per player)
        static int _rolePhaseShown;                              // the picker shows in (0) or out of (1) possession roles
        static readonly VisualElement[] _rolePhaseBlocks = new VisualElement[2];
        static readonly List<string>[] _rolePhaseKeys = { new(), new() };   // FIND keys of each block's roles
        // 0.10.23: the picker's pitch lines (title, roles): shown for the picked positions only (and the picked role's line)
        static readonly List<(VisualElement box, int phase, int mask, int[] bits)> _roleLineBoxes = new();
        static Label _roleLinesHint;
        static Label _roleNote, _roleOffNote;
        static VisualElement _roleMinBox;
        static int _roleQueryLogs, _lastLoggedRoleKey;
        static readonly int[] RoleMins = { 0, 100, 120, 140, 160 };

        /// The pitch lines of the picker, top to bottom: title and the positions (MemReader.PosNames) a role is listed under.
        static readonly (string title, string[] pos)[] RoleLines =
        {
            ("STRIKER", new[] { "ST" }), ("ATTACKING MIDFIELD", new[] { "AMC" }), ("WINGER", new[] { "AML", "AMR" }),
            ("CENTRAL MIDFIELD", new[] { "MC" }), ("WIDE MIDFIELD", new[] { "ML", "MR" }), ("DEFENSIVE MIDFIELD", new[] { "DM" }),
            ("WING-BACK", new[] { "WBL", "WBR" }), ("FULL-BACK", new[] { "DL", "DR" }), ("CENTRE-BACK", new[] { "DC" }),
            ("GOALKEEPER", new[] { "GK" }),
        };

        /// Other names FIND knows a role by (older FM names, short forms).
        static readonly Dictionary<(bool ip, int bit), string> RoleAliases = new()
        {
            [(true, 49)] = "inverted winger iw", [(true, 27)] = "inverted winger inverted forward if", [(true, 44)] = "inverted wing back iwb",
            [(true, 52)] = "inverted full back ifb", [(true, 40)] = "false 9 f9", [(true, 24)] = "ball playing defender bpd",
            [(true, 18)] = "target man tm", [(true, 41)] = "shadow striker ss", [(true, 16)] = "b2b bbm", [(true, 15)] = "dlp regista",
            [(true, 17)] = "ap", [(true, 10)] = "dlf", [(true, 32)] = "enganche trequartista", [(true, 35)] = "hb", [(true, 38)] = "awb",
            [(false, 40)] = "inverted", [(false, 1)] = "sk",
        };

        // ------------------------------------------------------------ state

        static bool RoleTablesOff => MemReader.All != null && !RoleModelOk();

        /// A role is picked and the role tables match this FM (players only).
        static bool RoleSearchOn(Filters f) => !_staffMode && f.RolePhase >= 0 && RoleModelOk();

        /// The positions the role counts at: those of the pitch picks that carry the role, else all of the role's.
        static int RoleMaskOf(Filters f)
        {
            int all = RoleModel.PositionsOf(f.RolePhase == 0, f.RoleBit), picked = 0;
            for (int i = 0; i < 15; i++) if (f.Pos[i]) picked |= 1 << i;
            return (all & picked) != 0 ? all & picked : all;
        }

        /// The role and positions a score was worked out for (never 0, so a fresh PlayerInfo never matches).
        static int RoleKeyOf(Filters f, int mask) => ((f.RolePhase + 1) << 24) | ((f.RoleBit & 63) << 16) | mask;

        static string RoleNameOf(bool ip, int bit) => (ip ? RoleData.Ip : RoleData.Oop).FirstOrDefault(r => r.Bit == bit)?.Name ?? "";

        /// FM's own name for the role once FM has shown it on a player page, else RoleData's.
        static string RoleLabel(bool ip, int bit)
        {
            if (_fmRoleNames.TryGetValue((ip, bit), out var n) && !string.IsNullOrEmpty(n)) return n;
            var d = RoleNameOf(ip, bit);
            return d.Length > 0 ? d : $"role {bit}";
        }

        static string PosList(int mask) => string.Join(" ", Enumerable.Range(0, 15).Where(i => (mask >> i & 1) != 0).Select(i => MemReader.PosNames[i]));

        /// The sort a list goes back to when its role goes: CHANGE while FILTERS' CA change keeps Risers or Fallers (0.10.28;
        /// SortBack sorts Fallers low-first), else CLUB lists sort by CA, the others by PA (the modes' own defaults).
        static SortKey RoleOffSort => !_staffMode && F.ChangeDir >= 2 ? SortKey.CaChange : _clubMode ? SortKey.CA : SortKey.PA;

        /// A role chip in FILTERS (a UI event): on, or off when it is the picked one.
        static void PickPlayerRole(bool ip, int bit)
        {
            try
            {
                int ph = ip ? 0 : 1;
                if (F.RolePhase == ph && F.RoleBit == bit) ClearPlayerRole();
                else
                {
                    F.RolePhase = ph;
                    F.RoleBit = bit;
                    _rolePhaseShown = ph;   // picked from a FIND result: its phase stays shown when FIND is cleared
                    SetSort(SortKey.PlayerRole, true);
                }
                _logQuery = "player role";
                FiltersChanged("player role");
            }
            catch (Exception e) { Log.Err("NFHub player role", e); }
        }

        /// The role off: no minimum, the mode's own sort again.
        static void ClearPlayerRole()
        {
            F.RolePhase = -1;
            F.RoleBit = F.RoleMin = 0;   // as NewFilters: pick + unpick leaves the filters as they were (FilterSig)
            if (_sort == SortKey.PlayerRole) SortBack(RoleOffSort);
        }

        /// Where the player page opens: at the position the list rated him at in the picked role (the ring and ROLES then
        /// match the list), else his best position. 0.10.28: that one, and the Similar list's "plays there", go by the
        /// numbers the page shows (Shown: read live in ShowDetail before this), as its pitch dots and "Best:" line do.
        static int RoleStartPos(PlayerInfo p)
        {
            if (p == null) return -1;
            if (!_staffMode && F.RolePhase >= 0 && p.RolePos >= 0 && p.RolePos < 15 && PosMask[p.RolePos] != 0
                && p.RoleKey == RoleKeyOf(F, RoleMaskOf(F)) && RoleModelOk())
                return p.RolePos;
            var r = Shown(p);
            // 0.10.28, a Similar players list: at the position the list compares at, when he plays there (10+)
            int sp = F.SimPos;
            if (!_staffMode && F.SimIdx >= 0 && sp >= 0 && sp < 15 && PosMask[sp] != 0 && r != null && r.Positions[sp] >= 10)
                return sp;
            return r == null ? -1 : BestPosition(r);
        }

        static void LogRoleQuery(int key, int mask, int count, int all, int scored, double ms)
        {
            if (_roleQueryLogs >= 30 && key == _lastLoggedRoleKey) return;
            _roleQueryLogs++;
            _lastLoggedRoleKey = key;
            bool ip = F.RolePhase == 0;
            Log.W($"NFHub role search: {RoleLabel(ip, F.RoleBit)} ({(ip ? "in" : "out of")} possession, bit {F.RoleBit}) at {PosList(mask)}: " +
                  $"{count:N0} of {all:N0} players, {scored:N0} scored now, query {ms:0.0} ms{(F.RoleMin > 0 ? $", ability {F.RoleMin}+" : "")}");
        }

        // ------------------------------------------------------------ the list: ROLE column + note

        /// The ROLE header, cells and the note line follow the role (players; hidden for staff). True while shown.
        static bool SyncRoleColumn()
        {
            bool on = RoleSearchOn(F);
            var d = new StyleEnum<DisplayStyle>(on ? DisplayStyle.Flex : DisplayStyle.None);
            var h = HdrCell("ROLE");
            if (!(h is null)) h.style.display = d;
            foreach (var r in _rows) if (!(r.RoleBox is null)) r.RoleBox.style.display = d;
            if (on) PrepareListNumbers();
            if (!(_roleNote is null))
            {
                bool note = !_staffMode && F.RolePhase >= 0;
                _roleNote.style.display = new StyleEnum<DisplayStyle>(note ? DisplayStyle.Flex : DisplayStyle.None);
                if (note) { _roleNote.text = Th.G(RoleNoteText()); _roleNoteWhy = _ltWhy; }
            }
            return on;
        }

        static string RoleNoteText()
        {
            if (RoleTablesOff) return "Role search is off on this FM version: NFHub's role tables don't match it";
            bool ip = F.RolePhase == 0;
            string head = $"{RoleLabel(ip, F.RoleBit)} ({(ip ? "in" : "out of")} possession): his ability in the role on the CA scale, at the position he is best at in it";
            if (!RoleSearchOn(F)) return head;   // the list isn't read yet
            if (_ltWhy == "") return head;   // 1.0.1 (S5): the team is being asked on this open (a few frames)
            if (_ltWhy != null) return head + "  ·  " + _ltWhy;
            return head + $"  ·  ≈ = NFHub's estimate of FM's 1-20 role number against your {(_lt != null && _lt.Save.NoClub ? "national team" : "club")} (FM's can be 1 off)"
                   + (_lt != null && _lt.ClubId >= 0 ? "  ·  none for your own players: FM rates them itself" : "");
        }

        static VisualElement BuildRoleNote()
        {
            _roleNote = Th.Text("", 11f, Dim);
            Ui.Margin(_roleNote, 10f, 3f, 0f, 3f);
            _roleNote.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.NoWrap);
            _roleNote.style.overflow = new StyleEnum<Overflow>(Overflow.Hidden);
            _roleNote.style.textOverflow = new StyleEnum<TextOverflow>(TextOverflow.Ellipsis);
            _roleNote.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
            return _roleNote;
        }

        /// MakeRow: the ROLE cell - role ability (tier colour; Skin: number font + value bar), where, NFHub's 1-20 number.
        static void MakeRoleCell(RowUi row)
        {
            var box = new VisualElement { pickingMode = PickingMode.Ignore };
            Ui.Row(box);
            box.style.width = new StyleLength(ColWidth("ROLE"));   // shrinks like its header (Unity's default) on narrow screens
            box.style.overflow = new StyleEnum<Overflow>(Overflow.Hidden);
            box.style.alignSelf = new StyleEnum<Align>(Align.Stretch);
            box.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
            row.RoleAb = Th.Text("", 14f, Txt, true);
            row.RoleAb.style.width = new StyleLength(44f);
            row.RoleAb.style.flexShrink = new StyleFloat(0f);
            box.Add(row.RoleAb);
            if (Th.Skin) row.RoleBar = SkinNumber(row.RoleAb);
            row.RolePos = Th.Text("", 11f, Dim);
            row.RolePos.style.width = new StyleLength(40f);
            row.RolePos.style.flexShrink = new StyleFloat(0f);
            box.Add(row.RolePos);
            row.RoleNum = Th.Text("", 13f, ComputedHub, true);
            row.RoleNum.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.NoWrap);
            box.Add(row.RoleNum);
            row.RoleBox = box;
            row.Box.Add(box);
        }

        /// RenderPage, a shown row while the ROLE column is on.
        static void PaintRoleCell(RowUi row, PlayerInfo p)
        {
            if (row.RoleAb is null) return;
            bool cur = p.RoleKey == RoleKeyOf(F, RoleMaskOf(F));   // a render between a role change and its query shows nothing old
            int ab = cur ? RoleModel.Ability(p.RoleScore) : -1;
            row.RoleAb.text = ab > 0 ? ab.ToString() : "–";
            row.RoleAb.style.color = new StyleColor(ab > 0 ? Th.Tier(ab) : Dim);
            Th.ValueBar(row.RoleBar, ab);
            row.RolePos.text = cur && p.RolePos >= 0 && p.RolePos < 15 ? MemReader.PosNames[p.RolePos] : "";
            row.RolePos.style.color = new StyleColor(Dim);
            int n = cur ? ListNumber(p) : 0;
            row.RoleNum.text = n > 0 ? Th.G("≈" + n) : "";
            row.RoleNum.style.color = new StyleColor(ComputedHub);
        }

        // ------------------------------------------------------------ the list's ≈ numbers

        static MemReader.RoleTeam _lt;                // the manager's team while numbers can show (null: none, _ltWhy says why)
        static MemReader.RoleTeam _ltTeam;            // the team as last read (null: not readable, _ltTeamWhy says why)
        static string _ltTeamWhy, _ltWhy = "", _ltWhyLogged, _roleNoteWhy;
        static bool _ltReady;
        static int _ltRef;                            // a national team: the reference its numbers are worked out at
        static (int team, DateTime? day, bool fromFm, int key, PlayerInfo[] all) _ltStamp;   // what the team's read depends on
        static (bool shown, int reference) _ltShown;  // what the numbers depend on besides it
        static int _ltGen, _ltPaintedGen = -1, _ltLogs, _ltPaintLogs, _ltCheckOk, _ltCheckBad;
        static readonly Dictionary<int, int> _ltNums = new();   // PlayerInfo.Index -> number (0: none), for this stamp
        static int _pgNums, _pgHome, _pgForms, _pgNoForm;
        static long _pgTicks;
        static float _nextRoleCheck;

        /// The manager's team as FM answered it in this open, -1 until then. The list asks FM nothing of its own: ClubTick
        /// asks once per open while a role is picked (a player page asks too). 1.0.1 (S5): no longer the team the CLUB
        /// lookup remembers (_myTeamId, looked up once per save): after a job change that is still the old club, or the
        /// other job's team. FM answers a few frames after the open; no answer in time (_teamStep 9): the note says they wait.
        static int ListTeamId() => _teamStep == 3 ? Game.TeamIdOf(_teamTv) : -1;

        /// The page's check for the list's team: the running one, or a kept one (0.10.23) only once FM confirmed the team
        /// in this open (reopened from Chelsea onto a players tab after Norway's NATION tab: 660 while FM rates against
        /// 510, whose kept check must not show). 1.0.1 (S5): ListTeamId itself waits for that now.
        static OwnInfo ListOwnInfo(int team) => team == _ownTeam || _teamStep == 3 ? OwnInfoOf(team) : default;

        /// The team is read again when what its Save depends on changes; whether numbers show, and the note's reason,
        /// are worked out on every call (cheap): the page's check moves with every player opened. The numbers are worked
        /// out again when the team was read again or what they show changed.
        static void PrepareListNumbers()
        {
            int team = ListTeamId();
            // _queriedAll, not MemReader.All: the rows shown are that list's (a new one may be in before its query ran)
            var stamp = (team, GameDate.Today, GameDate.FromFm, RoleKeyOf(F, RoleMaskOf(F)), _queriedAll);
            bool reread = !_ltReady || !stamp.Equals(_ltStamp);
            if (reread)
            {
                _ltReady = true;
                _ltStamp = stamp;
                _ltTeamWhy = null;
                _ltTeam = team >= 0 ? MemReader.ReadRoleTeam(team, out _ltTeamWhy) : null;
            }
            var t = _ltTeam;
            string why = ListNumbersWhy(team, t, out int reference);
            var shown = (why == null, reference);
            if (reread || !shown.Equals(_ltShown))
            {
                _ltShown = shown;
                _ltGen++;
                _ltNums.Clear();
                _lt = why == null ? t : null;
                _ltRef = reference;
                // keyed without a national team's reference: it moves with every player opened (and is logged by the page)
                string key = _lt == null ? null : "on " + t.Save.Text;
                if (key != null && _ltLogs < 20 && _ltWhyLogged != key)
                {
                    _ltLogs++;
                    _ltWhyLogged = key;
                    var o = ListOwnInfo(team);
                    Log.W($"NFHub role list numbers: shown (≈) - team {team}, {t.Save.Text}{(t.Save.NoClub ? $", reference {reference} as FM's numbers fit it ({o.Lo}-{o.Hi})" : $", reference {(t.Save.Reference > 0 ? t.Save.Reference.ToString() : "out of range")}")}; " +
                          $"the page's check: {(o.Has ? $"{o.Exact} of {o.Count} exact, {o.Near} within 1, {(o.Ok ? "accepted" : o.Failed ? "not accepted" : "checking")}{(team == _ownTeam ? "" : " (kept while another team was checked)")}" : "not started for this team")}");
                }
            }
            _ltWhy = why;
            // logged once per reason (the counts in it left out: they move with every player opened)
            string whyKey = why == null ? null : new string(why.Where(c => !char.IsDigit(c)).ToArray());
            if (!string.IsNullOrEmpty(whyKey) && _ltWhyLogged != whyKey && _ltLogs < 20)
            {
                _ltLogs++;
                _ltWhyLogged = whyKey;
                Log.W($"NFHub role list numbers: hidden - {why} (team {team})");
            }
        }

        /// Why the list shows no ≈ numbers now (null: they show; 1.0.1, S5: "" = none yet, FM is asked for the team on every
        /// open and answers in a few frames: no note and no log line for that). reference: a national team's, to work them out at.
        static string ListNumbersWhy(int team, MemReader.RoleTeam t, out int reference)
        {
            reference = 0;
            if (team < 0) return _noJob ? "no ≈ numbers: you don't manage a team"
                : _myTeamId >= 0 && _teamStep < 3 && Game.CanMakeReferences ? "" : "≈ numbers wait until NFHub knows your team";
            if (t == null)
                return _ltTeamWhy != null && _ltTeamWhy.StartsWith("waiting for FM's top-bar date", StringComparison.Ordinal)
                    ? "≈ numbers wait for FM's in-game date" : "no ≈ numbers: " + _ltTeamWhy;
            // the page's check of this team: the one running now, or the one kept while another team was checked (0.10.23)
            var o = ListOwnInfo(team);
            int n = o.Count;
            if (t.Save.NoClub)
            {
                // no club value to measure against: only FM's own numbers tell what FM measures the team against. Shown as
                // soon as they pin it down (the page's best fit, a run at most 5% wide), not only once the page's check
                // accepted it (95% exact: Norway stays near 80% exact with every number within 1 on FM's 9 Dec build)
                if (!o.Has || !o.NoClub || n == 0 || o.FitRef <= 0)
                    return "≈ numbers show once NFHub has learned what FM measures your national team against: open a few players FM rates";
                if (!o.Pinned)
                    return n >= OwnRows && o.Players >= OwnPlayers
                        ? $"≈ numbers show once FM's numbers pin down what it measures your national team against (so far anything from {o.Lo:N0} to {o.Hi:N0} fits): open players of different strength FM rates"
                        : $"≈ numbers show once NFHub has learned what FM measures your national team against: open a few more players FM rates ({n} of FM's numbers so far)";
                if (n >= OwnRows && o.Near < 0.9 * n)
                    return $"≈ numbers hidden: NFHub's were more than 1 off FM's too often for your national team ({o.Near} of {n} within 1)";
                reference = o.FitRef;
                return null;
            }
            if (o.Has && !o.NoClub && o.Failed && n >= OwnRows && o.Near < 0.9 * n)
                return $"≈ numbers hidden: NFHub's were more than 1 off FM's too often on this FM version ({o.Near} of {n} within 1)";
            return null;
        }

        /// NFHub opens (a match may have been played since: form) or another save: everything worked out again.
        static void ForgetListNumbers()
        {
            _ltReady = false;
            _ltNums.Clear();
            _lt = null;
        }

        /// NFHub's number for a shown row: 0 for none (no numbers now, his own club's player, no score).
        static int ListNumber(PlayerInfo p)
        {
            if (_lt == null || p.RolePos < 0) return 0;
            int own = _lt.ClubId;   // the club the numbers are measured against (this open's answer from FM: ListTeamId)
            if (own >= 0 && (p.Club == own || p.ContractClub == own)) return 0;
            if (_ltNums.TryGetValue(p.Index, out int n)) return n;
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            n = ListNumberRaw(p, out bool home, out bool form, out _);
            _pgTicks += System.Diagnostics.Stopwatch.GetTimestamp() - t0;
            _pgNums += n > 0 ? 1 : 0;
            if (home) _pgHome++;
            if (form) _pgForms++; else _pgNoForm++;
            _ltNums[p.Index] = n;
            return n;
        }

        /// The number as the player page works it out (RateBoth + Rate): his form, his age on FM's date, the club's
        /// reference for him (home nation or not; a national team: the page's learned one), at the list's position.
        static int ListNumberRaw(PlayerInfo p, out bool home, out bool formRead, out int score)
        {
            home = formRead = false;
            score = -1;
            var t = _lt;
            if (t == null || p.RolePos < 0 || p.RolePos >= 15) return 0;
            var s = t.Save;
            int reference = s.NoClub ? _ltRef : MemReader.ReferenceFor(t, p.Ptr, out home);   // a national team: the fit (PrepareListNumbers)
            if (reference <= 0) return 0;
            _rp.Set(p.Rec);
            _rp.Form = MemReader.ReadForm(p.Ptr, p.Uid);
            formRead = _rp.Form != null;
            _rp.Age = s.AgeOf(p.Rec.DobDay, p.Rec.DobYear);
            MemReader.FillRolePlayer(_rp, p, s);   // 0.10.26: as the player page (RateBoth)
            score = RoleModel.ScoreBest(_rp, s, F.RolePhase == 0, F.RoleBit, 1 << p.RolePos, out _);
            return score < 0 ? 0 : RoleModel.Number(score, reference);
        }

        /// RenderPage (and RoleCellsTick), after the rows of a page with the ROLE column were painted.
        static void RolePagePainted()
        {
            _ltPaintedGen = _ltGen;
            if (_pgNums + _pgNoForm + _pgForms > 0 && _ltPaintLogs < 10)
            {
                _ltPaintLogs++;
                Log.W($"NFHub role list: {_pgNums} ≈ numbers worked out for this page, {_pgHome} home-nation players, form read for {_pgForms} ({_pgNoForm} not readable), " +
                      $"{_pgTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency:0.0} ms");
            }
            _pgNums = _pgHome = _pgForms = _pgNoForm = 0;
            _pgTicks = 0;
        }

        /// From Hub.Tick: the numbers follow the team, FM's date and the page's check without a new query (the order
        /// doesn't use them). Repaints only the ROLE cells: RenderPage would ask FM for every row again.
        static void RoleCellsTick(float now)
        {
            if (now < _nextRoleCheck) return;
            _nextRoleCheck = now + 0.5f;
            if (_staffMode || F.RolePhase < 0 || _dirty || _autoDirty || DetailOpen || CompareOpen || NoteOpen || _rows.Count == 0) return;   // 0.10.28: nor under Compare
            if (!ReferenceEquals(MemReader.All, _queriedAll)) return;   // a new list is in: its query repaints
            try
            {
                if (!RoleSearchOn(F)) return;
                PrepareListNumbers();
                if (_ltPaintedGen == _ltGen)
                {
                    if (_roleNoteWhy != _ltWhy) SyncRoleColumn();   // only the note's reason moved (counts while hidden)
                    return;
                }
                SyncRoleColumn();   // the note line
                int start = _page * PageSize;
                for (int i = 0; i < _rows.Count && i < PageSize; i++)
                {
                    int k = start + i;
                    if (k >= _results.Count) break;
                    PaintRoleCell(_rows[i], _results[k]);
                }
                RolePagePainted();
            }
            catch (Exception e) { Log.ErrOnce("NFHub role list numbers", e); }
        }

        /// ComputeRoles (the player page worked out his roles at _rolePos): the list's number for him the list's way
        /// against the page's - the in-game proof that both paths agree. Log only.
        static void CheckListAgainstPage(List<RoleModel.Rating>[] rates)
        {
            try
            {
                var p = _detail;
                if (p == null || rates == null || !RoleSearchOn(F) || p.RolePos != _rolePos || p.RoleKey != RoleKeyOf(F, RoleMaskOf(F))) return;
                if (_ltCheckOk >= 10 && _ltCheckBad >= 20) return;
                PrepareListNumbers();
                if (_lt == null) return;   // the list shows no numbers now
                int page = 0, pageScore = -1;
                foreach (var r in rates[F.RolePhase == 0 ? 0 : 1]) if (r.Bit == F.RoleBit) { page = r.Number; pageScore = r.Score; }
                // a national team: the page works its numbers out at the accepted reference (a stand-in before that), the
                // list at the best fit - the scores must agree, the page's number is taken at the list's reference
                if (_lt.Save.NoClub && pageScore >= 0) page = RoleModel.Number(pageScore, _ltRef);
                int list = ListNumberRaw(p, out _, out _, out int listScore);
                bool same = page == list && pageScore == listScore;
                if (same ? _ltCheckOk++ >= 10 : _ltCheckBad++ >= 20) return;
                Log.W($"NFHub role list check: {p.Name} {MemReader.PosNames[_rolePos]} {RoleLabel(F.RolePhase == 0, F.RoleBit)}: page {page} (score {pageScore}) / list {list} (score {listScore}){(same ? "" : " - MISMATCH")}");
            }
            catch (Exception e) { Log.ErrOnce("NFHub role list check", e); }
        }

        // ------------------------------------------------------------ FILTERS: the picker (under POSITIONS)

        static void BuildRoleSearch(VisualElement c)
        {
            _roleLineBoxes.Clear();
            var head = Th.Text("ROLE", 14f, Gold, true);
            Ui.Margin(head, 0f, 14f, 0f, 2f);
            c.Add(Searchable(head, "role tactic"));
            var note = Th.Text("pick positions above, then a role: the list keeps the players FM rates in it, best first. ROLE in the list = how good he is in it, on the CA scale", 11f, Dim);
            note.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.Normal);
            c.Add(Searchable(note, "role tactic"));
            _roleOffNote = Th.Text("Role search is off on this FM version: NFHub's role tables don't match it", 11f, Th.Hex("#F0A04B"));
            _roleOffNote.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.Normal);
            _roleOffNote.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
            c.Add(_roleOffNote);
            _refreshers.Add(() => { if (!(_roleOffNote is null)) _roleOffNote.style.display = new StyleEnum<DisplayStyle>(RoleTablesOff ? DisplayStyle.Flex : DisplayStyle.None); });

            // in / out of possession: which roles the picker shows (no filter change)
            var phases = new VisualElement();
            Ui.Row(phases);
            Ui.Margin(phases, 0f, 6f, 0f, 2f);
            for (int ph = 0; ph < 2; ph++)
            {
                int p = ph;
                Button b = null;
                b = Btn(ph == 0 ? "In possession" : "Out of possession", () =>
                {
                    _rolePhaseShown = p;
                    ShowRolePhases();
                    RefreshAll();
                }, -1f, 12f);
                Ui.Margin(b, 0f, 0f, 6f, 0f);
                _refreshers.Add(() => PaintChip(b, _rolePhaseShown == p));
                phases.Add(b);
            }
            c.Add(Searchable(phases, "role tactic in possession out of possession attacking defending phase"));

            // role ability at least: only while a role is picked (else it would filter nothing, unseen)
            _roleMinBox = LabeledChoices("Role ability at least", new[] { "Any", "100+", "120+", "140+", "160+" },
                () => Math.Max(0, Array.IndexOf(RoleMins, F.RoleMin)), v => F.RoleMin = RoleMins[v]);
            c.Add(_roleMinBox);
            _refreshers.Add(() => { if (!(_roleMinBox is null)) _roleMinBox.style.display = new StyleEnum<DisplayStyle>(F.RolePhase >= 0 ? DisplayStyle.Flex : DisplayStyle.None); });

            // the roles go straight into the column: the POSITIONS column scrolls as a whole (no scroll in a scroll)
            var roleList = new VisualElement();
            Ui.Column(roleList);
            Ui.Margin(roleList, 0f, 4f, 0f, 0f);
            c.Add(roleList);
            int chips = 0;
            for (int ph = 0; ph < 2; ph++)
            {
                bool ip = ph == 0;
                var block = new VisualElement();
                Ui.Column(block);
                _rolePhaseBlocks[ph] = block;
                var cap = Th.Text(ip ? "IN POSSESSION" : "OUT OF POSSESSION", 11f, Gold, true);
                Ui.Margin(cap, 0f, 4f, 0f, 0f);
                block.Add(cap);
                foreach (var (title, pos) in RoleLines)
                {
                    int lineMask = 0;
                    foreach (var n in pos) { int i = Array.IndexOf(MemReader.PosNames, n); if (i >= 0) lineMask |= 1 << i; }
                    var roles = (ip ? RoleData.Ip : RoleData.Oop).Where(r => r.Name.Length > 0 && (RoleModel.PositionsOf(ip, r.Bit) & lineMask) != 0).ToList();
                    if (roles.Count == 0) continue;
                    string posText = string.Join(" ", pos);
                    var gh = Th.Text($"{title}  ·  {posText}", 11f, Dim, true);
                    Ui.Margin(gh, 0f, 8f, 0f, 4f);
                    var wrap = new VisualElement();
                    wrap.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
                    wrap.style.flexWrap = new StyleEnum<Wrap>(Wrap.Wrap);
                    var groupKeys = new List<string>();
                    foreach (var def in roles)
                    {
                        int bit = def.Bit;
                        Button chip = null;
                        chip = Btn(RoleLabel(ip, bit), () => PickPlayerRole(ip, bit), -1f, 12f);
                        Ui.Margin(chip, 0f, 0f, 5f, 5f);
                        string keys = Fold($"role {def.Name} {RoleLabel(ip, bit)} {(ip ? "in possession attacking" : "out of possession defending")} {title} {posText} " +
                                           (RoleAliases.TryGetValue((ip, bit), out var al) ? al : ""));
                        int si = _searchRows.Count, gi = groupKeys.Count, pi = _rolePhaseKeys[ph].Count;
                        _searchRows.Add((chip, keys));
                        groupKeys.Add(keys);
                        _rolePhaseKeys[ph].Add(keys);
                        var gk = groupKeys;
                        var pk = _rolePhaseKeys[ph];
                        _refreshers.Add(() =>
                        {
                            PaintChip(chip, F.RolePhase == (ip ? 0 : 1) && F.RoleBit == bit);
                            var t = RoleLabel(ip, bit);   // FM's own name (its language too) once a player page showed it
                            if (chip.text == t) return;
                            chip.text = t;
                            string nk = keys + " " + Fold(t);   // FIND knows the role by that name as well
                            _searchRows[si] = (chip, nk);
                            gk[gi] = nk;
                            pk[pi] = nk;
                        });
                        wrap.Add(chip);
                        chips++;
                    }
                    _roleHeads.Add((gh, groupKeys));   // the line's title follows its roles: shown while any matches FIND
                    var line = new VisualElement();   // title + roles: shown while one of its positions is picked
                    Ui.Column(line);
                    line.Add(gh);
                    line.Add(wrap);
                    block.Add(line);
                    _roleLineBoxes.Add((line, ph, lineMask, roles.Select(r => r.Bit).ToArray()));
                }
                roleList.Add(block);
            }
            _roleLinesHint = Th.Text("pick one or more positions above: their roles show here", 11f, Dim);
            _roleLinesHint.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.Normal);
            Ui.Margin(_roleLinesHint, 0f, 6f, 0f, 0f);
            roleList.Add(_roleLinesHint);
            _refreshers.Add(ShowRolePhases);   // a position picked or unpicked: its roles come and go
            Log.W($"NFHub role search: picker built, {_rolePhaseKeys[0].Count} in possession + {_rolePhaseKeys[1].Count} out of possession role buttons ({chips})");
            ShowRolePhases();
        }

        /// FIND empty: the phase picked in the picker, with the roles of the picked positions only (and the line of the
        /// picked role, so it can be unpicked); FIND typed: each phase with a matching role, every line (FIND narrows them).
        static void ShowRolePhases()
        {
            if (_rolePhaseBlocks[0] is null) return;
            string q = Fold((_filterSearch?.value ?? "").Trim());
            int picked = 0;
            for (int i = 0; i < 15; i++) if (F.Pos[i]) picked |= 1 << i;
            bool any = false;
            // the picked role's own line(s) only when no picked position's line shows it already: 9 in-possession roles
            // are on two lines (Wing-Back: WING-BACK and FULL-BACK), and the other line popping in above would move the chip
            bool roleSeen = F.RolePhase >= 0 && _roleLineBoxes.Any(l => l.phase == F.RolePhase && (l.mask & picked) != 0 && Array.IndexOf(l.bits, F.RoleBit) >= 0);
            foreach (var (box, ph, mask, bits) in _roleLineBoxes)
            {
                bool on = q.Length > 0 || (mask & picked) != 0 || (!roleSeen && F.RolePhase == ph && Array.IndexOf(bits, F.RoleBit) >= 0);
                box.style.display = new StyleEnum<DisplayStyle>(on ? DisplayStyle.Flex : DisplayStyle.None);
                if (on && ph == _rolePhaseShown) any = true;
            }
            for (int ph = 0; ph < 2; ph++)
            {
                bool on = q.Length == 0 ? ph == _rolePhaseShown : _rolePhaseKeys[ph].Any(k => k.Contains(q));
                _rolePhaseBlocks[ph].style.display = new StyleEnum<DisplayStyle>(on ? DisplayStyle.Flex : DisplayStyle.None);
            }
            if (_roleLinesHint is null) return;
            bool hint = q.Length == 0 && !any;
            if (hint)
            {
                var names = Enumerable.Range(0, 15).Where(i => F.Pos[i]).Select(i => MemReader.PosNames[i]);
                _roleLinesHint.text = picked == 0 ? "pick one or more positions above: their roles show here"
                    : $"no {(_rolePhaseShown == 0 ? "in" : "out of")} possession roles for {string.Join(" ", names)}";
            }
            _roleLinesHint.style.display = new StyleEnum<DisplayStyle>(hint ? DisplayStyle.Flex : DisplayStyle.None);
        }
    }
}
