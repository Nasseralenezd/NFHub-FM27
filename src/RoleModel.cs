using System;
using System.Collections.Generic;

namespace FM27CAPA
{
    /// FM's role numbers worked out from memory (0.9.9), for the players FM itself rates nothing for (it needs about
    /// 71% scouting knowledge, see HubRoles). A transcription of game_plugin.dll (3 Dec 2026, read-only research,
    /// research/roles): fit of the attributes to a role -> role ability on the CA scale -> score (x 220, form) ->
    /// number against the manager's club. Checked on every role row FM had cached for ten players: 146 of 146 scores
    /// and 126 of 126 numbers exact (with FM's judge, a staff member's eye for ability; left out here, which moves
    /// under 1% of the numbers, by 1).
    ///
    /// FM calculates in 32-bit floats and cuts off decimals: the casts below are part of the formula.
    /// Not covered: the youth scale (1-10, only FM's own young players, whom FM always rates itself), potential
    /// numbers, and FM's play-style term after day 300 of a save.
    static class RoleModel
    {
        public sealed class Player
        {
            public byte[] Pos, Attrs;       // MemReader.PosNames / AttrOrder (1-20 / 1-100)
            public int CA, BestIp, BestOop, Natural, Reputation = 0, Age = 27;   // Reputation: only with a judge below 20
            public ushort[] Form;           // FM's last 16 match ratings (null: not readable)
            /// 0.10.26, FM's judge of this player (1-20) when it isn't the save's: for another club's player, the staff
            /// member on the manager's first scouting record of him (0x16B7550). -1: Save.Judge. NoStyle: that judge is a
            /// goalkeeping coach (job 34/35), for whom FM leaves the play-style term out (0x18AF520).
            public int Judge = -1;
            public bool NoStyle;
            /// 0.10.26, the play-style term's inputs (Personal): the PA byte FM's floor for young players reads (player
            /// part -0x13), the days since he joined his club (person +0x11C), and whether he plays for the judge's club's
            /// first team. Unknown: 0 / -1 / false, which leaves those floors out.
            public int SeenPa, DaysAtClub = -1;
            public bool AtJudgeTeam;

            public Player(PlayerRecord r) => Set(r);

            /// 0.10.23: the role search scores every player with one reused Player (no garbage per player).
            public Player Set(PlayerRecord r)
            {
                Pos = r.Positions; Attrs = r.Attrs; CA = r.CA;
                BestIp = r.BestIp; BestOop = r.BestOop; Natural = r.NaturalRole;
                Reputation = 0; Age = 27; Form = null;
                Judge = -1; NoStyle = false; SeenPa = 0; DaysAtClub = -1; AtJudgeTeam = false;
                return this;
            }

            public Player() { }
        }

        /// What the numbers are measured against: values of the save and the manager's club.
        public sealed class Save
        {
            public int Reference;           // FM's level-8 reference of the manager's club (max. 35000)
            public int Level;               // the club's league level (0: none)
            public int Day, Year;           // FM's date: day of the year, year

            /// Age in whole years on FM's date, from a date of birth as day of the year + year.
            public int AgeOf(int dobDay, int dobYear) => Year - dobYear - (dobDay > Day ? 1 : 0);
            public float FormBase = 7.0f;   // the average rating form is measured against
            public string Text = "";        // for capa.log
            public int Judge = 20;          // FM's judge of ability (1-20); 20 = sees the truth (what NFHub uses)
            public bool Known;              // 0.10.19: the FM build the formula was worked out on (else: checked against FM's own first)
            public bool NoClub;             // 0.10.19: the team is no club's first team (national team): Reference is learned (HubRoles)
            /// 0.10.19: recent form is left out of the team's side (a national team). Fitted to FM's own numbers in the
            /// Norway save of 9 Dec 2026 (FM build 402,440,192): Mbappé (form +5%) and Berge (form -3%) are rated by FM
            /// as if they had no form, and Messi + Mbappé + Granaas agree on 28 of 29 rows at one reference
            /// (30,963-30,970) this way, 25 of 29 with form. Out of possession still divides by the score with the
            /// plain form average (the "without" side), as for clubs. HubRoles checks this against FM's numbers.
            public bool NoTeamForm;
            /// 0.10.26, FM's play-style term (0x1029305 on build 402,440,192): on from day 300 of the save (its start
            /// date, not the season's). StyleSet = the manager's style group 0-3 (-1: none), StyleTeam = the term from
            /// the reputation of the judge's club's first team (PlayStyle 0x18CE2F0).
            public bool StyleOn;
            public int StyleSet = -1, StyleTeam;
            /// 0.10.26: the manager's first team whose judges (MemReader.RoleJudges) fill each Player's judge inputs
            /// (MemReader.FillRolePlayer); 0: none (another FM build, a national team): judge 20 as before.
            public long JudgeTeam;
        }

