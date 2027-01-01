using System;
using System.Collections.Generic;
using System.Linq;

namespace FM27CAPA
{
    /// 0.10.28, saved files: the game side of SavedText.cs (format, checks, matching) and SavedStore.cs (disk). Here the
    /// live Filters meet the plain FilterRec, the picks' ids meet their names (the PlaceBook) and people meet their
    /// PersonRef. Own presets (Part B, HubMyPresets.cs) and tabs that come back (Part C, HubTabsSaved.cs) build on it.
    ///
    /// Club, league and nation ids are the save's database indexes: another save gives the same club another id (Leeds
    /// United 394 in one career, 426 in another). So a pick never goes to disk or across a save switch as a bare id: it is
    /// kept as a PlaceRef (id + code + names) and found again by name in the list read now (ResolvePending, T10). Until a
    /// list is read, refs wait in Filters.Pending and filter nothing (T12).
    static partial class Hub
    {
        // ------------------------------------------------------------ the names SavedText's checks accept

        /// The vocabulary for SavedText's value checks (T20), from the game's own tables. Plugin.Load points
        /// SavedText.VocabSource here; it is asked on the first read, on the main thread.
        internal static SavedVocab SavedWords() => new SavedVocab
        {
            Positions = MemReader.PosNames.ToArray(),
            PlayerAttrs = MemReader.AttrOrder.Concat(Personality.Names).ToArray(),   // personality keys share the player slots (0.9.22)
            StaffAttrs = Staff.Attrs.Select(a => a.Key).ToArray(),
            PersLabels = PersGroups.SelectMany(g => g.labels).ToArray(),
            StaffRoles = Enum.GetNames(typeof(Staff.Role)),
            Trains = Enum.GetNames(typeof(Staff.Train)),
            Sorts = Enum.GetNames(typeof(SortKey)),
            RolesIp = RoleData.Ip.Select(r => (r.Bit, r.Name)).ToArray(),
            RolesOop = RoleData.Oop.Select(r => (r.Bit, r.Name)).ToArray(),
        };

        // ------------------------------------------------------------ Filters <-> record

