using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;

namespace FM27CAPA
{
    /// One player in the full-database index used by NFHub.
    public class PlayerInfo
    {
        public int Index, Uid;  // Index = the game's person Index (stored in the object)
        public long Ptr;        // the person object in game memory
        /// 0.10.25: how far further below Ptr his player part sits (positions, CA/PA, team, form): 0 for FM's player type,
        /// 0xF8 for a "player + staff" person (an older player with a staff side; MemClasses.cs).
        public int Shift;
        public PlayerRecord Rec;
        public string First, Last, Full, Common;
        public string Name;     // common name if FM has one, else "First Last"
        public string Search;   // folded (lower-case, no accents) display + formal + full name
        public int Nation = -1; // NationInfo.Id of the (first) nationality, -1 unknown
        public int Club = -1;   // ClubInfo.Id of the club he plays for (a loanee: the loan club), -1 none (free agent)
        public int ContractClub = -1;   // ClubInfo.Id of the club holding his contract (a loanee: the parent club), -1 none
        /// Contract end (MemReader.ReadContract): EndYear 0 = no contract record (free agent), -1 = a contract
        /// without an end date (FM's "N/A"); else the year, with EndDay = day of the year (1-366).
        public int EndYear, EndDay;
        public bool Released;   // 1.0.1 (S11): had a contract when the list was read, the listings pass found none (Club stays the list's)
        /// FM's status flags on his contract (C+0x57, the parent club's for a loanee): 1 transfer listed, 2 listed for
        /// loan (both can be set). Matches FM's TransferStatusDetails / LoanStatusDetails for 200 search results and
        /// the Napoli squad (5 Dec 2026). 0 = none or no contract.
        public byte Listed;
        public const byte ListedTransfer = 1, ListedLoan = 2;
        /// The playing time agreed in his contract (C+0x54, 0.10.23): FM's code, 1 Star Player, 2 Important Player,
        /// 3 Regular Starter, 4 Squad Player, 7 Fringe Player, 10 Breakthrough Prospect, 11 Future Prospect,
        /// 15 First-Choice Goalkeeper (92 of 92 players agreed with FM's AgreedPlayingTime, 11 Dec 2026; other codes
        /// are learned from FM's answers, Hub.PlayingTextOf). 0 = no contract. Read again with the listings.
        public byte PlayTime;
        /// The 8 hidden personality values (Personality.Names order, 1-20) packed one per byte, value i in byte i;
        /// 0 = not known (not all 8 looked like 1-20). Read with the person record when the list is built (0.9.22),
        /// so they are the values at save load (the player detail reads them fresh).
        public ulong Pers;
        public int PersAt(int i) => (int)((Pers >> (8 * i)) & 0xFF);
        /// Unpacks into buf (8 bytes) for Personality.Label; false when not known.
        public bool PersInto(byte[] buf)
        {
            if (Pers == 0) return false;
            for (int i = 0; i < 8; i++) buf[i] = (byte)((Pers >> (8 * i)) & 0xFF);
            return true;
        }
        /// The league of the team he plays in when that isn't his club's first team but a side in a senior league
        /// of its own (Jong Ajax: Eerste Divisie, while Club = Ajax); -1 otherwise. A league pick matches either.
        public int TeamLeague = -1;
        /// A woman (person +0x19 bit 0x10, MemReader.OffFemale; 0.10.8).
        public bool Female;
        /// 0 at person +0x10 when the list was read: FM made him in this FM session (0.10.14). After the save is loaded
        /// again FM has written his id there too (9 Dec 2026), so this is NOT a lasting newgen mark (0.10.22 check).
        public bool MadeThisSession;
        /// 0.10.25: his second unique id (+0x10) is FM's own 2,100,000,000+ number, not his UniqueId (MemReader.SecondUidOk).
        public bool MadeId;
        /// A newgen: a player FM made itself during the save (PlayerRecord.Newgen, person +0x18 bit 0x08; 0.10.22).
        public bool Newgen => Rec != null && Rec.Newgen;
        /// 0.10.23, the role search (Hub, main thread only): his score in the picked role (RoleModel.ScoreBest without
        /// form; -1: FM wouldn't rate him in it), where (a MemReader.PosNames index), and for which role and positions
        /// (Hub.RoleKeyOf; 0 = never scored). A new list makes new PlayerInfo objects, so nothing outlives the data.
        internal int RoleKey, RoleScore = -1;
        internal sbyte RolePos = -1;
        /// 0.10.28, Similar players (Hub, main thread only): his score against the list's target (Similar.Score10, -1: not
        /// comparable) and the Hub._simStamp it was worked out for (0 = never): a new target, position or list scores again.
        internal int SimKey, SimScore = -1;
        /// 0.10.28, Risers and fallers (History.cs): his CA in this list minus his CA in NFHub's earlier reading of this
        /// save (MemReader.Hist.BaseDate); NoChg when there is no such value ('–': new since, not read then, another
        /// birth date, a duplicate unique id, or no baseline at all). Set on the index thread before the list is published.
        internal short CaChg = NoChg;
        public const short NoChg = short.MinValue;
        /// 0.10.28, attribute changes (History.cs): the player's row in the attribute baseline of this list's history (MemReader.Hist
        /// AttrBaseDate; History.AttrThen / AttrChange read it, never this number directly); -1 = none (new since, not
        /// read then, another birth date or newgen flag, a duplicate unique id, or no attribute baseline at all). AttrUp /
        /// AttrDown: how many of the player's 54 attributes are up / down on the 1-20 scale since then (all 54, hidden and
        /// goalkeeping ones too, so not the player page's counts). Set on the index thread before the list is published.
        internal int AttrRow = -1;
        internal byte AttrUp, AttrDown;
    }

    /// A club from game memory (verified 2 Dec 2026 on Man City's 39-man squad list, 0 false matches
    /// among 60 players of other clubs): the player's contract is behind the pointer at P-0x158, and the
    /// contract's +0x30 points at the club. Club object: id = int32 at +0x08 (the club's database
    /// index, = DatabaseReferenceField - 0x03000000; Man City 434), names behind +0xC0 (long,
    /// "Manchester City") and +0xC8 (short, "Man City"). Staff contracts are kept elsewhere (club side).
    public sealed class ClubInfo
    {
        public int Id, Players;
        public double Strength;   // average CA of its best 11 players (for "biggest clubs first")
        public string Name, Short, Search;
        public long Vt;           // the object's first qword (all clubs share one: checked after the pass)
        public int Country = -1;  // NationInfo.Id of the club's country (club +0xD8), -1 unknown
        public int League = -1;   // LeagueInfo.Id of its first team's league, -1 none
        internal LeagueInfo LeagueRef;
        public long FirstTeam;    // its first team's object and id (RoleModel: what role numbers are measured against)
        public int FirstTeamId = -1;
        public bool Female;       // most of its players are women (a women's club: Barcelona Femení is a club of its own)
        public int Parent = -1;   // ClubInfo.Id of the club this one is the reserve / B team of (Castilla: Real Madrid), -1 none
    }

    /// A league (0.9.6, verified 2 Dec 2026 on the test save, read-only): a team object (P-0x158 of a player, or
    /// a contract's +0x10) has its type byte at +0x28 (0 = first team: exactly one per club, 7,315 of 7,315),
    /// its club at +0x30 and its league at +0x50. League object: id = int32 at +0x08 (Premier League 7,
    /// Championship 8, LaLiga 51), names behind +0x40 (long, "Sky Bet Championship"), +0x48 (short, "EFL
    /// Championship"), +0x50 (abbreviation, "CH"), its country at +0x60 (a nation object; the club's own
    /// country at club +0xD8 agreed for 7,228 of 7,228), kind byte at +0xF8 (0 top division, 1 lower, 28 amateur,
    /// 35-38 reserve / youth), season start at +0x148 (int16 day of year, int16 year) and end at +0x14C.
    /// Leagues the save plays have this season's dates (Premier League 21 Aug 2026 - 30 May 2027); the others
    /// keep 1900 or the database's old ones (Premier League 2: 2022/23).
    public sealed class LeagueInfo
    {
        public int Id, Nation = -1, Type, StartDay, StartYear, Players;
        public int OtherTeamPlayers;   // of Players: players of other clubs' B sides playing in it (PlayerInfo.TeamLeague)
        public double Strength;   // average strength of its clubs (stronger leagues of a nation first)
        public string Name, Short, Abbr, Search;
        public int[] Clubs = Array.Empty<int>();   // ClubInfo ids, strongest first
        public bool Female;                        // most of its clubs are women's clubs (WSL, Liga F)
        /// The season start as a date, or null (1900 = no season).
        public DateTime? Start => StartYear > 1900 && StartYear < 2100 && StartDay >= 1 && StartDay <= 366
            ? new DateTime(StartYear, 1, 1).AddDays(StartDay - 1) : (DateTime?)null;
    }

