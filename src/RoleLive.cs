using System;
using System.Linq;
using System.Runtime.InteropServices;

namespace FM27CAPA
{
    /// The save's values RoleModel measures with (0.9.9, read-only; research 3 Dec 2026).
    static partial class MemReader
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandleW(string name);

        static long _pluginBase;
        /// game_plugin.dll in memory, 0 until FM has loaded it (the test harness sets it for the FM it reads).
        public static long PluginBase
        {
            get { if (_pluginBase == 0) _pluginBase = (long)GetModuleHandleW("game_plugin.dll"); return _pluginBase; }
            set { _pluginBase = value; }
        }

        const uint WorkedOutImage = 407478272;   // SizeOfImage of the build this was worked out on (25 Nov 2026)
        static uint _image, _stamp;
        static bool _imageLogged;

        /// game_plugin.dll's SizeOfImage (0 while unreadable); its TimeDateStamp in PluginStamp. Read once.
        public static uint PluginImage()
        {
            if (_image != 0) return _image;
            var b = new byte[4];
            long gp = PluginBase;
            if (gp == 0 || !Read(gp + 0x3C, b, 4)) return 0;
            long nt = gp + BitConverter.ToInt32(b, 0);
            if (!Read(nt + 0x50, b, 4)) return 0;
            uint img = BitConverter.ToUInt32(b, 0);
            if (Read(nt + 8, b, 4)) _stamp = BitConverter.ToUInt32(b, 0);
            _image = img;
            return img;
        }
        public static uint PluginStamp => _stamp;

        /// 0.10.26: where the role formula's values sit in game_plugin.dll, per FM build (offsets from its base). The
        /// worked-out build, and FM's 9 Dec 2026 build (image 402,440,192, stamp 0x6B132166: read from the file on disk
        /// and checked in a live save on 13 Dec 2026 - with these values and the judges below, 6,408 of 6,409 of FM's
        /// own role numbers matched). Start: the save's start date (+StartOff behind the pointer), which FM's form
        /// (day 101) and play-style (day 300) terms count from. HomeOff: the club's home-nation value behind club +0x108.
        /// Judges: the judge inputs (RoleJudges) are known for this build. Another build: none of this is read.
        /// 0.10.28: FM's 15 Dec 2026 build (image 412,086,272, stamp 0x6B1BD38E) is the 9 Dec code moved a little: the form
        /// function (0x31BCC30) and the role and judge functions saved from the 9 Dec build match it instruction for
        /// instruction in the file on disk (same record offsets, home value still +0x1E8; three protected helpers they call
        /// were re-scrambled but read the same offsets), and the three values were read in a live save (26 Aug 2026;
        /// 442,776 ratings averaging 6.743; save start 13 Jul 2026).
        sealed class RoleAddrs { public uint Image, Stamp; public long Date, Avg, Start; public int StartOff, HomeOff; public bool Judges; }
        static readonly RoleAddrs[] KnownAddrs =
        {
            new RoleAddrs { Image = WorkedOutImage, Date = 0x58268E0, Avg = 0x586FB10, Start = 0x5883120, StartOff = 0x164, HomeOff = 0x1C8 },
            new RoleAddrs { Image = 402440192, Stamp = 0x6B132166, Date = 0x5883560, Avg = 0x58CCA68, Start = 0x58DFDE8, StartOff = 0x154, HomeOff = 0x1E8, Judges = true },
            new RoleAddrs { Image = 412086272, Stamp = 0x6B1BD38E, Date = 0x5884560, Avg = 0x58CDA68, Start = 0x58E0DE8, StartOff = 0x154, HomeOff = 0x1E8, Judges = true },   // 0.10.28: FM's 15 Dec 2026 update
        };

        /// This FM build's addresses, null for a build NFHub doesn't know.
        static RoleAddrs Addrs
        {
            get
            {
                uint img = PluginImage();
                foreach (var a in KnownAddrs) if (img != 0 && a.Image == img && (a.Stamp == 0 || a.Stamp == _stamp)) return a;
                return null;
            }
        }