        public struct Rating { public int Bit, Score, Number; public string Name; }

        /// FM's PositionMask of each MemReader.PosNames entry (0: sweeper, not rated).
        public static readonly int[] Mask = { 1, 0, 8, 16, 4, 128, 512, 1024, 256, 4096, 8192, 2048, 16384, 64, 32 };
        const int Left = 0x111248, Right = 0x208924;
        const int DL = 2, DC = 3, DR = 4, DM = 5, ML = 6, MC = 7, MR = 8, AML = 9, AMC = 10, AMR = 11, WBL = 13, WBR = 14;
        const int Determination = 51, Consistency = 44, NaturalFitness = 50, ImportantMatches = 47;

        static readonly RoleData.Role[] _ip = ByBit(RoleData.Ip), _oop = ByBit(RoleData.Oop);

        /// 0.10.23: per role bit, the positions (bit i = MemReader.PosNames[i]) FM offers it at. After _ip / _oop: static
        /// fields start in text order.
        static readonly int[] _ipPos = PosMasks(true), _oopPos = PosMasks(false);

        /// What the role search measures with: no form (year 0: Average gives 0), FM's judge 20.
        static readonly Save NoForm = new Save();

        static int[] PosMasks(bool ip)
        {
            var a = new int[64];
            var roles = ip ? _ip : _oop;
            for (int i = 0; i < 15; i++)
            {
                if (Mask[i] == 0) continue;
                ulong at = ip ? RoleData.IpAt[i] : RoleData.OopAt[i];
                for (int bit = 0; bit < 64; bit++)
                    if ((at >> bit & 1) != 0 && roles[bit] != null) a[bit] |= 1 << i;
            }
            return a;
        }

        /// The positions (bit i = MemReader.PosNames[i]) FM offers a role at; 0 for an unknown role.
        public static int PositionsOf(bool inPossession, int bit) => bit < 0 || bit > 63 ? 0 : (inPossession ? _ipPos : _oopPos)[bit];

        /// 0.10.23, the role search: the player's best score in one role over the positions in posMask that FM offers
        /// it at and rates him at (rating 12+ after FM's adjustments, as Rate). The same numbers as Rate's row for that
        /// role at that position. s null: no form, judge 20 (the list's order). pos: where the best score is (the
        /// first position on a tie); -1 and -1 when FM wouldn't rate him in the role anywhere in posMask.
        public static int ScoreBest(Player p, Save s, bool inPossession, int bit, int posMask, out int pos)
        {
            pos = -1;
            int m = PositionsOf(inPossession, bit) & posMask;
            if (m == 0) return -1;
            var sv = s ?? NoForm;
            float avg = 0f, plain = 0f;
            bool have = false;
            int best = -1;
            for (int i = 0; i < 15; i++)
            {
                if ((m >> i & 1) == 0 || Familiarity(i, p.Pos) < 12) continue;
                if (!have)
                {
                    have = true;
                    if (s != null) { avg = s.NoTeamForm ? 0f : Average(p.Form, s.Level, s.Year); plain = Average(p.Form, 0, s.Year); }
                }
                int sc = inPossession ? IpScore(p, sv, bit, i, avg) : OopScore(p, sv, bit, i, avg, plain);
                if (sc > best) { best = sc; pos = i; }
            }
            return best;
        }

