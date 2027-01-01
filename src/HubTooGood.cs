using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine.UIElements;

namespace FM27CAPA
{
    /// 0.10.28, "Too good for club": players better than the club that owns them - FILTERS -> BASICS -> CLUB · CONTRACT,
    /// the chip, and the preset (also on the Skin main screen). The user's rule ("A + fallback"):
    /// - your club known (_myClub, HubClub.cs): CA at least your club's level, rounded, and his club's level below yours.
    ///   A level is ClubInfo.Strength, the best 11 CA average of the players there (MemIndex), your club's taken from its
    ///   root club (MemReader.ClubRoot: a reserve / B team's parent);
    /// - no club known (a national-only save, no job, the national side of a dual job, before the club is found): CA 15+
    ///   above his own club's level. Never an empty list while it waits: the chip says which rule is in use.
    /// His club is the one that owns him, his contract club's root: a loanee is judged at the club that loaned him out and a
    /// B team player at the parent club - the club he would be bought from, and the squad he has to get into. Left out:
    /// your own players (yours, out on loan, your B team, loaned in to you), free agents, clubs NFHub knows nothing of, clubs
    /// with under 11 players listed (their level would be a few names, not a squad: a small database lists about 9 a club)
    /// and, under rule A, players of the other gender than your club, whatever MEN / WOMEN / ALL says.
    /// Filters keeps only the switch (Filters.TooGood): tabs keep their Filters across a save switch, so the club and its
    /// level are worked out again for every query (TooGoodPrepare), and Tick re-runs the list when they change.
    /// The job is the one FM is in now: while the switch is on in PLAYERS, ClubTick (HubClub.cs) asks FM for the manager's
    /// team once per NFHub open, also outside CLUB, so in a dual job an open in the national team's context gets the
    /// fallback and one in the club's context rule A (without the switch the job is looked up once per save, as before;
    /// 1.0.1 (S5): also once per open while a role is picked, for the role list's ≈ numbers).
    static partial class Hub
    {
        /// The fallback's margin: his CA at least this much above his own club's level.
        const int TooGoodOver = 15;
        /// A club's level counts from this many players listed there.
        const int TooGoodMinPlayers = 11;

        /// Which rule a query uses: RuleA, or the fallback and why there is no club for rule A.
        enum TgRule { RuleA, Finding, Nation, NoJob, NotListed }

        /// What a query compares with (Tick re-runs the list when it changes): the rule, your root club and its level,
        /// the club list it came from.
        static (TgRule rule, int root, double level, ClubInfo[] clubs) _tgKeyQ, _tgKeyLogged;
        static int _tgLogs;

        /// One club as Too good for club sees it (per club list): its root club, and that root's level and players.
        struct TgClub { public int Root; public bool Known; public double Level; public int Players; }

        static ClubInfo[] _tgTableOf;
        static Dictionary<int, TgClub> _tgTable = new();

        /// One query's reference (TooGoodPrepare) and its tallies (TooGoodKeeps), for the log line.
        sealed class TooGoodRef
        {
            public TgRule Rule;
            public bool RuleA => Rule == TgRule.RuleA;
            public ClubInfo My;            // rule A: the club the level is taken from (your root club, else your own)
            public int MyRoot = -1, Bar;   // rule A: your root club's id; the CA bar (your level, rounded)
            public double MyLevel;
            public bool MyFemale;
            public Dictionary<int, TgClub> Table;
            public int Checked, Kept, Below, Free, Own, Unknown, Small, Gender, NotWeaker;
        }

        /// The rule and reference now (cheap: Tick asks every frame while the filter is on; never throws).
        static (TgRule rule, int root, double level, ClubInfo[] clubs) TooGoodKey()
        {
            var clubs = MemReader.Clubs;
            if (_myClub >= 0)
            {
                int root = MemReader.ClubRoot(_myClub);
                var c = MemReader.ClubById(root) ?? MemReader.ClubById(_myClub);
                return c != null ? (TgRule.RuleA, root, c.Strength, clubs) : (TgRule.NotListed, -1, 0d, clubs);
            }
            return (_myNation >= 0 ? TgRule.Nation : _noJob ? TgRule.NoJob : TgRule.Finding, -1, 0d, clubs);
        }

        /// Rule A's club: the root club with a level, else the club itself (null with no club known).
        static ClubInfo TooGoodClub()
        {
            if (_myClub < 0) return null;
            return MemReader.ClubById(MemReader.ClubRoot(_myClub)) ?? MemReader.ClubById(_myClub);
        }

        static int TooGoodBar(double level) => (int)Math.Round(level, MidpointRounding.AwayFromZero);