        /// 0.10.28, CA history (History.cs): where FM's in-game date sits on a build whose addresses are known
        /// (game_plugin.dll + Addrs.Date, the date ReadFormBase reads), 0 on another build or before game_plugin.dll is
        /// loaded. Main thread (Addrs reads the dll's header once and keeps it); never logs (RoleBuildKnown does).
        public static long GameDateAddr()
        {
            var a = Addrs;
            long gp = PluginBase;
            return a == null || gp == 0 ? 0 : gp + a.Date;
        }

        /// 0.10.28: FM's date at addr (from GameDateAddr) read the way ReadFormBase reads it - u16 day of year & 0x1FF,
        /// u16 year - with its checks (day 1-366, year 2020-2200). One 4-byte read: any thread.
        public static bool ReadGameDateAt(long addr, out int year, out int day)
        {
            year = day = 0;
            if (addr == 0) return false;
            var b = new byte[4];
            if (!Read(addr, b, 4)) return false;
            int d = BitConverter.ToUInt16(b, 0) & 0x1FF, y = BitConverter.ToUInt16(b, 2);
            if (d < 1 || d > 366 || y < 2020 || y > 2200) return false;
            year = y;
            day = d;
            return true;
        }

        /// 1.0.1 (N1): where FM keeps the save's first day (the pointer's address and the offset behind it: the start date
        /// ReadFormBase counts from), 0 on another build or before game_plugin.dll is loaded. Main thread, as GameDateAddr.
        /// It is the save's start, not the season's: logs of one career show day 0 on 13 Jul 2026 and day 526 / 579 / 586 in
        /// Dec 2027 - Feb 2028.
        public static long SaveStartAddr(out int off)
        {
            var a = Addrs;
            long gp = PluginBase;
            off = a?.StartOff ?? 0;
            return a == null || gp == 0 ? 0 : gp + a.Start;
        }

        /// 1.0.1 (N1): the save's first day (addr and off from SaveStartAddr), with ReadGameDateAt's checks. Two small reads: any
        /// thread.
        public static bool ReadSaveStartAt(long addr, int off, out int year, out int day)
        {
            year = day = 0;
            long p = addr == 0 ? 0 : ReadI64(addr);
            return p > 0x10000 && ReadGameDateAt(p + off, out year, out day);
        }

        /// 1.0.1 (N1): FM's date stands long before the save's first day now (History.LongBefore): it is still making the game.
        /// False when either can't be read, and when they are more than 3 years apart (a misread, as for a list's own date).
        /// Main thread, three small reads.
        public static bool BeforeFirstDay()
        {
            long start = SaveStartAddr(out int off);
            if (!ReadGameDateAt(GameDateAddr(), out int y, out int d) || !ReadSaveStartAt(start, off, out int sy, out int sd)) return false;
            DateTime? now = History.ToDate(y, d), first = History.ToDate(sy, sd);
            return now.HasValue && first.HasValue && History.LongBefore(now.Value, first.Value) && first <= now.Value.AddYears(3);
        }

        /// 1.0.1 (N1), for capa.log: FM's date and the save's first day as they stand in memory now.
        public static string DatesNow()
        {
            long start = SaveStartAddr(out int off);
            string date = ReadGameDateAt(GameDateAddr(), out int y, out int d) ? History.ToDate(y, d)?.ToString("yyyy-MM-dd") : null;
            string first = ReadSaveStartAt(start, off, out y, out d) ? History.ToDate(y, d)?.ToString("yyyy-MM-dd") : null;
            return $"FM's date {date ?? "not readable"}, the save's first day {first ?? "not readable"}";
        }

        /// FM is the build the formula and the addresses in game_plugin.dll belong to. On another build (0.10.19) those
        /// addresses are never read: the date comes from FM's top bar, and NFHub's numbers are shown only once they
        /// agree with FM's own (HubRoles), because a moved field would give a plausible but wrong number.
        public static bool RoleBuildKnown
        {
            get
            {
                uint img = PluginImage();
                bool known = img == WorkedOutImage;
                if (!known && img != 0 && !_imageLogged)
                {
                    _imageLogged = true;
                    Log.W(Addrs != null
                        ? $"NFHub role model: game_plugin.dll image {img} (0x{img:X}, stamp 0x{_stamp:X}) isn't the build the formula was worked out on ({WorkedOutImage}), but its addresses are known (0.10.26): FM's date, average rating and save start are read from memory, with FM's judges; NFHub's numbers are checked against FM's own before any is shown"
                        : $"NFHub role model: game_plugin.dll image {img} (0x{img:X}, stamp 0x{_stamp:X}) isn't the build the formula was worked out on ({WorkedOutImage}): FM's date comes from its top bar, and NFHub's numbers are checked against FM's own before any is shown");
                }
                return known;
            }
        }