    /// A nation from game memory: the person object's pointer at P+0x68 leads to it (players and staff;
    /// verified 2 Dec 2026 on 21 players and staff of 5 nations). Id = int16 at +0x08 (the nation's
    /// database index, = DatabaseReferenceField - 0x0A000000); names are length-prefixed UTF-8 behind
    /// the pointers at +0x18 (name), +0x28 (3-letter code) and +0x30 (nationality, "French").
    public sealed class NationInfo
    {
        public int Id, Players, Staff;
        public string Name, Code, Adj, Search;
    }

    static partial class MemReader
    {
        const int OffNation = Pre + 0x68;
        /// Gender (0.10.8, found 8 Dec 2026 read-only on a live FM27 27.1.1): bit 0x10 of the byte at person +0x19 is
        /// set for women. 9 women players (Bonmatí, Putellas, Hegerberg, Russo, Shaw, Renard, Rodman, Bronze,
        /// Paralluelo) vs 10 men, and 5 women staff (Wiegman, Hayes, Bompastor, Slegers...) vs 3 men: no exception;
        /// the only bit that splits both groups. The player and staff details compare it with FM's IsPersonFemale.
        internal const int OffFemale = 0x19;
        internal const byte FemaleBit = 0x10;
        /// Newgen (0.10.22, found 11 Dec 2026 read-only on the user's Jun 2027 save): bit 0x08 of the byte at person
        /// +0x18 is set for the players FM made itself. FM's "Regenerated" said True for all 180 youth intake players
        /// asked and False for all 40 older players, and the bit split them with no exception. Over all 94,003 players
        /// it was set for 21,927, every one with a unique id of 2,002,082,783 or more (FM's own id counter), and clear
        /// for all 72,075 database players, the 6,761 born in 2009 or later among them. It stays set after the save is
        /// loaded again, unlike the 0 at +0x10 (PlayerInfo.MadeThisSession).
        internal const int OffNewgen = 0x18;
        internal const byte NewgenBit = 0x08;

        /// The player's contract (0.9.5, verified 2 Dec 2026 on all 99,339 players of the test save, read-only):
        /// P+0xA8 points to it and it points back to the person at +0x08 (85,346 contracts = exactly the players
        /// with a club; 0 mismatches; free agents have none). +0x48 = end date as int16 day of year + int16 year
        /// (the birth date's format; year 1900 = no end date, FM's "N/A": 10,779 players), +0x4C = date joined,
        /// +0x44 = date signed, +0x20 = weekly wage in the base currency, +0x10 = the contract club's team object.
        /// For a loanee it is the parent club's contract (Marmoush: Man City until Jun 2029 while at Tottenham,
        /// whose team P-0x158 leads to), i.e. the date that decides when he can leave for free.
        /// Matches FM's FullContract.EndDateDescription for Haaland, Foden, Messi, Yamal, Nico Paz, Ahanor,
        /// Ronaldinho; capa.log "NFHub contract check" compares every detail opened.
        const int OffContract = 0xA8, ContractLen = 0x58, OffListed = 0x57;
        internal const int OffPlayTime = 0x54;   // the agreed playing time's code (PlayerInfo.PlayTime)

        /// The 8 personality values at rec[at..at+7] (person +0x70, see Personality), one per byte; 0 unless all are 1-20.
        static ulong PackPersonality(byte[] rec, int at)
        {
            ulong v = 0;
            for (int i = 0; i < 8; i++)
            {
                byte b = rec[at + i];
                if (b < 1 || b > 20) return 0;
                v |= (ulong)b << (8 * i);
            }
            return v;
        }
        /// Reads the end date into info; returns the contract club's team object (C+0x10), or 0.
        static long ReadContract(long p, PlayerInfo info, byte[] buf)
        {
            long c = ReadI64(p + OffContract);
            if (c < 0x10000000 || (c & 7) != 0 || !Read(c, buf, ContractLen)) return 0;
            if (BitConverter.ToInt64(buf, 8) != p) return 0;   // not this player's contract
            info.Listed = (byte)(buf[OffListed] & (PlayerInfo.ListedTransfer | PlayerInfo.ListedLoan));
            info.PlayTime = buf[OffPlayTime];
            long team = BitConverter.ToInt64(buf, 0x10);
            (info.EndYear, info.EndDay) = EndOf(buf);   // 1.0.1 (M4): the listings pass reads it by the same rules
            return team;
        }

        /// 1.0.1 (S11): he has no contract now: his contract pointer is empty, read from memory while the object is still his
        /// (unique id at +0x0C). False when a read fails: that proves nothing. Any thread.
        internal static bool ContractGone(PlayerInfo p)
        {
            var b = new byte[8];
            if (p.Ptr == 0 || !Read(p.Ptr + 0x0C, b, 4) || BitConverter.ToInt32(b, 0) != p.Uid) return false;
            if (!Read(p.Ptr + OffContract, b, 8)) return false;
            long c = BitConverter.ToInt64(b, 0);
            return c >= 0 && c < 0x10000000;
        }

        /// 1.0.1 (M4): the end date in a contract record, as PlayerInfo.EndYear / EndDay keep it.
        static (int year, int day) EndOf(byte[] buf)
        {
            int d = BitConverter.ToInt16(buf, 0x48), y = BitConverter.ToInt16(buf, 0x4A);
            if (y == 1900) return (-1, 0);   // a contract without an end date
            if (y < 1950 || y > 2100 || d < 1 || d > 366) return (0, 0);
            return (y, d);
        }

        /// Caches for one index build: club / league objects by pointer, teams already looked at.
        sealed class PlaceCaches
        {
            public readonly Dictionary<long, ClubInfo> Clubs = new();
            public readonly Dictionary<long, LeagueInfo> Leagues = new();
            public readonly Dictionary<long, ClubInfo> Teams = new();   // team object -> its club (null: not a team)
            /// A club's other team that plays in a senior league of its own (Jong Ajax in the Eerste Divisie): its league.
            public readonly Dictionary<long, LeagueInfo> OwnLeague = new();
            public Dictionary<long, NationInfo> Nations;
            public readonly byte[] TeamBuf = new byte[0x58], LeagueBuf = new byte[0x150];
        }

        /// The club behind the team at P-0x158 (where the player plays: a loanee's loan club), or null.
        /// ownLeague: when that team isn't the club's first team but plays in a senior league itself (a B side), that league.
        /// shift: how far further down a "player + staff" person keeps the player part (0.10.25, MemClasses.cs).
        static ClubInfo ClubOf(long P, int shift, PlaceCaches pc, out LeagueInfo ownLeague)
        {
            long team = ReadI64(P - shift - 0x158);
            var club = TeamClub(team, pc);
            pc.OwnLeague.TryGetValue(team, out ownLeague);
            return club;
        }

        /// A team object's club; a first team (type byte 0) also gives its club the league (see LeagueInfo). Another
        /// team of the club in a senior league (kind 0 or 1: Jong Ajax, Olympiacos B) is remembered in OwnLeague.
        static ClubInfo TeamClub(long team, PlaceCaches pc)
        {
            if (team < 0x10000000 || (team & 7) != 0) return null;
            if (pc.Teams.TryGetValue(team, out var known)) return known;
            ClubInfo club = null;
            var b = pc.TeamBuf;
            if (Read(team, b, b.Length))
            {
                long c = BitConverter.ToInt64(b, 0x30);
                club = ClubAt(c, pc);
                if (club != null)
                {
                    long l = BitConverter.ToInt64(b, 0x50);
                    if (b[0x28] == 0)
                    {
                        if (club.LeagueRef == null) club.LeagueRef = LeagueAt(l, pc);
                        club.FirstTeam = team;
                        club.FirstTeamId = BitConverter.ToInt32(b, 8);
                    }
                    else
                    {
                        var own = LeagueAt(l, pc);
                        if (own != null && (own.Type == 0 || own.Type == 1)) pc.OwnLeague[team] = own;
                    }
                }
            }
            pc.Teams[team] = club;
            return club;
        }

        /// The club object at c (cached per pointer), or null when it doesn't look like one.
        static ClubInfo ClubAt(long c, PlaceCaches pc)
        {
            if (c < 0x10000000 || (c & 7) != 0) return null;
            if (pc.Clubs.TryGetValue(c, out var club)) return club;
            var b = new byte[0x10];
            club = null;
            if (Read(c, b, b.Length))
            {
                int id = BitConverter.ToInt32(b, 8);
                string name = Str(ReadI64(c + 0xC0)), shortName = Str(ReadI64(c + 0xC8));
                if (id >= 0 && !string.IsNullOrEmpty(name ?? shortName))
                {
                    club = new ClubInfo { Id = id, Name = name ?? shortName, Short = shortName ?? name, Vt = BitConverter.ToInt64(b, 0) };
                    club.Search = FoldText(club.Name + " " + club.Short);
                    var country = NationAt(ReadI64(c + 0xD8), pc.Nations);
                    if (country != null) club.Country = country.Id;
                }
            }
            pc.Clubs[c] = club;
            return club;
        }