        /// The Filters of one mode (0 players, 1 staff, 2 club / nation, 3 list: ModeOf) as a plain record. forPreset (T16, D8): no
        /// name box text, no Similar players target, kind "players" or "staff"; from one-club CLUB only what its chips show
        /// (no clubs, leagues, Free agents or Too good: not applied there). A tab keeps everything; its Similar target goes
        /// by uid + fingerprint - the PersonRef the tab captured when the target was set (ADDENDUM B: like), else the
        /// target found in the list read now. Places go by name (PlaceOf); refs still waiting (Pending) are carried forward
        /// unchanged (T11), so a write before the list is read loses none.
        static FilterRec ToRec(Filters f, int mode, bool forPreset, PersonRef like = null)
        {
            string kind = mode == 1 ? "staff" : forPreset ? "players" : ModeWord(mode);   // (a kind of its own per mode: two alike would overwrite each other)
            var r = FilterRec.For(kind);
            if (f == null) return r;
            bool oneClub = forPreset && mode == 2 && !NationJob;
            if (!forPreset) r.Name = SavedText.Clean(f.Name, SavedText.NameMax);
            r.AgeMin = f.AgeMin;
            r.AgeMax = f.AgeMax;
            r.CaMin = f.CaMin;
            r.CaMax = f.CaMax;
            r.PaMin = f.PaMin;
            r.PaMax = f.PaMax;
            r.GrowthMin = f.GrowthMin;
            foreach (var id in f.Nations) r.Places.Add(PlaceOf("nation", id) ?? new PlaceRef { Kind = "nation", Id = id });
            if (!oneClub)
            {
                foreach (var id in f.Clubs) r.Places.Add(PlaceOf("club", id) ?? new PlaceRef { Kind = "club", Id = id });
                foreach (var id in f.Leagues) r.Places.Add(PlaceOf("league", id) ?? new PlaceRef { Kind = "league", Id = id });
            }
            foreach (var p in f.Pending)
                if ((!oneClub || p.Kind == "nation") && !r.Places.Any(q => q.Kind == p.Kind && q.Id == p.Id && p.Id >= 0)) r.Places.Add(p.Copy());
            r.FreeAgents = !oneClub && f.FreeAgents;
            r.LoanListed = f.LoanListed;
            r.TransferListed = f.TransferListed;
            r.Loans = f.Loans;
            r.Newgens = f.Newgens;
            r.TooGood = !oneClub && f.TooGood;
            r.Intake = f.Intake;   // 0.10.28: New youth (CLUB too: the club's own)
            r.RolePhase = f.RolePhase;
            r.RoleBit = f.RoleBit;
            r.RoleMin = f.RoleMin;
            r.RoleName = f.RolePhase >= 0 ? RoleNameOf(f.RolePhase == 0, f.RoleBit) : null;   // a hint: checked against this FM's tables on read
            r.ChangeDir = f.ChangeDir;
            r.ChangeMin = f.ChangeMin;
            r.Pers.AddRange(f.PersLabels.OrderBy(x => x, StringComparer.Ordinal));
            for (int i = 0; i < f.Pos.Length && i < MemReader.PosNames.Length; i++) if (f.Pos[i]) r.Pos.Add(MemReader.PosNames[i]);
            r.PosMin = f.PosMin;
            r.Foot = f.Foot;
            r.UnderMin = f.UnderMin;
            r.ContractMonths = f.ContractMonths;
            for (int j = 0; j < AttrSlots; j++)
            {
                r.AttrKey[j] = f.AttrKey[j];
                r.AttrMin[j] = f.AttrMin[j];
                r.AttrPa[j] = f.AttrPa[j] && Model.Grows(f.AttrKey[j]);   // 1.0.1
                r.StaffAttrKey[j] = f.StaffAttrKey[j];
                r.StaffAttrMin[j] = f.StaffAttrMin[j];
            }
            r.StaffRole = f.Role.ToString();   // by name (Staff.Role is implicitly numbered)
            r.JobMatch = f.JobMatch;
            r.Train = f.Train.ToString();
            r.TrainMinHalves = f.TrainMinHalves;
            // Similar players: never in a preset (the target belongs to one save); a tab's by uid + fingerprint, uid 0 never
            if (!forPreset && mode != 1 && f.SimIdx >= 0 && f.SimUid > 0)
            {
                var t = like;
                if (t == null && MemReader.ByIndex(f.SimIdx) is PlayerInfo p && p.Uid == f.SimUid) t = PersonOf(p);
                if (t != null && t.Uid == f.SimUid) { r.Like = t.Copy(); r.LikePos = f.SimPos; }
            }
            SavedText.Normalize(r);
            return r;
        }

