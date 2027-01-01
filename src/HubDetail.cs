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
    /// NFHub player detail: shown in place of the results when a row is clicked.
    /// Everything comes from the memory index (true CA/PA, every attribute incl. hidden ones,
    /// position ratings, date of birth), plus club / nationality / value from FM.
    ///
    /// No FM name link here: in 0.5.0/0.5.1 the name was FM's link text in an SIText, and a click
    /// ran FM's PersonReferenceClickedHandler, which looks up a "team context" from the screen the
    /// text sits in. NFHub isn't an FM screen, so that lookup threw inside FM's data update and FM
    /// shut down ("Application Error"). The name is plain text; FM's link text is never shown.
    static partial class Hub
    {
        static VisualElement _resultsCol, _detailCol, _dAttrs;
        static PlayerInfo _detail;
        static Label _dName, _dNameHint, _dSub, _dClub, _dLoan, _dNation, _dValue, _dCa, _dPa, _dGrowth, _dEstimate, _dHidden, _dNote, _dOpenNote, _dAttrHead, _dAttrMode;
        static Image _dPhoto;                                  // facepack photo (Facepack.cs)
        static Label _dInitials, _dPhotoNote, _dBestPos;
        static readonly Label[] _dDots = new Label[15];        // pitch dots, in MemReader.PosNames order

        /// FM facts: cells of the header grid, after club / nation / value (hidden until FM answers; plain text only).
        sealed class Fact { public string Path, Caption; public VisualElement Cell; public Label Value; }
        static readonly List<Fact> _dFacts = new();
        static readonly Dictionary<string, int> _factLogs = new();
        static bool _dRefsAt;
        static DateTime? _dAgeDate;   // the in-game date the detail body was drawn at (age, growth from 28)
        static bool _dNameOk;          // FM's name for the person reference is exactly this player (safe to open its profile)
        static bool _dIsPlayer;        // FM's report type for the person is Player (FM opens the player screen only for those)
        static bool _closeAfterOpen;   // FM accepted the open request: close NFHub on the next frame
        static int _reportTypeLogs;
        static readonly List<Bindings.Key> _detailKeys = new();
        static int _detailGen;

        // 0.10.28, the CA fix (FM's profile tile showed 104, the page the list's 103): the page's player read live
        // (MemReader.ReadNow) on open and every LiveEvery seconds, the pace of FM's profile tile (ProfileBadge). Kept here,
        // never in p.Rec: sorts, filters, Compare and the index thread read the list's record.
        static PlayerRecord _dLive;
        static PlayerInfo _dLiveFor;     // the object _dLive was read for (HubStaff clears _detail without CloseDetail)
        static float _dLiveAt;
        static bool _dLiveFailLogged;    // once per page: a 30 s read that no longer read as him
        static int _dLiveLogs, _dSwapLogs;
        static PlayerInfo[] _dSwapAll;   // the list SwapStalePage last looked at (once per new list)
        static Label _dCaList;           // "list 103 · read 7 Aug" under the CA value while the list's CA / PA differ
        const float LiveEvery = 30f;

        public static bool DetailOpen => _detail != null || _sdetail != null;

        // ------------------------------------------------------------ open / close

        static void OpenDetail(int row)
        {
            try
            {
                int k = _page * PageSize + row;
                if (_staffMode)
                {
                    if (k < 0 || k >= _staffResults.Count || _sdetailCol is null) return;
                    MarkOpened(row, _staffResults[k].Index, true);
                    _detailK = k;
                    ShowStaffDetail(_staffResults[k]);
                    return;
                }
                if (k < 0 || k >= _results.Count || _detailCol is null) return;
                MarkOpened(row, _results[k].Index, false);
                _detailK = k;
                ShowDetail(_results[k]);
            }
            catch (Exception e) { Log.Err("NFHub detail", e); }
        }

        // ------------------------------------------------------------ previous / next result (0.10.17)

        static int _detailK = -1;   // the open detail's place in the results when it was opened from them
        static Label _dStep, _sStep;
        static VisualElement _dStepBox, _sStepBox;

        /// The open detail's place in the shown results, or -1 (opened from elsewhere, or no longer in them).
        static int DetailPos()
        {
            if (_staffMode)
            {
                var s = _sdetail;
                if (s == null) return -1;
                if (_detailK >= 0 && _detailK < _staffResults.Count && _staffResults[_detailK].Index == s.Index) return _detailK;
                return _staffResults.FindIndex(x => x.Index == s.Index);
            }
            var p = _detail;
            if (p == null) return -1;
            if (_detailK >= 0 && _detailK < _results.Count && _results[_detailK].Index == p.Index) return _detailK;
            return _results.FindIndex(x => x.Index == p.Index);
        }

        /// ‹ › on the detail bar: the result before / after this one, onto the next page when it is past this one
        /// (the list behind turns its page too, so "Back to results" lands there, scrolled to that row).
        static void StepDetail(int delta)
        {
            try
            {
                int k = DetailPos();
                if (k < 0) return;
                int t = k + delta;
                if (t < 0 || t >= ResultCount) return;
                int page = t / PageSize;
                if (page < _page && _staffMode && WantJobs)
                {
                    // staff, onto a page before the list's: as GoPage does going back, query again so board members / other jobs kept in place
                    // on the earlier pages go; then the one before this person in the new list
                    _page = page;
                    _scrollTop = true;
                    RequeryStaff(keepPage: true);
                    int k2 = DetailPos();
                    if (k2 < 0) return;
                    t = k2 + delta;   // the step asked for, from his place in the new list
                    if (t < 0 || t >= ResultCount) return;
                    page = t / PageSize;
                }
                if (page != _page) { _page = page; _scrollTop = true; RenderPage(); }   // a page turn only
                int row = t - _page * PageSize;
                OpenDetail(row);
                _scrollToRow = row;   // waits until the list is shown again
            }
            catch (Exception e) { Log.Err("NFHub detail step", e); }
        }

        /// "12 / 240" between the arrows; the arrows go when the detail isn't one of the results. From ShowDetail /
        /// ShowStaffDetail and from UpdateStatus (every re-query, and the top bar's 0.3 s refresh).
        static void UpdateStepper()
        {
            int k = DetailPos();
            if (k >= 0) _detailK = k;   // the next look takes the quick path
            bool staff = _sdetail != null;
            var box = staff ? _sStepBox : _dStepBox;
            var lbl = staff ? _sStep : _dStep;
            if (box is null || lbl is null) return;
            box.style.display = new StyleEnum<DisplayStyle>(k < 0 ? DisplayStyle.None : DisplayStyle.Flex);
            if (k < 0) return;
            string text = $"{k + 1:N0} / {ResultCount:N0}";
            if (lbl.text != text) lbl.text = text;
        }

        /// ‹  12 / 240  › for a detail bar (built once).
        static VisualElement BuildStepper(out Label pos)
        {
            var box = new VisualElement();
            Ui.Row(box);
            Ui.Margin(box, 14f, 0f, 0f, 0f);
            var prev = Btn("‹", () => StepDetail(-1), 34f, 18f);
            Th.PageButton(prev, false);
            box.Add(prev);
            pos = Th.Text("", 12f, Dim);
            pos.style.minWidth = new StyleLength(70f);
            pos.style.unityTextAlign = new StyleEnum<TextAnchor>(TextAnchor.MiddleCenter);
            box.Add(pos);
            var next = Btn("›", () => StepDetail(1), 34f, 18f);
            Th.PageButton(next, true);
            Ui.Margin(next, 4f, 0f, 0f, 0f);
            box.Add(next);
            return box;
        }

        static void ShowDetail(PlayerInfo p)
        {
            FlushLabelCheck();   // the previous player's FM labels vs NFHub's, now that everything about him is in
            ReleaseDetailKeys();
            _detailGen++;
            _detail = p;
            _sdetail = null;
            _detailRef = PersonOf(p);   // 0.10.28 (ADDENDUM B): the page's person as a lasting reference, now (tabs.txt)
            _dNameOk = _dIsPlayer = false;
            _closeAfterOpen = false;
            if (!(_resultsCol is null)) _resultsCol.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
            if (!(_sdetailCol is null)) _sdetailCol.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
            _detailCol.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.Flex);
            TabRowPad();
            // 0.10.28: his numbers now, before anything is drawn and before the starting position is picked (RoleStartPos
            // goes by them too; null: the list's are shown until a later read works)
            _dLive = ReadLive(p);
            _dLiveFor = p;
            _dLiveAt = Time.realtimeSinceStartup;
            _dLiveFailLogged = false;
            _rolePos = RoleStartPos(p);   // 0.10.23: at the list's role position, else (0.10.28) by the numbers shown (StartRoles too: the ring is drawn first)
            UpdateStepper();
            if (!(_dSimBtn is null)) _dSimBtn.style.display = new StyleEnum<DisplayStyle>(SimilarOn ? DisplayStyle.Flex : DisplayStyle.None);   // 0.10.28: the config may change while FM runs
            PaintCompareButtons();   // 0.10.28: "+  Compare" / "Remove from compare" for him
            PaintListButton();       // 1.0.1: "+  Add to list" / "Remove from list"
            _dSwapAll = null;   // the next DetailTick checks once whether p is from the list shown now
            RenderDetail();
            FetchDetailExtras(p);
            StartRoles(p);
            Log.W($"NFHub detail: {p.Name} (index {p.Index}, CA {p.Rec.CA} (live {LiveNum(_dLive?.CA)}), PA {p.Rec.PA} (live {LiveNum(_dLive?.PA)}){LiveExtra(p.Rec, _dLive)})");
        }

        static string LiveNum(int? v) => v.HasValue ? v.Value.ToString() : "not readable";

        /// The log's note when the live attributes / positions differ from the list's ("" when they don't).
        static string LiveExtra(PlayerRecord list, PlayerRecord live)
        {
            if (list == null || live == null) return "";
            int attrs = DiffCount(list.Attrs, live.Attrs);
            bool pos = DiffCount(list.Positions, live.Positions) > 0;
            if (attrs == 0 && !pos) return "";
            return "; live differs: " + (attrs > 0 ? attrs + (attrs == 1 ? " attribute" : " attributes") : "") + (attrs > 0 && pos ? ", " : "") + (pos ? "positions" : "");
        }

        /// The record the page shows for p: the one read live for this very object, else the list's.
        static PlayerRecord Shown(PlayerInfo p) => p != null && _dLive != null && ReferenceEquals(_dLiveFor, p) ? _dLive : p?.Rec;

        /// The page shows other numbers than p's list record (CA, PA, FM's perceived PA, attributes, positions, or FM's
        /// cached best roles / natural role that NFHub's role estimate reads).
        static bool LiveDiffers(PlayerInfo p)
        {
            var s = Shown(p);
            return s != null && p.Rec != null && !ReferenceEquals(s, p.Rec) && !SameNumbers(s, p.Rec);
        }

        /// The same numbers where the page shows them (raw 1-100 attributes: a change of the 1-20 value always moves them),
        /// and the same inputs of NFHub's role estimate (RoleModel reads FM's cached best roles and natural role too).
        static bool SameNumbers(PlayerRecord a, PlayerRecord b) =>
            a.CA == b.CA && a.PA == b.PA && a.PerceivedPA == b.PerceivedPA && DiffCount(a.Attrs, b.Attrs) == 0 && DiffCount(a.Positions, b.Positions) == 0
            && a.BestIp == b.BestIp && a.BestOop == b.BestOop && a.NaturalRole == b.NaturalRole;

        static int DiffCount(byte[] a, byte[] b)
        {
            if (a == null || b == null) return a == b ? 0 : 1;
            int n = Math.Abs(a.Length - b.Length);
            for (int i = 0, m = Math.Min(a.Length, b.Length); i < m; i++) if (a[i] != b[i]) n++;
            return n;
        }

        /// What changed between two readings of him, for the log ("CA 103 -> 104, 2 attributes").
        static string ChangeText(PlayerRecord a, PlayerRecord b)
        {
            var parts = new List<string>();
            if (a.CA != b.CA) parts.Add($"CA {a.CA} -> {b.CA}");
            if (a.PA != b.PA) parts.Add($"PA {a.PA} -> {b.PA}");
            if (a.PerceivedPA != b.PerceivedPA) parts.Add($"FM's perceived PA {a.PerceivedPA} -> {b.PerceivedPA}");
            int attrs = DiffCount(a.Attrs, b.Attrs);
            if (attrs > 0) parts.Add(attrs + (attrs == 1 ? " attribute" : " attributes"));
            if (DiffCount(a.Positions, b.Positions) > 0) parts.Add("positions");
            if (a.BestIp != b.BestIp || a.BestOop != b.BestOop || a.NaturalRole != b.NaturalRole) parts.Add("FM's best / natural role");
            return string.Join(", ", parts);
        }

        /// MemReader.ReadNow for the page: ShowDetail / DetailTick only (main thread, outside FM's binding callbacks: the
        /// reader's buffer is shared with Game.Tick's lookups). Null on any failure: the page shows the list's numbers.
        static PlayerRecord ReadLive(PlayerInfo p)
        {
            try { return MemReader.ReadNow(p); }
            catch (Exception e) { Log.ErrOnce("NFHub detail live read", e); return null; }
        }

        /// From DetailTick, every LiveEvery seconds: his numbers read again; the body is drawn again (it rebuilds the
        /// attribute rows) and NFHub's role estimate worked out again only when a number the page shows changed, or FM's
        /// cached best roles / natural role the estimate reads (SameNumbers). A read that fails keeps what the page shows,
        /// so it can't flip between the live and the list's numbers.
        static void LiveTick(float now)
        {
            try
            {
                var p = _detail;
                if (p == null || now - _dLiveAt < LiveEvery) return;
                _dLiveAt = now;
                var fresh = ReadLive(p);
                if (fresh == null)
                {
                    if (!_dLiveFailLogged && _dLiveLogs++ < 40)
                        Log.W($"NFHub detail: {p.Name} (index {p.Index}) no longer reads as him - the page keeps the numbers it shows");
                    _dLiveFailLogged = true;
                    return;
                }
                var shown = Shown(p);
                bool same = shown != null && SameNumbers(shown, fresh);
                _dLive = fresh;
                _dLiveFor = p;
                if (same) return;
                if (_dLiveLogs++ < 40) Log.W($"NFHub detail: {p.Name} changed while open - {ChangeText(shown, fresh)}");
                RenderDetailBody();
                _calcDone = false;   // and NFHub's role numbers from the new attributes (RolesTick)
            }
            catch (Exception e) { Log.ErrOnce("NFHub detail live tick", e); }
        }

        /// 0.10.28 (the CA fix): NFHub read the player list again while the page was open (Read again, a new month, an
        /// NFHUB button that opened NFHub in a new month): the page moves to his entry in the new list as a tab's page is
        /// shown again (ShowTabPage: the picked pitch dot kept; ShowDetail leaves the body's scroll alone), so the list's
        /// numbers, the CA change and the attribute marks are the new list's. Once per published list; true when shown again.
        static bool SwapStalePage()
        {
            try
            {
                var all = MemReader.All;
                var p = _detail;
                if (p == null || all == null || ReferenceEquals(all, _dSwapAll)) return false;
                _dSwapAll = all;
                var cur = MemReader.ByIndex(p.Index);
                if (ReferenceEquals(cur, p)) return false;
                if (cur == null || !SamePerson(cur.Uid, p.Uid))
                {
                    if (_dSwapLogs++ < 20) Log.W($"NFHub detail: {p.Name} (index {p.Index}) isn't in the list read again - the page keeps the earlier list's entry");
                    return false;
                }
                if (_dSwapLogs++ < 20) Log.W($"NFHub detail: {p.Name} - the list was read again, the page moves to its new entry (list CA {p.Rec?.CA} -> {cur.Rec?.CA})");
                int pos = _rolePos;
                ShowDetail(cur);
                if (pos >= 0 && pos != _rolePos) SelectRolePosition(pos);   // the pitch dot picked on the page
                return true;
            }
            catch (Exception e) { Log.ErrOnce("NFHub detail list swap", e); return false; }
        }

        /// Back to the results from either detail (player or staff).
        static void CloseDetail()
        {
            if (_detail == null && _sdetail == null) return;
            FlushLabelCheck();
            FlushStaffJobDiag();
            ReleaseDetailKeys();
            _detailGen++;
            _detail = null;
            _attrSig = default;   // 0.10.28: no player kept by the page's attribute signature once the page is closed
            _dLive = null;        // 0.10.28: nor his live record
            _dLiveFor = null;
            _dSwapAll = null;
            _sSwapAll = null;     // 1.0.1 (S6): nor the staff list his page was checked against
            _sdetail = null;
            _detailRef = null;   // 0.10.28
            _dNameOk = _dIsPlayer = false;
            _sNameOk = _sIsStaff = false;
            DropFmFace(_faceP);   // 0.10.23: FM's picture of the page's person goes with the page (let go of in the next tick)
            DropFmFace(_faceS);
            _closeAfterOpen = false;
            if (!(_detailCol is null)) _detailCol.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
            if (!(_sdetailCol is null)) _sdetailCol.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
            if (!(_resultsCol is null)) _resultsCol.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.Flex);
            TabRowPad();
        }

        static void ReleaseDetailKeys()
        {
            foreach (var k in _detailKeys) Game.Release(k);
            _detailKeys.Clear();
            ReleaseRoleKeys();
        }

        /// From Hub.Tick (main thread, outside binding callbacks). Returns true when NFHub was closed.
        static bool DetailTick(float now)
        {
            // FM accepted "open profile": get out of the way (not inside the click, where FM may
            // still be working on the request)
            if (_closeAfterOpen) { _closeAfterOpen = false; Close("profile opened"); return true; }
            if (RefusedTick()) return false;   // 1.0.1 (S16): FM named the page's person otherwise: shown again without FM's answers
            if (_sdetail != null) { StaffDetailTick(); return false; }
            if (_detail == null) return false;
            // the memory index was dropped (re-discovery) or switched off (layout check): its numbers can't be trusted.
            // 0.10.28 (T22): the page waits in the tab for the list (HoldShownPage), not lost
            if (MemReader.All == null) { HoldShownPage(); CloseDetail(); return false; }
            // 0.10.28: a new list was published while the page was open: his entry in it (once per list)
            if (SwapStalePage()) return false;
            // FM's person references turned on (or off) since the detail was filled: fill it again
            if (Game.CanMakeReferences != _dRefsAt) { ShowDetail(_detail); return false; }
            LiveTick(now);   // 0.10.28: his numbers read again every LiveEvery seconds, drawn again when they changed
            ClubGoneTick(now);    // 1.0.1 (S11): FM has no club for him: released since the list was read?
            ScoutWordsTick();     // 1.0.1 (S15)
            // the in-game date became known: ages and projections can use the real age now
            if (_dAgeDate != GameDate.Today)
            {
                RenderDetailBody();   // date known or moved on: age and growth
                _calcDone = false;    // 0.10.19: and NFHub's role numbers (on another FM build they wait for FM's date)
            }
            AttrChangesTick();   // 0.10.28: a new list / history, or this list's attribute reading kept: the attribute part again
            if (IsRefused(_detail.Index, _detail.Uid)) RolesRefused();   // 1.0.1 (S16)
            RolesTick(now);   // FM's role ratings: ask, take the answers, draw (outside FM's callbacks)
            return false;
        }

        static bool CanOpenProfile => Plugin.OpenProfileFromHub.Value && _dNameOk && _dIsPlayer && Game.CanMakeReferences;

        static void UpdateNameHint()
        {
            if (_dNameHint is null) return;
            _dNameHint.text = CanOpenProfile && ProfileOpener.SceneAllowsOpen()
                ? "click the name: open the profile in FM (also copies the name)"
                : "click the name to copy it";
        }

        /// Click on the name: copy it, and open the player's FM profile when that is possible
        /// (FM's name for the reference was checked to be this player).
        static void OnNameClicked()
        {
            try
            {
                var p = _detail;
                if (p == null || _closeAfterOpen) return;   // already opening
                bool copied = ProfileOpener.Copy(p.Name);
                if (CanOpenProfile)
                {
                    var tv = Game.MakePersonValue(p.Index);
                    if (ProfileOpener.TryOpen(tv, $"{p.Name} (index {p.Index})", out var why))
                    {
                        _dOpenNote.text = "Opening the profile in FM…";
                        _closeAfterOpen = true;
                        return;
                    }
                    _dOpenNote.text = $"Couldn't open the profile ({why})" + (copied ? " - name copied to the clipboard" : "");
                    return;
                }
                _dOpenNote.text = copied ? $"'{p.Name}' copied to the clipboard" : "Couldn't copy the name";
            }
            catch (Exception e) { Log.Err("NFHub name click", e); }
        }

        // ------------------------------------------------------------ game data (club, nation, value, name check)

        static float _dClubNoneAt = -1f;   // 1.0.1 (S11): when FM said it has no club for the page's player (-1: it hasn't, or named one since)

        /// 1.0.1 (S11): FM's "no club" (an empty text or no value). Inside FM's callback: only noted, ClubGoneTick decides.
        static void NoClubSaid() { if (_dClubNoneAt < 0f) _dClubNoneAt = Time.realtimeSinceStartup; }

        /// 1.0.1 (S11), from DetailTick: FM has no club for a player the list has at one: released since the list was read. FM
        /// may say "no value" first and the club a moment later, so this waits a second, and only a player whose contract is
        /// gone in memory too turns into "Free agent"; else the club from memory stays. A club named later still shows.
        static void ClubGoneTick(float now)
        {
            if (_dClubNoneAt < 0f || now - _dClubNoneAt < 1f) return;
            _dClubNoneAt = -1f;
            var p = _detail;
            if (p == null || p.Club < 0 || !MemReader.ContractGone(p)) return;
            _dClub.text = MemClubName(-1);   // "Free agent"
            _dLoan.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
        }

        static void FetchDetailExtras(PlayerInfo p)
        {
            _dValue.text = "";   // (club and nation are from memory, set in RenderDetailBody)
            HideFacts();
            _dRefsAt = Game.CanMakeReferences;   // DetailTick fills the detail again when this changes
            _dClubNoneAt = p.Club >= 0 && (p.Released || p.EndYear != 0) ? Time.realtimeSinceStartup : -1f;   // 1.0.1 (S11): FM may give no answer at all for "no club": ClubGoneTick looks at his contract in a second
            bool refused = IsRefused(p.Index, p.Uid);   // 1.0.1 (S16)
            var tv = refused ? null : Game.MakePersonValue(p.Index);
            if (tv is null)
            {
                _dValue.text = "–";
                _dOpenNote.text = Game.ReferencesDisabled
                    ? "FM's person references are off for this session (a name check failed) - value not shown (the club is from memory)."
                    : refused ? "FM's name for this player doesn't match - value not shown (the club is from memory)."   // 1.0.1 (S16)
                    : "The value needs FM's person references (not available yet).";
                return;
            }
            int gen = _detailGen;
            bool Live() => gen == _detailGen && ReferenceEquals(_detail, p) && IsOpen;
            void Req(string path, Action<string> set)
            {
                var k = Game.RequestValue(tv, path, s => { if (Live()) set(s); });
                if (k.m_key != 0) _detailKeys.Add(k);
            }
            var memClub = MemReader.ClubById(p.Club);   // 0.10.17: the loan line only while FM's club is still the memory one
            string memShort = memClub == null ? null : Fold(memClub.Short ?? ""), memName = memClub == null ? null : Fold(memClub.Name ?? "");
            var ck = Game.RequestValue(tv, "Club.Name", s =>   // 1.0.1 (S11): not by Req: FM's "no value" counts here too
            {
                if (!Live()) return;
                var fm = Clean(s);
                NoteClubAnswer(p, fm);
                if (fm.Length == 0) { NoClubSaid(); return; }
                _dClubNoneAt = -1f;
                _dClub.text = fm;
                try { string f = Fold(fm); if (memClub == null || (f != memShort && f != memName)) _dLoan.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None); } catch { }
            }, () => { if (Live()) NoClubSaid(); });
            if (ck.m_key != 0) _detailKeys.Add(ck);
            Req("Name", s => CheckName(p, s));
            Req("IsPersonFemale", s => NoteGenderCheck(p.Name, p.Index, p.Female, s));   // the memory bit vs FM (0.10.8)
            for (int i = 0; i < LoanPaths.Length; i++)   // FM's own loan state vs memory (0.10.17: reserve teams aren't loans)
            {
                int k = i;
                var lk = Game.RequestValue(tv, LoanPaths[k], s => { if (Live()) NoteLoanAnswer(p, k, s); }, () => { if (Live()) NoteLoanAnswer(p, k, null); });
                if (lk.m_key != 0) _detailKeys.Add(lk);
            }
            // 0.10.28: also remembered (NoteValue), so Compare shows his value without asking FM again
            var vk = Game.RequestRaw(tv, "TransferValueRange", v =>
            {
                try
                {
                    if (!Live()) return;
                    string t = ValueRead(v, out double num);
                    _dValue.text = Th.G(t);
                    NoteValue(p.Index, num, t);   // raw: Compare applies Th.G when it shows it
                }
                catch (Exception e) { Log.ErrOnce("NFHub detail value", e); }
            });
            if (vk.m_key != 0) _detailKeys.Add(vk);
            // FM's own routing key for person screens: only Player (0) gets the player screen
            Req("PersonReportTypeGroup", s =>
            {
                string t = (s ?? "").Trim();
                _dIsPlayer = t == "0" || t.Equals("Player", StringComparison.OrdinalIgnoreCase);
                if (_reportTypeLogs++ < 5) Log.W($"NFHub detail: {p.Name} report type '{t}' -> {(_dIsPlayer ? "player screen" : "copy only")}");
                UpdateNameHint();
            });
            // newgen? (FM's portraits bind this on every screen): labels only newgens get apply then. Asked before
            // the facts so it is usually known when FM's own personality label arrives for the check.
            Req("Regenerated", s =>
            {
                bool ng = string.Equals((s ?? "").Trim(), "True", StringComparison.OrdinalIgnoreCase) || (s ?? "").Trim() == "1";
                // 0.10.22: FM's answer against memory's newgen bit (PlayerInfo.Newgen): a tally, and every disagreement
                _pageNgChecks++;
                if (ng == p.Newgen) _pageNgAgree++;
                else if (_regenTrueLogs++ < 30)
                    Log.W($"NFHub newgen check (page): {p.Name}: FM Regenerated '{(s ?? "").Trim()}', memory {(p.Newgen ? "newgen" : "not newgen")} (unique id {(uint)p.Uid:N0}, born {p.Rec?.DobYear})");
                if (_regenLogs++ < 3 || _pageNgChecks % 10 == 0)
                    Log.W($"NFHub newgen check (page): {_pageNgAgree} of {_pageNgChecks} pages agree with FM's \"Regenerated\" (last: {p.Name} '{(s ?? "").Trim()}')");
                if (ng != _dNewgen) { _dNewgen = ng; UpdatePersonalityLabels(); }
                try { PaintNewgenTag(); } catch { }   // the page follows FM when it answers
            });
            AskScoutWords(tv, p);   // 1.0.1 (S15): before the facts, which go by the words
            // facts (cells of the header grid): person properties that need no screen context
            foreach (var f in _dFacts)
            {
                var fact = f;
                var fk = Game.RequestRaw(tv, fact.Path, v => { if (Live()) ShowFact(fact, v); });
                if (fk.m_key != 0) _detailKeys.Add(fk);
            }
        }

        /// Hide every FM fact; NFHub's own personality / media handling (from memory) stay, in their colour.
        static void HideFacts()
        {
            foreach (var f in _dFacts)
            {
                f.Value.text = "";
                f.Value.style.color = new StyleColor(Txt);
                f.Cell.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
            }
            _dPersFm = _dMediaFm = false;
            ShowComputed(PersonalityPath, _dPersLabel);
            ShowComputed(MediaPath, _dMediaLabel);
        }

        const string PersonalityPath = "Personality", MediaPath = "MediaHandling";
        static readonly Color Computed = Ui.Hex("#79C0FF");   // NFHub's own label (FM shows "Scouting Required"); FM's profile
        static Color ComputedHub => Th.Lit("#79C0FF");         // the same on NFHub's screens: FM's darker blue on light paper

        static void ShowComputed(string path, string label)
        {
            if (string.IsNullOrEmpty(label)) return;
            var f = _dFacts.FirstOrDefault(x => x.Path == path);
            if (f == null) return;
            f.Value.text = label;
            f.Value.style.color = new StyleColor(ComputedHub);
            f.Cell.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.Flex);
        }

        /// One FM answer for a fact cell (inside FM's callback: no exceptions, no key releases).
        static void ShowFact(Fact f, TypedValue v)
        {
            try
            {
                string type = "";
                try { type = v.DataType?.Name ?? ""; } catch { }
                string raw = "";
                try { raw = Clean(v.AsString()); } catch { }
                string text = FactText(f.Path, raw);
                _factLogs.TryGetValue(f.Path, out int n);
                if (n < 3)
                {
                    _factLogs[f.Path] = n + 1;
                    Log.W($"NFHub fact {f.Path}: {type} '{raw}' -> '{text}'");
                }
                // personality / media handling: FM's own label wins when FM knows it (it is the truth, and it checks
                // NFHub's rules); when FM says "Scouting Required", NFHub's label from memory stays
                if (f.Path == PersonalityPath || f.Path == MediaPath)
                {
                    bool pers = f.Path == PersonalityPath;
                    string mine = pers ? _dPersLabel : _dMediaLabel;
                    bool unknown = text.Length == 0 || text.Equals("Scouting Required", StringComparison.OrdinalIgnoreCase)
                        || _ptScoutWords.Contains(text);   // 1.0.1 (S15): in FM's language, once its playing time record told the words
                    if (!unknown) { if (pers) _dPersFmText = text; else _dMediaFmText = text; }   // compared when the detail closes
                    if (unknown && !string.IsNullOrEmpty(mine)) return;   // keep NFHub's
                    if (pers) _dPersFm = !unknown; else _dMediaFm = !unknown;
                    f.Value.style.color = new StyleColor(Txt);
                }
                if (f.Path == ContractEndPath) NoteContractCheck(raw);
                if (f.Path == TransferStatusPath || f.Path == LoanStatusPath)
                {
                    NoteListingCheck(raw, f.Path == TransferStatusPath ? 0 : 1);
                    if (raw.Trim().Equals("Not set", StringComparison.OrdinalIgnoreCase)) text = "";
                }
                f.Value.text = text;
                f.Cell.style.display = new StyleEnum<DisplayStyle>(text.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None);
            }
            catch (Exception e) { Log.ErrOnce("NFHub fact " + f.Path, e); }
        }

        static int _dScoutSeen;   // 1.0.1 (S15): how many of FM's "Scouting Required" words the page's labels were looked at with

        /// 1.0.1 (S15), from DetailTick: NFHub has just learned FM's "Scouting Required" in the language FM runs in: a cell that
        /// took those words for FM's own label shows NFHub's again (and they aren't counted as a label of FM's).
        static void ScoutWordsTick()
        {
            if (_ptScoutWords.Count == _dScoutSeen) return;
            _dScoutSeen = _ptScoutWords.Count;
            if (_dPersFmText != null && _ptScoutWords.Contains(_dPersFmText)) { _dPersFmText = null; _dPersFm = false; ShowComputed(PersonalityPath, _dPersLabel); }
            if (_dMediaFmText != null && _ptScoutWords.Contains(_dMediaFmText)) { _dMediaFmText = null; _dMediaFm = false; ShowComputed(MediaPath, _dMediaLabel); }
        }

        // FM's FullContract is a reference (FM.UI.ContractReference), not a record: its parts are asked as
        // child paths, the way FM's own screens bind them (diag/values_probe: EndDateDescription = "6/30/2030"
        // or "N/A"; Wage is a record whose DisplayValue is FM's formatted text, e.g. "$17.51M p/a", in the
        // player's currency setting).
        const string ContractEndPath = "FullContract.EndDateDescription", WagePath = "FullContract.Wage.DisplayValue";
        /// FM's listings ("Listed" / "Not set"): the transfer listing (TransferStatusDetails, 0.9.22) and the loan
        /// listing (LoanStatusDetails), kept apart by FM like the two flags in memory. The loan status can also be
        /// "Unavailable" (not available for loan, set by FM for key players: no listing; Bobb, Berge, Helland, Ajer on 9 Dec).
        const string TransferStatusPath = "TransferStatusDetails.TransferStatusDescription.Text";
        const string LoanStatusPath = "LoanStatusDetails.TransferStatusDescription.Text";

        static readonly HashSet<int>[] _listChecked = { new HashSet<int>(), new HashSet<int>() };   // 0 transfer, 1 loan
        static readonly int[] _listChecks = new int[2], _listAgree = new int[2], _listLogs = new int[2];
        static readonly HashSet<string> _listUnknown = new();   // "kind|text" of status texts NFHub doesn't know, logged once

        /// FM's status text: listed (true), not listed (false), or a text NFHub doesn't know (null: another language or a
        /// status not seen yet - not counted). 0.10.19: "Unavailable" was counted as listed.
        static bool? ListedText(string t)
        {
            if (t.Length == 0) return null;
            if (t.StartsWith("Not", StringComparison.OrdinalIgnoreCase) || t.StartsWith("Un", StringComparison.OrdinalIgnoreCase)) return false;   // Not set, Not for Sale, Unavailable
            if (t.IndexOf("listed", StringComparison.OrdinalIgnoreCase) >= 0) return true;   // Listed, Transfer Listed, Listed for Loan
            return null;
        }

        /// FM's transfer (kind 0) or loan (kind 1) listing for the open player against the contract flags read from
        /// memory (PlayerInfo.Listed): logged once per player, with a tally. Inside FM's callback: logging only, no exceptions.
        static void NoteListingCheck(string raw, int kind)
        {
            try
            {
                var p = _detail;
                string t = (raw ?? "").Trim();
                if (p == null || t.Length == 0 || !_listChecked[kind].Add(p.Index)) return;
                byte bit = kind == 0 ? PlayerInfo.ListedTransfer : PlayerInfo.ListedLoan;
                string what = kind == 0 ? "transfer" : "loan";
                bool mem = (p.Listed & bit) != 0;
                bool? fmL = ListedText(t);
                if (fmL == null)
                {
                    if (_listUnknown.Add(kind + "|" + t))
                        Log.W($"NFHub {what}-list check: {p.Name}: FM '{t}' - a status text NFHub doesn't know, not counted (memory {(mem ? "listed" : "not listed")})");
                    return;
                }
                bool fm = fmL.Value;
                _listChecks[kind]++;
                if (fm == mem) _listAgree[kind]++;
                else if (_listLogs[kind]++ < 20) Log.W($"NFHub {what}-list check: {p.Name}: FM '{t}', memory {(mem ? "listed" : "not listed")}");
                if (_listChecks[kind] <= 3 || _listChecks[kind] % 10 == 0)
                    Log.W($"NFHub {what}-list check: {_listAgree[kind]} of {_listChecks[kind]} agree with FM (last: {p.Name} '{t}')");
            }
            catch (Exception e) { Log.ErrOnce("NFHub listing check", e); }
        }

        /// FM's own loan state (0.10.17), asked for every player detail. IsLoanIn gave not one answer for 10 players on
        /// 9 Dec 2026 (it answers "no value" without a club context, which Req drops), so the context-free person
        /// properties are asked too: LoanClub.Name (no value = not on loan) against OnLoan, IsAwayFromContractClub
        /// against Club != ContractClub, ContractClub.Name against the memory contract club. IsLoanIn stays, against
        /// OnLoan, in case it answers. Each path's first distinct answers are logged raw, "no value" included.
        static readonly string[] LoanPaths = { "LoanClub.Name", "IsAwayFromContractClub", "ContractClub.Name", "IsLoanIn" };
        static readonly string[] LoanCheckNames = { "loan", "away-from-contract-club", "contract-club", "IsLoanIn" };
        static readonly Dictionary<(int, int), bool> _loanFm = new();          // (path, player) -> FM's final answer agreed
        static readonly HashSet<(int, string, int)> _loanRawSeen = new();       // (path, FM's answer or null = no value, memory state) logged raw
        static readonly int[] _loanRaw = new int[4], _loanLogs = new int[4], _loanCount = new int[4];
        static PlayerInfo _loanP;                                                // the player the answers below are for
        static readonly (bool? fm, bool want, string said, string mem)[] _loanNow = new (bool?, bool, string, string)[4];

        static bool? FmBool(string t) =>
            t == null ? (bool?)null : t.Equals("True", StringComparison.OrdinalIgnoreCase) || t == "1" ? true
            : t.Equals("False", StringComparison.OrdinalIgnoreCase) || t == "0" ? false : (bool?)null;

        /// FM's "no club" answers: no value, empty, a dash, "N/A".
        static bool NoClubText(string t) => NoJob(t) || t.Equals("N/A", StringComparison.OrdinalIgnoreCase);

        /// One FM answer for loan path k of the open player (raw null: FM answered "no value"). Only recorded here: FM
        /// may answer "no value" first and the value a frame later, so the latest answer is judged when the detail is
        /// left (FlushLoanCheck). Raw answers are logged at once, each distinct (answer, memory state) once per path.
        /// Inside FM's callback: no exceptions, no key releases.
        static void NoteLoanAnswer(PlayerInfo p, int k, string raw)
        {
            try
            {
                string t = raw == null ? null : Clean(raw).Trim();   // club names carry FM's link data (Club.Name too)
                var c = MemReader.ClubById(p.Club);
                var cc = MemReader.ClubById(p.ContractClub);
                bool loan = OnLoan(p), away = p.Club >= 0 && p.ContractClub >= 0 && p.Club != p.ContractClub;
                int state = loan ? 2 : away ? 1 : 0;
                string said = t == null ? "no value" : $"'{t}'";
                string mem = $"memory {(loan ? "on loan" : away ? "at its own reserve team" : "not on loan")} " +
                             $"(plays for {c?.Short ?? "no club"}; contract with {cc?.Short ?? "no club"})";
                if (_loanRaw[k] < 8 && _loanRawSeen.Add((k, t, state)))
                {
                    _loanRaw[k]++;
                    Log.W($"NFHub loan answer {LoanPaths[k]}: {p.Name} {said}, {mem}");
                }
                bool? fm;
                bool want;
                switch (k)
                {
                    case 0: fm = !NoClubText(t); want = loan; break;   // a loan club = on loan
                    case 1: fm = FmBool(t); want = away; break;
                    case 2:
                        fm = NoClubText(t) ? cc == null : cc != null && (Fold(t) == Fold(cc.Short ?? "") || Fold(t) == Fold(cc.Name ?? ""));
                        want = true;
                        break;
                    default: fm = FmBool(t); want = loan; break;
                }
                if (!ReferenceEquals(_loanP, p)) { _loanP = p; for (int i = 0; i < _loanNow.Length; i++) _loanNow[i] = default; }
                _loanNow[k] = (fm, want, said, mem);   // an answer that isn't True/False (fm null) clears an earlier one
            }
            catch (Exception e) { Log.ErrOnce("NFHub loan check", e); }
        }

        /// The left player's final loan answers against memory (called from FlushLabelCheck: main thread, outside FM's
        /// callbacks). A mismatch is logged when it is new for that player and path, or when he agreed before; the
        /// tally counts each player once per path.
        static void FlushLoanCheck()
        {
            try
            {
                var p = _loanP;
                _loanP = null;
                if (p == null) return;
                for (int k = 0; k < _loanNow.Length; k++)
                {
                    var a = _loanNow[k];
                    _loanNow[k] = default;
                    if (a.fm == null) continue;
                    var key = (k, p.Index);
                    bool had = _loanFm.TryGetValue(key, out bool prev), same = a.fm.Value == a.want;
                    _loanFm[key] = same;
                    if (!same && (!had || prev) && _loanLogs[k] < 20)
                    {
                        _loanLogs[k]++;
                        Log.W($"NFHub {LoanCheckNames[k]} check: {p.Name}: FM {a.said}, {a.mem}");
                    }
                    if (had) continue;
                    int n = ++_loanCount[k];
                    if (n <= 3 || n % 10 == 0)
                        Log.W($"NFHub {LoanCheckNames[k]} check: {_loanFm.Count(x => x.Key.Item1 == k && x.Value)} of {n} agree with FM (last: {p.Name} {a.said})");
                }
            }
            catch (Exception e) { Log.ErrOnce("NFHub loan check flush", e); }
        }

        /// Plain text for a fact, or "" when FM's answer isn't something to show (an object name, "-", "N/A"...).
        /// Height and squad number come as FM numbers (DynamicNumber), e.g. "196".
        static string FactText(string path, string raw)
        {
            string t = (raw ?? "").Trim();
            if (t.Length == 0 || t == "-" || t == "–" || t.Equals("N/A", StringComparison.OrdinalIgnoreCase) ||
                t.StartsWith("SI.") || t.StartsWith("FM.") || t.StartsWith("Il2Cpp") || t.Contains("Bindable")) return "";
            bool num = double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out double d);
            if (path == "Height" && num && d >= 1.2 && d <= 2.3) d *= 100;   // metres
            if (path == "Height")
            {
                if (!num) return t;
                if (d < 120 || d > 230) return "";
                int inches = (int)Math.Round(d / 2.54);   // both units: FM shows feet and inches or cm, by setting
                return $"{Math.Round(d)} cm  ({inches / 12}'{inches % 12}\")";
            }
            if (path == "SquadNumberBlankIfInvalid") return num && d >= 1 && d < 100 ? "#" + Math.Round(d) : "";
            if (num && path != "InternationalSeniorCapsAndGoalsString") return "";   // a code where text was expected
            if (path == ContractEndPath) return "until " + t;
            return t.Length > 60 ? t.Substring(0, 60) + "…" : t;
        }

        // ------------------------------------------------------------ personality (Personality.cs)

        static byte[] _dPers;                        // the 8 personality attributes from memory, or null
        static string _dPersLabel, _dMediaLabel;     // NFHub's labels from them (null: not worked out)
        static bool _dNewgen;                        // newgen: memory's bit, then FM's "Regenerated" (newgen-only labels apply)
        static Label _dNg;                           // the NEWGEN stamp after the name (0.10.22)
        static int _pageNgChecks, _pageNgAgree;      // pages where FM's "Regenerated" agreed with memory's newgen bit

        /// The NEWGEN stamp shows what the page knows now (memory first, FM's answer when it comes).
        static void PaintNewgenTag()
        {
            if (_dNg is null) return;
            _dNg.style.display = new StyleEnum<DisplayStyle>(_dNewgen ? DisplayStyle.Flex : DisplayStyle.None);
        }
        static bool _dPersFm, _dMediaFm;             // the cell shows FM's own label (not NFHub's)
        static string _dPersFmText, _dMediaFmText;   // FM's own labels for the open player (null: FM doesn't know them)
        static readonly HashSet<string> _labelChecked = new();
        static int _labelChecks, _labelAgree, _labelLogs, _regenLogs, _regenTrueLogs, _mediaSampleLogs;
        static readonly int[] _labelChecksBy = new int[2], _labelAgreeBy = new int[2];   // 0 personality, 1 media handling (0.10.19)

        /// When a player detail is left: compare FM's labels with NFHub's (by then FM's "Regenerated", the age and the
        /// name check are as final as they get). Main thread, outside FM's callbacks.
        static void FlushLabelCheck()
        {
            try
            {
                if (_detail != null)   // (a failed name check cleared FM's labels: they were someone else's)
                {
                    if (_dPersFmText != null) NoteLabelCheck(PersonalityPath, _dPersFmText, _dPersLabel);
                    if (_dMediaFmText != null) NoteLabelCheck(MediaPath, _dMediaFmText, _dMediaLabel);
                }
            }
            catch (Exception e) { Log.ErrOnce("NFHub label check", e); }
            _dPersFmText = _dMediaFmText = null;
            FlushLoanCheck();   // FM's loan answers for the same player (0.10.17)
        }

        static readonly HashSet<int> _contractChecked = new();
        static int _contractChecks, _contractAgree, _contractLogs;

        /// FM's contract end for the open player (FullContract.EndDateDescription, in the user's date format, or
        /// "N/A") against the one read from memory (MemReader.ReadContract): logged, once per player, with a tally.
        /// Inside FM's callback: logging only, no exceptions.
        static void NoteContractCheck(string raw)
        {
            try
            {
                var p = _detail;
                if (p == null || string.IsNullOrWhiteSpace(raw) || !_contractChecked.Add(p.Index)) return;
                var end = ContractEnd(p);
                // the numbers in FM's text: a 4-digit year, and day + month in the user's order ("6/30/2030", "30.06.2030")
                var nums = new List<int>();
                int cur = -1;
                foreach (char ch in raw + " ")
                {
                    if (ch >= '0' && ch <= '9') cur = (cur < 0 ? 0 : cur * 10) + (ch - '0');
                    else if (cur >= 0) { nums.Add(cur); cur = -1; }
                }
                bool same;
                if (nums.Count == 0) same = p.EndYear <= 0;   // "N/A": a contract without an end date (or a free agent's none)
                else
                {
                    int year = nums.FirstOrDefault(n => n >= 1900);
                    var dm = nums.Where(n => n < 1900).ToList();
                    same = end.HasValue && year == end.Value.Year &&
                           (dm.Count == 2 ? (dm[0] == end.Value.Month && dm[1] == end.Value.Day) || (dm[0] == end.Value.Day && dm[1] == end.Value.Month)
                            : dm.Count == 1 && dm[0] == end.Value.Day);   // month as a word
                }
                _contractChecks++;
                if (same) _contractAgree++;
                if (!same && _contractLogs < 20)
                {
                    _contractLogs++;
                    string mem = end.HasValue ? end.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : p.EndYear < 0 ? "no end date" : "no contract";
                    Log.W($"NFHub contract check: {p.Name}: FM '{raw}', memory {mem}");
                }
                if (_contractChecks <= 3 || _contractChecks % 10 == 0)
                    Log.W($"NFHub contract check: {_contractAgree} of {_contractChecks} contract end dates agree with FM");
            }
            catch (Exception e) { Log.ErrOnce("NFHub contract check", e); }
        }

        /// Another save: the label check counts again.
        static void ResetLabelCheck()
        {
            _contractChecked.Clear();
            _contractChecks = _contractAgree = _contractLogs = 0;
            _loanFm.Clear();
            _loanRawSeen.Clear();
            for (int k = 0; k < _loanRaw.Length; k++) { _loanRaw[k] = _loanLogs[k] = _loanCount[k] = 0; _loanNow[k] = default; }
            _loanP = null;
            for (int k = 0; k < 2; k++) { _listChecked[k].Clear(); _listChecks[k] = _listAgree[k] = _listLogs[k] = 0; }
            _listUnknown.Clear();
            _listLabelChecked.Clear();
            _listLabelChecks = _listLabelAgree = _listLabelLogs = 0;
            _labelChecked.Clear();
            _labelChecks = _labelAgree = _labelLogs = _mediaSampleLogs = 0;
            for (int k = 0; k < 2; k++) _labelChecksBy[k] = _labelAgreeBy[k] = 0;
            _listMediaChecked.Clear();
            _listMediaChecks = _listMediaAgree = _listMediaLogs = _listMediaSamples = 0;
            _dPersFmText = _dMediaFmText = null;
            _pageNgChecks = _pageNgAgree = _regenLogs = _regenTrueLogs = 0;   // 0.10.22: the page's newgen tally
            _refusedIdx = -1;   // 1.0.1 (S16): the refused person belongs to the old save
            _refusedTodo = false;
        }

        // 0.10.28: the values the page shows (live, Shown), as the hidden line beside the label
        static int PersDet(PlayerInfo p) => MemReader.Display(Shown(p).Attrs[MemReader.AttrIndex["Determination"]]);
        static int PersLead(PlayerInfo p) => MemReader.Display(Shown(p).Attrs[MemReader.AttrIndex["Leadership"]]);

        /// NFHub's labels for the open player (age, newgen and the memory values as known now), into the
        /// personality / media cells unless they show FM's own label.
        static void UpdatePersonalityLabels()
        {
            var p = _detail;
            if (p == null) return;
            _dPersLabel = _dPers == null ? null : Personality.Label(_dPers, PersDet(p), PersLead(p), GameDate.AgeOf(p.Rec), _dNewgen);
            _dMediaLabel = _dPers == null ? null : Personality.Media(_dPers);
            if (!_dPersFm) ShowComputed(PersonalityPath, _dPersLabel);
            if (!_dMediaFm) ShowComputed(MediaPath, _dMediaLabel);
        }

        /// FM knows this player's label: compare it with NFHub's (counts in capa.log; the rules can be tuned from it).
        /// Inside FM's callback: no exceptions, logging only.
        static void NoteLabelCheck(string path, string fm, string mine)
        {
            var p = _detail;
            if (p == null || string.IsNullOrEmpty(mine) || !_labelChecked.Add(path + "|" + p.Index)) return;
            bool same = Personality.SameLabel(fm, mine);
            int k = path == MediaPath ? 1 : 0;   // 0.10.19: personality and media handling counted apart
            _labelChecks++; _labelChecksBy[k]++;
            if (same) { _labelAgree++; _labelAgreeBy[k]++; }
            // mismatches, and (0.10.19) the first media-handling agreements: the media rules are tuned from both (the
            // hits' values are logged only here)
            if ((!same && _labelLogs < 40) || (same && k == 1 && _mediaSampleLogs < 40))
            {
                if (same) _mediaSampleLogs++; else _labelLogs++;
                var age = GameDate.AgeOf(p.Rec);
                Log.W($"NFHub {path.ToLowerInvariant()} {(same ? "sample" : "check")}: {p.Name}: FM '{fm}'{(same ? " = NFHub" : $", NFHub '{mine}'")} " +
                      $"({Personality.Describe(_dPers, PersDet(p), PersLead(p))}, age {(age.HasValue ? age.Value.ToString() : "?")}, newgen {_dNewgen})");
            }
            if (_labelChecks % 10 == 0 || _labelChecks <= 3)
                Log.W($"NFHub label check: {_labelAgree} of {_labelChecks} FM labels agree with NFHub's (personality {_labelAgreeBy[0]}/{_labelChecksBy[0]}, media handling {_labelAgreeBy[1]}/{_labelChecksBy[1]})");
        }

        // ------------------------------------------------------------ one person FM names otherwise (1.0.1, S16)
        //
        // One name that didn't match switched FM's person references off for everyone until FM was started again. Once the
        // reference self-test has passed the rule itself works, so one such name is this one entry (somebody else has the index
        // since the list was read, or FM answered with an empty name): only his FM answers go. Nothing more is asked for his
        // index and what was kept from it is dropped; the page shows memory's numbers. The fail-safe against another person's
        // data stays: a second person who doesn't match, or a mismatch before the self-test passed, switches everything off.

        static int _refusedIdx = -1, _refusedUid;   // the one person refused in this save (index, unique id); -1: nobody
        static bool _refusedTodo;                   // the part that can't be done inside FM's callback waits for RefusedTick

        static bool IsRefused(int index, int uid) => _refusedIdx >= 0 && index == _refusedIdx && uid == _refusedUid;

        /// No reference is made for this index (Game.MakePersonValue asks): the refused person's page is open, or the list read
        /// now still has him there. Somebody else at the index in a later list is asked about as usual.
        internal static bool ReferenceRefused(int index)
        {
            if (_refusedIdx < 0 || index != _refusedIdx) return false;
            if ((_detail != null && IsRefused(_detail.Index, _detail.Uid)) || (_sdetail != null && IsRefused(_sdetail.Index, _sdetail.Uid))) return true;
            int? uid = MemReader.ByIndex(index)?.Uid ?? MemReader.StaffByIndex(index)?.Uid;
            return !uid.HasValue || uid.Value == _refusedUid;
        }

        /// From CheckName / CheckStaffName (inside FM's callback: plain fields only, nothing is released).
        static void NameMismatch(int index, int uid, string why)
        {
            if (!_selfTestOk) { Game.DisableReferences(why); return; }   // the rule is wrong: the list stops using it too
            if (_refusedIdx >= 0 && !IsRefused(index, uid)) { Game.DisableReferences(why + " (a second person)"); return; }
            if (_refusedIdx < 0) Log.W($"NFHub: {why} (index {index}) - the reference self-test passed, so only this person's FM answers are dropped");
            _refusedIdx = index;
            _refusedUid = uid;
            _refusedTodo = true;
            DropRefusedAnswers();
        }

        /// What was kept from FM's answers for the refused index, which may be somebody else's: his value ("" = none known, so
        /// a VALUE sort doesn't wait for him), playing time and job. Dictionaries only: also inside FM's callback.
        static void DropRefusedAnswers()
        {
            int i = _refusedIdx;
            NoteValue(i, -1, "");
            _valueRetry.Remove(i);
            _ptOf.Remove(i);
            _ptSortOf.Remove(i);
            _ptPending.RemoveAll(x => x.index == i);
            _ptAskedIdx.Add(i);
            _jobOf.Remove(i);
            _boardRetry.Remove(i);
            _isBoard[i] = false;   // looked at: the board check goes on with the next person
        }

        /// From DetailTick (every frame while NFHub is open, outside FM's callbacks): the rest of a refusal, once. True: the
        /// page was shown again, without FM's answers.
        static bool RefusedTick()
        {
            if (_refusedIdx < 0) return false;
            try
            {
                int i = _refusedIdx;
                if (!_refusedTodo)
                {
                    // a new in-game date clears what was kept: without these two the VALUE sort and the board check would wait for him
                    if ((!_valueOf.ContainsKey(i) || !_isBoard.ContainsKey(i)) && ReferenceRefused(i)) DropRefusedAnswers();
                    return false;
                }
                _refusedTodo = false;
                if (_valueAsks.TryGetValue(i, out var va)) { _valueAsks.Remove(i); Game.Release(va.Key); }
                if (_boardAsks.TryGetValue(i, out var ba)) { _boardAsks.Remove(i); foreach (var k in ba.Keys) Game.Release(k); }
                DropRefusedAnswers();   // again: an answer may have come in since
                if (_ownSamples.RemoveAll(x => x.Player == i) > 0)   // FM's role numbers for him don't check NFHub's any more
                {
                    _ownSeen.RemoveWhere(x => x.player == i);
                    EvaluateOwn();
                }
                _autoDirty = true;   // the rows again: his may show FM's answers
                if (_detail != null && IsRefused(_detail.Index, _detail.Uid)) { ShowDetail(_detail); return true; }
                if (_sdetail != null && IsRefused(_sdetail.Index, _sdetail.Uid)) { ShowStaffDetail(_sdetail); return true; }
            }
            catch (Exception e) { Log.ErrOnce("NFHub refused person", e); }
            return false;
        }

        /// FM's picture off the page at once, the initials back (plain fields and styles: inside FM's callback). The clone is
        /// let go of when the page is shown again (SetPhoto).
        static void HideFmFace(FmFace f)
        {
            if (!f.Want) return;
            f.Shown = false;
            ApplyFaceShown(f);
        }

        /// The refused player's page asks FM for no role ratings: NFHub's own numbers show, as when FM gives none.
        static void RolesRefused()
        {
            if (_rolesTimedOut && _roleSides[0].Asked) return;
            _rolesTimedOut = true;
            foreach (var s in _roleSides) { s.Asked = true; s.Dirty = true; }
        }

        /// FM's name for the reference must be this player (the same check as the reference
        /// self-test); otherwise club / nation / value belong to someone else. The name itself is
        /// only compared, never displayed (it is FM link text - see the class comment).
        static void CheckName(PlayerInfo p, string raw)
        {
            string got = Fold(Clean(raw));
            string expect = ExpectedName(p);
            bool same = got.Length > 0 && expect.Length > 0 && (got.Contains(expect) || Fold(p.Search ?? "").Contains(got));
            if (!same)
            {
                // the reference names someone else: everything it gave (club, nation, value) is that
                // other person's. Drop it, now and for later answers (keys are released on close).
                Log.W($"NFHub detail: FM names index {p.Index} '{Clean(raw)}', memory says '{p.Name}' - reference data not shown");
                _detailGen++;
                _dClub.text = MemClubName(p.Club);   // FM's answer may have been someone else's
                _dValue.text = "–";
                _dNewgen = p.Newgen;   // FM's "Regenerated" may have been the other person's too: back to memory (0.10.22)
                PaintNewgenTag();
                _dPersFmText = _dMediaFmText = null;
                _loanP = null;   // the loan answers too (0.10.17)
                HideFacts();   // they were the other person's too
                UpdatePersonalityLabels();
                _dOpenNote.text = "FM's name for this player doesn't match - value not shown (the club is from memory).";
                // 1.0.1 (S16): also when his name matched a moment ago: the profile isn't opened, FM's picture goes
                _dClubNoneAt = -1f;
                _dNameOk = _dIsPlayer = false;
                UpdateNameHint();
                HideFmFace(_faceP);
                if (expect.Length > 0) NameMismatch(p.Index, p.Uid, "detail name mismatch");   // 1.0.1 (S16): was: references off for everyone
                return;
            }
            // opening a profile needs more than "same surname": FM's name must be the shown name,
            // the common name, or contain both the first and the last name
            string full = Fold(p.Name ?? ""), first = Fold(p.First ?? ""), last = Fold(p.Last ?? ""), common = Fold(p.Common ?? "");
            _dNameOk = got == full || (common.Length > 0 && got == common) ||
                       (first.Length > 0 && last.Length > 0 && got.Contains(first) && got.Contains(last));
            if (!_dNameOk) Log.W($"NFHub detail: FM's name '{Clean(raw)}' only loosely matches '{p.Name}' - name copy only");
            UpdateNameHint();
        }

        // ------------------------------------------------------------ render

        static void RenderDetail()
        {
            var p = _detail;
            if (p == null) return;
            var r = p.Rec;
            _dName.text = string.IsNullOrEmpty(p.Name) ? "#" + p.Index : p.Name;
            _dClub.text = MemClubName(p.Club);   // memory; FM's answer replaces it if it differs (once per open: a body re-render must not undo that)
            var loanFrom = LoanFrom(p);   // 0.10.17
            _dLoan.text = loanFrom == null ? "" : "on loan from " + loanFrom;
            _dLoan.style.display = new StyleEnum<DisplayStyle>(loanFrom == null ? DisplayStyle.None : DisplayStyle.Flex);
            _dOpenNote.text = "";
            UpdateNameHint();
            // photo from the facepack (by the unique id in memory); initials when there is none
            SetPhoto(_dPhoto, _dInitials, _dPhotoNote, p.Uid, p.Name, p.Index, _faceP);   // 0.10.23: FM's own picture when the pack has none
            // personality attributes from memory (person +0x70); the labels are worked out in RenderDetailBody (they need the age)
            _dPers = Personality.Read(p.Ptr, p.Uid);
            _dNewgen = p.Newgen;   // 0.10.22: memory's newgen bit until FM answers "Regenerated"
            PaintNewgenTag();
            _dPersFm = _dMediaFm = false;
            RenderDetailBody();
        }

        /// The memory club as FM names it in its own lists ("Man City"), or "Free agent".
        static string MemClubName(int club)
        {
            var c = MemReader.ClubById(club);
            if (c == null) return "Free agent";
            return string.IsNullOrEmpty(c.Short) ? c.Name ?? "" : c.Short;
        }

        static string Initials(string fullName)
        {
            var words = (fullName ?? "").Split(new[] { ' ', '-' }, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0) return "?";
            string s = words[0].Substring(0, 1);
            if (words.Length > 1) s += words[words.Length - 1].Substring(0, 1);
            return s.ToUpperInvariant();
        }

        /// Everything except the name and the Open profile button (re-run when the in-game date arrives, and when what the
        /// attribute changes are drawn from changes: AttrChangesTick, HubRisers.cs).
        static void RenderDetailBody()
        {
            var p = _detail;
            if (p == null) return;
            var r = Shown(p);   // 0.10.28: his numbers read live (MemReader.ReadNow), else the list's
            _attrSig = AttrSigNow(p);   // 0.10.28: first, so a failure below can't make AttrChangesTick draw again every frame
            UpdatePersonalityLabels();   // the age (23+ labels) may have just become known

            // 0.10.28: attribute changes since NFHub's attribute reading of this save (HubRisers.cs): marks while Changes
            // is on and this page can show them. Each attribute the page shows is counted once for the note.
            var ah = MemReader.Hist;
            bool chgOn = _attrChg, marks = chgOn && AttrMarks(ah, p);
            int up = 0, down = 0, same = 0;
            var counted = new bool[History.AttrN];
            int Change(int k)
            {
                if (!marks) return PlayerInfo.NoChg;
                int d = AttrChangeShown(ah, p, r, k);   // the shown value's change (History.AttrChange reads the list's)
                if (d != PlayerInfo.NoChg && (uint)k < (uint)counted.Length && !counted[k])
                {
                    counted[k] = true;
                    if (d > 0) up++; else if (d < 0) down++; else same++;
                }
                return d;
            }
            string Mark(string key) => marks ? AttrMarkParen(Change(MemReader.AttrIndex[key])) : "";   // " (+1)" in the feet and the hidden line

            // age, birth date, positions, feet
            var age = GameDate.AgeOf(r);
            _dAgeDate = GameDate.Today;   // "date at render": a missing birth date must not re-render every frame
            string born = "";
            if (r.DobYear > 1900 && r.DobDay > 0)
                born = new DateTime(r.DobYear, 1, 1).AddDays(r.DobDay - 1).ToString("d MMM yyyy", CultureInfo.InvariantCulture);
            int Attr(string k) => MemReader.Display(r.Attrs[MemReader.AttrIndex[k]]);
            byte lRaw = r.Attrs[MemReader.AttrIndex["LeftFoot"]], rRaw = r.Attrs[MemReader.AttrIndex["RightFoot"]];
            int lf = MemReader.Display(lRaw), rf = MemReader.Display(rRaw);
            // decided on the exact 1-100 values (the 1-20 ones are rounded)
            string foot = (lf >= 15 && rf >= 15) || lRaw == rRaw ? "Either foot" : lRaw > rRaw ? "Left foot" : "Right foot";
            var parts = new List<string>();
            parts.Add(age.HasValue ? $"Age {age.Value}" : "Age ?");
            if (born.Length > 0) parts.Add($"born {born}");
            parts.Add($"{foot} (L {lf}{Mark("LeftFoot")} · R {rf}{Mark("RightFoot")})");
            _dSub.text = string.Join("   ·   ", parts);
            _dNation.text = MemReader.NationById(p.Nation)?.Name ?? "–";   // from memory

            // ability tiles
            Tile(_dCa, r.CA);
            PaintDetailChange(p, r.CA);   // 0.10.28: "+6 since Jul 2027" beside CA
            Tile(_dPa, r.PA);
            PaintListNote(p, r);   // 0.10.28: "list 103 · read 7 Aug" while the list still has other numbers
            // growth: none from FM's "done growing" age (Model.GrowthEndAge), else PA - CA
            bool past = Model.PastGrowth(age);
            int g = Model.GrowthRoom(r.CA, r.PA, age);
            _dGrowth.text = past ? "none" : g > 0 ? "+" + g : "0";
            _dGrowth.style.color = new StyleColor(past ? Dim : g >= 20 ? Th.Hex("#4CD68A") : g > 0 ? Th.Hex("#A8DE6E") : Dim);
            _dEstimate.text = r.PerceivedPA > 0 ? r.PerceivedPA.ToString() : "–";
            _dEstimate.style.color = new StyleColor(Dim);

            // positions on the pitch: a numbered dot for 10+, a faint dot for the rest; the best ones ringed
            int bestV = r.Positions.Max();
            bool rolesOn = Plugin.HubRoleRatings.Value;
            for (int i = 0; i < 15; i++)
            {
                var dot = _dDots[i];
                if (dot is null) continue;
                int v = r.Positions[i];
                bool shown = v >= 10;
                float size = shown ? DotSize : 10f;
                dot.text = shown ? v.ToString() : "";
                var ds = dot.style;
                ds.width = new StyleLength(size);
                ds.height = new StyleLength(size);
                ds.left = new StyleLength(PitchX[i] * PitchW - size / 2f);
                ds.top = new StyleLength(PitchY[i] * PitchH - size / 2f);
                bool picked = rolesOn && i == _rolePos;
                Ui.Box(dot, shown ? PosColor(v) : Th.Hex("#FFFFFF", 0.16f), size / 2f,
                       picked ? Th.Hex("#F5C542") : v == bestV && shown ? Th.Hex("#FFFFFF") : Color.clear, (picked || v == bestV) && shown ? 2f : 0f);
                var hit = _dDotHits[i];   // click: the roles of that position
                if (!(hit is null)) hit.style.display = new StyleEnum<DisplayStyle>(rolesOn && shown && PosMask[i] != 0 ? DisplayStyle.Flex : DisplayStyle.None);
            }
            var top = Enumerable.Range(0, 15).Where(i => r.Positions[i] >= 15).OrderByDescending(i => r.Positions[i]).ToList();
            if (top.Count == 0) top = Enumerable.Range(0, 15).Where(i => r.Positions[i] == bestV).ToList();
            _dBestPos.text = "Best:  " + string.Join("  ·  ", top.Take(6).Select(i => $"{MemReader.PosNames[i]} {r.Positions[i]}"));

            // attributes: now, and where they could be at PA (the Projection estimate; none past growing age) - or, while
            // Changes is on (0.10.28), each one's change since the attribute reading in the arrows' slot
            var group = Model.GroupFromRatings(r.Positions);
            int ageY = age ?? 24;
            double growth = Model.Growth(r.CA, r.PA, age);
            // what the numbers are, after the Changes chip: the chip stays where it is when it is switched (the heading
            // used to lose "(now → at PA)" before the chip, so the chip jumped left and a second click missed it)
            string mode = marks ? $"(now, change since {History.DateText(ah.AttrBaseDate.Value)})" : chgOn || past ? "" : "(now → at PA)";
            _dAttrMode.text = Th.G(mode);
            _dAttrMode.style.display = new StyleEnum<DisplayStyle>(mode.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None);
            _dAttrs.Clear();
            foreach (var (title, attrs) in Model.Columns(group))
            {
                var col = new VisualElement();
                Ui.Column(col);
                col.style.width = new StyleLength(250f);
                Ui.Margin(col, 0f, 0f, 22f, 0f);
                var h = Th.Text(title.ToUpperInvariant(), 11f, Dim, true);
                Ui.Margin(h, 0f, 0f, 0f, 6f);
                col.Add(h);
                foreach (var a in attrs)
                {
                    if (!MemReader.AttrIndex.TryGetValue(a.Key, out var ai)) continue;
                    byte rv = r.Attrs[ai];
                    int cur = MemReader.Display(rv);
                    double w = Model.Weight(group, a.Key, ageY);
                    int proj = Math.Max(cur, MemReader.Display((byte)Math.Min(100, Math.Round(rv + (100 - rv) * growth * w))));
                    var row = new VisualElement();
                    Ui.Row(row);
                    row.style.height = new StyleLength(21f);
                    var name = Th.Text(a.Label, 13f, Txt);
                    name.style.width = new StyleLength(150f);
                    var c = Th.Text(cur.ToString(), 14f, Th.Attr(cur), true);
                    c.style.width = new StyleLength(26f);
                    c.style.unityTextAlign = new StyleEnum<TextAnchor>(TextAnchor.MiddleRight);
                    row.Add(name); row.Add(c);
                    if (marks) AddAttrMark(row, Change(ai));   // 0.10.28: "+2" / "-1", nothing for 0
                    else if (!chgOn && proj > cur)   // the PA arrows: hidden while Changes is on (the same slot)
                    {
                        var arrow = Th.Text("→", 11f, Th.Hex("#6E7681"));
                        arrow.style.width = new StyleLength(18f);
                        arrow.style.unityTextAlign = new StyleEnum<TextAnchor>(TextAnchor.MiddleCenter);
                        var pr = Th.Text(proj.ToString(), 13f, Th.Attr(proj), true);
                        pr.style.width = new StyleLength(22f);
                        var d = Th.Text("+" + (proj - cur), 11f, Th.Hex("#4CD68A"));
                        Ui.Margin(d, 4f, 0f, 0f, 0f);
                        row.Add(arrow); row.Add(pr); row.Add(d);
                    }
                    col.Add(row);
                }
                _dAttrs.Add(col);
            }

            _dHidden.text = $"Hidden:   Consistency {Attr("Consistency")}{Mark("Consistency")}   ·   Important Matches {Attr("ImportantMatches")}{Mark("ImportantMatches")}   ·   " +
                            $"Injury Proneness {Attr("InjuryProneness")}{Mark("InjuryProneness")}   ·   Versatility {Attr("Versatility")}{Mark("Versatility")}   ·   " +
                            $"Dirtiness {Attr("Dirtiness")}{Mark("Dirtiness")}" +
                            (_dPers == null ? "" : "\nPersonality:   " + string.Join("   ·   ",
                                Personality.Names.Select((nm, i) => $"{Personality.Labels[i]} {_dPers[i]}")) +
                                (string.IsNullOrEmpty(_dPersLabel) ? "" : "   (blue labels above: NFHub's reading of these, where FM says \"Scouting Required\")"));
            if (chgOn)
            {
                // 0.10.28: the counts and the attribute baseline's date, or why there are no marks (the chip says it in short)
                (string brief, string note) why = marks ? (null, null) : AttrNoMarks(ah, p);
                _dNote.text = Th.G(marks ? AttrCountNote(ah, up, down, same, past) : why.note + (past ? "" : " Click Changes again for the arrows to PA."));
                PaintAttrChip(ah, p, marks, why.brief);
                if (marks) LogAttrMarks(ah, up, down, same);
                return;
            }
            // Changes off: a dimmed chip says in a few words why, and the note's last line says it in full (when changes
            // will show, on a save without an attribute reading yet - the user's 14 Dec choice; a review fix)
            (string brief, string note) off = AttrMarks(ah, p) ? (null, null) : AttrNoMarks(ah, p);
            PaintAttrChip(ah, p, false, off.brief);
            _dNote.text = Th.G((past
                ? $"No growth expected at {ageY}: from {Model.GrowthEndAge} FM's own potential estimate equals a player's current ability" +
                  (r.PA > r.CA ? $", so PA {r.PA} is not reachable any more (PA - CA is ability lost or never reached)" : $" (the player is at their PA {r.PA})") +
                  ". No arrows, no growth in the list." +
                  (ageY >= 30 ? " Physical attributes usually decline from about 30." : "")
                : $"Arrows: where each attribute could be at PA {r.PA} ({Model.GroupName(group)}). Estimate only - FM doesn't store " +
                  "future attributes; growth depends on training, playing time, personality and injuries" +
                  (!age.HasValue ? ". Age not known yet (in-game date) - the arrows assume age 24 until it is." : ".") +
                  $" Growth stops counting at {Model.GrowthEndAge}.") +
                (string.IsNullOrEmpty(off.note) ? "" : "\n" + off.note));
        }

        static void Tile(Label l, int v)
        {
            l.text = Ui.Num(v);
            l.style.color = new StyleColor(Th.Tier(v));
        }

        /// 0.10.28: under the CA value while the live CA or PA differ from the list's, the list's and when it was read
        /// ("list 103 · read 7 Aug"): the list, its CA filters and sorts still go by 103 until it is read again.
        static void PaintListNote(PlayerInfo p, PlayerRecord shown)
        {
            if (_dCaList is null) return;
            var list = p?.Rec;
            bool ca = list != null && shown != null && shown.CA != list.CA, pa = list != null && shown != null && shown.PA != list.PA;
            _dCaList.style.display = new StyleEnum<DisplayStyle>(ca || pa ? DisplayStyle.Flex : DisplayStyle.None);
            if (!ca && !pa) return;
            string what = ca && pa ? $"list {list.CA}, PA {list.PA}" : ca ? $"list {list.CA}" : $"list PA {list.PA}";
            string when = ListReadWhen(p);
            _dCaList.text = Th.G(when.Length > 0 ? what + " · " + when : what);
        }

        static Color PosColor(int v) => Th.PosDot(v, ClassicPosColor(v));   // NFHub's own detail pitch: follows the look

        /// FM's own screens (profile pitch dots, player card and training pitches: HubPitch / HubTipPitch) keep the
        /// 0.9.22 colours whatever NFHub's look (literal values: Th.Hex and Dim follow the look).
        static Color FmPosColor(int v) =>
            v >= 18 ? Ui.Hex("#4CD68A") : v >= 15 ? Ui.Hex("#A8DE6E") : v >= 12 ? Ui.Hex("#E8D25A") : v >= 10 ? Ui.Hex("#F0A04B") : Ui.Hex("#8B949E");

        static Color ClassicPosColor(int v) =>
            v >= 18 ? Th.Hex("#4CD68A") : v >= 15 ? Th.Hex("#A8DE6E") : v >= 12 ? Th.Hex("#E8D25A") : v >= 10 ? Th.Hex("#F0A04B") : Dim;

        // ------------------------------------------------------------ build (once)

        static VisualElement BuildDetail()
        {
            var col = new VisualElement { name = "nfhub-detail" };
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
            _dStepBox = BuildStepper(out _dStep);
            left.Add(_dStepBox);
            // 0.10.28: Similar players (a new tab of the players most like him; HubSimilar.cs), hidden with HubSimilarCompare off.
            // "+  Compare" (HubCompare.cs) goes right after it
            _dSimBtn = Btn("Similar players", StartSimilar);
            Ui.Margin(_dSimBtn, 14f, 0f, 4f, 0f);
            _dSimBtn.style.display = new StyleEnum<DisplayStyle>(SimilarOn ? DisplayStyle.Flex : DisplayStyle.None);
            left.Add(_dSimBtn);
            // 0.10.28: he goes into Compare (or out; Compare opens when it is full). Text and display: PaintCompareButtons
            _dCmpBtn = Btn("+  Compare", ToggleShownInCompare);
            Ui.Margin(_dCmpBtn, 0f, 0f, 4f, 0f);
            _dCmpBtn.style.display = new StyleEnum<DisplayStyle>(SimilarOn ? DisplayStyle.Flex : DisplayStyle.None);
            left.Add(_dCmpBtn);
            // 1.0.1: he goes on the user's list (LIST, HubList.cs) or off it. Text: PaintListButton
            _dListBtn = Btn("+  Add to list", ToggleShownInList);
            Ui.Margin(_dListBtn, 0f, 0f, 4f, 0f);
            left.Add(_dListBtn);
            bar.Add(left);
            var right = new VisualElement();
            Ui.Row(right);
            _dOpenNote = Th.Text("", 12f, Th.Hex("#F0A04B"));
            Ui.Margin(_dOpenNote, 0f, 0f, 10f, 0f);
            right.Add(_dOpenNote);
            var close = Btn("✕  Close", CloseButton);
            Ui.Margin(close, 12f, 0f, 0f, 0f);
            right.Add(close);
            bar.Add(right);
            col.Add(bar);

            // everything below the bar scrolls (small screens)
            var scroll = new ScrollView(ScrollViewMode.Vertical);
            scroll.style.flexGrow = new StyleFloat(1f);
            Th.Scroll(scroll);   // Skin: FM's thin scroll bar
            col.Add(scroll);
            var body = scroll.contentContainer;

            // header card (0.9.1: compact, as tall as the pitch):
            // photo | name, details, best positions, then one wrapping grid of club / nation / value + FM's facts | pitch | ability tiles
            var head = new VisualElement();
            Ui.Row(head, center: false);
            head.style.flexWrap = new StyleEnum<Wrap>(Wrap.Wrap);
            head.style.alignItems = new StyleEnum<Align>(Align.FlexStart);
            Th.Box(head, Th.Hex("#161B22"), 8f, Th.Hex("#FFFFFF", 0.08f), 1f);
            Ui.Pad(head, 16f, 12f);
            Ui.Margin(head, 0f, 10f, 0f, 0f);
            head.Add(BuildPhoto());

            var mid = new VisualElement();
            Ui.Column(mid);
            mid.style.flexGrow = new StyleFloat(1f);
            mid.style.flexShrink = new StyleFloat(1f);
            mid.style.flexBasis = new StyleLength(0f);
            mid.style.minWidth = new StyleLength(420f);
            Ui.Margin(mid, 18f, 0f, 0f, 0f);
            // the name is a plain button (copy / open profile through ProfileOpener), never FM link text
            var nameBtn = new Button { text = "", name = "nfhub-detail-name" };
            Il2CppSystem.Action onName = (Action)OnNameClicked;
            _keep.Add(onName);
            nameBtn.add_clicked(onName);
            Ui.Box(nameBtn, Color.clear, 0f);
            Ui.Pad(nameBtn, 0f, 0f);
            Ui.Margin(nameBtn, 0f, 0f, 0f, 0f);
            nameBtn.style.alignSelf = new StyleEnum<Align>(Align.FlexStart);
            _dName = Th.Text("", 30f, Txt, true);
            _dName.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.Normal);
            nameBtn.Add(_dName);
            // 0.10.22: the name, then a NEWGEN stamp for a player FM made in the save; a long name still wraps
            var nameRow = new VisualElement();
            Ui.Row(nameRow, center: false);
            nameBtn.style.flexShrink = new StyleFloat(1f);
            nameRow.Add(nameBtn);
            _dNg = Th.Stamp("NEWGEN", 12f);
            _dNg.style.alignSelf = new StyleEnum<Align>(Align.FlexStart);   // a small tag by the first line, not as tall as the name
            Ui.Margin(_dNg, 12f, 10f, 0f, 0f);
            nameRow.Add(_dNg);
            mid.Add(nameRow);
            _dNameHint = Th.Text("", 11f, Dim);
            Ui.Margin(_dNameHint, 0f, 2f, 0f, 0f);
            mid.Add(_dNameHint);
            _dSub = Th.Text("", 14f, Dim);
            _dSub.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.Normal);
            Ui.Margin(_dSub, 0f, 6f, 0f, 0f);
            mid.Add(_dSub);
            // the best positions (15+), next to the pitch's dots: here the line has room and adds no height
            _dBestPos = Th.Text("", 13f, Txt, true);
            _dBestPos.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.Normal);
            Ui.Margin(_dBestPos, 0f, 4f, 0f, 12f);
            mid.Add(_dBestPos);
            // club / nation / value side by side, then FM's facts in the same grid
            var grid = new VisualElement();
            Ui.Row(grid, center: false);
            grid.style.flexWrap = new StyleEnum<Wrap>(Wrap.Wrap);
            var clubFld = Field("CLUB", out _dClub, FactW);
            _dLoan = Th.Text("", 12f, Dim);   // 0.10.17: "on loan from Man City" under the club
            _dLoan.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
            clubFld.Add(_dLoan);
            foreach (var fld in new[] { clubFld, Field("NATION", out _dNation, FactW), Field("VALUE", out _dValue, FactW) })
            {
                Ui.Margin(fld, 0f, 0f, 14f, 10f);
                grid.Add(fld);
            }
            AddFacts(grid);
            mid.Add(grid);
            head.Add(mid);

            head.Add(BuildPitch());
            head.Add(BuildTiles());
            body.Add(head);

            // the ATTRIBUTES heading, then (0.10.28) the "Changes" chip: attribute changes since NFHub's attribute reading of
            // this save (HubRisers.cs), then what the numbers are ("(now → at PA)"; after the chip, so the chip never moves
            // when it is switched). The heading's margins go on the row, so the heading sits where it did
            var attrHead = new VisualElement();
            Ui.Row(attrHead);
            Ui.Margin(attrHead, 0f, 12f, 0f, 5f);
            _dAttrHead = Heading("ATTRIBUTES");
            Th.Font(_dAttrHead, Th.FontStrong);   // the font the whole "ATTRIBUTES  (now → at PA)" heading had (all caps alone would pick the caps font)
            Ui.Margin(_dAttrHead, 0f, 0f, 0f, 0f);
            _dAttrHead.style.flexShrink = new StyleFloat(0f);
            attrHead.Add(_dAttrHead);
            _dAttrMode = Heading("(now → at PA)");   // hidden past growing age (no arrows) and while Changes shows no marks
            Ui.Margin(_dAttrMode, 10f, 0f, 0f, 0f);
            _dAttrMode.style.flexShrink = new StyleFloat(0f);
            AddAttrChangesChip(attrHead, _dAttrMode);
            body.Add(attrHead);
            _dAttrs = new VisualElement();
            Ui.Row(_dAttrs, center: false);
            _dAttrs.style.alignItems = new StyleEnum<Align>(Align.FlexStart);
            var attrRow = new VisualElement();   // attributes | role ratings (under them on a narrow screen)
            Ui.Row(attrRow, center: false);
            attrRow.style.flexWrap = new StyleEnum<Wrap>(Wrap.Wrap);
            attrRow.style.alignItems = new StyleEnum<Align>(Align.FlexStart);
            attrRow.Add(_dAttrs);
            attrRow.Add(BuildRoles());
            body.Add(attrRow);

            _dHidden = Th.Text("", 13f, Txt);
            Ui.Margin(_dHidden, 0f, 12f, 0f, 0f);
            body.Add(_dHidden);
            _dNote = Th.Text("", 11f, Dim);
            _dNote.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.Normal);
            Ui.Margin(_dNote, 0f, 8f, 0f, 0f);
            body.Add(_dNote);
            return col;
        }

        static VisualElement BuildPhoto() => PhotoBox("nfhub-detail-photo", out _dPhoto, out _dInitials, out _dPhotoNote);

        /// A photo frame (player and staff detail): the facepack picture, or initials and a note when there is none.
        static VisualElement PhotoBox(string name, out Image photo, out Label initials, out Label note)
        {
            var box = new VisualElement { name = name };
            box.style.width = new StyleLength(156f);
            box.style.height = new StyleLength(156f);
            box.style.flexShrink = new StyleFloat(0f);
            box.style.overflow = new StyleEnum<Overflow>(Overflow.Hidden);
            Th.Box(box, Th.Hex("#0D1117"), 8f, Th.Hex("#FFFFFF", 0.10f), 1f);
            initials = Th.Text("", 46f, Th.Hex("#FFFFFF", 0.22f), true);
            Ui.Absolute(initials, 0f, 0f, 0f, 0f);
            initials.style.unityTextAlign = new StyleEnum<TextAnchor>(TextAnchor.MiddleCenter);
            box.Add(initials);
            photo = new Image { scaleMode = ScaleMode.ScaleToFit };
            photo.pickingMode = PickingMode.Ignore;
            Ui.Absolute(photo, 0f, 0f, 0f, 0f);
            box.Add(photo);
            note = Th.Text("", 10f, Dim);
            Ui.Absolute(note, 0f, null, 0f, 8f);
            note.style.unityTextAlign = new StyleEnum<TextAnchor>(TextAnchor.MiddleCenter);
            box.Add(note);
            return box;
        }

        /// Fill a photo frame for a person's unique id (Facepack.cs; initials when the pack has no picture). 0.10.23: with
        /// no pack photo, FM's own picture of the person (database index) goes over the initials once FM has drawn it
        /// (HubFace.cs: for newgens the face FM renders for them).
        static void SetPhoto(Image photo, Label initials, Label note, int uid, string name, int index, FmFace face)
        {
            if (photo is null) return;
            var tex = Facepack.Get(uid, out var why);
            photo.image = tex;
            initials.text = tex is null ? Initials(name) : "";
            note.text = tex is null ? why : "";
            if (tex is null && !IsRefused(index, uid)) WantFmFace(face, photo.parent, initials, note, index, uid, name);   // 1.0.1 (S16): FM's picture isn't his
            else DropFmFace(face);
        }

        // pitch (attack at the top); x / y as a share of the pitch, in MemReader.PosNames order:
        //                                GK     SW     DL     DC     DR     DM     ML     MC     MR     AML    AMC    AMR    ST     WBL    WBR
        static readonly float[] PitchX = { 0.50f, 0.50f, 0.14f, 0.50f, 0.86f, 0.50f, 0.14f, 0.50f, 0.86f, 0.14f, 0.50f, 0.86f, 0.50f, 0.14f, 0.86f };
        static readonly float[] PitchY = { 0.93f, 0.81f, 0.69f, 0.69f, 0.69f, 0.56f, 0.42f, 0.42f, 0.42f, 0.26f, 0.26f, 0.26f, 0.10f, 0.56f, 0.56f };
        const float PitchW = 162f, PitchH = 214f, DotSize = 24f;

        static VisualElement BuildPitch()
        {
            var col = new VisualElement();
            Ui.Column(col);
            col.style.flexShrink = new StyleFloat(0f);
            Ui.Margin(col, 18f, 0f, 0f, 0f);
            var cap = Th.Text(Plugin.HubRoleRatings.Value ? "POSITIONS  (1-20, click for roles)" : "POSITIONS  (1-20)", 10f, Dim, true);
            Ui.Margin(cap, 0f, 0f, 0f, 5f);
            col.Add(cap);

            var pitch = new VisualElement { name = "nfhub-detail-pitch" };
            pitch.style.width = new StyleLength(PitchW);
            pitch.style.height = new StyleLength(PitchH);
            pitch.style.overflow = new StyleEnum<Overflow>(Overflow.Hidden);
            Th.Box(pitch, Th.Hex("#1D4D2E"), 6f, Th.Hex("#FFFFFF", 0.30f), 1f);
            var line = Th.Hex("#FFFFFF", 0.22f);
            void Mark(float l, float t, float w, float h, float radius, bool fill)
            {
                var m = new VisualElement();
                m.pickingMode = PickingMode.Ignore;
                Ui.Absolute(m, l, t);
                m.style.width = new StyleLength(w);
                m.style.height = new StyleLength(h);
                if (fill) Ui.Box(m, line, 0f);
                else Ui.Box(m, Color.clear, radius, line, 1f);
                pitch.Add(m);
            }
            Mark(0f, PitchH / 2f, PitchW, 1f, 0f, true);                                   // halfway line
            Mark(PitchW / 2f - 22f, PitchH / 2f - 22f, 44f, 44f, 22f, false);              // centre circle
            float bw = PitchW * 0.58f, bh = PitchH * 0.15f, gw = PitchW * 0.28f, gh = PitchH * 0.06f;
            Mark((PitchW - bw) / 2f, -1f, bw, bh, 0f, false);                               // penalty areas
            Mark((PitchW - bw) / 2f, PitchH - bh + 1f, bw, bh, 0f, false);
            Mark((PitchW - gw) / 2f, -1f, gw, gh, 0f, false);                               // goal areas
            Mark((PitchW - gw) / 2f, PitchH - gh + 1f, gw, gh, 0f, false);

            for (int i = 0; i < 15; i++)
            {
                var dot = Th.Text("", 12f, Th.DotInk, true);
                Ui.Absolute(dot, PitchX[i] * PitchW - DotSize / 2f, PitchY[i] * PitchH - DotSize / 2f);
                dot.style.width = new StyleLength(DotSize);
                dot.style.height = new StyleLength(DotSize);
                dot.style.unityTextAlign = new StyleEnum<TextAnchor>(TextAnchor.MiddleCenter);
                _dDots[i] = dot;
                pitch.Add(dot);
                int hi = i;
                var hit = new Button { text = "" };   // over the dot: click = the roles of that position
                Il2CppSystem.Action pick = (Action)(() => SelectRolePosition(hi));
                _keep.Add(pick);
                hit.add_clicked(pick);
                Ui.Absolute(hit, PitchX[i] * PitchW - DotSize / 2f - 2f, PitchY[i] * PitchH - DotSize / 2f - 2f);
                hit.style.width = new StyleLength(DotSize + 4f);
                hit.style.height = new StyleLength(DotSize + 4f);
                Ui.Pad(hit, 0f, 0f);
                Ui.Margin(hit, 0f, 0f, 0f, 0f);
                Ui.Box(hit, Color.clear, DotSize / 2f + 2f);
                hit.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
                _dDotHits[i] = hit;
                pitch.Add(hit);
            }
            col.Add(pitch);
            return col;
        }

        const float FactW = 196f;   // one cell of the club / nation / value / facts grid

        /// Right of the header: the four ability tiles in a column (as tall as the pitch).
        static VisualElement BuildTiles()
        {
            var col = new VisualElement();
            Ui.Column(col);
            col.style.flexShrink = new StyleFloat(0f);
            Ui.Margin(col, 18f, 0f, 0f, 0f);
            var caTile = HeadTile("CURRENT ABILITY", out _dCa, out _dCaChg, out _dCaChgBtn, OnCaChgClicked);   // 0.10.28: + "+6 since Jul 2027" (HubRisers.cs); a click: attribute changes on
            // 0.10.28: "list 103 · read 7 Aug" under the value (PaintListNote), hidden while the list has his live numbers.
            // One short line: the tile grows by it only while it shows
            _dCaList = Th.Text("", 10f, Dim);
            _dCaList.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.NoWrap);
            _dCaList.style.overflow = new StyleEnum<Overflow>(Overflow.Hidden);
            _dCaList.style.textOverflow = new StyleEnum<TextOverflow>(TextOverflow.Ellipsis);
            Ui.Margin(_dCaList, 0f, 0f, 0f, 2f);
            _dCaList.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
            caTile.Add(_dCaList);
            col.Add(caTile);
            col.Add(HeadTile("POTENTIAL ABILITY", out _dPa));
            col.Add(HeadTile("GROWTH  (PA − CA)", out _dGrowth));
            col.Add(HeadTile("FM'S PERCEIVED PA", out _dEstimate));
            return col;
        }

        /// FM's facts about the player, as cells of the header grid (hidden until FM answers).
        static void AddFacts(VisualElement facts)
        {
            _dFacts.Clear();
            foreach (var (path, caption) in new[]
            {
                ("Height", "HEIGHT"), ("SquadNumberBlankIfInvalid", "SQUAD NO."),
                ("Personality", "PERSONALITY"), ("MediaHandling", "MEDIA HANDLING"),
                ("InternationalSeniorCapsAndGoalsString", "CAPS / GOALS"), ("MoraleString", "MORALE"),
                (ContractEndPath, "CONTRACT"), (WagePath, "WAGE"),
                ("ConditionString", "CONDITION"), (TransferStatusPath, "TRANSFER STATUS"), (LoanStatusPath, "LOAN STATUS"),
            })
            {
                var cell = new VisualElement();
                Ui.Column(cell);
                cell.style.width = new StyleLength(FactW);
                Ui.Margin(cell, 0f, 0f, 14f, 10f);
                cell.Add(Th.Text(caption, 10f, Dim, true));
                var v = Th.Text("", 15f, Txt, true);   // the same size as club / nation / value in the grid
                v.style.overflow = new StyleEnum<Overflow>(Overflow.Hidden);
                v.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.NoWrap);
                v.style.textOverflow = new StyleEnum<TextOverflow>(TextOverflow.Ellipsis);
                Ui.Margin(v, 0f, 2f, 0f, 0f);
                cell.Add(v);
                cell.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
                facts.Add(cell);
                _dFacts.Add(new Fact { Path = path, Caption = caption, Cell = cell, Value = v });
            }
        }

        static VisualElement HeadTile(string caption, out Label value)
        {
            var t = new VisualElement();
            Ui.Column(t);
            Th.Box(t, Th.Hex("#FFFFFF", 0.05f), 6f, Th.Hex("#FFFFFF", 0.12f), 1f);
            Ui.Pad(t, 12f, 4f);
            Ui.Margin(t, 0f, 0f, 0f, 6f);
            t.style.width = new StyleLength(186f);
            t.Add(Th.Text(caption, 10f, Dim, true));
            value = Th.Text("…", 24f, Txt, true);
            t.Add(value);
            return t;
        }

        /// 0.10.28: a head tile with a small label right of the value in the same line ("+6 since Jul 2027", hidden until
        /// painted): the tile keeps its size, so the column stays as tall as the pitch. The label sits in a see-through
        /// button (the name button's way: no box, no padding; shown and hidden in its place): a click runs onSide.
        static VisualElement HeadTile(string caption, out Label value, out Label side, out Button sideBtn, Action onSide)
        {
            var t = new VisualElement();
            Ui.Column(t);
            Th.Box(t, Th.Hex("#FFFFFF", 0.05f), 6f, Th.Hex("#FFFFFF", 0.12f), 1f);
            Ui.Pad(t, 12f, 4f);
            Ui.Margin(t, 0f, 0f, 0f, 6f);
            t.style.width = new StyleLength(186f);
            t.Add(Th.Text(caption, 10f, Dim, true));
            var line = new VisualElement();
            Ui.Row(line);
            value = Th.Text("…", 24f, Txt, true);
            value.style.flexShrink = new StyleFloat(0f);
            line.Add(value);
            var btn = new Button { text = "", name = "nfhub-detail-tile-side" };
            Il2CppSystem.Action click = onSide;
            _keep.Add(click);
            btn.add_clicked(click);
            Ui.Box(btn, Color.clear, 0f);
            Ui.Pad(btn, 0f, 0f);
            Ui.Margin(btn, 8f, 0f, 0f, 0f);
            btn.style.flexShrink = new StyleFloat(1f);
            btn.style.minWidth = new StyleLength(0f);
            btn.style.minHeight = new StyleLength(0f);
            btn.style.overflow = new StyleEnum<Overflow>(Overflow.Hidden);
            btn.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
            side = Th.Text("", 11f, Dim);
            side.style.flexShrink = new StyleFloat(1f);
            side.style.minWidth = new StyleLength(0f);
            side.style.overflow = new StyleEnum<Overflow>(Overflow.Hidden);
            side.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.NoWrap);
            side.style.textOverflow = new StyleEnum<TextOverflow>(TextOverflow.Ellipsis);
            btn.Add(side);
            line.Add(btn);
            sideBtn = btn;
            t.Add(line);
            return t;
        }

        static VisualElement Field(string caption, out Label value, float width)
        {
            var f = new VisualElement();
            Ui.Column(f);
            f.style.width = new StyleLength(width);
            f.Add(Th.Text(caption, 10f, Dim, true));
            value = Th.Text("", 15f, Txt, true);
            value.style.overflow = new StyleEnum<Overflow>(Overflow.Hidden);
            value.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.NoWrap);
            value.style.textOverflow = new StyleEnum<TextOverflow>(TextOverflow.Ellipsis);   // long club / nation names
            Ui.Margin(value, 0f, 2f, 0f, 0f);
            f.Add(value);
            return f;
        }

        static VisualElement BigTile(string caption, out Label value)
        {
            var t = new VisualElement();
            Ui.Column(t);
            Th.Box(t, Th.Hex("#FFFFFF", 0.05f), 6f, Th.Hex("#FFFFFF", 0.12f), 1f);
            Ui.Pad(t, 14f, 8f);
            Ui.Margin(t, 0f, 0f, 10f, 0f);
            t.style.minWidth = new StyleLength(170f);
            t.Add(Th.Text(caption, 10f, Dim, true));
            value = Th.Text("…", 30f, Txt, true);
            t.Add(value);
            return t;
        }
    }
}
