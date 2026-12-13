using System;
using System.Collections.Generic;
using System.Linq;

namespace FM27CAPA
{
    /// One staff attribute: where it sits relative to the person object P and on which scale.
    public sealed class StaffAttr
    {
        public string Key, Label, Short, Group;
        public int Off;      // relative to P
        public bool X5;      // stored 1-100 like player attributes (shown (b+2)/5); else stored 1-20
        public int Slot;     // position in StaffRecord.Vals
    }

    /// True values of one staff member from game memory.
    public class StaffRecord
    {
        public int CA, PA;
        public byte[] Vals;          // 1-20, in StaffAttrs order
        public short DobDay, DobYear;
        public int Get(string key) => Staff.ByKey.TryGetValue(key, out var a) ? Vals[a.Slot] : 0;
    }

    /// One staff member in the full-database index used by NFHub.
    public class StaffInfo
    {
        public int Index, Uid;
        public long Ptr;
        public StaffRecord Rec;
        public string First, Last, Full, Common, Name, Search;
        public double SortScore;     // NFHub's role sort key (main thread only)
        public int Nation = -1;      // NationInfo.Id, -1 unknown
        public int Qual;             // coaching qualification, signed byte at P+0x13C: 1-7 a licence (1 = continental pro),
                                     // negative = studying for one, 8 = none, 0 = none on record (all board members checked)
        public bool Female;          // a woman (person +0x19 bit 0x10, as players; 0.10.8)
        /// 0.10.26: his job when the list was read - the job object behind P+0xA8: its team (+0x10) and job type (+0x26;
        /// 20/21 assistant manager, 14 scout, 34 goalkeeping coach). 0 / 0: none. For FM's judge of the manager's own
        /// players (MemReader.RoleJudges), which re-reads it before use.
        public long JobTeam;
        public byte JobType;
    }

    /// Staff layout (FM27, verified 2 Dec 2026 against FM's own exact values for 43 staff:
    /// every attribute matched at exactly one offset). Staff are a separate person type in the
    /// same person table as players, with names, index, unique id and date of birth at the same
    /// places. Staff CA/PA (int16 at P-0x26 / P-0x24) has no FM ground truth (FM gates it), but
    /// CA <= PA for every sample and the top coaches sit at 190-200.
    static class Staff
    {
        public const int OffCA = -0x26, OffPA = -0x24;

        static StaffAttr A(string key, string label, string sh, string group, int off, bool x5) =>
            new StaffAttr { Key = key, Label = label, Short = sh, Group = group, Off = off, X5 = x5 };

        public static readonly StaffAttr[] Attrs =
        {
            A("Attacking", "Attacking", "Att", "Coaching", -0xCE, true),
            A("Defending", "Defending", "Def", "Coaching", -0xCD, true),
            A("CoachingFitness", "Fitness", "Fit", "Coaching", -0xCC, true),
            A("GoalkeepingCoaching", "Goalkeeping", "GK", "Coaching", -0xD5, true),
            A("Possession", "Possession", "Pos", "Coaching", -0xCB, true),
            A("SetPieces", "Set Pieces", "SP", "Coaching", -0xBD, true),
            A("Tactical", "Tactical", "Tac", "Coaching", -0xC9, true),
            A("Technical", "Technical", "Tec", "Coaching", -0xCA, true),
            A("WorkingWithYoungster", "Working With Youngsters", "WWY", "Coaching", -0xE4, false),
            A("Adaptability", "Adaptability", "Ada", "Mental", 0x70, false),
            A("Authority", "Authority", "Aut", "Mental", -0xEC, false),
            A("Determination", "Determination", "Det", "Mental", -0xE3, true),
            A("Motivating", "Motivating", "Mot", "Mental", -0xD1, true),
            A("PeopleManagement", "People Management", "PM", "Mental", -0xD2, true),
            A("JudgingPlayerAbility", "Judging Player Ability", "JPA", "Knowledge", -0xD4, true),
            A("JudgingPlayerPotential", "Judging Player Potential", "JPP", "Knowledge", -0xD3, true),
            A("JudgingStaffAbility", "Judging Staff Ability", "JSA", "Knowledge", -0xBE, true),
            A("Negotiating", "Negotiating", "Neg", "Knowledge", -0xBF, true),
            A("TacticalKnowledge", "Tactical Knowledge", "TK", "Knowledge", -0xCF, true),
            A("AnalysingData", "Analysing Data", "Data", "Knowledge", -0xC4, true),
            A("Physiotherapy", "Physiotherapy", "Phy", "Medical", -0xD0, true),
            A("SportsScience", "Sports Science", "SS", "Medical", -0xC1, true),
        };

