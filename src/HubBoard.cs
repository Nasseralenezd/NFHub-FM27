using System;
using System.Collections.Generic;
using System.Linq;
using SI.Bindable;
using SI.Core;
using UnityEngine;

namespace FM27CAPA
{
    /// NFHub STAFF mode: board members (presidents, owners, chairpersons, directors) can't be
    /// signed and FM shows no data for them, so they are left out of the staff list.
    ///
    /// Memory doesn't say who sits on a board (0.6.2 research: no byte or pointer on the person
    /// separates them - board seats look like they are kept on the club's side). So FM is asked,
    /// lazily: for the people on the current page and the next ~7 pages, their club job, national
    /// job and preferred job. Answers are cached per person for the loaded save; board members found
    /// make the list query again (anchored on the first person shown, so nobody is skipped), and the
    /// page is redrawn only when its people changed. Callbacks only record answers; everything else,
    /// including releasing the requests, runs from Hub.Tick.
    ///
    /// Titles are matched exactly ("Director" is a board seat, "Director of Football" is not).
    /// The list is FM's English titles: in another language nothing matches and nobody is hidden.
    static partial class Hub
    {
        static readonly HashSet<string> BoardTitles = new(StringComparer.OrdinalIgnoreCase)
        {
            "President", "Vice-President", "Vice President", "Honorary President",
            "Owner", "Co-Owner",
            "Chairperson", "Chairman", "Chairwoman", "Vice-Chairperson", "Vice Chairperson", "Vice-Chairman", "Vice Chairman",
            "Director", "Managing Director",
            "Chief Executive", "Chief Executive Officer", "CEO",
        };

        static bool IsBoardTitle(string t) => !string.IsNullOrEmpty(t) && BoardTitles.Contains(t.Trim());

        sealed class BoardAsk
        {
            public int Index, Session;
            public string Who;
            public float At;
            public bool Diag;
            // FM's answers (Clean()ed); null = not answered yet, "" = FM said no value
            public string Club, Nation, Pref, JobType, CanOffer;
            public readonly List<Bindings.Key> Keys = new();
        }

        static readonly Dictionary<int, bool> _isBoard = new();                     // person index -> board member? (this save)
        static readonly Dictionary<int, Staff.Role> _jobOf = new();                 // person index -> his job (club job, national job, or a free agent's wish); Any = unknown title
        static int _unknownTitleLogs;
        static readonly Dictionary<int, BoardAsk> _boardAsks = new();               // in flight
        static readonly Dictionary<int, (int tries, float next)> _boardRetry = new();   // asked without an answer: try again later
        static int _boardSession, _boardDiag, _boardHidden, _jobHidden, _keptTitleLogs;
        static float _boardRequeryAt = -1f, _boardLastTick, _boardStartAfter;
        static bool _boardRefsOff;
        static readonly HashSet<string> _boardLogged = new();
        const int BoardInFlight = 50, BoardTries = 3;
        /// How far from the page start the board check looks: at least 160 people, and always the whole page plus 60.
        static int BoardWindow => Math.Max(160, PageSize + 60);
        const float BoardTimeout = 3f, BoardRetryAfter = 10f;

        static bool HideBoard => Plugin.HideBoardInStaffSearch.Value;

        /// True when this person is a known board member (RequeryStaff leaves those out). Not once FM's
        /// person references were found to be wrong: the verdicts came from those references.
        static bool KnownBoard(StaffInfo s) => KnownBoard(s.Index);
        static bool KnownBoard(int index) => HideBoard && !Game.ReferencesDisabled && _isBoard.TryGetValue(index, out var b) && b;

        /// A job is picked (ROLE) with "job must match" on, and this person's known job is another one (a head coach
        /// in a coach search: as the manager you can't sign him as a coach). Unknown jobs stay listed.
        static bool JobMismatch(StaffInfo s) => JobMismatch(s.Index);
        static bool JobMismatch(int index)
        {
            if (!F.JobMatch || F.Role == Staff.Role.Any || Game.ReferencesDisabled) return false;
            if (_isBoard.TryGetValue(index, out var b) && b) return true;
            return _jobOf.TryGetValue(index, out var j) && j != Staff.Role.Any && !Staff.JobFits(F.Role, j);
        }

        static System.DateTime? _jobsDate;   // in-game date the cached jobs belong to

