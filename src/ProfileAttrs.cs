using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.UIElements;

namespace FM27CAPA
{
    /// 0.10.28 (the user, 14 Dec 2026): the projected attributes inside FM's own attribute panel on a player's profile.
    ///
    /// A click on NFHub's POTENTIAL ABILITY tile (ProfileBadge; config PaTileClick = Panel, the default) switches it on
    /// or off. While on, each attribute row of FM's panel gets a small "›17" right after FM's number: where the attribute
    /// could be when the player reaches their PA (Model.Inputs / Model.ProjectAttr, the same numbers as the PA pop-up).
    /// Rows that don't grow keep an empty slot of the same width, so FM's numbers stay in one line. The colour is the one
    /// FM gives that number on the same panel (read from FM's own numbers; ColourOf), on any paper and in Classic. FM's own number (#badge-text), its element, its font and its style are never touched.
    /// The on state stays while the user steps through players, until clicked again or another save is loaded.
    ///
    /// FM's rows (UI dumps of 30 Nov and 5 Dec; the same on FM's 9 Dec build in three 14 Dec dumps of the Overview):
    ///   #PlayerAttributesBlock > ... > [BindableSwitchElement .attributes-row-number-key | -preference]
    ///     > VisualElement #non-clickable-attributes_row | #clickable-attributes_row  .attributes-row-number
    ///         > [ VisualElement > SIText #text 'Crossing' ]                         the name
    ///         > [ VisualElement .row-direction-normal                               FM's number group (last child):
    ///             > SIImage (training arrow) > BindingRemapper > ... > SIText #badge-text '16' ]
    /// FM's 14 Dec staff panel moved to #container > #attribute-name + #adjectives-badge, with the key class on the row
    /// itself (no base class), so rows are found from the name up (the nearest row-like ancestor), and the number is
    /// #badge-text, else #attribute-value. Scope: #PlayerAttributesBlock under the profile panel only (FM's hover card
    /// has the same rows for another person).
    ///
    /// Guards, on every pass (main thread, 0.25 s, never inside FM's binding callbacks):
    /// - identity: FM's numbers must fit the memory values of the person NFHub thinks the profile shows (6+ rows
    ///   compared, 3/4 agree; a range 'a-b' agrees when the value is in [a-1, b+1]). FM hiding its numbers (masks): no
    ///   check possible, painted once the rows have settled for half a second. A new person: everything blanked first.
    /// - room: the smallest gap between an attribute name and FM's number group must keep 4 px with the slot in.
    /// - NFHub open over the profile: nothing done.
    /// No VisualElement is kept between passes: the labels are found by name (capa-atpa) in FM's rows on every pass.
    static class AttrProjection
    {
        const string LabelName = "capa-atpa";
        const float Gap = 4f;                    // the label's left margin, and the least free space kept per row
        static readonly string[] NameIds = { "text", "attribute-name" };
        static readonly string[] NumIds = { "badge-text", "attribute-value" };

        public enum State { Off, Waiting, Shown, Past, NoGrowth, Small, NoRecord, Mismatch, NoRoom, NoBlock, Unreadable }

        static bool _on;
        // the profile panels (FM can hold more than one #PlayerReport) that may still show labels: pointers only, no
        // elements kept; empty = nothing to sweep, so the numbers being off costs nothing
        static readonly HashSet<IntPtr> _dirty = new();
        static int _onSession;
        static PersonData _pd;                   // the person of the last pass
        static float _pdSince, _sigSince;        // since when that person is shown, and FM's numbers unchanged
        static float _unlaidSince = -1f, _unlaidLast;   // since when FM's rows are there but none is laid out (-1: not so)
        static int _sig, _badPasses;
        static State _state = State.Off;
        static int _pastAge = -1;

        static readonly HashSet<string> _logged = new();
        static int _profileLogs, _unknownLogs, _blockLogs, _roomLogs, _unreadLogs, _colourLogs;
        // FM's own number colours on the panel of this pass: by exact value, and by the skin's colour band (Colour)
        static readonly Dictionary<int, Color> _fmByValue = new(), _fmByBand = new();

        /// PaTileClick = Panel (default): the PA tile switches this on and off. Popup: the old pop-up.
        public static bool PanelMode
        {
            get
            {
                try { return !string.Equals((Plugin.PaTileClick?.Value ?? "Panel").Trim(), "Popup", StringComparison.OrdinalIgnoreCase); }
                catch { return true; }
            }
        }

        public static bool On => _on;

