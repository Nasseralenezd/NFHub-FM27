using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;

namespace FM27CAPA
{
    /// 0.10.28, Similar players: "Similar players" on a player page opens a new PLAYERS tab of the players whose attribute
    /// profile is most like his (Similar.cs: the score, pure, smoke-tested outside the game on a live save's players).
    ///
    /// The list is an ordinary NFHub list built the role search's way: the target lives in the tab's filters (by Index +
    /// Uid, never the object), the score is the last test of the query (only players every other filter keeps are scored)
    /// and is kept on PlayerInfo for one target (SimKey = _simStamp), the most alike HubSimilarTop are kept, and a SIMILAR
    /// column + a note line show while the target is set. The button's other filters (his position, a PA floor, a
    /// winger's foot) are normal chips the user can remove. Memory only: no FM request, nothing written.
    static partial class Hub
    {
        static Similar.Target _simNow;          // the shown list's target, as last built
        static PlayerInfo[] _simAll;            // the player list it was built on
        static int _simStamp = 1;               // PlayerInfo.SimKey of scores for _simNow (0 = never scored)
        static int _simBuiltIdx = -1, _simBuiltUid, _simBuiltPos = -2;
        static bool _simBuiltRoles, _simMissing, _simSetsChecked;
        static string _simTargetName;
        static int _simTargetCa, _simTargetPa;
        static Similar.CapStats _simStats;
        static int _simLogs, _simLastLogged, _simMissingLogs, _simStartLogs;
        static Label _simNote;
        static Button _dSimBtn, _dCmpBtn;

        /// Config HubSimilarCompare: the page's Similar players / + Compare buttons and the top bar's COMPARE.
        static bool SimilarOn
        {
            get { try { return Plugin.HubSimilarCompare == null || Plugin.HubSimilarCompare.Value; } catch { return true; } }
        }

        /// Config HubSimilarTop: how many of the most alike a list keeps (0 = all that pass the filters).
        static int SimilarTop
        {
            get { try { return Plugin.HubSimilarTop == null ? 200 : Math.Max(0, Plugin.HubSimilarTop.Value); } catch { return 200; } }
        }

        /// The sort a list goes back to when its target goes: the role's while a role is picked, else the mode's own.
        static SortKey SimOffSort => RoleSearchOn(F) ? SortKey.PlayerRole : RoleOffSort;

        /// NFHub's position group of a position (MemReader.PosNames order), as Model.GroupFromRatings maps a best position.
        static Model.Group GroupOfPos(int pos) => pos switch
        {
            0 => Model.Group.GK,
            1 or 3 => Model.Group.CB,
            2 or 4 or 13 or 14 => Model.Group.FB,
            5 => Model.Group.DM,
            7 => Model.Group.CM,
            12 => Model.Group.ST,
            _ => Model.Group.AM,
        };

        /// Without trusted role tables: the key attributes of NFHub's position group (Model's: weight 1.0 at age 24).
        static int[] SimFallbackKey(int pos)
        {
            var g = GroupOfPos(pos);
            var l = new List<int>();
            for (int a = 0; a < MemReader.AttrOrder.Length; a++)
                if (Model.Weight(g, MemReader.AttrOrder[a], 24) >= 0.999) l.Add(a);
            return l.ToArray();
        }

        static string SimAttrName(int a) => a >= 0 && a < MemReader.AttrOrder.Length ? Pretty(MemReader.AttrOrder[a]) : "#" + a;

        /// His name as a chip says it: FM's common name, else his surname, else the full name.
        static string SimShortName(PlayerInfo p)
        {
            if (!string.IsNullOrWhiteSpace(p.Common)) return p.Common.Trim();
            if (!string.IsNullOrWhiteSpace(p.Last)) return p.Last.Trim();
            return string.IsNullOrEmpty(p.Name) ? "#" + p.Index : p.Name;
        }

        /// Once, at the first Similar list: Similar's attribute sets against the page's columns (Model), in the log.
        static void CheckSimilarSets()
        {
            if (_simSetsChecked) return;
            _simSetsChecked = true;
            try
            {
                int[] Of(Model.Attr[] set) => set.Select(x => MemReader.AttrIndex.TryGetValue(x.Key, out var i) ? i : -1).ToArray();
                var bad = new List<string>();
                if (!Of(Model.Technical).SequenceEqual(Similar.Technical)) bad.Add("Technical");
                if (!Of(Model.Mental).SequenceEqual(Similar.Mental)) bad.Add("Mental");
                if (!Of(Model.Physical).SequenceEqual(Similar.Physical)) bad.Add("Physical");
                if (!Of(Model.Goalkeeping).SequenceEqual(Similar.Goalkeeping)) bad.Add("Goalkeeping");
                Log.W(bad.Count == 0
                    ? $"NFHub similar: attribute sets match the player page ({Similar.Outfield.Length} outfield, {Similar.Keeper.Length} keeper)"
                    : "NFHub similar: attribute sets DIFFER from the player page: " + string.Join(", ", bad));
            }
            catch (Exception e) { Log.ErrOnce("NFHub similar sets", e); }
        }