        /// A score on the CA scale (score / 220, rounded): "role ability". -1 for no score. Can be a few points above
        /// CA (Personal's nudges; out of possession FM's raw fit when it stored no best fit).
        public static int Ability(int score) => score < 0 ? -1 : Math.Min(200, Math.Max(1, (score + 110) / 220));

        static RoleData.Role[] ByBit(RoleData.Role[] roles)
        {
            var a = new RoleData.Role[64];
            foreach (var r in roles) a[r.Bit] = r;
            return a;
        }

        /// The roles FM rates at position i, best first. Positions FM doesn't rate (below 12 after its own
        /// adjustments) give an empty list.
        public static List<Rating> Rate(Player p, Save s, int i, bool inPossession)
        {
            var res = new List<Rating>();
            if (Mask[i] == 0 || Familiarity(i, p.Pos) < 12) return res;
            ulong at = inPossession ? RoleData.IpAt[i] : RoleData.OopAt[i];
            var roles = inPossession ? _ip : _oop;
            float avg = s.NoTeamForm ? 0f : Average(p.Form, s.Level, s.Year), plain = Average(p.Form, 0, s.Year);
            for (int bit = 0; bit < 64; bit++)
            {
                if ((at >> bit & 1) == 0 || roles[bit] == null) continue;
                int score = inPossession ? IpScore(p, s, bit, i, avg) : OopScore(p, s, bit, i, avg, plain);
                res.Add(new Rating { Bit = bit, Name = roles[bit].Name, Score = score, Number = Number(score, s.Reference) });
            }
            res.Sort((a, b) => b.Score != a.Score ? b.Score.CompareTo(a.Score) : a.Bit.CompareTo(b.Bit));
            return res;
        }

        // ------------------------------------------------------------ number (0x1C50990, gold 11-20)

        public static int Number(int score, int reference)
        {
            int p = (short)(int)((float)((float)score / (float)Math.Max(1, reference)) * 100f);
            bool big = reference >= 33000;
            return p >= (big ? 125 : 135) ? 20 : p >= (big ? 115 : 120) ? 19 : p >= (big ? 106 : 110) ? 18
                : p > 102 ? 17 : p > 94 ? 16 : p > 84 ? 15 : p > 69 ? 14 : p > 54 ? 13 : p > 39 ? 12 : 11;
        }

        /// The reference from the club's own value (0x1138860, level 8).
        public static int Reference(int clubValue) => Math.Min(35000, (int)((float)clubValue * 0.96f));

        // ------------------------------------------------------------ in possession (0x1C50090)

        static int IpScore(Player p, Save s, int bit, int i, float avg)
        {
            int v = p.Natural == bit && p.Pos[i] >= 15 ? p.CA & 255 : IpAbility(p, bit, i);
            int f = Familiarity(i, p.Pos);
            return Form(Personal(v, p, s) * (f >= 12 ? 220 : 11 * f), avg, s.FormBase, p.Age);
        }

        /// 0x166A4C0: the role's ability on the CA scale; the player's best role is worth his CA.
        static int IpAbility(Player p, int bit, int i)
        {
            int fam = p.Pos[i];
            int a = IpFit(p.Pos, p.Attrs, bit, Mask[i], fam) & 255;
            if (a == 0) return p.CA & 255;
            int b = p.BestIp;
            if (b == 0) return 0;
            a = Compress(a, b, fam) & 255;
            int v = p.CA;
            if (a != b) v = (int)((float)p.CA * Math.Min(1f, (float)a / (float)b));
            v &= 255;
            int min = bit == 20 ? 120 : bit == 32 || bit == 45 || bit == 46 ? 100
                : bit == 14 || bit == 37 || bit == 39 || bit == 40 || bit == 43 ? 80 : bit == 35 || bit == 38 ? 60 : 0;
            return v < min ? v >> 1 : v;
        }