        /// A record into a fresh Filters of mode (0 players, 1 staff, 2 club, 3 list): the mode's defaults (staff ages up to 90),
        /// every value checked again (a record needn't come from SavedText.ReadFilters), attribute slots in their slot
        /// numbers (FilterSig compares slot by slot), enums by name. Places become Pending refs and are found by name in the
        /// list read now (ResolvePending), else they wait for it. The Similar target is never set here: Part C finds rec.Like
        /// (uid + fingerprint) once the list is read. dropped: what was left out, in simple words. Always a new object, never
        /// shared with a preset or a tab (editing it must not edit them).
        static Filters FromRec(FilterRec r, int mode, out List<string> dropped)
        {
            dropped = new List<string>();
            int top = mode == 1 ? 90 : 45;
            var f = new Filters { AgeMax = top };
            if (r == null) return f;
            f.Name = SavedText.Clean(r.Name, SavedText.NameMax);
            // ages: "no age filter" stays none across kinds (a players record ends at 45, staff ones at 90)
            int rTop = SavedText.AgeTop(r.Kind);
            f.AgeMin = Math.Max(14, Math.Min(top, r.AgeMin));
            f.AgeMax = r.AgeMax >= rTop ? top : Math.Max(14, Math.Min(top, r.AgeMax));
            f.CaMin = Math.Max(1, Math.Min(200, r.CaMin));
            f.CaMax = Math.Max(1, Math.Min(200, r.CaMax));
            f.PaMin = Math.Max(1, Math.Min(200, r.PaMin));
            f.PaMax = Math.Max(1, Math.Min(200, r.PaMax));
            // 1.0.1 (S10): a pair saved the wrong way round (minimum over maximum: nobody matches) is put in order
            if (f.AgeMin > f.AgeMax) (f.AgeMin, f.AgeMax) = (f.AgeMax, f.AgeMin);
            if (f.CaMin > f.CaMax) (f.CaMin, f.CaMax) = (f.CaMax, f.CaMin);
            if (f.PaMin > f.PaMax) (f.PaMin, f.PaMax) = (f.PaMax, f.PaMin);
            f.GrowthMin = Math.Max(0, Math.Min(100, r.GrowthMin));
            f.FreeAgents = r.FreeAgents;
            f.LoanListed = r.LoanListed && !r.FreeAgents;
            f.TransferListed = r.TransferListed && !r.FreeAgents;
            f.Loans = r.Loans >= 0 && r.Loans <= 2 && !(r.FreeAgents && r.Loans == 1) ? r.Loans : 0;
            f.Newgens = r.Newgens;
            f.TooGood = r.TooGood && !r.FreeAgents;
            f.Intake = r.Intake;
            // the role only while this FM has that bit (bits follow game_plugin.dll; SavedText.ReadFilters checked its name)
            if (r.RolePhase == 0 || r.RolePhase == 1)
            {
                if ((r.RolePhase == 0 ? RoleData.Ip : RoleData.Oop).Any(x => x.Bit == r.RoleBit))
                {
                    f.RolePhase = r.RolePhase;
                    f.RoleBit = r.RoleBit;
                    f.RoleMin = Array.IndexOf(RoleMins, r.RoleMin) >= 0 ? r.RoleMin : 0;
                }
                else dropped.Add($"role '{r.RoleName ?? r.RoleBit.ToString(System.Globalization.CultureInfo.InvariantCulture)}' (not a role of this FM)");
            }
            f.ChangeDir = r.ChangeDir >= 0 && r.ChangeDir <= 3 ? r.ChangeDir : 0;
            f.ChangeMin = f.ChangeDir == 0 ? 1 : Math.Max(1, Math.Min(50, r.ChangeMin));
            var labels = new HashSet<string>(PersGroups.SelectMany(g => g.labels));
            foreach (var l in r.Pers)
                if (labels.Contains(l)) f.PersLabels.Add(l);
                else dropped.Add($"personality '{l}' (unknown)");
            foreach (var pn in r.Pos)
            {
                int i = Array.IndexOf(MemReader.PosNames, pn);
                if (i >= 0 && i < f.Pos.Length) f.Pos[i] = true;
                else dropped.Add($"position '{pn}' (unknown)");
            }
            f.PosMin = r.PosMin == 10 || r.PosMin == 15 || r.PosMin == 18 ? r.PosMin : 15;
            f.Foot = r.Foot >= 0 && r.Foot <= 3 ? r.Foot : 0;   // FootNames[f.Foot] runs on every chip rebuild
            f.UnderMin = Math.Max(0, Math.Min(100, r.UnderMin));
            f.ContractMonths = Array.IndexOf(ContractChoices, r.ContractMonths) >= 0 ? r.ContractMonths : 0;
            for (int j = 0; j < AttrSlots; j++)
            {
                string k = r.AttrKey[j];
                if (k != null && r.AttrMin[j] > 0 && (MemReader.AttrIndex.ContainsKey(k) || PersIndex(k) >= 0) && Array.IndexOf(f.AttrKey, k) < 0)
                {
                    f.AttrKey[j] = k;
                    f.AttrMin[j] = Math.Max(1, Math.Min(20, r.AttrMin[j]));
                    f.AttrPa[j] = r.AttrPa[j] && Model.Grows(k);   // 1.0.1: one that doesn't grow has no "at PA"
                }
                else if (k != null) dropped.Add($"attribute '{k}' (unknown)");
                // Staff.ByKey[key] runs on every staff query: an unknown key there would stop the list (HubStaff.cs:54)
                string s = r.StaffAttrKey[j];
                if (s != null && r.StaffAttrMin[j] > 0 && Staff.ByKey.ContainsKey(s) && Array.IndexOf(f.StaffAttrKey, s) < 0)
                {
                    f.StaffAttrKey[j] = s;
                    f.StaffAttrMin[j] = Math.Max(1, Math.Min(20, r.StaffAttrMin[j]));
                }
                else if (s != null) dropped.Add($"staff attribute '{s}' (unknown)");
            }
            if (EnumByName(r.StaffRole, out Staff.Role role)) f.Role = role;
            else dropped.Add($"job '{r.StaffRole}' (unknown)");
            f.JobMatch = r.JobMatch;
            if (EnumByName(r.Train, out Staff.Train train)) f.Train = train;   // an undefined one would break the job sort's title
            else dropped.Add($"training category '{r.Train}' (unknown)");
            f.TrainMinHalves = f.Train == Staff.Train.None ? 0 : Math.Max(0, Math.Min(10, r.TrainMinHalves));
            // Similar players: none until Part C finds rec.Like by uid + fingerprint in the list read now (ADDENDUM B)
            f.SimIdx = -1;
            f.SimUid = 0;
            f.SimPos = -1;
            f.SimName = null;
            // places: never a bare id from a file; by name in the list read now, else they wait for it (T12)
            f.Nations.Clear();
            f.Clubs.Clear();
            f.Leagues.Clear();
            foreach (var p in r.Places) if (p != null) f.Pending.Add(p.Copy());
            ResolvePending(f, dropped);
            return f;
        }