        /// From Open(): jobs change during a save (appointments, sackings), so once the in-game date has
        /// moved the learned jobs are dropped and asked again. Board seats rarely change: those stay.
        static void ExpireJobs()
        {
            var today = GameDate.Today;
            if (!today.HasValue || _jobsDate == today) return;
            // jobs learned before the date was known (the first open of a session) belong to this date:
            // FM shows the date long before a day can pass, so they are not asked again (0.9.1 log)
            bool had = _jobOf.Count > 0 && _jobsDate.HasValue;
            _jobsDate = today;
            if (!had) return;
            ReleaseBoardAsks();
            foreach (var idx in _isBoard.Where(kv => !kv.Value).Select(kv => kv.Key).ToList()) _isBoard.Remove(idx);
            _jobOf.Clear();
            _boardRetry.Clear();
            _jobHidden = 0;
            Log.W($"NFHub staff: in-game date is {today:d MMM yyyy} - jobs learned earlier will be asked again");
        }

        /// The board check also learns jobs: worth asking FM while board members are hidden or a job filter is on.
        static bool WantJobs => HideBoard || (F.JobMatch && F.Role != Staff.Role.Any);

        /// From Hub.Tick (main thread, outside FM's callbacks).
        static void BoardTick(float now)
        {
            // a long frame (autosave, alt-tab) must not time out the asks FM hasn't had a chance to answer
            float gap = now - _boardLastTick;
            _boardLastTick = now;
            if (gap > 1f) foreach (var a in _boardAsks.Values) a.At += gap;

            // references found to be wrong (self-test / name check): every verdict is suspect - drop them all, once
            if (Game.ReferencesDisabled)
            {
                if (!_boardRefsOff)
                {
                    _boardRefsOff = true;
                    ReleaseBoardAsks();
                    _isBoard.Clear();
                    _jobOf.Clear();
                    _boardRetry.Clear();
                    _boardHidden = 0;
                    // no requery now: bringing the hidden people back before the page would push people already
                    // seen onto it. They come back on the next query (filter, sort, data refresh, paging back).
                    Log.W("NFHub staff: person references are off - board members can't be told apart, nobody is hidden");
                }
                return;
            }

            // finish asks that are decided or timed out: release their requests here, never inside a callback
            if (_boardAsks.Count > 0)
            {
                List<BoardAsk> done = null;
                foreach (var a in _boardAsks.Values)
                    if (a.Session != _boardSession || now - a.At > BoardTimeout || Verdict(a, false).HasValue) (done ??= new List<BoardAsk>()).Add(a);
                if (done != null)
                    foreach (var a in done)
                    {
                        _boardAsks.Remove(a.Index);
                        foreach (var k in a.Keys) Game.Release(k);
                        if (a.Session != _boardSession) continue;
                        if (!Verdict(a, false).HasValue && a.Club == null && a.Nation == null)
                        {
                            // no job answer at all: ask again later (a verdict from the preferred job alone would stick for the save)
                            var t = _boardRetry.TryGetValue(a.Index, out var r) ? r.tries + 1 : 1;
                            if (t < BoardTries) { _boardRetry[a.Index] = (t, now + BoardRetryAfter); continue; }
                            if (_boardLogged.Add("silent")) Log.W($"NFHub staff: FM never answered the job of {a.Who} ({BoardTries} tries) - treated as staff");
                        }
                        _boardRetry.Remove(a.Index);
                        bool board = Verdict(a, true) == true;
                        _isBoard[a.Index] = board;
                        // his job: the club job, else the national-team job, else the job he wants - only once FM
                        // said he has neither (a missing answer is not "no job": then the job stays unknown)
                        bool jobless = a.Club != null && a.Nation != null && NoJob(a.Club) && NoJob(a.Nation);
                        string title = !NoJob(a.Club) ? a.Club : !NoJob(a.Nation) ? a.Nation : jobless && !NoJob(a.Pref) ? a.Pref : null;
                        var job = Staff.RoleOfTitle(title);
                        _jobOf[a.Index] = job;
                        if (job == Staff.Role.Any && title != null && !board && _unknownTitleLogs < 30 && _boardLogged.Add("U|" + title))
                        { _unknownTitleLogs++; Log.W($"NFHub staff: job title '{title}' has no NFHub job (kept in every job search)"); }
                        LogBoardAnswer(a, board);
                        bool hides = KnownBoard(a.Index) || JobMismatch(a.Index);   // the same rules RequeryStaff applies
                        if (hides && _staffMode && _boardRequeryAt < 0) _boardRequeryAt = now + 0.4f;   // batch: one requery for several finds
                    }
            }
            // board members found: query again so they drop out (the page only redraws if its people changed)
            if (_boardRequeryAt > 0 && now >= _boardRequeryAt)
            {
                _boardRequeryAt = -1f;
                if (_staffMode) RequeryStaff(keepPage: true, boardOnly: true);
            }

            // ask about the people from the current page onwards
            if (!_staffMode || !WantJobs || !Game.CanMakeReferences || _boardAsks.Count >= BoardInFlight || now < _boardStartAfter) return;
            int start = _page * PageSize;
            for (int k = start; k < _staffResults.Count && k < start + BoardWindow && _boardAsks.Count < BoardInFlight; k++)
            {
                var s = _staffResults[k];
                if (_isBoard.ContainsKey(s.Index) || _boardAsks.ContainsKey(s.Index)) continue;
                if (_boardRetry.TryGetValue(s.Index, out var r) && now < r.next) continue;
                if (!StartBoardAsk(s, now))
                {
                    // references can't be made right now (one failure usually means all): back off instead of retrying every frame
                    _boardStartAfter = now + 5f;
                    break;
                }
            }
        }