        /// Roles at a position he doesn't play well are pulled towards his best one (both phases).
        static int Compress(int a, int best, int fam)
        {
            if (fam > 14 || best <= a) return a;
            float m = (float)((float)(Math.Max(0f, 1f - (float)a / (float)best) * 800f) / 100f);
            return a + (best - a) / (((int)m + 2) & 255);
        }

        /// 0x75640: how well the attributes fit the role (1-200 before the cut to a byte), with the position penalty.
        static int IpFit(byte[] pos, byte[] at, int bit, int mask, int fam)
        {
            var d = _ip[bit];
            int a = Fit(d, at);
            if (a < 0) return 0;
            int f = fam;
            if (f >= 12)
            {
                if (bit == 51 || bit == 54)
                    f = Mean(f, (mask & Left) != 0 ? pos[DL] : (mask & Right) != 0 ? pos[DR] : Math.Max(pos[DR], pos[DL]));
                else if (bit == 52) f = Mean(f, pos[DC]);
                else if (bit == 27 || bit == 43 || bit == 49) f = Mean(f, pos[AMC]);
                else if (bit == 40)
                {
                    int c = pos[AMC];
                    if (c <= 14) c /= 2;
                    if (c != 0) f = (c + f) / 2;
                }
                else if (bit == 14) f = Mean(f, pos[DM]);
            }
            return Penalty(a, f);
        }

        static int Mean(int f, int other) => other > f ? (other + f) / 2 : f;

        static int Penalty(int a, int f)
        {
            int g = 20 - f;
            if (f <= 11) g *= 4;
            else if (f <= 14) g = (int)(g * 2.5f);
            return Math.Max(1, a - a * g / 100);
        }

        /// The weighted attribute average of a role, 0-200 (-1: the role has no attributes).
        internal static int Fit(RoleData.Role d, byte[] at)   // internal since 0.10.28: Similar weighs by it
        {
            int k = 0, pr = 0, n = 0;
            foreach (var x in d.Key) k += at[x];
            foreach (var x in d.Pref) pr += at[x];
            foreach (var x in d.Inv) n += Math.Max(1, 100 - at[x]);
            int w = 0;
            float key = 0f, pref = 0f, inv = 0f;
            if (k > 0) { key = (float)k / (float)d.Key.Length; w = 16; }
            if (pr > 0) { pref = (float)((float)pr / (float)d.Pref.Length) * 4f; w += 4; }
            if (n > 0) { inv = (float)n / (float)d.Inv.Length; w += 3; }
            if (w == 0) return -1;
            key = (float)(key * 16f);
            inv = (float)(inv * 3f);
            float x2 = (float)(inv + (float)(key + pref));
            x2 = (float)(x2 / (float)w);
            x2 = (float)(x2 + x2);
            return (int)x2;
        }

        // ------------------------------------------------------------ out of possession (0x1C67680)

        static int OopScore(Player p, Save s, int bit, int i, float avg, float plain)
        {
            int best = BestPosition(p.Pos);
            int fm = best >= 0 ? Multiplier(Familiarity(best, p.Pos)) : 220;
            int withManager = Form(fm * Personal(p.CA, p, s), avg, s.FormBase, p.Age);
            int without = Form(fm * p.CA, plain, s.FormBase, p.Age);
            float r = (float)withManager / (float)Math.Max(1, without);
            int score = Multiplier(Familiarity(i, p.Pos)) * (int)((float)OopAbility(p, bit, i) * r);
            int floor = (int)((float)withManager * 0.8f);
            if (score >= floor) return score;
            // far below his best position: blended towards it
            int own = p.Pos[i];
            float w;
            if (own > 15) w = 0.9f;
            else
            {
                int d = Line(i) - (best >= 0 ? Line(best) : 0);
                if (d <= 0 || best < 0) return score;
                w = (float)(90 + (own < 10 ? 2 * (Side(best) - Side(i)) : 0) - 5 * d) * 0.01f;
            }
            return (int)((float)((float)floor * w) + (float)((float)score * (float)(1f - w)));
        }