        public static readonly Dictionary<string, StaffAttr> ByKey = Build();
        static Dictionary<string, StaffAttr> Build()
        {
            var d = new Dictionary<string, StaffAttr>();
            for (int i = 0; i < Attrs.Length; i++) { Attrs[i].Slot = i; d[Attrs[i].Key] = Attrs[i]; }
            return d;
        }

        public static readonly string[] Groups = { "Coaching", "Mental", "Knowledge", "Medical" };

        static Dictionary<string, StaffAttr> _byLabel;

        /// A staff attribute by FM's name for it (its Label, any case; FM's English writes "Analyzing Data" for NFHub's
        /// "Analysing Data"), or null. Used on FM's staff profile, its hover card and its staff tables' header tooltips.
        public static StaffAttr AttrByLabel(string label)
        {
            if (string.IsNullOrEmpty(label)) return null;
            if (_byLabel == null)
            {
                var d = new Dictionary<string, StaffAttr>(StringComparer.OrdinalIgnoreCase);
                foreach (var x in Attrs)
                {
                    d[x.Label] = x;
                    if (x.Label.IndexOf("Analys", StringComparison.OrdinalIgnoreCase) >= 0) d[x.Label.Replace("Analys", "Analyz")] = x;
                }
                _byLabel = d;
            }
            return _byLabel.TryGetValue(label.Trim(), out var r) ? r : null;
        }

        /// Does FM's word for a staff attribute fit NFHub's true 1-20 value? The bands FM's words showed against NFHub's
        /// values on 11 Dec 2026 (capa.log, 290+ values, no exception): Unsuited 1-3, Reasonable 4-6, Competent 7-9,
        /// Average 10-11, Good 12-14, Very Good 15-17, Outstanding 18-19, Elite 20; one step of slack at each end.
        /// Null: a word this check doesn't know (FM in another language). The numbers that replace FM's words are only
        /// drawn where most of the words fit: a wrong person (or a stale row) can't put someone else's numbers there.
        public static bool? WordFits(string word, int v)
        {
            int lo, hi;
            switch ((word ?? "").Trim().ToLowerInvariant())
            {
                case "unsuited": lo = 1; hi = 3; break;
                case "reasonable": lo = 4; hi = 6; break;
                case "competent": lo = 7; hi = 9; break;
                case "average": lo = 10; hi = 11; break;
                case "good": lo = 12; hi = 14; break;
                case "very good": lo = 15; hi = 17; break;
                case "outstanding": lo = 18; hi = 19; break;
                case "elite": lo = 20; hi = 20; break;
                default: return null;
            }
            return v >= lo - 1 && v <= hi + 1;
        }

        /// FM's word (not a number, not a dash): it has a letter.
        public static bool IsWord(string w)
        {
            if (string.IsNullOrEmpty(w)) return false;
            foreach (char c in w) if (char.IsLetter(c)) return true;
            return false;
        }

        /// The person's name as FM writes it (its short, full or common name), any case.
        public static bool SameName(StaffInfo s, string name)
        {
            if (s == null || string.IsNullOrEmpty(name)) return false;
            return string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase)
                || string.Equals(s.Full, name, StringComparison.OrdinalIgnoreCase)
                || string.Equals(s.Common, name, StringComparison.OrdinalIgnoreCase);
        }

