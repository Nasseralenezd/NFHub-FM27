using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.UIElements;

namespace FM27CAPA
{
    /// 0.10.28, the intake radar (the idea report's C5; the user: "add this"). After a list read, a short line in the top bar
    /// (the user's pick: the counts column's third line) - "214 new youth since 13 Jul · best PA 171: J. Smith (Ajax)" - and
    /// one click opens them as a tab, best PA first. New youth = newgens whose unique id is above the newest newgen's of the
    /// reading History names (HistInfo.IntakeSince / IntakeUid; the user's pick: last month's reading, so the line holds for
    /// the month instead of going at the next save load) and who are 16 or younger (1.0.1, M1: IntakeKeep). FILTERS' "New
    /// youth" switch and preset are the same rule, so the league tree narrows it to a rival league's intake and CLUB to the club's own. Built once; the line changes text and
    /// display only. No names on disk: the chip and the tab's name say the date only (tabs.txt keeps them); the best
    /// player's name is in the top bar's line alone, never in capa.log.
    static partial class Hub
    {
        const string IntakePreset = "New youth";
        /// The line's cap: the counts column takes its widest child's width, so a long line would squeeze the right group.
        const float IntakeNoteMax = 340f;
        const float IntakeRefuseS = 6f;

        static Button _intakeNote;
        static Label _intakeFilterNote;
        static bool _intakeShown;
        static string _intakeText, _intakeFilterText;
        static float _intakeRefusedUntil;
        // the count and best player, worked out once per list, history and MEN / WOMEN / ALL (UpdateStatus runs every 0.3 s)
        static PlayerInfo[] _intakeAll;
        static int _intakeSerial = -1, _intakeGender = -1, _intakeCount;
        static PlayerInfo _intakeBest;
        // by MEN / WOMEN / ALL (Gender 1 / 2 / 0) and anchor (its newest newgen's unique id: one per save line and month):
        // the count last opened (the line's click, or the radar's own whole list in front). The line comes back only when
        // the count grows or the anchor moves, also after another save was loaded in between. Memory only: FM's next start
        // shows it again. Review 15 Dec round 2: keyed by anchor, so another save's click doesn't bring this one's back.
        // Round 3: with the best player's unique id and PA (numbers only), so a replayed intake (an older save of the same
        // career played over intake day: the same anchor, other youth) shows again even with the same or a smaller count.
        static readonly Dictionary<(int gender, int uid), (int count, int bestUid, int bestPa)> _intakeSeen = new();
        static int _intakeLogged = -1, _intakeLogs, _intakeOpenLogs;

        // ------------------------------------------------------------ the rule (Requery and the top bar's count)

        /// The rule's numbers from one HistInfo: the anchor reading's newest newgen's unique id and its own players above it.
        sealed class IntakeRule
        {
            public int Floor = int.MaxValue;   // int.MaxValue: nobody (no anchor)
            public int[] Known = Array.Empty<int>();
            public System.DateTime? On;        // 1.0.1 (M1): the list's in-game date: ages are worked out on it
        }
        static readonly IntakeRule IntakeNobody = new();

        /// Requery's rule while New youth is on (nobody without an anchor). MemReader.Hist belongs to MemReader.All (one
        /// snapshot).
        static IntakeRule IntakeNow() => IntakeRuleOf(MemReader.Hist);
        static IntakeRule IntakeRuleOf(HistInfo h) =>
            h != null && h.HasIntake ? new IntakeRule { Floor = h.IntakeUid, Known = h.IntakeKnown ?? Array.Empty<int>(), On = h.ListDate ?? GameDate.Today } : IntakeNobody;

        /// 1.0.1 (M1): the oldest a new newgen may be to count as new youth (the user's OK, 22 Dec). FM also makes grown
        /// newgens all season: of the 80 and 595 "new youth" in the December logs none was 16 or younger, most were 22 or
        /// older, and no youth intake had happened.
        const int IntakeAgeMax = 16;

        /// New youth: a newgen made after the anchor reading (IntakeMade), 16 or younger on the list's date (1.0.1, M1). Birth
        /// date unknown: only when he was made in this FM session. The one rule for the top bar's line, the filter, the preset
        /// and what counts as seen.
        static bool IntakeKeep(PlayerInfo p, IntakeRule r)
        {
            if (!IntakeMade(p, r)) return false;
            var age = IntakeAge(p.Rec, r);
            return age.HasValue ? age.Value <= IntakeAgeMax : p.MadeThisSession;
        }