        /// 0x166A780.
        static int OopAbility(Player p, int bit, int i)
        {
            int fam = p.Pos[i];
            int a = OopFit(p.Pos, p.Attrs, bit, i, fam);
            if (a == 0) return p.CA & 255;
            int b = p.BestOop;
            if (b == 0) return a;
            a = Compress(a, b, fam);
            if (a == b) return p.CA;
            float ratio = Math.Min(1f, (float)a / (float)b);
            return (int)(ratio * (float)Math.Max(2, p.CA));
        }

        /// 0x496C950.
        static int OopFit(byte[] pos, byte[] at, int bit, int i, int fam)
        {
            int a = Fit(_oop[bit], at);
            if (a < 0) return 0;
            int f = fam;
            if (f >= 12)
            {
                int mask = Mask[i];
                bool left = (mask & Left) != 0, right = (mask & Right) != 0;
                int BySide(int l, int r) => left ? Mean(f, pos[l]) : right ? Mean(f, pos[r]) : f;
                switch (bit)
                {
                    case 6: case 7: case 8:
                        f = left ? Mean(f, pos[DL]) : right ? Mean(f, pos[DR]) : Mean(f, Math.Max(pos[DL], pos[DR])); break;
                    case 10: case 19: case 36: f = BySide(WBL, WBR); break;
                    case 13: case 29: case 39: f = BySide(ML, MR); break;
                    case 16: f = Mean(f, pos[DC]); break;
                    case 17: case 31: f = Mean(f, pos[MC]); break;
                    case 27: case 40: case 43: f = Mean(f, pos[AMC]); break;
                    case 33: case 45: f = BySide(AML, AMR); break;
                }
            }
            return Penalty(a, f);
        }

        // ------------------------------------------------------------ shared pieces

        /// 0x1758FE0: the position rating FM counts with.
        public static int Familiarity(int i, byte[] p)
        {
            switch (i)
            {
                case 1: return p[DC];
                case ML: return p[AML] >= 18 ? Math.Max(p[ML], p[AML]) : p[ML];
                case MC: return p[DM] == 20 ? Math.Max(p[MC], (byte)19) : p[MC];
                case MR: return p[AMR] >= 18 ? Math.Max(p[MR], p[AMR]) : p[MR];
                case AML: return p[ML] == 20 ? 20 : p[AML];
                case AMR: return p[MR] == 20 ? 20 : p[AMR];
                case WBL: return p[DL] == 20 ? 20 : p[WBL];
                case WBR: return p[DR] == 20 ? 20 : p[WBR];
                default: return p[i];
            }
        }

        static int Multiplier(int f) => f > 19 ? 220 : f > 17 ? 215 : f >= 12 ? 11 * f + 22 : 11 * f;

        /// 0x110720: his natural position: the first rated 20, else the first rated 15+ (-1: none).
        static int BestPosition(byte[] p)
        {
            if (p[0] > 19) return 0;
            foreach (int min in NatMins)
                foreach (int i in NatOrder)
                    if (p[i] >= min) return i;
            return -1;
        }

        // 0.10.23: once, not two arrays per call (the role search scores tens of thousands of players)
        static readonly int[] NatMins = { 20, 15 }, NatOrder = { DL, DC, DR, DM, ML, MC, MR, AML, AMC, AMR, 12, WBL, WBR };

        static int Line(int i)
        {
            int m = Mask[i];
            return (m & 1) != 0 ? 0 : (m & 0x1C) != 0 ? 2 : (m & 0xE0) != 0 ? 3 : (m & 0x700) != 0 ? 4 : (m & 0x3800) != 0 ? 5 : 6;
        }

        /// 0x496C600: 0 left ... 8 right.
        static int Side(int i)
            => i == DL || i == WBL || i == ML || i == AML ? 0 : i == DR || i == WBR || i == MR || i == AMR ? 8 : 4;