        // ------------------------------------------------------------ roles (simple, explainable scores 1-20)

        /// FM's staff jobs (the ones a club hires). Board seats aren't here: they can't be signed.
        public enum Role
        {
            Any, Manager, AssistantManager, Coach, FitnessCoach, GkCoach, SetPieceCoach,
            YouthCoach, HeadOfYouth, YouthTeamManager, YouthAssistantManager,
            DirectorOfFootball, TechnicalDirector, ChiefScout, Scout, RecruitmentAnalyst, LoanManager,
            PerformanceAnalyst, HeadPerformanceAnalyst,
            HeadPhysio, Physio, HeadOfSportsScience, SportsScientist, ChiefDoctor, Doctor,
        }

        /// One job: its weighted key attributes ("#coach" = the person's best four coaching categories).
        /// BestAt leaves out the head-of variants (they'd repeat the base job next to it).
        public sealed class RoleDef
        {
            public Role Role;
            public string Label, Group;
            public (string key, double w)[] Weights;
            public bool InBestAt = true;
        }

        static RoleDef R(Role role, string label, string group, bool best, params (string, double)[] w) =>
            new RoleDef { Role = role, Label = label, Group = group, Weights = w, InBestAt = best };

        const string TK = "TacticalKnowledge", PM = "PeopleManagement", Mot = "Motivating", Det = "Determination", Aut = "Authority", Ada = "Adaptability",
                     JPA = "JudgingPlayerAbility", JPP = "JudgingPlayerPotential", JSA = "JudgingStaffAbility", Neg = "Negotiating", WWY = "WorkingWithYoungster",
                     Data = "AnalysingData", Phy = "Physiotherapy", SS = "SportsScience", Fit = "CoachingFitness", Coach4 = "#coach";

