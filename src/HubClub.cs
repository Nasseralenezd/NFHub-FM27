using System;
using System.Collections.Generic;
using System.Linq;
using SI.Bindable;
using SI.Core;

namespace FM27CAPA
{
    /// NFHub CLUB mode (0.9.12): the players of the club the manager runs, with the players' filters and sort of its
    /// own. The club comes from the manager's team (TeamTick in HubRoles, the same answer the role ratings use): the
    /// club whose first team that is. Listed: everyone who plays there (players loaned in included, like FM's squad)
    /// and the club's own players out on loan (their contract is with the club: PlayerInfo.ContractClub).
    ///
    /// 0.10.19: a manager whose team is no club's first team (a national team) gets NATION instead: every player whose
    /// first nationality is that team's nation, wherever he plays. FM is asked for the team's nation (IsNation, Nation,
    /// Nation.Name, Name) once the team is known; club saves never ask, so they run exactly as before.
    static partial class Hub
    {
        static bool _clubMode;
        static int _myClub = -1;        // ClubInfo id of the manager's club, -1 not known
        static int _myTeamId = -1;      // the team id it was found from
        static string _myClubWhy;       // why it isn't known (null: still looking)
        static PlayerInfo _holder;      // any player with a contract: FM's answer about it names the manager
        static int _clubRetries;        // lookups asked again after one timed out (per NFHub open)
        static float _clubRetryAt;
        static TypedValue _jobTv;       // 0.10.28: the team answer ClubTick last took in (Too good for club, 1.0.1 a role search: once per open)

        // 0.10.19: the national team the manager runs (asked only when his team is no club's first team)
        static int _myNation = -1;      // NationInfo id, -1 not known
        static string _myNationTeam;    // FM's name of the team ("Norway", "Norway U21")
        static int _natStep;            // 0 not asked, 1 asking, 3 answered, 9 no answer in time
        static float _natAt;
        static bool _natKeptLogged;
        static TypedValue _natSrc;      // the team reference asked (kept referenced while asked)
        static readonly List<Bindings.Key> _natKeys = new();
        // written inside FM's callbacks: plain fields only
        static string _natIsNation, _natName, _natTeamName;
        static TypedValue _natRef;

        /// The manager runs a national team, and its nation is known.
        static bool NationJob => _myClub < 0 && _myNation >= 0;
        /// CLUB mode shows the nation's players (the button reads NATION).
        static bool NationList => _clubMode && NationJob;
        /// CLUB mode shows one club: the tree has nations only, no MEN / WOMEN, no free agents. Equal to _clubMode in
        /// every club save (_myNation stays -1 there).
        static bool OneClub => _clubMode && !NationJob;

        /// In the CLUB / NATION list before any filter (the same rule as Requery's).
        static bool InMyList(PlayerInfo p)
            => p != null && (NationJob ? p.Nation == _myNation : _myClub >= 0 && (p.Club == _myClub || p.ContractClub == _myClub));

        /// Another save: its clubs and its manager are new.
        static void ForgetMyClub()
        {
            _myClub = _myTeamId = -1;
            _myClubWhy = null;
            _noJob = false;
            _holder = null;
            _clubRetries = 0;
            _clubRetryAt = 0f;
            _jobTv = null;
            ForgetNation();
        }

        static void StopNationAsk()
        {
            foreach (var k in _natKeys) Game.Release(k);
            _natKeys.Clear();
            _natSrc = null;
            if (_natStep == 1) _natStep = 0;   // asked again when CLUB is shown next
        }

        static void ForgetNation()
        {
            StopNationAsk();
            _myNation = -1;
            _myNationTeam = null;
            _natStep = 0;
            _natKeptLogged = false;
        }

        static bool _paintedNationJob;   // what PaintModes last drew (NATION or CLUB)
        static bool _noJob;              // known: the manager has no club or nation NFHub knows (CLUB lists nobody)