        /// An enum by its name only (Enum.TryParse takes "3" too: a hand-edited or old number would map by ordinal).
        static bool EnumByName<T>(string s, out T v) where T : struct, Enum
        {
            v = default;
            if (string.IsNullOrEmpty(s) || !char.IsLetter(s[0])) return false;
            return Enum.TryParse(s, false, out v) && Enum.IsDefined(typeof(T), v);
        }

        /// A deep copy (the readonly sets and arrays filled in place): a preset or a tab applied from disk must never share
        /// its objects with the live filters.
        static Filters CopyFilters(Filters f)
        {
            var c = new Filters();
            if (f == null) return c;
            c.Name = f.Name;
            c.AgeMin = f.AgeMin;
            c.AgeMax = f.AgeMax;
            c.CaMin = f.CaMin;
            c.CaMax = f.CaMax;
            c.PaMin = f.PaMin;
            c.PaMax = f.PaMax;
            c.GrowthMin = f.GrowthMin;
            c.Nations.UnionWith(f.Nations);
            c.Clubs.UnionWith(f.Clubs);
            c.Leagues.UnionWith(f.Leagues);
            c.FreeAgents = f.FreeAgents;
            c.LoanListed = f.LoanListed;
            c.TransferListed = f.TransferListed;
            c.Loans = f.Loans;
            c.Newgens = f.Newgens;
            c.TooGood = f.TooGood;
            c.Intake = f.Intake;
            c.RolePhase = f.RolePhase;
            c.RoleBit = f.RoleBit;
            c.RoleMin = f.RoleMin;
            c.SimIdx = f.SimIdx;
            c.SimUid = f.SimUid;
            c.SimPos = f.SimPos;
            c.SimName = f.SimName;
            c.ChangeDir = f.ChangeDir;
            c.ChangeMin = f.ChangeMin;
            c.PersLabels.UnionWith(f.PersLabels);
            Array.Copy(f.Pos, c.Pos, Math.Min(f.Pos.Length, c.Pos.Length));
            c.PosMin = f.PosMin;
            c.Foot = f.Foot;
            c.UnderMin = f.UnderMin;
            c.ContractMonths = f.ContractMonths;
            Array.Copy(f.AttrKey, c.AttrKey, AttrSlots);
            Array.Copy(f.AttrMin, c.AttrMin, AttrSlots);
            Array.Copy(f.AttrPa, c.AttrPa, AttrSlots);
            Array.Copy(f.StaffAttrKey, c.StaffAttrKey, AttrSlots);
            Array.Copy(f.StaffAttrMin, c.StaffAttrMin, AttrSlots);
            c.Role = f.Role;
            c.JobMatch = f.JobMatch;
            c.Train = f.Train;
            c.TrainMinHalves = f.TrainMinHalves;
            foreach (var p in f.Pending) c.Pending.Add(p.Copy());
            c.PlaceNote = f.PlaceNote;
            return c;
        }

        // ------------------------------------------------------------ places: the PlaceBook (T11) and the resolver (T10)