        /// NFHub's own job ratings, 1-20: weighted averages of the attributes each job is judged on
        /// (FM's key attributes for the job). Not FM's star ratings, which FM doesn't keep in memory.
        public static readonly RoleDef[] RoleDefs =
        {
            R(Role.Manager, "Head coach / manager", "Coaching", true, (TK, 3), (PM, 2), (Mot, 2), ("Tactical", 1), (Aut, 1), (Det, 1), (Ada, 1)),
            R(Role.AssistantManager, "Assistant manager", "Coaching", true, (TK, 2), (JPA, 2), (PM, 2), (JPP, 1), (Mot, 1), ("Tactical", 1), (Det, 1)),
            // FM's key attributes for Coach (FM27 staff profile): the five coaching areas + Authority, Determination, Motivating
            R(Role.Coach, "First-team coach", "Coaching", true, ("Attacking", 1), ("Defending", 1), (Fit, 1), ("Tactical", 1), ("Technical", 1), (Aut, 1), (Det, 1), (Mot, 1)),
            R(Role.FitnessCoach, "Fitness coach", "Coaching", true, (Fit, 3), (SS, 1), (Det, 1), (Mot, 1)),
            R(Role.GkCoach, "Goalkeeping coach", "Coaching", true, ("GoalkeepingCoaching", 3), (Det, 1), (Mot, 1)),
            R(Role.SetPieceCoach, "Set piece coach", "Coaching", true, ("SetPieces", 3), ("Tactical", 1), (Det, 1), (Mot, 1)),
            R(Role.YouthCoach, "Youth coach", "Youth", true, (WWY, 3), (Coach4, 2), (Det, 1), (Mot, 1)),
            // FM's key attributes for Head of Youth Development (FM27 staff profile)
            R(Role.HeadOfYouth, "Head of youth dev.", "Youth", true, (WWY, 1), (JPA, 1), (JPP, 1)),
            R(Role.YouthTeamManager, "Youth team manager", "Youth", false, (WWY, 3), (TK, 2), (PM, 2), (Mot, 1), ("Tactical", 1), (Det, 1)),
            R(Role.YouthAssistantManager, "Youth assistant", "Youth", false, (WWY, 3), (TK, 1), (JPA, 1), (JPP, 1), (PM, 1), (Coach4, 1)),
            R(Role.DirectorOfFootball, "Director of football", "Recruitment", true, (JPA, 2), (JPP, 2), (JSA, 2), (Neg, 2), (PM, 1)),
            R(Role.TechnicalDirector, "Technical director", "Recruitment", true, (JSA, 2), (JPA, 1), (JPP, 1), (TK, 1), (WWY, 1), (PM, 1)),
            R(Role.ChiefScout, "Chief scout", "Recruitment", false, (JPA, 2), (JPP, 2), (JSA, 1), (Ada, 1), (PM, 1)),
            R(Role.Scout, "Scout", "Recruitment", true, (JPA, 2), (JPP, 2), (Ada, 1)),
            R(Role.RecruitmentAnalyst, "Recruitment analyst", "Recruitment", true, (Data, 2), (JPA, 2), (JPP, 1)),
            R(Role.LoanManager, "Loan manager", "Recruitment", true, (Neg, 2), (PM, 2), (JPA, 1), (JPP, 1)),
            R(Role.PerformanceAnalyst, "Performance analyst", "Analysis", true, (Data, 3), (TK, 2), (JPA, 1)),
            R(Role.HeadPerformanceAnalyst, "Head perf. analyst", "Analysis", false, (Data, 3), (TK, 2), (JPA, 1), (PM, 1)),
            R(Role.HeadPhysio, "Head physio", "Medical", false, (Phy, 3), (SS, 1), (PM, 1)),
            R(Role.Physio, "Physio", "Medical", true, (Phy, 3), (SS, 1)),
            R(Role.HeadOfSportsScience, "Head of sports science", "Medical", false, (SS, 3), (Phy, 1), (Fit, 1), (PM, 1)),
            R(Role.SportsScientist, "Sports scientist", "Medical", true, (SS, 3), (Phy, 1), (Fit, 1)),
            R(Role.ChiefDoctor, "Chief doctor", "Medical", false, (Phy, 2), (SS, 2), (PM, 1)),
            R(Role.Doctor, "Doctor", "Medical", true, (Phy, 2), (SS, 2)),
        };

        static readonly Dictionary<Role, string> RoleAliases = new()
        {
            [Role.Manager] = "head coach boss gaffer", [Role.AssistantManager] = "assistant coach number two",
            [Role.Coach] = "coach first team", [Role.GkCoach] = "gk keeper goalkeeper", [Role.FitnessCoach] = "physical conditioning",
            [Role.HeadOfYouth] = "head of youth development academy", [Role.YouthTeamManager] = "under 18 19 20 21 23 head coach u18 u19 u21 u23 reserve",
            [Role.YouthAssistantManager] = "under 18 19 20 21 23 assistant coach u18 u19 u21 u23",
            [Role.DirectorOfFootball] = "dof sporting director general manager", [Role.TechnicalDirector] = "technical director",
            [Role.ChiefScout] = "head scout", [Role.PerformanceAnalyst] = "video match analyst", [Role.HeadPerformanceAnalyst] = "chief analyst",
            [Role.HeadPhysio] = "chief physio", [Role.SportsScientist] = "sports science", [Role.HeadOfSportsScience] = "sports science head",
        };

        public static string AliasesOf(Role r) => RoleAliases.TryGetValue(r, out var a) ? a : "";

        // ---- FM job titles (English, as FM answers JobString: "Head Coach", "Under 21s Assistant Coach")

