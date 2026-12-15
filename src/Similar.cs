using System;
using System.Collections.Generic;

namespace FM27CAPA
{
    /// 0.10.28, Similar players: how alike two players' attribute profiles are, from memory only.
    ///
    /// No Unity in here on purpose: the smoke test (outside the game) compiles this very file with RoleModel.cs and
    /// RoleData.cs and runs it over a snapshot of every player of a live save, so the list's order, the gates and the
    /// speed are checked on real data before a build is installed. Hub (HubSimilar.cs) puts the UI around it.
    ///
    /// The score is about SHAPE, not level: each player's attributes are taken relative to his own weighted average,
    /// and the weighted distance between those two shapes is turned into a percentage (100% = the same strong and weak
    /// points). Level is left to the CA / PA columns and filters (a Similar list starts with a PA floor).
    ///
    /// Weights: the roles FM offers at the compared position (his natural role first, then the roles his attributes fit
    /// best), from FM's own role tables (RoleData: key 16, preferable 4, unwanted 3), plus a floor so every scored
    /// attribute counts a little. Without trusted role tables (another FM build) the key attributes of NFHub's position
    /// group are used instead (passed in by Hub, from Model).
    static class Similar
    {
        // ------------------------------------------------------------ attribute sets (MemReader.AttrOrder indices)

        /// The NFHub player page's columns (Model.Technical / Mental / Physical, same order). Hub checks these against
        /// Model at the first Similar list and logs any difference (CheckSets).
        public static readonly int[] Technical = { 27, 0, 1, 2, 22, 35, 3, 4, 30, 5, 7, 8, 9, 23 };
        public static readonly int[] Mental = { 45, 17, 43, 52, 53, 18, 51, 26, 40, 6, 20, 28, 10, 29 };
        public static readonly int[] Physical = { 34, 46, 42, 39, 50, 38, 37, 36 };
        /// Model.Goalkeeping (16, page order): the keeper column.
        public static readonly int[] Goalkeeping = { 12, 13, 14, 31, 22, 11, 15, 19, 7, 33, 21, 32, 16, 35, 8, 23 };
        /// The 11 attributes only keepers have (Goalkeeping without the 5 an outfielder has too), for Compare.
        public static readonly int[] KeeperOnly = { 12, 13, 14, 31, 11, 15, 19, 33, 21, 32, 16 };
        /// Hidden (not scored, shown in Compare): Consistency, Important Matches, Injury Proneness, Versatility, Dirtiness.
        public static readonly int[] Hidden = { 44, 47, 48, 49, 41 };
        public const int LeftFoot = 24, RightFoot = 25;
        /// Tendencies: style, not quality (Compare never marks a "best" for them, nor for the feet).
        public static readonly int[] Tendencies = { 31, 32, 33 };   // Eccentricity, Rushing Out, Punching
        /// Lower is better (Compare): Injury Proneness, Dirtiness.
        public static bool LowerIsBetter(int attr) => attr == 48 || attr == 41;

        static int[] _outfield, _keeper;
        /// The 36 attributes an outfielder is compared on (the page's three columns).
        public static int[] Outfield => _outfield ??= Concat(Technical, Mental, Physical);
        /// The 38 a keeper is compared on: the keeper column, Mental, Physical.
        public static int[] Keeper => _keeper ??= Concat(Goalkeeping, Mental, Physical);

        static int[] Concat(params int[][] sets)
        {
            var l = new List<int>();
            foreach (var s in sets) foreach (var a in s) if (!l.Contains(a)) l.Add(a);
            return l.ToArray();
        }

        // ------------------------------------------------------------ constants (one place: tune here)

        /// Score points (tenths of a percent) off per raw point (1-100 scale) of weighted RMS shape distance:
        /// 20 = each 1-20 point apart on average takes 10% off. A first guess (looked at only on the smoke test's save):
        /// tune it from capa.log's "NFHub similar: ... kept" lines (p50 / p90 / p99, top 10). Only the % text moves with
        /// it, not who is kept or the order.
        public const float PerRaw = 20f;
        /// Every scored attribute's base weight; the roles add theirs on top (one role adds 23 in all).
        public const float Floor = 0.5f;
        /// The out-of-possession role counts this much of an in-possession one.
        public const float OopFactor = 0.5f;
        /// How many in-possession roles shape the weights (natural role first).
        public const int IpRoles = 2;

        // ------------------------------------------------------------ the target

        public sealed class Target
        {
            public int Index, Uid, Pos;
            public bool Gk, Female, RolesOk;
            public int[] Idx;          // the scored attributes
            public float[] W;          // their weights
            public float[] Dev;        // the target's value minus his weighted mean, per scored attribute
            public float WSum;
            public readonly List<(bool ip, int bit)> Roles = new();   // what the weights came from (log, note, Compare)
            public readonly HashSet<int> Key = new();                 // key attributes of those roles (Compare: bright captions, "Best in")
        }