        /// What the panel shows now (Off when switched off).
        public static State Current => _on ? _state : State.Off;

        /// The PA tile's caption for a state (ProfileBadge shows it while on). Short (about 20 characters at most): the
        /// tile keeps its width while the numbers are on (ProfileBadge.LockPaWidth; a longer caption is cut with "…"),
        /// so the NFHUB button and the CA tile beside it never move when the state changes (a review fix).
        public static string Note(State s) => s switch
        {
            State.Shown => "ATTRIBUTES AT PA: ON",
            State.Waiting => "ATTRIBUTES AT PA: …",
            State.Past => _pastAge > 0 ? $"No growth (age {_pastAge})" : $"No growth ({Model.GrowthEndAge}+)",
            State.NoGrowth => "PA not above CA",
            State.Small => "Too little growth",
            State.NoRecord => "Unknown to NFHub",
            State.Mismatch => "FM's numbers differ",
            State.NoRoom => "Window too narrow",
            State.NoBlock => "Attributes not shown",
            State.Unreadable => "Panel not readable",
            _ => "POTENTIAL ABILITY  ›",
        };

        /// The PA tile was clicked (or Ctrl+F6) in Panel mode.
        public static void Toggle(PersonData pd)
        {
            _on = !_on;
            _onSession = pd?.Session ?? 0;
            _state = State.Waiting;
            _badPasses = 0;
            if (_on)
            {
                // FM's position text is asked only now: give its answer the same wait as a new player gets
                // (painting before it would use the default group and disagree with the pop-up)
                Model.EnsureInputs(pd);
                _pdSince = _sigSince = Time.realtimeSinceStartup;
            }
            Log.W($"projection in profile: {(_on ? "on" : "off")} (PA tile)");
        }

        /// One pass, from ProfileBadge.Step with the profile panel it found and the person it shows.
        public static void Step(VisualElement panel, PersonData pd)
        {
            try { Pass(panel, pd); }
            catch (Exception e) { Log.ErrOnce("profile projection", e); }
        }

        /// The profile is on screen but its person is not known (FM between two players): nothing may stay painted.
        public static void Blank(VisualElement panel)
        {
            try { if (Painted(panel)) Sweep(panel); }
            catch (Exception e) { Log.ErrOnce("profile projection", e); }
            _pd = null;
        }

        /// No profile on screen. The labels are left as they are (they went with FM's panel, or are swept when it is
        /// back and the numbers are off); the next person starts with a blank pass.
        public static void Forget() => _pd = null;

        /// ShowProfileBadge was switched off: hide what was painted, once.
        public static void SweepIfPainted()
        {
            if (_dirty.Count == 0) return;
            try
            {
                var root = Ui.MainRoot();
                var panel = root is null ? null : ProfileBadge.FindPanel(root);
                if (Painted(panel)) Sweep(panel);
            }
            catch (Exception e) { Log.ErrOnce("profile projection", e); }
        }

        // ------------------------------------------------------------ the pass

