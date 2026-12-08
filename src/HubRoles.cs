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
        }

        /// A new player detail: the roles of his best position.
        static void StartRoles(PlayerInfo p)
        {
            _rolePos = BestPosition(p.Rec);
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
                if (_teamStep == 3 && !_calcDone) { _calcDone = true; ComputeRoles(); }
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
                var holder = shown.Club >= 0 && shown.EndYear != 0 ? shown : MemReader.All?.FirstOrDefault(x => x.Club >= 0 && x.EndYear != 0);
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
                var k1 = Game.RequestRaw(tv, "Team", v => { if (_teamTv is null) _teamTv = TypedValue.CreateCopyFrom(v); });
                if (k1.m_key != 0) _teamKeys.Add(k1);
                var k2 = Game.RequestRaw(tv, "ManagedClubTeam", v => { if (_teamAlt is null) _teamAlt = TypedValue.CreateCopyFrom(v); });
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
                Log.W($"NFHub roles: the manager's team is not known (step {_teamStep}, manager index {_humanIndex}) - no role ratings");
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

        static bool _calcDone, _roleModelOk;
        static int _roleModelGen = -1, _calcLogs, _chkLogs, _chkN, _chkExact, _chkNear;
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
            var rates = RateBoth(_detail, _rolePos, out string text, out string why);
            if (rates == null)
            {
                if (_calcLogs++ < 10) Log.W("NFHub role model: no numbers - " + why);
                return;
            }
            foreach (var s in _roleSides)
            {
                s.Calc = rates[s.Ip ? 0 : 1];
                s.Dirty = true;
            }
            if (_calcLogs++ < 10)
                Log.W($"NFHub role model: {_detail.Name} {MemReader.PosNames[_rolePos]} ({text}): in {string.Join(" ", rates[0].Select(x => x.Number))}, out {string.Join(" ", rates[1].Select(x => x.Number))}");
        }

        /// The player's roles at a position, in and out of possession, against the manager's team (which must be known);
        /// null and why when they can't be worked out.
        static List<RoleModel.Rating>[] RateBoth(PlayerInfo p, int pos, out string text, out string why)
        {
            text = "";
            var save = MemReader.ReadRoleSave(Game.TeamIdOf(_teamTv), p.Ptr, out why);
            if (save == null) return null;
            var form = MemReader.ReadForm(p.Ptr, p.Uid);
            text = $"{save.Text}; form {(form == null ? "not readable" : "read")}";
            var pl = new RoleModel.Player(p.Rec) { Form = form, Age = save.AgeOf(p.Rec.DobDay, p.Rec.DobYear) };
            return new[] { RoleModel.Rate(pl, save, pos, true), RoleModel.Rate(pl, save, pos, false) };
        }

        /// FM's own name for a role once FM has shown it, else the one in RoleData.
        static string RoleName(bool ip, RoleModel.Rating r) => _fmRoleNames.TryGetValue((ip, r.Bit), out var name) ? name : r.Name;

        /// FM rated this side itself: compare (the permanent check of the model) and learn FM's role names.
        static void CompareRoles(RoleSide s)
        {
            int n = 0, exact = 0, near = 0;
            var fm = new List<string>();
            var mine = new List<string>();
            foreach (var row in s.Rows)
            {
                if (row.Bit < 0) continue;
                if (row.Name.Length > 0) _fmRoleNames[(s.Ip, row.Bit)] = row.Name;
                if (row.Half < 0 || row.Youth) continue;
                int i = s.Calc.FindIndex(x => x.Bit == row.Bit);
                if (i < 0) continue;
                int c = s.Calc[i].Number;
                n++;
                if (c >= row.Min && c <= row.Max) exact++;
                if (c >= row.Min - 1 && c <= row.Max + 1) near++;
                fm.Add(row.Min == row.Max ? Num(row.Max) : $"{Num(row.Min)}-{Num(row.Max)}");
                mine.Add(c.ToString());
            }
            if (n == 0) return;
            _chkN += n; _chkExact += exact; _chkNear += near;
            if (_chkLogs++ < 60)
                Log.W($"NFHub role check: {_detail.Name} {MemReader.PosNames[_rolePos]} {(s.Ip ? "in" : "out of")} possession: {exact} of {n} exact, {near} within 1 (FM {string.Join(" ", fm)} / NFHub {string.Join(" ", mine)}); so far {_chkExact} of {_chkN} exact, {_chkNear} within 1");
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
            _dCalcNote = Th.Text("blue: worked out by NFHub with FM's formula (FM rates only players you know about 71%)", 11f, ComputedHub);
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
            => s.Arrived && _rolePos >= 0 && _detail != null && RoleModel.Familiarity(_rolePos, _detail.Rec.Positions) < 12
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
            // FM has no rating for him: NFHub's own numbers (blue)
            if (s.Calc.Count > 0 && (s.Arrived || _rolesTimedOut) && !s.Rows.Any(r => r.Half >= 0))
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

        /// The line under the heading: where the blue numbers come from, while there are any.
        static void ShowCalcNote()
        {
            bool calc = _roleSides.Any(s => s.Calc.Count > 0 && (s.Arrived || _rolesTimedOut) && !s.Rows.Any(r => r.Half >= 0));
            _dCalcNote.style.display = new StyleEnum<DisplayStyle>(calc ? DisplayStyle.Flex : DisplayStyle.None);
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