        /// What role numbers are measured against for the manager's team (a first team's id) and a player (his person
        /// object), or null and why. Club: first team +0x30; its value for the reference = int32 at
        /// [[club+0x100]+0xC4] (FM refreshes it about every ten days). 65 clubs have a second value for players of the
        /// club's own nation, int32 at [[club+0x108]+0x1C8] (0x1137630; Al-Jazira 8171 instead of 27261, Man City
        /// none). League level = int16 at [league+0x188] / 10.
        /// 0.10.19: a team that is no club's first team (a national team) gets a Save without a reference (NoClub): the
        /// scores are worked out, and HubRoles learns the reference from FM's own numbers before any is shown.
        public static RoleModel.Save ReadRoleSave(int teamId, long person, out string why)
        {
            why = null;
            if (teamId < 0) { why = "the manager has no team"; return null; }
            bool known = RoleBuildKnown;
            var club = Clubs?.FirstOrDefault(c => c.FirstTeam != 0 && c.FirstTeamId == teamId);
            if (club == null)
            {
                var n = new RoleModel.Save { Reference = 0, Level = 0, Known = known, NoClub = true, NoTeamForm = true };
                if (!ReadFormBase(n, known, out string nform)) { why = nform; return null; }
                n.Text = $"team {teamId} (no club's first team: a national team?): reference learned from FM's own numbers, {nform}";
                return n;
            }
            var b = new byte[0x58];
            if (!Read(club.FirstTeam, b, b.Length) || BitConverter.ToInt32(b, 8) != teamId || b[0x28] != 0)
            {
                why = "the team object moved";
                return null;
            }
            long c0 = BitConverter.ToInt64(b, 0x30), league = BitConverter.ToInt64(b, 0x50);
            var v = new byte[4];
            if (!Read(ReadI64(c0 + 0x100) + 0xC4, v, 4)) { why = "no club value"; return null; }
            int value = BitConverter.ToInt32(v, 0);
            bool home = Read(ReadI64(c0 + 0x108) + HomeOff, v, 4) && BitConverter.ToInt32(v, 0) > 0 && IsHome(person, c0);
            if (home) value = BitConverter.ToInt32(v, 0);
            if (value < 1000 || value > 100000) { why = $"club value {value}"; return null; }
            int level = 0;
            if (league != 0)
            {
                if (!Read(league + 0x188, v, 2)) { why = "no league level"; return null; }
                level = Math.Max(1, BitConverter.ToInt16(v, 0) / 10);
                if (level > 30) { why = $"league level {level}"; return null; }
            }
            var s = new RoleModel.Save { Reference = RoleModel.Reference(value), Level = level, Known = known };
            if (!ReadFormBase(s, known, out string form)) { why = form; return null; }
            string judges = SetJudges(s, club.FirstTeam, c0, club.Id);
            s.Text = $"{club.Short}: club value {value}{(home ? " (home nation)" : "")}, reference {s.Reference}, league level {level}, {form}{judges}";
            return s;
        }

        /// The club's home-nation value: behind club +0x108 at +0x1E8 on FM's 9 Dec 2026 build (+0x1C8 there is 0 for
        /// every club; +0x1E8 holds -1 or the value, Al-Hilal-type clubs), +0x1C8 on the worked-out one and others.
        static int HomeOff => Addrs?.HomeOff ?? 0x1C8;

        /// 0.10.23, the role search's list: what ReadRoleSave reads for the manager's team, read once for a whole page
        /// (not once per player): the Save without a reference, the club object, its value and its home-nation value
        /// (ReferenceFor picks one per player). ReadRoleSave stays as it was - the player page's path, checked against
        /// FM's own numbers - so the same reads live in both; the list compares itself with the page in game
        /// ("NFHub role list check" in capa.log). Keep the two in step.
        /// ClubId: the ClubInfo id of the club (-1: no club, a national team) - whose own players FM rates itself.
        public sealed class RoleTeam { public RoleModel.Save Save; public long Club; public int Value, HomeValue, ClubId = -1; public string Short; }

