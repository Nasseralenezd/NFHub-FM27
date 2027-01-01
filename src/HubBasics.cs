using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using UnityEngine.UIElements;

namespace FM27CAPA
{
    /// 0.10.29 (BASICS B, the user's pick "B - New style" for FILTERS' BASICS column): five section sheets in one scroll, each
    /// with a header bar ("N active · Clear" while it has filters on), compact range rows (a 116px label column, 84px
    /// steppers in a well), joined bars for the quick minimums and the one-of-a-few choices, drawn tick rows with a short
    /// hint, and a "?" that opens a fixed explanation under its row. Status and warnings stay on screen. Every filter's
    /// click, FIND keys, mode rule and note updater is the one from before (moved, not rewritten); only the layout and the
    /// look changed. Skin (dark and light paper) and Classic: every colour goes through Th.Hex, which gives the Skin token
    /// (Line, Well, Marker, MarkerEdge, Accent, Ink...) in Skin and the Classic colour otherwise.
    ///
    /// Display has three owners and never two on one element: the mode (_playerOnly / _notClub / _staffOnly) a wrapper, FIND
    /// (_searchRows) the element in it, a "?" the note fold in that. ShowModeSections and ApplyFilterSearch set their lists
    /// to Flex on every refresh, so a fold in one of those lists would open by itself.
    ///
    /// All delegates are made at the first build (IL2CPP keeps every one alive in _keep); painters change style and text only.
    static partial class Hub
    {
        const float BasicsLabelW = 116f;   // the label column of a range / stepper / choice row
        const float BasicsRowGap = 7f;     // a row's top margin in a section body
        const float QuickBarW = 184f, QuickBarH = 18f;   // CA / PA quick minimums: five joined buttons under the steppers
        const float ChoiceBarH = 22f;      // foot, CA change, contract: joined buttons that fill the row

        /// Lit text: the skin's strongest ink; Classic keeps its text colour (as PaintChip does).
        static Color BasicsStrong => Th.Skin ? Th.InkStrong : Txt;

        // ------------------------------------------------------------ section sheets

        sealed class BasicsSection
        {
            public string Title;
            public VisualElement Sheet, Body;
            public Label Count;
            public Button Clear;
            public Func<int> Active;            // the section's active filters in the shown mode (null: no count, PRESETS)
            public int RowsFrom;                // _searchRows index where its rows start (EndBasicsSheet)
            public readonly List<VisualElement> Rows = new();   // its FIND rows (and MY PRESETS' cells): any shown keeps it shown
            public int Shown = -1;              // the count painted last
        }

        static readonly List<BasicsSection> _basicsSecs = new();

        /// A section sheet: 1px line border, faint fill, a 22px header bar (small-caps title; "N active" and Clear at the
        /// right while the section has filters on), a body (1px 9px 9px). Rows go into sec.Body; EndBasicsSheet closes it.
        static BasicsSection BasicsSheet(string title, Func<int> active, Action clear)
        {
            var sec = new BasicsSection { Title = title, Active = active };
            var sheet = new VisualElement();
            Ui.Column(sheet);
            Ui.Box(sheet, Th.Hex("#FFFFFF", 0.025f), 0f, Th.Hex("#FFFFFF", 0.15f), 1f);
            Ui.Margin(sheet, 0f, 6f, 0f, 0f);
            sheet.style.flexShrink = new StyleFloat(0f);
            var head = new VisualElement();
            Ui.Row(head);
            Ui.Box(head, Th.Hex("#FFFFFF", 0.06f), 0f);
            head.style.borderBottomWidth = new StyleFloat(1f);
            head.style.borderBottomColor = new StyleColor(Th.Hex("#FFFFFF", 0.15f));
            head.style.height = new StyleLength(22f);
            head.style.flexShrink = new StyleFloat(0f);
            Ui.Pad(head, 9f, 0f);
            var t = Th.Text(title, 12f, Dim, true);   // capitals: the skin's caption font
            t.style.flexGrow = new StyleFloat(1f);
            t.style.flexShrink = new StyleFloat(1f);
            head.Add(t);
            if (clear != null)
            {
                sec.Count = Th.Text("", 12f, Gold, true);   // Skin: the accent blue; Classic: gold
                Th.Font(sec.Count, Th.FontCaps);
                sec.Count.style.flexShrink = new StyleFloat(0f);
                sec.Count.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
                head.Add(sec.Count);
                var b = Btn("Clear", () => ClearBasicsSection(sec, clear), -1f, 12f);
                Ui.Box(b, Color.clear, 0f);
                b.style.color = new StyleColor(Gold);   // Classic: gold text, no box
                Th.Link(b);                              // Skin: text only, the accent
                Ui.Pad(b, 0f, 0f);
                Ui.Margin(b, 8f, 0f, 0f, 0f);
                b.style.flexShrink = new StyleFloat(0f);
                b.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
                sec.Clear = b;
                head.Add(b);
            }
            sheet.Add(head);
            var body = new VisualElement();
            Ui.Column(body);
            var s = body.style;
            s.paddingLeft = new StyleLength(9f); s.paddingRight = new StyleLength(9f);
            s.paddingTop = new StyleLength(1f); s.paddingBottom = new StyleLength(9f);
            sheet.Add(body);
            sec.Sheet = sheet;
            sec.Body = body;
            sec.RowsFrom = _searchRows.Count;
            return sec;
        }

