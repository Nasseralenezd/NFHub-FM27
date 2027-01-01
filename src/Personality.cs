using System;
using System.Linq;

namespace FM27CAPA
{
    /// The 8 hidden personality attributes and FM's personality / media handling labels worked out from them.
    ///
    /// Memory (0.9.3 research, read-only): person +0x70..+0x77 = Adaptability, Ambition, Loyalty, Pressure,
    /// Professionalism, Sportsmanship, Temperament, Controversy, each 1-20, the same for players and staff
    /// (staff Adaptability at +0x70 matched FM's screen for every manager checked; 20,000 players all 1-20;
    /// Balotelli Controversy 20, Ronaldo Professionalism 20, Ferguson Loyalty 20 / Temperament 7).
    ///
    /// Labels: the community rule set (SI forum guide / Google sheet lineage, FM19-FM23 editor- and data-checked:
    /// fmscout, steamah, kerlon, FMSLife, sortitoutsi, efem calculator), first match wins. FM doesn't publish
    /// the rules; NFHub compares its label with FM's wherever FM shows one (capa.log "label check").
    static class Personality
    {
        public const int Offset = 0x70;
        public static readonly string[] Names = { "Adaptability", "Ambition", "Loyalty", "Pressure", "Professionalism", "Sportsmanship", "Temperament", "Controversy" };
        public static readonly string[] Labels = Names;
        const int Amb = 1, Loy = 2, Pre = 3, Pro = 4, Spo = 5, Tem = 6, Con = 7;

        /// The 8 values from a person object (players and staff), or null when the object isn't this person any
        /// more (its unique id at +0x0C must be uid, and +0x10 uid or 0: a stale index entry must not show someone
        /// else's) or the values don't look like 1-20.
        public static byte[] Read(long person, int uid)
        {
            if (person == 0 || uid <= 0) return null;
            var b = new byte[Offset + 8];
            try { if (!MemReader.ReadMem(person, b, b.Length)) return null; }
            catch { return null; }
            // 0.10.22: people FM made during the save have 0 at +0x10 (0.10.14); they got no values here before
            if (BitConverter.ToInt32(b, 0x0C) != uid || !MemReader.SecondUidOk(uid, BitConverter.ToInt32(b, 0x10))) return null;
            var v = new byte[8];
            Array.Copy(b, Offset, v, 0, 8);
            foreach (var x in v) if (x < 1 || x > 20) return null;
            return v;
        }

        /// FM's personality label. det / lead = Determination and Leadership (1-20); age null = not known yet
        /// (counted as adult); newgen: labels only newgens get are skipped for database players.
        public static string Label(byte[] v, int det, int lead, int? age, bool newgen)
        {
            if (v == null || v.Length < 8) return null;
            int amb = v[Amb], loy = v[Loy], pre = v[Pre], pro = v[Pro], spo = v[Spo], tem = v[Tem];
            bool adult = !age.HasValue || age.Value >= 23;   // Model Professional and the leader labels: 23+
            bool ng = newgen;

            if (det >= 14 && amb >= 12 && loy >= 15 && pre >= 14 && pro >= 15 && spo >= 15 && tem >= 15) return "Model Citizen";
            if (ng && tem <= 4 && pro <= 10) return "Temperamental";
            if (adult && pro == 20 && tem >= 10) return "Model Professional";
            if (adult && lead == 20 && det == 20) return "Born Leader";
            if (adult && lead >= 19 && tem >= 18 && spo >= 18) return "Charismatic Leader";
            if (det >= 14 && amb >= 14 && pro >= 14 && tem <= 9) return "Perfectionist";
            if (adult && lead >= 19) return "Leader";
            if (pro >= 18 && tem >= 10) return "Professional";
            if (det >= 18 && amb >= 12) return "Driven";
            if (det >= 18) return "Determined";
            // from here on Determination is 17 or less
            if (ng && det <= 9 && pro == 1) return "Slack";
            if (ng && det <= 9 && pro <= 4) return "Casual";
            if (ng && amb >= 16 && loy <= 3) return "Mercenary";
            if (ng && amb >= 16 && loy <= 6) return "Fickle";
            if (amb == 20 && loy <= 9) return "Very Ambitious";
            if (amb >= 16 && loy <= 9) return "Ambitious";
            if (ng && amb <= 5 && loy >= 11) return "Unambitious";
            if (ng && spo == 1 && det >= 11) return "Unsporting";
            if (ng && spo <= 4 && det >= 11) return "Realist";
            if (spo == 20 && det <= 9) return "Honest";
            if (spo >= 18 && det <= 9) return "Sporting";
            if (ng && det == 1 && amb <= 9) return "Easily Discouraged";
            if (ng && det <= 5 && amb <= 9) return "Low Determination";
            if (loy == 20 && amb <= 7) return "Very Loyal";   // FM says "Devoted" at a favourite club (not known here)
            if (loy >= 18 && amb <= 7) return "Loyal";
            if (ng && pre == 1 && det <= 9) return "Spineless";
            if (ng && pre <= 3 && det <= 9) return "Low Self-Belief";
            if (det >= 15 && pre == 20) return "Iron Willed";
            if (det >= 15 && pre >= 17) return "Resilient";
            if (pre >= 15 && tem >= 10 && spo >= 15 && pro <= 17) return "Light-Hearted";
            if (pre >= 15 && tem >= 10 && pro <= 10) return "Jovial";
            if (pre >= 15 && tem >= 10 && pro <= 17) return "Spirited";
            if (det >= 15 && pro >= 15) return "Resolute";
            if (det >= 15) return "Fairly Determined";
            if (pro >= 15) return "Fairly Professional";
            if (amb >= 15) return "Fairly Ambitious";
            if (loy >= 15) return "Fairly Loyal";
            if (spo >= 15) return "Fairly Sporting";
            return "Balanced";
        }