        /// Any newgen made after the anchor reading, whatever his age (capa.log's age bands count them all) - a unique id above
        /// its newest newgen's, and not one of its own players. Made in this FM session (0 at uid +0x10) counts too: whether FM
        /// sets the newgen bit on a player it has just made isn't proven yet (capa.log's "NFHub intake radar" line tells).
        static bool IntakeMade(PlayerInfo p, IntakeRule r) =>
            p != null && p.Rec != null && p.Uid > r.Floor && (p.Newgen || p.MadeThisSession) && (r.Known.Length == 0 || Array.BinarySearch(r.Known, p.Uid) < 0);

        /// 1.0.1 (M1): GameDate.AgeOf's sum on the list's date instead of today's: the count is kept per list, so the filter
        /// must not move away from it as the days pass. Null: no birth date (or no date at all).
        static int? IntakeAge(PlayerRecord rec, IntakeRule r)
        {
            if (!r.On.HasValue || rec.DobYear < 1900 || rec.DobDay < 1) return null;
            var dob = new System.DateTime(rec.DobYear, 1, 1).AddDays(rec.DobDay - 1);
            int age = r.On.Value.Year - dob.Year;
            return r.On.Value < dob.AddYears(age) ? age - 1 : age;
        }

        /// The chip: "New youth since 13 Jul 2026", or " (waits …)" (ListTitle cuts that from the tab's name).
        static string IntakeChip()
        {
            var h = MemReader.Hist;
            return IntakePreset + (h == null ? " (waits for the player list)"
                : h.HasIntake ? " since " + History.DateText(h.IntakeSince.Value)
                : h.State == HistState.Off ? " (waits: CA history is off)"
                : h.State == HistState.NoDate && !h.ListDate.HasValue ? " (waits for FM's date)"
                : h.State == HistState.NoEarlier || h.State == HistState.Changes ? " (waits for an earlier reading)"
                : " (waits: see FILTERS)");
        }

        // ------------------------------------------------------------ FILTERS -> BASICS, beside Newgens only

        const string IntakeFindKeys = "new youth intake radar newgen newgens regen regens academy since last month made";
        static Label _intakeHint;        // 0.10.29 (BASICS B): the tick's short line (since when, or why not; a read that ended early)
        static string _intakeHintText;

        /// 0.10.29 (BASICS B): the New youth tick with its short line and "?" (the whole note); foldWrap = the note's place
        /// under the row (FIND hides it with the tick; the "?" alone opens and closes the note in it).
        static VisualElement BuildIntakeFilter(out VisualElement foldWrap)
        {
            var grp = new VisualElement();
            Ui.Row(grp, center: false);
            grp.style.alignItems = new StyleEnum<Align>(Align.FlexStart);
            grp.style.flexGrow = new StyleFloat(1f);
            grp.style.flexShrink = new StyleFloat(1f);
            grp.style.flexBasis = new StyleLength(0f);
            grp.style.minWidth = new StyleLength(0f);
            _intakeHint = Th.Text("", 11f, Dim);
            grp.Add(TickRow(IntakePreset, _intakeHint,
                () => { F.Intake = !F.Intake; _logQuery = F.Intake ? "new youth on" : "new youth off"; FiltersChanged("new youth"); }, () => F.Intake));
            _intakeFilterNote = Th.Text("", 11f, Dim);
            _intakeFilterNote.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.Normal);
            var fold = NoteFold(_intakeFilterNote);
            grp.Add(QButton(fold));
            foldWrap = new VisualElement();
            foldWrap.Add(fold);
            Searchable(foldWrap, IntakeFindKeys);
            _intakeFilterText = null;
            _intakeHintText = null;
            PaintIntakeFilterNote(MemReader.Hist);
            Searchable(grp, IntakeFindKeys);
            return grp;
        }

