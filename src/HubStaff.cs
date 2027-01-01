using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SI.Bindable;
using SI.Core;
using UnityEngine;
using UnityEngine.UIElements;
using DateTime = System.DateTime;

namespace FM27CAPA
{
    /// NFHub STAFF mode: search over every staff member in the game database (true CA/PA and all
    /// 22 staff attributes from memory, job / club / nation from FM for the shown rows), and a
    /// staff detail shown in place of the results when a row is clicked.
    ///
    /// The same rules as the player side: the name is plain text (never FM link text, see
    /// HubDetail), FM's answers for a reference are only shown when FM's name for it is this
    /// person, and the profile opens only for FM report type NonPlayer.
    static partial class Hub
    {
        static bool _staffMode;
        static List<StaffInfo> _staffResults = new();
        static StaffInfo[] _queriedStaff;
        static Label _hdrPos;   // the POSITION / JOB header's label

        // ------------------------------------------------------------ query

        /// keepPage: the people listed before the current page stay listed even if they turned out to be
        /// board members, so hiding them can't push anyone from this page onto a page already seen (they
        /// go on the next full query, or when the user pages back - GoPage). boardOnly: re-run because
        /// board members were found (HubBoard); the rows are only redrawn when the people on the page,
        /// the memory snapshot or the known date changed.
        static void RequeryStaff(bool keepPage, bool boardOnly = false)
        {
            HashSet<int> before = null;
            if (keepPage && _page > 0)
            {
                before = new HashSet<int>();
                for (int k = 0; k < Math.Min(_page * PageSize, _staffResults.Count); k++) before.Add(_staffResults[k].Index);
            }
            var prevStaff = _queriedStaff;
            var prevDate = _dateAtQuery;
            var all = MemReader.Staff;
            _queriedStaff = all;
            _queriedAll = MemReader.All;
            _dateAtQuery = GameDate.Today;
            var res = new List<StaffInfo>(4096);
            int boardHidden = 0, jobHidden = 0;
            if (all != null)
            {
                string q = Fold(F.Name.Trim());
                var slots = Enumerable.Range(0, AttrSlots).Where(j => F.StaffAttrKey[j] != null && F.StaffAttrMin[j] > 0)
                    .Select(j => (slot: Staff.ByKey[F.StaffAttrKey[j]].Slot, min: F.StaffAttrMin[j])).ToArray();
                bool ageFilter = GameDate.Today.HasValue && (F.AgeMin > 14 || F.AgeMax < AgeTop);
                var nations = F.Nations.Count > 0 ? F.Nations : null;
                int trainMin = F.Train != Staff.Train.None ? F.TrainMinHalves : 0;
                foreach (var s in all)
                {
                    var r = s.Rec;
                    if (!GenderOk(s.Female)) continue;   // MEN / WOMEN / ALL (0.10.8)
                    if (r.CA < F.CaMin || r.CA > F.CaMax || r.PA < F.PaMin || r.PA > F.PaMax) continue;
                    if (F.GrowthMin > 0 && r.PA - r.CA < F.GrowthMin) continue;
                    if (nations != null && !nations.Contains(s.Nation)) continue;
                    if (ageFilter)
                    {
                        var age = GameDate.AgeOf(r);
                        // 1.0.1 (S2): the highest age is "no upper limit" (no chip for it): with only a lowest age set, staff over it stay
                        if (age.HasValue && (age < F.AgeMin || (F.AgeMax < AgeTop && age > F.AgeMax))) continue;
                    }
                    bool attrsOk = true;
                    foreach (var a in slots)
                        if (r.Vals[a.slot] < a.min) { attrsOk = false; break; }
                    if (!attrsOk) continue;
                    // TRAINING ROLES (0.10.23): NFHub's stars for the category at least
                    if (trainMin > 0 && Staff.TrainStars(r, F.Train) * 2 < trainMin) continue;
                    if (q.Length > 0 && (s.Search == null || s.Search.IndexOf(q, StringComparison.Ordinal) < 0)) continue;
                    if (KnownBoard(s) && !(before?.Contains(s.Index) ?? false)) { boardHidden++; continue; }   // president, owner, chairperson... (HubBoard)
                    if (JobMismatch(s) && !(before?.Contains(s.Index) ?? false)) { jobHidden++; continue; }   // another job (a head coach in a coach search)
                    res.Add(s);
                }
                if (_sort == SortKey.Role)
                    foreach (var s in res) s.SortScore = Staff.Score(s.Rec, F.Role);   // once per person, not per comparison
                else if (_sort == SortKey.Training)
                    foreach (var s in res) s.SortScore = Staff.TrainScore(s.Rec, F.Train);   // 0.10.23: TRAINING ROLES
                res.Sort(StaffComparer());
            }
            _staffResults = res;
            if (MemReader.All != null) NoteAllPlaces();   // 0.10.28 (T11): every tab's club / league / nation picks by name, for a save switch
            _boardHidden = boardHidden;
            _jobHidden = jobHidden;
            if (!keepPage) { _page = 0; _scrollTop = true; }
            if (_placeOnOpen) PlaceOnOpen();   // 0.10.17
            // (if board members emptied the last page, RenderStaffPage clamps back to the page before: deliberate)
            if (boardOnly && ReferenceEquals(all, prevStaff) && prevDate == _dateAtQuery && ShowsSamePeople())
            {
                // nobody on this page went: keep the rows (and their FM answers), refresh the counts only
                int pages = Math.Max(1, (res.Count + PageSize - 1) / PageSize);
                if (!(_pageLabel is null)) _pageLabel.text = $"{_page + 1} / {pages}";
                UpdateStatus();
                return;
            }
            RenderPage();
            UpdateStatus();
            RebuildChips();
            if (_logQuery != null)
            {
                string train = F.Train == Staff.Train.None ? "" : $", training {F.Train}" + (F.TrainMinHalves > 0 ? $" {F.TrainMinHalves / 2.0:0.#}+ stars" : "")
                    + (res.Count > 0 && _sort == SortKey.Training ? $", top {res[0].Name} {Staff.TrainScore(res[0].Rec, F.Train):0.0} = {Staff.TrainStars(res[0].Rec, F.Train):0.#} stars" : "");
                Log.W($"NFHub staff {_logQuery}: {res.Count} matches (role {F.Role}{train}, sort {_sort}, age {F.AgeMin}-{F.AgeMax}, CA {F.CaMin}-{F.CaMax}, PA {F.PaMin}-{F.PaMax}; {DescribeFilters()})");
                _logQuery = null;
            }
        }