        /// Reserve / B teams (0.10.17, verified 9 Dec 2026 on the test save, read-only): a club object holds at +0x30 a
        /// begin/end vector of its reserve clubs' first teams (Real Madrid: Castilla, Real Madrid C; Villarreal:
        /// Villarreal B, C; Stuttgart: Stuttgart II; Seattle: Tacoma; Man City: none; at most 2 seen). FM keeps such a
        /// side as a club of its own, so a player there has it as his club and the parent as his contract club - its
        /// own player, not a loan. 2,932 of the 9,114 players away from their contract club play for its reserve club;
        /// players loaned to ANOTHER club's B team (Bochum -> Stuttgart II, Man City -> Girona B) aren't in that list.
        /// Sets ClubInfo.Parent on the clubById objects; returns the log note. Background thread.
        static string ReadReserveTeams(PlaceCaches pc, Dictionary<int, ClubInfo> clubById, long clubVt, List<PlayerInfo> players)
        {
            const int MaxReserves = 8;
            int clubs = 0, odd = 0;
            var ex = new List<string>();
            var vb = new byte[16];
            var items = new byte[8 * MaxReserves];
            foreach (var (cp, parent) in pc.Clubs.ToList())   // (a copy: ClubAt below adds clubs nobody plays for)
            {
                if (parent == null || parent.Vt != clubVt || !Read(cp + 0x30, vb, vb.Length)) continue;
                long b = BitConverter.ToInt64(vb, 0), e = BitConverter.ToInt64(vb, 8);
                if (b == 0 && e == 0) continue;   // no reserve clubs
                if (b < 0x10000000 || (b & 7) != 0 || e <= b || (e - b) % 8 != 0 || (e - b) / 8 > MaxReserves) { if (e != b) odd++; continue; }
                int n = (int)((e - b) / 8);
                if (!Read(b, items, n * 8)) continue;
                for (int k = 0; k < n; k++)
                {
                    long team = BitConverter.ToInt64(items, k * 8);
                    if (team < 0x10000000 || (team & 7) != 0) { odd++; continue; }
                    var rc = ClubAt(ReadI64(team + 0x30), pc);
                    if (rc == null || rc.Vt != clubVt || rc.Id == parent.Id) { odd++; continue; }
                    if (!clubById.TryGetValue(rc.Id, out var known) || known.Parent >= 0) continue;   // nobody plays there / already set
                    known.Parent = parent.Id;
                    clubs++;
                    if (ex.Count < 6) ex.Add($"{known.Short} <- {parent.Short}");
                }
            }
            int Root(int id)
            {
                for (int i = 0; i < 4; i++)
                {
                    if (id < 0 || !clubById.TryGetValue(id, out var c) || c.Parent < 0) break;
                    id = c.Parent;
                }
                return id;
            }
            int away = 0, reserve = 0;
            foreach (var p in players)
            {
                if (p.Club < 0 || p.ContractClub < 0 || p.Club == p.ContractClub) continue;
                away++;
                if (Root(p.Club) == Root(p.ContractClub)) reserve++;
            }
            return $"mem: reserve teams - {clubs} clubs are another club's reserve / B team ({string.Join(", ", ex)}{(clubs > ex.Count ? "..." : "")})" +
                   $"{(odd > 0 ? $", {odd} odd list entries skipped" : "")}; of {away} players away from their contract club {away - reserve} are on loan, {reserve} play for its reserve team";
        }

        /// The league object at l (cached per pointer), or null when it doesn't look like one.
        static LeagueInfo LeagueAt(long l, PlaceCaches pc)
        {
            if (l < 0x10000000 || (l & 7) != 0) return null;
            if (pc.Leagues.TryGetValue(l, out var lg)) return lg;
            lg = null;
            var b = pc.LeagueBuf;
            if (Read(l, b, b.Length))
            {
                int id = BitConverter.ToInt32(b, 8);
                string name = Str(BitConverter.ToInt64(b, 0x40)), sh = Str(BitConverter.ToInt64(b, 0x48)), ab = Str(BitConverter.ToInt64(b, 0x50));
                if (id >= 0 && !string.IsNullOrEmpty(name ?? sh))
                {
                    var nat = NationAt(BitConverter.ToInt64(b, 0x60), pc.Nations);
                    lg = new LeagueInfo
                    {
                        Id = id, Name = name ?? sh, Short = sh ?? name, Abbr = ab ?? "", Nation = nat?.Id ?? -1, Type = b[0xF8],
                        StartDay = BitConverter.ToInt16(b, 0x148), StartYear = BitConverter.ToInt16(b, 0x14A),
                    };
                    lg.Search = FoldText(lg.Name + " " + lg.Short + " " + lg.Abbr);
                }
            }
            pc.Leagues[l] = lg;
            return lg;
        }

        /// The nation object at p (cached per pointer for one index build), or null when it doesn't look like one.
        static NationInfo NationAt(long p, Dictionary<long, NationInfo> cache)
        {
            if (p < 0x10000000 || (p & 7) != 0) return null;
            if (cache.TryGetValue(p, out var n)) return n;
            var b = new byte[0x10];
            n = null;
            if (Read(p, b, b.Length))
            {
                int id = BitConverter.ToInt16(b, 8);
                string name = Str(ReadI64(p + 0x18));
                if (id >= 0 && !string.IsNullOrEmpty(name))
                {
                    string code = Str(ReadI64(p + 0x28)), adj = Str(ReadI64(p + 0x30));
                    n = new NationInfo { Id = id, Name = name, Code = code ?? "", Adj = string.IsNullOrEmpty(adj) ? name : adj };
                    n.Search = FoldText(name + " " + n.Adj + " " + n.Code);
                }
            }
            cache[p] = n;
            return n;
        }
        // ------------------------------------------------------------ names

        static string Str(long p)
        {
            if (p < 0x10000000) return null;
            var b = new byte[0x84];
            if (!Read(p, b, b.Length))
            {
                // the fixed window crosses into an unreadable page: read the length, then exactly the text
                if (!Read(p, b, 4)) return null;
                int l = BitConverter.ToInt32(b, 0);
                if (l <= 0 || l > 0x80 || !Read(p, b, 4 + l)) return null;
            }
            int len = BitConverter.ToInt32(b, 0);
            if (len <= 0 || len > 0x80) return null;
            return Encoding.UTF8.GetString(b, 4, len);
        }

        /// Every object in the person table's memory region: (stored index, object, type pointer).
        /// Includes non-players (staff, officials...). Background thread use; empty when no table.
        public static List<(int idx, long ptr, long type)> AllPersons()
        {
            var res = new List<(int, long, long)>(250000);
            var (lo, hi) = RegionOf(_scanLo);
            if (lo == 0) return res;
            var slots = new byte[8 * 4096];
            var hdr = new byte[0x14];
            for (long a = lo; a < hi; a += slots.Length)
            {
                int n = (int)Math.Min(4096, (hi - a) / 8);
                if (n <= 0 || !Read(a, slots, n * 8)) break;
                for (int j = 0; j < n; j++)
                {
                    long p = BitConverter.ToInt64(slots, j * 8);
                    if (p <= 0x10000 || (p & 7) != 0 || !Read(p, hdr, 0x14)) continue;
                    res.Add((BitConverter.ToInt32(hdr, HdrIndex), p, BitConverter.ToInt64(hdr, HdrType)));
                }
            }
            return res;
        }

        public static long PlayerType => _typePtr;

        /// "First Last" (or the common name) of any person object, or null.
        public static string NameOf(long p)
        {
            ReadNames(p, out var first, out var last, out _, out var common);
            string formal = ((first ?? "") + " " + (last ?? "")).Trim();
            return !string.IsNullOrEmpty(common) ? common : formal.Length > 0 ? formal : null;
        }

        static void ReadNames(long P, out string first, out string last, out string full, out string common)
        {
            first = Str(ReadI64(ReadI64(P + 0x50)));
            last = Str(ReadI64(ReadI64(P + 0x58)));
            full = Str(ReadI64(P + 0x40));
            common = Str(ReadI64(ReadI64(P + 0x60))); // e.g. "Neymar"; null when FM has none
        }

