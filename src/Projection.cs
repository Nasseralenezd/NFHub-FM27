using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;

namespace FM27CAPA
{
    /// "Click PA" popup: where each attribute could end up if the player reaches their PA.
    /// FM does not store future attributes, so this is an estimate (see Model below).
    /// 0.10.28: by default (PaTileClick = Panel) a click on the PA tile shows the same numbers inside FM's own attribute panel
    /// (AttrProjection, ProfileAttrs.cs); this opens with Popup, and (1.0.1, N4) on the pages without that panel: Personal,
    /// Contract, Transfer. Both read Model.Inputs / Model.ProjectAttr.
    static class Projection
    {
        static VisualElement _pop, _body;
        static Label _title, _sub, _foot;
        static PersonData _pd;
        static int _shown = -1;
        static Model.Group? _builtGroup;
        static readonly Dictionary<string, (Label cur, Label arrow, Label proj, Label delta)> _cells = new();

        public static void Toggle(PersonData pd, VisualElement anchor, VisualElement panel)
        {
            bool sameOpen = Ui.Attached(_pop) && ReferenceEquals(_pd, pd);
            Close();
            if (!sameOpen) Open(pd, anchor, panel);
        }

        public static void Close()
        {
            try { _pop?.RemoveFromHierarchy(); } catch { }
            _pop = null; _body = null; _pd = null; _panel = null; _builtGroup = null; _shown = -1;
            _cells.Clear();
        }

        static void Open(PersonData pd, VisualElement anchor, VisualElement panel)
        {
            _pd = pd;
            Model.EnsureInputs(pd);
            // True values come from game memory; the game's displayed values are the fallback.
            if (pd.Rec == null)
                foreach (var a in Model.AllAttributes) Game.Ensure(pd, "Attribute" + a.Key + ".PropertyValue");

            // Lives in FM's main root (not inside the player panel), so skin headers and panels that redraw later can't cover it;
            // right above FM's screens there, so FM's menus and dialogs still open over it (1.0.1, N4)
            var host = Ui.MainRoot() ?? panel;
            _panel = panel;
            const float W = 690f;
            _pop = new VisualElement { name = "capa-projection" };
            var ab = anchor.worldBound;
            var hb = host.worldBound;
            float x = Mathf.Max(8f, ab.xMax - hb.x - W);
            float y = ab.yMax - hb.y + 8f;
            Ui.Absolute(_pop, left: x, top: y);
            _pop.style.width = new StyleLength(W);
            Ui.Column(_pop);
            Ui.Box(_pop, Th.Fm("#161B22", 0.97f), 8f, Th.Fm("#F5C542", 0.55f), 1f);
            Ui.Pad(_pop, 16f, 12f);

            var head = new VisualElement();
            Ui.Row(head);
            head.style.justifyContent = new StyleEnum<Justify>(Justify.SpaceBetween);
            _title = Ui.Text("PROJECTED ATTRIBUTES", 15f, Th.Fm("#F5C542"), true);
            var close = new Button { text = "✕" };
            Il2CppSystem.Action act = (Action)Close;
            close.add_clicked(act);
            Ui.Box(close, Th.Fm("#FFFFFF", 0.06f), 4f, Th.Fm("#FFFFFF", 0.2f), 1f);
            close.style.color = new StyleColor(Th.Fm("#D0D7DE"));
            close.style.fontSize = new StyleLength(13f);
            Ui.Pad(close, 8f, 2f);
            head.Add(_title);
            head.Add(close);
            _pop.Add(head);

            _sub = Ui.Text("", 12f, Th.Fm("#AEB6BF"));
            Ui.Margin(_sub, 0f, 4f, 0f, 10f);
            _sub.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.Normal);
            _pop.Add(_sub);

            _body = new VisualElement();
            Ui.Row(_body, center: false);
            _body.style.alignItems = new StyleEnum<Align>(Align.FlexStart);
            _pop.Add(_body);

            _foot = Ui.Text("", 11f, Th.Fm("#8B949E"));
            _foot.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.Normal);
            Ui.Margin(_foot, 0f, 10f, 0f, 0f);
            _pop.Add(_foot);