        static void Pass(VisualElement panel, PersonData pd)
        {
            if (pd != null) NoteSession(pd.Session);
            if (_on && !PanelMode) { _on = false; Log.W("projection in profile: off (PaTileClick = Popup)"); }
            float now = Time.realtimeSinceStartup;
            bool newPerson = pd != null && !ReferenceEquals(pd, _pd);
            if (newPerson)
            {
                _pd = pd;   // followed while off too (two references, no work), so a click paints at once
                _pdSince = _sigSince = now;
                _sig = 0;
                _badPasses = 0;
                _unlaidSince = -1f;
                if (Painted(panel)) Sweep(panel);   // the old player's numbers go at once, whatever else this pass does
            }
            if (!_on)
            {
                if (Painted(panel)) Sweep(panel);
                _state = State.Off;
                return;
            }
            Model.EnsureInputs(pd);   // FM's position and age for this player (asked once; nothing after that)
            if (Hub.IsOpen || panel is null || pd == null)
            {
                // the profile under NFHub is not what the user looks at. A player first seen now stays "new" until NFHub
                // closes, so the blank pass and FM's wait start then (a review fix: the new-player pass was used up here)
                if (newPerson) _pd = null;
                return;
            }
            if (newPerson)
            {
                // another player (FM's prev / next): blank now, paint from the next pass. ProfileBadge's quick look
                // (every 0.05 s while numbers are painted) blanks them even sooner, so the old player's numbers sit on
                // the new player's rows for at most about 0.05 s
                Hide(panel, State.Waiting);
                return;
            }

            // what NFHub knows
            var rec = pd.Rec;
            if (rec == null || rec.Attrs == null)
            {
                Hide(panel, pd.CA == -1 ? State.Waiting : State.NoRecord);   // -1: still reading
                return;
            }
            if (pd.CA <= 0 || pd.PA <= 0) { Hide(panel, State.NoRecord); return; }
            var inp = Model.Inputs(pd);
            // FM's position text and age decide the numbers (as in the pop-up): wait a moment for FM's answer
            if ((!inp.PosKnown || !inp.AgeKnown) && now - _pdSince < 2.5f) { Hide(panel, State.Waiting); return; }
            if (inp.Past) { _pastAge = inp.Age; Hide(panel, State.Past); return; }
            if (inp.G <= 0) { Hide(panel, State.NoGrowth); return; }

            // FM's rows
            var block = Ui.Q(panel, "PlayerAttributesBlock", null);
            if (block is null) { Hide(panel, State.NoBlock); LogNoBlock(panel); return; }
            var rows = FindRows(block, out int found);
            if (rows.Count == 0)
            {
                if (found > 0)
                {
                    // FM's rows are there but none is laid out: not yet (wait), or kept hidden for 2 s and more (a collapsed
                    // block, another tab over it: display none) - then the tile says so (a review fix: "…" for ever)
                    if (_unlaidSince < 0f || now - _unlaidLast > 0.6f) _unlaidSince = now;   // counted over passes in a row only
                    _unlaidLast = now;
                    var st = now - _unlaidSince < 2f || now - _pdSince < 2f ? State.Waiting : State.NoBlock;
                    Hide(panel, st);
                    if (st == State.NoBlock && _blockLogs < 3 && _logged.Add("unlaid/" + pd.Id))
                    {
                        _blockLogs++;
                        Log.W($"projection in profile: {pd.Id}: {found} attribute rows under #PlayerAttributesBlock, none laid out for 2 s (collapsed, or another tab over it?) - nothing painted");
                    }
                    return;
                }
                _unlaidSince = -1f;
                if (now - _pdSince < 2f) { Hide(panel, State.Waiting); return; }
                Hide(panel, State.Unreadable);
                LogUnreadable(pd, block);
                return;
            }
            _unlaidSince = -1f;

            // identity: FM's numbers against the memory values
            int compared = 0, agree = 0, masked = 0, unknown = 0, sig = 17;
            foreach (var r in rows)
            {
                sig = unchecked(sig * 31 + (r.Shown ?? "").GetHashCode());
                if (r.Ai < 0) { unknown++; continue; }
                int mem = MemReader.Display(rec.Attrs[r.Ai]);
                if (TryShown(r.Shown, out int lo, out int hi)) { compared++; if (mem >= lo - 1 && mem <= hi + 1) agree++; }
                else masked++;
            }
            if (sig != _sig) { _sig = sig; _sigSince = now; }
            State bad = State.Off;
            if (compared >= 6) { if (agree * 4 < compared * 3) bad = State.Mismatch; }
            else if (masked >= 6)
            {
                // FM hides most numbers (not scouted): the few it shows must still fit; paint once the rows have settled
                if (compared >= 3 && agree * 4 < compared * 3) bad = State.Mismatch;
                else if (now - _pdSince < 1f || now - _sigSince < 0.5f) { Hide(panel, State.Waiting); return; }
            }
            else bad = State.Unreadable;
            if (bad != State.Off)
            {
                if (++_badPasses < 3) { Hide(panel, State.Waiting); return; }   // FM may still be filling the rows in
                Hide(panel, bad);
                LogProfile(pd, bad, rows, compared, agree, masked, unknown, 0f, 0f, 0f, float.NaN, 0, inp);
                return;
            }
            _badPasses = 0;

            // size and room
            float fmSize = 0f;
            foreach (var r in rows)
            {
                try { fmSize = r.Num.resolvedStyle.fontSize; } catch { }
                if (fmSize > 0f) break;
            }
            float fs = fmSize > 0f ? Mathf.Max(10f, Mathf.Round(fmSize * 0.75f)) : 13f;
            float slot = Mathf.Round(2.1f * fs + 4f);
            float minFree = float.MaxValue;
            string tight = "";
            int measured = 0;
            foreach (var r in rows)
            {
                Rect nb, gb;
                try { nb = r.Name.worldBound; gb = r.Group.worldBound; } catch { continue; }
                if (!Good(nb) || !Good(gb) || nb.width <= 0f || gb.width <= 0f) continue;
                float nameRight = nb.xMin + NameWidth(r.Name, nb.width);
                var l = LabelIn(r.Group);
                bool laid = false;
                try { laid = !(l is null) && l.resolvedStyle.display == DisplayStyle.Flex && l.worldBound.width > 0.5f; } catch { }
                // with the slot in: the label already sits in FM's group (laid out), or it would take slot + margin
                float free = gb.xMin - nameRight - (laid ? 0f : slot + Gap);
                if (free < minFree) { minFree = free; tight = r.Title; }
                measured++;
            }
            if (measured == 0) return;   // FM's layout not ready: next pass
            if (minFree < Gap)
            {
                Hide(panel, State.NoRoom);
                if (_roomLogs < 6 && _logged.Add("room/" + Mathf.Round(minFree / 8f)))
                {
                    _roomLogs++;
                    Log.W($"projection in profile: no room, window narrow - smallest gap {minFree:0} px at '{tight}' with a {slot:0} px slot (needs {Gap:0}) - nothing painted");
                }
                return;
            }

            // the numbers
            var proj = new int[rows.Count];
            int grow = 0;
            for (int i = 0; i < rows.Count; i++)
            {
                var r = rows[i];
                if (r.Ai < 0) continue;
                byte rv = rec.Attrs[r.Ai];
                int p = Model.ProjectAttr(rv, inp.G, Model.Weight(inp.Group, r.Key, inp.Age));
                if (p > MemReader.Display(rv)) { proj[i] = p; grow++; }
            }
            if (grow == 0)
            {
                Hide(panel, State.Small);
                LogProfile(pd, State.Small, rows, compared, agree, masked, unknown, fmSize, fs, slot, minFree, 0, inp);
                return;
            }
            // FM's number group must lay its children out in a row (5 Dec: .row-direction-normal); in a column the label
            // would sit under FM's number and spill onto the next row (FM's 14 Dec staff rows end in a BindingRemapper)
            var dir = FlexDirection.Row;
            try { dir = rows[0].Group.resolvedStyle.flexDirection; } catch { }
            if (dir == FlexDirection.Column || dir == FlexDirection.ColumnReverse)
            {
                Hide(panel, State.Unreadable);
                LogProfile(pd, State.Unreadable, rows, compared, agree, masked, unknown, fmSize, fs, slot, minFree, grow, inp,
                           "FM's number group is a column - nothing painted");
                return;
            }
            // panels FM threw away long ago stay in the set (8 bytes each; a pointer FM reuses costs one harmless sweep):
            // cleared only at 1,024, so a panel FM keeps alive behind another is never forgotten with numbers on it (a
            // review fix: cleared at 16)
            if (_dirty.Count >= 1024) _dirty.Clear();
            _dirty.Add(panel.Pointer);
            SampleFmColours(rows, proj, pd);
            for (int i = 0; i < rows.Count; i++) PaintRow(rows[i], proj[i], fs, slot);
            _state = State.Shown;
            LogProfile(pd, State.Shown, rows, compared, agree, masked, unknown, fmSize, fs, slot, minFree, grow, inp);
        }

