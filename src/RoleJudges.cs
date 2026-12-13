using System;
using System.Collections.Generic;

namespace FM27CAPA
{
    /// 0.10.26: who judges each player for FM's role numbers, and the manager's play style - read-only, FM's 9 Dec 2026
    /// build (402,440,192: read from game_plugin.dll on disk and checked in a live save on 13 Dec 2026, where with these
    /// 6,408 of 6,409 of FM's own role numbers matched, against 5,761 without).
    ///  - The manager's own players (playing for his club or contracted to it): the staff member with club
    ///    responsibility 0xA2 (0x11EC6D0) - the one set in the club's responsibility table, else the first team's
    ///    assistant manager with the best judging (Judging Player Ability + Potential + Staff Ability, each 1-20).
    ///  - Other clubs' players he has no scouting record of: that assistant manager (0.10.27). FM's player-page role
    ///    table (0x31ACF90, behind PositionalAbilitiesRoleTable) asks 0x1279450(team, 4) = 0x1279A00 for them, not the
    ///    0xA2 holder (only FM's tactics cells, IpRoleRow 0x31ADF70, fall back to him). Seen in a save whose 0xA2 holder
    ///    was a goalkeeping coach: 326 of 326 of those rows with the assistant manager and play style, 269 without.
    ///  - Other players: the staff member on the manager's first scouting record of him who works at the club (records
    ///    behind the manager [+0x110, +0x118): record +0 the player, +8 the staff member; 0xF9FFE0 / 0x16B7550).
    ///  - A judge's ability: Judging Player Ability (staff P-0xD4, 1-100) the way FM turns it into 1-20.
    ///  - The play-style term (RoleModel.Style, from day 300 of the save): the manager's style group (0x39D1910) and the
    ///    term from the club's first-team reputation (team +0xA8).
    static partial class MemReader
    {
        const int OffJob = 0xA8;   // person: his job object (team +0x10, job type +0x26)
        const int JobAssistant = 0x14, JobGkCoach = 0x22;   // job type & 0xFE

        sealed class RoleJudge
        {
            public long Team, Club, Human, HumanP, RecBeg, RecEnd;
            public int ClubId = -1, Day = -1, Year = -1, Version;
            public int OwnJ = 20, LastScan = -1000000;   // LastScan: FM day (year*366+day) of the last full staff scan
            public bool OwnNoStyle, OwnRetry; public string OwnText = "";
            /// the first team's assistant manager's judging (FM's judge of other clubs' unscouted players); -1: none
            public int AmJ = -1; public string AmText = "";
            public int StyleSet = -1, StyleTeam; public string StyleText = "";
            /// player person part -> his judge; replaced whole (never changed once published), so a reader holds one
            public volatile Dictionary<long, (int j, bool noStyle)> Rec = new();
            public int Records, Stubs, Unresolved, Elsewhere, Linked, HumanRecs;
            public string Problem;
        }
        static RoleJudge _judge;
        static int _judgeLogs;
        static readonly object _judgeLock = new object();

        /// FM's 1-20 from a 1-100 judging attribute (0x1028D60: (x * 0x6667 + 0xCCCE) >> 17, at least 1).
        static int JudgeOf(int raw) => Math.Max(1, (raw * 0x6667 + 0xCCCE) >> 17);

        /// 0x39D1910's table: FM's style value (0-9) -> the style group RoleModel.Style uses.
        static readonly int[] StyleGroupOf = { 0, 1, 0, 0, 1, 3, 2, 3, 2, 2 };
        static readonly string[] StyleGroupText = { "Passing, Composure, First Touch, Technique", "Work Rate, Pace, Strength, Stamina, Aggression",
                                                    "Teamwork, Decisions, Versatility, Concentration", "Strength, Jumping Reach, Heading, Bravery" };