        /// Requery, players, before the loop: keeps the key for Tick on every query (kept only when the loop runs, a query
        /// with no list yet would leave Tick seeing a change every frame and re-running the list every 0.15 s), then the
        /// reference - null while the filter is off, in CLUB (one club: not applied, like Free agents) or without a list.
        static TooGoodRef TooGoodPrepare(PlayerInfo[] all)
        {
            _tgKeyQ = TooGoodKey();
            if (!F.TooGood || OneClub || all == null) return null;
            try
            {
                var t = new TooGoodRef { Rule = _tgKeyQ.rule, Table = TooGoodTable() };
                if (t.RuleA)
                {
                    t.My = TooGoodClub();
                    t.MyRoot = _tgKeyQ.root;
                    t.MyLevel = _tgKeyQ.level;
                    t.Bar = TooGoodBar(t.MyLevel);
                    t.MyFemale = (MemReader.ClubById(_myClub) ?? t.My)?.Female ?? false;   // the club you run, not its parent
                }
                return t;
            }
            catch (Exception e) { Log.ErrOnce("NFHub too good", e); return null; }
        }

        /// Every club's root club with that root's level and players, once per club list (125,000 players then cost two
        /// lookups each, not a walk up the reserve links).
        static Dictionary<int, TgClub> TooGoodTable()
        {
            var clubs = MemReader.Clubs;
            if (ReferenceEquals(clubs, _tgTableOf)) return _tgTable;
            var d = new Dictionary<int, TgClub>(clubs?.Length ?? 0);
            if (clubs != null)
                foreach (var c in clubs)
                {
                    if (c == null) continue;
                    int root = MemReader.ClubRoot(c.Id);
                    var rc = MemReader.ClubById(root);
                    d[c.Id] = new TgClub { Root = root, Known = rc != null, Level = rc?.Strength ?? 0d, Players = rc?.Players ?? 0 };
                }
            _tgTableOf = clubs;
            _tgTable = d;
            return d;
        }

        /// Requery's loop, right after Free agents only: does the player pass? Rule A tests the CA bar first (most players
        /// fail it), so its tallies count only players good enough by CA.
        static bool TooGoodKeeps(TooGoodRef t, PlayerInfo p)
        {
            t.Checked++;
            int ca = p.Rec.CA;
            if (t.RuleA && ca < t.Bar) { t.Below++; return false; }
            int owner = p.ContractClub >= 0 ? p.ContractClub : p.Club;
            if (owner < 0 || p.Released) { t.Free++; return false; }
            bool listed = t.Table.TryGetValue(owner, out var his);
            // yours: his club's root is yours (yours out on loan, your B team's), or he plays at yours or your B team (loaned in)
            if (t.RuleA && ((listed ? his.Root : owner) == t.MyRoot || (p.Club >= 0 && t.Table.TryGetValue(p.Club, out var at) && at.Root == t.MyRoot)))
            { t.Own++; return false; }
            if (!listed || !his.Known) { t.Unknown++; return false; }
            if (t.RuleA && p.Female != t.MyFemale) { t.Gender++; return false; }
            if (his.Players < TooGoodMinPlayers) { t.Small++; return false; }
            if (t.RuleA ? his.Level >= t.MyLevel : ca < his.Level + TooGoodOver)
            {
                if (t.RuleA) t.NotWeaker++; else t.Below++;
                return false;
            }
            t.Kept++;
            return true;
        }

        /// After the loop: one line when the reference changed (a new club, its level, the list, the rule), with the
        /// tallies of the query that used it - the thresholds can be judged from capa.log.
        static void LogTooGood(TooGoodRef t)
        {
            if (t == null || _tgKeyQ == _tgKeyLogged || _tgLogs >= 30) return;
            _tgKeyLogged = _tgKeyQ;
            _tgLogs++;
            try   // inside Requery: a failure here must not cost the list
            {
                var inv = CultureInfo.InvariantCulture;
                if (t.RuleA)
                    Log.W($"NFHub too good: rule A - your club {t.My?.Name ?? "?"} (club {t.My?.Id ?? -1}) level {t.MyLevel.ToString("0.0", inv)} (best 11 CA); " +
                          $"kept {t.Kept:N0} of {t.Checked - t.Below:N0} with CA {t.Bar}+; left out own {t.Own:N0}, free agents {t.Free:N0}, " +
                          $"small clubs {t.Small:N0} (<{TooGoodMinPlayers} players), other gender {t.Gender:N0}, unknown club {t.Unknown:N0}, " +
                          $"at a club as strong or stronger {t.NotWeaker:N0}");
                else
                    Log.W($"NFHub too good: rule: CA {TooGoodOver}+ above his own club ({TooGoodWhy(t.Rule)}); kept {t.Kept:N0} of {t.Checked:N0}; " +
                          $"left out free agents {t.Free:N0}, small clubs {t.Small:N0} (<{TooGoodMinPlayers} players), unknown club {t.Unknown:N0}, " +
                          $"not {TooGoodOver}+ above his club {t.Below:N0}");
            }
            catch (Exception e) { Log.ErrOnce("NFHub too good log", e); }
        }