        /// The position a list compares at when the page gives none: his best rated one (the sweeper isn't rated, a
        /// keeper wins a tie) - Hub.BestPosition's rule.
        public static int BestPos(byte[] pos)
        {
            int best = 0;
            for (int i = 1; i < 15; i++) if (RoleModel.Mask[i] != 0 && pos[i] > pos[best]) best = i;
            return best;
        }

        /// Hub.BestPosition == 0: the keeper gate (keepers are only compared with keepers).
        public static bool IsKeeper(byte[] pos) => BestPos(pos) == 0;

        /// fallbackKey: with untrusted role tables, the attribute indices that count as key at this position (Hub
        /// passes Model's position-group key set); ignored while rolesOk.
        public static Target Build(int index, int uid, PlayerRecord r, bool female, int pos, bool rolesOk, int[] fallbackKey)
        {
            if (pos < 0 || pos >= 15 || RoleModel.Mask[pos] == 0) pos = BestPos(r.Positions);
            var t = new Target { Index = index, Uid = uid, Pos = pos, Gk = pos == 0, Female = female, RolesOk = rolesOk };
            t.Idx = t.Gk ? Keeper : Outfield;
            var w = new float[MemReaderAttrCount];
            if (rolesOk)
            {
                foreach (var bit in PickIp(r, pos)) { AddRole(w, t, true, bit, 1f); }
                int oop = PickOop(r, pos);
                if (oop >= 0) AddRole(w, t, false, oop, OopFactor);
            }
            if (!rolesOk || t.Roles.Count == 0)
            {
                t.Roles.Clear(); t.Key.Clear();
                if (fallbackKey != null) foreach (var a in fallbackKey) { if (a >= 0 && a < w.Length) { w[a] += 3f; t.Key.Add(a); } }
            }
            t.W = new float[t.Idx.Length];
            t.Dev = new float[t.Idx.Length];
            float sw = 0f, sx = 0f;
            for (int k = 0; k < t.Idx.Length; k++)
            {
                int a = t.Idx[k];
                t.W[k] = Floor + w[a];
                sw += t.W[k];
                sx += t.W[k] * r.Attrs[a];
            }
            t.WSum = sw;
            float m = sw > 0f ? sx / sw : 0f;
            for (int k = 0; k < t.Idx.Length; k++) t.Dev[k] = r.Attrs[t.Idx[k]] - m;
            t.Key.IntersectWith(t.Idx);
            return t;
        }

        const int MemReaderAttrCount = 54;

        /// His natural role when FM offers it here, then the roles his attributes fit best (a tie: the lower bit).
        static List<int> PickIp(PlayerRecord r, int pos)
        {
            var picked = new List<int>();
            ulong at = RoleData.IpAt[pos];
            int nat = r.NaturalRole;
            if (nat >= 0 && nat < 64 && (at >> nat & 1) != 0 && RoleOf(RoleData.Ip, nat) != null) picked.Add(nat);
            var fits = new List<(int fit, int bit)>();
            foreach (var d in RoleData.Ip)
                if ((at >> d.Bit & 1) != 0 && !picked.Contains(d.Bit)) fits.Add((RoleModel.Fit(d, r.Attrs), d.Bit));
            fits.Sort((x, y) => x.fit != y.fit ? y.fit.CompareTo(x.fit) : x.bit.CompareTo(y.bit));
            foreach (var f in fits) { if (picked.Count >= IpRoles) break; if (f.fit >= 0) picked.Add(f.bit); }
            return picked;
        }

        static int PickOop(PlayerRecord r, int pos)
        {
            ulong at = RoleData.OopAt[pos];
            int best = -1, bestFit = -1;
            foreach (var d in RoleData.Oop)
            {
                if ((at >> d.Bit & 1) == 0) continue;
                int f = RoleModel.Fit(d, r.Attrs);
                if (f > bestFit) { bestFit = f; best = d.Bit; }   // RoleData order is by bit: a tie keeps the lower one
            }
            return best;
        }

        static RoleData.Role RoleOf(RoleData.Role[] roles, int bit)
        {
            foreach (var d in roles) if (d.Bit == bit) return d;
            return null;
        }

        /// One role's weight vector (FM's table weights shared out over each list): key 16 / |Key| each, preferable
        /// 4 / |Pref| each, unwanted 3 / |Inv| each but never more than a key attribute (Centre-Back's only unwanted,
        /// Passing, would otherwise outweigh its keys).
        static void AddRole(float[] w, Target t, bool ip, int bit, float factor)
        {
            var d = RoleOf(ip ? RoleData.Ip : RoleData.Oop, bit);
            if (d == null) return;
            t.Roles.Add((ip, bit));
            float key = d.Key.Length > 0 ? 16f / d.Key.Length : 0f;
            float pref = d.Pref.Length > 0 ? 4f / d.Pref.Length : 0f;
            float inv = d.Inv.Length > 0 ? 3f / d.Inv.Length : 0f;
            if (key > 0f) inv = Math.Min(inv, key);
            foreach (var a in d.Key) { w[a] += factor * key; t.Key.Add(a); }
            foreach (var a in d.Pref) w[a] += factor * pref;
            foreach (var a in d.Inv) w[a] += factor * inv;
        }

