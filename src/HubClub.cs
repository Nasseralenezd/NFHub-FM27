using System.Linq;

namespace FM27CAPA
{
    /// NFHub CLUB mode (0.9.12): the players of the club the manager runs, with the players' filters and sort of its
    /// own. The club comes from the manager's team (TeamTick in HubRoles, the same answer the role ratings use): the
    /// club whose first team that is. Listed: everyone who plays there (players loaned in included, like FM's squad)
    /// and the club's own players out on loan (their contract is with the club: PlayerInfo.ContractClub).
    static partial class Hub
    {
        static bool _clubMode;
        static int _myClub = -1;        // ClubInfo id of the manager's club, -1 not known
        static int _myTeamId = -1;      // the team id it was found from
        static string _myClubWhy;       // why it isn't known (null: still looking)
        static PlayerInfo _holder;      // any player with a contract: FM's answer about it names the manager
        static int _clubRetries;        // lookups asked again after one timed out (per NFHub open)
        static float _clubRetryAt;

        /// Another save: its clubs and its manager are new.
        static void ForgetMyClub()
        {
            _myClub = _myTeamId = -1;
            _myClubWhy = null;
            _holder = null;
            _clubRetries = 0;
            _clubRetryAt = 0f;
        }

        /// From Tick while NFHub is open (main thread, outside FM's callbacks).
        static void ClubTick(float now)
        {
            if (!_clubMode)
            {
                // left CLUB before FM answered (no detail asking): let the lookup finish or time out, so its requests are released
                if (_teamKeys.Count > 0 && _detail == null && _holder != null) TeamTick(now, _holder);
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
            if (asking && _myClub < 0) why = Game.CanMakeReferences ? null : "Waiting for FM - open any player's profile once";

            if (_teamStep == 3)
            {
                int id = Game.TeamIdOf(_teamTv);
                if (id < 0)
                {
                    // FM answered without a team (no job now): an earlier club is no longer his
                    if (_myClub >= 0) { _myClub = _myTeamId = -1; _dirty = true; Log.W("NFHub club: the manager has no team now"); }
                    why = "You don't manage a team right now";
                }
                else if (id != _myTeamId)
                {
                    _myTeamId = id;
                    var c = MemReader.Clubs?.FirstOrDefault(x => x.FirstTeamId == id);
                    int before = _myClub;
                    _myClub = c?.Id ?? -1;
                    why = c != null ? null : "The team you manage isn't a club's first team (a national team?)";
                    Log.W($"NFHub club: the manager's team {id} -> {(c == null ? "no club" : $"{c.Name} (club {c.Id}, {c.Players} players)")}");
                    if (_myClub != before) _dirty = true;   // page 1 of the new club
                }
            }
            else if (_teamStep == 9)
            {
                // no answer in time (FM can be slow right after a load): ask again a few times, 3 s apart; an earlier
                // club stays shown meanwhile
                if (_clubRetries < 5)
                {
                    if (_clubRetryAt <= 0f) _clubRetryAt = now + 3f;
                    else if (now >= _clubRetryAt) { _clubRetryAt = 0f; _clubRetries++; ForgetTeam(); }
                }
                else if (_myClub < 0) why = "NFHub couldn't find the club you manage (no job?)";
            }
            if (why != _myClubWhy) { _myClubWhy = why; UpdateStatus(); }
        }

        static string ClubStatus()
        {
            var c = _myClub >= 0 ? MemReader.ClubById(_myClub) : null;
            if (c != null) return $"{c.Name}: the players at your club, and yours out on loan";
            return _myClubWhy ?? "Finding the club you manage…";
        }
    }
}