        /// The judges of the manager's club team (ft: its first team, club, clubId: ClubInfo.Id) into the Save; text for
        /// capa.log ("" on a build without known judges). Read again on a new FM day; the scouting records also whenever
        /// FM's list of them moved, and the own players' judge as soon as NFHub's staff list is there.
        static string SetJudges(RoleModel.Save s, long ft, long club, int clubId)
        {
            var a = Addrs;
            if (a == null || !a.Judges) return "";
            if (ft == 0 || club == 0) { s.StyleOn = false; return ""; }
            lock (_judgeLock)
            {
                try
                {
                    var j = _judge;
                    int ver = IndexVersion;   // a new save or NFHub's re-read of the database: read everything again
                    if (j == null || j.Team != ft || j.Club != club || j.Version != ver) j = _judge = new RoleJudge { Team = ft, Club = club, ClubId = clubId, Version = ver };
                    bool newDay = j.Day != s.Day || j.Year != s.Year, log = newDay;
                    if (newDay)
                    {
                        j.Day = s.Day; j.Year = s.Year;
                        j.Problem = null;
                        j.Human = ReadI64(ft + 0x80);
                        j.HumanP = j.Human > 0x10000 ? PersonPart(j.Human) : 0;
                        if (j.HumanP == 0) j.Problem = "the team has no manager";
                        if (j.Problem == null) j.StyleSet = ReadStyleGroup(j.Human, out j.StyleText);
                        var tb = new byte[2];
                        j.StyleTeam = Read(ft + 0xA8, tb, 2) ? RoleModel.StyleTeamTerm(BitConverter.ToInt16(tb, 0)) : 0;
                    }
                    if (j.Problem == null && (newDay || j.OwnRetry))
                    {
                        bool wasRetry = j.OwnRetry;
                        ReadOwnJudge(j);
                        if (wasRetry && !j.OwnRetry) log = true;
                    }
                    if (j.Problem == null) ReadRecords(j, newDay);
                    // s.Judge stays 20: each player's judge comes with his reputation (FillRolePlayer) - a Player without
                    // them (reputation 0) must not be pulled towards 0
                    s.StyleSet = j.StyleSet;
                    s.StyleTeam = j.StyleTeam;
                    s.JudgeTeam = j.Problem == null ? ft : 0;
                    if (j.Problem != null)
                    {
                        s.StyleOn = false;
                        if (newDay && _judgeLogs++ < 5) Log.W($"NFHub role model: FM's judges not read ({j.Problem}): judge 20 and no play style, as before 0.10.26");
                        return $", judges not read ({j.Problem})";
                    }
                    string text = $", judge of own players {j.OwnText}, {j.Rec.Count:N0} scouted players judged by their scout, other clubs' unscouted players by {j.AmText}, style group {(j.StyleSet >= 0 ? j.StyleSet.ToString() : "none")} ({j.StyleText}), club term {j.StyleTeam}";
                    if (log && _judgeLogs++ < 20)
                        Log.W($"NFHub role model, FM's judges: {text.Substring(2)} ({j.Records:N0} scouting records{(j.Elsewhere > 0 ? $", {j.Elsewhere:N0} by staff of other clubs (left out, as FM)" : "")}{(j.Stubs > 0 ? $", {j.Stubs:N0} not yet resolved by FM ({j.Unresolved:N0} of them not found by NFHub)" : "")}{(j.Linked > 0 ? $", {j.Linked:N0} players judged by staff of a linked club (FM measures their play style by that club; NFHub by yours)" : "")}{(j.HumanRecs > 0 ? $", {j.HumanRecs:N0} by you" : "")})");
                    return text;
                }
                catch (Exception e)
                {
                    if (_judgeLogs++ < 5) Log.W($"NFHub role model: FM's judges not read ({e.GetType().Name}): judge 20 and no play style, as before 0.10.26");
                    s.StyleOn = false; s.JudgeTeam = 0;
                    return "";
                }
            }
        }

        /// A person object's person part (P: index +8, id +0xC) from its start (the human manager H: through its
        /// virtual-base table, +0x440 on FM's 9 Dec 2026 build). 0: not readable.
        static long PersonPart(long obj)
        {
            var vb = new byte[8];
            long vbp = ReadI64(obj);
            if (vbp <= 0x10000 || !Read(vbp, vb, 8)) return 0;
            int off = BitConverter.ToInt32(vb, 4);
            return off > 0 && off < 0x2000 ? obj + off : 0;
        }