        /// 0x1003950 (0x1028D60 on build 402,440,192): a judge below 20 pulls the ability towards the player's
        /// reputation; from day 300 of a save the manager's play style moves it too, by up to the judge's error
        /// (0.10.26); four hidden attributes move it a little.
        static int Personal(int v, Player p, Save sv)
        {
            int judge = p.Judge > 0 ? p.Judge : sv.Judge;
            int e = Math.Max(0, 20 - judge);
            // FM: (e * 205) >> 10, e >> 2, (e * 171) >> 9, e >> 1 - the same as / 5, / 4, / 3, / 2 for e 0-20
            if (p.CA <= 60) e /= 5;
            else if (p.CA <= 80) e /= 4;
            else if (p.CA <= 100) e /= 3;
            else if (p.CA <= 130) e /= 2;
            int d = p.Reputation / 50 - p.CA;
            int v0 = v;
            if (e > 0) v += d > 0 ? Math.Min(d, (int)((float)e * 0.35f)) : Math.Max(d, (int)((float)e * -0.35f));
            if (sv.StyleOn && e > 0 && !p.NoStyle)
            {
                int st = Style(p, sv);
                if (st > 0 && p.Pos[0] > 14) st /= 3;   // goalkeepers: a third (FM does this too for some other clubs'
                                                       // players by their contract type, 0x1CBD100: not read)
                if (st < 0)
                {
                    if (p.AtJudgeTeam && p.DaysAtClub >= 0) st = Math.Max(st, -(p.DaysAtClub / 50));
                    if (p.Age <= 23 && p.SeenPa - v > 0) st = Math.Max(st, Math.Min((p.SeenPa - v) / 5, 10) - 10);
                }
                v = Math.Max(v0 - e, Math.Min(v0 + e, v + st));
            }
            int s = v * 220;
            s = Nudge(s, p.Attrs[Determination]);
            s = Nudge(s, p.Attrs[Consistency]);
            s = Nudge(s, p.Attrs[NaturalFitness]);
            s = Nudge(s, p.Attrs[ImportantMatches]);
            int q = s / 220, rem = s - q * 220;
            q += rem >= 111 ? 1 : rem < -110 ? -1 : 0;
            return Math.Min(200, Math.Max(1, q));
        }

        /// 0x18CE2F0 (build 402,440,192): how well he suits the manager's play style, -3 to 3: four or five attributes
        /// (1-20) of the style group against 50 + the club's reputation term.
        static int Style(Player p, Save sv)
        {
            if (sv.StyleSet < 0 || sv.StyleSet >= StyleAttrs.Length) return 0;
            int sum = 0;
            foreach (int a in StyleAttrs[sv.StyleSet]) sum += Math.Max(1, Math.Min(20, (p.Attrs[a] + 2) / 5));
            return Math.Max(-3, Math.Min(3, (sum - 50 - sv.StyleTeam) / 2));
        }

        /// The style groups (MemReader.AttrOrder): 0 Passing, Composure, First Touch, Technique; 1 Work Rate, Pace,
        /// Strength, Stamina, Aggression; 2 Teamwork, Decisions, Versatility, Concentration; 3 Strength, Jumping Reach,
        /// Heading, Bravery.
        static readonly int[][] StyleAttrs = { new[] { 7, 52, 22, 23 }, new[] { 29, 38, 36, 37, 45 }, new[] { 28, 18, 49, 53 }, new[] { 36, 39, 3, 43 } };

        /// The style term from the reputation (0-10000) of the judge's club's first team (team +0xA8): 0 at 5000-5099.
        public static int StyleTeamTerm(int reputation)
            => reputation >= 5100 ? Math.Min(Math.Max(reputation / 100, 55) - 55, 10)
             : reputation >= 5000 ? 0 : Math.Max(35, Math.Min(45, reputation / 100)) - 45;

