using System;
using System.Collections.Generic;
using SI.Bindable;
using UnityEngine;
using UnityEngine.UIElements;

namespace FM27CAPA
{
    /// CA and PA in player tables (player database, scouting, shortlists, squad lists...).
    /// Tables with FM's Ability and Potential columns (e.g. the Player Database) show the true CA
    /// in the Ability column and the true PA in the Potential column, in place of the star estimate,
    /// with a small CA / PA tag in those headers. Other tables get a "CA 152 / PA 171" box at the
    /// right of the Position cell. Rows are virtualised and recycled, so the visible rows are
    /// re-checked a few times per second and each label is re-pointed at whoever the row shows now.
    static class TableColumns
    {
        class TableInfo
        {
            public StreamedTable Table;   // keeps the table alive while its entry exists, so its address can't be reused by another table
            public float NextCheck, LastSeen;
            public int Stamp;
            // the matched header elements (descendants of Table): their x is re-read every pass,
            // because scrolling sideways, resizing or moving columns shifts the cells at once
            public VisualElement PosCol, AbCol, PoCol;
            public float PosX = float.NaN, AbilityX = float.NaN, PotentialX = float.NaN;
            /// A player table (Position column) with FM's Ability and Potential columns.
            public bool Columns => !float.IsNaN(PosX) && !float.IsNaN(AbilityX) && !float.IsNaN(PotentialX);
            /// 0.10.18: a player table with FM's Ability column but no Potential column (e.g. the National
            /// Shortlist): CA / PA side by side in the Ability column.
            public bool AbOnly => !float.IsNaN(PosX) && !float.IsNaN(AbilityX) && float.IsNaN(PotentialX);
        }

        // Only pointers and small state are kept between ticks. UI element wrappers are not stored
        // (each wrapper pins its IL2CPP element, and with it a whole detached screen), except the
        // row -> table cache and the table entries, which are pruned every 30 s.
        static readonly Dictionary<IntPtr, StreamedTable> _rowTable = new();
        static readonly Dictionary<IntPtr, TableInfo> _tables = new();
        static readonly Dictionary<IntPtr, (string id, int ver)> _boxState = new();
        static readonly Dictionary<IntPtr, (IntPtr pos, IntPtr ab, IntPtr po)> _rowCells = new();
        static float _next, _nextPrune;
        static int _tick;

        public static int StatRows, StatPersons, StatBoxes;
        public static int TableCount => _tables.Count;
        public static string HeaderSummary()
        {
            var parts = new List<string>();
            foreach (var t in _tables.Values)
                parts.Add((float.IsNaN(t.PosX) ? "none" : t.PosX.ToString("0")) + (t.Columns ? "+A/P" : t.AbOnly ? "+A" : ""));
            return string.Join(",", parts);
        }

        static readonly string[] PosNames = { "Position", "Positions", "Pos" };
        static readonly string[] AbilityNames = { "Ability", "Current Ability" };
        static readonly string[] PotentialNames = { "Potential", "Potential Ability" };
        const string NumName = "capa-num", PairName = "capa-pair", BoxName = "capa-cell", HdrName = "capa-hdr";

        /// CA/PA in the Ability/Potential columns: wanted, and the memory reader hasn't given up
        /// (then every value is "–" and FM's own stars stay).
        static bool UseColumns => Plugin.UseAbilityColumns.Value &&
            !(MemReader.State == MemReader.Status.Failed && MemReader.Attempts >= 5);