        // ------------------------------------------------------------ the query (Requery)

        /// Requery, first thing: the shown list's target, built again (and every score with it) when the target, his
        /// position, the player list or the role tables' state changed. Null: no target, staff, no list yet, or the
        /// target isn't in the list read now (_simMissing).
        static Similar.Target SimPrepare(PlayerInfo[] all)
        {
            var f = F;
            if (_staffMode || f.SimIdx < 0)
            {
                _simMissing = false;
                SimDropOldList(all);
                return null;
            }
            if (all == null) return null;
            var p = MemReader.ByIndex(f.SimIdx);
            if (p == null || p.Rec == null || !SamePerson(p.Uid, f.SimUid))
            {
                // the sort only goes back when the list was sorted by SIMILAR (Requery's fallback, after this)
                if (!_simMissing && _simMissingLogs++ < 20)
                    Log.W($"NFHub similar: {f.SimName ?? "#" + f.SimIdx} (index {f.SimIdx}) isn't in the player list read now - chip shows (not found)" +
                          (_sort == SortKey.Similar ? ", sort back to " + HeaderTitle(SimOffSort) : ""));
                _simMissing = true;
                SimDropOldList(all);
                return null;
            }
            _simMissing = false;
            bool roles = RoleModelOk();
            if (_simNow == null || !ReferenceEquals(all, _simAll) || _simBuiltIdx != f.SimIdx || _simBuiltUid != p.Uid || _simBuiltPos != f.SimPos || _simBuiltRoles != roles)
            {
                CheckSimilarSets();
                _simNow = Similar.Build(p.Index, p.Uid, p.Rec, p.Female, f.SimPos, roles, roles ? null : SimFallbackKey(f.SimPos >= 0 ? f.SimPos : BestPosition(p.Rec)));
                _simAll = all;
                _simBuiltIdx = f.SimIdx;
                _simBuiltUid = p.Uid;
                _simBuiltPos = f.SimPos;
                _simBuiltRoles = roles;
                _simTargetName = string.IsNullOrEmpty(p.Name) ? "#" + p.Index : p.Name;
                _simTargetCa = p.Rec.CA;
                _simTargetPa = p.Rec.PA;
                _simStamp++;
                if (_simStamp <= 0) _simStamp = 1;   // never 0: a fresh PlayerInfo (SimKey 0) must not count as scored
                if (_simLogs < 200)
                    Log.W($"NFHub similar: weights for {_simTargetName} at {MemReader.PosNames[_simNow.Pos]} {SimWeightsText(_simNow)}");
            }
            return _simNow;
        }

        /// No target to build: once a new player list is read, the last target and the old list it was built on go, so
        /// the old list (every PlayerInfo of it) can be freed. On the same list both stay: back on a Similar tab, nothing
        /// is scored again.
        static void SimDropOldList(PlayerInfo[] all)
        {
            if (all == null || _simAll == null || ReferenceEquals(all, _simAll)) return;
            _simAll = null;
            _simNow = null;
        }

        /// For the log: what the weights came from and the heaviest five.
        static string SimWeightsText(Similar.Target t)
        {
            string from;
            if (t.Roles.Count == 0)
                from = $"NFHub's {Model.GroupName(GroupOfPos(t.Pos))} key attributes ({(t.RolesOk ? "no role FM offers here" : "role tables off on this FM version")})";
            else
            {
                var ip = t.Roles.Where(r => r.ip).Select(r => RoleLabel(true, r.bit)).ToList();
                var oop = t.Roles.Where(r => !r.ip).Select(r => RoleLabel(false, r.bit)).ToList();
                from = string.Join(", ", ip) + " (in possession)" + (oop.Count > 0 ? " + " + string.Join(", ", oop) + " (out of possession)" : "");
            }
            var heavy = Enumerable.Range(0, t.Idx.Length).OrderByDescending(k => t.W[k]).ThenBy(k => k).Take(5)
                .Select(k => $"{SimAttrName(t.Idx[k])} {t.W[k]:0.0}");
            return $"from {from}; heaviest {string.Join(", ", heavy)} ({t.Idx.Length} attributes)";
        }