        /// 0.10.29 (BASICS B): the tick's line - "16 or younger, since 12 Feb 2028", or why there is none yet; a read that ended early says so
        /// here too (on screen, not behind "?"). Never throws.
        static void PaintIntakeHint(HistInfo h)
        {
            if (_intakeHint is null) return;
            try
            {
                string t = h == null ? "waits for the player list"
                    : h.HasIntake ? $"{IntakeAgeMax} or younger, since " + History.DateText(h.IntakeSince.Value) + (h.Partial ? "  ·  this read ended early: press Read again" : "")
                    : (h.State == HistState.Off ? "waits: CA history is off"
                       : h.State == HistState.NoDate && !h.ListDate.HasValue ? "waits for FM's date"
                       : h.State == HistState.NoEarlier || h.State == HistState.Changes ? "waits for an earlier reading"
                       : "no reading to count from yet")
                      + (h.Partial ? "  ·  this read ended early and wasn't kept: press Read again now" : "");
                t = Th.G(t);
                if (t == _intakeHintText) return;
                _intakeHintText = t;
                _intakeHint.text = t;
            }
            catch (Exception e) { Log.ErrOnce("NFHub new youth line", e); }
        }

        static void PaintIntakeFilterNote(HistInfo h)
        {
            if (_intakeFilterNote is null) return;
            PaintIntakeHint(h);   // 0.10.29 (BASICS B): before the note's own text check
            string t = h == null ? $"Newgens aged {IntakeAgeMax} or younger that FM made since last month's reading of this save. Waiting for the player list."
                : h.HasIntake ? $"Newgens aged {IntakeAgeMax} or younger that FM made since NFHub's reading of {History.DateText(h.IntakeSince.Value)} (the last one before this " +
                                "in-game month, or this save's first). The top bar says when there are some." + (h.Partial ? " This read ended early: press Read again." : "")
                : h.IntakeWhy + (h.Partial ? " This read ended early and wasn't kept: press Read again now." : "");
            t = Th.G(t);
            if (t == _intakeFilterText) return;
            _intakeFilterText = t;
            _intakeFilterNote.text = t;
        }

        // ------------------------------------------------------------ the top bar's line