        /// FM's media handling style: a primary (Outspoken / Evasive / Level-headed / Media-friendly) and a modifier
        /// (Unflappable / Reserved). Level-headed is dropped when another part applies, as FM shows it.
        ///
        /// 0.10.23, from FM27's own labels (133 sets of values FM labelled, 128 players, 9-11 Dec logs: all agree; 115
        /// before): a hot head - Temperament 6 or less, or 7 with Sportsmanship 7 or less - is "Outspoken", with the calm
        /// primary after it unless that is Level-headed ("Outspoken, Media-friendly", "Outspoken, Evasive"; Valverde Tem 6
        /// "Outspoken", Bruno Fernandes Tem 7 Spo 5 "Outspoken"). Controversy 15+ is "Outspoken" alone, hot or not
        /// (Østigård Tem 6 Con 16). FM27 never showed Volatile, Short-tempered or Confrontational (the community rules'
        /// modifiers for those). Temperament 1-2 had no samples: Outspoken there is a guess.
        /// 1.0.1 (S9): that "all agree" had no player who is both Media-friendly and Unflappable. The later logs have one
        /// (Pre 15 Pro 17 Spo 14 Tem 17 Con 8 Loy 9, seen twice): FM says "Unflappable, Media-friendly", modifier first.
        public static string Media(byte[] v)
        {
            if (v == null || v.Length < 8) return null;
            int loy = v[Loy], pre = v[Pre], pro = v[Pro], spo = v[Spo], tem = v[Tem], con = v[Con];
            bool hot = tem <= 6 || (tem <= 7 && spo <= 7);
            string calm = pre >= 15 && pro >= 15 && tem <= 15 ? "Evasive"
                : loy >= 11 && (spo >= 12 || pro >= 13) ? "Level-headed"
                : "Media-friendly";
            bool unflappable = tem >= 15 && pre >= 15;
            bool reserved = con <= 5 && pro >= 15 && !hot && !unflappable;
            var parts = new System.Collections.Generic.List<string>();
            if (con >= 15) parts.Add("Outspoken");
            else if (hot)
            {
                parts.Add("Outspoken");
                if (calm != "Level-headed") parts.Add(calm);
            }
            else if (!(calm == "Level-headed" && (unflappable || reserved))) parts.Add(calm);
            // 1.0.1 (S9): FM writes this one pair the other way round ("Unflappable, Media-friendly"); Evasive stays first
            if (unflappable && parts.Count == 1 && parts[0] == "Media-friendly") parts.Insert(0, "Unflappable");
            else if (unflappable) parts.Add("Unflappable");
            else if (reserved) parts.Add("Reserved");
            return string.Join(", ", parts);
        }

        /// Same label? (case, spaces and hyphens ignored; FM's "Devoted" counts as "Very Loyal")
        public static bool SameLabel(string fm, string mine)
        {
            string N(string s) => new string((s ?? "").Where(char.IsLetter).Select(char.ToLowerInvariant).ToArray());
            string a = N(fm), b = N(mine);
            if (a == "devoted") a = "veryloyal";
            return a.Length > 0 && a == b;
        }

        /// For logs: the 8 values plus Determination / Leadership.
        public static string Describe(byte[] v, int det, int lead = -1)
        {
            if (v == null) return "no personality values";
            return string.Join(" ", Names.Select((n, i) => n.Substring(0, 3) + " " + v[i])) + $" Det {det}" + (lead >= 0 ? $" Lea {lead}" : "");
        }
    }
}