        /// (kind, id) -> reference, for the save whose list is published: filled whenever a list is there (NotePlaces on
        /// every Requery with a list, Part C; PlaceOf; ResolvePending), read when it isn't (main menu, a re-read, right after
        /// a save switch: the old save's names are gone then, design 1.6). Cleared only after ResetSession turned the old
        /// save's ids into Pending refs (PlacesToPending, D10).
        static readonly Dictionary<(string kind, int id), PlaceRef> _placeBook = new();
        static int _savedLogs;

        /// The reference of a nation / club / league id of the save whose list is published: from the list read now (and
        /// noted in the book), else the book; null when neither knows it.
        static PlaceRef PlaceOf(string kind, int id)
        {
            var live = LivePlace(kind, id);
            if (live != null) { _placeBook[(kind, id)] = live; return live.Copy(); }
            return _placeBook.TryGetValue((kind, id), out var p) ? p.Copy() : null;
        }

        /// The item as the list read now has it (null: no list, or not in it).
        static PlaceRef LivePlace(string kind, int id)
        {
            switch (kind)
            {
                case "nation":
                {
                    var n = MemReader.NationById(id);
                    return n == null ? null : new PlaceRef { Kind = kind, Id = id, Code = n.Code ?? "", Name = n.Name ?? "" };
                }
                case "club":
                {
                    var c = MemReader.ClubById(id);
                    return c == null ? null : new PlaceRef { Kind = kind, Id = id, Code = MemReader.NationById(c.Country)?.Code ?? "", Short = c.Short ?? "", Name = c.Name ?? "" };
                }
                case "league":
                {
                    var l = MemReader.LeagueById(id);
                    return l == null ? null : new PlaceRef { Kind = kind, Id = id, Code = MemReader.NationById(l.Nation)?.Code ?? "", Short = l.Short ?? "", Name = l.Name ?? "" };
                }
            }
            return null;
        }

        /// The PlaceBook fill: every nation / club / league id of f that the list read now knows -> its reference. Part C
        /// calls it on every Requery with a list, over the live Filters and every tab's (a tab never queried since the last
        /// list would otherwise have no names at a save switch).
        static void NotePlaces(Filters f)
        {
            if (f == null || MemReader.All == null) return;
            foreach (var id in f.Nations) PlaceOf("nation", id);
            foreach (var id in f.Clubs) PlaceOf("club", id);
            foreach (var id in f.Leagues) PlaceOf("league", id);
        }

        /// D10 (Part C, in ResetSession, for the live Filters and every tab's, BEFORE ForgetPlaceBook): every nation / club /
        /// league id becomes a Pending reference from the PlaceBook (never a live lookup: the old list is gone then) and the
        /// id sets are emptied, so no id of the old save ever filters the new save's list. An id the book doesn't know is
        /// dropped and said in log. Returns how many became Pending.
        static int PlacesToPending(Filters f, List<string> log)
        {
            if (f == null) return 0;
            int moved = 0;
            Move("nation", f.Nations);
            Move("club", f.Clubs);
            Move("league", f.Leagues);
            return moved;

            void Move(string kind, HashSet<int> ids)
            {
                foreach (var id in ids)
                {
                    if (!_placeBook.TryGetValue((kind, id), out var p)) { log?.Add($"{kind} #{id} (its name wasn't known)"); continue; }
                    if (!f.Pending.Any(q => q.Kind == kind && q.Id == id)) { f.Pending.Add(p.Copy()); moved++; }
                }
                ids.Clear();
            }
        }

        /// After PlacesToPending ran over every Filters at a save switch: the old save's names go.
        static void ForgetPlaceBook()
        {
            _placeBook.Clear();
            _liveVer = -1;
        }

        static int _liveVer = -1;
        static List<(int id, string code, string shortName, string name)> _liveNations = new(), _liveClubs = new(), _liveLeagues = new();

        /// The list read now as SavedText.ResolvePlace's tuples, names folded once per list (7,000+ clubs).
        static void LiveTuples()
        {
            int v = MemReader.IndexVersion;
            if (v == _liveVer && v != 0) return;
            _liveVer = v;
            string Code(int nation) => MemReader.NationById(nation)?.Code ?? "";
            _liveNations = (MemReader.Nations ?? Array.Empty<NationInfo>()).Where(n => n != null)
                .Select(n => (n.Id, n.Code ?? "", "", MemReader.FoldText(n.Name))).ToList();
            _liveClubs = (MemReader.Clubs ?? Array.Empty<ClubInfo>()).Where(c => c != null)
                .Select(c => (c.Id, Code(c.Country), MemReader.FoldText(c.Short), MemReader.FoldText(c.Name))).ToList();
            _liveLeagues = (MemReader.Leagues ?? Array.Empty<LeagueInfo>()).Where(l => l != null)
                .Select(l => (l.Id, Code(l.Nation), MemReader.FoldText(l.Short), MemReader.FoldText(l.Name))).ToList();
        }