        public static void Tick()
        {
            if (!Plugin.ShowInTables.Value) return;
            float now = Time.realtimeSinceStartup;
            if (now < _next) return;
            _next = now + 0.35f;
            _tick++;
            var root = Ui.MainRoot();
            if (root is null) return;

            Il2CppSystem.Collections.Generic.List<VisualElement> rows;
            try { rows = UQueryExtensions.Query(root, null, "streamed-table__row").ToList(); }
            catch (Exception e) { Log.ErrOnce("row query", e); return; }
            if (rows is null) return;
            StatRows = rows.Count;
            for (int i = 0; i < rows.Count; i++)
            {
                try { ProcessRow(rows[i]); }
                catch (Exception e) { Log.ErrOnce("table row", e); }
            }
            // tables on screen that show CA / PA in their Ability / Potential columns: sort by the true values
            bool resorted = false;
            if (UseColumns)
                foreach (var ti in _tables.Values)
                {
                    if (ti.Stamp != _tick || !(ti.Columns || ti.AbOnly)) continue;   // no Potential column: PoCol is null
                    try { resorted |= TableSort.Tick(ti.Table, ti.AbCol, ti.PoCol); }
                    catch (Exception e) { Log.ErrOnce("table sort", e); }
                }
            if (resorted) _next = now + 0.05f;   // the rows now show other players: repaint their CA / PA at once
            if (now >= _nextPrune) { _nextPrune = now + 30f; Prune(now); }
        }

        /// Forget tables not seen for a while, and keep the caches bounded.
        static void Prune(float now)
        {
            var old = new List<IntPtr>();
            foreach (var kv in _tables) if (!Ui.Attached(kv.Value.Table) || now - kv.Value.LastSeen > 20f) old.Add(kv.Key);
            foreach (var k in old) { _tables.Remove(k); TableSort.Forget(k); }
            _rowTable.Clear();                          // rebuilt on demand from the rows on screen
            if (_boxState.Count > 4000) _boxState.Clear(); // costs one re-paint per visible label
            if (_pairSize.Count > 4000) _pairSize.Clear(); // costs one re-size per visible "CA / PA"
            if (_rowCells.Count > 2000) _rowCells.Clear(); // costs one clean-up scan per visible row
        }

        static StreamedTable TableOf(VisualElement row)
        {
            var p = row.Pointer;
            if (_rowTable.TryGetValue(p, out var t))
            {
                if (Ui.Attached(t)) return t;
                _rowTable.Remove(p);
            }
            var e = row.parent;
            for (int up = 0; up < 40 && !(e is null); up++)
            {
                var st = e.TryCast<StreamedTable>();
                if (!(st is null)) { _rowTable[p] = st; return st; }
                e = e.parent;
            }
            return null;
        }

        static TableInfo Info(StreamedTable table)
        {
            var p = table.Pointer;
            if (!_tables.TryGetValue(p, out var ti)) _tables[p] = ti = new TableInfo { Table = table };
            float now = Time.realtimeSinceStartup;
            ti.LastSeen = now;
            if (now >= ti.NextCheck || Lost(ti.PosCol) || Lost(ti.AbCol) || Lost(ti.PoCol))
            {
                // every 2 s, or at once when a matched header went away (view change)
                ti.NextCheck = now + 2f;
                FindHeaders(table, ti);
                ti.Stamp = _tick;
            }
            else if (ti.Stamp != _tick)
            {
                ti.Stamp = _tick;
                ti.PosX = XOf(ti.PosCol);
                ti.AbilityX = XOf(ti.AbCol);
                ti.PotentialX = XOf(ti.PoCol);
            }
            return ti;
        }

        static bool Lost(VisualElement e) => !(e is null) && !Ui.Attached(e);

        /// Left edge of a header column (a bare header text: just left of it); NaN if none.
        static float XOf(VisualElement e)
        {
            if (e is null) return float.NaN;
            return e.worldBound.x - (e.ClassListContains("streamed-table__column") ? 0f : 4f);
        }

        static int Kind(string t)
        {
            if (string.IsNullOrEmpty(t)) return 0;
            foreach (var h in PosNames) if (string.Equals(t, h, StringComparison.OrdinalIgnoreCase)) return 1;
            foreach (var h in AbilityNames) if (string.Equals(t, h, StringComparison.OrdinalIgnoreCase)) return 2;
            foreach (var h in PotentialNames) if (string.Equals(t, h, StringComparison.OrdinalIgnoreCase)) return 3;
            return 0;
        }

        static VisualElement ColumnOf(VisualElement e)
        {
            for (int up = 0; up < 10 && !(e is null); up++)
            {
                if (e.ClassListContains("streamed-table__column")) return e;
                e = e.parent;
            }
            return null;
        }