        static void NoteSession(int s)
        {
            if (s == 0 || s == _onSession) return;
            bool first = _onSession == 0;
            _onSession = s;
            if (first || !_on) return;
            _on = false;
            _state = State.Off;
            Log.W("projection in profile: off (another save loaded)");
        }

        // ------------------------------------------------------------ FM's rows

        struct Row
        {
            public VisualElement El, Group;
            public TextElement Name, Num;
            public string Title, Key, Shown, Marker;
            public int Ai;
        }

        /// The laid-out attribute rows under the block. found: rows seen at all (laid out or not).
        static List<Row> FindRows(VisualElement block, out int found)
        {
            var rows = new List<Row>();
            var seen = new HashSet<IntPtr>();
            found = 0;
            foreach (var id in NameIds)
            {
                var list = UQueryExtensions.Query(block, id, null).ToList();
                for (int i = 0; i < list.Count; i++)
                {
                    var nameEl = list[i]?.TryCast<TextElement>();
                    if (nameEl is null) continue;
                    var row = RowOf(nameEl, block);
                    if (row is null || !seen.Add(row.Pointer)) continue;
                    TextElement num = null;
                    foreach (var nid in NumIds)
                    {
                        num = Ui.Q(row, nid, null)?.TryCast<TextElement>();
                        if (!(num is null)) break;
                    }
                    if (num is null) continue;   // e.g. FM's Goalkeeper / Outfield Rating line (#value-text)
                    var group = ChildOf(row, num);
                    if (group is null || IsUnder(nameEl, group)) continue;
                    found++;
                    Rect wb;
                    try { wb = row.worldBound; } catch { continue; }
                    if (!Good(wb) || wb.width < 1f || wb.height < 1f) continue;   // the hidden case of FM's switch
                    string title = Ui.StripTags(nameEl.text ?? "").Trim();
                    string key = KeyOf(title);
                    int ai = -1;
                    if (key != null && !MemReader.AttrIndex.TryGetValue(key, out ai)) ai = -1;
                    if (key == null && title.Length > 0 && _unknownLogs < 12 && _logged.Add("?" + title))
                    {
                        _unknownLogs++;
                        Log.W($"projection in profile: '{title}' isn't an attribute NFHub knows - empty slot there");
                    }
                    string mk = MarkerOf(row);
                    rows.Add(new Row
                    {
                        El = row, Group = group, Name = nameEl, Num = num, Title = title, Key = key, Ai = ai,
                        Shown = Ui.StripTags(num.text ?? "").Trim(), Marker = mk,
                    });
                }
            }
            return rows;
        }