        static Comparison<StaffInfo> StaffComparer()
        {
            int Dob(StaffInfo p) => p.Rec.DobYear * 400 + p.Rec.DobDay;
            EnsureRanks();   // nation A-Z places (0.10.7)
            var sort = _sort;
            Comparison<StaffInfo> c = sort switch
            {
                SortKey.Name => (a, b) => string.Compare(a.Name, b.Name, CultureInfo.InvariantCulture, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace),
                SortKey.Age => (a, b) => Dob(b).CompareTo(Dob(a)),
                SortKey.CA => (a, b) => a.Rec.CA.CompareTo(b.Rec.CA),
                SortKey.Growth => (a, b) => (a.Rec.PA - a.Rec.CA).CompareTo(b.Rec.PA - b.Rec.CA),
                SortKey.Role or SortKey.Training => (a, b) => a.SortScore.CompareTo(b.SortScore),
                SortKey.Nation => (a, b) => NationRank(a.Nation).CompareTo(NationRank(b.Nation)),
                _ => (a, b) => a.Rec.PA.CompareTo(b.Rec.PA),
            };
            return (a, b) =>
            {
                // by nation: nobody's nation known last, in either direction
                if (sort == SortKey.Nation)
                {
                    bool ma = NationRank(a.Nation) == int.MaxValue, mb = NationRank(b.Nation) == int.MaxValue;
                    if (ma != mb) return ma ? 1 : -1;
                }
                int r = c(a, b);
                if (_desc) r = -r;
                if (r != 0) return r;
                r = b.Rec.CA.CompareTo(a.Rec.CA);
                // a total order: List.Sort is unstable, and equal keys (thousands share a CA) must not swap
                // places between queries - keepPage paging relies on the order before the page staying put
                return r != 0 ? r : a.Index.CompareTo(b.Index);
            };
        }

        /// The last column: the chosen role's rating, or the two roles this person rates best in. With a training
        /// category (0.10.23) the stars come first (Th.ShowStars), then the sort's number: the category's 1-20 score, or the job's
        /// rating when the job was picked last (the header says which).
        static string RoleText(StaffRecord r)
        {
            string job = F.Role != Staff.Role.Any ? Staff.RoleName(F.Role) + " " + Staff.Rating(r, F.Role).ToString("0.0", CultureInfo.InvariantCulture) : null;
            if (F.Train == Staff.Train.None) return job ?? Staff.BestAt(r);
            string t = Staff.TrainScore(r, F.Train).ToString("0.0", CultureInfo.InvariantCulture);
            return job == null ? t : _sort == SortKey.Role ? job + "   ·   " + t : t + "   ·   " + job;   // the sort's number first
        }

        // ------------------------------------------------------------ results page

        static readonly List<int> _shownStaff = new();   // person indexes on the staff page shown, in order

        /// The current page of _staffResults holds exactly the people shown now, in the same order.
        static bool ShowsSamePeople()
        {
            int pages = Math.Max(1, (_staffResults.Count + PageSize - 1) / PageSize);
            int page = Math.Max(0, Math.Min(_page, pages - 1)), start = page * PageSize;
            int n = Math.Max(0, Math.Min(PageSize, _staffResults.Count - start));
            if (n != _shownStaff.Count || page != _page) return false;
            for (int i = 0; i < n; i++) if (_staffResults[start + i].Index != _shownStaff[i]) return false;
            return true;
        }