        /// Header positions of the Position, Ability and Potential columns (NaN when absent),
        /// and the CA / PA tags on the Ability / Potential headers.
        static void FindHeaders(StreamedTable table, TableInfo ti)
        {
            ti.PosX = ti.AbilityX = ti.PotentialX = float.NaN;
            ti.PosCol = ti.AbCol = ti.PoCol = null;
            VisualElement headers = null;
            try { headers = table.m_columnHeaders; } catch { }
            if (headers is null) return;
            IntPtr abCol = IntPtr.Zero, poCol = IntPtr.Zero;
            TextElement abText = null, poText = null;
            var stack = new Stack<VisualElement>();
            stack.Push(headers);
            int guard = 0;
            while (stack.Count > 0 && guard++ < 3000)
            {
                var e = stack.Pop();
                if (e.name == HdrName) continue;
                var te = e.TryCast<TextElement>();
                if (!(te is null))
                {
                    int kind = Kind(Ui.StripTags(te.text));
                    if (kind > 0)
                    {
                        var col = ColumnOf(e);
                        var xe = col ?? e;
                        float x = XOf(xe);
                        if (kind == 1 && float.IsNaN(ti.PosX)) { ti.PosX = x; ti.PosCol = xe; }
                        else if (kind == 2 && float.IsNaN(ti.AbilityX)) { ti.AbilityX = x; ti.AbCol = xe; if (!(col is null)) { abCol = col.Pointer; abText = te; } }
                        else if (kind == 3 && float.IsNaN(ti.PotentialX)) { ti.PotentialX = x; ti.PoCol = xe; if (!(col is null)) { poCol = col.Pointer; poText = te; } }
                    }
                }
                int cc = e.hierarchy.childCount;
                for (int i = 0; i < cc; i++) stack.Push(e.hierarchy.ElementAt(i));
            }
            bool tags = UseColumns && ti.Columns;
            bool pairTag = UseColumns && ti.AbOnly;   // 0.10.18: "Ability CA/PA" (shown only when it fits)
            try
            {
                var cols = UQueryExtensions.Query(headers, null, "streamed-table__column").ToList();
                for (int i = 0; i < cols.Count; i++)
                {
                    var col = cols[i];
                    string want = col.Pointer == abCol ? (tags ? "CA" : pairTag ? "CA/PA" : null)
                        : tags && col.Pointer == poCol ? "PA" : null;
                    var tag = Child(col, HdrName)?.TryCast<Label>();
                    if (want == null) { if (!(tag is null)) tag.RemoveFromHierarchy(); continue; }
                    if (tag is null)
                    {
                        tag = Ui.Text(want, 10f, Th.Fm("#F5C542"), true);
                        tag.name = HdrName;
                        tag.pickingMode = PickingMode.Ignore;
                        Ui.Absolute(tag, top: 0f, bottom: 0f);
                        tag.style.unityTextAlign = new StyleEnum<TextAnchor>(TextAnchor.MiddleLeft);
                        col.Add(tag);
                    }
                    else if (tag.text != want) tag.text = want;
                    // right after the header's own text ("Ability CA"); hidden when there's no free room
                    float left = TagLeft(col, col.Pointer == abCol ? abText : poText, tag);
                    if (float.IsNaN(left)) tag.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
                    else
                    {
                        tag.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.Flex);
                        tag.style.left = new StyleLength(left);
                    }
                }
            }
            catch (Exception e) { Log.ErrOnce("header tags", e); }
        }

        /// x (inside the header column) just after the header's text, or NaN when the tag wouldn't fit
        /// before FM's sort arrow (16 px at the column's right end while sorted; the text is cut there).
        static float TagLeft(VisualElement col, TextElement te, Label tag)
        {
            try
            {
                if (te is null) return float.NaN;
                float w = col.worldBound.width;
                float tagW = tag.MeasureTextSize(tag.text ?? "", 0f, VisualElement.MeasureMode.Undefined, 0f, VisualElement.MeasureMode.Undefined).x;
                float textW = te.MeasureTextSize(te.text ?? "", 0f, VisualElement.MeasureMode.Undefined, 0f, VisualElement.MeasureMode.Undefined).x;
                float textEnd = te.worldBound.x - col.worldBound.x + textW;
                if (textEnd > w - 21f) return float.NaN;
                float x = textEnd + 5f;
                return x > 0f && x + tagW <= w - 22f ? x : float.NaN;
            }
            catch (Exception e) { Log.ErrOnce("header tag position", e); return float.NaN; }
        }