        /// The nearest row-like ancestor of an attribute name: named *attributes_row or container, or with one of FM's
        /// attributes-row-number classes; one line high (a big '#container' around a whole column is not a row).
        static VisualElement RowOf(VisualElement nameEl, VisualElement block)
        {
            var e = nameEl.hierarchy.parent;
            for (int i = 0; i < 7 && !(e is null) && !Ui.Same(e, block); i++)
            {
                string n = "";
                try { n = e.name ?? ""; } catch { }
                if (n.EndsWith("attributes_row", StringComparison.Ordinal) || n == "container" || RowClass(e) != null)
                {
                    float h = 0f;
                    try { h = e.worldBound.height; } catch { }
                    return h <= 48f || float.IsNaN(h) ? e : null;
                }
                e = e.hierarchy.parent;
            }
            return null;
        }

        /// The first class of e starting with attributes-row-number (the row's own, or a key / preferable marker), or null.
        static string RowClass(VisualElement e, bool markerOnly = false)
        {
            try
            {
                var cl = e.classList;
                if (cl is null) return null;
                for (int i = 0; i < cl.Count; i++)
                {
                    string c = cl[i];
                    if (c == null || !c.StartsWith("attributes-row-number", StringComparison.Ordinal)) continue;
                    if (markerOnly && !c.StartsWith("attributes-row-number-", StringComparison.Ordinal)) continue;
                    return c;
                }
            }
            catch { }
            return null;
        }

        /// The key / preferable marker of a row (on the row itself, or on FM's switch element around it).
        static string MarkerOf(VisualElement row)
        {
            var m = RowClass(row, true);
            if (m != null) return m;
            var p = row.hierarchy.parent;
            return p is null ? null : RowClass(p, true);
        }

        /// The direct child of row that holds e (FM's number group), or null.
        static VisualElement ChildOf(VisualElement row, VisualElement e)
        {
            for (int i = 0; i < 14 && !(e is null); i++)
            {
                var p = e.hierarchy.parent;
                if (p is null) return null;
                if (Ui.Same(p, row)) return e;
                e = p;
            }
            return null;
        }

        static bool IsUnder(VisualElement e, VisualElement anc)
        {
            for (int i = 0; i < 16 && !(e is null); i++)
            {
                if (Ui.Same(e, anc)) return true;
                e = e.hierarchy.parent;
            }
            return false;
        }

        static Dictionary<string, string> _keys;

        /// FM's row label -> Model's attribute key ('Off The Ball' = Movement, 'Punching (Tendency)' = TendencyToPunch).
        static string KeyOf(string title)
        {
            if (_keys == null)
            {
                _keys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var a in Model.AllAttributes) _keys.TryAdd(a.Label, a.Key);
            }
            return !string.IsNullOrEmpty(title) && _keys.TryGetValue(title, out var k) ? k : null;
        }