        /// T10: f's Pending refs found in the list read now (SavedText.ResolvePlace: the id when its name matches, else a
        /// single match by name; never the bare id). Found -> its id in Nations / Clubs / Leagues; not found -> left out
        /// (said in log and capa.log, and in f.PlaceNote, the D11 note). Without a list nothing happens: the refs wait (T12).
        /// A ref left out here stays in its preset's file: a reduced preset is never written back.
        static void ResolvePending(Filters f, List<string> log)
        {
            if (f == null || f.Pending.Count == 0) return;
            if (MemReader.All == null || MemReader.Nations == null || MemReader.Clubs == null || MemReader.Leagues == null) return;
            LiveTuples();
            var lost = new List<PlaceRef>();
            var twice = new List<(PlaceRef r, string n)>();   // review R5-2: left out because its name matched more than one (n of them)
            foreach (var r in f.Pending)
            {
                var live = r.Kind == "nation" ? _liveNations : r.Kind == "club" ? _liveClubs : r.Kind == "league" ? _liveLeagues : null;
                string how = "not in this list";
                int id = live == null ? -1 : SavedText.ResolvePlace(r, live, MemReader.FoldText, out how, true);
                if (id >= 0)
                {
                    (r.Kind == "nation" ? f.Nations : r.Kind == "club" ? f.Clubs : f.Leagues).Add(id);
                    var now = LivePlace(r.Kind, id);
                    if (now != null) _placeBook[(r.Kind, id)] = now;
                    if (how != "id") SavedLog($"{r.Kind} '{r.Label}' ({(r.Id >= 0 ? $"id {r.Id}" : "no id")} in the file) is id {id} in this save - found by name");
                    continue;
                }
                bool many = how.EndsWith(" matches", StringComparison.Ordinal);
                if (many) twice.Add((r, how.Substring(0, how.Length - 8)));   // review R5-2: it is in this save, more than once
                else lost.Add(r);
                string why = many ? $"matches {how.Substring(0, how.Length - 8)} {r.Kind}s"
                    : how == "no name to check" ? "has no name to check it by" : "isn't in this save's list";
                SavedLog($"{r.Kind} '{r.Label}' {why} - left out");
                log?.Add($"{r.Kind} '{r.Label}' ({why})");
            }
            f.Pending.Clear();
            f.PlaceNote = lost.Count == 0 && twice.Count == 0 ? null : PlaceNoteText(f, lost, twice);
        }

        /// D11: "Leeds United isn't in this save - shown without its club filter" (every pick of that kind gone: the filter
        /// isn't applied, the list widens) / "... - left out of the club filter" (some remain). review R5-2: a pick whose name
        /// matched more than one is in this save: "Rangers matches 2 clubs in this save - shown without its club filter; pick
        /// it again".
        static string PlaceNoteText(Filters f, List<PlaceRef> lost, List<(PlaceRef r, string n)> twice = null)
        {
            var parts = new List<string>();
            foreach (var kind in new[] { "club", "league", "nation" })
            {
                bool none = (kind == "club" ? f.Clubs : kind == "league" ? f.Leagues : f.Nations).Count == 0;
                var names = lost.Where(p => p.Kind == kind).Select(p => p.Label).Distinct().ToList();
                if (names.Count > 0)
                {
                    string who = names.Count == 1 ? names[0] : names.Count == 2 ? names[0] + " and " + names[1] : $"{names[0]}, {names[1]} and {names.Count - 2} more";
                    parts.Add($"{who} {(names.Count == 1 ? "isn't" : "aren't")} in this save - " +
                              (none ? $"shown without {(names.Count == 1 ? "its" : "their")} {kind} filter" : $"left out of the {kind} filter"));
                }
                // review R5-2: the ambiguous ones apart, with words that don't say the place is missing
                var many = (twice ?? new List<(PlaceRef r, string n)>()).Where(x => x.r.Kind == kind).GroupBy(x => x.r.Label).Select(g => g.First()).ToList();
                if (many.Count == 1)
                    parts.Add($"{many[0].r.Label} matches {many[0].n} {kind}s in this save - " +
                              (none ? $"shown without its {kind} filter" : $"left out of the {kind} filter") + "; pick it again");
                else if (many.Count > 1)
                {
                    string who = many.Count == 2 ? many[0].r.Label + " and " + many[1].r.Label : $"{many[0].r.Label}, {many[1].r.Label} and {many.Count - 2} more";
                    parts.Add($"{who} each match more than one {kind} in this save - " +
                              (none ? $"shown without their {kind} filter" : $"left out of the {kind} filter") + "; pick them again");
                }
            }
            return string.Join("; ", parts);
        }