        static VisualElement Child(VisualElement parent, string name)
        {
            int n = parent.hierarchy.childCount;
            for (int i = 0; i < n; i++)
            {
                var c = parent.hierarchy.ElementAt(i);
                if (c.name == name) return c;
            }
            return null;
        }

        /// The row's cells under the Position, Ability and Potential headers (null where none), in one pass.
        static void CellsOf(VisualElement row, TableInfo ti, out VisualElement pos, out VisualElement ab, out VisualElement po)
        {
            pos = ab = po = null;
            float px = ti.PosX + 4f, ax = ti.AbilityX + 4f, ox = ti.PotentialX + 4f;   // NaN matches nothing
            int cc = row.hierarchy.childCount;
            for (int i = 0; i < cc; i++)
            {
                var c = row.hierarchy.ElementAt(i);
                if (!c.ClassListContains("streamed-table__cell")) continue;
                var wb = c.worldBound;
                float l = wb.x, r = wb.x + wb.width;
                if (pos is null && px >= l && px < r) pos = c;
                if (ab is null && ax >= l && ax < r) ab = c;
                if (po is null && ox >= l && ox < r) po = c;
            }
        }

        static void ProcessRow(VisualElement row)
        {
            var table = TableOf(row);
            if (table is null) return;
            var ti = Info(table);
            // only player tables (they have a Position column): staff tables also have Ability/Potential
            CellsOf(row, ti, out var posCell, out var abCell, out var poCell);
            bool cols = UseColumns && ti.Columns && !(posCell is null) && !(abCell is null) && !(poCell is null);
            // 0.10.18: Ability column but no Potential column (National Shortlist): "CA / PA" in the Ability cell
            bool pair = !cols && UseColumns && ti.AbOnly && !(posCell is null) && !(abCell is null);
            if (!cols) poCell = null;
            if (!cols && !pair) abCell = null;

            // labels left in cells that no longer hold them (another view, other columns): remove
            var rp = row.Pointer;
            var now = (pos: cols || pair ? IntPtr.Zero : posCell?.Pointer ?? IntPtr.Zero, ab: abCell?.Pointer ?? IntPtr.Zero, po: poCell?.Pointer ?? IntPtr.Zero);
            if (!_rowCells.TryGetValue(rp, out var was) || was != now)
            {
                CleanRow(row, now.pos, now.ab, now.po);
                _rowCells[rp] = now;
            }

            if (posCell is null) return;

            // the person this row shows
            var node = Game.NodeFor(BindingUtils.GetViewKey(posCell));
            var pv = Game.FindPersonValue(node, 2, out var r, out _);

            var box = cols || pair || posCell is null ? null : Child(posCell, BoxName);
            if (pv is null)
            {
                if (!(box is null)) box.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
                if (cols) { PaintNum(abCell, null, true); PaintNum(poCell, null, false); }
                if (pair) PaintPair(abCell, null);
                return;
            }

            var pd = Game.Person(pv, r);
            Game.EnsureCAPA(pd, false);
            StatPersons++;

            if (cols)
            {
                PaintNum(abCell, pd, true);
                PaintNum(poCell, pd, false);
                return;
            }
            if (pair) { PaintPair(abCell, pd); return; }

            if (box is null) { box = BuildBox(posCell); StatBoxes++; }
            box.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.Flex);