        /// The section's FIND rows are the Searchables made while its body was built.
        static VisualElement EndBasicsSheet(BasicsSection sec)
        {
            for (int i = sec.RowsFrom; i < _searchRows.Count; i++) sec.Rows.Add(_searchRows[i].e);
            _basicsSecs.Add(sec);
            return sec.Sheet;
        }

        /// A section's Clear: its filters back to NewFilters()' values (as its count has them), then the query.
        static void ClearBasicsSection(BasicsSection sec, Action clear)
        {
            try
            {
                clear();
                _logQuery = "clear " + sec.Title.ToLowerInvariant();
                FiltersChanged("clear " + sec.Title);
            }
            catch (Exception e) { Log.ErrOnce("NFHub basics clear", e); }
        }

        /// "N active" and Clear: RebuildChips (every query: the steppers only re-query) and the refreshers.
        static void PaintBasicsCounts()
        {
            try
            {
                foreach (var sec in _basicsSecs)
                {
                    if (sec.Active == null || sec.Count is null) continue;
                    int n = Math.Max(0, sec.Active());
                    if (n == sec.Shown) continue;
                    sec.Shown = n;
                    var d = new StyleEnum<DisplayStyle>(n > 0 ? DisplayStyle.Flex : DisplayStyle.None);
                    sec.Count.style.display = d;
                    sec.Clear.style.display = d;
                    if (n > 0) sec.Count.text = n + " active";
                }
            }
            catch (Exception e) { Log.ErrOnce("NFHub basics counts", e); }
        }

        /// ApplyFilterSearch, after the rows and MY PRESETS: a sheet shows while FIND is empty, or while any of its rows is
        /// shown - by FIND and by its mode wrapper inside the sheet ("foot" in STAFF matches a row the mode hides).
        static void ShowBasicsSections(string q)
        {
            try
            {
                foreach (var sec in _basicsSecs)
                {
                    bool show = q.Length == 0;
                    if (!show) foreach (var r in sec.Rows) if (ShownWithin(r, sec.Sheet)) { show = true; break; }
                    sec.Sheet.style.display = new StyleEnum<DisplayStyle>(show ? DisplayStyle.Flex : DisplayStyle.None);
                }
            }
            catch (Exception e) { Log.ErrOnce("NFHub basics sections", e); }
        }

        /// No element from e up to (not including) top is set to display none. Inline style: ApplyFilterSearch set it this
        /// frame, the resolved style follows only at the next layout.
        static bool ShownWithin(VisualElement e, VisualElement top)
        {
            var x = e;
            for (int i = 0; i < 16 && !(x is null); i++, x = x.parent)
            {
                if (Ui.Same(x, top)) return true;
                if (x.style.display.value == DisplayStyle.None) return false;
            }
            return true;
        }

        /// The mode owns the wrapper; FIND (or a "?") owns what is in it.
        static VisualElement BasicsModeWrap(List<VisualElement> modeList, VisualElement inner)
        {
            var w = new VisualElement();
            w.Add(inner);
            modeList.Add(w);
            return w;
        }

        // ------------------------------------------------------------ small parts

        /// A row in a section body: a top margin; centred, or tops lined up (tick rows: their hints wrap).
        static VisualElement BasicsLine(float top, bool center = true)
        {
            var row = new VisualElement();
            Ui.Row(row, center);
            if (!center) row.style.alignItems = new StyleEnum<Align>(Align.FlexStart);
            Ui.Margin(row, 0f, top, 0f, 0f);
            return row;
        }

        static VisualElement BasicsGap(float w)
        {
            var g = new VisualElement { pickingMode = PickingMode.Ignore };
            g.style.width = new StyleLength(w);
            g.style.flexShrink = new StyleFloat(0f);
            return g;
        }

        /// 11px dim text that wraps (hints, short leads, the end lines).
        static Label BasicsHint(string text)
        {
            var l = Th.Text(text, 11f, Dim);
            l.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.Normal);
            return l;
        }

        /// A note's text behind a "?" (the same look as a hint; NoteFold gives it its box).
        static Label BasicsNote(string text) => BasicsHint(text);

        /// A caption in small caps (personality groups, MY PRESETS).
        static Label BasicsCaption(string text)
        {
            var l = Th.Text(text, 11f, Dim, true);
            Ui.Margin(l, 0f, 8f, 0f, 3f);
            return l;
        }

        /// A chip in BASICS (personality labels, presets): font 12, 6 x 1 padding, 3px apart. PaintChip keeps these.
        static void BasicsChip(Button b)
        {
            b.style.fontSize = new StyleLength(12f);
            Ui.Pad(b, 6f, 1f);
            Ui.Margin(b, 0f, 0f, 3f, 3f);
        }

        // ------------------------------------------------------------ compact steppers (Stepper's look, compact = true)