        static bool StartBoardAsk(StaffInfo s, float now)
        {
            var tv = Game.MakePersonValue(s.Index);
            if (tv is null) return false;
            var a = new BoardAsk { Index = s.Index, Session = _boardSession, Who = $"{s.Name} (index {s.Index})", At = now, Diag = _boardDiag < 100 };
            void Req(string path, Action<string> set)
            {
                // record only: the verdict and the release happen in BoardTick
                var k = Game.RequestValue(tv, path, v => set(Clean(v).Trim()), () => set(""));
                if (k.m_key != 0) a.Keys.Add(k);
            }
            Req("PrimaryClubJobRecord.JobString", v => a.Club = v);
            Req("NationContractJob.JobString", v => a.Nation = v);
            Req("PreferredJob.JobString", v => a.Pref = v);
            if (a.Keys.Count == 0) return false;   // FM took none of the requests
            if (a.Diag)
            {
                _boardDiag++;
                Req("PrimaryClubJobRecord.JobType", v => a.JobType = v);   // FM's job type numbers, for a language-independent filter later
                Req("CanBeOfferedContract", v => a.CanOffer = v);
            }
            _boardAsks[s.Index] = a;
            return true;
        }

        /// true = board, false = staff, null = not known yet. final: decide with what came in.
        static bool? Verdict(BoardAsk a, bool final)
        {
            string club = a.Club, nation = a.Nation, pref = a.Pref;
            if (IsBoardTitle(club) || IsBoardTitle(nation)) return true;
            if (club != null && !NoJob(club)) return false;   // a real club job that isn't a board seat
            // a national job decides only once the club job is in (the club job comes first: it could be a board seat,
            // or another job than the national one), or when time is up
            if (nation != null && !NoJob(nation) && (club != null || final)) return false;
            // FM said: no club or national job. A free agent whose wish is a board seat is board too (FM: "Chairperson")
            if (club != null && nation != null && pref != null) return NoJob(nation) && IsBoardTitle(pref);
            if (final) return club != null && nation != null && NoJob(nation) && IsBoardTitle(pref);
            return null;
        }

        static void LogBoardAnswer(BoardAsk a, bool board)
        {
            string title = !NoJob(a.Club) ? a.Club : !NoJob(a.Nation) ? a.Nation : NoJob(a.Pref) ? "-" : "pref " + a.Pref;
            if (board)
            {
                if (_boardLogged.Add("B|" + title)) Log.W($"NFHub staff: board title hidden '{title}' (first: {a.Who})");
            }
            else if (_keptTitleLogs < 60 && _boardLogged.Add("S|" + title))
            {
                _keptTitleLogs++;
                Log.W($"NFHub staff: kept title '{title}' (first: {a.Who})");
            }
            if (a.Diag && _boardLogged.Add($"T|{a.JobType}|{a.Club}"))
                Log.W($"NFHub staff job type: {a.JobType ?? "no answer"} = '{a.Club ?? "no answer"}' (can be offered a contract: {a.CanOffer ?? "no answer"}; {a.Who})");
        }

        /// Close / mode change: drop the requests in flight (answers already cached stay).
        static void ReleaseBoardAsks()
        {
            foreach (var a in _boardAsks.Values) foreach (var k in a.Keys) Game.Release(k);
            _boardAsks.Clear();
            _boardRequeryAt = -1f;
        }

        /// Another save: the cache belongs to the old one.
        static void ResetBoard()
        {
            _boardSession++;
            ReleaseBoardAsks();
            _isBoard.Clear();
            _jobOf.Clear();
            _boardRetry.Clear();
            _boardHidden = 0;
            _jobHidden = 0;
            _boardStartAfter = 0f;
            _jobsDate = null;   // the next date seen belongs to this save
        }
    }
}