        /// The holder of responsibility 0xA2 (StaffResp 0x11EC6D0 -> 0x3441ED0): the first entry of the club's
        /// responsibility table for it ([[club+0xB0]+0x48] -> {begin, end} of pointers to {u32 person, u8 responsibility
        /// +4, u8 team key +5, u8 +9: 1 = the person is a person index, else his id}; 0xA2 is a club-wide responsibility
        /// (0x3437F50, its table at 0x50C0184), so FM looks for team key 0xFF - checked in the 13 Dec save, where the
        /// entry names the assistant manager) when FM finds that person, else the first team's assistant manager (job 20/21) with the best judging (Judging Player Ability +
        /// Potential + Staff Ability, 1-20 each; 0x1279A00). Neither: judge 20 (FM goes on through other jobs NFHub
        /// doesn't follow, said in capa.log). OwnRetry: NFHub's staff list wasn't there yet.
        static void ReadOwnJudge(RoleJudge j)
        {
            j.OwnJ = 20; j.OwnNoStyle = false; j.OwnRetry = false; j.OwnText = "none found (no assistant manager: judge 20)";
            j.AmJ = -1; j.AmText = "the club's judge (no assistant manager)";
            var staff = Staff;
            if (staff == null || staff.Length == 0) { j.OwnRetry = true; j.OwnText = "not known yet (judge 20 until NFHub's staff list is read)"; j.AmText = "not known yet"; return; }
            var b = new byte[0x30];
            // the first team's assistant manager: the default below, and FM's judge of other clubs' unscouted players
            var am = BestAssistant(j, staff, b, true);
            int today = j.Year * 366 + j.Day;
            if (am == null && today - j.LastScan >= 7)
            {
                // NFHub's staff list keeps the jobs of when it was read (a new month at most): someone FM made assistant
                // manager since isn't in it under that job - look at every staff member's job as it is now (at most once
                // an FM week); the jobs read go back into the list, so the next days find him the fast way
                j.LastScan = today;
                am = BestAssistant(j, staff, b, false);
            }
            if (am != null && Read(am.Ptr - 0xD4, b, 1)) { j.AmJ = JudgeOf(b[0]); j.AmText = $"the assistant manager {am.Name} (judging {j.AmJ})"; }
            const int ClubWide = 0xFF;
            string note = Read(j.Club + 0xBA, b, 1) && b[0] != 0 ? $"; club flag +0xBA {b[0]} (FM may take another path here)" : "";
            long tbl = ReadI64(ReadI64(j.Club + 0xB0) + 0x48);
            if (tbl > 0x10000)
            {
                long beg = ReadI64(tbl), end = ReadI64(tbl + 8);
                if (beg > 0x10000 && end >= beg && end - beg <= 0x8000)
                    for (long e = beg; e < end; e += 8)
                    {
                        if (!Read(ReadI64(e), b, 10) || b[4] != 0xA2 || b[5] != ClubWide) continue;
                        int id = BitConverter.ToInt32(b, 0);
                        bool byIndex = b[9] == 1;
                        if (HolderFromTable(j, id, byIndex, staff)) return;
                        note += $"; the club's responsibilities name person {(byIndex ? "index" : "id")} {id}, not found";
                        break;   // FM: the first entry decides; not found -> the default below
                    }
            }
            if (am == null) { j.OwnText += note; return; }
            SetOwn(j, am, "assistant manager" + note);
        }

        /// The first team's assistant manager (job 20/21 there now) with the best J(JPA)+J(JPP)+J(JSA); listed: only
        /// those NFHub's staff list has in that job (fast), else all staff (about 150,000 small reads), whose jobs as
        /// read then replace the list's (main thread; only the role judges use them).
        static StaffInfo BestAssistant(RoleJudge j, StaffInfo[] staff, byte[] b, bool listed)
        {
            StaffInfo holder = null;
            int best = -1;
            var k = new byte[0x17];
            foreach (var x in staff)
            {
                if (listed && (x.JobTeam != j.Team || (x.JobType & 0xFE) != JobAssistant)) continue;
                long job = ReadI64(x.Ptr + OffJob);   // his job now
                if (job <= 0x10000 || !Read(job, b, 0x28)) { if (!listed) { x.JobTeam = 0; x.JobType = 0; } continue; }
                if (!listed) { x.JobTeam = BitConverter.ToInt64(b, 0x10); x.JobType = b[0x26]; }   // the list learns his job now
                if (BitConverter.ToInt64(b, 0x10) != j.Team || (b[0x26] & 0xFE) != JobAssistant) continue;
                if (!Read(x.Ptr - 0xD4, k, k.Length)) continue;
                int sum = JudgeOf(k[0]) + JudgeOf(k[1]) + JudgeOf(k[0x16]);   // P-0xD4 JPA, P-0xD3 JPP, P-0xBE JSA
                if (sum > best) { best = sum; holder = x; }
            }
            return holder;
        }