        public static RoleTeam ReadRoleTeam(int teamId, out string why)
        {
            why = null;
            if (teamId < 0) { why = "the manager has no team"; return null; }
            bool known = RoleBuildKnown;
            var club = Clubs?.FirstOrDefault(c => c.FirstTeam != 0 && c.FirstTeamId == teamId);
            if (club == null)
            {
                var n = new RoleModel.Save { Reference = 0, Level = 0, Known = known, NoClub = true, NoTeamForm = true };
                if (!ReadFormBase(n, known, out string nform)) { why = nform; return null; }
                n.Text = $"team {teamId} (no club's first team: a national team?), {nform}";
                return new RoleTeam { Save = n };
            }
            var b = new byte[0x58];
            if (!Read(club.FirstTeam, b, b.Length) || BitConverter.ToInt32(b, 8) != teamId || b[0x28] != 0)
            {
                why = "the team object moved";
                return null;
            }
            long c0 = BitConverter.ToInt64(b, 0x30), league = BitConverter.ToInt64(b, 0x50);
            var v = new byte[4];
            if (!Read(ReadI64(c0 + 0x100) + 0xC4, v, 4)) { why = "no club value"; return null; }
            int value = BitConverter.ToInt32(v, 0);
            int home = Read(ReadI64(c0 + 0x108) + HomeOff, v, 4) ? Math.Max(0, BitConverter.ToInt32(v, 0)) : 0;
            int level = 0;
            if (league != 0)
            {
                if (!Read(league + 0x188, v, 2)) { why = "no league level"; return null; }
                level = Math.Max(1, BitConverter.ToInt16(v, 0) / 10);
                if (level > 30) { why = $"league level {level}"; return null; }
            }
            var s = new RoleModel.Save { Reference = value >= 1000 && value <= 100000 ? RoleModel.Reference(value) : 0, Level = level, Known = known };
            if (!ReadFormBase(s, known, out string form)) { why = form; return null; }
            string judges = SetJudges(s, club.FirstTeam, c0, club.Id);
            s.Text = $"{club.Short}: club value {value}{(home > 0 ? $" (home nation {home})" : "")}, league level {level}, {form}{judges}";
            return new RoleTeam { Save = s, Club = c0, Value = value, HomeValue = home, ClubId = club.Id, Short = club.Short };
        }

        /// The reference one player of a club team is measured against (as ReadRoleSave): the club's home-nation value
        /// for a player of its own nation when it has one, else the club value; -1 when that value is out of range.
        public static int ReferenceFor(RoleTeam t, long person, out bool home)
        {
            home = t.Club != 0 && t.HomeValue > 0 && person != 0 && IsHome(person, t.Club);
            int v = home ? t.HomeValue : t.Value;
            return v >= 1000 && v <= 100000 ? RoleModel.Reference(v) : -1;
        }

        /// Not a foreigner at the club: his first nation (P+0x68) or another one of his (the vector behind P+0x78:
        /// 16-byte entries with a nation pointer, kind 8 at +0xA, type 9 / 0x65 / 0x6D at +0xB, not 0x58 at +0xD) is the
        /// club's country (+0xD8) or the country it plays for (+0xE8; Wellington Phoenix: Australia / New Zealand).
        /// FM's own test (0xFD7280) also has special cases for Saudi Arabia and China, which are left out.
        static bool IsHome(long person, long club)
        {
            long a = ReadI64(club + 0xD8), b = ReadI64(club + 0xE8);
            bool Own(long n) => n != 0 && (n == a || n == b);
            if (Own(ReadI64(person + 0x68))) return true;
            var v = new byte[16];
            long vec = ReadI64(person + 0x78);
            if (vec == 0 || !Read(vec, v, 16)) return false;
            long first = BitConverter.ToInt64(v, 0), last = BitConverter.ToInt64(v, 8);
            if (first == 0 || last < first || last - first > 0x4000) return false;
            for (long x = first; x + 16 <= last; x += 16)
            {
                if (!Read(x, v, 16)) return false;
                if (v[0xA] == 8 && (v[0xB] == 9 || v[0xB] == 0x65 || v[0xB] == 0x6D) && v[0xD] != 0x58 && Own(BitConverter.ToInt64(v, 0))) return true;
            }
            return false;
        }