        /// The stepper's row as an 84px well (− 20, the number box 44, + 20) with a line under it; − and + without a box,
        /// in the soft ink. Only the look: the TextField keeps its name and NumBox (FocusedNumBox walks up from the inner
        /// text element to it), the buttons keep their repeating Clickable.
        static void CompactStepper(VisualElement row, Button minus, TextField box, Button plus)
        {
            try
            {
                row.style.width = new StyleLength(84f);
                row.style.height = new StyleLength(24f);
                row.style.flexShrink = new StyleFloat(0f);
                row.style.alignItems = new StyleEnum<Align>(Align.Center);
                Ui.Box(row, Th.Hex("#0D1117"), 0f);
                row.style.borderBottomWidth = new StyleFloat(1f);
                row.style.borderBottomColor = new StyleColor(Th.Hex("#FFFFFF", 0.35f));
                foreach (var b in new[] { minus, plus })
                {
                    Ui.Box(b, Color.clear, 0f);
                    Ui.Pad(b, 0f, 0f);
                    Ui.Margin(b, 0f, 0f, 0f, 0f);
                    b.style.width = new StyleLength(20f);
                    b.style.flexShrink = new StyleFloat(0f);
                    b.style.alignSelf = new StyleEnum<Align>(Align.Stretch);
                    b.style.unityTextAlign = new StyleEnum<TextAnchor>(TextAnchor.MiddleCenter);
                    b.style.color = new StyleColor(Dim);
                }
                Ui.Margin(box, 0f, 0f, 0f, 0f);
                box.style.width = new StyleLength(44f);
                box.style.flexShrink = new StyleFloat(0f);
                box.style.fontSize = new StyleLength(15f);
                box.style.color = new StyleColor(BasicsStrong);
                var input = Ui.Q(box, null, "unity-text-input") ?? Ui.Q(box, "unity-text-input", null);
                if (!(input is null))
                {
                    Ui.Box(input, Color.clear, 0f);   // the well is the box now (StyleInput / Th.Input gave it one of its own)
                    Ui.Pad(input, 0f, 1f);
                    Ui.Margin(input, 0f, 0f, 0f, 0f);
                    input.style.color = new StyleColor(BasicsStrong);
                    // light paper: Th.Input gave Unity's inner text element an inline Ink of its own, which beats the input's
                    var inner = UQueryExtensions.Query(input, null, "unity-text-element").ToList();
                    for (int i = 0; i < inner.Count; i++) if (!(inner[i] is null)) inner[i].style.color = new StyleColor(BasicsStrong);
                    Th.Font(input, Th.FontCaps);   // the skin's Barlow SemiBold, as the mockup's numbers (digits: no capitals to make)
                    input.style.fontSize = new StyleLength(15f);   // inline: the font class may carry a size of its own
                }
            }
            catch (Exception e) { Log.ErrOnce("NFHub compact stepper", e); }
        }

        // ------------------------------------------------------------ joined bars (quick minimums, choices)