        static bool HolderFromTable(RoleJudge j, int id, bool byIndex, StaffInfo[] staff)
        {
            var hb = new byte[8];
            if (j.HumanP > 0x10000 && Read(j.HumanP + 8, hb, 8) && (byIndex ? BitConverter.ToInt32(hb, 0) : BitConverter.ToInt32(hb, 4)) == id)
            {
                // the manager himself: his judging is in his human part (H+0x2C, FM's vfunc 0x660 = person - 0x440)
                var one = new byte[1];
                if (!Read(j.Human + 0x2C, one, 1)) return false;
                j.OwnJ = JudgeOf(one[0]);
                j.OwnText = $"the manager (set in the club's responsibilities, judging {j.OwnJ})";
                return true;
            }
            StaffInfo holder = byIndex ? StaffByIndex(id) : null;
            if (!byIndex) foreach (var x in staff) if (x.Uid == id) { holder = x; break; }
            if (holder == null) return false;
            SetOwn(j, holder, "set in the club's responsibilities");
            return true;
        }

        static void SetOwn(RoleJudge j, StaffInfo holder, string how)
        {
            var b = new byte[0x28];
            if (!Read(holder.Ptr - 0xD4, b, 1)) return;
            j.OwnJ = JudgeOf(b[0]);
            long hj = ReadI64(holder.Ptr + OffJob);
            j.OwnNoStyle = hj > 0x10000 && Read(hj, b, 0x28) && (b[0x26] & 0xFE) == JobGkCoach;
            j.OwnText = $"{holder.Name} ({how}, judging {j.OwnJ}{(j.OwnNoStyle ? ", goalkeeping coach: no play style" : "")})";
        }

        /// The manager's style group (0x39D1910): his own setting when he has one (property 'tppn' - not decoded: no
        /// style, said in capa.log), else the team's (the last entry of [[team+0xA0]+0xA8], byte +0x129), else his byte
        /// +0xE8; FM's value 0-9 mapped to a group (StyleGroupOf). -1: none.
        static int ReadStyleGroup(long h, out string how)
        {
            var hb = new byte[0x10];
            if (!Read(h + 0xE0, hb, hb.Length)) { how = "not readable"; return -1; }
            if ((sbyte)hb[0xB] < 0) { how = "none for this manager"; return -1; }
            long pm = ReadI64(h + 0x348);
            if (pm > 0x10000)
            {
                long beg = ReadI64(pm), end = ReadI64(pm + 8);
                if (beg > 0x10000 && end > beg && end - beg <= 0x1000)
                {
                    var e = new byte[end - beg];
                    if (Read(beg, e, e.Length))
                        for (int i = 0; i + 16 <= e.Length; i += 16)
                            if (BitConverter.ToUInt32(e, i) == 0x6E707074)
                            {
                                // FM (0x23FF6C0) takes this value unless its 'lpgT' setting is above 4; NFHub can't read it yet
                                long vo = BitConverter.ToInt64(e, i + 8);
                                var vbytes = new byte[0x20];
                                string dump = vo > 0x10000 && Read(vo, vbytes, vbytes.Length) ? BitConverter.ToString(vbytes).Replace("-", "") : "unreadable";
                                long vt = vo > 0x10000 ? ReadI64(vo) : 0;
                                how = $"set in the manager's profile (value object vtable +0x{(vt > PluginBase && PluginBase > 0 ? vt - PluginBase : 0):X}, bytes {dump}): not read yet, play style left out";
                                return -1;
                            }
                }
            }
            int val = -1;
            how = "the manager's";
            long vbp = ReadI64(h);
            var vb = new byte[0xC];
            if (vbp > 0x10000 && Read(vbp, vb, vb.Length))
            {
                long job = ReadI64(h + BitConverter.ToInt32(vb, 8) + 0x80);
                var jb = new byte[0x28];
                if (job > 0x10000 && Read(job, jb, jb.Length) && jb[0x26] >= 2)
                {
                    long team = BitConverter.ToInt64(jb, 0x10);
                    long list = team > 0x10000 ? ReadI64(ReadI64(team + 0xA0) + 0xA8) : 0;
                    long lb = list > 0x10000 ? ReadI64(list) : 0, le = list > 0x10000 ? ReadI64(list + 8) : 0;
                    if (lb > 0x10000 && le > lb)
                    {
                        var one = new byte[1];
                        long last = ReadI64(le - 8);
                        if (last > 0x10000 && Read(last + 0x129, one, 1) && one[0] != 0xFF) { val = one[0]; how = "the team's"; }
                    }
                }
            }
            if (val < 0) val = hb[8];
            if (val > 9) { how += $" ({val}): none"; return -1; }
            int g = StyleGroupOf[val];
            how += $" {val}: {StyleGroupText[g]}";
            return g;
        }