        /// The mode button, the tree and the filter sections follow CLUB / NATION (main thread, from Tick).
        static void RepaintJob()
        {
            PaintModes();
            PaintGender();
            ShowModeSections();
            RefreshTree();
        }

        /// From Tick while NFHub is open (main thread, outside FM's callbacks).
        static void ClubTick(float now)
        {
            // the CLUB / NATION look follows the job also when it changed outside Tick (another save: ResetSession)
            if (NationJob != _paintedNationJob) RepaintJob();
            // 0.10.20 check: the job is also looked for outside CLUB, until it is known (once per save), so a national-team
            // manager's button reads NATION before its first click. The list shown then isn't touched (_dirty / _logQuery
            // only in CLUB): only the button, the tree and the status follow. One try per open there: no answer in time
            // (_teamStep / _natStep 9) waits for the next open (Open resets both), and a CLUB click still gets all 5 retries
            // of its own (_clubRetries only moves in CLUB; _noJob is set outside it only by FM's own "no team" answers).
            // 0.10.28: while Too good for club is on in PLAYERS its rule follows the job FM is in now (a dual job: the club
            // or the national team), so outside CLUB the job is then looked up once per open as well: not over until this
            // open's answer was taken in here (Open's ForgetTeam asks again; a player page's TeamTick can answer first, so
            // the answer itself is compared). A new club or nation re-runs the list through Tick's TooGoodKey check.
            // 1.0.1 (S5): the same while a role is picked: the list's ≈ numbers are measured against the team he has now
            // (ListTeamId), not the one found once per save.
            bool lookupOver = _myClub >= 0 || _myNation >= 0 || _noJob || _natStep == 9 || _teamStep == 9;
            bool followJob = !_staffMode && (F.TooGood || RoleSearchOn(F));   // (outside CLUB OneClub is false: Tick's own condition)
            bool tookThisOpen = _teamStep == 9 || (_teamStep == 3 && ReferenceEquals(_teamTv, _jobTv));
            if (!_clubMode && lookupOver && (!followJob || tookThisOpen))
            {
                // left CLUB before FM answered (no detail asking): let the lookup finish or time out, so its requests are released;
                // answered: released now, also under a player page (the job lookup of 0.10.20 check finishes there too)
                if (_teamKeys.Count > 0 && (_teamStep == 3 || _teamStep == 9)) ReleaseTeamKeys();
                else if (_teamKeys.Count > 0 && _detail == null && _holder != null) TeamTick(now, _holder);
                if (_natKeys.Count > 0) StopNationAsk();
                return;
            }
            var all = MemReader.All;
            if (all == null) return;
            string why = _myClubWhy;
            bool asking = _teamStep != 3 && _teamStep != 9;
            if (asking && (_holder == null || _holder.Club < 0 || !ReferenceEquals(MemReader.ByIndex(_holder.Index), _holder)))
                _holder = all.FirstOrDefault(x => x.Club >= 0 && x.EndYear != 0);
            // every tick, also once answered: TeamTick then releases its requests to FM
            if (_holder != null) TeamTick(now, _holder);
            if (asking && _myClub < 0 && _myNation < 0) why = Game.CanMakeReferences ? null : "Waiting for FM - open any player's profile once";
            else if (asking && _clubRetries == 0) why = null;   // 1.0.1 (S12): asked anew on this open - an earlier open's note goes

            if (_teamStep == 3)
            {
                int id = Game.TeamIdOf(_teamTv);
                if (id < 0)
                {
                    // FM answered without a team (no job now): an earlier club is no longer his
                    if (_myClub >= 0 || _myNation >= 0)
                    {
                        bool hadNation = _myNation >= 0;
                        _myClub = _myTeamId = -1;
                        ForgetNation();
                        if (hadNation) RepaintJob();
                        if (_clubMode) _dirty = true;   // (outside CLUB the list shown isn't his club's)
                        Log.W("NFHub club: the manager has no team now");
                    }
                    why = "You don't manage a team right now";
                    _noJob = true;
                }
                else
                {
                    if (id != _myTeamId)
                    {
                        _noJob = false;   // a new team: its job is found again
                        _myTeamId = id;
                        var c = MemReader.Clubs?.FirstOrDefault(x => x.FirstTeamId == id);
                        int before = _myClub;
                        _myClub = c?.Id ?? -1;
                        why = c != null ? null : _myClubWhy;
                        Log.W($"NFHub club: the manager's team {id} -> {(c == null ? "no club" : $"{c.Name} (club {c.Id}, {c.Players} players)")}");
                        bool hadNation = _myNation >= 0;
                        ForgetNation();   // another team: its nation is asked again
                        if (hadNation) RepaintJob();
                        if (_clubMode && (_myClub != before || hadNation)) _dirty = true;   // page 1 of the new club
                    }
                    // 0.10.19: every tick, not only when the team changes. A re-ask (reopen, the 3 s retry, a player
                    // detail) cleared `why` while it asked, and the same team id then left "Finding the club…" for good.
                    if (_myClub < 0) why = NationWhy(now);
                    else why = null;   // 1.0.1 (S12): a club again
                }
                if (!ReferenceEquals(_teamTv, _jobTv)) _nextRoleCheck = 0f;   // 1.0.1 (S5): the list's ≈ numbers on the next frame, not up to 0.5 s later
                _jobTv = _teamTv;   // this answer is taken in (the gate above, 0.10.28)
            }
            else if (_teamStep == 9 && _clubMode)   // (outside CLUB: one try per open, this frame's timeout included)
            {
                // no answer in time (FM can be slow right after a load): ask again a few times, 3 s apart; an earlier
                // club stays shown meanwhile. 1.0.1 (S12): after them too, but the status line then says that NFHub doesn't know
                // the team now (sacked?). From the second try on when FM answered "no value" for the whole 4 s of it, else (no
                // answer at all) once the tries are used up: never while FM is only late
                if ((_myClub >= 0 || _myNation >= 0) && (_clubRetries >= 5 || (_clubRetries >= 1 && _teamNull == 3)))
                    why = "NFHub couldn't find the team you manage (no job?)";
                if (_clubRetries < 5)
                {
                    if (_clubRetryAt <= 0f) _clubRetryAt = now + 3f;
                    else if (now >= _clubRetryAt) { _clubRetryAt = 0f; _clubRetries++; ForgetTeam(); }
                }
                else if (_myClub < 0 && _myNation < 0) { why = "NFHub couldn't find the club you manage (no job?)"; if (_myTeamId < 0) _noJob = true; }   // a known team may still have a nation coming
            }
            if (why != _myClubWhy) { _myClubWhy = why; UpdateStatus(); }
        }