        /// Requery, after the loop (before the user's sort): the most alike kept, the numbers for the note and the log.
        static void CapSimilar(List<PlayerInfo> res, Similar.Target t, int all, int scored, System.Diagnostics.Stopwatch sw)
        {
            _simStats = Similar.Cap(res, SimilarTop);
            double ms = sw?.Elapsed.TotalMilliseconds ?? 0;
            if (_simLogs >= 200 || (_simLogs >= 30 && _simLastLogged == _simStamp)) return;
            _simLogs++;
            _simLastLogged = _simStamp;
            var s = _simStats;
            var top = res.Take(10).Select(p => $"{SimShortName(p)} {Similar.Percent(p.SimScore)}%");
            Log.W($"NFHub similar: {_simTargetName} at {MemReader.PosNames[t.Pos]}: {s.Found:N0} of {all:N0} players compared, {scored:N0} scored now, " +
                  $"kept {s.Kept:N0} (best {s.Best}%, 10th {s.Tenth}%, {Nth(s.Kept)} {s.Last}%); all compared p50 {s.P50}% p90 {s.P90}% p99 {s.P99}%; " +
                  $"query {ms:0.0} ms; top 10: {string.Join(", ", top)}");
        }

        /// 1st, 2nd, 3rd, 4th ... 11th, 12th, 13th ... 21st, 200th (the log's "200th 63%").
        static string Nth(int n)
        {
            int h = n % 100;
            string s = h >= 11 && h <= 13 ? "th" : (n % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" };
            return n.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) + s;
        }

        // ------------------------------------------------------------ start / clear (UI events)

        /// The page's "Similar players": a new PLAYERS tab of the players most like him. Nothing is replaced: with all 8
        /// tabs in use it says so on the page.
        static void StartSimilar()
        {
            try
            {
                var p = _detail;   // everything from the page first: the new tab closes it (LoadTab)
                if (p == null || p.Rec == null || _staffMode) return;
                var r = p.Rec;
                int idx = p.Index, uid = p.Uid;
                bool female = p.Female;
                string name = string.IsNullOrEmpty(p.Name) ? "#" + p.Index : p.Name;
                string shortName = SimShortName(p);
                // the position: the page's ring (a pitch dot the user clicked), else his best one
                int pos = _rolePos >= 0 && _rolePos < 15 && PosMask[_rolePos] != 0 ? _rolePos : BestPosition(r);
                int posMin = r.Positions[pos] >= 15 ? 15 : 10;
                int paMin = Math.Max(1, r.CA - 20);
                int foot = Similar.WideFoot(r, pos);
                if (_tabs.Count >= MaxTabs)
                {
                    if (!(_dOpenNote is null)) _dOpenNote.text = Th.G($"All {MaxTabs} tabs are in use: close one, then press Similar players again.");
                    Log.W($"NFHub similar: all {MaxTabs} tabs are in use - nothing changed ({name})");
                    return;
                }
                bool slot1 = false;
                if (_cmpN == 0 && SimilarOn) slot1 = AddCompare(p, "Similar players");   // he is the one the others are compared with
                if (_simStartLogs++ < 100)
                    Log.W($"NFHub similar: start from {name} (index {idx}) at {MemReader.PosNames[pos]}: tab {_tabs.Count + 1} of {_tabs.Count + 1} ({(female ? "women" : "men")}), " +
                          $"filters Pos {MemReader.PosNames[pos]} ({posMin}+), PA {paMin}+, Foot {FootNames[foot].ToLowerInvariant()}{(slot1 ? $"; compare slot 1 = {name}" : "")}");
                var like = PersonOf(p);   // 0.10.28 (ADDENDUM B): his lasting reference now, while his page is open (tabs.txt)
                NewTab(0, "similar to " + name, t =>
                {
                    var f = t.PlayerF;
                    f.SimIdx = idx;
                    f.SimUid = uid;
                    f.SimPos = pos;
                    f.SimName = shortName;
                    SetLike(f, like);
                    f.Pos[pos] = true;
                    f.PosMin = posMin;
                    f.PaMin = paMin;
                    f.Foot = foot;
                    t.Sorts[0] = (SortKey.Similar, true);
                    t.Gender = female ? 2 : 1;   // his own: a woman's list holds women (the score gates it too)
                });
            }
            catch (Exception e) { Log.Err("NFHub similar", e); }
        }

        /// The Like chip's ×: the target goes (as NewFilters has it, so the filters' signature is the same as before). OnChip
        /// (try / catch) runs it, then FiltersChanged.
        static void ClearSimilar()
        {
            var f = F;
            f.SimIdx = -1;
            f.SimUid = 0;
            f.SimPos = -1;
            f.SimName = null;
            _simMissing = false;
            bool wasSim = _sort == SortKey.Similar;
            if (wasSim) SortBack(SimOffSort);
            _logQuery = "similar cleared";
            Log.W($"NFHub similar: cleared (chip) - {(wasSim ? $"sort back to {HeaderTitle(_sort)}" : $"sort {_sort} kept")}");   // HeaderTitle: SimOffSort's keys are all in Cols
        }