        /// FM's text: an exact 1-20 value, or a scouting range 'a-b'. False for masks and anything else.
        static bool TryShown(string s, out int lo, out int hi)
        {
            lo = hi = -1;
            if (string.IsNullOrEmpty(s)) return false;
            s = s.Replace('–', '-').Replace('—', '-').Replace(" ", "");
            int dash = s.IndexOf('-', 1);
            if (dash > 0)
            {
                if (!int.TryParse(s.Substring(0, dash), out lo) || !int.TryParse(s.Substring(dash + 1), out hi)) return false;
                if (lo > hi) (lo, hi) = (hi, lo);
            }
            else if (int.TryParse(s, out lo)) hi = lo;
            else return false;
            return lo >= 1 && hi <= 20;
        }

        static bool Good(Rect r) => !float.IsNaN(r.x) && !float.IsNaN(r.width) && !float.IsInfinity(r.x) && !float.IsInfinity(r.width);

        /// An attribute name's natural width (FM may shorten it with "…" or stretch its box); its box width if unknown.
        static float NameWidth(TextElement name, float box)
        {
            try
            {
                float w = name.MeasureTextSize(name.text ?? "", 0f, VisualElement.MeasureMode.Undefined, 0f, VisualElement.MeasureMode.Undefined).x;
                if (w > 0f && !float.IsNaN(w)) return w;
            }
            catch { }
            return box;
        }

        // ------------------------------------------------------------ the labels

        static Label LabelIn(VisualElement group)
        {
            try
            {
                int n = group.hierarchy.childCount;
                for (int i = n - 1; i >= 0; i--)
                {
                    var c = group.hierarchy.ElementAt(i);
                    if (!(c is null) && c.name == LabelName) return c.TryCast<Label>();
                }
            }
            catch { }
            return null;
        }