        /// The manager's team is no club's first team: its nation (asked from FM once), or the status text while it isn't
        /// known (null once it is).
        static string NationWhy(float now)
        {
            if (_myNation >= 0)
            {
                if (!_natKeptLogged) { _natKeptLogged = true; Log.W($"NFHub nation: the manager's team {_myTeamId} again - {_myNationTeam} kept"); }
                return null;
            }
            if (_natStep == 0) AskNation(now);
            NationTick(now);
            if (_myNation >= 0) return null;
            return _natStep == 1 ? "Finding the national team you manage…"
                 : _natStep == 9 ? "FM didn't say which nation your team plays for - close and reopen NFHub to ask again"
                 : "The team you manage is neither a club's first team nor a national team NFHub knows";
        }

        static void AskNation(float now)
        {
            if (_teamTv is null) return;
            StopNationAsk();
            _natIsNation = _natName = _natTeamName = null;
            _natRef = null;
            _natStep = 1;
            _natAt = now;
            _natSrc = TypedValue.CreateCopyFrom(_teamTv);
            void Keep(Bindings.Key k) { if (k.m_key != 0) _natKeys.Add(k); }
            Keep(Game.RequestValue(_natSrc, "IsNation", s => _natIsNation = s));
            Keep(Game.RequestRaw(_natSrc, "Nation", v => { if (_natRef is null) _natRef = TypedValue.CreateCopyFrom(v); }));
            Keep(Game.RequestValue(_natSrc, "Nation.Name", s => _natName = s));
            Keep(Game.RequestValue(_natSrc, "Name", s => _natTeamName = s));
            Log.W($"NFHub nation: team {_myTeamId} isn't a club's first team - asking FM for its nation ({_natKeys.Count} requests)");
        }