        /// Why the fallback is in use, for the log and the note.
        static string TooGoodWhy(TgRule r) => r switch
        {
            TgRule.Nation => "you have no club: national team" + (string.IsNullOrEmpty(_myNationTeam) ? "" : " " + _myNationTeam),
            TgRule.NoJob => "you have no club: no job",
            TgRule.NotListed => $"your club (club {_myClub}) isn't in the player list",
            _ => "your club isn't known yet",
        };

        /// The chip: "Too good for club (Leeds 131+)" for rule A, "Too good for club (15+ over own club)" for the fallback.
        /// ActiveFilters runs often (the tab's name): cheap, and never throws.
        static string TooGoodChip()
        {
            try
            {
                var c = TooGoodClub();
                if (c == null) return $"Too good for club ({TooGoodOver}+ over own club)";
                string name = string.IsNullOrEmpty(c.Short) ? c.Name ?? $"club {c.Id}" : c.Short;
                return $"Too good for club ({name} {TooGoodBar(c.Strength)}+{GenderClash()})";
            }
            catch (Exception e) { Log.ErrOnce("NFHub too good chip", e); return "Too good for club"; }
        }

        /// Rule A lists only your club's gender: with MEN / WOMEN set to the other one the list is empty, and the chip and
        /// the note say why ("" otherwise).
        static string GenderClash()
        {
            var mine = _myClub >= 0 ? MemReader.ClubById(_myClub) ?? TooGoodClub() : null;
            if (mine == null || Gender == 0 || _listMode || (Gender == 2) == mine.Female) return "";   // (LIST: MEN / WOMEN isn't applied)
            return mine.Female ? "; your club is a women's club" : "; your club is a men's club";
        }

        static Label _tgNote;

        /// FILTERS -> BASICS -> CLUB · CONTRACT: the switch and its notes (players; hidden in CLUB with Free agents only).
        /// 0.10.29 (BASICS B): a tick whose hint is the live line (_tgNote: the club and level in use, or why the fallback;
        /// always on screen), the rule behind its "?".
        static VisualElement BuildTooGoodFilter()
        {
            var box = new VisualElement();
            Ui.Column(box);
            Ui.Margin(box, 0f, 7f, 0f, 0f);
            _tgNote = Th.Text("", 11f, Dim);
            _tgNote.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.Normal);
            var line = BasicsLine(0f, false);
            line.Add(TickRow("Too good for club", _tgNote, () =>
            {
                try
                {
                    F.TooGood = !F.TooGood;
                    if (F.TooGood) F.FreeAgents = false;   // free agents have no club to be too good for
                    _logQuery = F.TooGood ? "too good for club on" : "too good for club off";
                    FiltersChanged("too good for club");
                }
                catch (Exception e) { Log.ErrOnce("NFHub too good switch", e); }
            }, () => F.TooGood));
            var note = BasicsNote($"CA at least your club's level (the best 11 CA average), at a weaker club; his club = the one that owns him " +
                                  $"(a loanee: the club that loaned him out). Your own players, free agents, clubs with under {TooGoodMinPlayers} " +
                                  $"players and the other gender left out. With no club: CA {TooGoodOver}+ above his own club.");
            var fold = NoteFold(note);
            line.Add(QButton(fold));
            box.Add(line);
            box.Add(fold);
            _refreshers.Add(UpdateTooGoodNote);
            Searchable(box, "too good club weaker level better step up upgrade target");
            return box;
        }

        /// The note's second line: the club and level in use now, or why the fallback is (RefreshAll and RebuildChips, and
        /// Tick's 0.3 s check while FILTERS is open, so it follows a club found after the filter screen opened also with
        /// the switch off; the text check below keeps that from laying anything out again).
        static void UpdateTooGoodNote()
        {
            if (_tgNote is null) return;
            string t;
            try
            {
                var k = TooGoodKey();
                var c = k.rule == TgRule.RuleA ? TooGoodClub() : null;
                t = c != null
                    ? $"Now: {c.Name} {k.level.ToString("0.0", CultureInfo.InvariantCulture)} - CA {TooGoodBar(k.level)}+ at clubs below that{GenderClash()}"
                    : $"Now: {TooGoodWhy(k.rule)} - CA {TooGoodOver}+ above his own club";
            }
            catch (Exception e) { Log.ErrOnce("NFHub too good note", e); t = ""; }
            t = Th.G(t);
            if (_tgNote.text != t) _tgNote.text = t;
        }
    }
}