        /// A button of a joined bar: no margins, touching its neighbours. width > 0: fixed (the quick minimums); else the
        /// buttons share the bar evenly.
        static void JoinedButton(Button b, float width, float height)
        {
            Ui.Margin(b, 0f, 0f, 0f, 0f);
            Ui.Pad(b, 2f, 0f);
            b.style.height = new StyleLength(height);
            b.style.fontSize = new StyleLength(12f);
            b.style.unityTextAlign = new StyleEnum<TextAnchor>(TextAnchor.MiddleCenter);
            b.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.NoWrap);
            b.style.overflow = new StyleEnum<Overflow>(Overflow.Hidden);
            if (width > 0f)
            {
                b.style.width = new StyleLength(width);
                b.style.flexShrink = new StyleFloat(0f);
            }
            else
            {
                b.style.flexGrow = new StyleFloat(1f);
                b.style.flexShrink = new StyleFloat(1f);
                b.style.flexBasis = new StyleLength(0f);
                b.style.minWidth = new StyleLength(0f);
            }
        }

        /// One painter per bar: shared edges must not double, so every button gets a left edge except after the lit one,
        /// the last one a right edge, the lit one all four (UI Toolkit has no z-index); only the outer corners are round.
        /// choice: the lit first button ("Any", "Off") is neutral, not blue - blue always means a filter is on.
        static void PaintJoined(Button[] bs, int lit, bool choice)
        {
            try
            {
                int n = bs.Length;
                for (int i = 0; i < n; i++)
                {
                    var b = bs[i];
                    if (b is null) continue;
                    bool on = i == lit;
                    Color fill, edge, ink;
                    if (on && !(choice && i == 0)) { fill = Th.Hex("#F5C542", 0.25f); edge = Th.Hex("#F5C542", 0.8f); ink = BasicsStrong; }   // Skin: Marker / MarkerEdge
                    else if (on) { fill = Th.Skin ? Th.Line(0.13f) : Ui.Hex("#FFFFFF", 0.12f); edge = Th.Hex("#FFFFFF", 0.24f); ink = BasicsStrong; }
                    // unlit: no fill in both looks (Classic too: its 12% neutral must read apart from an unlit button)
                    else { fill = Color.clear; edge = Th.Hex("#FFFFFF", Th.Skin ? 0.24f : 0.16f); ink = Txt; }
                    Ui.Box(b, fill, 0f, edge, 1f);
                    var s = b.style;
                    var left = new StyleLength(i == 0 ? 3f : 0f);
                    var right = new StyleLength(i == n - 1 ? 3f : 0f);
                    s.borderTopLeftRadius = left; s.borderBottomLeftRadius = left;
                    s.borderTopRightRadius = right; s.borderBottomRightRadius = right;
                    s.borderLeftWidth = new StyleFloat(i > 0 && i - 1 == lit ? 0f : 1f);
                    s.borderRightWidth = new StyleFloat(i == n - 1 || on ? 1f : 0f);
                    s.color = new StyleColor(ink);
                }
            }
            catch (Exception e) { Log.ErrOnce("NFHub joined bar", e); }
        }

        /// A one-of-a-few choice as a joined bar (BASICS' LabeledChoices: the same click - set, then FiltersChanged).
        /// labelAbove: the label on its own line and the bar across the body (Contract ends within); else the label column
        /// and the bar filling the rest of the row.
        static VisualElement ChoiceBar(string label, string[] options, Func<int> get, Action<int> set, bool labelAbove = false)
        {
            var bar = new VisualElement();
            Ui.Row(bar, center: false);
            bar.style.alignItems = new StyleEnum<Align>(Align.Stretch);
            var btns = new Button[options.Length];
            for (int i = 0; i < options.Length; i++)
            {
                int oi = i;
                btns[i] = Btn(options[i], () =>
                {
                    try { set(oi); FiltersChanged(label); }
                    catch (Exception e) { Log.ErrOnce("NFHub basics choice", e); }
                }, -1f, 12f);
                JoinedButton(btns[i], -1f, ChoiceBarH);
                bar.Add(btns[i]);
            }
            _refreshers.Add(() => PaintJoined(btns, get(), true));
            PaintJoined(btns, -1, true);
            if (labelAbove)
            {
                var box = new VisualElement();
                Ui.Column(box);
                Ui.Margin(box, 0f, 0f, 0f, 0f);
                box.Add(Th.Text(label, 13f, Txt));
                Ui.Margin(bar, 0f, 4f, 0f, 0f);
                box.Add(bar);
                return box;
            }
            var row = BasicsLine(BasicsRowGap);
            var l = Th.Text(label, 13f, Txt);
            l.style.width = new StyleLength(BasicsLabelW);
            l.style.flexShrink = new StyleFloat(0f);
            row.Add(l);
            bar.style.flexGrow = new StyleFloat(1f);
            bar.style.flexShrink = new StyleFloat(1f);
            bar.style.minWidth = new StyleLength(0f);
            row.Add(bar);
            return row;
        }

        // ------------------------------------------------------------ tick rows

        /// A switch as a drawn tick (14px square) with its label and a short hint under it. A Button made by Btn (a number
        /// being typed counts first; the delegate is kept), its own box cleared; every child lets the click through. The
        /// click is the switch's own code from before, in a try. half: two share a row (flex 1 1 0).
        static Button TickRow(string label, Label hint, Action onClick, Func<bool> on, bool half = false)
        {
            var b = Btn("", () =>
            {
                try { onClick(); }
                catch (Exception e) { Log.ErrOnce("NFHub basics switch", e); }
            }, -1f, 13f);
            Ui.Box(b, Color.clear, 0f);
            Ui.Pad(b, 0f, 0f);
            Ui.Margin(b, 0f, 0f, 0f, 0f);
            var s = b.style;
            s.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            s.alignItems = new StyleEnum<Align>(Align.FlexStart);
            s.justifyContent = new StyleEnum<Justify>(Justify.FlexStart);
            s.flexGrow = new StyleFloat(1f);
            s.flexShrink = new StyleFloat(1f);
            if (half) s.flexBasis = new StyleLength(0f);
            s.minWidth = new StyleLength(0f);
            var tick = new VisualElement { name = "nfhub-tick", pickingMode = PickingMode.Ignore };
            tick.style.width = new StyleLength(14f);
            tick.style.height = new StyleLength(14f);
            tick.style.flexShrink = new StyleFloat(0f);
            Ui.Margin(tick, 0f, 2f, 8f, 0f);
            b.Add(tick);
            var text = new VisualElement { pickingMode = PickingMode.Ignore };
            Ui.Column(text);
            text.style.flexGrow = new StyleFloat(1f);
            text.style.flexShrink = new StyleFloat(1f);
            text.style.minWidth = new StyleLength(0f);
            var l = Th.Text(label, 13f, Txt);
            PlainText(l);
            text.Add(l);
            if (!(hint is null)) { PlainText(hint); text.Add(hint); }
            b.Add(text);
            _refreshers.Add(() => PaintTick(tick, on()));
            PaintTick(tick, false);
            return b;
        }

        /// Text inside a button: left and top aligned (a Button centres its text, and its children inherit that), wrapping,
        /// and not taking the click.
        static void PlainText(Label l)
        {
            l.pickingMode = PickingMode.Ignore;
            l.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.Normal);
            l.style.unityTextAlign = new StyleEnum<TextAnchor>(TextAnchor.UpperLeft);
            l.style.flexShrink = new StyleFloat(1f);
            l.style.minWidth = new StyleLength(0f);
        }

        /// On: the marker's edge colour, filled (Classic: gold). Off: an empty well with a line (Classic: dark, white line).
        static void PaintTick(VisualElement tick, bool on)
        {
            try
            {
                Ui.Box(tick, on ? Th.Hex("#F5C542", 0.8f) : Th.Hex("#0D1117"), 2f, on ? Th.Hex("#F5C542", 0.8f) : Th.Hex("#FFFFFF", 0.42f), 1f);
            }
            catch (Exception e) { Log.ErrOnce("NFHub basics tick", e); }
        }

        // ------------------------------------------------------------ "?" notes

        static readonly List<(Button q, VisualElement fold)> _basicsQs = new();
        static int _basicsQOpen = -1;   // the open one (-1: none; all start closed)

        /// A fold under a row for a fixed explanation: the well, a 2px accent line at the left, 11px soft text. Its display is
        /// the "?"'s alone (never in a mode or FIND list).
        static VisualElement NoteFold(Label text)
        {
            var f = new VisualElement();
            Ui.Column(f);
            Ui.Box(f, Th.Hex("#0D1117"), 0f);
            f.style.borderLeftWidth = new StyleFloat(2f);
            f.style.borderLeftColor = new StyleColor(Gold);   // Skin: the accent blue; Classic: gold
            Ui.Pad(f, 8f, 5f);
            Ui.Margin(f, 0f, 6f, 0f, 0f);
            text.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.Normal);
            f.Add(text);
            f.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
            return f;
        }

        /// The small "?" at a row's right that opens / closes its fold (one open at a time).
        static Button QButton(VisualElement fold)
        {
            int qi = _basicsQs.Count;
            var b = Btn("?", () => ToggleBasicsQ(qi), 18f, 11f);
            Ui.Pad(b, 0f, 0f);
            Ui.Margin(b, 6f, 0f, 0f, 0f);
            b.style.height = new StyleLength(18f);
            b.style.minHeight = new StyleLength(18f);
            b.style.flexShrink = new StyleFloat(0f);
            b.style.unityTextAlign = new StyleEnum<TextAnchor>(TextAnchor.MiddleCenter);
            _basicsQs.Add((b, fold));
            PaintQ(b, false);
            return b;
        }

        static void ToggleBasicsQ(int i)
        {
            try
            {
                _basicsQOpen = _basicsQOpen == i ? -1 : i;
                PaintBasicsQs();
            }
            catch (Exception e) { Log.ErrOnce("NFHub basics note", e); }
        }

        static void PaintBasicsQs()
        {
            try
            {
                for (int i = 0; i < _basicsQs.Count; i++)
                {
                    var (b, fold) = _basicsQs[i];
                    bool on = i == _basicsQOpen;
                    fold.style.display = new StyleEnum<DisplayStyle>(on ? DisplayStyle.Flex : DisplayStyle.None);
                    PaintQ(b, on);
                }
            }
            catch (Exception e) { Log.ErrOnce("NFHub basics notes paint", e); }
        }

        /// "?" off: a line box, soft ink; on (its note open): the chip's lit look.
        static void PaintQ(Button b, bool on)
        {
            Ui.Box(b, on ? Th.Hex("#F5C542", 0.25f) : Color.clear, 3f, on ? Th.Hex("#F5C542", 0.8f) : Th.Hex("#FFFFFF", 0.24f), 1f);
            b.style.color = new StyleColor(on ? BasicsStrong : Dim);
        }

        /// A short lead line with a "?" at its right and the whole note folded under it.
        static VisualElement LeadWithNote(string lead, Label note)
        {
            var box = new VisualElement();
            Ui.Column(box);
            var row = BasicsLine(BasicsRowGap);
            var l = BasicsHint(lead);
            l.style.flexGrow = new StyleFloat(1f);
            l.style.flexShrink = new StyleFloat(1f);
            l.style.minWidth = new StyleLength(0f);
            row.Add(l);
            var fold = NoteFold(note);
            row.Add(QButton(fold));
            box.Add(row);
            box.Add(fold);
            return box;
        }

        /// A stepper row's short tail and its "?" (the fold goes under the row, where the caller puts it).
        static VisualElement TailWithQ(string tail, VisualElement fold)
        {
            var w = new VisualElement();
            Ui.Row(w);
            w.style.flexGrow = new StyleFloat(1f);
            w.style.flexShrink = new StyleFloat(1f);
            w.style.minWidth = new StyleLength(0f);
            var t = BasicsHint(tail);
            t.style.flexGrow = new StyleFloat(1f);
            t.style.flexShrink = new StyleFloat(1f);
            t.style.minWidth = new StyleLength(0f);
            Ui.Margin(t, 8f, 0f, 0f, 0f);
            w.Add(t);
            w.Add(QButton(fold));
            return w;
        }

        // ------------------------------------------------------------ the sections

        /// AGE · ABILITY (every mode): age with its note, CA and PA with their quick minimums, growth; players also FM
        /// underrates and preferred foot.
        static VisualElement BuildBasicsAge()
        {
            var sec = BasicsSheet("AGE · ABILITY", () =>
                (F.AgeMin > 14 || F.AgeMax < AgeTop ? 1 : 0) + (F.CaMin > 1 || F.CaMax < 200 ? 1 : 0) + (F.PaMin > 1 || F.PaMax < 200 ? 1 : 0)
                + (F.GrowthMin > 0 ? 1 : 0) + (_staffMode ? 0 : (F.UnderMin > 0 ? 1 : 0) + (F.Foot != 0 ? 1 : 0)),
                () =>
                {
                    F.AgeMin = 14; F.AgeMax = AgeTop;   // staff: 90
                    F.CaMin = 1; F.CaMax = 200;
                    F.PaMin = 1; F.PaMax = 200;
                    F.GrowthMin = 0;
                    if (!_staffMode) { F.UnderMin = 0; F.Foot = 0; }   // what the count has (players only)
                });
            var b = sec.Body;
            b.Add(Searchable(Range("Age", () => F.AgeMin, v => F.AgeMin = v, () => F.AgeMax, v => F.AgeMax = v, 1, 14, () => AgeTop, null, true), "age young old years"));
            _ageNote = Th.Text("Ages start once FM has shown a player list (the in-game date comes from it).", 11f, Th.Hex("#F0A04B"));
            _ageNote.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.Normal);
            Ui.Margin(_ageNote, 0f, 4f, 0f, 0f);
            b.Add(_ageNote);   // UpdateStatus shows it while there is no in-game date
            b.Add(Searchable(Range("CA", () => F.CaMin, v => F.CaMin = v, () => F.CaMax, v => F.CaMax = v, 1, 1, 200, AbilityQuick, true), "ca current ability"));
            b.Add(Searchable(Range("PA", () => F.PaMin, v => F.PaMin = v, () => F.PaMax, v => F.PaMax = v, 1, 1, 200, AbilityQuick, true), "pa potential ability"));

            // growth (every mode); players stop growing at 28 (Model.GrowthEndAge): their tail and note only - staff ability
            // grows with experience at any age
            var grow = new VisualElement();
            Ui.Column(grow);
            var gRow = LabeledStepper("Growth (PA−CA) +", () => F.GrowthMin, v => F.GrowthMin = v, 1, 0, 100, compact: true);
            var gFold = NoteFold(BasicsNote($"players {Model.GrowthEndAge}+ count as no growth: FM's own potential estimate equals their current ability"));
            var gTail = TailWithQ($"players {Model.GrowthEndAge}+ count as 0", gFold);
            _playerOnly.Add(gTail);
            gRow.Add(gTail);
            grow.Add(gRow);
            grow.Add(BasicsModeWrap(_playerOnly, gFold));   // mode the wrapper, the "?" the fold
            // the growth stepper's own keys from before (its note's extra "age old" pointed at a note shown on its own; the
            // note is behind this row's "?" now, so "age" / "old" find the Age range alone again, and nothing in STAFF)
            b.Add(Searchable(grow, "growth room improve potential +/-"));

            // FM underrates (players)
            var under = new VisualElement();
            Ui.Column(under);
            var uRow = LabeledStepper("FM underrates +", () => F.UnderMin, v => F.UnderMin = v, 1, 0, 100, compact: true);
            var uFold = NoteFold(BasicsNote($"true PA minus the PA FM's scouts believe in (the FM PA column); players under {Model.GrowthEndAge} only"));
            uRow.Add(TailWithQ($"under {Model.GrowthEndAge} only", uFold));
            under.Add(uRow);
            under.Add(uFold);
            b.Add(BasicsModeWrap(_playerOnly, Searchable(under, "fm underrates underrated perceived estimate scout hidden gem")));

            var foot = ChoiceBar("Preferred foot", FootNames, () => F.Foot, v => F.Foot = v);
            b.Add(BasicsModeWrap(_playerOnly, Searchable(foot, "foot left right either two footed both weak")));
            EndBasicsSheet(sec);
            // the amber age warning stays on screen whatever FIND says (as before 0.10.29): while UpdateStatus shows it, it
            // counts as a shown row of its sheet
            sec.Rows.Add(_ageNote);
            return sec.Sheet;
        }

        /// Two FIND key strings of a row that holds two filters: joined with " | " (Fold keeps it), so a query can't match
        /// across the seam ("status loan") and show the row with neither filter in it.
        static string BothKeys(string a, string b) => a + " | " + b;

        const string NewgenFindKeys = "newgen newgens regen regens youth intake academy generated made by fm not database";

        /// CA CHANGE · YOUTH (players and CLUB): CA change (HubRisers.cs), then Newgens only | New youth (HubIntake.cs).
        static VisualElement BuildBasicsChange()
        {
            var sec = BasicsSheet("CA CHANGE · YOUTH", () => _staffMode ? 0 : (F.ChangeDir != 0 ? 1 : 0) + (F.Newgens ? 1 : 0) + (F.Intake ? 1 : 0),
                () =>
                {
                    ClearChange();   // the chip's ×: off as NewFilters has it, and a CHANGE sort goes back
                    F.Newgens = false;
                    F.Intake = false;
                });
            var b = sec.Body;
            b.Add(BuildChangeFilters());
            // 0.10.22: newgens only (the players FM made in the save: PlayerInfo.Newgen); 0.10.28: New youth, the intake radar's filter
            var pair = BasicsLine(9f, false);
            var ng = TickRow("Newgens only", BasicsHint("made by FM in this save, marked N"),
                             () => { F.Newgens = !F.Newgens; FiltersChanged("newgens"); }, () => F.Newgens, half: true);
            pair.Add(Searchable(ng, NewgenFindKeys));
            pair.Add(BasicsGap(8f));
            pair.Add(BuildIntakeFilter(out var youthFold));
            b.Add(Searchable(pair, BothKeys(NewgenFindKeys, IntakeFindKeys)));   // the row goes when FIND shows neither
            b.Add(youthFold);
            return EndBasicsSheet(sec);
        }

        /// CLUB · CONTRACT (players and CLUB): Free agents only and Too good for club (not in CLUB: every player has the club),
        /// the listings, loans, contract end.
        static VisualElement BuildBasicsClub()
        {
            var sec = BasicsSheet("CLUB · CONTRACT", () => _staffMode ? 0
                    : (F.FreeAgents && !OneClub ? 1 : 0) + (F.TooGood && !OneClub ? 1 : 0) + (F.TransferListed ? 1 : 0) + (F.LoanListed ? 1 : 0)
                      + (F.Loans != 0 ? 1 : 0) + (F.ContractMonths > 0 ? 1 : 0),
                () =>
                {
                    if (!OneClub) { F.FreeAgents = false; F.TooGood = false; }   // CLUB doesn't count them (not applied there)
                    F.TransferListed = false;
                    F.LoanListed = false;
                    F.Loans = 0;
                    F.ContractMonths = 0;
                });
            var b = sec.Body;
            var freeLine = BasicsLine(8f, false);
            freeLine.Add(TickRow("Free agents only", BasicsHint("no club · turns the club, listing and loan filters off"),
                () => { F.FreeAgents = !F.FreeAgents; if (F.FreeAgents) { F.Clubs.Clear(); F.Leagues.Clear(); F.LoanListed = F.TransferListed = false; if (F.Loans == 1) F.Loans = 0; F.TooGood = false; } FiltersChanged("free agents"); },
                () => F.FreeAgents));
            b.Add(BasicsModeWrap(_notClub, Searchable(freeLine, "free agent agents unattached no club without contract")));   // CLUB: every player has the club
            // 0.10.28: Too good for club (HubTooGood.cs); it and Free agents only switch each other off. CLUB: hidden and not
            // applied, like Free agents only
            b.Add(BasicsModeWrap(_notClub, BuildTooGoodFilter()));

            // transfer / loan listings (0.9.22: transfer listed): both on = listed both ways
            const string transferKeys = "transfer listed for sale selling available transfer status", loanKeys = "loan listed for loan available transfer status";
            var lists = BasicsLine(BasicsRowGap, false);
            lists.Add(Searchable(TickRow("Transfer listed", BasicsHint("for sale by their club"),
                () => { F.TransferListed = !F.TransferListed; if (F.TransferListed) { F.FreeAgents = false; MemReader.RefreshListedIfOlderThan(15); } FiltersChanged("transfer listed"); },
                () => F.TransferListed, half: true), transferKeys));
            lists.Add(BasicsGap(8f));
            lists.Add(Searchable(TickRow("Listed for loan", BasicsHint("their club offers them on loan"),
                () => { F.LoanListed = !F.LoanListed; if (F.LoanListed) { F.FreeAgents = false; MemReader.RefreshListedIfOlderThan(15); } FiltersChanged("listed for loan"); },
                () => F.LoanListed, half: true), loanKeys));
            b.Add(Searchable(lists, BothKeys(transferKeys, loanKeys)));

            // 0.10.17: players out on loan now (another club holds the contract), only them or none of them (F.Loans 1 / 2:
            // both can be off - ticks, not radios)
            const string onLoanKeys = "on loan out on loan loanee loaned parent club borrowed", noLoanKeys = "on loan out on loan loanee loaned hide no loan players";
            var loans = BasicsLine(BasicsRowGap, false);
            loans.Add(Searchable(TickRow("Out on loan", BasicsHint("playing for another club now"),
                () => { F.Loans = F.Loans == 1 ? 0 : 1; if (F.Loans == 1) F.FreeAgents = false; FiltersChanged("out on loan"); },
                () => F.Loans == 1, half: true), onLoanKeys));
            loans.Add(BasicsGap(8f));
            loans.Add(Searchable(TickRow("Hide players out on loan", BasicsHint("loanees left out"),
                () => { F.Loans = F.Loans == 2 ? 0 : 2; FiltersChanged("no players out on loan"); },
                () => F.Loans == 2, half: true), noLoanKeys));
            b.Add(Searchable(loans, BothKeys(onLoanKeys, noLoanKeys)));
            var listNote = BasicsHint("Listings are read again each time NFHub opens.");
            Ui.Margin(listNote, 0f, 4f, 0f, 0f);
            b.Add(Searchable(listNote, "loan listed for loan available transfer listed for sale status"));

            var contract = new VisualElement();
            Ui.Column(contract);
            var rule = new VisualElement { pickingMode = PickingMode.Ignore };
            rule.style.height = new StyleLength(1f);
            rule.style.backgroundColor = new StyleColor(Th.Hex("#FFFFFF", 0.15f));
            Ui.Margin(rule, 0f, 9f, 0f, 8f);
            contract.Add(rule);
            contract.Add(ChoiceBar("Contract ends within", ContractNames,
                () => Math.Max(0, Array.IndexOf(ContractChoices, F.ContractMonths)), v => F.ContractMonths = ContractChoices[v], labelAbove: true));
            _contractNote = Th.Text("", 11f, Dim);
            _contractNote.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.Normal);
            Ui.Margin(_contractNote, 0f, 4f, 0f, 0f);
            contract.Add(_contractNote);
            _refreshers.Add(UpdateContractNote);
            b.Add(Searchable(contract, "contract expiry expiring ends end free transfer bosman pre contract"));
            return EndBasicsSheet(sec);
        }

        /// PRESETS (every mode; no count): the built-in presets of the mode as small chips, then MY PRESETS.
        static VisualElement BuildBasicsPresets()
        {
            var sec = BasicsSheet("PRESETS", null, null);
            var b = sec.Body;
            var pp = PresetRow(PlayerPresets, compact: true);
            Ui.Margin(pp, 0f, 8f, 0f, 0f);
            _playerOnly.Add(pp);
            b.Add(pp);
            var sp = PresetRow(StaffPresets, compact: true);
            Ui.Margin(sp, 0f, 8f, 0f, 0f);
            _staffOnly.Add(sp);
            b.Add(sp);
            b.Add(BuildMyPresets());   // 0.10.28: the user's own presets (D3: under PRESETS; the kind is PaintMyPresets' job)
            EndBasicsSheet(sec);
            foreach (var cell in _myCell) if (!(cell is null)) sec.Rows.Add(cell);   // FIND on MY PRESETS: PaintMyPresets shows the cells
            return sec.Sheet;
        }

        // ------------------------------------------------------------ the width line (once per mode per FM run)

        static readonly List<(string title, VisualElement col)> _filterCols = new();   // FilterColumn adds every column
        static VisualElement _filterColsRow;
        static readonly bool[] _layoutLogged = new bool[ModeCount];
        static float _layoutSince = -1f;   // when this open (or mode) was first seen by FilterPanelTick
        static int _layoutMode = -1;
        static readonly StringBuilder _layoutText = new();

        /// From FilterPanelTick (every frame while FILTERS is open): half a second after an open or a mode switch, the
        /// screen's and the shown columns' widths, once per mode - whether the row fits the user's screen (STAFF has five
        /// columns). Not laid out yet (a width 0): tried again on a later frame or open.
        static void FiltersLayoutCheck()
        {
            int m = ModeOf;
            if (m < 0 || m >= _layoutLogged.Length || _layoutLogged[m] || _filterPanel is null) return;
            try
            {
                float now = Time.realtimeSinceStartup;
                if (_layoutSince < 0f || _layoutMode != m) { _layoutSince = now; _layoutMode = m; return; }
                if (now - _layoutSince < 0.5f) return;
                float screen = _filterPanel.resolvedStyle.width;
                if (float.IsNaN(screen) || screen <= 0f) return;
                var sb = _layoutText.Clear();   // one builder: frames that wait for a column's layout make no garbage
                float need = 0f;
                foreach (var (title, col) in _filterCols)
                {
                    // the mode hides a column itself (POSITIONS players, ROLE / TRAINING ROLES staff): skipped, set or resolved
                    if (col is null || col.style.display.value == DisplayStyle.None || col.resolvedStyle.display == DisplayStyle.None
                        || !ShownWithin(col, _filterColsRow)) continue;
                    float w = col.resolvedStyle.width;
                    if (float.IsNaN(w) || w <= 0f) return;
                    sb.Append(", ").Append(title).Append(' ').Append(w.ToString("0", CultureInfo.InvariantCulture));
                    need += w + col.resolvedStyle.marginLeft + col.resolvedStyle.marginRight;
                }
                float room = _filterColsRow is null ? 0f : _filterColsRow.resolvedStyle.width;
                if (float.IsNaN(room)) room = 0f;
                _layoutLogged[m] = true;
                string mode = m == 1 ? "staff" : m == 2 ? (NationJob ? "nation" : "club") : m == 3 ? "list" : "players";
                Log.W($"NFHub filters layout ({mode}): screen {screen.ToString("0", CultureInfo.InvariantCulture)} px{sb}; the columns take " +
                      $"{need.ToString("0", CultureInfo.InvariantCulture)} of {room.ToString("0", CultureInfo.InvariantCulture)} px" +
                      (room > 0f && need > room + 0.5f ? $" - {(need - room).ToString("0", CultureInfo.InvariantCulture)} px TOO WIDE" : " - fits"));
            }
            catch (Exception e) { _layoutLogged[m] = true; Log.ErrOnce("NFHub filters layout", e); }
        }
    }
}
