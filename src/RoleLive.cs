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

        const uint PluginImage = 407478272;   // SizeOfImage of the build this was worked out on (25 Nov 2026)

        /// FM is the build the formula and the addresses here belong to. Another build could have moved a field by a
        /// few bytes, and a neighbouring number would look plausible: then NFHub shows no numbers of its own.
        static bool KnownBuild()
        {
            var b = new byte[4];
            long gp = PluginBase;
            return gp != 0 && Read(gp + 0x3C, b, 4) && Read(gp + BitConverter.ToInt32(b, 0) + 0x50, b, 4)
                && BitConverter.ToUInt32(b, 0) == PluginImage;
        }

        /// What role numbers are measured against for the manager's team (a first team's id) and a player (his person
        /// object), or null and why. Club: first team +0x30; its value for the reference = int32 at
        /// [[club+0x100]+0xC4] (FM refreshes it about every ten days). 65 clubs have a second value for players of the
        /// club's own nation, int32 at [[club+0x108]+0x1C8] (0x1137630; Al-Jazira 8171 instead of 27261, Man City
        /// none). League level = int16 at [league+0x188] / 10.
        public static RoleModel.Save ReadRoleSave(int teamId, long person, out string why)
        {
            why = null;
            if (!KnownBuild()) { why = "another FM build: the formula isn't checked on it"; return null; }
            var club = Clubs?.FirstOrDefault(c => c.FirstTeam != 0 && c.FirstTeamId == teamId);
            if (club == null) { why = $"team {teamId} isn't a club's first team"; return null; }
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
            bool home = Read(ReadI64(c0 + 0x108) + 0x1C8, v, 4) && BitConverter.ToInt32(v, 0) > 0 && IsHome(person, c0);
            if (home) value = BitConverter.ToInt32(v, 0);
            if (value < 1000 || value > 100000) { why = $"club value {value}"; return null; }
            int level = 0;
            if (league != 0)
            {
                if (!Read(league + 0x188, v, 2)) { why = "no league level"; return null; }
                level = Math.Max(1, BitConverter.ToInt16(v, 0) / 10);
                if (level > 30) { why = $"league level {level}"; return null; }
            }
            var s = new RoleModel.Save { Reference = RoleModel.Reference(value), Level = level };
            if (!ReadFormBase(s, out string form)) { why = form; return null; }
            s.Text = $"{club.Short}: club value {value}{(home ? " (home nation)" : "")}, reference {s.Reference}, league level {level}, {form}";
            return s;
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

        /// FM's date, and the rating form is measured against: 7.0 in the first 101 days of FM's season if the game's
        /// average rating is below 6.8, else that average + 0.2 (0x3146EF0).
        static bool ReadFormBase(RoleModel.Save s, out string how)
        {
            how = "FM's date or average rating isn't readable";
            long gp = PluginBase;
            byte[] b = new byte[0x18], today = new byte[4], start = new byte[4];
            if (!Read(ReadI64(gp + 0x586FB10), b, 0x18) || !Read(gp + 0x58268E0, today, 4) || !Read(ReadI64(gp + 0x5883120) + 0x164, start, 4)) return false;
            s.Day = BitConverter.ToUInt16(today, 0) & 0x1FF;
            s.Year = BitConverter.ToUInt16(today, 2);
            if (s.Day < 1 || s.Day > 366 || s.Year < 2020 || s.Year > 2200) return false;
            int n2 = BitConverter.ToInt32(b, 0x14), n1 = BitConverter.ToInt32(b, 0x0C);
            double avg = n2 >= 501 ? (double)BitConverter.ToInt32(b, 0x10) / n2 : n1 >= 501 ? (double)BitConverter.ToInt32(b, 8) / n1 : 6.8;
            if (!(avg >= 4.0 && avg <= 9.5)) avg = 6.8;
            float f = (float)avg;
            int days = (s.Year - BitConverter.ToUInt16(start, 2)) * 365 + s.Day - (BitConverter.ToUInt16(start, 0) & 0x1FF);
            s.FormBase = days < 101 && f < 6.8f ? 7.0f : f + 0.2f;
            how = $"season day {days}, average rating {f:0.000}, form against {s.FormBase:0.000}";
            return true;
        }

        /// The player's last 16 match ratings (form record behind P-0x180, 16 words at +0x88), or null.
        public static ushort[] ReadForm(long p, int uid)
        {
            var b = new byte[32];
            if (p == 0 || !Read(p + 0x0C, b, 8) || BitConverter.ToInt32(b, 0) != uid || BitConverter.ToInt32(b, 4) != uid) return null;
            long rec = ReadI64(p - 0x180);
            if (rec < 0x10000000 || !Read(rec + 0x88, b, 32)) return null;
            var w = new ushort[16];
            for (int i = 0; i < 16; i++) w[i] = BitConverter.ToUInt16(b, i * 2);
            return w;
        }
    }
}