        static int Nudge(int s, int raw)
        {
            int a = Math.Max(1, Math.Min(20, (raw + 2) / 5));
            if (a >= 15) return s + (int)((float)((float)s * 0.001f) * (float)(a - 14));
            if (a <= 5) return s - (int)((float)((float)s * 0.001f) * (float)(6 - a));
            return s;
        }

        /// 0x169E800: the average of this year's and last year's ratings (0: fewer than five), corrected for the level
        /// of the match against the club's level.
        static float Average(ushort[] form, int level, int year)
        {
            if (form == null || year <= 0) return 0f;
            int digit = year % 10, count = 0, sum = 0, n = 0;
            foreach (var x in form)
            {
                if ((x & 127) == 0 || (x >> 12 != digit && x >> 12 != digit - 1)) continue;
                count++;
                int lv = x >> 7 & 31;
                if (lv < 2) continue;
                int d = 0;
                if (level > 0)
                {
                    d = lv - level;
                    if (d >= -4) d /= 2;
                }
                sum += (x & 127) + d;
                n++;
            }
            if (count < 5 || n == 0) return 0f;
            float a = (float)((float)sum / 10f) / (float)n;
            if (n <= 9) a = Math.Max((float)((float)(10f - (float)n) / 10f) + 6.3f, a);
            return a;
        }

        /// 0x3146EF0: good form adds up to 12.5% (a third of that from age 28), bad form takes up to 5%.
        static int Form(int s, float avg, float form, int age)
        {
            if (!(avg > 0f)) return s;
            if (avg >= (float)(form + 0.2f))
            {
                float x = Math.Min(0.5f, Math.Max(0f, (float)((float)(avg - form) + -0.2f)));
                int d = (int)((float)(int)((float)s * 0.25f) * x);
                return s + (age >= 28 ? d / 3 : d);
            }
            if ((float)(form + -0.2f) >= avg)
            {
                float x = Math.Min(0.5f, Math.Max(0f, (float)(form - avg)));
                return s - (int)((float)(int)((float)s * 0.1f) * x);
            }
            return s;
        }

        // ------------------------------------------------------------ check against the game

        /// FM stores each player's best fit in both phases: with the right tables the model gives the same numbers for
        /// about 99.5% of all players. Returns the share that agrees (in, out of possession) on a sample.
        public static (double ip, double oop, int players) Check(IReadOnlyList<PlayerInfo> all, int sample)
        {
            int n = 0, ip = 0, oop = 0, step = Math.Max(1, all.Count / Math.Max(1, sample));
            for (int k = 0; k < all.Count; k += step)
            {
                var r = all[k].Rec;
                n++;
                if (StoredIp(r) == r.BestIp) ip++;
                if (StoredOop(r) == r.BestOop) oop++;
            }
            return n == 0 ? (0, 0, 0) : ((double)ip / n, (double)oop / n, n);
        }

        static int StoredIp(PlayerRecord r)
        {
            int best = 0;
            for (int i = 0; i < 15; i++)
            {
                int fam = r.Positions[i];
                if (Mask[i] == 0 || fam < 10) continue;
                for (int bit = 0; bit < 64; bit++)
                {
                    if ((RoleData.IpAt[i] >> bit & 1) == 0 || _ip[bit] == null) continue;
                    int v = IpFit(r.Positions, r.Attrs, bit, Mask[i], fam) & 255;
                    int min = bit == 32 || bit == 45 || bit == 46 ? 100 : bit == 14 || bit == 40 || bit == 43 ? 80 : bit == 35 || bit == 38 ? 60 : 0;
                    if (v >= min && v > best) best = v;
                }
            }
            return best;
        }

        static int StoredOop(PlayerRecord r)
        {
            int best = 0;
            for (int i = 0; i < 15; i++)
            {
                if (Mask[i] == 0) continue;
                for (int bit = 0; bit < 64; bit++)
                    if ((RoleData.OopAt[i] >> bit & 1) != 0 && _oop[bit] != null)
                        best = Math.Max(best, OopFit(r.Positions, r.Attrs, bit, i, r.Positions[i]));
            }
            return best;
        }
    }
}