        /// FM's date, and the rating form is measured against: 7.0 in the first 101 days of the save if the game's
        /// average rating is below 6.8, else that average + 0.2 (0x3146EF0; 0x31BC8C0 on the 9 Dec 2026 build). 0.10.26:
        /// the play-style term is on from day 300 of the save (StyleOn) on a build whose judges are known.
        /// Another FM build (no known addresses, 0.10.19): nothing is read from game_plugin.dll - the date is FM's top-bar
        /// date and form is measured against 7.0 (what the formula gives with its own fallback average of 6.8).
        static bool ReadFormBase(RoleModel.Save s, bool known, out string how)
        {
            var a = Addrs;
            if (a == null)
            {
                var t = GameDate.Today;
                if (t == null || !GameDate.FromFm) { how = "waiting for FM's top-bar date (another FM build: the date isn't read from memory)"; return false; }
                s.Day = t.Value.DayOfYear;
                s.Year = t.Value.Year;
                s.FormBase = 7.0f;
                how = "another FM build: date from FM's top bar, form against 7.000";
                return true;
            }
            how = "FM's date or average rating isn't readable";
            long gp = PluginBase;
            byte[] b = new byte[0x18], today = new byte[4], start = new byte[4];
            if (gp == 0 || !Read(ReadI64(gp + a.Avg), b, 0x18) || !Read(gp + a.Date, today, 4) || !Read(ReadI64(gp + a.Start) + a.StartOff, start, 4)) return false;
            s.Day = BitConverter.ToUInt16(today, 0) & 0x1FF;
            s.Year = BitConverter.ToUInt16(today, 2);
            if (s.Day < 1 || s.Day > 366 || s.Year < 2020 || s.Year > 2200) return false;
            int n2 = BitConverter.ToInt32(b, 0x14), n1 = BitConverter.ToInt32(b, 0x0C);
            double avg = n2 >= 501 ? (double)BitConverter.ToInt32(b, 0x10) / n2 : n1 >= 501 ? (double)BitConverter.ToInt32(b, 8) / n1 : 6.8;
            if (!(avg >= 4.0 && avg <= 9.5)) avg = 6.8;
            float f = (float)avg;
            int sy = BitConverter.ToUInt16(start, 2);
            int days = (s.Year - sy) * 365 + s.Day - (BitConverter.ToUInt16(start, 0) & 0x1FF);
            s.FormBase = days < 101 && f < 6.8f ? 7.0f : f + 0.2f;
            s.StyleOn = a.Judges && sy >= 1900 && sy <= s.Year && days >= 300;   // an odd start date: no play style
            how = $"day {days} of the save, average rating {f:0.000}, form against {s.FormBase:0.000}{(a.Judges ? $", play style {(s.StyleOn ? "on" : "off (before day 300)")}" : "")}";
            return true;
        }

        /// The player's last 16 match ratings (form record behind P-0x180, 16 words at +0x88), or null.
        /// 0.10.25: a "player + staff" person keeps it further down (P-0x278; MemClasses.cs).
        public static ushort[] ReadForm(long p, int uid)
        {
            var b = new byte[32];
            // 0.10.22: +0x10 may be 0 (people FM made during the save, 0.10.14); their numbers had no form before
            if (p == 0 || uid <= 0 || !Read(p + 0x0C, b, 8) || BitConverter.ToInt32(b, 0) != uid || !SecondUidOk(uid, BitConverter.ToInt32(b, 4))) return null;
            long rec = ReadI64(p - ShiftAt(p) - 0x180);
            if (rec < 0x10000000 || !Read(rec + 0x88, b, 32)) return null;
            var w = new ushort[16];
            for (int i = 0; i < 16; i++) w[i] = BitConverter.ToUInt16(b, i * 2);
            return w;
        }
    }
}