        /// Another save (ResetSession): no tab keeps the old save's target (the same Index is someone else there).
        static void ForgetSimilar()
        {
            int n = 0;
            void Clear(Filters f)
            {
                if (f == null || f.SimIdx < 0) return;
                f.SimIdx = -1; f.SimUid = 0; f.SimPos = -1; f.SimName = null;
                n++;
            }
            Clear(_playerF);
            Clear(_clubF);
            Clear(_listF);
            foreach (var t in _tabs) { Clear(t.PlayerF); Clear(t.ClubF); Clear(t.ListF); }
            _simNow = null;
            _simAll = null;
            _simBuiltIdx = -1;
            _simMissing = false;
            _simStamp++;
            if (_simStamp <= 0) _simStamp = 1;
            if (n > 0) Log.W($"NFHub similar: target cleared in {n} tab{(n == 1 ? "" : "s")} (another save)");
        }

        // ------------------------------------------------------------ the list: SIMILAR column + note

        /// The SIMILAR column shows: a target is set (players) and his list is built on the player list read now.
        static bool SimColumnOn => !_staffMode && F.SimIdx >= 0 && !_simMissing && _simNow != null && _simNow.Index == F.SimIdx;

        /// The SIMILAR header, cells and the note follow the target (players; hidden for staff). True while shown. CLUB's
        /// width and PLAYING TIME (the room SIMILAR takes on a 1,920 px screen) are SyncOptionalColumns' (0.10.28, HubRisers.cs),
        /// called after this one from RenderPage, RenderStaffPage and ShowModeSections.
        static bool SyncSimilarColumn()
        {
            bool target = !_staffMode && F.SimIdx >= 0;
            bool on = SimColumnOn;
            var d = new StyleEnum<DisplayStyle>(on ? DisplayStyle.Flex : DisplayStyle.None);
            var h = HdrCell("SIMILAR");
            if (!(h is null)) h.style.display = d;
            foreach (var r in _rows) if (!(r.Sim is null)) r.Sim.style.display = d;
            if (!(_simNote is null))
            {
                _simNote.style.display = new StyleEnum<DisplayStyle>(target ? DisplayStyle.Flex : DisplayStyle.None);
                if (target) _simNote.text = Th.G(SimilarNoteText(on));
            }
            return on;
        }

        static string SimilarNoteText(bool on)
        {
            var f = F;
            if (_simMissing) return $"{f.SimName ?? "#" + f.SimIdx} isn't in the player list read now (another save, or the list changed): remove the Like chip";
            if (!on) return $"Players most like {f.SimName ?? "#" + f.SimIdx}: waiting for the player list";
            var t = _simNow;
            var s = _simStats;
            string kept = s.Found > s.Kept ? $"the {s.Kept:N0} closest of {s.Found:N0}" : $"all {s.Found:N0} that pass the filters";
            string weights = t.Roles.Count > 0
                ? "Weighted for " + string.Join(", ", t.Roles.Select(r => RoleLabel(r.ip, r.bit) + (r.ip ? "" : " (out of possession)")))
                : $"Weighted for NFHub's {Model.GroupName(GroupOfPos(t.Pos))} key attributes";
            return $"Players most like {_simTargetName} at {MemReader.PosNames[t.Pos]} (CA {_simTargetCa}, PA {_simTargetPa}): {kept}.  ·  " +
                   "100% = the same strong and weak points; each 1-20 point apart on average takes 10% off. Level isn't in the %: see CA and PA.  ·  " +
                   weights;
        }

        static VisualElement BuildSimilarNote()
        {
            _simNote = Th.Text("", 11f, Dim);
            Ui.Margin(_simNote, 10f, 3f, 0f, 3f);
            _simNote.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.NoWrap);
            _simNote.style.overflow = new StyleEnum<Overflow>(Overflow.Hidden);
            _simNote.style.textOverflow = new StyleEnum<TextOverflow>(TextOverflow.Ellipsis);
            _simNote.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
            return _simNote;
        }

        /// RenderPage, a shown row while the SIMILAR column is on: "87%" in the tier colour of twice the number (85%+ the
        /// top step, light paper too); "–" for a score not worked out for this target.
        static void PaintSimilarCell(RowUi row, PlayerInfo p)
        {
            if (row.Sim is null) return;
            bool cur = p.SimKey == _simStamp && p.SimScore >= 0;
            int pct = cur ? Similar.Percent(p.SimScore) : -1;
            row.Sim.text = Th.G(cur ? pct + "%" : "–");
            row.Sim.style.color = new StyleColor(cur ? Th.Tier(pct * 2) : Dim);
            Th.ValueBar(row.SimBar, cur ? Math.Max(1, pct * 2) : 0);
        }
    }
}