        // ------------------------------------------------------------ the score

        /// 0-1000 (tenths of a percent), or -1 when the two aren't comparable: a man and a woman, or a keeper and an
        /// outfielder (by each one's best position).
        public static int Score10(Target t, PlayerRecord c, bool female)
        {
            if (t == null || c == null || t.WSum <= 0f) return -1;
            if (female != t.Female) return -1;
            if (IsKeeper(c.Positions) != t.Gk) return -1;
            var idx = t.Idx; var w = t.W; var dev = t.Dev; var at = c.Attrs;
            float sx = 0f;
            for (int k = 0; k < idx.Length; k++) sx += w[k] * at[idx[k]];
            float m = sx / t.WSum, ss = 0f;
            for (int k = 0; k < idx.Length; k++)
            {
                float d = (at[idx[k]] - m) - dev[k];
                ss += w[k] * d * d;
            }
            float dist = (float)Math.Sqrt(ss / t.WSum);
            int s = (int)Math.Round(1000f - PerRaw * dist);
            return s < 0 ? 0 : s > 1000 ? 1000 : s;
        }

        /// What the list shows: "87%".
        public static int Percent(int score10) => score10 < 0 ? -1 : (score10 + 5) / 10;

        // ------------------------------------------------------------ the list: keep the most alike

        public struct CapStats { public int Found, Kept, Best, Tenth, Last, P50, P90, P99; }

        /// The scored list (every player the other filters kept, with SimScore set) cut to the top most alike
        /// (top <= 0: all). Sorted by score, then CA, then Index on the way (the user's sort runs after). Percentiles
        /// over all found, for capa.log.
        public static CapStats Cap(List<PlayerInfo> res, int top)
        {
            res.Sort((a, b) =>
            {
                int r = b.SimScore.CompareTo(a.SimScore);
                if (r != 0) return r;
                r = b.Rec.CA.CompareTo(a.Rec.CA);
                return r != 0 ? r : a.Index.CompareTo(b.Index);
            });
            var st = new CapStats { Found = res.Count };
            if (res.Count > 0)
            {
                int At(double q) => Percent(res[Math.Min(res.Count - 1, (int)((1.0 - q) * res.Count))].SimScore);
                st.Best = Percent(res[0].SimScore);
                st.Tenth = Percent(res[Math.Min(9, res.Count - 1)].SimScore);
                st.P50 = At(0.50); st.P90 = At(0.90); st.P99 = At(0.99);
            }
            if (top > 0 && res.Count > top) res.RemoveRange(top, res.Count - top);
            st.Kept = res.Count;
            st.Last = res.Count > 0 ? Percent(res[res.Count - 1].SimScore) : -1;
            return st;
        }

        // ------------------------------------------------------------ small rules shared with Compare

        /// A winger's foot for the list's Foot chip: ML / MR / AML / AMR only, and not a two-footed player (both 15+ on
        /// FM's scale, or exactly equal) - the player page's rule. 1 left, 2 right, 0 none.
        public static int WideFoot(PlayerRecord r, int pos)
        {
            if (!(pos == 6 || pos == 8 || pos == 9 || pos == 11)) return 0;
            byte l = r.Attrs[LeftFoot], rt = r.Attrs[RightFoot];
            if ((MemReader.Display(l) >= 15 && MemReader.Display(rt) >= 15) || l == rt) return 0;
            return l > rt ? 1 : 2;
        }

        /// A value Compare doesn't know (an empty slot, no PA, no role rating).
        public const int Unknown = int.MinValue;

        /// Compare's marks for one row: which of the n values are the best. Unknown values take no part; at least two
        /// must be known; every tied best is marked; nothing when all known values are equal.
        public static void MarkBest(int[] v, int n, bool lowerIsBetter, bool[] mark)
        {
            for (int i = 0; i < mark.Length; i++) mark[i] = false;
            int known = 0, best = 0, worst = 0;
            for (int i = 0; i < n; i++)
            {
                if (v[i] == Unknown) continue;
                if (known == 0) { best = worst = v[i]; }
                else
                {
                    if (lowerIsBetter ? v[i] < best : v[i] > best) best = v[i];
                    if (lowerIsBetter ? v[i] > worst : v[i] < worst) worst = v[i];
                }
                known++;
            }
            if (known < 2 || best == worst) return;
            for (int i = 0; i < n; i++) mark[i] = v[i] != Unknown && v[i] == best;
        }
    }
}