        static void PaintRow(Row r, int proj, float fs, float slot)
        {
            var l = LabelIn(r.Group);
            bool fresh = l is null;
            if (fresh)
            {
                l = Th.Text("", fs, Th.Fm("#E6EDF3"), true);
                l.name = LabelName;
                l.pickingMode = PickingMode.Ignore;
                l.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.NoWrap);
                l.style.unityTextAlign = new StyleEnum<TextAnchor>(TextAnchor.MiddleLeft);
                l.style.marginLeft = new StyleLength(Gap);
                l.style.flexShrink = new StyleFloat(0f);
                l.style.flexGrow = new StyleFloat(0f);
                r.Group.hierarchy.Add(l);   // the last child of FM's number group, in its flow: after FM's number
            }
            else
            {
                // FM may have added a child to its group since (the training arrow): stay last
                try
                {
                    int n = r.Group.hierarchy.childCount;
                    if (n > 0 && !Ui.Same(r.Group.hierarchy.ElementAt(n - 1), l)) l.BringToFront();
                }
                catch { }
            }
            if (fresh || l.resolvedStyle.display != DisplayStyle.Flex) l.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.Flex);
            if (fresh || Math.Abs(l.resolvedStyle.width - slot) > 0.5f)
            {
                l.style.width = new StyleLength(slot);
                l.style.minWidth = new StyleLength(slot);
            }
            if (fresh || Math.Abs(l.resolvedStyle.fontSize - fs) > 0.1f) l.style.fontSize = new StyleLength(fs);
            string text = proj > 0 ? Th.G("›" + proj) : "";
            if (l.text != text) l.text = text;
            if (proj <= 0) return;
            var want = Colour(proj);
            if (fresh || l.resolvedStyle.color != want) l.style.color = new StyleColor(want);
        }

        /// Hide every label under the panel (display None: FM's panel looks as FM made it).
        static void Sweep(VisualElement panel)
        {
            if (panel is null) return;
            var list = UQueryExtensions.Query(panel, LabelName, null).ToList();
            for (int i = 0; i < list.Count; i++)
            {
                var e = list[i];
                if (e is null) continue;
                if (e.resolvedStyle.display != DisplayStyle.None) e.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
            }
            _dirty.Remove(panel.Pointer);
        }

        /// The panel may still show labels (also ProfileBadge's quick look between passes).
        internal static bool Painted(VisualElement panel) => _dirty.Count > 0 && !(panel is null) && _dirty.Contains(panel.Pointer);

        static void Hide(VisualElement panel, State st)
        {
            if (Painted(panel)) Sweep(panel);
            _state = st;
        }

        // ------------------------------------------------------------ colour

        /// The label's colour: the colour FM gives that number on this panel, so "›12" matches FM's own "12" (the user,
        /// 14 Dec: "›12" came out white beside FM's yellow "10"). Taken from FM's own numbers in this pass's rows - the same
        /// value if FM shows one; else, if FM's nearest numbers below and above have one colour, that colour (FM's colours go
        /// in steps, each colour one unbroken run of values - true for the Jonukas profiles and the built-in one - so a
        /// number between two numbers of one colour has it too, wherever FM's steps are); else a number of
        /// the same colour band of the skin's profile - and only when none is on the panel, Th.FmOwnAttr (the profile's colour as written, in Classic too). Never Th.FmStaffAttr here: that is
        /// NFHub's own pages' colour (lifted for the paper: the profile's 15 #920000 is written #BC625D on dark paper;
        /// NFHub's 4 steps in Classic), not FM's. The first 0.10.28 build also swapped to white on the key / preferable
        /// marker strokes (a contrast check against guessed light tints; the real strokes are dark and see-through) -
        /// removed: FM paints its own numbers there in the same colours.
        static Color Colour(int proj) => ColourOf(proj, out _);

        /// 0: FM's colour of that exact value on the panel; 1: between FM's nearest numbers below and above of one colour;
        /// 2: of a number in the same band of the skin's profile; 3: the skin profile's colour.
        static Color ColourOf(int proj, out int source)
        {
            if (_fmByValue.TryGetValue(proj, out var c)) { source = 0; return c; }
            int below = int.MinValue, above = int.MaxValue;
            foreach (int v in _fmByValue.Keys)
            {
                if (v < proj && v > below) below = v;
                if (v > proj && v < above) above = v;
            }
            if (below != int.MinValue && above != int.MaxValue)
            {
                var b = _fmByValue[below];
                if (Hex6(b) == Hex6(_fmByValue[above])) { source = 1; return b; }
            }
            if (_fmByBand.TryGetValue(Th.FmAttrBand(proj), out c)) { source = 2; return c; }
            source = 3;
            return Th.FmOwnAttr(proj);
        }

        /// FM's own number colours of this panel (exact numbers only: not ranges, not masks), read before painting; a
        /// capped log line says where the labels' colours came from (person id, counts and FM's value=colour pairs; no names).
        static void SampleFmColours(List<Row> rows, int[] proj, PersonData pd)
        {
            _fmByValue.Clear();
            _fmByBand.Clear();
            foreach (var r in rows)
            {
                if (r.Num is null || !TryShown(r.Shown, out int lo, out int hi) || lo != hi) continue;
                Color c;
                try { c = r.Num.resolvedStyle.color; } catch { continue; }
                if (c.a < 0.05f) continue;
                c.a = 1f;
                _fmByValue.TryAdd(lo, c);
                _fmByBand.TryAdd(Th.FmAttrBand(lo), c);
            }
            if (_colourLogs >= 6 || !_logged.Add("col/" + pd.Id)) return;
            _colourLogs++;
            int exact = 0, between = 0, band = 0, prof = 0;
            var seen = new HashSet<int>();
            foreach (int v in proj)
            {
                if (v <= 0 || !seen.Add(v)) continue;
                ColourOf(v, out int s);
                if (s == 0) exact++; else if (s == 1) between++; else if (s == 2) band++; else prof++;
            }
            var sb = new StringBuilder();
            foreach (var kv in _fmByValue.OrderByDescending(k => k.Key)) sb.Append(sb.Length > 0 ? " " : "").Append(kv.Key).Append("=").Append(Hex6(kv.Value));
            Log.W($"projection in profile: {pd.Id} label colours from FM's own numbers - {exact} values exact, {between} between two of one colour, {band} by band, {prof} from the skin profile; FM shows {sb}");
        }

        static string Hex6(Color c)
        {
            int B(float x) => (int)Math.Round(Math.Max(0f, Math.Min(1f, x)) * 255f);
            return $"#{B(c.r):X2}{B(c.g):X2}{B(c.b):X2}";
        }

        // ------------------------------------------------------------ capa.log (person ids and counts, no names)

        /// One line per person and outcome: what was found in FM's panel, so the first run in game tells.
        static void LogProfile(PersonData pd, State st, List<Row> rows, int compared, int agree, int masked, int unknown,
                               float fmSize, float fs, float slot, float minFree, int grow, Model.Input inp, string note = null)
        {
            if (_profileLogs >= 40 || !_logged.Add($"p/{pd.Id}/{st}")) return;
            _profileLogs++;
            try
            {
                var groups = new HashSet<IntPtr>();
                var marks = new SortedSet<string>();
                int marked = 0;
                foreach (var r in rows)
                {
                    groups.Add(r.Group.Pointer);
                    if (r.Marker != null) { marked++; marks.Add(r.Marker); }
                }
                var first = rows[0];
                string flex = "?";
                try { flex = first.Group.resolvedStyle.flexDirection.ToString(); } catch { }
                var sb = new StringBuilder("projection in profile: ");
                sb.Append(pd.Id).Append(' ').Append(st).Append(": found ").Append(rows.Count).Append(" rows (names ")
                  .Append(string.Join("/", rows.Take(3).Select(r => r.Title))).Append("), number groups ").Append(groups.Count)
                  .Append(", badge font ").Append(fmSize.ToString("0.#")).Append("px");
                if (fs > 0f) sb.Append(" -> label ").Append(fs.ToString("0.#")).Append("px, slot ").Append(slot.ToString("0")).Append("px");
                sb.Append("; row #").Append(first.El.name).Append(", number #").Append(first.Num.name)
                  .Append(", group ").Append(flex).Append(", marked rows ").Append(marked);
                if (marks.Count > 0) sb.Append(" (").Append(string.Join(", ", marks)).Append(')');
                sb.Append("; FM/memory agree ").Append(agree).Append('/').Append(compared)
                  .Append(", hidden by FM ").Append(masked).Append(", unknown ").Append(unknown)
                  .Append("; age ").Append(inp.Age).Append(", '").Append(inp.Pos).Append("' = ").Append(Model.GroupName(inp.Group))
                  .Append(", ").Append(grow).Append(" of ").Append(rows.Count).Append(" rows grow");
                if (!float.IsNaN(minFree) && minFree < float.MaxValue) sb.Append(", smallest gap ").Append(minFree.ToString("0")).Append("px");
                if (st == State.Mismatch) sb.Append(" - FM's numbers don't fit NFHub's memory: nothing painted");
                if (!string.IsNullOrEmpty(note)) sb.Append(" - ").Append(note);
                Log.W(sb.ToString());
            }
            catch (Exception e) { Log.ErrOnce("profile projection log", e); }
        }

        static void LogNoBlock(VisualElement panel)
        {
            if (_blockLogs >= 3 || !_logged.Add("noblock/" + _pd?.Id)) return;
            _blockLogs++;
            try
            {
                int badges = UQueryExtensions.Query(panel, "badge-text", null).ToList().Count;
                int rows = UQueryExtensions.Query(panel, null, "attributes-row-number").ToList().Count;
                Log.W($"projection in profile: no #PlayerAttributesBlock under the profile (another profile tab, or FM renamed it): " +
                      $"#badge-text {badges}, .attributes-row-number {rows} under the panel");
            }
            catch (Exception e) { Log.ErrOnce("profile projection log", e); }
        }

        /// No attribute rows found: a few of FM's numbers and names under the block, with their parents, to show
        /// what FM builds now.
        static void LogUnreadable(PersonData pd, VisualElement block)
        {
            if (_unreadLogs >= 3 || !_logged.Add("unread/" + pd.Id)) return;
            _unreadLogs++;
            try
            {
                var all = UQueryExtensions.Query(block).ToList();
                var nums = new List<string>();
                var words = new List<string>();
                for (int i = 0; i < all.Count && (nums.Count < 3 || words.Count < 3); i++)
                {
                    var te = all[i]?.TryCast<TextElement>();
                    var t = te is null ? null : Ui.StripTags(te.text ?? "").Trim();
                    if (string.IsNullOrEmpty(t) || t.Length > 30) continue;
                    bool num = TryShown(t, out _, out _);
                    var into = num ? nums : words;
                    if (into.Count >= 3) continue;
                    // a word only when it is an attribute name NFHub knows (nothing else of FM's screen goes to the log)
                    var sb = new StringBuilder(num || KeyOf(t) != null ? $"'{t}' " : "'…' ");
                    VisualElement e = te;
                    for (int d = 0; d < 4 && !(e is null); d++)
                    {
                        if (d > 0) sb.Append(" < ");
                        string n = "";
                        try { n = e.name ?? ""; } catch { }
                        sb.Append(n.Length > 0 ? "#" + n : e.GetIl2CppType().Name);
                        var c = RowClass(e);
                        if (c != null) sb.Append('.').Append(c);
                        e = e.hierarchy.parent;
                    }
                    into.Add(sb.ToString());
                }
                Log.W($"projection in profile: {pd.Id}: no attribute rows found under #PlayerAttributesBlock - numbers: {string.Join(" | ", nums)}; names: {string.Join(" | ", words)}");
            }
            catch (Exception e) { Log.ErrOnce("profile projection log", e); }
        }
    }
}