        /// The manager's scouting records -> each player's judge (ScoutingRecordLookup 0xF9FFE0): the first record of him
        /// whose staff member's job is at a club team ([team+0x2F] 0) of the manager's club, or of a club linked to it.
        /// A record FM hasn't resolved yet (its player is a stand-in with id +0xC -1 and his person index at +8) counts
        /// for the player of that index, as FM resolves it (0xFA04E2). The manager himself as the staff member: his
        /// judging is at H+0x2C (FM's judge block = person - 0x440).
        static void ReadRecords(RoleJudge j, bool force)
        {
            long beg = ReadI64(j.Human + 0x110), end = ReadI64(j.Human + 0x118);
            if (!force && beg == j.RecBeg && end == j.RecEnd) return;
            j.RecBeg = beg; j.RecEnd = end;
            var map = new Dictionary<long, (int j, bool noStyle)>();
            int records = 0, stubs = 0, unresolved = 0, elsewhere = 0, linkedN = 0, humanRecs = 0;
            try
            {
                if (beg <= 0x10000 || end <= beg || end - beg > 8L * 400000) return;
                var ptrs = new byte[end - beg];
                if (!Read(beg, ptrs, ptrs.Length)) return;
                var staffOk = new Dictionary<long, (bool ok, int j, bool noStyle, bool linked)>();
                var clubOk = new Dictionary<long, bool>();
                var r = new byte[16];
                var b = new byte[0x38];
                var one = new byte[4];
                var pb = new byte[0x10];
                for (int i = 0; i + 8 <= ptrs.Length; i += 8)
                {
                    long rec = BitConverter.ToInt64(ptrs, i);
                    if (rec <= 0x10000 || !Read(rec, r, 16)) continue;
                    records++;
                    long player = BitConverter.ToInt64(r, 0), sp = BitConverter.ToInt64(r, 8);
                    if (player <= 0x10000 || sp <= 0x10000) continue;
                    if (Read(player, pb, 0x10) && BitConverter.ToInt32(pb, 0xC) == -1)
                    {
                        stubs++;
                        var real = ByIndex(BitConverter.ToInt32(pb, 8));
                        if (real == null || real.Ptr == 0) { unresolved++; continue; }
                        player = real.Ptr;
                    }
                    if (map.ContainsKey(player)) continue;
                    if (!staffOk.TryGetValue(sp, out var st))
                    {
                        st = (false, 20, false, false);
                        long job = ReadI64(sp + OffJob);
                        if (job > 0x10000 && Read(job, b, 0x28))
                        {
                            long team = BitConverter.ToInt64(b, 0x10);
                            bool gk = (b[0x26] & 0xFE) == JobGkCoach;
                            if (team > 0x10000 && Read(team, b, 0x38) && b[0x2F] == 0)
                            {
                                long c = BitConverter.ToInt64(b, 0x30);
                                if (c > 0x10000)
                                {
                                    if (!clubOk.TryGetValue(c, out bool linked)) clubOk[c] = linked = ClubLinked(c, j.Club);
                                    long jpa = sp == j.HumanP ? j.Human + 0x2C : sp - 0xD4;   // the manager: his human part
                                    if (linked && Read(jpa, one, 1)) st = (true, JudgeOf(one[0]), gk, c != j.Club);
                                }
                            }
                        }
                        staffOk[sp] = st;
                    }
                    if (!st.ok) { elsewhere++; continue; }
                    map[player] = (st.j, st.noStyle);
                    if (st.linked) linkedN++;
                    if (sp == j.HumanP) humanRecs++;
                }
            }
            finally
            {
                j.Rec = map;
                j.Records = records; j.Stubs = stubs; j.Unresolved = unresolved; j.Elsewhere = elsewhere; j.Linked = linkedN; j.HumanRecs = humanRecs;
            }
        }

