using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace FM27CAPA
{
    /// 0.10.28, Risers and fallers: the list side of the CA history. History.cs (index thread) keeps one reading of every
    /// player's CA per in-game month of each save line and fills PlayerInfo.CaChg with the change since an earlier reading
    /// of the same save; MemReader.Hist says what it found for the published list. Here: the CHANGE column (an extra column,
    /// the user's choice), the note line above the list, FILTERS -> BASICS "CA change" (Off / Show / Risers / Fallers, "by
    /// at least"), its chip, the presets' sort fallbacks, the player page's "+6 since Jul 2027", Compare's caption, and
    /// "Read again" (the user: read the list again without loading the save again) in the top bar, the note line and
    /// FILTERS - one click handler. Everything is built once; renders change text, colour and display only.
    /// Also the player page's attribute changes (History's .nfa readings): the "Changes" chip on the ATTRIBUTES heading
    /// and the "+2" / "-1" marks after each value (the end of this file).
    static partial class Hub
    {
        static Label _chgNote, _chgFiltersNote, _dCaChg, _readAgainNote;
        static VisualElement _chgNoteRow;
        static Button _readAgainTop;
        static bool _readAgainShown, _readAgainNoteShown;
        static string _readAgainWhy;          // the last refusal (the top bar's note and the CA change notes say it while it is fresh)
        static string _readAgainShort;        // its short form for the top bar ("again in 8 s")
        static float _readAgainUntil;
        static float _readAgainReadyAt;       // realtime when Read again works again (0: the refusal named no wait)
        static int _readAgainLogs, _chgLogs;
        // the list's history the last "NFHub ca change: shown" line was about, and what the notes were written from: by
        // HistInfo.Serial, never the HistInfo (it holds the attribute baseline's arrays, 6-10 MB: a review fix)
        static int _chgLogged;
        static (int h, int saved, HistInfo.ReadingSet readings, bool building, string refused, bool list) _chgSig;
        static bool _chgSigSet;

        static readonly string[] ChangeNames = { "Off", "Show", "Risers", "Fallers" };   // Filters.ChangeDir 0-3

        /// The youngest list "Read again" reads again (the automatic reads keep MemReader's 2 minutes). The user: a manual
        /// minimum shorter than the automatic one.
        const int ReadAgainMinSeconds = 20;
        const float ReadAgainSayS = 6f;   // how long a refusal stays in the top bar's note and the CA change notes

        // ------------------------------------------------------------ the extra columns on a 1,920 px screen

        /// CLUB (its text shortens with …) gives up this much while SIMILAR or CHANGE shows, and ClubTrimAll while SIMILAR,
        /// ROLE and CHANGE all show (SyncOptionalColumns).
        const float ClubTrimOne = 8f, ClubTrimAll = 30f;

        /// The CHANGE column shows: FILTERS' CA change is on (players and CLUB; never staff).
        static bool ChangeColumnOn => !_staffMode && F.ChangeDir != 0;

        /// One place for the room the extra columns (SIMILAR 72, ROLE 136, CHANGE 72) take: CLUB's width and PLAYING TIME.
        /// The columns get 1,842 px on a 1,920 px screen in Skin: 1,920 - 2 x 16 (NFHub's sides) - 2 x 1 (the body sheet's
        /// hairline) - 2 x 8 (the list's sides) - 8 (FM's scroll bar) - 2 x 10 (the row's sides); Classic 1,855. Cols without
        /// the three: 1,774. PLAYING TIME (190) hides while two or more of the three show; CLUB is ClubTrimOne narrower while
        /// SIMILAR or CHANGE shows, ClubTrimAll while all three do. Skin sums: plain 1,774, SIMILAR 1,838, CHANGE 1,838, ROLE
        /// 1,910 (as since 0.10.23), ROLE + SIMILAR 1,784, CHANGE + SIMILAR 1,720, CHANGE + ROLE 1,784, all three 1,834 - the
        /// four states before CHANGE come out as they were. Staff: nothing here (ShowModeSections' own CLUB width, no
        /// PLAYING TIME). From RenderPage, RenderStaffPage and ShowModeSections, after SyncRoleColumn / SyncSimilarColumn /
        /// SyncChangeColumn and after ShowModeSections' own width / players-only lines, which this overrides for players.
        static void SyncOptionalColumns()
        {
            if (_staffMode) return;
            bool sim = SimColumnOn, role = RoleSearchOn(F), chg = ChangeColumnOn;
            int shown = (sim ? 1 : 0) + (role ? 1 : 0) + (chg ? 1 : 0);
            float trim = sim && role && chg ? ClubTrimAll : sim || chg ? ClubTrimOne : 0f;
            var cw = new StyleLength(ColWidth("CLUB") - trim);
            var pt = new StyleEnum<DisplayStyle>(shown >= 2 ? DisplayStyle.None : DisplayStyle.Flex);
            var hc = HdrCell("CLUB");
            if (!(hc is null)) hc.style.width = cw;
            var hp = HdrCell("PLAYING TIME");
            if (!(hp is null)) hp.style.display = pt;
            foreach (var r in _rows)
            {
                if (!(r.Club is null)) r.Club.style.width = cw;
                if (!(r.PlayingBox is null)) r.PlayingBox.style.display = pt;
            }
        }

        // ------------------------------------------------------------ the list: CHANGE column + note

        /// The CHANGE header, cells and the note line follow FILTERS' CA change (players; hidden for staff). True while shown.
        static bool SyncChangeColumn()
        {
            bool on = ChangeColumnOn;
            var d = new StyleEnum<DisplayStyle>(on ? DisplayStyle.Flex : DisplayStyle.None);
            var h = HdrCell("CHANGE");
            if (!(h is null)) h.style.display = d;
            foreach (var r in _rows) if (!(r.Chg is null)) r.Chg.style.display = d;
            SyncChangeNote();
            if (on) LogChangeShown(MemReader.Hist);
            return on;
        }

        /// The note line: shown with the column; its text says what CHANGE compares with, or why there is nothing yet.
        static void SyncChangeNote()
        {
            if (_chgNoteRow is null || _chgNote is null) return;
            bool on = ChangeColumnOn;
            _chgNoteRow.style.display = new StyleEnum<DisplayStyle>(on ? DisplayStyle.Flex : DisplayStyle.None);
            if (!on) return;
            string t = Th.G(ChangeNoteText());
            if (_chgNote.text != t) _chgNote.text = t;
        }

        static VisualElement BuildChangeNote()
        {
            var row = new VisualElement();
            Ui.Row(row);
            Ui.Margin(row, 10f, 3f, 0f, 3f);
            row.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
            _chgNote = Th.Text("", 11f, Dim);
            _chgNote.style.flexShrink = new StyleFloat(1f);
            _chgNote.style.minWidth = new StyleLength(0f);
            _chgNote.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.NoWrap);
            _chgNote.style.overflow = new StyleEnum<Overflow>(Overflow.Hidden);
            _chgNote.style.textOverflow = new StyleEnum<TextOverflow>(TextOverflow.Ellipsis);
            row.Add(_chgNote);
            var again = ReadAgainButton(11f);
            Ui.Margin(again, 10f, 0f, 0f, 0f);
            row.Add(again);
            _chgNoteRow = row;
            return row;
        }

        static string ChangeNoteText()
        {
            string lead = ReadAgainLead();
            var h = MemReader.Hist;
            if (MemReader.All == null || h == null) return lead + "CA change: waiting for the player list";
            if (!h.HasChanges)
            {
                string why = string.IsNullOrEmpty(h.Why) ? "no earlier reading of this save yet" : h.Why;
                return lead + "CA change: " + why;   // NoEarlier's Why says when and how changes show (History.WhyNoEarlier)
            }
            var b = h.BaseDate.Value;
            string list = h.ListDate.HasValue ? $" (read {History.DateText(h.ListDate.Value)})" : "";
            string from = h.WindowMonths > 0 && !h.OnlySince
                ? $"NFHub's reading of this save about {Months(h.WindowMonths)} back ({History.DateText(b)})"
                : $"NFHub's earliest reading of this save ({History.DateText(b)}{(h.OnlySince ? $"; none {Months(h.WindowMonths)} old yet" : "")})";
            return lead + $"CHANGE = CA in this list{list} minus CA in {from}  ·  {h.Up:N0} up, {h.Down:N0} down, {h.Unchanged:N0} the same  ·  " +
                   "– = not in that reading (new since)  ·  long injuries lower CA too" + (h.Partial ? "  ·  this read ended early: its reading isn't kept" : "");
        }

        static string Months(int m) => m == 1 ? "1 month" : m + " months";

        /// RenderPage, a shown row while CHANGE is on: "+6", "−3", "0", "–" (no value) in the change colours.
        static void PaintChangeCell(RowUi row, PlayerInfo p)
        {
            if (row.Chg is null) return;
            int c = p.CaChg;
            row.Chg.text = Th.G(ChgText(c));
            row.Chg.style.color = new StyleColor(ChgColor(c));
        }

        /// The change as the list writes it: "+6", "−3" (a real minus), "0", "–" for none.
        /// The minus is ASCII "-": the skin's number font (thematic-md) is not proven to have U+2212, and a dropped glyph
        /// (as ▼ ▲ in 0.10.0) would show a fall of 3 as a red "3".
        static string ChgText(int c) => c == PlayerInfo.NoChg ? "–" : c > 0 ? "+" + c : c < 0 ? "-" + (-c) : "0";

        /// +5 and more green, +1..+4 light green, 0 and none dim, −1..−4 amber, −5 and less red (Th.Hex: the look's own
        /// Positive / LightGreen / Amber / Negative on light and dark paper; Classic the colours as written).
        static Color ChgColor(int c) =>
            c == PlayerInfo.NoChg || c == 0 ? Dim : c >= 5 ? Th.Hex("#4CD68A") : c > 0 ? Th.Hex("#A8DE6E") : c > -5 ? Th.Hex("#F0A04B") : Th.Hex("#E06C5A");

        /// Once per list's history while CHANGE shows: what it compares with (numbers and dates only).
        static void LogChangeShown(HistInfo h)
        {
            if (h == null || h.Serial == _chgLogged || _chgLogs >= 30) return;
            _chgLogged = h.Serial;
            _chgLogs++;
            Log.W(h.HasChanges
                ? $"NFHub ca change: shown, since {h.BaseDate:yyyy-MM-dd} (list {h.ListDate:yyyy-MM-dd}, window {h.WindowMonths}{(h.OnlySince ? ", only since" : "")}): " +
                  $"{h.Up:N0} up, {h.Down:N0} down, {h.Unchanged:N0} the same, {h.NotInBase:N0} without a value"
                : $"NFHub ca change: shown, no changes yet ({h.State}) - {h.Why}");
        }

        // ------------------------------------------------------------ filters, chip, sort

        /// The sort a list goes back to when CA change goes: SIMILAR while a Similar players target is set, else the role's
        /// while a role is picked, else the mode's own (Requery checks SIMILAR and ROLE again right after).
        static SortKey ChgOffSort => !_staffMode && F.SimIdx >= 0 && !_simMissing ? SortKey.Similar : SimOffSort;

        /// A sort going back to SimOffSort / RoleOffSort (a chip's ×, a target or role gone): high first, except CHANGE
        /// while FILTERS keeps Fallers - the biggest fall first, as the Fallers choice and preset sort it.
        static void SortBack(SortKey key) => SetSort(key, key != SortKey.CaChange || F.ChangeDir != 3);

        /// FILTERS' "CA change" choice (a UI event; LabeledChoices runs FiltersChanged after it). Risers sort the biggest
        /// rise first, Fallers the biggest fall first; Show keeps the sort; Off puts a CHANGE sort back.
        static void SetChangeDir(int v)
        {
            if (_staffMode) return;
            v = Math.Max(0, Math.Min(3, v));
            F.ChangeDir = v;
            if (v == 2) SetSort(SortKey.CaChange, true);
            else if (v == 3) SetSort(SortKey.CaChange, false);
            else if (v == 0 && _sort == SortKey.CaChange) SetSort(ChgOffSort, true);
            _logQuery = "ca change " + ChangeNames[v].ToLowerInvariant();
        }

        /// The chip's ×: CA change off (as NewFilters has it, so the filters' signature is the same as before). OnChip runs
        /// it (try / catch), then FiltersChanged.
        static void ClearChange()
        {
            var f = F;
            f.ChangeDir = 0;
            f.ChangeMin = 1;
            if (_sort == SortKey.CaChange) SetSort(ChgOffSort, true);
            _logQuery = "ca change cleared";
        }

        /// The chip: "Risers since 11 Jul 2027", "Fallers −3 since …", "CA change since …"; " (waits …)" while there are no
        /// changes, saying for what as the history's state has it (the note line says more). Every one starts " (waits":
        /// ListTitle cuts it from the tab's name.
        static string ChangeChip(Filters f)
        {
            var h = MemReader.Hist;
            string since = h == null ? " (waits for the player list)"
                : h.HasChanges && h.BaseDate.HasValue ? " since " + History.DateText(h.BaseDate.Value)
                : h.State == HistState.NoEarlier ? " (waits for an earlier reading)"
                : h.State == HistState.NoDate && !h.ListDate.HasValue ? " (waits for FM's date)"
                : h.State == HistState.Off ? " (waits: CA history is off)"
                : " (waits: see the note)";
            int m = Math.Max(1, f.ChangeMin);
            return f.ChangeDir switch
            {
                2 => "Risers" + (m > 1 ? " +" + m : "") + since,
                3 => "Fallers" + (m > 1 ? " −" + m : "") + since,
                _ => "CA change" + since,
            };
        }

        static Label _chgFiltersLead;   // 0.10.29 (BASICS B): the one line on screen (Read again's word first); the whole note is behind "?"

        /// FILTERS -> BASICS -> CA CHANGE · YOUTH (players and CLUB): CA change Off / Show / Risers / Fallers, "by at least"
        /// with Read again beside it, one line of what NFHub has of this save (Read again's refusal, countdown or "Reading the
        /// player list again…" first: its only word inside FILTERS), the whole note behind the line's "?" (0.10.29, BASICS B).
        static VisualElement BuildChangeFilters()
        {
            var box = new VisualElement();
            Ui.Column(box);
            box.Add(ChoiceBar("CA change", ChangeNames, () => F.ChangeDir, SetChangeDir));
            var by = LabeledStepper("by at least", () => F.ChangeMin, v => F.ChangeMin = v, 1, 1, 50, compact: true);
            var push = new VisualElement { pickingMode = PickingMode.Ignore };
            push.style.flexGrow = new StyleFloat(1f);
            by.Add(push);
            var again = ReadAgainButton(12f);
            Ui.Margin(again, 8f, 0f, 0f, 0f);   // right-aligned on the stepper's row
            // this one only (the top bar's keeps the shared look): the mockup's 22px button, 9px sides, beside the 24px well
            again.style.height = new StyleLength(22f);
            again.style.minHeight = new StyleLength(22f);
            Ui.Pad(again, 9f, 0f);
            again.style.unityTextAlign = new StyleEnum<TextAnchor>(TextAnchor.MiddleCenter);
            by.Add(again);
            box.Add(by);
            _chgFiltersLead = Th.Text("", 11f, Dim);
            _chgFiltersNote = Th.Text("", 11f, Dim);
            _chgFiltersNote.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.Normal);
            var fold = NoteFold(_chgFiltersNote);
            var line = BasicsLine(BasicsRowGap);
            _chgFiltersLead.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.Normal);
            _chgFiltersLead.style.flexGrow = new StyleFloat(1f);
            _chgFiltersLead.style.flexShrink = new StyleFloat(1f);
            _chgFiltersLead.style.minWidth = new StyleLength(0f);
            line.Add(_chgFiltersLead);
            line.Add(QButton(fold));
            box.Add(line);
            box.Add(fold);
            _refreshers.Add(UpdateChangeFiltersNote);
            Searchable(box, "ca change risers riser fallers faller progress progressed improve improved decline declined history reading read again");
            return box;
        }

        static void UpdateChangeFiltersNote()
        {
            // 1.0.0: a refresher - a throw here would skip the refreshers after it, so it stays inside its own try
            try
            {
                if (_chgFiltersNote is null) return;
                string t = Th.G(ChangeReadingsText());
                if (_chgFiltersNote.text != t) _chgFiltersNote.text = t;
                if (_chgFiltersLead is null) return;
                string l = Th.G(ChangeReadingsLead());   // 0.10.29 (BASICS B)
                if (_chgFiltersLead.text != l) _chgFiltersLead.text = l;
            }
            catch (Exception e) { Log.ErrOnce("NFHub ca change note", e); }
        }

        /// 0.10.29 (BASICS B): the line on screen - Read again's word, then the readings ("4 readings of this save (14 Dec 2027 –
        /// 30 Mar 2028)"), from the same sources as ChangeReadingsText. Never throws.
        static string ChangeReadingsLead()
        {
            try
            {
                string lead = ReadAgainLead();
                var h = MemReader.Hist;
                if (MemReader.All == null || h == null) return lead + "Waiting for the player list.";
                if (h.Off) return lead + h.Why + ".";
                return lead + ReadingsText(h.Readings) + (h.Saved < 0 ? "  ·  this list's reading isn't kept" : "");
            }
            catch (Exception e) { Log.ErrOnce("NFHub ca change line", e); return ""; }
        }

        /// The readings NFHub keeps of this save, in one phrase.
        static string ReadingsText(HistInfo.ReadingSet rs) =>
            rs.Count <= 0 || !rs.First.HasValue ? "No reading of this save kept yet"
            : rs.Count == 1 ? $"1 reading of this save ({History.DateText(rs.First.Value)})"
            : $"{rs.Count} readings of this save ({History.DateText(rs.First.Value)} – {History.DateText((rs.Last ?? rs.First).Value)})";

        /// FILTERS' note: what CHANGE is, the readings NFHub has of this save, what it compares with, whether this list's
        /// reading was kept. Readings / Saved / SaveWhy change after the list is shown (History.AfterPublish): read each time.
        static string ChangeReadingsText()
        {
            const string what = "CHANGE = a player's CA now minus their CA in NFHub's earlier reading of this save. Risers / Fallers: up / down by " +
                                "at least the number above.";
            const string how = " NFHub keeps about one reading per in-game month, taken when it reads the list (a save loaded, NFHub opened in " +
                               "a new month, Read again).";
            const string when = " Readings are taken when NFHub reads the list (a save loaded, NFHub opened in a new month, Read again).";
            string lead = ReadAgainLead();
            var h = MemReader.Hist;
            if (MemReader.All == null || h == null) return lead + what + how + " Waiting for the player list.";
            if (h.Off) return lead + what + how + " " + h.Why + ".";
            string readings = ReadingsText(h.Readings);   // 0.10.29 (BASICS B): shared with the line on screen
            string window = h.WindowMonths <= 0 ? "compares with the earliest (config HubChangeMonths 0 = since first seen)"
                : $"compares with the one about {Months(h.WindowMonths)} back (config HubChangeMonths)";
            string saved = h.Saved > 0 ? "this list's reading is kept"
                : h.Saved < 0 ? "this list's reading isn't kept" + (string.IsNullOrEmpty(h.SaveWhy) ? "" : $" ({h.SaveWhy})")
                : "keeping this list's reading…";
            // 0.10.28: with no earlier reading the history's own words (they say the month rule) - not said twice
            if (!h.HasChanges && h.State == HistState.NoEarlier && !string.IsNullOrEmpty(h.Why))
                return lead + $"{what} {h.Why}{when} {readings}; {window}; {saved}.";
            string now = h.HasChanges
                ? $"Shown now: since {History.DateText(h.BaseDate.Value)}{(h.OnlySince ? " (none that old yet)" : "")}."
                : "No changes yet: " + (string.IsNullOrEmpty(h.Why) ? "no earlier reading of this save" : h.Why);
            return lead + $"{what}{how} {readings}; {window}; {saved}. {now}";
        }

        // ------------------------------------------------------------ Read again (top bar, note line, FILTERS)

        /// A small "Read again" button (built once; all three call ReadAgainClick).
        static Button ReadAgainButton(float size)
        {
            var b = Btn("Read again", ReadAgainClick, -1f, size);
            Ui.Pad(b, 6f, 1f);
            b.style.flexShrink = new StyleFloat(0f);
            return b;
        }

        /// The top bar's, beside the match count: hidden until a player list exists (every mode).
        static Button BuildReadAgainTop()
        {
            _readAgainTop = ReadAgainButton(11f);
            Ui.Margin(_readAgainTop, 12f, 0f, 0f, 0f);
            _readAgainTop.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
            _readAgainShown = false;
            return _readAgainTop;
        }

        /// The click: read the player list again now (MemReader.ForceReread, ReadAgainMinSeconds; the old list stays shown
        /// meanwhile, and Hub.Tick / CompareTick show the new one by themselves). Refused: the top bar's note (short) and the CA
        /// change notes say why for a few seconds. A manual read is a normal list read: it may keep a CA reading under History's rules.
        static void ReadAgainClick()
        {
            try
            {
                if (MemReader.ForceReread("Read again pressed", ReadAgainMinSeconds, out string refused)) _readAgainWhy = null;
                else
                {
                    _readAgainWhy = string.IsNullOrEmpty(refused) ? "the list can't be read again now" : refused;
                    _readAgainShort = ShortRefusal(refused);
                    // a refusal with a wait counts it down (every UpdateStatus, 0.3 s) and goes when it is over; others stay ReadAgainSayS
                    float now = Time.realtimeSinceStartup;
                    var wm = AgainInRx.Match(refused ?? "");
                    _readAgainReadyAt = wm.Success && int.TryParse(wm.Groups[1].Value, out int wait) && wait > 0 ? now + wait : 0f;
                    _readAgainUntil = _readAgainReadyAt > 0f ? _readAgainReadyAt : now + ReadAgainSayS;
                    if (_readAgainLogs++ < 30) Log.W("mem: Read again refused - " + _readAgainWhy);
                }
                UpdateStatus();   // the top bar's note and the CA change notes at once
            }
            catch (Exception e) { Log.ErrOnce("NFHub read again", e); }
        }

        /// A refusal still fresh enough to show (null: none).
        static string ReadAgainNow()
        {
            if (_readAgainWhy == null || Time.realtimeSinceStartup >= _readAgainUntil) return null;
            // the wait counts down: the reason as it is now, not as it was at the click
            return _readAgainReadyAt > 0f ? $"the list was read moments ago - try again in {ReadAgainLeft()} s" : _readAgainWhy;
        }

        /// Whole seconds until Read again works again (at least 1 while a counted refusal shows).
        static int ReadAgainLeft() => Math.Max(1, (int)Math.Ceiling(_readAgainReadyAt - Time.realtimeSinceStartup));

        /// The notes' first words while Read again was refused or the list is being read again.
        static string ReadAgainLead()
        {
            string why = ReadAgainNow();
            if (why != null) return "Read again: " + why + "  ·  ";
            if (MemReader.IndexBuilding && MemReader.All != null) return "Reading the player list again…  ·  ";
            return "";
        }

        /// The top bar's note after Read again (built once): 11 px, one line, capped at ReadAgainNoteMax with "…", so the
        /// count row stays narrower than the status line under it and the top bar keeps its width (the status line itself
        /// is as before 0.10.28: at 1,920 px it had about 40 px to spare - "list read …" there pushed it over).
        static Label BuildReadAgainNote()
        {
            _readAgainNote = Th.Text("", 11f, Dim);
            Ui.Margin(_readAgainNote, 8f, 0f, 0f, 0f);
            _readAgainNote.style.maxWidth = new StyleLength(ReadAgainNoteMax);
            _readAgainNote.style.flexShrink = new StyleFloat(1f);
            _readAgainNote.style.minWidth = new StyleLength(0f);
            _readAgainNote.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.NoWrap);
            _readAgainNote.style.overflow = new StyleEnum<Overflow>(Overflow.Hidden);
            _readAgainNote.style.textOverflow = new StyleEnum<TextOverflow>(TextOverflow.Ellipsis);
            _readAgainNote.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
            _readAgainNoteShown = false;
            return _readAgainNote;
        }

        const float ReadAgainNoteMax = 76f;

        /// UpdateStatus: the note after the top bar's Read again (shown with it, while a player list exists).
        static void PaintReadAgainNote()
        {
            if (_readAgainNote is null) return;
            string t = Th.G(ListReadShort());
            bool show = t.Length > 0;
            if (_readAgainNoteShown != show)
            {
                _readAgainNoteShown = show;
                _readAgainNote.style.display = new StyleEnum<DisplayStyle>(show ? DisplayStyle.Flex : DisplayStyle.None);
            }
            if (_readAgainNote.text != t) _readAgainNote.text = t;
        }

        /// When the list shown was read, short: "read today" (the in-game day of the read is today's), "read 11 Sep" (FM's
        /// exact date of the read, no year: the status line under it has it; "≈" when only NFHub's estimate is known), else
        /// "read 5 min ago"; "reading…" while
        /// it is read again; for a few seconds after a refusal, its short form ("again in 8 s", "already reading" - the log
        /// and the notes have the whole reason).
        static string ListReadShort()
        {
            try
            {
                if (MemReader.All == null) return "";
                if (ReadAgainNow() != null) return _readAgainReadyAt > 0f ? "again in " + ReadAgainLeft() + " s" : _readAgainShort ?? "not now";
                if (MemReader.IndexBuilding) return "reading…";
                return ListReadDate();
            }
            catch { return ""; }
        }

        /// When the published list was read: "read today", "read 11 Sep" ("≈" for NFHub's estimate), else "read 5 min ago"
        /// (only with minutes: the top bar, repainted every 0.3 s); "" when nothing is known. ListReadShort's own words, and
        /// (0.10.28) the player page's "list 103 · read 7 Aug" (minutes false: the note is drawn with the body only, so its
        /// minutes would stand still - with no date known it says just "list 103").
        static string ListReadDate(bool minutes = true)
        {
            var exact = MemReader.Hist?.ListDate;
            var d = exact ?? MemReader.IndexGameDay;
            if (d.HasValue)
            {
                var today = GameDate.Today;
                if (today.HasValue && today.Value.Date == d.Value.Date) return "read today";
                return "read " + (exact.HasValue ? "" : "≈ ") + d.Value.ToString("d MMM", System.Globalization.CultureInfo.InvariantCulture);
            }
            if (!minutes) return "";
            var at = MemReader.IndexBuiltAt;
            if (!at.HasValue) return "";
            int min = (int)Math.Max(0, (DateTime.UtcNow - at.Value).TotalMinutes);
            return min < 1 ? "read just now" : "read " + min + " min ago";
        }

        /// 0.10.28, the player page's note: when the list p is from was read, by the game date only (no "min ago": see
        /// ListReadDate). A page of an earlier list (he wasn't in the list read since: HubDetail.SwapStalePage keeps it)
        /// says so, its date is gone with it. Never throws.
        static string ListReadWhen(PlayerInfo p)
        {
            try
            {
                if (p == null || MemReader.All == null) return "";
                if (!ReferenceEquals(MemReader.ByIndex(p.Index), p)) return "an earlier read";
                return ListReadDate(false);
            }
            catch { return ""; }
        }

        static readonly System.Text.RegularExpressions.Regex AgainInRx = new System.Text.RegularExpressions.Regex(@"again in (\d+) s");

        /// MemReader.ForceReread's refusal, short for the top bar.
        static string ShortRefusal(string why)
        {
            if (MemReader.IndexBuilding) return "already reading";
            if (MemReader.All == null) return "no list yet";
            var m = AgainInRx.Match(why ?? "");
            return m.Success ? "again in " + m.Groups[1].Value + " s" : "not now";
        }

        /// From UpdateStatus (every 0.3 s while NFHub is open, and after every query): the top bar's Read again follows the
        /// list; the note line and FILTERS' note are written again only when what they say changed (a reading kept after
        /// the list was shown, a read started or done, a refusal shown or gone).
        static void ChangeNotesTick()
        {
            try
            {
                var all = MemReader.All;
                if (!(_readAgainTop is null) && _readAgainShown != (all != null))
                {
                    _readAgainShown = all != null;
                    _readAgainTop.style.display = new StyleEnum<DisplayStyle>(_readAgainShown ? DisplayStyle.Flex : DisplayStyle.None);
                }
                var h = MemReader.Hist;
                var sig = (h?.Serial ?? 0, h?.Saved ?? 0, h?.Readings, MemReader.IndexBuilding, ReadAgainNow(), all != null);
                if (_chgSigSet && sig.Equals(_chgSig)) return;
                _chgSig = sig;
                _chgSigSet = true;
                SyncChangeNote();
                UpdateChangeFiltersNote();
            }
            catch (Exception e) { Log.ErrOnce("NFHub ca change notes", e); }
        }

        // ------------------------------------------------------------ the player page and Compare

        /// RenderDetailBody, beside CURRENT ABILITY: "+6 since Jul 2027" in the change colours; hidden without a change, or
        /// when the page's player is from an earlier list than the one whose history MemReader.Hist is. The label sits in a
        /// see-through button (_dCaChgBtn, shown and hidden with it): a click turns the page's attribute changes on.
        /// shownCa (0.10.28): the CA the page shows (read live, HubDetail.Shown), measured from the same earlier reading
        /// as the list's change (p.Rec.CA - CaChg), so the label agrees with the tile beside it.
        static void PaintDetailChange(PlayerInfo p, int shownCa)
        {
            if (_dCaChg is null) return;
            var h = MemReader.Hist;
            bool show = p != null && p.CaChg != PlayerInfo.NoChg && h != null && h.HasChanges && h.BaseDate.HasValue
                        && ReferenceEquals(MemReader.ByIndex(p.Index), p);
            VisualElement box = _dCaChgBtn is null ? _dCaChg : _dCaChgBtn;
            box.style.display = new StyleEnum<DisplayStyle>(show ? DisplayStyle.Flex : DisplayStyle.None);
            if (!show) return;
            int c = p.Rec == null ? p.CaChg : shownCa - (p.Rec.CA - p.CaChg);
            _dCaChg.text = Th.G(ChgText(c) + " since " + History.MonthText(h.BaseDate.Value));
            _dCaChg.style.color = new StyleColor(ChgColor(c));
        }

        /// Compare's row caption: "CA change since Jul 2027", or "CA change" with no earlier reading ('–' in every column).
        static string ChangeCaption()
        {
            var h = MemReader.Hist;
            return h != null && h.HasChanges && h.BaseDate.HasValue ? "CA change since " + History.MonthText(h.BaseDate.Value) : "CA change";
        }

        // ------------------------------------------------------------ the player page: attribute changes

        /// The page's "Changes" choice (the user's pick, 14 Dec 2026). The chip on the ATTRIBUTES heading switches it; a
        /// click on the CA change label ("-12 since Jul 2026") turns it on. A static (like _rolePos): it stays while the user
        /// steps through players, goes Back to the list or switches tabs; it is never on by itself (players 28+ too). While
        /// it is on, RenderDetailBody writes each attribute's change since NFHub's attribute reading of this save
        /// (History.AttrChange: Display(now) - Display(then), so it agrees with the number beside it) after the value, in the
        /// PA arrows' slot: the arrows are hidden meanwhile and come back when it is off.
        static bool _attrChg;
        static Button _dAttrChgBtn, _dCaChgBtn;
        static Label _dAttrChgWhy;
        // what the page's attribute part was drawn from, and the list whose marks were logged last: the HistInfo by its
        // Serial (never the HistInfo: its attribute arrays are 6-10 MB); CloseDetail clears _attrSig (HubDetail.cs)
        static (int h, HistState state, long first, int saved, bool current, bool on, PlayerInfo p) _attrSig;
        static int _attrMarksLogged;
        static int _attrChgLogs;

        /// The mark's slot after a value: "+12" in 12px bold fits. A row is 150 (name) + 26 (value) + 6 + 30 = 212 px of
        /// its column's fixed 250, narrower than the PA arrows (about 60 px after the value), so the three columns and ROLES
        /// keep their widths on every screen.
        const float AttrMarkW = 30f;

        /// BuildDetail, once: the "Changes" chip right after the ATTRIBUTES heading, then a few dim words beside it (shown
        /// while this page can show no marks: the note under the attributes says why in full), then modeWords (HubDetail's
        /// "(now → at PA)": what the numbers are). Everything that changes with the mode comes after the chip, so the chip
        /// never moves when it is switched (14 Dec in game: the heading lost "(now → at PA)" before it, a 2nd click missed).
        static void AddAttrChangesChip(VisualElement headRow, VisualElement modeWords = null)
        {
            _dAttrChgBtn = Btn("Changes", ToggleAttrChanges, -1f, 11f);
            Ui.Pad(_dAttrChgBtn, 6f, 1f);
            Ui.Margin(_dAttrChgBtn, 12f, 0f, 0f, 0f);
            _dAttrChgBtn.style.flexShrink = new StyleFloat(0f);
            PaintChip(_dAttrChgBtn, false);
            headRow.Add(_dAttrChgBtn);
            _dAttrChgWhy = Th.Text("", 11f, Dim);
            Ui.Margin(_dAttrChgWhy, 10f, 0f, 0f, 0f);
            _dAttrChgWhy.style.flexShrink = new StyleFloat(1f);
            _dAttrChgWhy.style.minWidth = new StyleLength(0f);
            _dAttrChgWhy.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.NoWrap);
            _dAttrChgWhy.style.overflow = new StyleEnum<Overflow>(Overflow.Hidden);
            _dAttrChgWhy.style.textOverflow = new StyleEnum<TextOverflow>(TextOverflow.Ellipsis);
            _dAttrChgWhy.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
            headRow.Add(_dAttrChgWhy);
            if (!(modeWords is null)) headRow.Add(modeWords);
        }

        /// The chip's click: Changes on / off.
        static void ToggleAttrChanges() => SetAttrChanges(!_attrChg, "Changes chip");

        /// The CA change label's click: Changes on (never off: the chip does that).
        static void OnCaChgClicked() => SetAttrChanges(true, "CA change label");

        /// A UI click (not an FM callback): the choice, a log line (dates and counts only), the page drawn again.
        static void SetAttrChanges(bool on, string how)
        {
            try
            {
                bool was = _attrChg;
                _attrChg = on;
                var p = _detail;
                if (_attrChgLogs < 30)
                {
                    _attrChgLogs++;
                    var h = MemReader.Hist;
                    string state = h == null ? "no player list"
                        : h.HasAttrChanges
                            ? $"since {h.AttrBaseDate:yyyy-MM-dd}{(h.AttrOnlySince ? " (only since)" : "")}: {h.AttrInBoth:N0} players with an earlier reading, " +
                              $"{h.AttrChanged:N0} of them changed; this page {(AttrMarks(h, p) ? "has marks" : "has none")}"
                            : $"no attribute baseline ({h.AttrState})";
                    Log.W($"NFHub attribute changes: {(on ? "on" : "off")} ({how}{(was == on ? ", was already" : "")}) - {state}");
                }
                if (p != null) RenderDetailBody();
            }
            catch (Exception e) { Log.ErrOnce("NFHub attribute changes", e); }
        }

        /// The page can show marks for p: the list has an attribute baseline, p is from the published list (a page of an
        /// earlier list: none, the CA change label's guard) and has a then-row. The chip is dimmed without.
        static bool AttrMarks(HistInfo h, PlayerInfo p) =>
            p != null && h != null && h.HasAttrChanges && ReferenceEquals(MemReader.ByIndex(p.Index), p) && h.AttrThenRaw(p, 0) >= 0;

        /// 0.10.28: attribute k's change as the page shows it, History.AttrChange's rule on the shown record (read live,
        /// HubDetail.Shown) - History.AttrChange reads p.Rec, the list's, which the value beside the mark may no longer be.
        /// NoChg without a then-value. No stale-list guard: h must be the HistInfo of p's own list (AttrMarks checks that).
        static int AttrChangeShown(HistInfo h, PlayerInfo p, PlayerRecord shown, int k)
        {
            int then = h == null ? -1 : h.AttrThenRaw(p, k);
            var a = shown?.Attrs;
            if (then < 1 || a == null || (uint)k >= (uint)a.Length) return PlayerInfo.NoChg;
            return MemReader.Display(a[k]) - MemReader.Display((byte)then);
        }

        /// The mark as written after a value: "+2", "-1" (ASCII: the skin's fonts aren't proven to have U+2212); "" for no
        /// change or no then-value.
        static string AttrMarkText(int d) => d == 0 || d == PlayerInfo.NoChg ? "" : d > 0 ? "+" + d : "-" + (-d);

        /// +2 and more green, +1 light green, -1 amber, -2 and less red (Th.Hex: the look's own Positive / LightGreen / Amber
        /// / Negative on light and dark paper; Classic the colours as written). Attribute steps, not the CA cut-offs (5).
        static Color AttrChgColor(int d) =>
            d >= 2 ? Th.Hex("#4CD68A") : d == 1 ? Th.Hex("#A8DE6E") : d == -1 ? Th.Hex("#F0A04B") : Th.Hex("#E06C5A");

        /// RenderDetailBody: the mark after an attribute's value in the columns; nothing for 0.
        static void AddAttrMark(VisualElement row, int d)
        {
            string t = AttrMarkText(d);
            if (t.Length == 0) return;
            var m = Th.Text(t, 12f, AttrChgColor(d), true);
            m.style.width = new StyleLength(AttrMarkW);
            m.style.flexShrink = new StyleFloat(0f);
            Ui.Margin(m, 6f, 0f, 0f, 0f);
            m.style.unityTextAlign = new StyleEnum<TextAnchor>(TextAnchor.MiddleLeft);
            m.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.NoWrap);
            m.style.overflow = new StyleEnum<Overflow>(Overflow.Hidden);
            row.Add(m);
        }

        /// The hidden line and the feet: " (+1)" after a value; "" for 0 or none.
        static string AttrMarkParen(int d)
        {
            string t = AttrMarkText(d);
            return t.Length == 0 ? "" : " (" + t + ")";
        }

        /// While Changes is on and the page can show no marks: a few words beside the chip, and the note's text.
        static (string brief, string note) AttrNoMarks(HistInfo h, PlayerInfo p)
        {
            if (p == null || h == null || MemReader.All == null)
                return ("waiting for the player list", "Attribute changes: waiting for the player list.");
            // a page of an earlier list: HubDetail.SwapStalePage moves the page to his new entry when it finds him at his
            // place (index and unique id) in the list read again, so here he wasn't found there
            if (!ReferenceEquals(MemReader.ByIndex(p.Index), p))
                return ("not in the list read again",
                        "Attribute changes: he wasn't found in the player list read since this page was opened.");
            if (!h.HasAttrChanges)
            {
                string why = h.AttrWhy;   // each time: it follows AttrFirst, which History.AfterPublish may set after the page was drawn
                if (string.IsNullOrEmpty(why)) why = "no earlier attribute reading of this save yet";
                why = why.TrimEnd('.', ' ');
                // NoEarlier: History's whole sentence (History.WhyAttrNoEarlier). Only by the state: a CA reason may start
                // with a capital too ("NFHub can't write its history folder") and needs the prefix and the full stop
                string note = h.AttrState == HistState.NoEarlier ? why + "."
                    : why.StartsWith("attribute changes", StringComparison.OrdinalIgnoreCase) ? char.ToUpperInvariant(why[0]) + why.Substring(1) + "."   // Off, Failed
                    : "Attribute changes: " + why + ".";   // the CA part's reasons (no folder, no date, too few newgens...)
                return (h.AttrState == HistState.NoEarlier ? "not yet - see the note below" : "not available - see the note below", note);
            }
            return ("none for this player - see the note below",
                    $"No earlier attribute reading of this player (new since {History.DateText(h.AttrBaseDate.Value)}, or not read then): no changes to show.");
        }

        /// While the page shows marks: the counts over what it shows (the player's columns, the hidden line, the feet) and
        /// the attribute baseline's own date (not the CA one: on a save from before 0.10.28 they differ).
        static string AttrCountNote(HistInfo h, int up, int down, int same, bool past)
        {
            string only = h.AttrOnlySince && h.WindowMonths > 0 ? $"; none {Months(h.WindowMonths)} old yet" : "";
            return $"{up} up, {down} down, {same} the same since {History.DateText(h.AttrBaseDate.Value)} (NFHub's own readings{only}). " +
                   "The mark after a value is its change on FM's 1-20 scale." + (past ? "" : " Click Changes again for the arrows to PA.");
        }

        /// RenderDetailBody: the chip's caption (the attribute baseline's month), on / off, dimmed when this page can show no
        /// marks (still clickable: the note says why), and the few words beside it whenever it is dimmed, Changes on or off
        /// (the user, 14 Dec 2026: "chip dimmed + note saying when changes will show"; a review fix: it said nothing while
        /// off). brief: null while the page shows marks or can show them.
        static void PaintAttrChip(HistInfo h, PlayerInfo p, bool marks, string brief)
        {
            if (_dAttrChgBtn is null) return;
            string t = Th.G(h != null && h.HasAttrChanges ? "Changes since " + History.MonthText(h.AttrBaseDate.Value) : "Changes");
            if (_dAttrChgBtn.text != t) _dAttrChgBtn.text = t;
            PaintChip(_dAttrChgBtn, _attrChg);
            _dAttrChgBtn.style.opacity = new StyleFloat(AttrMarks(h, p) ? 1f : 0.45f);
            if (_dAttrChgWhy is null) return;
            bool why = !marks && !string.IsNullOrEmpty(brief);
            _dAttrChgWhy.style.display = new StyleEnum<DisplayStyle>(why ? DisplayStyle.Flex : DisplayStyle.None);
            if (why) _dAttrChgWhy.text = Th.G(brief);
        }

        /// Once per list's history: marks shown (the page's counts, no name).
        static void LogAttrMarks(HistInfo h, int up, int down, int same)
        {
            if (h == null || h.Serial == _attrMarksLogged || _attrChgLogs >= 30) return;
            _attrMarksLogged = h.Serial;
            _attrChgLogs++;
            Log.W($"NFHub attribute changes: marks shown, since {h.AttrBaseDate:yyyy-MM-dd} - this page {up} up, {down} down, {same} the same");
        }

        /// What the page's attribute part is drawn from. AttrFirst and AttrSaved change after the list is published
        /// (History.AfterPublish; HistInfo.AttrWhy follows AttrFirst), and Read again publishes a new list while the page
        /// keeps its player: read each time, never kept.
        static (int, HistState, long, int, bool, bool, PlayerInfo) AttrSigNow(PlayerInfo p)
        {
            var h = MemReader.Hist;
            return (h?.Serial ?? 0, h?.AttrState ?? HistState.Off, h?.AttrFirst?.Ticks ?? 0L, h?.AttrSaved ?? 0,
                    p != null && ReferenceEquals(MemReader.ByIndex(p.Index), p), _attrChg, p);
        }

        /// From DetailTick (main thread, outside FM's callbacks): the page drawn again when what its attribute part and the
        /// CA change label were drawn from changed (a new list or history, this list's attribute reading kept or not).
        static void AttrChangesTick()
        {
            try
            {
                var p = _detail;
                if (p == null || _dAttrs is null) return;
                if (!AttrSigNow(p).Equals(_attrSig)) RenderDetailBody();
            }
            catch (Exception e) { Log.ErrOnce("NFHub attribute changes tick", e); }
        }
    }
}