        static void NationTick(float now)
        {
            if (_natStep != 1) return;
            bool isNat = string.Equals(_natIsNation, "True", StringComparison.OrdinalIgnoreCase);
            bool notNat = _natIsNation != null && !isNat;
            int natId = Game.NationIdOf(_natRef);
            bool allIn = _natIsNation != null && natId >= 0 && _natName != null && _natTeamName != null;
            if (!allIn && !notNat && now - _natAt < 4f) return;
            StopNationAsk();
            NationInfo n = null;
            string how = "";
            if (!notNat)
            {
                string fm = Fold(Clean(_natName ?? "")), team = Fold(Clean(_natTeamName ?? ""));
                n = natId >= 0 ? MemReader.NationById(natId) : null;
                if (n != null) how = "by FM's nation id";
                if (n != null && fm.Length > 0 && Fold(n.Name) != fm) { how = $"FM's id {natId} is '{n.Name}' in memory, not '{_natName}' - "; n = null; }
                // by name: FM's nation name, else the team's own name ("Norway"); only a single match counts
                foreach (var name in new[] { fm, team })
                {
                    if (n != null || name.Length == 0) continue;
                    var hits = MemReader.Nations?.Where(x => Fold(x.Name) == name).Take(2).ToList();
                    if (hits != null && hits.Count == 1) { n = hits[0]; how += $"matched by name '{name}'"; }
                }
            }
            Log.W($"NFHub nation: team {_myTeamId} '{_natTeamName}' IsNation={_natIsNation ?? "no answer"}, FM nation {natId} '{_natName}' -> "
                + (n == null ? "not found" : $"{n.Name} (memory nation {n.Id}, {how}; {n.Players:N0} players of that first nationality)"));
            // done for good: FM said it is no nation, a nation was found, or every answer came and none matched; an
            // incomplete answer (FM slow after a load) is asked again on the next open (Open resets step 9)
            _natStep = notNat || n != null || allIn ? 3 : 9;
            if (n == null) { if (_natStep == 3) _noJob = true; return; }   // no nation for good: an empty list
            _noJob = false;
            _myNation = n.Id;
            string t = Clean(_natTeamName ?? "");
            _myNationTeam = t.Length > 0 ? t : n.Name;
            _natKeptLogged = true;
            if (_clubMode) { _logQuery = "nation list"; _dirty = true; }   // found outside CLUB (0.10.20 check): the button only
            RepaintJob();
        }

        static string ClubStatus()
        {
            // 1.0.1 (S12): the list is still the last known team's (_clubRetries: only this open's own tries count)
            string lost = _clubRetries > 0 && _myClubWhy != null ? _myClubWhy + " - still showing " : null;
            if (NationJob)
            {
                var n = MemReader.NationById(_myNation);
                if (lost != null) return lost + (_myNationTeam ?? n?.Name);
                return $"{_myNationTeam ?? n?.Name}: every {n?.Adj ?? "national"} player (first nationality), wherever he plays";
            }
            var c = _myClub >= 0 ? MemReader.ClubById(_myClub) : null;
            if (c != null) return lost != null ? lost + c.Name : $"{c.Name}: the players at your club, and yours out on loan";
            return _myClubWhy ?? "Finding the club you manage…";
        }
    }
}