            var bp = box.Pointer;
            if (_boxState.TryGetValue(bp, out var st) && st.id == pd.Id && st.ver == pd.Version) return;
            // labels are looked up from the box each time (temporary wrappers, nothing pinned)
            if (box.hierarchy.childCount < 2) return;
            var ca = box.hierarchy.ElementAt(0)?.TryCast<Label>();
            var pa = box.hierarchy.ElementAt(1)?.TryCast<Label>();
            if (ca is null || pa is null) return;
            Set(ca, "CA", pd.CA);
            Set(pa, "PA", pd.PA);
            _boxState[bp] = (pd.Id, pd.Version);
        }

        /// Hide our labels in every cell of the row except the ones that should hold them now,
        /// and give those cells their own content back.
        static void CleanRow(VisualElement row, IntPtr keepBox, IntPtr keepAb, IntPtr keepPo)
        {
            int cc = row.hierarchy.childCount;
            for (int i = 0; i < cc; i++)
            {
                var cell = row.hierarchy.ElementAt(i);
                if (!cell.ClassListContains("streamed-table__cell")) continue;
                var cp = cell.Pointer;
                if (cp != keepAb && cp != keepPo)
                {
                    var num = Child(cell, NumName);
                    if (!(num is null)) { num.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None); SetFmContent(cell, true); }
                    var pairEl = Child(cell, PairName);
                    if (!(pairEl is null)) { pairEl.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None); SetFmContent(cell, true); }
                }
                if (cp != keepBox)
                {
                    var box = Child(cell, BoxName);
                    if (!(box is null)) box.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
                }
            }
        }

        /// CA (or PA) as a number in FM's Ability (or Potential) cell, with FM's star estimate hidden.
        /// No person, or no true value (-2): FM's own content comes back.
        static void PaintNum(VisualElement cell, PersonData pd, bool ca)
        {
            int v = pd == null ? -2 : ca ? pd.CA : pd.PA;
            Hide(Child(cell, PairName));   // the same cell may have shown "CA / PA" in another view
            var lbl = Child(cell, NumName)?.TryCast<Label>();
            bool show = v != -2;
            if (!show)
            {
                if (!(lbl is null)) lbl.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
                SetFmContent(cell, true);
                return;
            }
            if (lbl is null) lbl = BuildNum(cell);
            lbl.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.Flex);
            SetFmContent(cell, false);
            var key = lbl.Pointer;
            if (_boxState.TryGetValue(key, out var st) && st.id == pd.Id && st.ver == pd.Version) return;
            lbl.text = Ui.Num(v);
            lbl.style.color = new StyleColor(Th.FmTier(v));
            _boxState[key] = (pd.Id, pd.Version);
        }

        static void Hide(VisualElement e)
        {
            if (!(e is null)) e.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
        }

        /// 0.10.18: "CA / PA" in FM's Ability cell of a table without a Potential column (National
        /// Shortlist), each number in its tier colour, FM's star estimate hidden. No person, or neither
        /// value known: FM's own content comes back.
        static void PaintPair(VisualElement cell, PersonData pd)
        {
            Hide(Child(cell, NumName));   // the same cell may have shown one number in another view
            var el = Child(cell, PairName);
            if (pd == null || (pd.CA == -2 && pd.PA == -2))
            {
                Hide(el);
                SetFmContent(cell, true);
                return;
            }
            if (el is null) el = BuildPair(cell);
            el.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.Flex);
            SetFmContent(cell, false);
            var key = el.Pointer;
            // the size follows the column's width only (every row of a column alike), re-checked every pass
            // so dragging the column narrower or wider resizes the numbers at once
            float size = PairSize(cell.worldBound.width);
            bool sized = _pairSize.TryGetValue(key, out var had) && had == size;
            bool painted = _boxState.TryGetValue(key, out var st) && st.id == pd.Id && st.ver == pd.Version;
            if (sized && painted) return;
            if (el.hierarchy.childCount < 3) return;
            var ca = el.hierarchy.ElementAt(0)?.TryCast<Label>();
            var sep = el.hierarchy.ElementAt(1)?.TryCast<Label>();
            var pa = el.hierarchy.ElementAt(2)?.TryCast<Label>();
            if (ca is null || sep is null || pa is null) return;
            if (!sized)
            {
                ca.style.fontSize = new StyleLength(size);
                pa.style.fontSize = new StyleLength(size);
                sep.style.fontSize = new StyleLength(size - 2f);
                _pairSize[key] = size;
            }
            if (painted) return;
            ca.text = Ui.Num(pd.CA);
            pa.text = Ui.Num(pd.PA);
            ca.style.color = new StyleColor(Th.FmTier(pd.CA));
            pa.style.color = new StyleColor(Th.FmTier(pd.PA));
            _boxState[key] = (pd.Id, pd.Version);
        }

        static readonly Dictionary<IntPtr, float> _pairSize = new();

        /// 15 px like the Player Database's numbers; 13 or 11 px when the column is too narrow for the widest
        /// pair, "152 / 171" (6 bold digits at about 0.62 em, the " / ", 6 px left inset and a little room).
        static float PairSize(float w)
        {
            if (float.IsNaN(w) || w <= 0f) return 15f;   // not laid out yet: fixed on the next pass
            return 6 * 15f * 0.62f + 15f * 0.9f + 10f <= w ? 15f : 6 * 13f * 0.62f + 13f * 0.9f + 10f <= w ? 13f : 11f;
        }

        static VisualElement BuildPair(VisualElement cell)
        {
            var box = new VisualElement { name = PairName };
            Ui.Absolute(box, left: 6f, top: 0f, right: 0f, bottom: 0f);
            box.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            box.style.alignItems = new StyleEnum<Align>(Align.Center);
            box.pickingMode = PickingMode.Ignore;
            var ca = Ui.Text("…", 15f, Th.Fm("#9AA4AE"), true);
            var sep = Ui.Text("/", 13f, Th.Fm("#9AA4AE"), false);
            var pa = Ui.Text("…", 15f, Th.Fm("#9AA4AE"), true);
            foreach (var l in new[] { ca, sep, pa })
            {
                l.pickingMode = PickingMode.Ignore;
                Ui.Margin(l, 0f, 0f, 0f, 0f);
                Ui.Pad(l, 0f, 0f);
            }
            Ui.Margin(sep, 4f, 0f, 4f, 0f);   // left, top, right, bottom
            box.Add(ca);
            box.Add(sep);
            box.Add(pa);
            cell.Add(box);
            _boxState.Remove(box.Pointer);   // a new element can reuse a freed one's address
            _pairSize.Remove(box.Pointer);
            return box;
        }

        static void SetFmContent(VisualElement cell, bool visible)
        {
            var vis = visible ? new StyleEnum<Visibility>(StyleKeyword.Null) : new StyleEnum<Visibility>(Visibility.Hidden);
            int n = cell.hierarchy.childCount;
            for (int i = 0; i < n; i++)
            {
                var c = cell.hierarchy.ElementAt(i);
                if (c.name == NumName || c.name == PairName) continue;
                c.style.visibility = vis;
            }
        }

        static Label BuildNum(VisualElement cell)
        {
            var l = Ui.Text("…", 16f, Th.Fm("#9AA4AE"), true);
            l.name = NumName;
            l.pickingMode = PickingMode.Ignore;
            Ui.Absolute(l, left: 6f, top: 0f, right: 0f, bottom: 0f);
            l.style.unityTextAlign = new StyleEnum<TextAnchor>(TextAnchor.MiddleLeft);
            cell.Add(l);
            _boxState.Remove(l.Pointer);   // a new label can reuse a freed label's address
            return l;
        }

        static void Set(Label l, string tag, int v)
        {
            l.text = $"{tag} {Ui.Num(v)}";
            l.style.color = new StyleColor(Th.FmTier(v));
        }

        static VisualElement BuildBox(VisualElement cell)
        {
            var box = new VisualElement { name = BoxName };
            Ui.Absolute(box, right: 6f, top: 0f, bottom: 0f);
            Ui.Column(box);
            box.style.justifyContent = new StyleEnum<Justify>(Justify.Center);
            box.style.alignItems = new StyleEnum<Align>(Align.FlexEnd);
            box.pickingMode = PickingMode.Ignore;
            var ca = Ui.Text("CA …", 11f, Th.Fm("#9AA4AE"), true);
            var pa = Ui.Text("PA …", 11f, Th.Fm("#9AA4AE"), true);
            box.Add(ca);
            box.Add(pa);
            cell.Add(box);
            _boxState.Remove(box.Pointer);   // a new box can reuse a freed box's address
            return box;
        }
    }
}