            Hub.PlaceAboveScreens(host, _pop);
            _shown = -1;
            Render();
        }

        static VisualElement _panel;

        public static void Refresh(PersonData pd)
        {
            if (_pop is null) return;
            if (!ReferenceEquals(pd, _pd) || !Ui.Attached(_pop) || !Ui.Attached(_panel)) { Close(); return; }
            KeepPlace();
            if (pd.Version == _shown) return;
            Render();
        }

        /// FM can add a screen layer to the root later: stay above it (1.0.1, N4: was above everything, also FM's menus and dialogs).
        static void KeepPlace()
        {
            try
            {
                var parent = _pop.hierarchy.parent;
                if (!(parent is null)) Hub.PlaceAboveScreens(parent, _pop);
            }
            catch (Exception e) { Log.ErrOnce("projection place", e); }
        }

        static string Val(string prop) => _pd != null && _pd.Vals.TryGetValue(prop, out var s) ? s : null;

        static void Render()
        {
            if (_pd == null || _pop is null) return;
            _shown = _pd.Version;

            // 0.10.28: the same inputs as the numbers in FM's own attribute panel (ProfileAttrs), so both show one number
            var inp = Model.Inputs(_pd);
            string pos = inp.Pos;
            int age = inp.Age;
            var group = inp.Group;
            if (_builtGroup != group) BuildBody(group);

            int ca = _pd.CA, pa = _pd.PA;
            bool past = inp.Past;
            double g = inp.G;
            _title.text = past ? $"ATTRIBUTES - PAST GROWING AGE ({age})" : pa > 0 ? $"PROJECTED ATTRIBUTES AT PA {pa}" : "PROJECTED ATTRIBUTES";
            _sub.text = $"CA {Show(ca)} → PA {Show(pa)}   ·   {(pos.Length > 0 ? pos : "position ?")} ({Model.GroupName(group)})   ·   age {(age > 0 ? age.ToString() : "?")}";
            var rec = _pd.Rec;
            string hidden = "";
            if (rec != null)
            {
                int H(string k) => MemReader.Display(rec.Attrs[MemReader.AttrIndex[k]]);
                hidden = $"Hidden: Consistency {H("Consistency")} · Important Matches {H("ImportantMatches")} · " +
                         $"Injury Proneness {H("InjuryProneness")} · Versatility {H("Versatility")} · Dirtiness {H("Dirtiness")}\n";
            }
            _foot.text = hidden + (past
                ? $"No growth expected: from {Model.GrowthEndAge} FM's own potential estimate equals a player's current ability" +
                  (pa > ca && ca > 0 ? $", so PA {Show(pa)} is not reachable any more (it is ability lost or never reached). " : ". ") +
                  (age >= 30 ? "Physical attributes usually decline from about 30." : "")
                : "Estimate only. FM does not store a player's future attributes; growth depends on training, " +
                  "playing time, personality and injuries. This spreads the CA→PA gap over the attributes that " +
                  "matter for the position.");

            foreach (var kv in _cells)
            {
                var (lc, la, lp, ld) = kv.Value;
                la.text = past ? "" : "→";   // past growing age: the current values only, no projection
                double w = Model.Weight(group, kv.Key, age);
                int cur, proj;
                if (rec != null && MemReader.AttrIndex.TryGetValue(kv.Key, out var ai))
                {
                    // true 1-100 value from the game database
                    byte rv = rec.Attrs[ai];
                    cur = MemReader.Display(rv);
                    proj = Model.ProjectAttr(rv, g, w);
                }
                else
                {
                    string raw = Val("Attribute" + kv.Key + ".PropertyValue");
                    cur = Model.ParseAttr(raw);
                    if (cur <= 0)
                    {
                        lc.text = raw == null ? "…" : "-";
                        lp.text = ""; ld.text = "";
                        continue;
                    }
                    proj = Model.Project(cur, g, w);
                }
                int d = proj - cur;
                lc.text = cur.ToString();
                lc.style.color = new StyleColor(Th.FmAttr(cur));
                lp.text = past ? "" : proj.ToString();
                lp.style.color = new StyleColor(d > 0 ? Th.FmAttr(proj) : Th.Fm("#6E7681"));
                ld.text = d > 0 ? "+" + d : "";
                ld.style.color = new StyleColor(Th.Fm("#4CD68A"));
            }
        }

        static string Show(int v) => Ui.Num(v);

        internal static Color AttrColor(int v)
        {
            if (v >= 16) return Ui.Hex("#4CD68A");
            if (v >= 11) return Ui.Hex("#E8D25A");
            if (v >= 6) return Ui.Hex("#F0A04B");
            return Ui.Hex("#E06C5A");
        }

        static void BuildBody(Model.Group group)
        {
            _builtGroup = group;
            _cells.Clear();
            _body.Clear();
            foreach (var (title, attrs) in Model.Columns(group))
            {
                var col = new VisualElement();
                Ui.Column(col);
                col.style.width = new StyleLength(214f);
                Ui.Margin(col, 0f, 0f, 12f, 0f);
                var h = Ui.Text(title.ToUpperInvariant(), 11f, Th.Fm("#AEB6BF"), true);
                Ui.Margin(h, 0f, 0f, 0f, 4f);
                col.Add(h);
                foreach (var a in attrs)
                {
                    var row = new VisualElement();
                    Ui.Row(row);
                    row.style.height = new StyleLength(19f);
                    var name = Ui.Text(a.Label, 12f, Th.Fm("#D0D7DE"));
                    name.style.width = new StyleLength(120f);
                    var cur = Ui.Text("…", 12f, Th.Fm("#D0D7DE"), true);
                    cur.style.width = new StyleLength(22f);
                    cur.style.unityTextAlign = new StyleEnum<TextAnchor>(TextAnchor.MiddleRight);
                    var arrow = Ui.Text("→", 11f, Th.Fm("#6E7681"));
                    arrow.style.width = new StyleLength(18f);
                    arrow.style.unityTextAlign = new StyleEnum<TextAnchor>(TextAnchor.MiddleCenter);
                    var proj = Ui.Text("", 12f, Th.Fm("#D0D7DE"), true);
                    proj.style.width = new StyleLength(22f);
                    var delta = Ui.Text("", 11f, Th.Fm("#4CD68A"));
                    delta.style.width = new StyleLength(28f);
                    Ui.Margin(delta, 4f, 0f, 0f, 0f);
                    row.Add(name); row.Add(cur); row.Add(arrow); row.Add(proj); row.Add(delta);
                    col.Add(row);
                    _cells[a.Key] = (cur, arrow, proj, delta);
                }
                _body.Add(col);
            }
        }
    }

    /// The estimate. Deliberately simple and explainable:
    ///   g = (PA - CA) / (200 - CA)                 share of the remaining ability headroom still to come
    ///   projected = cur + (20 - cur) * g * w        w = how much this attribute matters for the position,
    ///                                               scaled by how attributes of that kind develop at this age
    static class Model
    {
        public enum Group { GK, CB, FB, DM, CM, AM, ST }
        public record Attr(string Key, string Label, string Cat);

        static Attr A(string k, string l, string c) => new Attr(k, l, c);

        public static readonly Attr[] Goalkeeping =
        {
            A("AerialReach", "Aerial Reach", "G"), A("CommandOfArea", "Command Of Area", "G"), A("Communication", "Communication", "G"),
            A("Eccentricity", "Eccentricity", "G"), A("FirstTouch", "First Touch", "T"), A("Handling", "Handling", "G"),
            A("Kicking", "Kicking", "G"), A("OneOnOnes", "One On Ones", "G"), A("Passing", "Passing", "T"),
            A("TendencyToPunch", "Punching (Tendency)", "G"), A("Reflexes", "Reflexes", "G"),
            A("RushingOut", "Rushing Out (Tendency)", "G"), A("Throwing", "Throwing", "G"),
            A("FreeKicks", "Free Kick Taking", "T"), A("PenaltyTaking", "Penalty Taking", "T"), A("Technique", "Technique", "T"),
        };

        public static readonly Attr[] Technical =
        {
            A("Corners", "Corners", "T"), A("Crossing", "Crossing", "T"), A("Dribbling", "Dribbling", "T"),
            A("Finishing", "Finishing", "T"), A("FirstTouch", "First Touch", "T"), A("FreeKicks", "Free Kick Taking", "T"),
            A("Heading", "Heading", "T"), A("LongShots", "Long Shots", "T"), A("LongThrows", "Long Throws", "T"),
            A("Marking", "Marking", "T"), A("Passing", "Passing", "T"), A("PenaltyTaking", "Penalty Taking", "T"),
            A("Tackling", "Tackling", "T"), A("Technique", "Technique", "T"),
        };

        public static readonly Attr[] Mental =
        {
            A("Aggression", "Aggression", "M"), A("Anticipation", "Anticipation", "M"), A("Bravery", "Bravery", "M"),
            A("Composure", "Composure", "M"), A("Concentration", "Concentration", "M"), A("Decisions", "Decisions", "M"),
            A("Determination", "Determination", "M"), A("Flair", "Flair", "M"), A("Leadership", "Leadership", "M"),
            A("Movement", "Off The Ball", "M"), A("Positioning", "Positioning", "M"), A("Teamwork", "Teamwork", "M"),
            A("Vision", "Vision", "M"), A("WorkRate", "Work Rate", "M"),
        };

        public static readonly Attr[] Physical =
        {
            A("Acceleration", "Acceleration", "P"), A("Agility", "Agility", "P"), A("Balance", "Balance", "P"),
            A("JumpingReach", "Jumping Reach", "P"), A("NaturalFitness", "Natural Fitness", "P"), A("Pace", "Pace", "P"),
            A("Stamina", "Stamina", "P"), A("Strength", "Strength", "P"),
        };

        public static IEnumerable<Attr> AllAttributes
        {
            get
            {
                var seen = new HashSet<string>();
                foreach (var set in new[] { Goalkeeping, Technical, Mental, Physical })
                    foreach (var a in set)
                        if (seen.Add(a.Key)) yield return a;
            }
        }

        static readonly Dictionary<string, string> CatOf = BuildCats();
        static Dictionary<string, string> BuildCats()
        {
            var d = new Dictionary<string, string>();
            foreach (var set in new[] { Technical, Mental, Physical, Goalkeeping })
                foreach (var a in set) d.TryAdd(a.Key, a.Cat);
            return d;
        }

        public static IEnumerable<(string, Attr[])> Columns(Group g)
        {
            if (g == Group.GK) { yield return ("Goalkeeping", Goalkeeping); }
            else yield return ("Technical", Technical);
            yield return ("Mental", Mental);
            yield return ("Physical", Physical);
        }

        static readonly Dictionary<Group, HashSet<string>> Key = new()
        {
            [Group.GK] = new() { "AerialReach", "CommandOfArea", "Communication", "Handling", "Kicking", "OneOnOnes", "Reflexes", "Throwing", "Agility", "Anticipation", "Concentration", "Decisions", "Positioning", "Composure" },
            [Group.CB] = new() { "Heading", "Marking", "Tackling", "Positioning", "Anticipation", "Concentration", "Decisions", "Bravery", "Composure", "JumpingReach", "Strength", "Pace", "Acceleration" },
            [Group.FB] = new() { "Crossing", "Marking", "Tackling", "Dribbling", "Passing", "Positioning", "Anticipation", "Decisions", "Teamwork", "WorkRate", "Pace", "Acceleration", "Stamina", "Agility" },
            [Group.DM] = new() { "Tackling", "Marking", "Passing", "FirstTouch", "Positioning", "Anticipation", "Decisions", "Composure", "Concentration", "Teamwork", "WorkRate", "Stamina", "Strength" },
            [Group.CM] = new() { "Passing", "FirstTouch", "Technique", "Tackling", "Vision", "Decisions", "Anticipation", "Composure", "Teamwork", "WorkRate", "Movement", "Stamina" },
            [Group.AM] = new() { "Dribbling", "Crossing", "Passing", "FirstTouch", "Technique", "Flair", "Vision", "Movement", "Decisions", "Composure", "Anticipation", "Pace", "Acceleration", "Agility" },
            [Group.ST] = new() { "Finishing", "FirstTouch", "Heading", "Technique", "Dribbling", "Movement", "Composure", "Anticipation", "Decisions", "Pace", "Acceleration", "Strength", "JumpingReach" },
        };

        // Attributes that don't grow with ability (tendencies / personality-driven).
        static readonly HashSet<string> Static = new() { "Determination", "Eccentricity", "TendencyToPunch", "RushingOut" };
        static readonly HashSet<string> Slow = new() { "Flair", "Leadership", "Aggression" };

        /// Does this attribute grow with ability at all (1.0.1: FILTERS offers CA / PA for these)? Not the tendencies above,
        /// the hidden ones, the feet or the personality values.
        public static bool Grows(string key) => key != null && CatOf.ContainsKey(key) && !Static.Contains(key);

        /// 1.0.1, FILTERS' "at PA" minimums: the attribute's Weight per position group and age (0 to GrowthEndAge - 1: later
        /// nothing grows), worked out once per query instead of per player. 0 where NFHub's player page doesn't list the
        /// attribute for the group (a keeper's outfield technicals and the other way round): no estimate there either.
        public static double[,] WeightTable(string key)
        {
            var t = new double[7, GrowthEndAge];
            for (int g = 0; g < 7; g++)
            {
                if (!Columns((Group)g).Any(c => c.Item2.Any(a => a.Key == key))) continue;
                for (int age = 0; age < GrowthEndAge; age++) t[g, age] = Weight((Group)g, key, age);
            }
            return t;
        }

        /// Position group from the 15 position ratings in memory (best-rated position decides).
        /// Order: GK, SW, DL, DC, DR, DM, ML, MC, MR, AML, AMC, AMR, ST, WBL, WBR.
        public static Group GroupFromRatings(byte[] r)
        {
            if (r == null || r.Length < 15) return Group.CM;
            int best = 0;
            for (int i = 1; i < 15; i++) if (r[i] > r[best]) best = i;
            return best switch
            {
                0 => Group.GK,
                1 or 3 => Group.CB,
                2 or 4 or 13 or 14 => Group.FB,
                5 => Group.DM,
                7 => Group.CM,
                12 => Group.ST,
                _ => Group.AM,
            };
        }

        public static Group GroupFor(string pos)
        {
            var p = (pos ?? "").ToUpperInvariant();
            // first listed position decides
            int comma = p.IndexOf(',');
            if (comma > 0) p = p.Substring(0, comma);
            if (p.Contains("GK")) return Group.GK;
            if (p.Contains("ST")) return Group.ST;
            if (p.Contains("DM")) return Group.DM;
            if (p.Contains("WB")) return Group.FB;
            if (p.StartsWith("D"))
                return p.Contains("C") ? Group.CB : Group.FB;
            if (p.Contains("AM")) return Group.AM;
            if (p.StartsWith("M"))
                return p.Contains("C") ? Group.CM : Group.AM;
            return Group.CM;
        }

        public static string GroupName(Group g) => g switch
        {
            Group.GK => "goalkeeper", Group.CB => "centre-back", Group.FB => "full-back / wing-back",
            Group.DM => "defensive midfielder", Group.CM => "central midfielder",
            Group.AM => "attacking midfielder / winger", Group.ST => "striker", _ => "",
        };

        /// FM's own "done growing" age. FM's potential estimate for a player (the perceived PA, P-0x13) equals
        /// his current ability for 99.9% of players aged 28+ in the save checked for 0.9.4 (19.7% at 27,
        /// 10% at 24, 3% at 21): FM itself expects no more growth from 28, so NFHub counts none either.
        /// A former star's PA - CA (Ronaldinho at 46: CA 71, PA 190) is ability lost or never reached,
        /// not room to grow. Players only: staff ability grows with experience at any age.
        public const int GrowthEndAge = 28;

        /// Past growing age? (age unknown - before the in-game date is read - counts as not past)
        public static bool PastGrowth(int? age) => age.HasValue && age.Value >= GrowthEndAge;

        /// A player's room to grow: PA - CA, none from GrowthEndAge.
        public static int GrowthRoom(int ca, int pa, int? age) => PastGrowth(age) ? 0 : Math.Max(0, pa - ca);

        /// Share of the remaining ability headroom still to come (0 past growing age).
        public static double Growth(int ca, int pa, int? age)
        {
            if (PastGrowth(age) || ca <= 0 || pa <= ca || ca >= 200) return 0;
            return Math.Clamp((pa - ca) / (double)(200 - ca), 0, 1);
        }

        public static double Weight(Group g, string attr, int age)
        {
            if (Static.Contains(attr)) return 0;
            bool key = Key[g].Contains(attr);
            double w = key ? 1.0 : Slow.Contains(attr) ? 0.15 : attr == "NaturalFitness" ? 0.25 : 0.35;
            string cat = CatOf.TryGetValue(attr, out var c) ? c : "M";
            if (g == Group.GK && !key && cat == "T") w = 0.1;
            if (age <= 0) age = 24;
            double ageMod = cat switch
            {
                "P" => age <= 24 ? 1.0 : age <= 28 ? 0.6 : age <= 31 ? 0.25 : 0.0,
                "M" => 1.0,
                _ => age <= 26 ? 1.0 : age <= 30 ? 0.8 : 0.5,
            };
            return w * ageMod;
        }

        /// What the projection needs to know about a player on FM's profile (0.10.28). The PA pop-up (Projection) and
        /// the numbers in FM's own attribute panel (AttrProjection, ProfileAttrs.cs) both read it here, the same way,
        /// so they show one number: the position group from FM's position text (BestPositionShortString, else
        /// NaturalPositionShortString, as the pop-up always did; not the memory ratings NFHub's player page uses),
        /// the age FM shows (Age), and the growth share from CA / PA.
        public readonly struct Input
        {
            public readonly Group Group;
            public readonly double G;          // Growth: share of the remaining headroom still to come (0: none)
            public readonly int Age;           // FM's age, -1 unknown (Weight counts that as 24, Growth as not past)
            public readonly string Pos;        // FM's position text, "" unknown
            public readonly bool PosKnown;     // FM answered with a position text (else Group is the "" default)
            public readonly bool AgeKnown;     // FM answered with an age
            public readonly bool Past;         // past growing age (PastGrowth)

            public Input(Group group, double g, int age, string pos, bool posKnown, bool ageKnown, bool past)
            {
                Group = group; G = g; Age = age; Pos = pos; PosKnown = posKnown; AgeKnown = ageKnown; Past = past;
            }
        }

        /// Ask FM for what Inputs reads (no-op once asked).
        public static void EnsureInputs(PersonData pd)
        {
            if (pd == null) return;
            Game.Ensure(pd, "Age");
            Game.Ensure(pd, "BestPositionShortString");
            Game.Ensure(pd, "NaturalPositionShortString");
        }

        public static Input Inputs(PersonData pd)
        {
            string V(string p) => pd != null && pd.Vals.TryGetValue(p, out var s) ? s : null;
            string best = V("BestPositionShortString"), nat = V("NaturalPositionShortString"), ageText = V("Age");
            string pos = best ?? nat ?? "";
            int age = Game.ParseInt(ageText, -1);
            int? knownAge = age > 0 ? age : (int?)null;
            int ca = pd?.CA ?? -1, pa = pd?.PA ?? -1;
            return new Input(GroupFor(pos), Growth(ca, pa, knownAge), age, pos, best != null || nat != null, ageText != null, PastGrowth(knownAge));
        }

        /// A true 1-100 attribute value projected to PA, shown on FM's 1-20 scale (never below today's value):
        /// rv + (100 - rv) * g * w. The PA pop-up and FM's attribute panel call this; NFHub's player page
        /// (HubDetail.RenderDetailBody) has the same formula written out.
        public static int ProjectAttr(byte rv, double g, double w)
            => Math.Max(MemReader.Display(rv), MemReader.Display((byte)Math.Min(100, Math.Round(rv + (100 - rv) * g * w))));

        public static int Project(int cur, double g, double w)
        {
            if (cur <= 0) return cur;
            double p = cur + (20 - cur) * g * w;
            int r = (int)Math.Round(p, MidpointRounding.AwayFromZero);
            return Math.Max(cur, Math.Min(20, r));
        }

        /// Attribute text from the game: "15", or a scouting range like "11-15" (use midpoint).
        /// Values on FM's internal 1-100 scale are converted to 1-20.
        public static int ParseAttr(string s)
        {
            if (string.IsNullOrEmpty(s)) return -1;
            int a = Game.ParseInt(s, -1);
            if (a < 0) return -1;
            int dash = s.IndexOf('-', 1);
            if (dash > 0)
            {
                int b = Game.ParseInt(s.Substring(dash + 1), -1);
                if (b > a) a = (a + b + 1) / 2;
            }
            if (a > 20) a = (int)Math.Round(a / 5.0);
            return a;
        }
    }
}