        /// Whether a scout's club counts as the manager's (0xF9FFE0): the club itself, or a club whose first link of
        /// the kinds 4-8 / 20 ([club+0x118, +0x120) -> {+0 other club, +8 this club, +0x30 kind}) leads to it,
        /// unless the club's +0x163 bit 0x10 is set.
        static bool ClubLinked(long c, long mine)
        {
            if (c == mine) return true;
            var b = new byte[0x38];
            if (!Read(c + 0x163, b, 1) || (b[0] & 0x10) != 0) return false;
            long beg = ReadI64(c + 0x118), end = ReadI64(c + 0x120);
            if (beg <= 0x10000 || end <= beg || end - beg > 0x4000) return false;
            for (long q = beg; q < end; q += 8)
            {
                long e = ReadI64(q);
                if (e <= 0x10000 || !Read(e, b, 0x31) || BitConverter.ToInt64(b, 8) != c) continue;
                int kind = b[0x30];
                if (kind > 0x14 || ((0x1001F0 >> kind) & 1) == 0) continue;
                return BitConverter.ToInt64(b, 0) == mine;
            }
            return false;
        }

        /// A player's judge inputs for RoleModel (s from ReadRoleSave / ReadRoleTeam with judges): his reputation, his
        /// judge (own club / scouting record / the club's), the PA byte and days at his club the play-style floors read,
        /// and whether he plays for the manager's first team. Nothing when s has no judges (judge 20 as before).
        public static void FillRolePlayer(RoleModel.Player pl, PlayerInfo p, RoleModel.Save s)
        {
            var j = _judge;
            if (pl == null || p == null || p.Ptr == 0 || s == null || s.JudgeTeam == 0 || j == null || j.Team != s.JudgeTeam) return;
            var rec = j.Rec;
            long o = p.Ptr - p.Shift;
            var b = new byte[0x38];
            if (!Read(o - 0x28, b, 0x16)) return;   // o-0x28 reputation, o-0x13 the PA byte; unreadable: judge 20 as before
            pl.Reputation = BitConverter.ToUInt16(b, 0);
            pl.SeenPa = b[0x15];
            if (Read(p.Ptr + 0x11C, b, 4))
            {
                int y = BitConverter.ToUInt16(b, 2), d = BitConverter.ToUInt16(b, 0) & 0x1FF;
                if (y >= 1900 && y <= s.Year) { int days = (s.Year - y) * 365 + s.Day - d; if (days >= 0) pl.DaysAtClub = days; }
            }
            long team = ReadI64(o - 0x158);
            pl.AtJudgeTeam = team != 0 && team == j.Team;
            bool own = team > 0x10000 && Read(team, b, 0x38) && b[0x2F] == 0 && BitConverter.ToInt64(b, 0x30) == j.Club;
            if (!own)
            {
                // or his contract is with the club (out on loan) - read now, as FM (MemIndex.ReadContract's layout)
                long c = ReadI64(p.Ptr + OffContract);
                if (c > 0x10000 && Read(c, b, 0x18) && BitConverter.ToInt64(b, 8) == p.Ptr)
                {
                    long ct = BitConverter.ToInt64(b, 0x10);
                    own = ct > 0x10000 && Read(ct, b, 0x38) && b[0x2F] == 0 && BitConverter.ToInt64(b, 0x30) == j.Club;
                }
            }
            if (!own && rec.TryGetValue(p.Ptr, out var r)) { pl.Judge = r.j; pl.NoStyle = r.noStyle; }
            // 0.10.27: another club's player nobody has scouted - FM's player-page table asks the first team's assistant
            // manager (0x31ACF90 -> 0x1279450(team, 4)), never a goalkeeping coach, so with play style
            else if (!own && j.AmJ > 0) { pl.Judge = j.AmJ; pl.NoStyle = false; }
            else { pl.Judge = j.OwnJ; pl.NoStyle = j.OwnNoStyle; }
        }
    }
}
