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
    ///
    /// Staff (12 Dec 2026, the user on Club > Staff > Coaching Team: "fix here number not showing"): FM's staff tables
    /// show attributes as words (Good, Very Good...) under short headers (Att, Def, GK, Fit, Pos, Set, TCo, Tec, Yng)
    /// whose hidden tooltips carry the full names. A column whose tooltip is a staff attribute's name is an attribute
    /// column ("Pos" there is Possession, not Position: such a column is never taken as the Position column). A row
    /// whose person is in NFHub's staff index (by the reference's index; never the player lookup, whose misses made
    /// NFHub re-read the whole player list) gets the true 1-20 number over each word, in NFHub's colours
    /// (Th.FmStaffAttr). Only where the row's name is the person's and most of FM's words fit the values
    /// (Staff.WordFits); else FM's words stay. No CA / PA box on staff rows (12 Dec 2026, the user on the Coaching Team
    /// and a job advert's applicants: "can we remove this from here ... not looking good over here"); a box a recycled
    /// row still has from a player is hidden.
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
            // staff tables: FM's attribute columns (header tooltip = a staff attribute's name) and the Name column
            public readonly List<(VisualElement col, StaffAttr a)> AttrCols = new();
            public float[] AttrX = new float[0];
            public VisualElement NameCol;
            public float NameX = float.NaN;
            // FM's Coach Assignments table (Training > Coach Assignments, 12 Dec 2026): its training category columns
            // (header tooltip "Attacking - Tactical\n<the attributes it trains>"). Their headers "Goalkeeping", "Fitness"
            // and "Set Pieces" are staff attribute names too: such a column is never an attribute column.
            public readonly List<(VisualElement col, Staff.Train t)> TrainCols = new();
            public float[] TrainX = new float[0];
        }

        // Header columns once matched by their tooltip. While FM shows a header's tooltip (the mouse over the header) the
        // tooltip isn't under the header, and it can stay away after the mouse left (capa.log: 3 columns without one at
        // once); the column lost its match: 12 Dec 2026, the user: "when i hover the mouse over the coloums the numbers
        // gone" (5 attribute columns, then 4, 3, 2; with 2 and no Name column no row was trusted). Kept outside the table
        // entries (one is dropped 20-30 s after its table was last seen): by the column's address with its header text then
        // and when it was last seen, and each header text's meaning learned from tooltips (KeepKnown, Learn).
        static readonly Dictionary<IntPtr, (StaffAttr a, Staff.Train t, bool train, string head, float seen)> _known = new();
        static readonly Dictionary<string, (StaffAttr a, Staff.Train t, bool train, bool clash)> _byHead = new(StringComparer.Ordinal);

        // Only pointers and small state are kept between ticks. UI element wrappers are not stored
        // (each wrapper pins its IL2CPP element, and with it a whole detached screen), except the
        // row -> table cache and the table entries, which are pruned every 30 s.
        static readonly Dictionary<IntPtr, StreamedTable> _rowTable = new();
        static readonly Dictionary<IntPtr, TableInfo> _tables = new();
        static readonly Dictionary<IntPtr, (string id, int ver)> _boxState = new();
        static readonly Dictionary<IntPtr, (IntPtr pos, IntPtr ab, IntPtr po)> _rowCells = new();
        static readonly HashSet<IntPtr> _staffRows = new();                          // rows with our staff numbers (FM's words hidden)
        static readonly Dictionary<string, (int idx, float at, float dupUntil)> _rowNames = new();   // a staff row's name -> who, for the hover card
        static readonly HashSet<string> _staffLogged = new();
        static int _staffColLogs, _staffWarnLogs, _staffRowLogs, _trainRowLogs;   // separate budgets: one busy table can't silence another
        static readonly IntPtr StaffMark = new IntPtr(-1);   // _rowCells: the row is painted as a staff row
        static float _next, _nextPrune;
        static int _tick;

        public static int StatRows, StatPersons, StatBoxes;
        public static int TableCount => _tables.Count;
        public static string HeaderSummary()
        {
            var parts = new List<string>();
            foreach (var t in _tables.Values)
                parts.Add((float.IsNaN(t.PosX) ? "none" : t.PosX.ToString("0")) + (t.Columns ? "+A/P" : t.AbOnly ? "+A" : "")
                          + (t.AttrCols.Count > 0 ? "+S" + t.AttrCols.Count : "") + (t.TrainCols.Count > 0 ? "+T" + t.TrainCols.Count : ""));
            return string.Join(",", parts);
        }

        static readonly string[] PosNames = { "Position", "Positions", "Pos" };
        static readonly string[] AbilityNames = { "Ability", "Current Ability" };
        static readonly string[] PotentialNames = { "Potential", "Potential Ability" };
        const string NumName = "capa-num", PairName = "capa-pair", BoxName = "capa-cell", HdrName = "capa-hdr", SAttrName = "capa-sattr", TrainName = "capa-train";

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

            List<VisualElement> rows;
            try { rows = FmQuery(root, null, "streamed-table__row"); }   // 1.0.1 (S31): without NFHub's own tree
            catch (Exception e) { Log.ErrOnce("row query", e); return; }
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

        /// 1.0.1 (S31): every element with this name / class on FM's screen. While NFHub is open, FM's layers one by one
        /// without NFHub's own tree among them (Hub.PlaceRoot): it holds nothing of FM's tables, but up to half of all
        /// elements. Also for FM's role table (RoleNumbers).
        internal static List<VisualElement> FmQuery(VisualElement root, string name, string cls)
        {
            var res = new List<VisualElement>();
            bool open = Hub.IsOpen;
            int n = open ? root.hierarchy.childCount : 1;
            for (int i = 0; i < n; i++)
            {
                var from = open ? root.hierarchy.ElementAt(i) : root;
                if (from is null || from.name == "nfhub") continue;
                var part = UQueryExtensions.Query(from, name, cls).ToList();
                for (int k = 0; k < part.Count; k++) res.Add(part[k]);
            }
            return res;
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
            if (_rowNames.Count > 2000) _rowNames.Clear();
            if (_staffRows.Count > 4000) _staffRows.Clear(); // only the restore when a view drops its attribute columns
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
            if (now >= ti.NextCheck || Lost(ti.PosCol) || Lost(ti.AbCol) || Lost(ti.PoCol) || Lost(ti.NameCol) || AnyLost(ti.AttrCols) || AnyLost(ti.TrainCols))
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
                ti.NameX = XOf(ti.NameCol);
                for (int i = 0; i < ti.AttrCols.Count; i++) ti.AttrX[i] = XOf(ti.AttrCols[i].col);
                for (int i = 0; i < ti.TrainCols.Count; i++) ti.TrainX[i] = XOf(ti.TrainCols[i].col);
            }
            return ti;
        }

        static bool Lost(VisualElement e) => !(e is null) && !Ui.Attached(e);

        static bool AnyLost(List<(VisualElement col, StaffAttr a)> cols)
        {
            for (int i = 0; i < cols.Count; i++) if (Lost(cols[i].col)) return true;
            return false;
        }

        static bool AnyLost(List<(VisualElement col, Staff.Train t)> cols)
        {
            for (int i = 0; i < cols.Count; i++) if (Lost(cols[i].col)) return true;
            return false;
        }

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
            ti.PosX = ti.AbilityX = ti.PotentialX = ti.NameX = float.NaN;
            ti.PosCol = ti.AbCol = ti.PoCol = ti.NameCol = null;
            ti.AttrCols.Clear();
            ti.AttrX = new float[0];
            ti.TrainCols.Clear();
            ti.TrainX = new float[0];
            VisualElement coachCol = null;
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
                    string txt = Ui.StripTags(te.text);
                    int kind = Kind(txt);
                    var td = kind > 0 ? null : Staff.TrainByHeader(txt);
                    StaffAttr sa = kind > 0 || td != null ? null : Staff.AttrByLabel(txt);
                    if (td != null)
                    {
                        // a training category column (Coach Assignments)
                        var col = ColumnOf(e);
                        if (!(col is null) && !ti.TrainCols.Exists(c => c.col.Pointer == col.Pointer)) ti.TrainCols.Add((col, td.T));
                    }
                    else if (sa != null)
                    {
                        // a staff attribute column (its tooltip, e.g. "Possession" under "Pos")
                        var col = ColumnOf(e);
                        if (!(col is null) && !ti.AttrCols.Exists(c => c.col.Pointer == col.Pointer)) ti.AttrCols.Add((col, sa));
                    }
                    else if (kind == 0 && ti.NameCol is null && string.Equals(txt?.Trim(), "Name", StringComparison.OrdinalIgnoreCase))
                        ti.NameCol = ColumnOf(e);
                    else if (kind == 0 && coachCol is null && string.Equals(txt?.Trim(), "Coach", StringComparison.OrdinalIgnoreCase))
                        coachCol = ColumnOf(e);   // Coach Assignments' name column (used only there)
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
            KeepKnown(headers, ti);
            // Coach Assignments: "Goalkeeping", "Fitness" and "Set Pieces" over training columns aren't staff attributes
            // (before, capa.log: "FM's words don't fit James Simmonds's values (0 of 0)"); its name column is "Coach"
            if (ti.TrainCols.Count > 0)
            {
                ti.AttrCols.RemoveAll(c => ti.TrainCols.Exists(t => t.col.Pointer == c.col.Pointer));
                if (ti.NameCol is null) ti.NameCol = coachCol;
            }
            // "Pos" over a staff attribute column (its tooltip: Possession) isn't the Position column
            if (!(ti.PosCol is null) && ti.AttrCols.Exists(c => c.col.Pointer == ti.PosCol.Pointer)) { ti.PosCol = null; ti.PosX = float.NaN; }
            ti.NameX = XOf(ti.NameCol);
            ti.AttrX = new float[ti.AttrCols.Count];
            for (int i = 0; i < ti.AttrCols.Count; i++) ti.AttrX[i] = XOf(ti.AttrCols[i].col);
            ti.TrainX = new float[ti.TrainCols.Count];
            for (int i = 0; i < ti.TrainCols.Count; i++) ti.TrainX[i] = XOf(ti.TrainCols[i].col);
            if (ti.TrainCols.Count > 0)
            {
                var names = ti.TrainCols.ConvertAll(c => Staff.TrainName(c.t));
                names.Sort(StringComparer.Ordinal);   // a column re-added by KeepKnown comes last: same set, same line
                string sig = string.Join(", ", names);
                if (_staffColLogs < 12 && _staffLogged.Add("train/" + sig))
                {
                    _staffColLogs++;
                    Log.W($"coach assignments: {ti.TrainCols.Count} training columns ({sig}); Coach column {(ti.NameCol is null ? "not found" : "found")}" +
                          "; each cell gets FM's own stars as a number from 1 to 5, right of the stars");
                }
            }
            if (ti.AttrCols.Count > 0)
            {
                var labels = ti.AttrCols.ConvertAll(c => c.a.Label);
                labels.Sort(StringComparer.Ordinal);
                string sig = string.Join(", ", labels);
                if (_staffColLogs < 12 && _staffLogged.Add("cols/" + sig))
                {
                    _staffColLogs++;
                    Log.W($"staff table: {ti.AttrCols.Count} attribute columns ({sig}); Name column {(ti.NameCol is null ? "not found" : "found")}" +
                          "; staff rows get numbers for FM's words");
                }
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

        /// Columns matched before whose tooltip is away now (no tooltip text under the header: FM shows it, or showed it)
        /// keep their match while the header's own text is the same; one never matched gets its header text's learned
        /// meaning (in a staff or training table only, never a Position / Ability / Potential header). A tooltip under the
        /// header decides (one that names nothing NFHub knows drops the match, logged).
        static void KeepKnown(VisualElement headers, TableInfo ti)
        {
            try
            {
                float now = Time.realtimeSinceStartup;
                bool staffish = ti.AttrCols.Count > 0 || ti.TrainCols.Count > 0;   // a staff or training table (not a player table)
                var cols = UQueryExtensions.Query(headers, null, "streamed-table__column").ToList();
                for (int i = 0; i < cols.Count; i++)
                {
                    var col = cols[i];
                    var p = col.Pointer;
                    string head = HeadText(col);
                    int ai = ti.AttrCols.FindIndex(c => c.col.Pointer == p);
                    int tx = ti.TrainCols.FindIndex(c => c.col.Pointer == p);
                    if (tx >= 0) { Learn(p, head, null, ti.TrainCols[tx].t, true, now); continue; }
                    bool knownHere = head.Length > 0 && _known.TryGetValue(p, out var k) && k.head == head;
                    k = knownHere ? _known[p] : default;
                    string tip = TipText(col);
                    if (ai >= 0)
                    {
                        var a = ti.AttrCols[ai].a;
                        // matched by its visible text while its tooltip is away: a training column ("Fitness") stays one (its
                        // attribute match is taken out with the other attribute matches of training columns)
                        if (tip.Length == 0 && knownHere && k.train) { ti.TrainCols.Add((col, k.t)); _known[p] = (k.a, k.t, k.train, k.head, now); continue; }
                        if (tip.Length > 0 && Staff.AttrByLabel(tip) == a) Learn(p, head, a, default, false, now);
                        else if (knownHere) _known[p] = (k.a, k.t, k.train, k.head, now);
                        continue;
                    }
                    if (head.Length == 0) continue;
                    if (tip.Length > 0)
                    {
                        // a tooltip under the header names nothing NFHub knows: no match
                        if (knownHere)
                        {
                            _known.Remove(p);
                            if (_staffColLogs < 12 && _staffLogged.Add("tip/" + head + "/" + tip))
                            {
                                _staffColLogs++;
                                Log.W($"staff table: header '{head}' was {(k.train ? Staff.TrainName(k.t) : k.a?.Label)}, its tooltip now says '{tip.Replace('\n', ' ')}' - match dropped");
                            }
                        }
                        continue;
                    }
                    // the tooltip is away (FM showed it; it can stay away after the mouse left)
                    if (knownHere)
                    {
                        if (k.train) ti.TrainCols.Add((col, k.t)); else ti.AttrCols.Add((col, k.a));
                        _known[p] = (k.a, k.t, k.train, k.head, now);
                        continue;
                    }
                    if (staffish && Kind(head) == 0 && _byHead.TryGetValue(head, out var h) && !h.clash)
                    {
                        if (h.train) ti.TrainCols.Add((col, h.t)); else ti.AttrCols.Add((col, h.a));
                        _known[p] = (h.a, h.t, h.train, head, now);
                        if (_staffColLogs < 12 && _staffLogged.Add("byhead/" + head))
                        {
                            _staffColLogs++;
                            Log.W($"staff table: header '{head}' has no tooltip under it - matched by its text ({(h.train ? Staff.TrainName(h.t) : h.a?.Label)}, learned from its tooltip before)");
                        }
                    }
                }
                if (_known.Count > 400)
                {
                    var old = new List<IntPtr>();
                    foreach (var kv in _known) if (now - kv.Value.seen > 300f) old.Add(kv.Key);
                    foreach (var key in old) _known.Remove(key);
                    if (_known.Count > 400) _known.Clear();
                }
            }
            catch (Exception e) { Log.ErrOnce("header columns kept", e); }
        }

        /// A column matched by its tooltip now: remembered by address, and its header text learned ("Det" -> Determination;
        /// a text seen with two meanings, e.g. "Fitness" as an attribute and as a training category, is never used alone).
        static void Learn(IntPtr p, string head, StaffAttr a, Staff.Train t, bool train, float now)
        {
            _known[p] = (a, t, train, head, now);
            if (head.Length == 0) return;
            if (_byHead.TryGetValue(head, out var h))
            {
                if (!h.clash && (h.train != train || (train ? h.t != t : h.a != a))) _byHead[head] = (h.a, h.t, h.train, true);
            }
            else if (_byHead.Count < 500) _byHead[head] = (a, t, train, false);
        }

        /// The text of the tooltip under a header column ("Determination"), or "" (none, or away: FM is showing it).
        static string TipText(VisualElement col)
        {
            try
            {
                var tip = Ui.Q(col, null, "sitooltip");
                if (tip is null) return "";
                var stack = new Stack<VisualElement>();
                stack.Push(tip);
                int guard = 0;
                while (stack.Count > 0 && guard++ < 50)
                {
                    var e = stack.Pop();
                    var te = e.TryCast<TextElement>();
                    if (!(te is null))
                    {
                        string t = Ui.StripTags(te.text ?? "").Trim();
                        if (t.Length > 0) return t;
                    }
                    int cc = e.hierarchy.childCount;
                    for (int i = 0; i < cc; i++) stack.Push(e.hierarchy.ElementAt(i));
                }
            }
            catch { }
            return "";
        }

        /// A header column's own short text ("Det"; its #text, not the tooltip), or "".
        static string HeadText(VisualElement col)
        {
            try { return Ui.StripTags(Ui.Q(col, "text", null)?.TryCast<TextElement>()?.text ?? "").Trim(); }
            catch { return ""; }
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

            // the person this row shows: from the Position cell; in a staff table (no Position column) from the first
            // attribute or the Name cell (every cell binds to the row's item). A staff member: the staff path, never
            // FM's player lookup (each miss there counts towards re-reading the whole player list).
            var keyCell = posCell ?? (ti.AttrCols.Count > 0 || ti.TrainCols.Count > 0 || !(ti.NameCol is null) ? KeyCell(row, ti) : null);
            SI.Interop.InteropReference r = null;
            var pv = keyCell is null ? null : Game.FindPersonValue(Game.NodeFor(BindingUtils.GetViewKey(keyCell)), 2, out r, out _);
            var staff = pv is null ? null : StaffOf(r);
            if (staff != null || (posCell is null && (ti.AttrCols.Count > 0 || ti.TrainCols.Count > 0)))
            {
                ProcessStaffRow(row, ti, staff);
                return;
            }
            if (_staffRows.Remove(row.Pointer)) RestoreStaffCells(row);   // the row was a staff row (another view)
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
                if (c.name == NumName || c.name == PairName || c.name == SAttrName || c.name == TrainName) continue;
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

        // ------------------------------------------------------------ staff rows (12 Dec 2026)

        /// A staff member in NFHub's staff index for a person reference (by its index; not a player there), or null.
        /// Not while references are off for this launch (their index rule broke for a real person).
        static StaffInfo StaffOf(SI.Interop.InteropReference r)
        {
            if (r is null || Game.ReferencesDisabled) return null;
            int idx = Game.IndexOfRef(r);
            if (idx < 0 || MemReader.ByIndex(idx) != null) return null;
            return MemReader.StaffByIndex(idx);
        }

        /// The cell to read a staff table row's person from: the first attribute cell, else the Name cell.
        static VisualElement KeyCell(VisualElement row, TableInfo ti)
        {
            VisualElement name = null;
            float nx = ti.NameX + 4f;
            int cc = row.hierarchy.childCount;
            for (int i = 0; i < cc; i++)
            {
                var c = row.hierarchy.ElementAt(i);
                if (!c.ClassListContains("streamed-table__cell")) continue;
                var wb = c.worldBound;
                float l = wb.x, rr = wb.x + wb.width;
                for (int k = 0; k < ti.AttrX.Length; k++) { float ax = ti.AttrX[k] + 4f; if (ax >= l && ax < rr) return c; }
                for (int k = 0; k < ti.TrainX.Length; k++) { float tx = ti.TrainX[k] + 4f; if (tx >= l && tx < rr) return c; }
                if (name is null && nx >= l && nx < rr) name = c;
            }
            return name;
        }

        /// The name FM writes in the row's Name cell (its one #text), or "".
        static string NameText(VisualElement nameCell)
        {
            if (nameCell is null) return "";
            try { return Ui.StripTags(Ui.Q(nameCell, "text", null)?.TryCast<TextElement>()?.text ?? "").Trim(); }
            catch { return ""; }
        }

        /// The person a staff table row on screen showed under this name in the last 10 s (one person only), or null:
        /// for FM's hover card, opened from that row.
        public static StaffInfo StaffByRowName(string name)
        {
            if (string.IsNullOrEmpty(name) || !_rowNames.TryGetValue(name, out var e) || e.idx < 0) return null;
            float now = Time.realtimeSinceStartup;
            if (now - e.at > 10f || now < e.dupUntil) return null;
            return MemReader.StaffByIndex(e.idx);
        }

        /// A staff row: the true 1-20 number over each of FM's attribute words. Only for the person the row's name says
        /// and when most of FM's words fit the values; else FM's words. No CA / PA box (12 Dec 2026, the user: "not looking
        /// good over here"), also not for a staff member in a player table.
        static void ProcessStaffRow(VisualElement row, TableInfo ti, StaffInfo s)
        {
            var rp = row.Pointer;
            var cells = new List<(VisualElement cell, StaffAttr a)>();
            var trains = new List<(VisualElement cell, Staff.Train t)>();   // Coach Assignments' category cells
            VisualElement nameCell = null;
            float nx = ti.NameX + 4f;
            int cc = row.hierarchy.childCount;
            for (int i = 0; i < cc; i++)
            {
                var c = row.hierarchy.ElementAt(i);
                if (!c.ClassListContains("streamed-table__cell")) continue;
                var wb = c.worldBound;
                float l = wb.x, rr = wb.x + wb.width;
                if (nameCell is null && nx >= l && nx < rr) nameCell = c;
                StaffAttr a = null;
                for (int k = 0; k < ti.AttrX.Length; k++) { float ax = ti.AttrX[k] + 4f; if (ax >= l && ax < rr) { a = ti.AttrCols[k].a; break; } }
                bool isTrain = false;
                if (a == null)
                    for (int k = 0; k < ti.TrainX.Length; k++) { float tx = ti.TrainX[k] + 4f; if (tx >= l && tx < rr) { trains.Add((c, ti.TrainCols[k].t)); isTrain = true; break; } }
                if (!isTrain)
                {
                    // a number left from when this cell was a training cell (the columns changed): gone
                    var tl = Child(c, TrainName)?.TryCast<Label>();
                    if (!(tl is null) && tl.text.Length > 0) tl.text = "";
                }
                cells.Add((c, a));
            }
            // our labels and boxes left in the row (another view, or the row showed a player before): hidden, FM's
            // content back. No cell keeps a box.
            var now = (pos: IntPtr.Zero, ab: StaffMark, po: StaffMark);
            if (!_rowCells.TryGetValue(rp, out var was) || was != now)
            {
                CleanRow(row, now.pos, IntPtr.Zero, IntPtr.Zero);
                _rowCells[rp] = now;
            }
            _staffRows.Add(rp);

            string shown = NameText(nameCell);
            if (s != null && shown.Length > 0 && !Staff.SameName(s, shown))
            {
                if (_staffWarnLogs < 20 && _staffLogged.Add("name/" + s.Index + "/" + shown))
                {
                    _staffWarnLogs++;
                    Log.W($"staff table: the row says '{shown}', its reference is {s.Name} (index {s.Index}) - FM's words stay");
                }
                s = null;
            }
            // FM's words against the values: most must fit
            var vals = new List<(VisualElement cell, StaffAttr a, TextElement badge, string word, int v)>(cells.Count);
            int known = 0, fit = 0;
            foreach (var (cell, a) in cells)
            {
                TextElement badge = null;
                string word = "";
                int v = 0;
                if (a != null)
                {
                    badge = Ui.Q(cell, "adjectives-badge", null)?.TryCast<TextElement>();
                    word = badge is null ? "" : Ui.StripTags(badge.text ?? "").Trim();
                    v = s != null ? s.Rec.Get(a.Key) : 0;
                    if (s != null && v >= 1 && v <= 20 && Staff.IsWord(word))
                    {
                        var ok = Staff.WordFits(word, v);
                        if (ok.HasValue) { known++; if (ok.Value) fit++; }
                    }
                }
                vals.Add((cell, a, badge, word, v));
            }
            bool trust = s != null && !(known >= 3 && fit * 2 < known) && (shown.Length > 0 || known >= 3);
            if (s != null && !trust && _staffWarnLogs < 20 && _staffLogged.Add("fit/" + s.Index + "/" + known))
            {
                _staffWarnLogs++;
                Log.W(known >= 3 && fit * 2 < known
                    ? $"staff table: FM's words don't fit {s.Name}'s values ({fit} of {known}) - FM's words stay"
                    : $"staff table: too few of FM's words to check {s.Name} ({known}) and no name on the row{(ti.NameCol is null ? " (no Name column)" : "")} - FM's words stay");
            }
            bool nums = trust && Plugin.StaffAttributeNumbers.Value;
            foreach (var (cell, a, badge, word, v) in vals) PaintStaffCell(cell, badge, nums && a != null && Staff.IsWord(word) && v >= 1 && v <= 20 ? v : 0);
            // Coach Assignments: FM's own stars in each category cell as a 1-5 number (the user: "has to be from 1 to 5
            // matching the stars"), read from the cell's star widget, so it never differs from the stars drawn. Every row,
            // the human manager's too (no staff lookup needed).
            var fmStars = new List<string>(trains.Count);
            foreach (var (cell, t) in trains) fmStars.Add(PaintTrainCell(cell, Plugin.StaffAttributeNumbers.Value));
            if (trains.Count > 0 && _trainRowLogs < 24 && _staffLogged.Add("trainrow/" + (s?.Index ?? -1) + "/" + shown))
            {
                // FM's stars next to NFHub's for the coach given that one category only (FM gives fewer stars to a coach
                // with several), to check the reading
                _trainRowLogs++;
                var parts = new List<string>();
                for (int k = 0; k < trains.Count; k++)
                {
                    var t = trains[k].t;
                    parts.Add($"{Staff.TrainDefOf(t)?.Short} FM {fmStars[k]}" + (trust ? $" / NFHub {Staff.TrainStars(s.Rec, t):0.#} alone" : ""));
                }
                Log.W($"coach assignments: '{shown}'" + (trust ? $" (index {s.Index})" : " (not in NFHub's staff list)") + ": " + string.Join(", ", parts));
            }
            // the name -> person map for FM's hover card: a name seen on two people (or on a row not trusted, -1) in
            // the last 10 s is no one's for 10 s
            if (shown.Length > 0)
            {
                float t0 = Time.realtimeSinceStartup;
                int idx = trust ? s.Index : -1;
                bool had = _rowNames.TryGetValue(shown, out var was2) && t0 - was2.at < 10f;
                _rowNames[shown] = (idx, t0, had && was2.idx != idx ? t0 + 10f : had ? was2.dupUntil : 0f);
            }
            if (trust)
            {
                StatPersons++;
                int attrCells = cells.FindAll(x => x.a != null).Count;
                if (attrCells > 0 && _staffRowLogs < 30 && _staffLogged.Add("row/" + s.Index))
                {
                    _staffRowLogs++;
                    Log.W($"staff table: {s.Name} (index {s.Index}, CA {s.Rec.CA}, PA {s.Rec.PA}): {attrCells} attribute cells" +
                          (known > 0 ? $", FM's words fit {fit} of {known}" : ""));
                }
            }
        }

        /// v (1-20): NFHub's number over FM's word in an attribute cell, FM's word hidden; 0: FM's word back.
        static void PaintStaffCell(VisualElement cell, TextElement badge, int v)
        {
            var l = Child(cell, SAttrName)?.TryCast<Label>();
            if (v <= 0 || badge is null)
            {
                if (!(l is null) && l.text.Length > 0)
                {
                    l.text = "";
                    var b = badge ?? Ui.Q(cell, "adjectives-badge", null);
                    if (!(b is null)) b.style.visibility = new StyleEnum<Visibility>(StyleKeyword.Null);
                }
                return;
            }
            if (l is null)
            {
                l = Ui.Text("", 14f, Color.white, true);
                l.name = SAttrName;
                l.pickingMode = PickingMode.Ignore;
                Ui.Absolute(l, left: 0f, top: 0f, bottom: 0f);
                l.style.unityTextAlign = new StyleEnum<TextAnchor>(TextAnchor.MiddleLeft);
                l.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.NoWrap);
                cell.Add(l);
            }
            string text = v.ToString();
            if (l.text != text) l.text = text;
            try
            {
                var want = Th.FmStaffAttr(v);
                if (l.resolvedStyle.color != want) l.style.color = new StyleColor(want);
                float fs = badge.resolvedStyle.fontSize;
                if (fs > 0 && Math.Abs(l.resolvedStyle.fontSize - fs) > 0.1f) l.style.fontSize = new StyleLength(fs);
            }
            catch { }
            if (badge.resolvedStyle.visibility != Visibility.Hidden) badge.style.visibility = new StyleEnum<Visibility>(Visibility.Hidden);
        }

        /// FM's words back in every cell of a row that was a staff row (the view dropped its attribute columns), and no
        /// training numbers.
        static void RestoreStaffCells(VisualElement row)
        {
            int cc = row.hierarchy.childCount;
            for (int i = 0; i < cc; i++)
            {
                var c = row.hierarchy.ElementAt(i);
                if (!c.ClassListContains("streamed-table__cell")) continue;
                PaintStaffCell(c, null, 0);
                PaintTrainCell(c, false);
            }
        }

        /// FM's stars of a Coach Assignments cell as a number from 0.5 to 5 ("3.5", "4"; a range "3-3.5"), written at the
        /// cell's right end, right of FM's tick box and stars (UI dump 12 Dec: the stars end ~75 px before the cell's right
        /// edge). Read from the cell's FMStarRatingTemp like RoleNumbers: FM's number, 20 = 5 stars, 11 = half a star, 1-10
        /// the youth scale (half stars too). None when FM shows no stars, when off, or when there's no room (a narrow
        /// column). Nothing of FM's is changed or hidden. Returns the raw reading, for the log.
        static string PaintTrainCell(VisualElement cell, bool on)
        {
            var l = Child(cell, TrainName)?.TryCast<Label>();
            string text = "", raw = "none";
            float top = 0f;
            var box = Ui.Q(cell, null, "fm-star-rating-container");
            var w = box?.parent?.TryCast<FM.UI.FMStarRatingTemp>();
            if (!(w is null))
            {
                int min = w.m_unmappedMinValue, max = w.m_unmappedMaxValue;
                bool ready = w.m_minValueReady && w.m_maxValueReady;
                raw = ready ? (min == max ? min.ToString() : min + "-" + max) : "not ready";
                if (on && ready && min >= 1 && max >= 1 && max <= 20 && min <= 20)
                {
                    float s1 = StarsOf(min), s2 = StarsOf(max);   // FM's scale isn't in order across 10 / 11
                    float a = Math.Min(s1, s2), b = Math.Max(s1, s2);
                    string st = a == b ? StarText(b) : StarText(a) + "-" + StarText(b);
                    float free = cell.worldBound.xMax - box.worldBound.xMax;
                    if (b >= 0.5f && free >= 10f + 4f + st.Length * 9f)   // 10 px inset, 4 px gap, ~9 px a character
                    {
                        text = st;
                        top = b;
                    }
                }
            }
            if (text.Length == 0)
            {
                if (!(l is null) && l.text.Length > 0) l.text = "";
                return raw;
            }
            if (l is null)
            {
                l = Ui.Text("", 14f, Color.white, true);
                l.name = TrainName;
                l.pickingMode = PickingMode.Ignore;
                Ui.Absolute(l, right: 10f, top: 0f, bottom: 0f);
                l.style.unityTextAlign = new StyleEnum<TextAnchor>(TextAnchor.MiddleRight);
                l.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.NoWrap);
                cell.Add(l);
            }
            if (l.text != text) l.text = text;
            // NFHub's attribute colours on the 1-20 scale (5 stars = 20)
            var want = Th.FmStaffAttr(Math.Max(1, Math.Min(20, (int)Math.Round(top * 4f))));
            if (l.resolvedStyle.color != want) l.style.color = new StyleColor(want);
            return raw;
        }

        /// FM's star number (20 = 5 stars, 11 = half a star, 1-10 the youth scale: half stars) as stars.
        static float StarsOf(int v) => (v > 10 ? v - 10 : v) / 2f;

        static string StarText(float stars) => stars == (int)stars ? ((int)stars).ToString() : stars.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);

        /// FM's Coach Assignments table on screen (seen in the last 2 s), or null: for its coach panel (StaffProfile).
        public static VisualElement TrainTable()
        {
            float now = Time.realtimeSinceStartup;
            foreach (var t in _tables.Values)
                if (t.TrainCols.Count > 0 && now - t.LastSeen < 2f && Ui.Attached(t.Table)) return t.Table;
            return null;
        }
    }
}
