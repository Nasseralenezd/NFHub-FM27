using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using SI.Bindable;
using SI.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace FM27CAPA
{
    /// Role ratings in the player detail (0.9.7): FM's own table of the roles of a position, in and out of
    /// possession, best first - the panel under the pitch on FM's profile.
    ///
    /// FM doesn't keep role ratings with the player (three memory scans found no such table): its native code works
    /// them out on request. The person property PositionalAbilitiesRoleTable answers a list of roleabilityrow
    /// (TacticsRoleName, CurrentAbilityStars, StarRatingString, IsInPossession...) for the context values
    /// PositionMask, InPossession, team and human (see Game.RequestWithContext). CurrentAbilityStars is a star range
    /// (MinValue, MaxValue). FM draws it like this (FMStarRatingTemp.TryDisplayWidget, disassembled): below 0 =
    /// unknown; above 10 = normal stars, minus 10; otherwise youth stars; what is left counts half stars. The stars
    /// are FM's: relative to the manager's team, and as far as the scouts know the player.
    ///
    /// FM's callbacks only fill plain fields; everything else happens in RolesTick (main thread, outside callbacks).
    static partial class Hub
    {
        /// FM's PositionMask for each MemReader.PosNames entry (0 = not a position FM rates: sweeper).
        static readonly int[] PosMask = { 1, 0, 8, 16, 4, 128, 512, 1024, 256, 4096, 8192, 2048, 16384, 64, 32 };
        static readonly string[] PosLong =
        {
            "Goalkeeper", "Sweeper", "Defender (left)", "Defender (centre)", "Defender (right)", "Defensive midfielder",
            "Midfielder (left)", "Midfielder (centre)", "Midfielder (right)", "Attacking midfielder (left)",
            "Attacking midfielder (centre)", "Attacking midfielder (right)", "Striker", "Wing-back (left)", "Wing-back (right)",
        };

        sealed class RoleRow
        {
            public TypedValue Src;
            public int Order, Bit = -1, Half = -1, HalfMax = -1;   // half stars 0-10 (-1: FM hasn't said); HalfMax > Half = a range
            public double Min = double.NaN, Max = double.NaN;   // CurrentAbilityStars as FM sent it
            public bool Youth;                           // stars on FM's youth scale
            public string Name = "", StarText = "", Note = "";   // Note: what FM sent, for capa.log
            public bool IsRecord;                        // the fields came with the row (else they are asked from it)
            public bool HasStars => !double.IsNaN(Min) && !double.IsNaN(Max);

            /// FM's raw numbers are one scale (youth 1-10 below gold 11-20); unknown last.
            public double SortKey => HasStars && Half >= 0 ? Min + Max : -1;

            /// FM's own rule for a star range (see above).
            public void SetStars()
            {
                if (!HasStars) return;
                Half = HalfMax = -1;
                if (Min < 0 || Max < 0) return;
                Youth = Min <= 10 && Max <= 10;
                double off = Youth ? 0 : 10;
                int H(double n) => Math.Max(0, Math.Min(10, (int)Math.Round(n - off)));
                Half = H(Math.Min(Min, Max));
                HalfMax = H(Math.Max(Min, Max));
            }
        }

        sealed class RoleSide
        {
            public bool Ip;
            public List<RoleRow> NewRows;                // set inside FM's callback, taken by RolesTick
            public readonly List<RoleRow> Rows = new();
            public readonly List<Bindings.Key> RowKeys = new();
            public List<RoleModel.Rating> Calc = new();  // NFHub's own numbers, for when FM gives none
            public List<RoleModel.Rating> CalcWithForm;  // 0.10.19, no club: the same with form on the team's side (checked only)
            public bool Asked, Arrived, Dirty;
            public int Deliveries;                       // how often FM has sent this request's table
            public string Note = "";                     // what the list says while it has no rows
            public VisualElement List;
        }

        static readonly RoleSide[] _roleSides = { new RoleSide { Ip = true }, new RoleSide { Ip = false } };
        static readonly List<Bindings.Key> _roleKeys = new(), _teamKeys = new();
        static VisualElement _dRoles;
        static Label _dRolesHead, _dRolesNote, _dCalcNote;
        static readonly Button[] _dDotHits = new Button[15];   // clickable overlays of the pitch dots
        static int _rolePos = -1, _roleGen, _roleLogs, _roleRowLogs;
        static float _rolesAt = -1f;                           // when the table was asked for (-1: not waiting)
        static bool _rolesTimedOut;

        // the manager's team (FM's "team" context)
        static TypedValue _teamTv, _teamAlt;                   // his Team (what FM's role panel uses); ManagedClubTeam if that stays silent
        static int _humanIndex = -1, _teamStep;                // 0 not asked, 1 asking for the manager, 2 asking for his team, 3 known, 9 none
        static float _teamAt;
        static int _teamNull;                                  // 1.0.1 (S12): FM answered "no value" for his Team (1), ManagedClubTeam (2)

        static int BestPosition(PlayerRecord r)
        {
            int best = 0;
            for (int i = 1; i < 15; i++) if (PosMask[i] != 0 && r.Positions[i] > r.Positions[best]) best = i;
            return best;
        }

        static void ReleaseRoleKeys()
        {
            foreach (var k in _roleKeys) Game.Release(k);
            _roleKeys.Clear();
            foreach (var s in _roleSides) ReleaseRowKeys(s);
        }

        static void ReleaseRowKeys(RoleSide s)
        {
            foreach (var k in s.RowKeys) Game.Release(k);
            s.RowKeys.Clear();
        }

        static void ReleaseTeamKeys()
        {
            foreach (var k in _teamKeys) Game.Release(k);
            _teamKeys.Clear();
        }

        /// Another save, or NFHub closed: the manager may have another team next time.
        static void ForgetTeam()
        {
            ReleaseTeamKeys();
            _teamTv = _teamAlt = null;
            _humanIndex = -1;
            _teamStep = 0;
            _teamNull = 0;
        }

        /// A new player detail: the roles of his best position.
        static void StartRoles(PlayerInfo p)
        {
            _rolePos = RoleStartPos(p);   // 0.10.23: the role search's position when he was opened from a role list
            if (_teamStep != 3) ForgetTeam();   // no answer (yet): ask again, with a fresh time limit
            RestartRoles();
        }

        /// A click on a pitch dot (a UI event: outside FM's callbacks).
        static void SelectRolePosition(int i)
        {
            try
            {
                if (_detail == null || i < 0 || i >= 15 || PosMask[i] == 0 || i == _rolePos) return;
                _rolePos = i;
                RenderDetailBody();   // the ring moves
                RestartRoles();
            }
            catch (Exception e) { Log.Err("NFHub role position", e); }
        }

        static void RestartRoles()
        {
            ReleaseRoleKeys();
            _roleGen++;
            _rolesAt = -1f;
            _rolesTimedOut = false;
            foreach (var s in _roleSides)
            {
                s.NewRows = null;
                s.Rows.Clear();
                s.Asked = s.Arrived = false;
                s.Deliveries = 0;
                s.Calc.Clear();
                s.CalcWithForm = null;
                s.Dirty = true;
            }
            _calcDone = false;
            if (_dRoles is null) return;
            bool on = Plugin.HubRoleRatings.Value;
            _dRoles.style.display = new StyleEnum<DisplayStyle>(on ? DisplayStyle.Flex : DisplayStyle.None);
            if (on && _rolePos >= 0) _dRolesHead.text = "ROLES  ·  " + PosLong[_rolePos].ToUpperInvariant();
        }

        /// From DetailTick, every frame while a player detail is open.
        static void RolesTick(float now)
        {
            if (_detail == null || _dRoles is null || !Plugin.HubRoleRatings.Value) return;
            try
            {
                TeamTick(now, _detail);
                if (_teamStep == 3 && (!_calcDone || _calcFromFm != GameDate.FromFm)) { _calcDone = true; _calcFromFm = GameDate.FromFm; ComputeRoles(); }   // FromFm: another build waits for FM's date
                if (_teamStep == 3 && !_roleSides[0].Asked) AskRoles();
                foreach (var s in _roleSides)
                {
                    var rows = s.NewRows;
                    if (rows == null) continue;
                    s.NewRows = null;
                    TakeRows(s, rows);
                }
                // asked and nothing after a while: say so (once per request)
                if (_rolesAt > 0f && now - _rolesAt > 4f)
                {
                    _rolesAt = -1f;
                    _rolesTimedOut = true;
                    if (_roleLogs < 80 && _roleSides.Any(s => !s.Arrived))
                    {
                        _roleLogs++;
                        Log.W($"NFHub roles: {_detail.Name} {MemReader.PosNames[_rolePos]} - no answer (in possession {_roleSides[0].Arrived}, out {_roleSides[1].Arrived})");
                    }
                }
                foreach (var s in _roleSides)
                    if (s.Dirty || (s.Rows.Count == 0 && s.Note != SideNote(s))) { s.Dirty = false; RenderSide(s); }
            }
            catch (Exception e) { Log.ErrOnce("NFHub roles", e); }
        }

        /// The manager's team: any contract FM hands out carries his person index; FM's role panel uses his Team as
        /// "team" (human.Team in its mapping). Asked once per NFHub session.
        /// shown: the player on screen, asked first (NFHub's detail, or FM's profile: HubProfile).
        static void TeamTick(float now, PlayerInfo shown)
        {
            if (_teamStep == 3 || _teamStep == 9) { if (_teamKeys.Count > 0) ReleaseTeamKeys(); return; }
            if (!Game.CanMakeReferences) return;
            if (_teamStep == 0)
            {
                var holder = shown.Club >= 0 && shown.EndYear != 0 && !ReferenceRefused(shown.Index) ? shown : MemReader.All?.FirstOrDefault(x => x.Club >= 0 && x.EndYear != 0 && !ReferenceRefused(x.Index));
                var tv = holder == null ? null : Game.MakePersonValue(holder.Index);
                if (tv is null) return;
                _teamStep = 1;
                _teamAt = now;
                var k = Game.RequestRaw(tv, "FullContract", v => { if (_humanIndex < 0) _humanIndex = Game.HumanIndexOf(v); });
                if (k.m_key != 0) _teamKeys.Add(k);
                return;
            }
            if (_teamStep == 1 && _humanIndex >= 0)
            {
                var tv = Game.MakePersonValue(_humanIndex);
                if (tv is null) return;
                _teamStep = 2;
                _teamAt = now;
                var k1 = Game.RequestRaw(tv, "Team", v => { if (_teamTv is null) _teamTv = TypedValue.CreateCopyFrom(v); }, () => _teamNull |= 1);
                if (k1.m_key != 0) _teamKeys.Add(k1);
                var k2 = Game.RequestRaw(tv, "ManagedClubTeam", v => { if (_teamAlt is null) _teamAlt = TypedValue.CreateCopyFrom(v); }, () => _teamNull |= 2);
                if (k2.m_key != 0) _teamKeys.Add(k2);
                return;
            }
            if (_teamStep == 2)
            {
                string from = "Team";
                if (_teamTv is null && !(_teamAlt is null) && now - _teamAt > 1.5f) { _teamTv = _teamAlt; from = "ManagedClubTeam"; }
                if (!(_teamTv is null))
                {
                    _teamStep = 3;
                    Log.W($"NFHub roles: the manager's team from {from} (person index {_humanIndex})");
                    return;
                }
            }
            if (now - _teamAt > 4f)
            {
                Log.W($"NFHub roles: the manager's team is not known (step {_teamStep}, manager index {_humanIndex}{(_teamNull == 3 ? ", FM answered: no value" : "")}) - no role ratings");
                _teamStep = 9;
            }
        }

        static void AskRoles()
        {
            var p = _detail;
            var tv = Game.MakePersonValue(p.Index);
            if (tv is null || _rolePos < 0) return;
            int gen = _roleGen, mask = PosMask[_rolePos];
            _rolesAt = Time.realtimeSinceStartup;
            _rolesTimedOut = false;
            foreach (var side in _roleSides)
            {
                var s = side;
                s.Asked = true;
                var ctx = new[]
                {
                    ("PositionMask", TypedValue.Create(mask)),
                    ("InPossession", TypedValue.Create(s.Ip)),
                    ("team", TypedValue.CreateCopyFrom(_teamTv)),
                };
                var k = Game.RequestWithContext(tv, "PositionalAbilitiesRoleTable", ctx, v =>
                {
                    // inside FM's callback: reads into plain fields only
                    if (gen != _roleGen || !IsOpen) return;
                    s.Deliveries++;
                    s.NewRows = ReadRows(v);
                });
                if (k.m_key != 0) _roleKeys.Add(k);
            }
        }

        /// Inside FM's callback, while its records are certainly as sent: every row's fields as text and numbers.
        static List<RoleRow> ReadRows(TypedValue v)
        {
            var rows = new List<RoleRow>();
            foreach (var item in Game.ListItems(v))
            {
                var row = new RoleRow { Src = item, Order = rows.Count };
                rows.Add(row);
                var entries = Game.RecordEntries(item);
                row.IsRecord = entries.Count > 0;
                if (!row.IsRecord) continue;
                foreach (var (name, text) in entries) SetRoleField(row, name, text);
                // the stars are a record inside the record
                var stars = Game.RecordValue(item, "CurrentAbilityStars");
                var parts = Game.RecordEntries(stars);
                foreach (var (name, text) in parts) SetRoleField(row, name, text);
                if (_roleRowLogs < 4 || (!row.HasStars && _roleRowLogs < 10))
                {
                    _roleRowLogs++;
                    row.Note = string.Join(" | ", entries.Select(x => x.name + "=" + x.text)) + "  stars: "
                        + (stars is null ? "no value" : parts.Count == 0 ? "not a record" : string.Join(" | ", parts.Select(x => x.name + "=" + x.text)));
                }
            }
            return rows;
        }

        /// The table arrived (or changed): show its rows; what didn't come with a row is asked from it.
        static void TakeRows(RoleSide s, List<RoleRow> rows)
        {
            ReleaseRowKeys(s);
            s.Rows.Clear();
            s.Rows.AddRange(rows);
            s.Arrived = true;
            s.Dirty = true;
            int gen = _roleGen;
            if (_roleLogs < 80)
            {
                _roleLogs++;
                // more than delivery 1, or rows without a rating, is worth a look: FM's own panel gets one, rated
                Log.W($"NFHub roles: {_detail.Name} {MemReader.PosNames[_rolePos]} {(s.Ip ? "in" : "out of")} possession, delivery {s.Deliveries}: {rows.Count} rows, {rows.Count(r => r.Half >= 0)} rated: "
                    + string.Join(" ", rows.Select(r => r.Half >= 0 ? r.Min == r.Max ? Num(r.Max) : $"{Num(r.Min)}-{Num(r.Max)}" : "?")));
            }
            CompareRoles(s);
            foreach (var r in rows)
            {
                var row = r;
                if (row.Note.Length > 0) Log.W("NFHub role row: " + row.Note);
                if (row.IsRecord && row.HasStars) continue;
                foreach (var path in row.IsRecord ? StarPaths : RowPaths)
                {
                    string field = path.Substring(path.LastIndexOf('.') + 1);
                    var k = Game.RequestRaw(row.Src, path, v =>
                    {
                        // inside FM's callback: plain fields only
                        if (gen != _roleGen) return;
                        string text = "";
                        try { text = v.AsString(); } catch { }
                        SetRoleField(row, field, text);
                        s.Dirty = true;
                    });
                    if (k.m_key != 0) s.RowKeys.Add(k);
                }
            }
        }

        static readonly string[] StarPaths = { "CurrentAbilityStars.MinValue", "CurrentAbilityStars.MaxValue" };
        static readonly string[] RowPaths = { "TacticsRoleName", "StarRatingString", "CurrentAbilityStars.MinValue", "CurrentAbilityStars.MaxValue" };

        /// One field of a row. Never throws (runs inside FM's callback for rows that are references).
        static void SetRoleField(RoleRow row, string field, string text)
        {
            try
            {
                text = Clean(text ?? "");
                switch (field)
                {
                    case "TacticsRoleName": row.Name = text; break;
                    case "StarRatingString": row.StarText = text; break;
                    case "TacticsRoleID": if (ulong.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) && id != 0) row.Bit = BitOperations.Log2(id); break;
                    case "MinValue":
                    case "MaxValue":
                        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) break;
                        if (field == "MinValue") row.Min = d; else row.Max = d;
                        row.SetStars();
                        break;
                }
            }
            catch (Exception e) { Log.ErrOnce("NFHub role field", e); }
        }

        // ------------------------------------------------------------ NFHub's own numbers (0.9.9, RoleModel)

        static bool _calcDone, _roleModelOk, _calcFromFm;
        static int _roleModelGen = -1, _calcLogs, _chkLogs;
        static readonly Dictionary<(bool ip, int bit), string> _fmRoleNames = new();   // FM's own names, learned from its rows

        /// The tables match this FM: checked once per memory session against FM's own stored best fits.
        static bool RoleModelOk()
        {
            int gen = MemReader.Generation;
            if (_roleModelGen == gen) return _roleModelOk;
            var all = MemReader.All;
            if (all == null) return false;
            var c = RoleModel.Check(all, 5000);
            _roleModelGen = gen;
            _roleModelOk = c.ip > 0.97 && c.oop > 0.97;
            Log.W($"NFHub role model: {c.ip:P1} in / {c.oop:P1} out of possession agree with FM's stored values ({c.players} players) -> {(_roleModelOk ? "on" : "OFF (another FM build?)")}");
            return _roleModelOk;
        }

        /// The manager's team is known: work out the roles of the chosen position (RolesTick, main thread).
        static void ComputeRoles()
        {
            if (_rolePos < 0 || !RoleModelOk()) return;
            var rates = RateBoth(_detail, _rolePos, out string text, out string why, out var withForm, rec: Shown(_detail));   // 0.10.28: the numbers the page shows (live)
            if (rates == null)
            {
                if (_calcLogs++ < 10) Log.W("NFHub role model: no numbers - " + why);
                return;
            }
            foreach (var s in _roleSides)
            {
                s.Calc = rates[s.Ip ? 0 : 1];
                s.CalcWithForm = withForm?[s.Ip ? 0 : 1];
                s.Dirty = true;
            }
            // 0.10.23: the role search's number for him against this page's (log only). 0.10.28: not while the page shows
            // other numbers than the list scored him with (read live since): a "MISMATCH" then says nothing about the model
            if (!LiveDiffers(_detail)) CheckListAgainstPage(rates);
            if (_calcLogs++ < 10)
            {
                bool scores = _ownNoClub && _ownRef <= 0;   // no reference learned yet: the numbers mean nothing
                string Side(List<RoleModel.Rating> r) => string.Join(" ", r.Select(x => scores ? x.Score : x.Number));
                Log.W($"NFHub role model: {_detail.Name} {MemReader.PosNames[_rolePos]} ({text}): {(scores ? "scores " : "")}in {Side(rates[0])}, out {Side(rates[1])}{(ShowOwnNumbers ? "" : " (checking only: not shown yet)")}");
            }
            // FM's rows may have come before these numbers (worked out late: FM's date wasn't known yet): compare them now.
            // A repeat adds nothing (the samples are kept per player, position and role) and logs nothing.
            foreach (var s in _roleSides)
                if (s.Arrived && s.Rows.Count > 0) CompareRoles(s, true);
        }

        /// The player's roles at a position, in and out of possession, against the manager's team (which must be known);
        /// null and why when they can't be worked out.
        static List<RoleModel.Rating>[] RateBoth(PlayerInfo p, int pos, out string text, out string why) => RateBoth(p, pos, out text, out why, out _, false);

        /// withForm (0.10.19): for a team with no club, the same worked out with form on the team's side as well (as
        /// before 0.10.19), so the check can compare both with FM's numbers; null otherwise. rec (0.10.28): the record to
        /// rate (the player page's live one); null: the list's p.Rec (Compare, FM's profile).
        static List<RoleModel.Rating>[] RateBoth(PlayerInfo p, int pos, out string text, out string why, out List<RoleModel.Rating>[] withForm, bool wantWithForm = true, PlayerRecord rec = null)
        {
            rec ??= p.Rec;
            text = "";
            withForm = null;
            int team = Game.TeamIdOf(_teamTv);
            var save = MemReader.ReadRoleSave(team, p.Ptr, out why);
            if (save == null) return null;
            NoteOwnTeam(team, save);
            // no club: the reference FM's own numbers were found to fit (30000 until then: shown nowhere, see ShowOwnNumbers)
            if (save.NoClub) save.Reference = _ownRef > 0 ? _ownRef : 30000;
            var form = MemReader.ReadForm(p.Ptr, p.Uid);
            text = $"{save.Text}{(save.NoClub && _ownRef > 0 ? $", learned reference {_ownRef}" : "")}; form {(form == null ? "not readable" : "read")}";
            var pl = new RoleModel.Player(rec) { Form = form, Age = save.AgeOf(rec.DobDay, rec.DobYear) };
            MemReader.FillRolePlayer(pl, p, save);   // 0.10.26: his judge, reputation and play-style inputs (FM's 9 Dec 2026 build)
            var res = new[] { RoleModel.Rate(pl, save, pos, true), RoleModel.Rate(pl, save, pos, false) };
            if (wantWithForm && save.NoTeamForm)
            {
                save.NoTeamForm = false;
                withForm = new[] { RoleModel.Rate(pl, save, pos, true), RoleModel.Rate(pl, save, pos, false) };
                save.NoTeamForm = true;
            }
            return res;
        }

        /// FM's own name for a role once FM has shown it, else the one in RoleData.
        static string RoleName(bool ip, RoleModel.Rating r) => _fmRoleNames.TryGetValue((ip, r.Bit), out var name) ? name : r.Name;

        /// FM rated this side itself: compare (the permanent check of the model) and learn FM's role names.
        /// fromCompute (0.10.19): again after NFHub's numbers were worked out (ComputeRoles) - only new or changed rows
        /// count, and nothing is logged unless there are some.
        static void CompareRoles(RoleSide s, bool fromCompute = false)
        {
            var pairs = new List<(RoleRow row, RoleModel.Rating c, int withForm)>();
            bool added = false;
            foreach (var row in s.Rows)
            {
                if (row.Bit < 0) continue;
                if (row.Name.Length > 0) _fmRoleNames[(s.Ip, row.Bit)] = row.Name;
                if (row.Half < 0 || row.Youth) continue;
                int i = s.Calc.FindIndex(x => x.Bit == row.Bit);
                if (i < 0) continue;
                var c = s.Calc[i];
                int j = s.CalcWithForm?.FindIndex(x => x.Bit == row.Bit) ?? -1;
                int wf = j >= 0 ? s.CalcWithForm[j].Score : 0;
                pairs.Add((row, c, wf));
                if (NoteOwnSample(s.Ip, row, c, wf)) added = true;
            }
            if (pairs.Count == 0 || (fromCompute && !added)) return;
            if (added) EvaluateOwn();
            int n = 0, exact = 0, near = 0;
            var fm = new List<string>();
            var mine = new List<string>();
            foreach (var (row, c, _) in pairs)
            {
                int num = OwnNumber(c);
                n++;
                if (num >= row.Min && num <= row.Max) exact++;
                if (num >= row.Min - 1 && num <= row.Max + 1) near++;
                fm.Add(row.Min == row.Max ? Num(row.Max) : $"{Num(row.Min)}-{Num(row.Max)}");
                mine.Add(num.ToString());
            }
            // no club (0.10.19): the scores too, without and with form on the team's side, so a log can be re-fitted
            string scores = _ownNoClub ? $"; scores {string.Join(" ", pairs.Select(x => x.c.Score))}"
                + (pairs.Any(x => x.withForm > 0) ? $", with form {string.Join(" ", pairs.Select(x => x.withForm))}" : "") : "";
            if (_chkLogs++ < 60)
                Log.W($"NFHub role check: {_detail.Name} {MemReader.PosNames[_rolePos]} {(s.Ip ? "in" : "out of")} possession: {exact} of {n} exact, {near} within 1 (FM {string.Join(" ", fm)} / NFHub {string.Join(" ", mine)}{(_ownNoClub ? $" at reference {_ownFitRef}" : "")}{scores}); so far {_ownExact} of {_ownSamples.Count} exact, {_ownNear} within 1, {_ownPlayers} players");
        }

        // ------------------------------------------------------------ 0.10.19: NFHub's numbers checked against FM's own
        // On the FM build the formula was worked out on, at a club, NFHub's numbers show as before. On another build, or
        // for a team that is no club's first team (national team: FM's reference for it isn't known), they show only once
        // enough of FM's own numbers agree: 30 rows from 3 players, 95% exact, 99% within 1. For a national team the
        // reference is the one FM's own numbers fit best, and they must pin it down. The check keeps running on the latest
        // 400 rows (a row FM or NFHub now rates differently replaces its old sample): numbers that stop agreeing are hidden.

        /// WithForm (0.10.19, no club): the score with form on the team's side too (0: not worked out) - checked alongside.
        struct OwnSample { public int Player, Pos, Bit, Score, Number, WithForm; public bool Ip; public double Min, Max; }
        static readonly List<OwnSample> _ownSamples = new();
        static readonly HashSet<(int player, int pos, bool ip, int bit)> _ownSeen = new();
        static int _ownTeam = int.MinValue;          // the manager's team the samples belong to
        static bool _ownNoClub, _ownKnown;           // that team's last Save: no club's first team / the worked-out FM build
        static bool _ownOk, _ownFailed;              // enough samples agree / enough samples and they don't
        static int _ownRef, _ownFitRef;              // no club: the accepted reference (0: none) / the best fit so far
        static int _ownLo, _ownHi;                   // no club: the run of references that fit best
        static bool _ownPinned;                      // no club: that run is narrow (FM's numbers pin the reference down)
        static int _ownExact, _ownNear, _ownPlayers, _ownLogs, _buildLogs, _formLogs;
        /// Bumps whenever what NFHub may show changes (FM profile's role panel redraws: HubProfile).
        internal static int OwnVersion;
        const int OwnRows = 30, OwnPlayers = 3, OwnMaxSamples = 400;

        /// NFHub's own numbers may be shown for the manager's team.
        static bool ShowOwnNumbers => _ownOk || (!_ownNoClub && (_ownKnown || (!_ownFailed && RememberedBuild())));

        /// 0.10.23: another team's check, kept while this one runs. A manager with a club and a national team (Chelsea and
        /// Norway, 11 Dec log) moves between their NFHUB tabs: each team's check carries on where it was, instead of
        /// starting from nothing - a national team's learned reference (its ≈ numbers) isn't lost by a club page.
        sealed class OwnKept
        {
            public readonly List<OwnSample> Samples = new();
            public readonly HashSet<(int player, int pos, bool ip, int bit)> Seen = new();
            public bool NoClub, Known, Ok, Failed, Pinned;
            public int Ref, FitRef, Lo, Hi, Exact, Near, Players;
        }
        static readonly Dictionary<int, OwnKept> _ownKept = new();

        /// What the check knows about a team - the one checked now or a kept one (Has false: none yet). For the role list.
        struct OwnInfo { public bool Has, NoClub, Ok, Failed, Pinned; public int Count, FitRef, Lo, Hi, Exact, Near, Players; }

        static OwnInfo OwnInfoOf(int team)
        {
            if (team == _ownTeam)
                return new OwnInfo { Has = true, NoClub = _ownNoClub, Ok = _ownOk, Failed = _ownFailed, Pinned = _ownPinned, Count = _ownSamples.Count,
                                     FitRef = _ownFitRef, Lo = _ownLo, Hi = _ownHi, Exact = _ownExact, Near = _ownNear, Players = _ownPlayers };
            if (_ownKept.TryGetValue(team, out var k))
                return new OwnInfo { Has = true, NoClub = k.NoClub, Ok = k.Ok, Failed = k.Failed, Pinned = k.Pinned, Count = k.Samples.Count,
                                     FitRef = k.FitRef, Lo = k.Lo, Hi = k.Hi, Exact = k.Exact, Near = k.Near, Players = k.Players };
            return default;
        }

        /// A Save was read for this team (RateBoth): another team's check is kept, this team's own carries on (a team
        /// not checked before starts from nothing).
        static void NoteOwnTeam(int team, RoleModel.Save save)
        {
            if (team != _ownTeam)
            {
                if (_ownTeam != int.MinValue && _ownSamples.Count > 0)
                {
                    var k = new OwnKept { NoClub = _ownNoClub, Known = _ownKnown, Ok = _ownOk, Failed = _ownFailed, Pinned = _ownPinned,
                                          Ref = _ownRef, FitRef = _ownFitRef, Lo = _ownLo, Hi = _ownHi, Exact = _ownExact, Near = _ownNear, Players = _ownPlayers };
                    k.Samples.AddRange(_ownSamples);
                    k.Seen.UnionWith(_ownSeen);
                    _ownKept[_ownTeam] = k;
                }
                ClearOwnCheck();
                _ownTeam = team;
                if (_ownKept.TryGetValue(team, out var b))
                {
                    _ownKept.Remove(team);
                    _ownSamples.AddRange(b.Samples);
                    _ownSeen.UnionWith(b.Seen);
                    _ownNoClub = b.NoClub; _ownKnown = b.Known; _ownOk = b.Ok; _ownFailed = b.Failed; _ownPinned = b.Pinned;
                    _ownRef = b.Ref; _ownFitRef = b.FitRef; _ownLo = b.Lo; _ownHi = b.Hi; _ownExact = b.Exact; _ownNear = b.Near; _ownPlayers = b.Players;
                    if (_teamLogs++ < 10)
                        Log.W($"NFHub role model: team {team}'s check carries on ({_ownExact} of {_ownSamples.Count} exact, {_ownNear} within 1, {_ownPlayers} players{(_ownNoClub ? $", reference {_ownFitRef}" : "")}); {_ownKept.Count} other team(s) kept");
                }
            }
            _ownNoClub = save.NoClub;
            _ownKnown = save.Known;
        }
        static int _teamLogs;

        /// Another save (Hub.ResetSession): nothing checked yet, for any team.
        static void ResetOwnCheck()
        {
            _ownKept.Clear();
            ClearOwnCheck();
        }

        /// The check of the team checked now, empty (the kept ones stay).
        static void ClearOwnCheck()
        {
            _ownSamples.Clear();
            _ownSeen.Clear();
            _ownTeam = int.MinValue;
            _ownNoClub = _ownKnown = _ownOk = _ownFailed = false;
            _ownRef = _ownFitRef = _ownLo = _ownHi = 0;
            _ownPinned = false;
            _ownExact = _ownNear = _ownPlayers = 0;
            OwnVersion++;
        }

        /// One of FM's rated rows as a sample: new (past OwnMaxSamples the oldest goes, so the check keeps running on the
        /// latest rows), or a row FM or NFHub now rates differently (it replaces the old sample). True: the samples changed.
        static bool NoteOwnSample(bool ip, RoleRow row, RoleModel.Rating c, int withForm)
        {
            var smp = new OwnSample { Player = _detail.Index, Pos = _rolePos, Ip = ip, Bit = row.Bit, Score = c.Score, Number = c.Number, WithForm = withForm, Min = row.Min, Max = row.Max };
            var key = (smp.Player, smp.Pos, ip, smp.Bit);
            if (_ownSeen.Contains(key))
            {
                int i = _ownSamples.FindIndex(x => x.Player == smp.Player && x.Pos == smp.Pos && x.Ip == ip && x.Bit == smp.Bit);
                if (i < 0) return false;
                var o = _ownSamples[i];
                // no club: Number is worked out at a stand-in reference and isn't compared (Tally uses Score)
                if (o.Score == smp.Score && o.WithForm == smp.WithForm && o.Min == smp.Min && o.Max == smp.Max && (_ownNoClub || o.Number == smp.Number)) return false;
                _ownSamples[i] = smp;
                return true;
            }
            if (_ownSamples.Count >= OwnMaxSamples)
            {
                var o = _ownSamples[0];
                _ownSeen.Remove((o.Player, o.Pos, o.Ip, o.Bit));
                _ownSamples.RemoveAt(0);
            }
            _ownSeen.Add(key);
            _ownSamples.Add(smp);
            return true;
        }

        /// NFHub's number for a row it is compared on: for a team with no club at the best-fitting reference so far.
        static int OwnNumber(RoleModel.Rating c) => _ownNoClub ? RoleModel.Number(c.Score, _ownFitRef > 0 ? _ownFitRef : 30000) : c.Number;

        static void EvaluateOwn()
        {
            int n = _ownSamples.Count;
            if (n == 0) return;
            _ownPlayers = _ownSamples.Select(x => x.Player).Distinct().Count();
            if (_ownNoClub) _ownFitRef = FitReference(out _ownExact, out _ownNear, out _ownLo, out _ownHi);
            else Tally(0, out _ownExact, out _ownNear);
            bool enough = n >= OwnRows && _ownPlayers >= OwnPlayers;
            bool agree = _ownExact >= 0.95 * n && _ownNear >= 0.99 * n;
            // no club: FM's numbers must also pin the reference down - a run at most 5% wide (Norway's log: 31,200-32,000,
            // 2.5%), not open towards 1000 (all 20s); only 11s fit every reference from some value up to FM's cap of 35000
            _ownPinned = !_ownNoClub || (_ownLo > 1000 && _ownHi - _ownLo <= 0.05 * ((_ownLo + _ownHi) / 2.0));
            bool ok = enough && agree && _ownPinned;
            bool failed = enough && !agree;   // not pinned yet: still learning, not failed
            int r = ok && _ownNoClub ? _ownFitRef : 0;
            LogFormVariants(n);
            if (ok == _ownOk && failed == _ownFailed && r == _ownRef) return;
            _ownOk = ok; _ownFailed = failed; _ownRef = r;
            OwnVersion++;
            if (!_ownNoClub) RememberBuild(ok, failed);
            if (_ownLogs++ < 20)
                Log.W($"NFHub role model: {(ok ? "ACCEPTED" : "NOT accepted")} {(_ownNoClub ? $"for team {_ownTeam} (no club's first team) with reference {_ownFitRef} (fits {_ownLo}-{_ownHi})" : "for the club")} on this FM build (image {MemReader.PluginImage()}{(_ownKnown ? ", the worked-out one" : "")}): {_ownExact} of {n} exact, {_ownNear} within 1, {_ownPlayers} players -> NFHub's own numbers {(ShowOwnNumbers ? "shown" : "hidden")}");
            _calcDone = false;   // RolesTick works the numbers out again (with the accepted reference)
            foreach (var s in _roleSides) s.Dirty = true;
        }

        /// No club (0.10.19): how FM's numbers fit without form on the team's side (what NFHub uses) and with it (before
        /// 0.10.19), each at its own best reference - whenever the samples changed, for the first 40 times.
        static void LogFormVariants(int n)
        {
            if (!_ownNoClub || _formLogs >= 40) return;
            int m = _ownSamples.Count(x => x.WithForm > 0);
            if (m == 0) return;
            _formLogs++;
            int wr = FitReference(out int we, out int wn, out int wlo, out int whi, true);
            Log.W($"NFHub role model, form for team {_ownTeam}: without form on the team's side {_ownExact} of {n} exact, {_ownNear} within 1 at reference {_ownFitRef} (fits {_ownLo}-{_ownHi}); with form {we} of {m} exact, {wn} within 1 at reference {wr} (fits {wlo}-{whi}); {_ownPlayers} players");
        }

        /// No club: the reference FM's own numbers fit best (most exact, then most within 1), the middle of the best run
        /// (flo-fhi). Steps of 20, then of 1 around that run; a run wider than 2000 isn't refined (it pins nothing down).
        /// withForm: the samples' scores with form on the team's side (LogFormVariants).
        static int FitReference(out int exact, out int near, out int flo, out int fhi, bool withForm = false)
        {
            int bestE = -1, bestN = -1, lo = 1000, hi = 1000;
            for (int r = 1000; r <= 35000; r += 20)
            {
                Tally(r, out int e, out int nn, withForm);
                if (e > bestE || (e == bestE && nn > bestN)) { bestE = e; bestN = nn; lo = hi = r; }
                else if (e == bestE && nn == bestN && hi == r - 20) hi = r;
            }
            if (hi - lo > 2000) { exact = bestE; near = bestN; flo = lo; fhi = hi; return (lo + hi) / 2; }
            int fE = -1, fN = -1;
            flo = fhi = lo;
            for (int r = Math.Max(1000, lo - 19); r <= Math.Min(35000, hi + 19); r++)
            {
                Tally(r, out int e, out int nn, withForm);
                if (e > fE || (e == fE && nn > fN)) { fE = e; fN = nn; flo = fhi = r; }
                else if (e == fE && nn == fN && fhi == r - 1) fhi = r;
            }
            exact = fE; near = fN;
            return (flo + fhi) / 2;
        }

        /// How many samples agree with FM at a reference (0: NFHub's numbers as worked out, a club's own reference).
        /// withForm: the samples' scores with form on the team's side (only samples that have one count).
        static void Tally(int reference, out int exact, out int near, bool withForm = false)
        {
            exact = near = 0;
            foreach (var x in _ownSamples)
            {
                if (withForm && x.WithForm <= 0) continue;
                int c = withForm ? RoleModel.Number(x.WithForm, Math.Max(1, reference)) : reference > 0 ? RoleModel.Number(x.Score, reference) : x.Number;
                if (c >= x.Min && c <= x.Max) exact++;
                if (c >= x.Min - 1 && c <= x.Max + 1) near++;
            }
        }

        /// A club on another FM build: remembered as agreeing (shown from the start next time) or forgotten again.
        static bool RememberedBuild()
        {
            try { uint img = MemReader.PluginImage(); return img != 0 && Plugin.RoleModelAcceptedBuild.Value == img.ToString(CultureInfo.InvariantCulture); }
            catch { return false; }
        }

        static void RememberBuild(bool ok, bool failed)
        {
            try
            {
                if (_ownKnown) return;
                uint img = MemReader.PluginImage();
                if (img == 0) return;
                string v = img.ToString(CultureInfo.InvariantCulture), cur = Plugin.RoleModelAcceptedBuild.Value ?? "";
                if (ok && cur != v) { Plugin.RoleModelAcceptedBuild.Value = v; if (_buildLogs++ < 10) Log.W($"NFHub role model: build {v} remembered as agreeing with FM (config RoleModelAcceptedBuild)"); }
                else if (failed && cur == v) { Plugin.RoleModelAcceptedBuild.Value = ""; if (_buildLogs++ < 10) Log.W($"NFHub role model: build {v} forgotten - its numbers no longer agree with FM's"); }
            }
            catch (Exception e) { Log.ErrOnce("NFHub role model build", e); }
        }

        /// The line under the roles heading while NFHub has numbers it may not show yet.
        static string OwnWaitText()
        {
            if (_ownFailed) return _ownNoClub ? $"NFHub's own numbers are hidden: no reference fits FM's own numbers for your team well enough ({_ownExact} of {_ownSamples.Count} exact)"
                : $"NFHub's own numbers are hidden: they don't agree with FM's on this FM build ({_ownExact} of {_ownSamples.Count} exact)";
            if (_ownNoClub && !_ownPinned && _ownSamples.Count >= OwnRows && _ownPlayers >= OwnPlayers)
                return $"NFHub's own numbers show once FM's numbers pin down what it measures your national team against (so far anything from {_ownLo:N0} to {_ownHi:N0} fits) - open players of different strength FM rates";
            string what = _ownNoClub ? "it has learned what FM measures your national team against" : "they agree with FM's on this FM build";
            return $"NFHub's own numbers show once {what}: {Math.Min(_ownSamples.Count, OwnRows)} of {OwnRows} of FM's numbers from {Math.Min(_ownPlayers, OwnPlayers)} of {OwnPlayers} players so far - open a few players FM rates";
        }

        // ------------------------------------------------------------ drawing

        static VisualElement BuildRoles()
        {
            _dRoles = new VisualElement { name = "nfhub-detail-roles" };
            Ui.Column(_dRoles);
            Ui.Margin(_dRoles, 24f, 0f, 0f, 0f);
            _dRolesHead = Th.Text("ROLES", 11f, Dim, true);
            _dRoles.Add(_dRolesHead);
            _dRolesNote = Th.Text("FM's number (20 = 5 stars), compared with your team: most players are 11-13  ·  click a position on the pitch", 11f, Dim);
            Ui.Margin(_dRolesNote, 0f, 2f, 0f, 0f);
            _dRoles.Add(_dRolesNote);
            _dCalcNote = Th.Text(CalcNoteText, 11f, ComputedHub);
            _dCalcNote.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
            _dRoles.Add(_dCalcNote);
            var cols = new VisualElement();
            Ui.Row(cols, center: false);
            Ui.Margin(cols, 0f, 8f, 0f, 0f);
            cols.style.alignItems = new StyleEnum<Align>(Align.FlexStart);
            foreach (var s in _roleSides)
            {
                var c = new VisualElement();
                Ui.Column(c);
                c.style.width = new StyleLength(330f);
                var h = Th.Text(s.Ip ? "IN POSSESSION" : "OUT OF POSSESSION", 11f, Dim, true);
                Ui.Margin(h, 0f, 0f, 0f, 6f);
                c.Add(h);
                s.List = new VisualElement();
                Ui.Column(s.List);
                c.Add(s.List);
                cols.Add(c);
            }
            _dRoles.Add(cols);
            return _dRoles;
        }

        /// What a side says while it has no rows.
        static string SideNote(RoleSide s)
            => s.Arrived && _rolePos >= 0 && _detail != null && RoleModel.Familiarity(_rolePos, Shown(_detail).Positions) < 12   // 0.10.28: the shown ratings
                ? "FM rates roles only from position rating 12"
             : s.Arrived ? "FM gives none (needs about 71% scouting knowledge)"
             : Game.ReferencesDisabled ? "not available (FM's player references are off)"
             : !Game.CanMakeReferences ? "waiting for FM's player references"
             : _teamStep == 9 ? "your team isn't known to NFHub (no club?)"
             : _rolesTimedOut ? "FM gave no ratings for this position"
             : "asking FM…";

        static void RenderSide(RoleSide s)
        {
            if (s.List is null) return;
            s.Note = SideNote(s);   // first: RolesTick draws again while the note differs
            s.List.Clear();
            // FM has no rating for him: NFHub's own numbers (blue), once they may be shown (0.10.19)
            if (s.Calc.Count > 0 && ShowOwnNumbers && (s.Arrived || _rolesTimedOut) && !s.Rows.Any(r => r.Half >= 0))
            {
                foreach (var c in s.Calc)
                    s.List.Add(RoleLine(c.Number - 10, c.Number - 10, ComputedHub, c.Number.ToString(), ComputedHub, 34f, RoleName(s.Ip, c)));
                ShowCalcNote();
                return;
            }
            ShowCalcNote();
            if (s.Rows.Count == 0)
            {
                s.List.Add(Th.Text(s.Note, 12f, Dim));
                return;
            }
            // best first; FM's own order among equals; rows FM hasn't rated last
            float numW = s.Rows.Any(r => r.HalfMax > r.Half) ? 58f : 34f;
            foreach (var row in s.Rows.OrderByDescending(r => r.SortKey).ThenBy(r => r.Order))
            {
                if (row.Name.Length == 0) continue;
                string num = row.Half < 0 ? (row.StarText.Length > 0 && row.StarText.Length <= 6 ? row.StarText : "?")
                    : row.HalfMax > row.Half ? $"{Num(Math.Min(row.Min, row.Max))}-{Num(Math.Max(row.Min, row.Max))}" : Num(row.Max);
                var gold = Th.StarColor(row.Youth);
                s.List.Add(RoleLine(row.Half, row.HalfMax, gold, num, row.Half < 0 ? Dim : gold, numW, row.Name));
            }
        }

        /// One role: five star boxes, FM's number, the role's name.
        static VisualElement RoleLine(int half, int halfMax, Color stars, string num, Color numColor, float numW, string name)
        {
            var line = new VisualElement();
            Ui.Row(line);
            line.style.height = new StyleLength(21f);
            for (int i = 0; i < 5; i++) line.Add(Star(half - i * 2, halfMax - i * 2, stars, Th.Lit("#FFFFFF", 0.10f)));
            var n = Th.Text(num, 13f, numColor, true);
            n.style.width = new StyleLength(numW);
            Ui.Margin(n, 8f, 0f, 0f, 0f);
            line.Add(n);
            line.Add(Th.Text(name, 13f, Txt));
            return line;
        }

        const string CalcNoteText = "blue: worked out by NFHub with FM's formula (FM rates only players you know about 71%)";

        /// The line under the heading: where the blue numbers come from, while there are any; while NFHub has numbers it
        /// may not show yet (0.10.19), how far the check against FM's own has got.
        static void ShowCalcNote()
        {
            bool need = _roleSides.Any(s => s.Calc.Count > 0 && (s.Arrived || _rolesTimedOut) && !s.Rows.Any(r => r.Half >= 0));
            string text = !need ? null : ShowOwnNumbers ? CalcNoteText : OwnWaitText();
            if (text != null && _dCalcNote.text != text) _dCalcNote.text = text;
            _dCalcNote.style.display = new StyleEnum<DisplayStyle>(need ? DisplayStyle.Flex : DisplayStyle.None);
        }

        /// FM's own number: 20 = 5 stars, 11 = half a star, 1-10 = the youth scale.
        static string Num(double n) => n.ToString("0.#", CultureInfo.InvariantCulture);

        /// One of the five boxes: full, half or empty; the part up to the top of a range is dim. back: the empty box
        /// (NFHub: Th.Lit, dark on light paper); FM's profile (HubProfile) keeps the faint white.
        static VisualElement Star(int min, int max, Color color, Color? back = null)
        {
            const float W = 13f;
            var box = new VisualElement();
            box.style.width = new StyleLength(W);
            box.style.height = new StyleLength(11f);
            box.style.overflow = new StyleEnum<Overflow>(Overflow.Hidden);
            Ui.Margin(box, 0f, 0f, 2f, 0f);
            Ui.Box(box, back ?? Ui.Hex("#FFFFFF", 0.10f), 2f);
            void Fill(int half, Color c)
            {
                if (half <= 0) return;
                var f = new VisualElement();
                Ui.Absolute(f, left: 0f, top: 0f, bottom: 0f);
                f.style.width = new StyleLength(half >= 2 ? W : W / 2f);
                f.style.backgroundColor = new StyleColor(c);
                box.Add(f);
            }
            if (max > min) Fill(max, new Color(color.r, color.g, color.b, 0.35f));
            Fill(min, color);
            return box;
        }
    }
}