        static readonly Dictionary<string, Role> TitleRoles = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Head Coach"] = Role.Manager, ["Manager"] = Role.Manager, ["Caretaker Manager"] = Role.Manager,
            ["Assistant Coach"] = Role.AssistantManager, ["Assistant Manager"] = Role.AssistantManager,
            ["Coach"] = Role.Coach, ["First Team Coach"] = Role.Coach, ["First-Team Coach"] = Role.Coach,
            ["Fitness Coach"] = Role.FitnessCoach, ["Goalkeeping Coach"] = Role.GkCoach, ["Set Piece Coach"] = Role.SetPieceCoach,
            ["Youth Coach"] = Role.YouthCoach, ["Head of Youth Development"] = Role.HeadOfYouth,
            ["Director of Football"] = Role.DirectorOfFootball, ["General Manager"] = Role.DirectorOfFootball, ["Sporting Director"] = Role.DirectorOfFootball,
            ["Technical Director"] = Role.TechnicalDirector, ["Chief Scout"] = Role.ChiefScout, ["Scout"] = Role.Scout,
            ["Recruitment Analyst"] = Role.RecruitmentAnalyst, ["Loan Manager"] = Role.LoanManager,
            ["Performance Analyst"] = Role.PerformanceAnalyst, ["Head Performance Analyst"] = Role.HeadPerformanceAnalyst,
            ["Head Physio"] = Role.HeadPhysio, ["Physio"] = Role.Physio, ["Physiotherapist"] = Role.Physio,
            ["Head of Sports Science"] = Role.HeadOfSportsScience, ["Sports Scientist"] = Role.SportsScientist,
            ["Chief Doctor"] = Role.ChiefDoctor, ["Doctor"] = Role.Doctor, ["Club Doctor"] = Role.Doctor,
        };

        static readonly System.Text.RegularExpressions.Regex YouthTeam =
            new(@"^(Under \d+s|U\d+s?|Reserve Team|Reserves|B Team|Youth Team)\s+", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        /// The NFHub job of an FM job title, or Any when the title isn't known (another language, a board
        /// seat, a title NFHub has no job for). Youth-team titles map to the youth jobs ("Under 19s Head
        /// Coach" = Youth team manager); other youth-team staff to their job ("Under 21s Physio" = Physio).
        public static Role RoleOfTitle(string title)
        {
            if (string.IsNullOrWhiteSpace(title)) return Role.Any;
            title = title.Trim();
            var m = YouthTeam.Match(title);
            if (m.Success)
            {
                var baseRole = RoleOfTitle(title.Substring(m.Length));
                return baseRole switch
                {
                    Role.Manager => Role.YouthTeamManager,
                    Role.AssistantManager => Role.YouthAssistantManager,
                    Role.Coach => Role.YouthCoach,
                    _ => baseRole,
                };
            }
            return TitleRoles.TryGetValue(title, out var r) ? r : Role.Any;
        }

        /// Someone whose job is `job` belongs in a search for `wanted`: the same job, or its head-of /
        /// base pair (a physio search also shows head physios, and the other way round).
        public static bool JobFits(Role wanted, Role job)
        {
            if (wanted == job) return true;
            static Role Base(Role r) => r switch
            {
                Role.ChiefScout => Role.Scout, Role.HeadPhysio => Role.Physio, Role.HeadOfSportsScience => Role.SportsScientist,
                Role.ChiefDoctor => Role.Doctor, Role.HeadPerformanceAnalyst => Role.PerformanceAnalyst, _ => r,
            };
            return Base(wanted) == Base(job);
        }

        public static readonly string[] RoleGroups = { "Coaching", "Youth", "Recruitment", "Analysis", "Medical" };

        public static readonly (Role role, string label)[] Roles = RoleDefs.Select(d => (d.Role, d.Label)).ToArray();

        static readonly Dictionary<Role, RoleDef> RoleByKey = RoleDefs.ToDictionary(d => d.Role);

        public static string RoleName(Role r) => RoleByKey.TryGetValue(r, out var d) ? d.Label : "";

        static readonly string[] CoachingCats = { "Attacking", "Defending", "Possession", "Tactical", "Technical", "CoachingFitness", "SetPieces" };

        /// The person's best four coaching categories, averaged (a coach is judged on what he coaches best).
        static double BestCoaching(StaffRecord r) => CoachingCats.Select(k => (double)r.Get(k)).OrderByDescending(x => x).Take(4).Average();

        /// How good this person is in a job, 1-20 (the job's weighted key attributes).
        public static double Score(StaffRecord r, Role role)
        {
            if (!RoleByKey.TryGetValue(role, out var d)) return RoleDefs.Max(x => Score(r, x.Role));   // Any: the best job
            double sum = 0, w = 0;
            foreach (var (key, weight) in d.Weights)
            {
                sum += weight * (key == Coach4 ? BestCoaching(r) : r.Get(key));
                w += weight;
            }
            return w > 0 ? sum / w : 0;
        }

        // ---- the 1-20 scale shown: relative, like other scouting tools - 20 = the best qualified person
        // in the game for that job. Board members (no qualification on record, often 20s in FM's data)
        // and unqualified people don't set the top; anyone above it shows 20.

        static volatile double[] _top;   // per Role: the best raw score among qualified staff (set per index build)

        /// From the index build (background thread): the top raw score per job among staff with a
        /// coaching qualification (1-7, or studying for one). Returns a log line.
        public static string SetScale(StaffInfo[] staff)
        {
            var top = new double[Enum.GetValues(typeof(Role)).Length];
            var who = new string[top.Length];
            foreach (var s in staff)
            {
                if (s.Qual == 0 || s.Qual > 7) continue;
                foreach (var d in RoleDefs)
                {
                    double v = Score(s.Rec, d.Role);
                    if (v > top[(int)d.Role]) { top[(int)d.Role] = v; who[(int)d.Role] = s.Name; }
                }
            }
            _top = top;
            return string.Join(", ", RoleDefs.Select(d => $"{d.Label} {top[(int)d.Role]:0.0} ({who[(int)d.Role]})"));
        }

        /// The rating shown, 1-20: the job score against the best qualified person (= 20), capped at 20.
        public static double Rating(StaffRecord r, Role role)
        {
            double raw = Score(r, role);
            var top = _top;
            double t = top != null && (int)role < top.Length ? top[(int)role] : 0;
            return t >= 8 ? Math.Max(1, Math.Min(20, raw * 20 / t)) : raw;
        }

        /// "Scout 17 · Director of football 15": the two jobs this person rates best in.
        public static string BestAt(StaffRecord r) =>
            string.Join(" · ", RoleDefs.Where(x => x.InBestAt).Select(x => (x.Label, s: Rating(r, x.Role), raw: Score(r, x.Role))).OrderByDescending(x => x.s).ThenByDescending(x => x.raw).Take(2)
                .Select(x => $"{x.Label} {Round(x.s)}"));

        /// A role rating as a whole number: 14.5 -> 15 (not banker's rounding, which gives 14).
        public static int Round(double v) => (int)Math.Round(v, MidpointRounding.AwayFromZero);

        /// "TK 18 · Tac 18 · Att 18": the three highest attributes.
        public static string KeyAttrs(StaffRecord r) =>
            string.Join(" · ", Attrs.Select(a => (a, v: r.Vals[a.Slot])).OrderByDescending(x => x.v).Take(3).Select(x => $"{x.a.Short} {x.v}"));

        // ------------------------------------------------------------ training categories (TRAINING ROLES, 11 Dec 2026)

        /// FM27's nine training categories (Training > Coach Assignments), in FM's column order.
        public enum Train { None = -1, AttTac, AttTec, DefTac, DefTec, PosTac, PosTec, Gk, Fitness, SetPieces }

        /// One category: FM's name for it, the player attributes it trains (FM's tooltip) and the coach attributes its
        /// stars come from (whole-number weights; Determination, Authority and Motivating x2 are added to every one).
        public sealed class TrainDef
        {
            public Train T;
            public string Label, Short, Group, Fm, Trains;
            public (string key, int w)[] Weights;
        }

        static TrainDef T(Train t, string label, string sh, string group, string fm, string trains, params (string, int)[] w) =>
            new TrainDef { T = t, Label = label, Short = sh, Group = group, Fm = fm, Trains = trains, Weights = w };

        /// FM's coach stars per category, as the FM27 live editor works them out "as FMRTE 27.0.1 does" (FMRTE's code, read
        /// in Nov 2026; github.com/Jackhamerp24/Football-Manager-27-Editor, TrainingRatings.cs): a sum out of 300 - the main
        /// coaching area x6 and the second x3 (Possession x3 with Tactical / Technical x6), a one-area category x9, plus
        /// Determination, Authority and Motivating x2 each (Authority took Level of Discipline's place in FM26). Set Pieces:
        /// Set Pieces x6 + Tactical Knowledge x3 (fmcalc's FM26/27 weights; FMRTE has them the other way round). Stars: half a
        /// star per 30 points, the first from 0 (FM18's bands, tested in game: 270-300 = 5 stars).
        /// Checked 11 Dec 2026 against FM's own stars on Coach Assignments for the user's 15 Chelsea coaches (bridge, read
        /// only): all 14 coaches on one category exact; FM's "Best Training Category" is NFHub's best for all 15 (2 ties).
        /// FMRTE's rounding (to the nearest half star) got 4 of the 14 wrong, and FMRTE's Set Pieces weights make Austin
        /// MacPhee best at Possession Tactical where FM says Set Pieces. A coach on two categories gets fewer stars in FM
        /// (John Terry: 3.5 and 3 where one category would give 4): NFHub rates a coach on one.
        public static readonly TrainDef[] TrainDefs =
        {
            T(Train.AttTac, "Attacking Tactical", "Att Tac", "Attacking", "Attacking - Tactical", "Composure, Flair, Off The Ball",
                ("Attacking", 6), ("Tactical", 3)),
            T(Train.AttTec, "Attacking Technical", "Att Tec", "Attacking", "Attacking - Technical", "Crossing, Finishing, Long Shots",
                ("Attacking", 6), ("Technical", 3)),
            T(Train.DefTac, "Defending Tactical", "Def Tac", "Defending", "Defending - Tactical", "Aggression, Concentration, Positioning",
                ("Defending", 6), ("Tactical", 3)),
            T(Train.DefTec, "Defending Technical", "Def Tec", "Defending", "Defending - Technical", "Marking, Tackling",
                ("Defending", 6), ("Technical", 3)),
            T(Train.PosTac, "Possession Tactical", "Pos Tac", "Possession", "Possession - Tactical", "Anticipation, Decisions, Teamwork, Vision",
                ("Possession", 3), ("Tactical", 6)),
            T(Train.PosTec, "Possession Technical", "Pos Tec", "Possession", "Possession - Technical", "Dribbling, First Touch, Heading, Passing, Technique",
                ("Possession", 3), ("Technical", 6)),
            T(Train.Gk, "Goalkeeping", "GK", "Other", "Goalkeeping - Overall", "Aerial Reach, Anticipation, Command Of Area, Communication, Composure, Concentration, Decisions, First Touch, Handling, Kicking, One On Ones, Passing, Positioning, Reflexes, Rushing Out, Technique, Throwing, Vision",
                ("GoalkeepingCoaching", 9)),
            T(Train.Fitness, "Fitness", "Fitness", "Other", "Fitness", "Acceleration, Agility, Balance, Jumping Reach, Natural Fitness, Pace, Stamina, Strength, Work Rate",
                (Fit, 9)),
            T(Train.SetPieces, "Set Pieces", "Set Pieces", "Other", "Set Pieces - Overall", "Corners, Free Kick Taking, Long Throws, Penalty Taking",
                ("SetPieces", 6), (TK, 3)),
        };

        public static readonly string[] TrainGroups = { "Attacking", "Defending", "Possession", "Other" };

        public static TrainDef TrainDefOf(Train t) => t >= 0 && (int)t < TrainDefs.Length ? TrainDefs[(int)t] : null;

        public static string TrainName(Train t) => TrainDefOf(t)?.Label ?? "";

        /// The category of a Coach Assignments column by its header tooltip, FM's name on the first line and the trained
        /// attributes below ("Attacking - Tactical\nComposure, Flair, Off The Ball"; UI dump of 12 Dec 2026), or null. One
        /// line only (a staff table's tooltip, e.g. "Fitness") is never a category.
        public static TrainDef TrainByHeader(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            int nl = text.IndexOf('\n');
            if (nl <= 0) return null;
            string first = text.Substring(0, nl).Trim();
            foreach (var d in TrainDefs)
                if (string.Equals(d.Fm, first, StringComparison.OrdinalIgnoreCase)) return d;
            return null;
        }

        /// The category's sum, 15-300 (0 for no category).
        public static int TrainSum(StaffRecord r, Train t)
        {
            var d = TrainDefOf(t);
            if (d == null) return 0;
            int sum = 2 * (r.Get(Det) + r.Get(Aut) + r.Get(Mot));
            foreach (var (key, weight) in d.Weights) sum += weight * r.Get(key);
            return sum;
        }

        /// The sum on the 1-20 scale (sum / 15): the number shown next to the stars and the list's order.
        public static double TrainScore(StaffRecord r, Train t) => TrainSum(r, t) / 15.0;

        /// FM's stars for a coach given only this category, 0.5-5 in halves: half a star per 30 points, the first from 0.
        public static double TrainStars(StaffRecord r, Train t) => TrainDefOf(t) == null ? 0 : Math.Min(10, TrainSum(r, t) / 30 + 1) / 2.0;

        /// The category this person rates best in (FM's "Best Training Category"); ties: FM's column order (FM's own
        /// tie-break isn't known: the human manager got Possession Technical, Glenn van der Kraan Attacking Tactical).
        public static Train BestTrain(StaffRecord r)
        {
            var best = Train.AttTac;
            int top = int.MinValue;
            foreach (var d in TrainDefs)
            {
                int v = TrainSum(r, d.T);
                if (v > top) { top = v; best = d.T; }
            }
            return best;
        }
    }

    static partial class MemReader
    {
        /// The staff record in a person record buffer (bytes [P-Pre, P+0x90)), or null when the bytes
        /// don't look like one. The caller has checked the unique id is stored twice.
        static StaffRecord ParseStaff(byte[] r)
        {
            int ca = BitConverter.ToInt16(r, Pre + FM27CAPA.Staff.OffCA), pa = BitConverter.ToInt16(r, Pre + FM27CAPA.Staff.OffPA);
            if (ca < 1 || ca > 200 || pa < 1 || pa > 200) return null;   // same floor as players (NFHub's CA/PA filters start at 1)
            short day = BitConverter.ToInt16(r, OffDob), year = BitConverter.ToInt16(r, OffDob + 2);
            if (year < 1900 || year > 2100 || day < 1 || day > 366) return null;
            var vals = new byte[FM27CAPA.Staff.Attrs.Length];
            for (int i = 0; i < vals.Length; i++)
            {
                var a = FM27CAPA.Staff.Attrs[i];
                byte b = r[Pre + a.Off];
                if (a.X5) { if (b > 100) return null; vals[i] = (byte)Math.Max(1, (b + 2) / 5); }
                else { if (b > 20) return null; vals[i] = (byte)Math.Max(1, (int)b); }
            }
            return new StaffRecord { CA = ca, PA = pa, Vals = vals, DobDay = day, DobYear = year };
        }
    }
}