        static void SavedLog(string s) { if (++_savedLogs <= 100) Log.W("NFHub saved: " + s); }

        // ------------------------------------------------------------ people (T13; ADDENDUM B: captured when set, never at write time)

        /// The lasting reference of a player: uid + fingerprint + birth date + newgen flag, Index as a hint. Null for uid 0
        /// (it can't be checked: SamePerson treats 0 as anyone).
        static PersonRef PersonOf(PlayerInfo p)
        {
            if (p == null || p.Uid <= 0) return null;
            int y = p.Rec?.DobYear ?? 0, d = p.Rec?.DobDay ?? 0;
            return new PersonRef { Uid = p.Uid, Hash = SavedText.PersonHash(p.First, p.Last, y, d), DobYear = y, DobDay = d, Newgen = p.Newgen, Staff = false, IndexHint = p.Index };
        }

        /// The same for a staff member (no newgen flag for staff).
        static PersonRef PersonOf(StaffInfo s)
        {
            if (s == null || s.Uid <= 0) return null;
            int y = s.Rec?.DobYear ?? 0, d = s.Rec?.DobDay ?? 0;
            return new PersonRef { Uid = s.Uid, Hash = SavedText.PersonHash(s.First, s.Last, y, d), DobYear = y, DobDay = d, Newgen = false, Staff = true, IndexHint = s.Index };
        }

        /// Is p the saved person (SavedText.PersonMatches)? A player ref never matches a staff member and the other way round.
        /// The duplicated-uid refusal is the lookup's (MemReader.ByUid / StaffByUid, Part C).
        static bool PersonIs(PersonRef r, PlayerInfo p) =>
            r != null && !r.Staff && p != null && SavedText.PersonMatches(r, p.Uid, p.First, p.Last, p.Rec?.DobYear ?? 0, p.Rec?.DobDay ?? 0, p.Newgen);

        static bool PersonIs(PersonRef r, StaffInfo s) =>
            r != null && r.Staff && s != null && SavedText.PersonMatches(r, s.Uid, s.First, s.Last, s.Rec?.DobYear ?? 0, s.Rec?.DobDay ?? 0, false);

        // ------------------------------------------------------------ hooks: Part B (HubMyPresets.cs) implements, Part C calls
        // An unimplemented partial void call compiles to nothing, so Part B and Part C each build alone.

        /// Part B: true while the own-preset name box has the focus (FilterPanelOpen && HasFocus(_myName)). Part C: called in
        /// UpdateTyping, OR-ed into the typing guard, so FM's shortcuts pause while a preset name is typed.
        static partial void MyPresetBoxFocused(ref bool focused);

        /// Part B: the save strip's keys - Esc while the strip is open closes the strip only (escTaken = true; decided by
        /// "strip open", not by focus: the 0.10.21 trap), Enter while its box has the focus saves 2 frames later. Part C:
        /// called in Hub.Tick right after NumBoxTick, with `else if (escTaken) { }` before the FILTERS step of the Esc ladder.
        static partial void MyPresetKeys(bool enter, bool esc, ref bool escTaken);

        /// Part B: the name of the own preset whose filters are f now (for the tab's title), left unchanged when none.
        /// Part C: called first in ListTitle, before the built-in presets.
        static partial void MyPresetTitle(Filters f, bool staff, ref string title);

        /// Part B: another save - own presets' lit signatures are worked out again on its first list (their places resolve
        /// to other ids). Part C: called in ResetSession.
        static partial void MyPresetsSessionReset();
    }
}