        static Button BuildIntakeNote()
        {
            var b = Btn("", IntakeNoteClick, -1f, 12f);
            Ui.Box(b, Color.clear, 0f);
            b.style.color = new StyleColor(Gold);   // Classic: gold, like the update note under it
            Th.Link(b);                              // Skin: text only, the look's accent
            Ui.Pad(b, 0f, 0f);
            Ui.Margin(b, 0f, 1f, 0f, 0f);
            b.style.alignSelf = new StyleEnum<Align>(Align.FlexStart);
            b.style.unityTextAlign = new StyleEnum<TextAnchor>(TextAnchor.MiddleLeft);
            b.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.NoWrap);
            b.style.overflow = new StyleEnum<Overflow>(Overflow.Hidden);
            b.style.textOverflow = new StyleEnum<TextOverflow>(TextOverflow.Ellipsis);
            b.style.maxWidth = new StyleLength(IntakeNoteMax);
            b.style.minWidth = new StyleLength(0f);
            b.style.flexShrink = new StyleFloat(1f);
            b.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
            _intakeNote = b;
            _intakeShown = false;
            _intakeText = null;
            return b;
        }

        /// From UpdateStatus (every query and every 0.3 s): the line shows while the list has new youth the user hasn't
        /// opened yet - not with the history off, no anchor, a read that ended early (it misses players), or the radar's own
        /// tab in front. Never throws.
        static void IntakeNoteTick()
        {
            if (_intakeNote is null) return;
            try
            {
                var all = MemReader.All;
                var h = MemReader.Hist;
                IntakeCount(all, h);
                string t = null;
                if (Time.realtimeSinceStartup < _intakeRefusedUntil) t = $"All {MaxTabs} tabs are in use: close one, then click here again";
                else if (all != null && h != null && h.HasIntake && !h.Partial && _intakeCount > 0 && _intakeBest != null)
                {
                    int gi = Math.Clamp(Gender, 0, 2);
                    if (IntakeWholeInFront()) IntakeMarkSeen(h, gi);   // the radar's own whole list is in front: nothing to point at
                    if (!_intakeSeen.TryGetValue((gi, h.IntakeUid), out var seen) || _intakeCount > seen.count
                        || seen.bestUid != _intakeBest.Uid || seen.bestPa != _intakeBest.Rec.PA) t = IntakeNoteText(h);
                }
                bool show = t != null;
                if (show)
                {
                    t = Th.G(t);
                    if (_intakeText != t) { _intakeText = t; _intakeNote.text = t; }
                }
                if (show != _intakeShown)
                {
                    _intakeShown = show;
                    _intakeNote.style.display = new StyleEnum<DisplayStyle>(show ? DisplayStyle.Flex : DisplayStyle.None);
                }
                PaintIntakeFilterNote(h);
            }
            catch (Exception e) { Log.ErrOnce("NFHub intake radar note", e); }
        }

        /// "214 new youth since 13 Jul  ·  best PA 171: J. Smith (Ajax)" (the year only when it isn't the list's).
        static string IntakeNoteText(HistInfo h)
        {
            var d = h.IntakeSince.Value;
            int year = h.ListDate?.Year ?? GameDate.Today?.Year ?? d.Year;
            string since = d.ToString(year == d.Year ? "d MMM" : "d MMM yyyy", CultureInfo.InvariantCulture);
            var p = _intakeBest;
            string name = string.IsNullOrEmpty(p.Name) ? "#" + p.Index : p.Name;
            string club = p.Club >= 0 ? MemReader.ClubById(p.Club)?.Short : null;
            return $"{_intakeCount:N0} new youth since {since}  ·  best PA {p.Rec.PA}: {name}" + (string.IsNullOrEmpty(club) ? "" : $" ({club})");
        }

        /// The count and the best (PA, then CA, then the lower index - the list's own order) under the shown MEN / WOMEN /
        /// ALL, once per list, history and gender; with one capa.log line per history (numbers only, no names).
        static void IntakeCount(PlayerInfo[] all, HistInfo h)
        {
            int serial = h?.Serial ?? 0, g = Gender;
            if (ReferenceEquals(all, _intakeAll) && serial == _intakeSerial && g == _intakeGender) return;
            _intakeAll = all;
            _intakeSerial = serial;
            _intakeGender = g;
            _intakeCount = 0;
            _intakeBest = null;
            if (all == null || h == null) return;
            if (!h.HasIntake)
            {
                if (serial != _intakeLogged && _intakeLogs < 30)
                {
                    _intakeLogged = serial;
                    _intakeLogs++;
                    Log.W($"NFHub intake radar: off for this list ({h.State}) - {h.IntakeWhy}");
                }
                return;
            }
            var rule = IntakeRuleOf(h);
            int fresh = 0, bit = 0, made = 0, madeBit = 0, noAge = 0;
            var bands = new int[4];   // ages up to 16, 17-18, 19-21, 22 and older
            foreach (var p in all)
            {
                // 1.0.1 (M1): the log's numbers are of every new newgen (so the age rule can be checked later), the count and
                // the best only of the new youth
                if (!IntakeMade(p, rule) || !GenderOk(p.Female)) continue;
                fresh++;
                if (p.Newgen) bit++;
                if (p.MadeThisSession) { made++; if (p.Newgen) madeBit++; }
                var age = IntakeAge(p.Rec, rule);
                if (!age.HasValue) noAge++;
                else bands[age.Value <= 16 ? 0 : age.Value <= 18 ? 1 : age.Value <= 21 ? 2 : 3]++;
                if (!IntakeKeep(p, rule)) continue;
                _intakeCount++;
                var b = _intakeBest;
                if (b == null || p.Rec.PA > b.Rec.PA || (p.Rec.PA == b.Rec.PA && (p.Rec.CA > b.Rec.CA || (p.Rec.CA == b.Rec.CA && p.Index < b.Index))))
                    _intakeBest = p;
            }
            if (serial != _intakeLogged && _intakeLogs < 30)
            {
                _intakeLogged = serial;
                _intakeLogs++;
                Log.W($"NFHub intake radar: {_intakeCount:N0} new youth ({IntakeAgeMax} or younger) since {h.IntakeSince:yyyy-MM-dd} (list {h.ListDate:yyyy-MM-dd}, {GenderName(g).ToLowerInvariant()}" +
                      $"{(h.Partial ? ", the read ended early: line hidden" : "")}){(_intakeBest != null ? $", best PA {_intakeBest.Rec.PA}" : "")}; " +
                      $"new newgens of any age: {fresh:N0} - {bit:N0} with the newgen bit, {made:N0} made in this FM session ({madeBit:N0} of them with the bit); " +
                      $"ages up to 16: {bands[0]:N0}, 17-18: {bands[1]:N0}, 19-21: {bands[2]:N0}, 22+: {bands[3]:N0}{(noAge > 0 ? $", unknown {noAge:N0}" : "")}");
            }
        }

        /// The radar's own whole list: PLAYERS (not CLUB, not LIST, not staff) with only New youth on - what the line's click and the
        /// New youth preset set. A narrower New youth list (a league, a club, CLUB) doesn't count as having seen the line.
        static string IntakeWholeSig()
        {
            var f = new Filters();   // PLAYERS' defaults (NewFilters() follows the shown mode)
            f.Intake = true;
            return FilterSig(f);
        }
        static bool IntakeWholeInFront() => !_staffMode && !_clubMode && !_listMode && F.Intake && FilterSig(F) == IntakeWholeSig();

        /// A hidden tab's MEN / WOMEN / ALL as it would show (LoadTabState): -2 = a new tab made before the list was read, -1 =
        /// the config's (a tab from tabs.txt that was never shown since).
        static int TabGenderOf(ViewTab o) =>
            o.Gender >= 0 ? o.Gender : o.Gender == NewTabWaits ? NewTabGender() : ParseGender(Plugin.HubGender?.Value);

        static void IntakeMarkSeen(HistInfo h, int gi)
        {
            var key = (gi, h.IntakeUid);
            int bu = _intakeBest?.Uid ?? 0, bp = _intakeBest?.Rec?.PA ?? 0;
            bool had = _intakeSeen.TryGetValue(key, out var seen);
            bool same = had && seen.bestUid == bu && seen.bestPa == bp;
            if (same && seen.count >= _intakeCount) return;
            if (!had && _intakeSeen.Count >= 64) _intakeSeen.Clear();   // a few per save and month: never grows past a handful in practice
            _intakeSeen[key] = (same ? Math.Max(seen.count, _intakeCount) : _intakeCount, bu, bp);
        }

        /// The line's click (a UI event): a new tab with New youth, best PA first, under the shown MEN / WOMEN / ALL; its name
        /// is the preset's ("New youth"), as after the preset's click. 8 tabs in use: the line says so for a few seconds.
        static void IntakeNoteClick()
        {
            try
            {
                var h = MemReader.Hist;
                int g = Gender, gi = Math.Clamp(g, 0, 2), n = _intakeCount;
                bool has = h != null && h.HasIntake;
                _intakeRefusedUntil = 0f;
                // review 15 Dec round 2: seen is marked only where the list shows - a refused click (8 tabs) leaves the line
                if (IntakeWholeInFront()) { if (has) IntakeMarkSeen(h, gi); IntakeNoteTick(); return; }
                // a radar tab of this MEN / WOMEN / ALL already open: to it, not a second one
                string whole = IntakeWholeSig();
                for (int i = 0; i < _tabs.Count; i++)
                {
                    var o = _tabs[i];
                    if (i == _tabAt || o.Mode != 0 || TabGenderOf(o) != g || FilterSig(o.PlayerF) != whole) continue;
                    if (has) IntakeMarkSeen(h, gi);
                    Log.W($"NFHub intake radar: to its open tab {i + 1} ({n:N0} new youth)");
                    SwitchTab(i, $"intake radar, tab {i + 1} of {_tabs.Count}");
                    MarkTabsDirty("tab switch");
                    IntakeNoteTick();
                    return;
                }
                if (_tabs.Count >= MaxTabs)
                {
                    _intakeRefusedUntil = Time.realtimeSinceStartup + IntakeRefuseS;
                    Log.W($"NFHub intake radar: all {MaxTabs} tabs are in use - nothing opened");
                    IntakeNoteTick();
                    return;
                }
                if (has) IntakeMarkSeen(h, gi);
                if (_intakeOpenLogs++ < 50) Log.W($"NFHub intake radar: opened as tab {_tabs.Count + 1} ({n:N0} new youth, {GenderName(g).ToLowerInvariant()})");
                NewTab(0, "intake radar", t =>
                {
                    t.PlayerF.Intake = true;
                    t.Sorts[0] = (SortKey.PA, true);
                    t.Gender = g;
                    _presetSig[IntakePreset] = FilterSig(t.PlayerF);   // lit and named as after the preset's click
                });
                IntakeNoteTick();
            }
            catch (Exception e) { Log.Err("NFHub intake radar", e); }
        }
    }
}