        /// Lower-case with accents removed, for name search: "Koundé" -> "kounde",
        /// "Ødegaard" -> "odegaard", "Łukasz" -> "lukasz", "Kadıoğlu" -> "kadioglu".
        public static string FoldText(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            string d;
            try { d = s.Normalize(NormalizationForm.FormD); } catch { d = s; }
            var sb = new StringBuilder(d.Length + 4);
            foreach (var c0 in d)
            {
                if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c0) == System.Globalization.UnicodeCategory.NonSpacingMark) continue;
                char c = char.ToLowerInvariant(c0);
                switch (c)
                {
                    // letters with no canonical decomposition
                    case 'ø': sb.Append('o'); break;      // ø
                    case 'ł': sb.Append('l'); break;      // ł
                    case 'đ': sb.Append('d'); break;      // đ
                    case 'ð': sb.Append('d'); break;      // ð
                    case 'ı': sb.Append('i'); break;      // ı
                    case 'ħ': sb.Append('h'); break;      // ħ
                    case 'ŧ': sb.Append('t'); break;      // ŧ
                    case 'æ': sb.Append("ae"); break;     // æ
                    case 'œ': sb.Append("oe"); break;     // œ
                    case 'ß': sb.Append("ss"); break;     // ß
                    case 'þ': sb.Append("th"); break;     // þ
                    default: sb.Append(c); break;
                }
            }
            return sb.ToString();
        }

        // ------------------------------------------------------------ full index (background)

        /// One published index, tagged with the table generation that built it.
        sealed class Snap
        {
            public int Gen, Version;
            public PlayerInfo[] All;
            public Dictionary<int, PlayerInfo> ByIndex, ByUid;
            /// 0.10.28 (tabs that come back): unique ids two players share in this list - ByUid keeps the first for
            /// History and Lookup, but MemReader.ByUid refuses them (the saved person could be either)
            public HashSet<int> DupUids;
            public StaffInfo[] Staff;                       // empty when no staff type was recognised
            public Dictionary<int, StaffInfo> StaffByIndex;
            public Dictionary<int, StaffInfo> StaffByUid;   // 0.10.28: the first staff member of each unique id
            public HashSet<int> StaffDupUids;               // 0.10.28: and the ids two staff members share (refused)
            public NationInfo[] Nations;                    // by name; Players/Staff = how many of each
            public Dictionary<int, NationInfo> NationById;
            public ClubInfo[] Clubs;                        // strongest first
            public Dictionary<int, ClubInfo> ClubById;
            public LeagueInfo[] Leagues;                    // the leagues of the clubs' first teams, strongest first
            public Dictionary<int, LeagueInfo> LeagueById;
            public DateTime? LatestSeasonStart;             // the latest season start of any league (when the in-game date isn't known)
            public DateTime BuiltAt;
            public DateTime? GameDay;                       // the in-game date when it was read (0.10.14: read again in a new month)
            public HistInfo Hist;                           // 0.10.28: what the CA history found for this list (History.cs)
        }

        /// 0.10.28, Risers and fallers: the CA history of the published list (null like All). PlayerInfo.CaChg holds the
        /// changes when Hist.HasChanges.
        public static HistInfo Hist => CurrentSnap()?.Hist;

        /// 0.10.28: when the published list was read (UTC), null like All (History.ReadAgain: the 2-minute rule).
        public static DateTime? IndexBuiltAt => CurrentSnap()?.BuiltAt;

        /// 0.10.28: the in-game date the published list was read at as NFHub knows it (FM's exact date or its estimate;
        /// null like All): the top bar's "read <date>" (beside Read again) when the CA history has no exact date for it.
        public static DateTime? IndexGameDay => CurrentSnap()?.GameDay;

        public static LeagueInfo[] Leagues => CurrentSnap()?.Leagues;

        public static LeagueInfo LeagueById(int id)
        {
            var s = CurrentSnap();
            return id >= 0 && s?.LeagueById != null && s.LeagueById.TryGetValue(id, out var l) ? l : null;
        }

        public static DateTime? LatestSeasonStart => CurrentSnap()?.LatestSeasonStart;

        static volatile Snap _snap;
        static volatile bool _indexBuilding, _tableLost;
        static int _indexGen = -1, _indexVersion;

        /// The published index if it belongs to the current, ready table; otherwise null.
        static Snap CurrentSnap()
        {
            var s = _snap;
            return s != null && !_disabled && s.Gen == Generation && _status == Status.Ready ? s : null;
        }

        /// Every player in the game database, or null when there is no index for the
        /// current, ready table (not built yet, re-discovering, or disabled).
        public static PlayerInfo[] All => CurrentSnap()?.All;

        /// Changes whenever a new index is published (people missing from the old one get another try).
        public static int IndexVersion => CurrentSnap()?.Version ?? 0;

        public static bool IndexBuilding => _indexBuilding;
        public static bool Disabled => _disabled;

        public static PlayerInfo ByIndex(int index)
        {
            var s = CurrentSnap();
            return s != null && s.ByIndex.TryGetValue(index, out var p) ? p : null;
        }

        /// 0.10.28 (tabs that come back, T13): a player by FM's unique id - the published list's, null like All. Never for a
        /// uid of 0 or less (Hub.SamePerson treats 0 as anyone) and never for a uid two players of this list share (DupUids:
        /// either could be the saved one). The caller still checks the fingerprint (SavedText.PersonMatches): newgen uids
        /// belong to other people in other careers.
        public static PlayerInfo ByUid(int uid)
        {
            var s = CurrentSnap();
            if (uid <= 0 || s?.ByUid == null || (s.DupUids != null && s.DupUids.Contains(uid))) return null;
            return s.ByUid.TryGetValue(uid, out var p) ? p : null;
        }

        /// 0.10.28: the same for a staff member (their own map: staff aren't in ByUid), the same refusals.
        public static StaffInfo StaffByUid(int uid)
        {
            var s = CurrentSnap();
            if (uid <= 0 || s?.StaffByUid == null || (s.StaffDupUids != null && s.StaffDupUids.Contains(uid))) return null;
            return s.StaffByUid.TryGetValue(uid, out var p) ? p : null;
        }

        /// Every staff member in the game database (null like All; empty when staff weren't recognised).
        public static StaffInfo[] Staff => CurrentSnap()?.Staff;

        public static StaffInfo StaffByIndex(int index)
        {
            var s = CurrentSnap();
            return s?.StaffByIndex != null && s.StaffByIndex.TryGetValue(index, out var p) ? p : null;
        }

        /// Every nation someone in the database belongs to, by name (null like All).
        public static NationInfo[] Nations => CurrentSnap()?.Nations;

        public static NationInfo NationById(int id)
        {
            var s = CurrentSnap();
            return id >= 0 && s?.NationById != null && s.NationById.TryGetValue(id, out var n) ? n : null;
        }

        /// Every club a player in the database is contracted to, strongest first (null like All).
        public static ClubInfo[] Clubs => CurrentSnap()?.Clubs;

        public static ClubInfo ClubById(int id)
        {
            var s = CurrentSnap();
            return id >= 0 && s?.ClubById != null && s.ClubById.TryGetValue(id, out var c) ? c : null;
        }

        /// The club a reserve / B team belongs to (Castilla -> Real Madrid; ClubInfo.Parent), else the club itself.
        public static int ClubRoot(int id)
        {
            var s = CurrentSnap();
            if (s?.ClubById == null) return id;
            for (int i = 0; i < 4; i++)
            {
                if (id < 0 || !s.ClubById.TryGetValue(id, out var c) || c.Parent < 0) break;
                id = c.Parent;
            }
            return id;
        }

        static void DropIndex()
        {
            _snap = null;
            _indexGen = -1;
        }

        // ------------------------------------------------------------ 0.10.13: keep the list, recover by itself
        // (the user's friend: "some time it load the data ... then everything gone and nothing load again until i close
        // the game"). A few people that can't be read (staff, youth players FM made after the list was read, a player
        // who retired) used to throw the whole list away, and finding the table again waited for profiles on screen
        // and gave up after 5 tries.

        /// Whether the published list still reads: up to 24 of its players, spread over the list, are read again from
        /// their objects. True when at least 3 in 4 still validate (the table and objects are where the list says).
        public static bool IndexStillReadable(out int ok, out int tried)
        {
            ok = tried = 0;
            var s = CurrentSnap();
            if (s == null || s.All.Length == 0) return false;
            var all = s.All;
            var rec = new byte[RecLen];
            int step = Math.Max(1, all.Length / 24);
            for (int i = 0; i < all.Length && tried < 24; i += step)
            {
                var p = all[i];
                tried++;
                if (ReadPlayerRec(p.Ptr, rec, out _) && SecondUidOk(BitConverter.ToInt32(rec, OffUid), BitConverter.ToInt32(rec, OffUid2)) && Parse(rec, -1, p.Uid) != null) ok++;
            }
            return ok * 4 >= tried * 3;
        }

        /// Read the player list again now (people FM added since: youth intakes, new staff), whatever RereadListMinutes
        /// says, unless it is under 2 minutes old or being read. The old list stays shown until the new one is ready.
        public static bool ForceReread(string why) => ForceReread(why, out _);

        /// 0.10.28: the same, with why it didn't read (History.ReadAgain). Main thread.
        public static bool ForceReread(string why, out string refused) => ForceReread(why, 120, out refused);

        /// 0.10.28: the same with its own minimum age: the automatic reads keep 2 minutes, NFHub's "Read again" button (the
        /// user: "so you dont have to logout login into the save again") 20 s (Hub.ReadAgainMinSeconds). Main thread.
        public static bool ForceReread(string why, int minSeconds, out string refused)
        {
            refused = null;
            var s = CurrentSnap();
            if (s == null) { refused = "no player list yet"; return false; }
            if (_indexBuilding) { refused = "the list is being read already"; return false; }
            double age = (DateTime.UtcNow - s.BuiltAt).TotalSeconds;
            if (age < minSeconds)
            {
                double wait = Math.Max(1, Math.Ceiling(minSeconds - age));
                refused = minSeconds >= 120
                    ? $"the list was read under 2 minutes ago (again in {wait:0} s)"
                    : $"the list was read {Math.Max(0, Math.Floor(age)):0} s ago - try again in {wait:0} s";
                return false;
            }
            Log.W("mem: reading the player list again - " + why);
            _indexGen = -1;
            EnsureIndex();
            return true;
        }

        /// 0.10.14 (the user: new young players should join "when the time move"): when NFHub opens in another in-game month
        /// than the list was read in, it is read again (youth intakes, new staff); about a second in the background, the old
        /// list shown meanwhile. A list read before the date was known takes today as its month.
        public static void RereadIfNewMonth(DateTime? today)
        {
            var s = CurrentSnap();
            if (s == null || !today.HasValue) return;
            if (!s.GameDay.HasValue) { s.GameDay = today; return; }
            var d = s.GameDay.Value;
            if (d.Year == today.Value.Year && d.Month == today.Value.Month) return;
            string why = $"new in-game month ({d:MMM yyyy} -> {today.Value:MMM yyyy}): new players join";
            if (!ForceReread(why)) Game.WantReread(why);   // 1.0.1 (N1): refused (under 2 minutes old, being read) - asked for again
        }

        /// 1.0.1 (N1): the table is found and its list was not read yet (nor is it being read): BootTick may hold it back.
        public static bool ListDue => !_disabled && _status == Status.Ready && !_indexBuilding && _indexGen != Generation;

        /// Players from the list to find the table with again if it moves: the strongest ones (most likely still in
        /// the game). Taken before the list is dropped; used before anyone on screen.
        static readonly System.Collections.Concurrent.ConcurrentQueue<int> _spareUids = new();
        static volatile int[] _spareKeep;   // the same players, for later rounds (the list is gone by then)
        public static void KeepSpareUids()
        {
            var s = CurrentSnap();
            // 0.10.25: plain players only. The search reads a found object the plain way, so a "player + staff" person
            // (Shift > 0) can never be found with it.
            if (s != null) _spareKeep = s.All.Where(p => p.Uid > 0 && p.Rec != null && p.Shift == 0).OrderByDescending(p => p.Rec.CA).Take(3).Select(p => p.Uid).ToArray();
            RefillSpareUids();
        }
        static void RefillSpareUids()
        {
            while (_spareUids.TryDequeue(out _)) { }
            var keep = _spareKeep;
            if (keep != null) foreach (var u in keep) _spareUids.Enqueue(u);
        }
        public static bool TakeSpareUid(out int uid) => _spareUids.TryDequeue(out uid);
        static void DropSpareUids() { _spareKeep = null; while (_spareUids.TryDequeue(out _)) { } }

        /// After 5 failed searches: another round (the profiles on screen may have changed; spares are refilled by the caller).
        public static void RearmAttempts()
        {
            if (_disabled || _status != Status.Failed) return;
            _attempts = 0;
            RefillSpareUids();
            _status = Status.Idle;
        }

        /// The index thread found the table unreadable (freed after a save change): the main
        /// thread turns this into Invalidate.
        public static bool TakeTableLost()
        {
            if (!_tableLost) return false;
            _tableLost = false;
            return true;
        }

        /// Transfer / loan listings change while the save plays (AI clubs list players), but the list is read only when
        /// a save loads: this re-reads just each player's contract status byte (PlayerInfo.Listed), off the main thread,
        /// in a fraction of a second, without rebuilding the list (0.9.18). ListedStamp counts the finished passes.
        /// 0.10.23: the playing time too; 1.0.1 (M4): and the contract's end date, from the same record (not the contract
        /// club: that is as old as the list, like the loans).
        static volatile bool _listedBusy;
        static DateTime _listedAt = DateTime.MinValue;
        static int _listedLogs;
        public static volatile int ListedStamp;

        // 1.0.1 (M4): the end dates a pass found changed. Year and day belong together and the UI reads them one by one, so
        // the thread only collects them and the main thread stores them (TakeListed), then counts the pass in ListedStamp.
        // A set not taken yet is never lost: the next pass finds the same differences again.
        static List<(PlayerInfo p, int year, int day, bool gone)> _endsRead;

        /// 1.0.1 (M4): the pass ListedStamp counted last changed contract end dates. Main thread.
        public static bool ListedEnds { get; private set; }

        /// From Pump (main thread, every frame).
        static void TakeListed()
        {
            var ends = Interlocked.Exchange(ref _endsRead, null);
            if (ends == null) return;
            foreach (var (p, year, day, gone) in ends) { p.Released = gone; p.EndYear = year; p.EndDay = day; }   // (only changed ones are in ends)
            ListedEnds = ends.Count > 0;
            ListedStamp++;
        }

        public static void RefreshListedIfOlderThan(double seconds)
        {
            var all = All;
            if (all == null || _disabled || _listedBusy || _indexBuilding) return;
            if ((DateTime.UtcNow - _listedAt).TotalSeconds < seconds) return;
            _listedBusy = true;
            _listedAt = DateTime.UtcNow;
            new Thread(() =>
            {
                var t0 = DateTime.UtcNow;
                try
                {
                    var buf = new byte[ContractLen];
                    int changed = 0, loan = 0, transfer = 0, ptChanged = 0;
                    var ends = new List<(PlayerInfo p, int year, int day, bool gone)>();   // 1.0.1 (M4)
                    int released = 0;
                    foreach (var p in all)
                    {
                        long c = ReadI64(p.Ptr + OffContract);
                        byte v = 0, pt = 0;
                        int ey = p.EndYear, ed = p.EndDay;   // a failed read or somebody else's record proves nothing: as it was
                        bool gone = false;
                        if (c >= 0x10000000 && (c & 7) == 0 && Read(c, buf, ContractLen) && BitConverter.ToInt64(buf, 8) == p.Ptr)
                        {
                            v = (byte)(buf[OffListed] & (PlayerInfo.ListedTransfer | PlayerInfo.ListedLoan));
                            pt = buf[OffPlayTime];
                            (ey, ed) = EndOf(buf);
                        }
                        else if (p.EndYear != 0 && ContractGone(p)) { ey = ed = 0; gone = true; released++; }   // no contract: 0, as a full read gives it
                        if (v != p.Listed) { p.Listed = v; changed++; }
                        if (pt != p.PlayTime) { p.PlayTime = pt; ptChanged++; }   // 0.10.23: playing times change too
                        if (ey != p.EndYear || ed != p.EndDay) ends.Add((p, ey, ed, gone));   // 1.0.1 (M4): stored by TakeListed
                        if ((v & PlayerInfo.ListedLoan) != 0) loan++;
                        if ((v & PlayerInfo.ListedTransfer) != 0) transfer++;
                    }
                    int endsN = ends.Count;   // counted before the main thread has the list
                    Interlocked.Exchange(ref _endsRead, ends);   // 1.0.1 (M4): TakeListed stores them and counts ListedStamp up
                    if (_listedLogs++ < 10 || changed > 0 || ptChanged > 0 || endsN > 0)
                        Q($"mem: listings read again in {(DateTime.UtcNow - t0).TotalMilliseconds:0} ms: {transfer} transfer listed, {loan} listed for loan, {changed} changed; {ptChanged} playing times changed; {endsN} contract end dates changed ({released} released)");
                }
                catch (Exception e) { Q("mem: listings re-read failed: " + e.Message); }
                finally { _listedBusy = false; }
            }) { IsBackground = true, Name = "FM27CAPA-listed", Priority = ThreadPriority.BelowNormal }.Start();
        }

        /// Minutes after which the player list is read again while the save stays loaded (config RereadListMinutes);
        /// 0 = only when a save is loaded (or FM moves the table), as the user wants it.
        public static int RereadMinutes;

        /// Read the list again if it is older than this (and at least RereadMinutes): nothing when RereadMinutes is 0.
        public static void RefreshIndexIfOlderThan(double seconds)
        {
            if (RereadMinutes <= 0) return;
            seconds = Math.Max(seconds, RereadMinutes * 60.0);
            var s = _snap;
            if (s == null || _indexBuilding) return;
            if ((DateTime.UtcNow - s.BuiltAt).TotalSeconds < seconds) return;
            _indexGen = -1;
            EnsureIndex();
        }

        /// Read every player record once (about a second, off the main thread): every pointer in
        /// the table's memory region that leads to a player object, whatever its slot. Builds the
        /// NFHub list and the index / unique id -> object maps used by Lookup.
        /// Re-runs automatically after the table is re-discovered.
        public static void EnsureIndex()
        {
            if (_disabled || _status != Status.Ready || _indexBuilding || _indexGen == Generation) return;
            _indexBuilding = true;
            int gen = Generation;
            _indexGen = gen;   // one build per generation (plus refreshes), even if it fails
            var gameDay = GameDate.Today;   // main thread: the date this list belongs to
            // 0.10.28, CA history (History.cs), all on the main thread: FM's date in memory on a known build (0 otherwise:
            // then FM's top-bar date counts, if it was exact), game_plugin.dll's build, and the config
            long dateAddr = GameDateAddr();
            long startAddr = SaveStartAddr(out int startOff);   // 1.0.1 (N1)
            var was = CurrentSnap();                            // 1.0.1 (N1): a list read again (no menu bar in a match): a save is on screen too
            bool onScreen = HubTab.BarShown() || was != null && was.Hist?.Why != History.WhySetUp;
            bool topExact = GameDate.FromFmSteady;   // 0.10.28: exact and still for 10 s (FM isn't moving through days)
            uint image = PluginImage(), stamp = PluginStamp;
            bool histOn = History.Enabled;
            int histMonths = History.WindowMonths;
            long scanLo = _scanLo, type = _typePtr;
            new Thread(() =>
            {
                var t0 = DateTime.UtcNow;
                try
                {
                    var (lo, hi) = RegionOf(scanLo);   // asked again: the region grows when FM adds people
                    if (lo == 0) { _tableLost = true; Q("mem: person table unreadable - index not published"); return; }
                    // 0.10.28: FM's date before the scan and after it: the same = the exact date of every CA read
                    int dateY0 = 0, dateD0 = 0;
                    bool date0 = dateAddr != 0 && ReadGameDateAt(dateAddr, out dateY0, out dateD0);
                    bool partial = false;   // 0.10.28: the table ended early (a later chunk didn't read)
                    var list = new List<PlayerInfo>(110000);
                    var byIndex = new Dictionary<int, PlayerInfo>(110000);
                    var byUid = new Dictionary<int, PlayerInfo>(110000);
                    var dupUids = new HashSet<int>();   // 0.10.28: uids two players share (MemReader.ByUid refuses them)
                    var slots = new byte[8 * 4096];
                    var rec = new byte[RecLen];
                    var nations = new Dictionary<long, NationInfo>();
                    var places = new PlaceCaches { Nations = nations };   // clubs, teams, leagues (0.9.6)
                    var playerClub = new Dictionary<PlayerInfo, ClubInfo>();
                    var contractClub = new Dictionary<PlayerInfo, ClubInfo>();   // the club holding the contract (a loanee: the parent club)
                    var contractBuf = new byte[ContractLen];
                    var ownLeagueOf = new Dictionary<PlayerInfo, LeagueInfo>();   // players of B sides in a senior league of their own
                    int dups = 0, staffMade = 0;   // staffMade: staff with 0 at +0x10 (0.10.22 check)
                    // 0.10.25: players of another class ("player + staff" people), and those that didn't read as players
                    var classPlayers = new Dictionary<long, int>();
                    int classBad = 0, staffMadeId = 0;   // staffMadeId: staff with FM's 2,100,000,000+ number at +0x10 (in the staff list since 0.10.25)
                    // non-player objects that look like staff records, per type: BuildStaff picks FM's staff class by name
                    // (ACTUAL_NON_PLAYER), else the type with the most of them (officials, journalists mostly don't pass)
                    var staffByType = new Dictionary<long, List<(int idx, int uid, long p, StaffRecord r)>>();
                    for (long a = lo; a < hi; a += slots.Length)
                    {
                        if (gen != Generation) return;
                        int n = (int)Math.Min(4096, (hi - a) / 8);
                        if (n <= 0) break;
                        if (!Read(a, slots, n * 8))
                        {
                            if (a == lo) { _tableLost = true; Q("mem: person table unreadable - index not published"); return; }
                            partial = true;
                            break;
                        }
                        for (int j = 0; j < n; j++)
                        {
                            long p = BitConverter.ToInt64(slots, j * 8);
                            if (p <= 0x10000 || (p & 7) != 0 || !ReadRec(p, rec)) continue;
                            long otype = BitConverter.ToInt64(rec, OffType);
                            int idx = BitConverter.ToInt32(rec, OffIndex), uid = BitConverter.ToInt32(rec, OffUid);
                            if (idx < 0 || !SecondUidOk(uid, BitConverter.ToInt32(rec, OffUid2))) continue;   // 0.10.14: 0 at +0x10 too (youth players FM made)
                            int shift = otype == type ? 0 : PlayerShift(otype);   // 0.10.25: "player + staff" people are players too
                            if (shift > 0 && !Read(p - shift - Pre, rec, Pre)) { classBad++; continue; }   // their player part, further down
                            if (shift < 0)
                            {
                                var sr = ParseStaff(rec);
                                if (sr == null || otype == 0) continue;
                                if (!staffByType.TryGetValue(otype, out var sl)) staffByType[otype] = sl = new List<(int, int, long, StaffRecord)>();
                                sl.Add((idx, uid, p, sr));
                                if (BitConverter.ToInt32(rec, OffUid2) == 0) staffMade++;
                                else if (BitConverter.ToInt32(rec, OffUid2) >= MadeIdFloor && BitConverter.ToInt32(rec, OffUid2) != uid) staffMadeId++;
                                continue;
                            }
                            if (byIndex.ContainsKey(idx)) { dups++; continue; }   // the same player listed twice: keep the first
                            var r = Parse(rec, -1, -1);
                            if (r == null) { if (shift > 0) classBad++; continue; }
                            if (shift > 0) classPlayers[otype] = classPlayers.TryGetValue(otype, out var cn) ? cn + 1 : 1;
                            ReadNames(p, out var first, out var last, out var full, out var common);
                            string formal = ((first ?? "") + " " + (last ?? "")).Trim();
                            string name = string.IsNullOrEmpty(common) ? formal : common;
                            var info = new PlayerInfo
                            {
                                Index = idx, Uid = uid, Ptr = p, Rec = r, Shift = shift,
                                First = first, Last = last, Full = full, Common = common, Name = name,
                                Search = FoldText(name + " " + formal + " " + (full ?? "")),
                                Pers = PackPersonality(rec, Pre + Personality.Offset),   // copied: rec is reused for the next person
                                Female = (rec[Pre + OffFemale] & FemaleBit) != 0,
                                MadeThisSession = BitConverter.ToInt32(rec, OffUid2) == 0,   // 0.10.22 check
                                MadeId = BitConverter.ToInt32(rec, OffUid2) >= MadeIdFloor && BitConverter.ToInt32(rec, OffUid2) != uid,
                            };
                            var nat = NationAt(BitConverter.ToInt64(rec, OffNation), nations);
                            if (nat != null) { info.Nation = nat.Id; nat.Players++; }
                            var club = ClubOf(p, shift, places, out var ownLeague);
                            if (club != null) { playerClub[info] = club; if (ownLeague != null) ownLeagueOf[info] = ownLeague; }
                            var cclub = TeamClub(ReadContract(p, info, contractBuf), places);   // the contract club's team: first teams give clubs their league
                            if (cclub != null) contractClub[info] = cclub;
                            list.Add(info);
                            byIndex[idx] = info;
                            if (uid > 0 && !byUid.ContainsKey(uid)) byUid[uid] = info;
                            else if (uid > 0) dupUids.Add(uid);   // 0.10.28: the first stays in byUid (History, Lookup)
                        }
                    }
                    if (list.Count == 0) { _tableLost = true; Q("mem: no players read from the table - index not published"); return; }
                    if (gen != Generation) return;
                    DateTime? listDate = null;
                    int dateFrom = 0;
                    if (dateAddr != 0)
                    {
                        if (date0 && ReadGameDateAt(dateAddr, out int dateY1, out int dateD1) && dateY1 == dateY0 && dateD1 == dateD0)
                        {
                            listDate = History.ToDate(dateY0, dateD0);
                            if (listDate.HasValue) dateFrom = 1;
                        }
                    }
                    else if (topExact && gameDay.HasValue)
                    {
                        // 0.10.28: the top-bar date still the one the read started on (as the memory path's before / after)
                        if (GameDate.TopBarTicks == gameDay.Value.Date.Ticks) { listDate = gameDay.Value.Date; dateFrom = 2; }
                        else Q("history: FM's top-bar date changed during the read - no exact date for this list");
                    }
                    // 1.0.1 (N1): the save's first day: a list dated before it was read while FM was still making the game (without
                    // an exact date too: the folder's readings from before that day are left out all the same)
                    DateTime? saveStart = null;
                    if (startAddr != 0)
                    {
                        if (ReadSaveStartAt(startAddr, startOff, out int startY, out int startD)) saveStart = History.ToDate(startY, startD);
                        bool odd = listDate.HasValue && saveStart > listDate.Value.AddYears(3);   // FM makes a game from its database's date, 1.6 years before: not that far
                        if (odd) { Q($"mem: the save's first day reads as {saveStart.Value:yyyy-MM-dd}, long after this list ({listDate:yyyy-MM-dd}) - not used"); saveStart = null; }
                        else Q(saveStart.HasValue ? $"mem: the save's first day is {saveStart.Value:yyyy-MM-dd}{(listDate < saveStart ? $" - this list ({listDate:yyyy-MM-dd}) is from before it: {(History.FromSetUp(listDate.Value, saveStart.Value, onScreen) ? "FM was still making the game" : "FM's menu bar is there, so it counts")}" : "")}"
                                             : "mem: the save's first day can't be read");
                    }
                    var (staff, staffByIdx, staffNote) = BuildStaff(staffByType, gen);
                    if (gen != Generation) return;
                    // 0.10.28 (tabs that come back): staff by unique id, the shared ones left out of the lookup as for players
                    var staffByUid = new Dictionary<int, StaffInfo>(staff.Length);
                    var staffDupUids = new HashSet<int>();
                    foreach (var s in staff)
                    {
                        if (s.Uid <= 0) continue;
                        if (!staffByUid.ContainsKey(s.Uid)) staffByUid[s.Uid] = s;
                        else staffDupUids.Add(s.Uid);
                    }
                    if (dupUids.Count + staffDupUids.Count > 0)
                        Q($"mem: {dupUids.Count + staffDupUids.Count:N0} unique ids appear twice - left out of the uid lookup ({dupUids.Count:N0} player, {staffDupUids.Count:N0} staff)");
                    var qb = new byte[1];
                    var jb = new byte[0x28];
                    foreach (var s in staff)
                    {
                        var nat = NationAt(ReadI64(s.Ptr + 0x68), nations);
                        if (nat != null) { s.Nation = nat.Id; nat.Staff++; }
                        if (Read(s.Ptr + 0x13C, qb, 1)) s.Qual = (sbyte)qb[0];   // coaching qualification (the rating scale ignores the unqualified)
                        if (Read(s.Ptr + OffFemale, qb, 1)) s.Female = (qb[0] & FemaleBit) != 0;
                        long job = ReadI64(s.Ptr + OffJob);   // 0.10.26: his job (RoleJudges)
                        if (job > 0x10000 && Read(job, jb, jb.Length)) { s.JobTeam = BitConverter.ToInt64(jb, 0x10); s.JobType = jb[0x26]; }
                    }
                    string scale = staff.Length > 0 ? FM27CAPA.Staff.SetScale(staff) : "";
                    // one entry per nation id (two objects with one id would be a layout surprise: keep the first)
                    var natById = new Dictionary<int, NationInfo>();
                    foreach (var n in nations.Values) if (n != null && !natById.ContainsKey(n.Id)) natById[n.Id] = n;
                    var natList = natById.Values.OrderBy(n => n.Name, StringComparer.OrdinalIgnoreCase).ToArray();
                    int noNation = list.Count(x => x.Nation < 0) + staff.Count(x => x.Nation < 0);
                    // clubs: only objects of the clubs' own type (the type nearly all of them share) count
                    long clubVt = playerClub.Values.GroupBy(c => c.Vt).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault();
                    var clubById = new Dictionary<int, ClubInfo>();
                    int otherType = 0, dupClubObjects = 0;
                    foreach (var (pl, c) in playerClub)
                    {
                        if (c.Vt != clubVt) { otherType++; continue; }
                        if (clubById.TryGetValue(c.Id, out var known))
                        {
                            if (!ReferenceEquals(known, c)) dupClubObjects++;   // two objects, one id: keep the first, the player is still that club's
                            pl.Club = c.Id;
                            known.Players++;
                            continue;
                        }
                        clubById[c.Id] = c;
                        pl.Club = c.Id;
                        c.Players++;
                    }
                    foreach (var (pl, c) in contractClub) if (c.Vt == clubVt) pl.ContractClub = clubById.TryGetValue(c.Id, out var kc) ? kc.Id : c.Id;
                    string reserveNote = ReadReserveTeams(places, clubById, clubVt, list);
                    foreach (var g in list.Where(x => x.Club >= 0).GroupBy(x => x.Club))
                    {
                        var gc = clubById[g.Key];
                        gc.Strength = g.Select(x => (double)x.Rec.CA).OrderByDescending(x => x).Take(11).Average();
                        gc.Female = g.Count(x => x.Female) * 2 > g.Count();   // a women's club (0.10.8)
                    }
                    var clubList = clubById.Values.OrderByDescending(c => c.Strength).ThenBy(c => c.Name).ToArray();
                    int noClub = list.Count(x => x.Club < 0);
                    // leagues (0.9.6): each club's first-team league (one object per league id), its clubs strongest first
                    var leagueById = new Dictionary<int, LeagueInfo>();
                    foreach (var c in clubList)
                    {
                        var lg = c.LeagueRef;
                        if (lg == null) continue;
                        if (!leagueById.TryGetValue(lg.Id, out var keptLeague)) leagueById[lg.Id] = keptLeague = lg;
                        c.League = keptLeague.Id;
                    }
                    foreach (var g in clubList.Where(c => c.League >= 0).GroupBy(c => c.League))
                    {
                        var lg = leagueById[g.Key];
                        lg.Clubs = g.Select(c => c.Id).ToArray();   // clubList is strongest first already
                        lg.Players = g.Sum(c => c.Players);
                        lg.Strength = g.Average(c => c.Strength);
                        lg.Female = g.Count(c => c.Female) * 2 > g.Count();
                    }
                    // B sides in a senior league of their own (Jong Ajax: Eerste Divisie): their players match that league too
                    foreach (var (pl, own) in ownLeagueOf)
                    {
                        if (pl.Club < 0 || !leagueById.TryGetValue(own.Id, out var kept)) continue;
                        pl.TeamLeague = kept.Id;
                        if (clubById.TryGetValue(pl.Club, out var pc0) && pc0.League == kept.Id) continue;
                        kept.Players++;
                        kept.OtherTeamPlayers++;
                    }
                    var leagueList = leagueById.Values.Where(l => l.Clubs.Length > 0).OrderByDescending(l => l.Strength).ThenBy(l => l.Name).ToArray();
                    DateTime? latestStart = leagueList.Max(l => l.Start);
                    // 0.10.13: a re-read of the same table that finds under half the players read from it before: FM moved
                    // the table and its old memory holds something else now - find the table again (spares from the old list)
                    var prev = _snap;
                    if (prev != null && prev.Gen == gen && list.Count < prev.All.Length / 2)
                    {
                        _tableLost = true;
                        Q($"mem: list read again found only {list.Count} of {prev.All.Length} players - the table moved, looking for it again");
                        return;
                    }
                    // 0.10.28, CA history: the baseline and every player's CaChg, before the list is seen. In its own try: any
                    // failure leaves every player NoChg and the list publishes as before
                    HistInfo hist;
                    History.Work histWork = null;
                    try
                    {
                        hist = History.BeforePublish(list, byUid, new History.ListRead
                        {
                            Date = listDate, Start = saveStart, OnScreen = onScreen, DateFrom = dateFrom, Partial = partial, Gen = gen, Image = image, Stamp = stamp, Enabled = histOn, Months = histMonths,
                        }, out histWork);
                    }
                    catch (Exception e)
                    {
                        hist = new HistInfo { State = HistState.Failed, Why = History.WhyFailed, ListDate = listDate, DateFrom = dateFrom };
                        hist.SetSaved(-1, History.NotSaved(HistState.Failed));
                        histWork = null;
                        Q("history: failed before the list was shown - " + History.Scrub(e.ToString()));
                    }
                    // the getters also check Gen, so a publish racing an Invalidate is never shown
                    _snap = new Snap
                    {
                        Gen = gen, Version = Interlocked.Increment(ref _indexVersion), All = list.ToArray(), ByIndex = byIndex, ByUid = byUid,
                        DupUids = dupUids, StaffByUid = staffByUid, StaffDupUids = staffDupUids,   // 0.10.28
                        Staff = staff, StaffByIndex = staffByIdx, Nations = natList, NationById = natById,
                        // 0.10.28: a list read before FM's top-bar date showed takes FM's exact memory date (RereadIfNewMonth
                        // then compares months with the date of the read, not with the first NFHub open)
                        Clubs = clubList, ClubById = clubById, BuiltAt = DateTime.UtcNow, GameDay = gameDay ?? (dateFrom == 1 ? listDate : null),
                        Leagues = leagueList, LeagueById = leagueById, LatestSeasonStart = latestStart, Hist = hist,
                    };
                    if (scale.Length > 0) Q("mem: staff job ratings - 20 = " + scale);
                    try
                    {
                        // 0.10.22: newgens (person +0x18 bit 0x08), and the people FM made in this FM session (0 at +0x10
                        // until the save is loaded again): do the ones made in this session carry the newgen bit at once?
                        var ng = list.Where(x => x.Newgen).ToList();
                        var made = list.Where(x => x.MadeThisSession).ToList();
                        uint ngLow = ng.Count > 0 ? ng.Min(x => (uint)x.Uid) : uint.MaxValue;
                        Q($"mem: newgens (person +0x18 bit 0x08): {ng.Count:N0} players" +
                          (ng.Count > 0 ? $" (unique ids {ng.Min(x => (uint)x.Uid):N0}..{ng.Max(x => (uint)x.Uid):N0}, born {ng.Min(x => x.Rec.DobYear)}-{ng.Max(x => x.Rec.DobYear)})" : "") +
                          $"; database players with a unique id at or above the lowest newgen's: {list.Count(x => !x.Newgen && (uint)x.Uid >= ngLow):N0}" +
                          $"; made in this FM session (0 at +0x10): {made.Count:N0} players, {made.Count(x => x.Newgen):N0} of them with the newgen bit, {staffMade:N0} staff");
                    }
                    catch (Exception e) { Q("mem: newgen count failed " + e.Message); }   // a log line only: never the index
                    // 0.10.25: the players the list missed before (MemClasses.cs, SecondUidOk)
                    Q($"mem: player classes - {list.Count - classPlayers.Values.Sum():N0} {PlayerClassName ?? "player type"}" +
                      string.Concat(classPlayers.Select(kv => $", {kv.Value:N0} of type {kv.Key:X} (player data 0x{KnownShift(kv.Key):X} further down)")) +
                      (classBad > 0 ? $", {classBad:N0} of another player class that didn't read as players" : "") +
                      $"; second unique id 2,100,000,000 or more: {list.Count(x => x.MadeId):N0} players, {staffMadeId:N0} staff-like records (before the staff type is picked)");
                    Q(reserveNote);
                    Q($"mem: gender (person +0x19 bit 0x10): {list.Count(x => x.Female):N0} women and {list.Count(x => !x.Female):N0} men players, " +
                      $"{staff.Count(x => x.Female):N0} women and {staff.Count(x => !x.Female):N0} men staff; {clubList.Count(c => c.Female):N0} women's clubs, {leagueList.Count(l => l.Female):N0} women's leagues");
                    Q($"mem: index built - {list.Count} players ({list.Count(x => x.EndYear > 0)} contract end dates, {list.Count(x => x.EndYear < 0)} without one; " +
                      $"{list.Count(x => x.Pers != 0)} with personality values; {list.Count(x => (x.Listed & PlayerInfo.ListedTransfer) != 0)} transfer listed, " +
                      $"{list.Count(x => (x.Listed & PlayerInfo.ListedLoan) != 0)} listed for loan), {staff.Length} staff{staffNote}, {natList.Length} nations{(noNation > 0 ? $" ({noNation} people without one)" : "")}, " +
                      $"{clubList.Length} clubs in {leagueList.Length} leagues ({clubList.Count(c => c.League < 0)} clubs without one, {clubList.Count(c => c.Country >= 0)} with a country; {noClub} players without a club{(otherType > 0 ? $", {otherType} contracts to non-club objects ignored" : "")}{(dupClubObjects > 0 ? $", {dupClubObjects} on a second object of a known club" : "")}) ({(hi - lo) / 8} slots scanned{(dups > 0 ? $", {dups} listed twice" : "")}) in {(DateTime.UtcNow - t0).TotalSeconds:0.0}s");
                    // 0.10.28: this list's CA reading to disk, after it is shown (its own try: never "mem: index failed";
                    // _indexBuilding stays set meanwhile, so no other read starts)
                    try { History.AfterPublish(hist, histWork, gen); }
                    catch (Exception e) { Q("history: write failed - " + History.Scrub(e.ToString())); }
                }
                catch (Exception e) { Q("mem: index failed " + e); }
                finally { _indexBuilding = false; }
            }) { IsBackground = true, Name = "FM27CAPA-index", Priority = ThreadPriority.BelowNormal }.Start();
        }

        /// FM's class of staff members (the RTTI name behind the type pointer; MemClasses.cs).
        const string StaffClass = "ACTUAL_NON_PLAYER";

        /// Person classes that are never staff, though many of their records pass ParseStaff (the fallback skips them).
        /// 14 Dec 2026, the user's Leeds save (only the English Premier League loaded): ACTUAL_PERSON_BASE held 102,111
        /// light records of the people of the nations not loaded, and the ~32,700 of them that passed ParseStaff beat
        /// FM's 19,597 ACTUAL_NON_PLAYER staff - NFHub's staff list was those strangers (no staff on FM's screens found).
        static readonly HashSet<string> NotStaffClasses = new(StringComparer.Ordinal)
        {
            "ACTUAL_PERSON_BASE", "RETIRED_PERSON_NAME_STRINGS", "RETIRED_PERSON_NAME_POINTERS", "VIRTUAL_PLAYER",
            "AGENT", "JOURNALIST", "OFFICIAL", "SUPPORT_STAFF",   // SUPPORT_STAFF: not built on ACTUAL_NON_PLAYER, its person part 0x88 in (staff: 0x100)
        };

        /// Staff from the candidates collected during the table pass, names read for the picked type only:
        /// 1. 0.10.28: the type whose FM class is ACTUAL_NON_PLAYER (FM's staff), with 20+ valid staff records and 4 of
        ///    5 of the first 50 named - whatever other type has more records (the Leeds save above);
        /// 2. else the old rule: the type with the most valid staff records whose names resolve (1,000+, 40 of the first
        ///    50 named), skipping the classes in NotStaffClasses (types whose class can't be read still count).
        /// One log line names the pick and the other staff-like types with their counts.
        static (StaffInfo[] list, Dictionary<int, StaffInfo> byIndex, string note) BuildStaff(
            Dictionary<long, List<(int idx, int uid, long p, StaffRecord r)>> byType, int gen)
        {
            var empty = (Array.Empty<StaffInfo>(), new Dictionary<int, StaffInfo>(), "");
            try
            {
                var classOf = new Dictionary<long, string>();
                foreach (var t in byType.Keys)
                {
                    string c = null;
                    try { c = ClassOf(t, out _); } catch { }
                    classOf[t] = c == null ? null : Pretty(c);
                }
                var ordered = byType.OrderByDescending(k => k.Value.Count).ToList();
                List<(int idx, int uid, long p, StaffRecord r)> best = null;
                long bestType = 0;
                string how = null, why = StaffClass + " not found";
                foreach (var kv in ordered)
                {
                    if (classOf[kv.Key] != StaffClass) continue;
                    if (kv.Value.Count < 20) { why = $"{StaffClass} has only {kv.Value.Count} staff records"; break; }
                    int sample = Math.Min(50, kv.Value.Count);
                    int named = kv.Value.Take(sample).Count(x => NameOf(x.p) != null);
                    if (named * 5 >= sample * 4) { best = kv.Value; bestType = kv.Key; how = "by FM's class name"; }
                    else why = $"{StaffClass} {kv.Value.Count:N0} records but only {named} of {sample} named";
                    break;   // one staff class: the biggest type of that name decides
                }
                if (best == null)
                    foreach (var kv in ordered)
                    {
                        if (kv.Value.Count < 1000) break;
                        if (classOf[kv.Key] != null && NotStaffClasses.Contains(classOf[kv.Key])) continue;
                        int named = kv.Value.Take(50).Count(x => NameOf(x.p) != null);
                        if (named >= 40) { best = kv.Value; bestType = kv.Key; how = "the most staff-like records (old rule: " + why + ")"; break; }
                    }
                string Label(long t) => (classOf[t] ?? "type " + t.ToString("X"));
                var others = ordered.Where(kv => kv.Key != bestType).Take(8).Select(kv => $"{Label(kv.Key)} {kv.Value.Count:N0}").ToList();
                int moreTypes = ordered.Count - (best == null ? 0 : 1) - others.Count;
                string rest = others.Count == 0 ? "none" : string.Join(", ", others) + (moreTypes > 0 ? $" and {moreTypes} more" : "");
                Q(best == null
                    ? $"mem: staff type not recognised ({why}) - staff-like records per type: {rest}"
                    : $"mem: staff type {Label(bestType)} ({best.Count:N0} staff records), picked {how}; other staff-like types: {rest}");
                if (best == null) return (empty.Item1, empty.Item2, " (staff type not recognised)");
                var list = new List<StaffInfo>(best.Count);
                var map = new Dictionary<int, StaffInfo>(best.Count);
                foreach (var (idx, uid, p, r) in best)
                {
                    if (gen != Generation) return empty;
                    if (map.ContainsKey(idx)) continue;
                    ReadNames(p, out var first, out var last, out var full, out var common);
                    string formal = ((first ?? "") + " " + (last ?? "")).Trim();
                    string name = string.IsNullOrEmpty(common) ? formal : common;
                    if (name.Length == 0) continue;
                    var s = new StaffInfo
                    {
                        Index = idx, Uid = uid, Ptr = p, Rec = r, First = first, Last = last, Full = full, Common = common, Name = name,
                        Search = FoldText(name + " " + formal + " " + (full ?? "")),   // the same as players: full name searchable too
                    };
                    list.Add(s);
                    map[idx] = s;
                }
                return (list.ToArray(), map, "");
            }
            catch (Exception e) { Q("mem: staff index failed " + e.Message); return empty; }
        }

        // ------------------------------------------------------------ early start

        static volatile bool _bootstrapping;
        public static int LastUid { get; private set; } = -1;
        public static int LastIndex { get; private set; } = -1;

        /// Try to find the table from a player remembered from an earlier session, before
        /// any player is on screen. A miss (e.g. still in the main menu) quietly goes back to Idle.
        /// No game Index is known this session, so no index offset is derived (-1).
        public static void BeginBootstrap(int uid, int index)
        {
            if (_disabled || _status != Status.Idle || uid <= 0) return;
            _bootstrapping = true;
            _status = Status.Searching;
            int ep = _epoch;
            new Thread(() => Discover(uid, -1, null, ep)) { IsBackground = true, Name = "FM27CAPA-boot", Priority = ThreadPriority.BelowNormal }.Start();
        }
    }
}
