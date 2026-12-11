using System;
using System.Collections.Generic;
using System.Linq;
using SI.Bindable;
using SI.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace FM27CAPA
{
    /// FM's staff profile (Panel "NonPlayerReport", UI dump of 5 Dec 2026):
    ///  - a number at the right end of each row of the "Preferred Jobs" table (StreamedTable "roles-managerial /
    ///    -coaching / -scouting / -medical"): NFHub's 1-20 rating for that job (Staff.Rating, the same as NFHub's staff
    ///    detail), 0.9.20. FM's own circle in the row (SIRadialGauge "Radial") is NOT an ability rating: it is the
    ///    person's job preference, StaffRoles.*StaffRoles[].PropertyValue 1-20 (1 = won't consider it), drawn as
    ///    (value - 1) / 18 of the circle (checked 5 Dec 2026 through MCPFM: Landucci Assistant Coach 20 = 100%, Coach 15 =
    ///    77.78%, Goalkeeping Coach 8 = 38.89%, Loan Manager 1 = 0%). It is only logged. Rows are recycled, so every
    ///    visible row is re-read a few times per second; nothing but our own label is changed.
    ///  - an NFHUB button left of FM's Actions button (VisualElement "FrameActions"), which opens NFHub on this person.
    ///
    /// The person: unlike the player card (BindingRoot > ComponentElement "ComponentElement", ProfileBadge), the staff
    /// card has an unnamed ComponentElement and binds below it, so the card's own root node (the child of the global
    /// binding root, e.g. "0ae42127e374d4a42acdcc948831ba1552") is found from its first bound element and searched for
    /// a person reference that NFHub's staff index knows (0.9.20; 0.9.19 found nobody).
    static class StaffProfile
    {
        const string NumName = "capa-jobnum", BtnName = "capa-hub-open-staff";
        static float _next, _personAt;
        static IntPtr _panelPtr;
        static StaffInfo _s;
        static string _name = "";
        static int _rowLogs, _btnLogs, _personLogs, _missLogs;
        static VisualElement _btn;
        static Il2CppSystem.Action _hubAction;
        static readonly HashSet<string> _logged = new();

        /// From Plugin.Update (main thread, outside FM's callbacks).
        public static void Tick()
        {
            float now = Time.realtimeSinceStartup;
            if (now < _next) return;
            _next = now + 0.3f;
            try { Step(now); }
            catch (Exception e) { Log.ErrOnce("staff profile", e); }
        }

        static void Step(float now)
        {
            if (Hub.IsOpen) return;
            var root = Ui.MainRoot();
            var panel = root is null ? null : FindPanel(root);
            if (panel is null) { _panelPtr = IntPtr.Zero; _s = null; return; }
            // 0.10.23: also when the card's name changed (FM shows another person in the same panel): the attribute
            // numbers must never stand on someone else's rows, even for the second until the 1 s look-up
            if (panel.Pointer != _panelPtr || now - _personAt > 1f || HeaderName(panel) != _name)
            {
                bool fresh = panel.Pointer != _panelPtr;
                _panelPtr = panel.Pointer;
                _personAt = now;
                var was = _s;
                _name = HeaderName(panel);
                _s = PanelStaff(panel, _name, out int idx, out string where);
                if ((fresh || !ReferenceEquals(was, _s)) && _personLogs++ < 30)
                    Log.W(_s != null
                        ? $"staff profile: {_s.Name} (person index {idx}, CA {_s.Rec.CA}, PA {_s.Rec.PA}; found at {where})"
                        : $"staff profile: '{_name}' not found in NFHub's staff index ({where})");
            }
            if (Plugin.ShowHub.Value) EnsureButton(panel);
            if (Plugin.RoleNumbersInProfile.Value) PaintJobs(panel);
            if (Plugin.StaffAttributeNumbers.Value) PaintAttrs(panel);
        }

        /// The staff profile on screen (the top one), or null.
        static VisualElement FindPanel(VisualElement root)
        {
            var list = new List<VisualElement>();
            Ui.FindByName(root, "NonPlayerReport", 5, list);
            VisualElement best = null;
            foreach (var p in list)
            {
                try
                {
                    if (!p.visible) continue;
                    var wb = p.worldBound;
                    if (wb.width < 50 || wb.height < 50) continue;
                    best = p;   // later = higher in the stack
                }
                catch { }
            }
            return best;
        }

        // ------------------------------------------------------------ who the card shows

        /// The person the card shows, as NFHub's staff index knows him, or null. where: for capa.log.
        static StaffInfo PanelStaff(VisualElement panel, string header, out int idx, out string where)
        {
            idx = -1;
            var node = FirstBoundNode(panel);
            if (node is null) { where = "no element on the card bound below the global root"; return null; }
            // up to the card's own root: the child of the global root. The global root is named "." and has a parent
            // of its own (0.9.20 climbed onto it: capa.log "found at '..0ae42127...154A.Person'"), so stop below it by name.
            for (int up = 0; up < 40; up++)
            {
                IReadOnlyNode p = null, pp = null;
                try { p = node.Parent; } catch { }
                if (p is null || NameOf(p) == ".") break;   // node is a top-level root
                try { pp = p.Parent; } catch { }
                if (pp is null) break;   // p is the top
                node = p;
            }
            string rootName = NameOf(node);
            if (rootName == ".") { where = "the card's bound element is the global root"; return null; }

            // every staff member referenced on the card's top three levels, shallowest first
            var hits = new List<(StaffInfo s, int idx, string path)>();
            var queue = new Queue<(IReadOnlyNode n, int depth, string path)>();
            queue.Enqueue((node, 0, rootName));
            int seen = 0;
            while (queue.Count > 0 && seen < 400)
            {
                var (n, depth, path) = queue.Dequeue();
                seen++;
                TypedValue v = null;
                try { v = n.Value; } catch { }
                var r = v is null ? null : Game.AsRef(v);
                if (!(r is null) && IsPersonRef(r))
                {
                    int i = Game.IndexOfRef(r);
                    var s = i >= 0 ? MemReader.StaffByIndex(i) : null;
                    if (s != null && !hits.Exists(h => h.idx == i)) hits.Add((s, i, path));
                }
                if (depth >= 2) continue;
                IReadOnlyNode c = null;
                try { c = n.FirstChild; } catch { }
                for (int guard = 0; !(c is null) && guard < 200; guard++)
                {
                    queue.Enqueue((c, depth + 1, path + "." + NameOf(c)));
                    try { c = c.NextSibling; } catch { break; }
                }
            }
            if (hits.Count == 0)
            {
                where = $"no staff member bound under '{rootName}', {seen} nodes looked at";
                if (_missLogs++ < 3) Log.W($"staff profile: card root '{rootName}' children: {ChildNames(node)}");
                return null;
            }
            // the one named in the card's header, else the shallowest
            var pick = hits[0];
            foreach (var h in hits)
                if (SameName(h.s, header)) { pick = h; break; }
            idx = pick.idx;
            where = $"'{pick.path}'" + (hits.Count > 1 ? $", {hits.Count} staff members on the card" : "") +
                    (SameName(pick.s, header) ? "" : $", header says '{header}'");
            return pick.s;
        }

        static bool IsPersonRef(SI.Interop.InteropReference r)
        {
            try { var t = Game.RN(r.ID.id); return t == "person" || t == "nonplayer"; }
            catch { return false; }
        }

        static bool SameName(StaffInfo s, string header)
        {
            if (string.IsNullOrEmpty(header)) return false;
            return string.Equals(s.Name, header, StringComparison.OrdinalIgnoreCase)
                || string.Equals(s.Full, header, StringComparison.OrdinalIgnoreCase)
                || string.Equals(s.Common, header, StringComparison.OrdinalIgnoreCase);
        }

        static string NameOf(IReadOnlyNode n)
        {
            try { var s = n.Name; return string.IsNullOrEmpty(s) ? "?" : s; } catch { return "?"; }
        }

        static string ChildNames(IReadOnlyNode n)
        {
            var names = new List<string>();
            IReadOnlyNode c = null;
            try { c = n.FirstChild; } catch { }
            for (int guard = 0; !(c is null) && guard < 40; guard++)
            {
                names.Add(NameOf(c));
                try { c = c.NextSibling; } catch { break; }
            }
            return names.Count == 0 ? "none" : string.Join(", ", names);
        }

        /// The binding node of the first element under the panel that is bound below the global root (breadth first, a
        /// few levels; an element bound to the global root itself is passed over).
        static IReadOnlyNode FirstBoundNode(VisualElement panel)
        {
            var q = new Queue<(VisualElement, int)>();
            q.Enqueue((panel, 0));
            int looked = 0;
            while (q.Count > 0 && looked++ < 400)
            {
                var (e, d) = q.Dequeue();
                try
                {
                    var k = BindingUtils.GetViewKey(e);
                    if (k.m_key != 0)
                    {
                        var n = Game.NodeFor(k);
                        if (!(n is null) && NameOf(n) != ".") return n;
                    }
                }
                catch { }
                if (d >= 6) continue;
                int cc = 0;
                try { cc = e.hierarchy.childCount; } catch { }
                for (int i = 0; i < cc; i++)
                {
                    VisualElement ch = null;
                    try { ch = e.hierarchy.ElementAt(i); } catch { }
                    if (!(ch is null)) q.Enqueue((ch, d + 1));
                }
            }
            return null;
        }

        /// The name in the card's header (the big name text).
        static string HeaderName(VisualElement panel)
        {
            try { return Ui.StripTags(Ui.Q(panel, null, "fm-universe-20px")?.TryCast<TextElement>()?.text ?? ""); }
            catch { return ""; }
        }

        // ------------------------------------------------------------ NFHUB button

        static void EnsureButton(VisualElement panel)
        {
            var fa = Ui.Q(panel, "FrameActions", null);
            var row = fa?.hierarchy.parent;
            if (row is null) return;
            if (Ui.Attached(_btn) && !(_btn.parent is null) && Ui.Same(_btn.parent, row)) return;
            try { _btn?.RemoveFromHierarchy(); } catch { }
            _btn = Build();
            int at = row.IndexOf(fa);
            row.Insert(at < 0 ? row.childCount : at, _btn);
            if (_btnLogs++ < 5) Log.W("NFHUB button added to the staff profile (left of Actions)");
        }

        static VisualElement Build()
        {
            var b = new Button { text = "", name = BtnName };
            _hubAction ??= (Action)OnClick;   // kept referenced for the process lifetime
            b.add_clicked(_hubAction);
            Ui.Row(b);
            Ui.Box(b, Th.Fm("#F5C542", 0.12f), 6f, Th.Fm("#F5C542", 0.55f), 1f);
            Ui.Pad(b, 12f, 0f);
            Ui.Margin(b, 0f, 0f, 12f, 0f);
            b.style.height = new StyleLength(32f);
            b.style.alignSelf = new StyleEnum<Align>(Align.Center);
            b.style.justifyContent = new StyleEnum<Justify>(Justify.Center);
            b.Add(Ui.Text("NFHUB  ›", 15f, Th.Fm("#F5C542"), true));
            return b;
        }

        static void OnClick()
        {
            try
            {
                if (Hub.IsOpen) return;
                Log.W($"NFHub button on the staff profile: {(_s?.Name ?? _name)} ({(_s == null ? "not in the index" : "found")})");
                Hub.OpenOnStaff(_s, _name);
            }
            catch (Exception e) { Log.Err("NFHub button (staff)", e); }
        }

        // ------------------------------------------------------------ attribute numbers (0.10.23)
        //
        // The user, on Calum McFarlane's profile (11 Dec 2026): "numbers, not words". FM27 shows a staff member's
        // attributes as words (Good, Competent, Reasonable...). UI dump of 11 Dec (Ianni, Coaching tab): each row is
        // #container > [ .. > SIText #attribute-name ] + [ BindingRemapper > .. > BindableSwitchElement > SIStyleSetter
        // #adjectives-container > SIText #adjectives-badge 'Very Good' (class coaching-rating-very-good-text-colour) ].
        // The 5 Dec dump had a number in SIText #attribute-value instead (0.10.23's first try looked only for that, and
        // matched only the section headers' "Ability"). Rows are found by #attribute-name; the value is the row's
        // #adjectives-badge, else its #attribute-value. Where it is a word, FM's text is hidden and NFHub's true 1-20
        // value from memory (Staff.Attrs, by the name) is drawn in its place, right-aligned, in FM's colour for the row.
        // FM's text itself isn't changed (SIText styles text asynchronously and would put the word back). A row FM
        // shows as a number, or an attribute NFHub doesn't read, stays FM's.

        const string AttrNumName = "capa-attrnum";
        static Dictionary<string, StaffAttr> _byLabel;
        static readonly HashSet<string> _attrLogged = new();
        static readonly Dictionary<string, (int lo, int hi, int n)> _wordBands = new();   // FM's word -> NFHub's values seen with it
        static int _attrPersonLogs, _attrUnknownLogs, _bandLogs;

        static void PaintAttrs(VisualElement panel)
        {
            if (_byLabel == null)
            {
                var d = Staff.Attrs.ToDictionary(a => a.Label, StringComparer.OrdinalIgnoreCase);
                // FM's English spells it "Analyzing Data" (Scouting tab, 11 Dec); NFHub's label is "Analysing Data"
                foreach (var a in Staff.Attrs)
                    if (a.Label.IndexOf("Analys", StringComparison.OrdinalIgnoreCase) >= 0)
                        d[a.Label.Replace("Analys", "Analyz")] = a;
                _byLabel = d;
            }
            var names = UQueryExtensions.Query(panel, "attribute-name", null).ToList();
            var s = _s;
            var seen = new List<string>();
            for (int i = 0; i < names.Count; i++)
            {
                var nameEl = names[i]?.TryCast<TextElement>();
                var row = nameEl?.parent?.parent;   // the row's #container
                // a section header's name sits higher up ("Knowledge": its parent's parent is the whole right column,
                // whose first badge is Adaptability's - the header took that row's number away again on every step)
                if (nameEl is null || row is null || row.name != "container") continue;
                var fm = (Ui.Q(row, "adjectives-badge", null) ?? Ui.Q(row, "attribute-value", null))?.TryCast<TextElement>();
                var holder = fm?.parent;
                if (fm is null || holder is null) continue;
                string word = Ui.StripTags(fm.text ?? "").Trim();
                string title = Ui.StripTags(nameEl.text ?? "").Trim();
                bool isWord = word.Length > 0 && !word.All(char.IsDigit) && word != "Ability";   // "Ability": a section header
                StaffAttr a = null;
                bool known = isWord && _byLabel.TryGetValue(title, out a);
                int v = known && s != null ? s.Rec.Get(a.Key) : 0;
                bool show = known && v >= 1 && v <= 20;
                var l = Ui.Q(holder, AttrNumName, null)?.TryCast<Label>();
                if (!show)
                {
                    if (!(l is null) && l.text.Length > 0)
                    {
                        l.text = "";
                        fm.style.visibility = new StyleEnum<Visibility>(StyleKeyword.Null);
                    }
                    if (s != null && isWord && !known && title.Length > 0 && _attrUnknownLogs < 10 && _attrLogged.Add("?" + title))
                    {
                        _attrUnknownLogs++;
                        Log.W($"staff attribute numbers: '{title}' ({word}) isn't an attribute NFHub reads - FM's word stays");
                    }
                    continue;
                }
                if (l is null)
                {
                    l = Ui.Text("", 14f, Color.white, true);
                    l.name = AttrNumName;
                    l.pickingMode = PickingMode.Ignore;
                    Ui.Absolute(l, right: 0f, top: 0f, bottom: 0f);
                    l.style.unityTextAlign = new StyleEnum<TextAnchor>(TextAnchor.MiddleRight);
                    l.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.NoWrap);
                    holder.Add(l);
                }
                string text = v.ToString();
                if (l.text != text) l.text = text;
                try
                {
                    var rs = fm.resolvedStyle;   // FM's text size for the row; the colour is NFHub's (0.10.23: as on NFHub's staff page)
                    var want = Th.FmStaffAttr(v);
                    if (l.resolvedStyle.color != want) l.style.color = new StyleColor(want);
                    if (rs.fontSize > 0 && Math.Abs(l.resolvedStyle.fontSize - rs.fontSize) > 0.1f) l.style.fontSize = new StyleLength(rs.fontSize);
                }
                catch { }
                if (fm.resolvedStyle.visibility != Visibility.Hidden) fm.style.visibility = new StyleEnum<Visibility>(Visibility.Hidden);
                if (_attrLogged.Add(s.Index + "/" + a.Key))
                {
                    seen.Add($"{a.Label} {word}={v}");
                    _wordBands.TryGetValue(word, out var b);
                    _wordBands[word] = b.n == 0 ? (v, v, 1) : (Math.Min(b.lo, v), Math.Max(b.hi, v), b.n + 1);
                }
            }
            if (seen.Count > 0 && _attrPersonLogs < 40)
            {
                _attrPersonLogs++;
                Log.W($"staff attribute numbers: {s.Name}: " + string.Join(", ", seen));
                if (_bandLogs < 12 && (_attrPersonLogs <= 3 || _attrPersonLogs % 5 == 0))
                {
                    _bandLogs++;
                    Log.W("staff attribute numbers: FM's words against NFHub's values so far: "
                          + string.Join(", ", _wordBands.OrderBy(kv => kv.Value.lo).Select(kv => $"{kv.Key} {(kv.Value.lo == kv.Value.hi ? kv.Value.lo.ToString() : kv.Value.lo + "-" + kv.Value.hi)} ({kv.Value.n})")));
                }
            }
        }

        // ------------------------------------------------------------ job ratings

        static void PaintJobs(VisualElement panel)
        {
            var tables = UQueryExtensions.Query(panel, null, "streamed-table").ToList();
            for (int i = 0; i < tables.Count; i++)
            {
                string n = tables[i].name;
                if (n == null || !n.StartsWith("roles-")) continue;
                var rows = UQueryExtensions.Query(tables[i], null, "streamed-table__row").ToList();
                for (int k = 0; k < rows.Count; k++) PaintRow(rows[k], n);
            }
        }

        static void PaintRow(VisualElement row, string table)
        {
            var cells = UQueryExtensions.Query(row, null, "streamed-table__cell").ToList();
            if (cells.Count == 0) return;
            var cell = cells[cells.Count - 1];   // the job's name: its right end is free
            string title = Ui.StripTags(Ui.Q(row, "text", null)?.TryCast<TextElement>()?.text ?? "");
            var role = Staff.RoleOfTitle(title);
            var s = _s;
            bool show = s != null && role != Staff.Role.Any;
            double rating = show ? Staff.Rating(s.Rec, role) : 0;
            int v = show ? Staff.Round(rating) : 0;

            var l = Ui.Q(cell, NumName, null)?.TryCast<Label>();
            if (l is null)
            {
                if (!show) return;
                l = Ui.Text("", 14f, Th.Fm("#FFFFFF"), true);
                l.name = NumName;
                Ui.Absolute(l, right: 12f, top: 0f, bottom: 0f);
                l.style.unityTextAlign = new StyleEnum<TextAnchor>(TextAnchor.MiddleRight);
                cell.Add(l);
            }
            string text = show ? v.ToString() : "";
            if (l.text != text) l.text = text;
            if (show)   // 0.10.23: NFHub's colours (as on its staff page), checked every pass: the paper may be decided later
            {
                var want = Th.FmStaffAttr(v);
                if (l.resolvedStyle.color != want) l.style.color = new StyleColor(want);
            }
            if (_rowLogs < 80 && !string.IsNullOrEmpty(title)) LogRow(row, table, title, role, s, rating);
        }

        /// Each job once per person (capa.log): NFHub's rating, and FM's preference from the circle for reference.
        static void LogRow(VisualElement row, string table, string title, Staff.Role role, StaffInfo s, double rating)
        {
            string key = (s?.Index ?? -1) + "/" + title;
            if (!_logged.Add(key)) return;
            _rowLogs++;
            string pref = "no circle";
            var g = Ui.Q(row, "Radial", null)?.TryCast<SIRadialGauge>();
            if (!(g is null) && g.m_hasValue && g.m_radialMaxValue > g.m_radialMinValue)
            {
                int p = 1 + Staff.Round(18.0 * (g.m_current - g.m_radialMinValue) / (g.m_radialMaxValue - g.m_radialMinValue));
                pref = p >= 19 ? "19-20" : p.ToString();
            }
            string shown = s == null ? "nothing (person unknown)" : role == Staff.Role.Any ? "nothing (job not known to NFHub)" : $"{Staff.Round(rating)} ({rating:0.0})";
            Log.W($"staff job rating: {(s?.Name ?? _name)} '{title}' shows {shown}; FM's wish for it {pref} of 20 (table {table})");
        }
    }
}