        static void RenderStaffPage()
        {
            LogJobTally();   // what FM answered for the page shown before (first pages only)
            ReleaseRowKeys();
            int gen = ++_fetchGen;
            _refsAtRender = Game.CanMakeReferences;
            EnsureRows(PageSize);
            ClearRowFetches();
            int pages = Math.Max(1, (_staffResults.Count + PageSize - 1) / PageSize);
            _page = Math.Max(0, Math.Min(_page, pages - 1));
            int start = _page * PageSize;
            SyncRoleColumn();   // 0.10.23: no ROLE column for staff (the rows are shared with PLAYERS)
            SyncSimilarColumn();   // 0.10.28: nor SIMILAR
            SyncChangeColumn();   // 0.10.28: nor CHANGE
            SyncOptionalColumns();   // 0.10.28: staff: leaves ShowModeSections' CLUB width and hidden PLAYING TIME as they are
            _shownStaff.Clear();
            for (int k = start; k < Math.Min(start + PageSize, _staffResults.Count); k++) _shownStaff.Add(_staffResults[k].Index);
            // the name self-test (once): whichever row with a name to compare asks FM first - rows ask once on screen
            for (int i = 0; i < _rows.Count; i++)
            {
                var row = _rows[i];
                int k = start + i;
                if (i >= PageSize || k >= _staffResults.Count) { row.Box.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None); continue; }
                row.Box.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.Flex);
                var s = _staffResults[k];
                var r = s.Rec;
                row.Name.text = string.IsNullOrEmpty(s.Name) ? "#" + s.Index : s.Name;
                row.Ng.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);   // 0.10.22: rows are shared with PLAYERS
                var age = GameDate.AgeOf(r);
                row.Age.text = age.HasValue ? age.Value.ToString() : (r.DobYear > 1900 ? "b." + r.DobYear : "");
                row.Pos.text = "";   // job, from FM
                row.CA.text = r.CA.ToString();
                row.CA.style.color = new StyleColor(Th.Tier(r.CA));
                row.PA.text = r.PA.ToString();
                row.PA.style.color = new StyleColor(Th.Tier(r.PA));
                Th.ValueBar(row.CaBar, r.CA);
                Th.ValueBar(row.PaBar, r.PA);
                PaintMark(row, _markStaff && s.Index == _markIdx);
                int g = r.PA - r.CA;
                row.Growth.text = g > 0 ? "+" + g : "0";
                row.Growth.style.color = new StyleColor(g >= 20 ? Th.Hex("#4CD68A") : g > 0 ? Th.Hex("#A8DE6E") : Dim);
                row.Club.text = "";
                row.Nation.text = MemReader.NationById(s.Nation)?.Adj ?? "";   // from memory (no FM request)
                row.Pos.style.color = new StyleColor(Txt); row.Club.style.color = new StyleColor(Txt);
                row.Value.text = RoleText(r);
                Th.ShowStars(row.Stars, F.Train != Staff.Train.None ? Staff.TrainStars(r, F.Train) : -1);   // 0.10.23: TRAINING ROLES
                bool test = ExpectedStaffName(s).Length > 0;
                var rw = row; var st = s;
                _rowFetch[i] = () => FetchStaffExtras(rw, st, gen, test);   // asked once the row is on screen
            }
            if (!(_pageLabel is null)) _pageLabel.text = $"{_page + 1} / {pages}";
            ScrollTopIfAsked();
            FetchVisibleRows();
        }

        /// Job and club come from the game itself, for the visible rows only (nationality is in memory).
        static void FetchStaffExtras(RowUi row, StaffInfo s, int gen, bool selfTest)
        {
            var tv = Game.MakePersonValue(s.Index);
            if (tv is null) return;
            void Req(string path, Action<string> set)
            {
                var key = Game.RequestValue(tv, path, v => { if (gen == _fetchGen && IsOpen) set(v); });
                if (key.m_key != 0) _rowKeys.Add(key);
            }
            var ask = new JobAsk { At = Time.realtimeSinceStartup };
            if (_jobTallyPages < 3) _jobAsks.Add(ask);   // what FM answers, summed up in the log for the first pages
            Req("Club.Name", v =>
            {
                var c = Clean(v);
                if (c.Length == 0) return;
                row.Club.text = c;
                row.Club.style.color = new StyleColor(Txt);
            });
            RequestJob(tv, () => gen == _fetchGen && IsOpen, (text, source) =>
            {
                row.Pos.text = text;
                row.Pos.style.color = new StyleColor(source == PreferredJobSource ? Dim : Txt);   // a free agent's wish, not a job
            }, unemployed =>
            {
                if (!unemployed)
                {
                    if (row.Club.text == "Free agent") { row.Club.text = ""; row.Club.style.color = new StyleColor(Txt); }
                    return;
                }
                if (row.Club.text.Length > 0) return;
                row.Club.text = "Free agent";
                row.Club.style.color = new StyleColor(Dim);
            }, _rowKeys, ask);
            if (selfTest) StartSelfTest(tv, s.Name, s.Last, s.Search);
        }

        // ------------------------------------------------------------ job title (FM's line under a staff member's name)

        /// Where FM keeps a staff member's job title: Job records (JobString, JobType, Team). FM's own staff
        /// table columns: "clubjob" sorts by PrimaryClubJobRecord.JobString and shows that record,
        /// "internationaljob" sorts by NationContractJob.JobType and shows that record (the same record type,
        /// so its JobString is inferred, not yet seen with a real title), "preferredjob" = PreferredJob.JobString.
        /// FM answers "-" for no such job.
        /// In game (0.6.1): the person's plain JobString and "PrimaryClubJob.JobString" never answer outside
        /// FM's screens; NationContractJob says "-" for people without a national-team job; PreferredJob
        /// answers for everyone, but for someone employed it is only his wish (Ferguson: "Head Coach"), so
        /// it is shown only for free agents - as FM's profile does ("Head of Youth Development").
        static readonly string[] JobPaths = { "PrimaryClubJobRecord.JobString", "NationContractJob.JobString", "PreferredJob.JobString" };
        const int PreferredJobSource = 2;

        /// FM's text for "no job of this kind".
        static bool NoJob(string t) => string.IsNullOrEmpty(t) || t == "-" || t == "–" || t == "—";

        /// One person's job answers. Seen = the latest answer per path, for the log ('text', '' or null);
        /// the last slot is IsUnemployed (FM's raw text).
        sealed class JobAsk
        {
            public readonly string[] Got = new string[JobPaths.Length];
            public readonly string[] Seen = new string[JobPaths.Length + 1];
            public bool? Unemployed, SaidUnemployed;   // SaidUnemployed: FM's answer even when the row was no longer shown
            public string Who;
            public float At;
            /// Every source answered with a real value (a null or empty one may still change: the 5 s timeout covers those)
            public bool Complete => Seen.All(x => x != null && x != "null" && x != "''");
        }

        static readonly List<JobAsk> _jobAsks = new();
        static int _jobTallyPages, _jobDetailLogs;

        /// Asks FM for every job source and whether the person is unemployed. show(text, source) gets the
        /// best answer so far ("" = none); answers arrive in any order, so a better one can replace a worse one.
        static void RequestJob(TypedValue tv, Func<bool> live, Action<string, int> show, Action<bool> unemployed, List<Bindings.Key> keys, JobAsk a)
        {
            void Pick()
            {
                // club job, then national-team job; the preferred job only once FM said "unemployed"
                for (int j = 0; j < JobPaths.Length; j++)
                {
                    if (j == PreferredJobSource && a.Unemployed != true) continue;
                    if (!NoJob(a.Got[j])) { show(a.Got[j], j); return; }
                }
                show("", -1);
            }
            for (int i = 0; i < JobPaths.Length; i++)
            {
                int src = i;
                var k = Game.RequestValue(tv, JobPaths[src], v =>
                {
                    string t = Clean(v).Trim();
                    a.Seen[src] = "'" + t + "'";
                    if (!live()) return;
                    a.Got[src] = t;
                    Pick();
                }, () =>
                {
                    a.Seen[src] = "null";
                    if (!live() || a.Got[src] == null) return;
                    a.Got[src] = null;   // the job went away
                    Pick();
                });
                if (k.m_key != 0) keys.Add(k);
            }
            var uk = Game.RequestValue(tv, "IsUnemployed", v =>
            {
                bool u = IsTrue(v);
                a.Seen[JobPaths.Length] = "'" + (v ?? "").Trim() + "'";
                a.SaidUnemployed = u;
                if (!live()) return;
                a.Unemployed = u;
                unemployed(u);
                Pick();
            }, () => a.Seen[JobPaths.Length] = "null");
            if (uk.m_key != 0) keys.Add(uk);
        }

        /// "PrimaryClubJobRecord 'Manager', NationContractJob '-', PreferredJob 'Head Coach', IsUnemployed 'False'" - a path without an answer shows as "no answer".
        static string JobSeen(JobAsk a) =>
            string.Join(", ", JobPaths.Select((p, i) => p.Replace(".JobString", "") + " " + (a.Seen[i] ?? "no answer")))
            + ", IsUnemployed " + (a.Seen[JobPaths.Length] ?? "no answer");

        /// The first staff pages: per job source, how many rows got text / '' / null / no answer.
        static void LogJobTally()
        {
            if (_jobTallyPages >= 3 || _jobAsks.Count == 0) return;
            // a page replaced within 1.5 s (typing, a refresh) had no time for FM to answer: drop it, keep the budget
            if (Time.realtimeSinceStartup - _jobAsks[0].At < 1.5f) { _jobAsks.Clear(); return; }
            _jobTallyPages++;
            var parts = new List<string>();
            for (int i = 0; i <= JobPaths.Length; i++)
            {
                string name = i < JobPaths.Length ? JobPaths[i].Replace(".JobString", "") : "IsUnemployed";
                bool Empty(string seen) => seen == "''" || seen == "'-'" || seen == "'–'" || seen == "'—'";   // FM's "no job"
                int text = _jobAsks.Count(x => x.Seen[i] != null && x.Seen[i] != "null" && !Empty(x.Seen[i]));
                int empty = _jobAsks.Count(x => Empty(x.Seen[i])), nul = _jobAsks.Count(x => x.Seen[i] == "null"), none = _jobAsks.Count(x => x.Seen[i] == null);
                parts.Add($"{name} {text}/{empty}/{nul}/{none}");
            }
            Log.W($"NFHub staff job answers on the page before (text/empty or dash/null/no answer of {_jobAsks.Count}): " + string.Join(", ", parts));
            var sample = _jobAsks.FirstOrDefault(x => x.SaidUnemployed == true);
            if (sample != null) Log.W("NFHub staff job, a free agent on that page: " + JobSeen(sample));
            _jobAsks.Clear();
        }

        static JobAsk _sJobDiag;   // the open staff detail's answers, logged once (first 10 details)
        static string _lastJobDiagWho;

        /// Another save: the rows' pending answers belong to the old one.
        static void ResetJobDiagnostics() { _jobAsks.Clear(); _sJobDiag = null; }

        static void FlushStaffJobDiag()
        {
            var a = _sJobDiag;
            if (a == null) return;
            _sJobDiag = null;
            Log.W($"NFHub staff detail job: {a.Who} - {JobSeen(a)}");
        }

        static bool IsTrue(string v) { v = (v ?? "").Trim(); return v == "1" || v.Equals("True", StringComparison.OrdinalIgnoreCase); }

        static string ExpectedStaffName(StaffInfo s) => Fold(!string.IsNullOrEmpty(s.Last) ? s.Last : s.Name ?? "");

        /// The reference self-test failed: whatever FM gave for the open detail belongs to someone else.
        static void BlankDetailReferenceData()
        {
            if (_detail != null && !(_dClub is null))
            {
                _dClub.text = MemClubName(_detail.Club);   // back to the memory club
                _dValue.text = "–";
                _dNameOk = false;
                UpdateNameHint();
            }
            if (_sdetail != null && !(_sJob is null))
            {
                _sJob.text = _sClub.text = "–";
                _sNameOk = false;
                UpdateStaffNameHint();
            }
        }

        // ------------------------------------------------------------ staff detail

        static VisualElement _sdetailCol, _sAttrs, _sRoles, _sTrain;
        static StaffInfo _sdetail;
        static Label _sName, _sNameHint, _sSub, _sJob, _sClub, _sNation, _sCa, _sPa, _sGrowth, _sBest, _sBestNum, _sNote, _sOpenNote;
        static Image _sPhoto;                     // facepack photo (DF11 and similar packs include staff)
        static Label _sInitials, _sPhotoNote;
        static bool _sRefsAt, _sAgeKnown;
        static bool _sNameOk;    // FM's name for the person reference is exactly this person (safe to open the profile)
        static bool _sIsStaff;   // FM's report type for the person is NonPlayer (FM opens its staff screen for those)
        static StaffInfo[] _sSwapAll;   // 1.0.1 (S6): the staff list SwapStaleStaffPage last looked at (once per new list)
        static int _sSwapLogs;

        static void ShowStaffDetail(StaffInfo s)
        {
            FlushLabelCheck();   // a player detail open before this one
            FlushStaffJobDiag();   // the previous detail's answers, as far as they came
            ReleaseDetailKeys();
            _detailGen++;
            _sdetail = s;
            _detail = null;
            _detailRef = PersonOf(s);   // 0.10.28 (ADDENDUM B): the page's person as a lasting reference, now (tabs.txt)
            _sNameOk = _sIsStaff = false;
            _closeAfterOpen = false;
            _sSwapAll = null;   // 1.0.1 (S6): the next StaffDetailTick checks once whether s is from the list shown now
            if (!(_resultsCol is null)) _resultsCol.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
            if (!(_detailCol is null)) _detailCol.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
            _sdetailCol.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.Flex);
            TabRowPad();
            UpdateStepper();
            RenderStaffDetail();
            FetchStaffDetailExtras(s);
            var bt = Staff.BestTrain(s.Rec);
            Log.W($"NFHub staff detail: {s.Name} (index {s.Index}, CA {s.Rec.CA}, PA {s.Rec.PA}, best at {Staff.BestAt(s.Rec)}; best training {Staff.TrainName(bt)} {Staff.TrainScore(s.Rec, bt):0.0} = {Staff.TrainStars(s.Rec, bt):0.#} stars)");
        }

        /// 1.0.1 (S6): NFHub read the list again while a staff page was open (Read again, a new month): the page moves to his
        /// entry in the new list, as SwapStalePage does for players - before, it kept the old CA, PA and attributes. The
        /// page's scroll and its place in the tab stay (ShowStaffDetail touches neither). Once per published list; true when
        /// shown again.
        static bool SwapStaleStaffPage()
        {
            try
            {
                var all = MemReader.Staff;
                var s = _sdetail;
                if (s == null || all == null || ReferenceEquals(all, _sSwapAll)) return false;
                _sSwapAll = all;
                var cur = MemReader.StaffByIndex(s.Index);
                if (ReferenceEquals(cur, s)) return false;
                if (cur == null || !SamePerson(cur.Uid, s.Uid))
                {
                    if (_sSwapLogs++ < 20) Log.W($"NFHub staff detail: {s.Name} (index {s.Index}) isn't in the list read again - the page keeps the earlier list's entry");
                    return false;
                }
                if (_sSwapLogs++ < 20) Log.W($"NFHub staff detail: {s.Name} - the list was read again, the page moves to its new entry (list CA {s.Rec?.CA} -> {cur.Rec?.CA})");
                ShowStaffDetail(cur);
                return true;
            }
            catch (Exception e) { Log.ErrOnce("NFHub staff detail list swap", e); return false; }
        }

        /// From DetailTick while the staff detail is open.
        static void StaffDetailTick()
        {
            // the memory index was dropped (re-discovery) or switched off: its numbers can't be trusted. 0.10.28 (T22): the
            // page waits in the tab for the list (HoldShownPage), not lost
            if (MemReader.All == null || MemReader.Staff == null) { HoldShownPage(); CloseDetail(); return; }
            // 1.0.1 (S6): a new list was published while the page was open: his entry in it (once per list)
            if (SwapStaleStaffPage()) return;
            // FM's person references turned on (or off) since the detail was filled: fill it again
            if (Game.CanMakeReferences != _sRefsAt) { ShowStaffDetail(_sdetail); return; }
            // the in-game date became known: show the real age
            if (!_sAgeKnown && GameDate.Today.HasValue) RenderStaffDetailBody();
            // the job answers are all in (or FM stays quiet on some): log them once
            if (_sJobDiag != null && (_sJobDiag.Complete || Time.realtimeSinceStartup - _sJobDiag.At > 5f)) FlushStaffJobDiag();
        }

        static bool CanOpenStaffProfile => Plugin.OpenProfileFromHub.Value && _sNameOk && _sIsStaff && Game.CanMakeReferences;

        static void UpdateStaffNameHint()
        {
            if (_sNameHint is null) return;
            _sNameHint.text = CanOpenStaffProfile && ProfileOpener.SceneAllowsOpen()
                ? "click the name: open the profile in FM (also copies the name)"
                : "click the name to copy it";
        }

        static void OnStaffNameClicked()
        {
            try
            {
                var s = _sdetail;
                if (s == null || _closeAfterOpen) return;   // already opening
                bool copied = ProfileOpener.Copy(s.Name);
                if (CanOpenStaffProfile)
                {
                    var tv = Game.MakePersonValue(s.Index);
                    if (ProfileOpener.TryOpen(tv, $"{s.Name} (staff, index {s.Index})", true, out var why))
                    {
                        _sOpenNote.text = "Opening the profile in FM…";
                        _closeAfterOpen = true;
                        return;
                    }
                    _sOpenNote.text = $"Couldn't open the profile ({why})" + (copied ? " - name copied to the clipboard" : "");
                    return;
                }
                _sOpenNote.text = copied ? $"'{s.Name}' copied to the clipboard" : "Couldn't copy the name";
            }
            catch (Exception e) { Log.Err("NFHub staff name click", e); }
        }

        static void FetchStaffDetailExtras(StaffInfo s)
        {
            _sJob.text = _sClub.text = "";
            _sRefsAt = Game.CanMakeReferences;   // StaffDetailTick fills the detail again when this changes
            bool refused = IsRefused(s.Index, s.Uid);   // 1.0.1 (S16)
            var tv = refused ? null : Game.MakePersonValue(s.Index);
            if (tv is null)
            {
                _sJob.text = "–"; _sClub.text = "–";
                _sOpenNote.text = Game.ReferencesDisabled
                    ? "FM's person references are off for this session (a name check failed) - job and club not shown."
                    : refused ? "FM's name for this person doesn't match - job and club not shown."   // 1.0.1 (S16)
                    : "Job and club need FM's person references (not available yet).";
                return;
            }
            int gen = _detailGen;
            bool Live() => gen == _detailGen && ReferenceEquals(_sdetail, s) && IsOpen;
            void Req(string path, Action<string> set)
            {
                var k = Game.RequestValue(tv, path, v => { if (Live()) set(v); });
                if (k.m_key != 0) _detailKeys.Add(k);
            }
            Req("Club.Name", v => { var c = Clean(v); if (c.Length > 0) _sClub.text = c; });
            Req("IsPersonFemale", v => NoteGenderCheck(s.Name, s.Index, s.Female, v));   // the memory bit vs FM (0.10.8)
            var ask = new JobAsk { Who = $"{s.Name} (index {s.Index})", At = Time.realtimeSinceStartup };
            // logged for the first 10 people (filling the same person again, e.g. references back on, costs no slot)
            if (_jobDetailLogs < 10 || ask.Who == _lastJobDiagWho)
            {
                if (ask.Who != _lastJobDiagWho) _jobDetailLogs++;
                _lastJobDiagWho = ask.Who;
                _sJobDiag = ask;
            }
            RequestJob(tv, Live,
                (text, source) => _sJob.text = source == PreferredJobSource ? text + "  (preferred)" : text,
                unemployed =>
                {
                    if (unemployed) { if (_sClub.text.Length == 0) _sClub.text = "Free agent"; }
                    else if (_sClub.text == "Free agent") _sClub.text = "";
                },
                _detailKeys, ask);
            Req("Name", v => CheckStaffName(s, v));
            // FM's own routing key for person screens: NonPlayer (1) gets the staff screen
            Req("PersonReportTypeGroup", v =>
            {
                string t = (v ?? "").Trim();
                _sIsStaff = t == "1" || t.Equals("NonPlayer", StringComparison.OrdinalIgnoreCase);
                if (_reportTypeLogs++ < 10) Log.W($"NFHub staff detail: {s.Name} report type '{t}' -> {(_sIsStaff ? "staff screen" : "copy only")}");
                UpdateStaffNameHint();
            });
        }

        /// FM's name for the reference must be this person (the same check as for players);
        /// otherwise job / club / nation belong to someone else.
        static void CheckStaffName(StaffInfo s, string raw)
        {
            string got = Fold(Clean(raw));
            string expect = ExpectedStaffName(s);
            bool same = got.Length > 0 && expect.Length > 0 && (got.Contains(expect) || Fold(s.Search ?? "").Contains(got));
            if (!same)
            {
                Log.W($"NFHub staff detail: FM names index {s.Index} '{Clean(raw)}', memory says '{s.Name}' - reference data not shown");
                _detailGen++;   // later answers for this reference are dropped too
                _sJob.text = _sClub.text = "–";
                _sOpenNote.text = "FM's name for this person doesn't match - job and club not shown.";
                // 1.0.1 (S16): also when his name matched a moment ago: the profile isn't opened, FM's picture goes
                _sNameOk = _sIsStaff = false;
                UpdateStaffNameHint();
                HideFmFace(_faceS);
                _sJobDiag = null;   // the job answers were the other person's
                if (expect.Length > 0) NameMismatch(s.Index, s.Uid, "staff detail name mismatch");   // 1.0.1 (S16): was: references off for everyone
                return;
            }
            // opening a profile needs FM's name to be the shown name, the common name, or contain first and last name
            string full = Fold(s.Name ?? ""), first = Fold(s.First ?? ""), last = Fold(s.Last ?? ""), common = Fold(s.Common ?? "");
            _sNameOk = got == full || (common.Length > 0 && got == common) ||
                       (first.Length > 0 && last.Length > 0 && got.Contains(first) && got.Contains(last));
            if (!_sNameOk) Log.W($"NFHub staff detail: FM's name '{Clean(raw)}' only loosely matches '{s.Name}' - name copy only");
            UpdateStaffNameHint();
        }

        static void RenderStaffDetail()
        {
            var s = _sdetail;
            if (s == null) return;
            _sName.text = string.IsNullOrEmpty(s.Name) ? "#" + s.Index : s.Name;
            _sOpenNote.text = "";
            UpdateStaffNameHint();
            SetPhoto(_sPhoto, _sInitials, _sPhotoNote, s.Uid, s.Name, s.Index, _faceS);   // 0.10.23: FM's own picture when the pack has none
            RenderStaffDetailBody();
        }

        static void RenderStaffDetailBody()
        {
            var s = _sdetail;
            if (s == null) return;
            var r = s.Rec;

            var age = GameDate.AgeOf(r);
            _sAgeKnown = GameDate.Today.HasValue;
            var parts = new List<string> { age.HasValue ? $"Age {age.Value}" : "Age ?" };
            if (r.DobYear > 1900 && r.DobDay > 0)
                parts.Add("born " + new DateTime(r.DobYear, 1, 1).AddDays(r.DobDay - 1).ToString("d MMM yyyy", CultureInfo.InvariantCulture));
            parts.Add("Staff");
            _sSub.text = string.Join("   ·   ", parts);
            _sNation.text = MemReader.NationById(s.Nation)?.Name ?? "–";   // from memory

            Tile(_sCa, r.CA);
            Tile(_sPa, r.PA);
            int g = r.PA - r.CA;
            _sGrowth.text = g > 0 ? "+" + g : "0";
            _sGrowth.style.color = new StyleColor(g >= 20 ? Th.Hex("#4CD68A") : g > 0 ? Th.Hex("#A8DE6E") : Dim);

            // role ratings, best first
            var roles = Staff.Roles.Select(x => (x.label, score: Staff.Rating(r, x.role), raw: Staff.Score(r, x.role)))
                .OrderByDescending(x => x.score).ThenByDescending(x => x.raw).ToList();   // ties at 20: the same order as the tile and BEST AT
            // the tile picks from the same jobs as BEST AT (head-of variants only in the chips below)
            var best = Staff.RoleDefs.Where(d => d.InBestAt).Select(d => (label: d.Label, score: Staff.Rating(r, d.Role), raw: Staff.Score(r, d.Role))).OrderByDescending(x => x.score).ThenByDescending(x => x.raw).First();
            // 0.10.15: the job in plain text, only the number in the attribute colour (as FM writes its attributes)
            _sBest.text = best.label;
            _sBestNum.text = best.score.ToString("0.0", CultureInfo.InvariantCulture);
            _sBestNum.style.color = new StyleColor(Th.Attr(Staff.Round(best.score)));
            // role ratings: a box right of the attributes, rows like the attribute rows (name, number in its colour),
            // best first down the left column, then the right one
            _sRoles.Clear();
            int perCol = (roles.Count + 1) / 2;
            VisualElement rcol = null;
            for (int i = 0; i < roles.Count; i++)
            {
                if (i % perCol == 0)
                {
                    rcol = new VisualElement();
                    Ui.Column(rcol);
                    rcol.style.width = new StyleLength(236f);
                    Ui.Margin(rcol, 0f, 0f, i == 0 ? 22f : 0f, 0f);
                    _sRoles.Add(rcol);
                }
                var (label, score, _) = roles[i];
                var row = new VisualElement();
                Ui.Row(row);
                row.style.height = new StyleLength(21f);
                var name = Th.Text(label, 13f, Txt);
                name.style.width = new StyleLength(196f);
                var val = Th.Text(score.ToString("0.0", CultureInfo.InvariantCulture), 14f, Th.Attr(Staff.Round(score)), true);
                val.style.width = new StyleLength(40f);
                val.style.unityTextAlign = new StyleEnum<TextAnchor>(TextAnchor.MiddleRight);
                row.Add(name); row.Add(val);
                rcol.Add(row);
            }

            // TRAINING (0.10.23): NFHub's stars for each training category, best first (the top one = FM's "Best Training Category")
            _sTrain.Clear();
            foreach (var (d, score) in Staff.TrainDefs.Select(d => (d, score: Staff.TrainScore(r, d.T))).OrderByDescending(x => x.score))
            {
                var row = new VisualElement();
                Ui.Row(row);
                row.style.height = new StyleLength(21f);
                var name = Th.Text(d.Label, 13f, Txt);
                name.style.width = new StyleLength(150f);
                var stars = Th.NewStars(13f);
                Th.ShowStars(stars, Staff.TrainStars(r, d.T));
                var val = Th.Text(score.ToString("0.0", CultureInfo.InvariantCulture), 14f, Th.Attr(Staff.Round(score)), true);
                val.style.width = new StyleLength(40f);
                val.style.unityTextAlign = new StyleEnum<TextAnchor>(TextAnchor.MiddleRight);
                row.Add(name); row.Add(stars.Root); row.Add(val);
                _sTrain.Add(row);
            }

            // attributes in FM's four groups
            _sAttrs.Clear();
            foreach (var group in Staff.Groups)
            {
                var col = new VisualElement();
                Ui.Column(col);
                col.style.width = new StyleLength(250f);
                Ui.Margin(col, 0f, 0f, 22f, 0f);
                var h = Th.Text(group.ToUpperInvariant(), 11f, Dim, true);
                Ui.Margin(h, 0f, 0f, 0f, 6f);
                col.Add(h);
                foreach (var a in Staff.Attrs.Where(a => a.Group == group))
                {
                    int v = r.Vals[a.Slot];
                    var row = new VisualElement();
                    Ui.Row(row);
                    row.style.height = new StyleLength(21f);
                    var name = Th.Text(a.Label, 13f, Txt);
                    name.style.width = new StyleLength(190f);
                    var val = Th.Text(v.ToString(), 14f, Th.Attr(v), true);
                    val.style.width = new StyleLength(26f);
                    val.style.unityTextAlign = new StyleEnum<TextAnchor>(TextAnchor.MiddleRight);
                    row.Add(name); row.Add(val);
                    col.Add(row);
                }
                _sAttrs.Add(col);
            }

            _sNote.text = "Role ratings are NFHub's own: the average of the attributes each role needs (not FM's stars). " +
                          "Training stars are FM's coach stars (Training > Coach Assignments) as NFHub works them out, for a coach given only that " +
                          "training (FM gives fewer to a coach with more); the number is the same rating on 1-20. " +
                          "Staff CA/PA come from the game's memory; FM doesn't show them anywhere, so they can't be checked on an FM screen. " +
                          "Attributes FM hides for this person (unscouted) are shown anyway.";
        }

        // ------------------------------------------------------------ build (once)

        static VisualElement BuildStaffDetail()
        {
            var col = new VisualElement { name = "nfhub-staff-detail" };
            Ui.Column(col);
            col.style.flexGrow = new StyleFloat(1f);
            Ui.Margin(col, 0f, 0f, 0f, 0f);
            if (Th.Skin) Ui.Pad(col, 14f, 10f);   // on the body sheet with the tabs (Hub.Open, 0.10.20)
            col.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);

            // bar: back / note / close
            var bar = new VisualElement();
            Ui.Row(bar);
            bar.style.justifyContent = new StyleEnum<Justify>(Justify.SpaceBetween);
            var left = new VisualElement();   // back | ‹ 12 / 240 › (0.10.17)
            Ui.Row(left);
            left.Add(Btn("‹  Back to results", CloseDetail, -1f, 14f));
            _sStepBox = BuildStepper(out _sStep);
            left.Add(_sStepBox);
            bar.Add(left);
            var right = new VisualElement();
            Ui.Row(right);
            _sOpenNote = Th.Text("", 12f, Th.Hex("#F0A04B"));
            Ui.Margin(_sOpenNote, 0f, 0f, 10f, 0f);
            right.Add(_sOpenNote);
            var close = Btn("✕  Close", CloseButton);
            Ui.Margin(close, 12f, 0f, 0f, 0f);
            right.Add(close);
            bar.Add(right);
            col.Add(bar);

            var scroll = new ScrollView(ScrollViewMode.Vertical);
            scroll.style.flexGrow = new StyleFloat(1f);
            Th.Scroll(scroll);   // Skin: FM's thin scroll bar
            col.Add(scroll);
            var body = scroll.contentContainer;

            // header card: photo | name (a plain button: copy / open profile, never FM link text), details, job / club / nation
            var card = new VisualElement();
            Ui.Row(card, center: false);
            card.style.alignItems = new StyleEnum<Align>(Align.FlexStart);
            Th.Box(card, Th.Hex("#161B22"), 8f, Th.Hex("#FFFFFF", 0.08f), 1f);
            Ui.Pad(card, 16f, 12f);
            Ui.Margin(card, 0f, 12f, 0f, 0f);
            card.Add(PhotoBox("nfhub-staff-detail-photo", out _sPhoto, out _sInitials, out _sPhotoNote));
            var head = new VisualElement();
            Ui.Column(head);
            head.style.flexGrow = new StyleFloat(1f);
            head.style.flexShrink = new StyleFloat(1f);
            Ui.Margin(head, 18f, 4f, 0f, 0f);
            card.Add(head);
            var nameRow = new VisualElement();
            Ui.Row(nameRow);
            var nameBtn = new Button { text = "", name = "nfhub-staff-detail-name" };
            Il2CppSystem.Action onName = (Action)OnStaffNameClicked;
            _keep.Add(onName);
            nameBtn.add_clicked(onName);
            Ui.Box(nameBtn, Color.clear, 0f);
            Ui.Pad(nameBtn, 0f, 0f);
            Ui.Margin(nameBtn, 0f, 0f, 0f, 0f);
            _sName = Th.Text("", 28f, Txt, true);
            nameBtn.Add(_sName);
            nameRow.Add(nameBtn);
            _sNameHint = Th.Text("", 12f, Dim);
            Ui.Margin(_sNameHint, 14f, 0f, 0f, 0f);
            nameRow.Add(_sNameHint);
            head.Add(nameRow);
            _sSub = Th.Text("", 14f, Dim);
            Ui.Margin(_sSub, 0f, 6f, 0f, 10f);
            head.Add(_sSub);
            var info = new VisualElement();
            Ui.Row(info);
            info.Add(Field("JOB", out _sJob, 320f));
            info.Add(Field("CLUB", out _sClub, 300f));
            info.Add(Field("NATION", out _sNation, 220f));
            head.Add(info);
            body.Add(card);

            var tiles = new VisualElement();
            Ui.Row(tiles);
            Ui.Margin(tiles, 0f, 12f, 0f, 0f);
            tiles.Add(BigTile("CURRENT ABILITY", out _sCa));
            tiles.Add(BigTile("POTENTIAL ABILITY", out _sPa));
            tiles.Add(BigTile("GROWTH  (PA − CA)", out _sGrowth));
            var bestTile = BigTile("BEST ROLE", out _sBest);
            _sBest.style.color = new StyleColor(Txt);
            var bestRow = new VisualElement();   // job in text colour, number in its attribute colour
            Ui.Row(bestRow);
            bestRow.style.alignItems = new StyleEnum<Align>(Align.FlexEnd);
            bestTile.Remove(_sBest);
            bestRow.Add(_sBest);
            _sBestNum = Th.Text("", 30f, Txt, true);
            Ui.Margin(_sBestNum, 12f, 0f, 0f, 0f);
            bestRow.Add(_sBestNum);
            bestTile.Add(bestRow);
            tiles.Add(bestTile);
            body.Add(tiles);

            // attributes | role ratings in a box on their right (under them on a narrow screen)
            body.Add(Heading("ATTRIBUTES  (1-20)"));
            var attrRow = new VisualElement();
            Ui.Row(attrRow, center: false);
            attrRow.style.flexWrap = new StyleEnum<Wrap>(Wrap.Wrap);
            attrRow.style.alignItems = new StyleEnum<Align>(Align.FlexStart);
            _sAttrs = new VisualElement();
            Ui.Row(_sAttrs, center: false);
            _sAttrs.style.alignItems = new StyleEnum<Align>(Align.FlexStart);
            attrRow.Add(_sAttrs);

            var roleBox = new VisualElement { name = "nfhub-staff-roles" };
            Ui.Column(roleBox);
            Th.Box(roleBox, Th.Hex("#161B22"), 8f, Th.Hex("#FFFFFF", 0.08f), 1f);   // the header card's look
            Ui.Pad(roleBox, 16f, 10f);
            Ui.Margin(roleBox, 8f, 0f, 0f, 10f);
            var rh = Th.Text("ROLE RATINGS  (1-20)", 11f, Dim, true);
            Ui.Margin(rh, 0f, 0f, 0f, 6f);
            roleBox.Add(rh);
            _sRoles = new VisualElement();
            Ui.Row(_sRoles, center: false);
            _sRoles.style.alignItems = new StyleEnum<Align>(Align.FlexStart);
            roleBox.Add(_sRoles);
            attrRow.Add(roleBox);

            // TRAINING (0.10.23): the nine training categories with NFHub's stars, in the same kind of box
            var trainBox = new VisualElement { name = "nfhub-staff-training" };
            Ui.Column(trainBox);
            Th.Box(trainBox, Th.Hex("#161B22"), 8f, Th.Hex("#FFFFFF", 0.08f), 1f);
            Ui.Pad(trainBox, 16f, 10f);
            Ui.Margin(trainBox, 8f, 0f, 0f, 10f);
            var th = Th.Text("TRAINING  (FM'S STARS, ONE TRAINING EACH)", 11f, Dim, true);
            Ui.Margin(th, 0f, 0f, 0f, 6f);
            trainBox.Add(th);
            _sTrain = new VisualElement();
            Ui.Column(_sTrain);
            trainBox.Add(_sTrain);
            attrRow.Add(trainBox);
            body.Add(attrRow);

            _sNote = Th.Text("", 11f, Dim);
            _sNote.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.Normal);
            Ui.Margin(_sNote, 0f, 12f, 0f, 0f);
            body.Add(_sNote);
            return col;
        }
    }
}
