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
    ///  - CA / PA tiles at the right end of the header's name row, as on a player's profile (12 Dec 2026).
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
            if (!(root is null) && Plugin.StaffAttributeNumbers.Value) { PaintCards(root); PaintAssignments(); }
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
            if (Plugin.ShowProfileBadge.Value) PaintTiles(panel); else HideTiles();
            if (Plugin.RoleNumbersInProfile.Value) PaintJobs(panel);
            if (Plugin.StaffAttributeNumbers.Value) PaintAttrs(panel, _s, "profile");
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

        static bool SameName(StaffInfo s, string header) => Staff.SameName(s, header);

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

        // ------------------------------------------------------------ CA / PA tiles in the header (12 Dec 2026)
        //
        // The user picked "Staff CA/PA tiles on FM's staff profile header, like the CA/PA tiles on a player's profile".
        // UI dumps of 5 and 11 Dec (Landucci, Ianni): the header body #report-player-full-header-max-body holds, first,
        // the name row (.row-direction-normal.flex-1-0-0, 1093 px wide; the name, job, nation and age block uses 203 px
        // of it), then the row with the status flags, NFHUB and Actions, then the contract and caps. The tiles go at the
        // right end of the name row, placed absolutely as the player's (ProfileBadge): FM's name block keeps its width.
        // The name row has no width of its own (flex 1 0 0: what the other blocks leave), so in a narrower window the
        // tiles would cover FM's name, job and age (review of 12 Dec): they are hidden while the row's free width right
        // of FM's blocks is less than theirs. Jonukas doesn't restyle this header (no pf- classes there).
        // Shown only when the person NFHub found is the one the header names (PanelStaff takes the first person on the
        // card when no one has the header's name). Another header layout (no #report-player-full-header-max-body): no
        // tiles, logged - never into an FM container this wasn't checked against.

        const string TilesName = "capa-staff-capa";
        static VisualElement _tiles, _caTile, _paTile;
        static Label _caNum, _paNum;
        static bool _tilesLight;   // the paper the tiles' frames and captions were coloured for (Th.FmLight)
        static int _tileAttach, _tileLogs, _tileHostLogs, _tileRoomLogs;
        static float _tilesW;   // the tiles' width when last shown (0: not measured yet; 286 = 2 x 138 + 10 assumed)
        static readonly HashSet<string> _tileLogged = new();

        static void PaintTiles(VisualElement panel)
        {
            var host = NameRow(panel);
            if (host is null)
            {
                HideTiles();
                if (_tileHostLogs++ < 3) Log.W("staff profile: no name row in the header (#report-player-full-header-max-body) - no CA / PA tiles");
                return;
            }
            if (!(Ui.Attached(_tiles) && !(_tiles.parent is null) && Ui.Same(_tiles.parent, host)))
            {
                try { _tiles?.RemoveFromHierarchy(); } catch { }
                BuildTiles();
                host.Add(_tiles);
                if (++_tileAttach <= 5 || _tileAttach % 50 == 0) Log.W($"staff profile: CA / PA tiles attached #{_tileAttach}");
            }
            var s = _s;
            bool show = s != null && s.Rec != null && SameName(s, _name);
            if (show)
            {
                float free = FreeWidth(host), need = (_tilesW > 0f ? _tilesW : 286f) + 16f;
                if (free >= 0f && free < need)
                {
                    show = false;
                    if (_tileRoomLogs < 5 && _tileLogged.Add("room/" + (int)(free / 50f)))
                    {
                        _tileRoomLogs++;
                        Log.W($"staff profile tiles: hidden - {free:0} px free right of FM's name block, {need:0} needed (narrow window)");
                    }
                }
            }
            var want = show ? DisplayStyle.Flex : DisplayStyle.None;
            if (_tiles.resolvedStyle.display != want) _tiles.style.display = new StyleEnum<DisplayStyle>(want);
            if (!show)
            {
                if (s != null && _tileLogs < 30 && _tileLogged.Add("x/" + s.Index + "/" + _name))
                {
                    _tileLogs++;
                    Log.W($"staff profile tiles: hidden - the header says '{_name}', NFHub found {s.Name} (index {s.Index})");
                }
                return;
            }
            if (Th.FmLight != _tilesLight)   // FM's paper was decided after the build: frames and captions again
            {
                _tilesLight = Th.FmLight;
                foreach (var t in new[] { _caTile, _paTile })
                {
                    ProfileBadge.TileFrame(t, false);
                    if (t.hierarchy.childCount > 0) t.hierarchy.ElementAt(0).style.color = new StyleColor(Th.Fm("#AEB6BF"));
                }
            }
            TileNum(_caNum, s.Rec.CA);
            TileNum(_paNum, s.Rec.PA);
            try { float w = _tiles.worldBound.width; if (w > 0f && !float.IsNaN(w)) _tilesW = w; } catch { }
            if (_tileLogs < 30 && _tileLogged.Add(s.Index + "/" + s.Rec.CA + "/" + s.Rec.PA))
            {
                _tileLogs++;
                Log.W($"staff profile tiles: {s.Name} CA {s.Rec.CA}, PA {s.Rec.PA} (index {s.Index})");
            }
        }

        static void HideTiles()
        {
            if (Ui.Attached(_tiles) && _tiles.resolvedStyle.display != DisplayStyle.None)
                _tiles.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
        }

        /// The name row's width right of FM's own blocks in it (ours left out); -1 while it isn't laid out.
        static float FreeWidth(VisualElement host)
        {
            var hb = host.worldBound;
            if (float.IsNaN(hb.width) || hb.width <= 0f) return -1f;
            float used = hb.xMin;
            int n = host.hierarchy.childCount;
            for (int i = 0; i < n; i++)
            {
                var c = host.hierarchy.ElementAt(i);
                if (c is null || Ui.Same(c, _tiles) || c.resolvedStyle.display == DisplayStyle.None) continue;
                var wb = c.worldBound;
                if (!float.IsNaN(wb.xMax) && wb.width > 0f) used = Math.Max(used, wb.xMax);
            }
            return hb.xMax - used;
        }

        /// The header's name row: the child of #report-player-full-header-max-body that holds the big name.
        static VisualElement NameRow(VisualElement panel)
        {
            var body = Ui.Q(panel, "report-player-full-header-max-body", null);
            if (body is null) return null;
            int n = body.hierarchy.childCount;
            for (int i = 0; i < n; i++)
            {
                var c = body.hierarchy.ElementAt(i);
                if (c is null) continue;
                if (!(Ui.Q(c, null, "fm-universe-20px") is null)) return c;
            }
            return null;
        }

        static void BuildTiles()
        {
            _tiles = new VisualElement { name = TilesName, pickingMode = PickingMode.Ignore };
            Ui.Row(_tiles);   // centred in the row's height
            Ui.Absolute(_tiles, right: 0f, top: 0f, bottom: 0f);
            _tiles.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);   // until the person is known
            _caTile = ProfileBadge.Tile("CURRENT ABILITY", out _caNum, false, "capa-staff-ca");
            _paTile = ProfileBadge.Tile("POTENTIAL ABILITY", out _paNum, false, "capa-staff-pa");
            _caTile.pickingMode = PickingMode.Ignore;
            _paTile.pickingMode = PickingMode.Ignore;
            Ui.Margin(_paTile, 10f, 0f, 0f, 0f);
            _tiles.Add(_caTile);
            _tiles.Add(_paTile);
            _tilesLight = Th.FmLight;
        }

        /// A tile's number in NFHub's tier colours (Th.FmTier); "–" in the caption colour when memory has none.
        static void TileNum(Label l, int v)
        {
            string text = v > 0 ? v.ToString() : "–";
            if (l.text != text) l.text = text;
            var want = v > 0 ? Th.FmTier(v) : Th.Fm("#AEB6BF");
            if (l.resolvedStyle.color != want) l.style.color = new StyleColor(want);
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
        static readonly HashSet<string> _attrLogged = new();
        static readonly Dictionary<string, (int lo, int hi, int n)> _wordBands = new();   // FM's word -> NFHub's values seen with it
        static readonly HashSet<string> _misfitLogged = new();
        static int _attrPersonLogs, _attrUnknownLogs, _bandLogs, _misfitLogs;

        /// FM's attribute words under scope (the profile's panel, or the hover card's attribute tile) as NFHub's numbers
        /// for s. Null s, or FM's words not fitting s's values (Staff.WordFits: fewer than half of 3 or more known words),
        /// shows FM's words. where: "profile" / "card", for capa.log.
        static void PaintAttrs(VisualElement scope, StaffInfo s, string where)
        {
            var names = UQueryExtensions.Query(scope, "attribute-name", null).ToList();
            var rows = new List<(TextElement fm, VisualElement holder, string word, string title, StaffAttr a, int v, bool isWord)>();
            int known = 0, fit = 0;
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
                bool isWord = Staff.IsWord(word) && word != "Ability";   // "Ability": a section header
                var a = isWord ? Staff.AttrByLabel(title) : null;
                int v = a != null && s != null ? s.Rec.Get(a.Key) : 0;
                if (a != null && v >= 1 && v <= 20)
                {
                    var ok = Staff.WordFits(word, v);
                    if (ok.HasValue) { known++; if (ok.Value) fit++; }
                }
                rows.Add((fm, holder, word, title, a, v, isWord));
            }
            bool trust = s != null && !(known >= 3 && fit * 2 < known);
            if (s != null && !trust && _misfitLogs < 12 && _misfitLogged.Add(where + "/" + s.Index))
            {
                _misfitLogs++;
                Log.W($"staff attribute numbers ({where}): FM's words don't fit {s.Name}'s values ({fit} of {known}) - another person on screen? FM's words stay");
            }
            var seen = new List<string>();
            foreach (var (fm, holder, word, title, a, v, isWord) in rows)
            {
                bool show = trust && a != null && v >= 1 && v <= 20;
                var l = Ui.Q(holder, AttrNumName, null)?.TryCast<Label>();
                if (!show)
                {
                    if (!(l is null) && l.text.Length > 0)
                    {
                        l.text = "";
                        fm.style.visibility = new StyleEnum<Visibility>(StyleKeyword.Null);
                    }
                    if (s != null && isWord && a == null && title.Length > 0 && _attrUnknownLogs < 10 && _attrLogged.Add("?" + title))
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
                Log.W($"staff attribute numbers ({where}): {s.Name}: " + string.Join(", ", seen) + (known > 0 ? $" (FM's words fit {fit} of {known})" : ""));
                if (_bandLogs < 12 && (_attrPersonLogs <= 3 || _attrPersonLogs % 5 == 0))
                {
                    _bandLogs++;
                    Log.W("staff attribute numbers: FM's words against NFHub's values so far: "
                          + string.Join(", ", _wordBands.OrderBy(kv => kv.Value.lo).Select(kv => $"{kv.Key} {(kv.Value.lo == kv.Value.hi ? kv.Value.lo.ToString() : kv.Value.lo + "-" + kv.Value.hi)} ({kv.Value.n})")));
                }
            }
        }

        // ------------------------------------------------------------ the staff hover card (12 Dec 2026)
        //
        // The user, on Club > Staff > Coaching Team (Ctrl+F8 dump ui_235149): "fix here number not showing". Hovering
        // the small preview icon next to a staff member's name in a table opens FM's card in the floating layer
        // (#FloatingElement > FocusContentSection .sitooltip-floating-element > ... > #NonPlayerAttributes), not a
        // NonPlayerReport panel, so the profile code never saw it. Its attribute rows are built like the profile's
        // (#container > #attribute-name + #adjectives-badge), so PaintAttrs paints them for the person the card shows.
        // That person: a person reference on the card's own bindings (the node itself, or its Person / Player /
        // binding child), then up the bindings to the table row's item (the node under "Items": there one level
        // deeper too, never among the list's other items - Items.0 is someone else). Taken only when the name is the
        // card's header name; else the person the same name's table row showed (TableColumns). No numbers on the
        // card's job list: the job names fill its narrow column.

        static int _cardLogs, _cardMissLogs;
        static readonly HashSet<string> _cardLogged = new();

        static void PaintCards(VisualElement root)
        {
            var layer = FloatingLayer(root);
            if (layer is null || layer.childCount == 0) return;
            var tiles = UQueryExtensions.Query(layer, "NonPlayerAttributes", (string)null).ToList();
            for (int i = 0; i < tiles.Count; i++)
            {
                var tile = tiles[i];
                if (tile is null) continue;
                string name = CardName(tile);
                var s = CardStaff(tile, name, out string how);
                PaintAttrs(tile, s, "card");
                string key = (s?.Index ?? -1) + "/" + name;
                if (s != null && _cardLogs < 30 && _cardLogged.Add(key))
                {
                    _cardLogs++;
                    Log.W($"staff card: {s.Name} (person index {s.Index}, CA {s.Rec.CA}, PA {s.Rec.PA}; {how})");
                }
                else if (s == null && _cardMissLogs < 10 && _cardLogged.Add(key))
                {
                    _cardMissLogs++;
                    Log.W($"staff card: '{name}' not found ({how}) - FM's words stay");
                }
            }
        }

        static VisualElement _floatSeen;   // 1.0.1 (S31): FloatingLayer's, only when it isn't a child of the root
        static float _floatNext;

        /// FM's floating layer (#FloatingElement): a child of the main document's root, looked for there first (a query
        /// would walk the whole screen first, every pass, with no card open).
        /// 1.0.1 (S31): also for the player card's mini pitch (Hub.TipPitchTick, 5 times a second). Not a child of the root
        /// (never seen): the one found by a walk is kept while it is in FM's tree, and a missing one is looked for once a second.
        internal static VisualElement FloatingLayer(VisualElement root)
        {
            int n = root.hierarchy.childCount;
            for (int i = n - 1; i >= 0; i--)
            {
                var c = root.hierarchy.ElementAt(i);
                if (!(c is null) && c.name == "FloatingElement") return c;
            }
            if (Ui.Attached(_floatSeen)) return _floatSeen;
            float now = Time.realtimeSinceStartup;
            if (now < _floatNext) return null;
            _floatNext = now + 1f;
            return _floatSeen = Ui.Q(root, "FloatingElement", null);
        }

        /// The card's big name (class fm-universe-regular-18px in the card's header), from the card around the tile.
        static string CardName(VisualElement tile)
        {
            try
            {
                VisualElement card = tile;
                for (int up = 0; up < 40 && !(card is null); up++)
                {
                    if (card.ClassListContains("sitooltip-floating-element")) break;
                    card = card.hierarchy.parent;
                }
                if (card is null) return "";
                return Ui.StripTags(Ui.Q(card, null, "fm-universe-regular-18px")?.TryCast<TextElement>()?.text ?? "").Trim();
            }
            catch { return ""; }
        }

        static StaffInfo CardStaff(VisualElement tile, string name, out string how)
        {
            if (string.IsNullOrEmpty(name)) { how = "no name on the card"; return null; }
            var notes = new List<string>();
            IReadOnlyNode top = null;
            // the card's own bound elements, from the attribute tile up to the card
            var e = tile;
            for (int up = 0; up < 40 && !(e is null); up++, e = e.hierarchy.parent)
            {
                Bindings.Key k;
                try { k = BindingUtils.GetViewKey(e); } catch { continue; }
                if (k.m_key != 0)
                {
                    var n = Game.NodeFor(k);
                    if (!(n is null) && NameOf(n) != ".")
                    {
                        top = n;
                        var s = Named(n, false, name, notes, out string at);
                        if (s != null) { how = "card binding " + at; return s; }
                    }
                }
                if (e.ClassListContains("sitooltip-floating-element")) break;
            }
            // up the bindings to the table row's item
            var p = top;
            for (int up = 0; up < 16 && !(p is null); up++)
            {
                IReadOnlyNode parent = null;
                try { parent = p.Parent; } catch { }
                if (parent is null || NameOf(parent) == ".") break;
                p = parent;
                IReadOnlyNode pp = null;
                try { pp = p.Parent; } catch { }
                bool rowItem = !(pp is null) && NameOf(pp) == "Items";
                var s = Named(p, rowItem, name, notes, out string at);
                if (s != null) { how = (rowItem ? "the table row's item " : "binding ") + at + $" ({up + 1} up)"; return s; }
                if (rowItem) break;   // never on to the list: its other items are other people
            }
            // the person the same name's table row showed - only when the card's bindings named no one else
            var byRow = notes.Count == 0 ? TableColumns.StaffByRowName(name) : null;
            if (byRow != null) { how = "the table row with that name" + (notes.Count > 0 ? "; card bindings: " + string.Join(", ", notes) : ""); return byRow; }
            how = notes.Count > 0 ? "card bindings: " + string.Join(", ", notes) : "no person on the card's bindings";
            return null;
        }

        /// The staff member a node refers to (its own value, a Person / Player / binding child; deep: any child, one
        /// level), if NFHub's staff index has them under that name. notes: other people found, for capa.log.
        static StaffInfo Named(IReadOnlyNode n, bool deep, string name, List<string> notes, out string at)
        {
            at = NameOf(n);
            var r = StaffRefAt(n, deep, out string sub);
            if (r is null) return null;
            if (sub != null) at += "." + sub;
            int idx = Game.IndexOfRef(r);
            var s = idx >= 0 ? MemReader.StaffByIndex(idx) : null;
            if (s != null && SameName(s, name)) return s;
            if (notes.Count < 4) notes.Add(s != null ? $"{s.Name} at {at}" : $"index {idx} at {at}");
            return null;
        }

        /// A person reference (person or nonplayer) at the node, else at its Person / Player / binding child; deep: else
        /// at any child, or that child's Person / Player / binding child. sub: the child it was found at (null: the node).
        static SI.Interop.InteropReference StaffRefAt(IReadOnlyNode n, bool deep, out string sub)
        {
            sub = null;
            if (n is null) return null;
            var own = RefOf(n);
            if (!(own is null)) return own;
            IReadOnlyNode c = null;
            try { c = n.FirstChild; } catch { }
            var others = deep ? new List<IReadOnlyNode>() : null;
            for (int guard = 0; !(c is null) && guard < 64; guard++)
            {
                string cn = NameOf(c);
                if (cn == "Person" || cn == "Player" || cn == "binding")
                {
                    var r = RefOf(c);
                    if (!(r is null)) { sub = cn; return r; }
                }
                else others?.Add(c);
                try { c = c.NextSibling; } catch { break; }
            }
            if (deep)
                foreach (var o in others)
                {
                    var r = StaffRefAt(o, false, out string s2);
                    if (!(r is null)) { sub = NameOf(o) + (s2 != null ? "." + s2 : ""); return r; }
                }
            return null;
        }

        static SI.Interop.InteropReference RefOf(IReadOnlyNode n)
        {
            TypedValue v = null;
            try { v = n.Value; } catch { }
            var r = v is null ? null : Game.AsRef(v);
            return !(r is null) && IsPersonRef(r) ? r : null;
        }

        // ------------------------------------------------------------ Coach Assignments' coach panel (12 Dec 2026)
        //
        // The user picked "Coach Assignments numbers". Under FM's Coach Assignments table (Training > Coach Assignments)
        // a panel shows the selected coach: his name, best training category, qualifications and his attributes as words,
        // in rows built like the profile's (#container > #attribute-name + #adjectives-badge; UI dump ui_015446). The panel
        // is a sibling of the table's container; PaintAttrs paints it for the coach it names. That coach: a person
        // reference on the panel's own bindings with the panel's name, else the person the same name's table row showed.

        static int _assignLogs, _assignMissLogs;
        static readonly HashSet<string> _assignLogged = new();
        // the last lookup (it walks up to 300 elements): kept while the panel and its name stay the same
        static IntPtr _asgPanel;
        static string _asgName = "", _asgHow = "";
        static StaffInfo _asgS;
        static float _asgAt;

        static void PaintAssignments()
        {
            var table = TableColumns.TrainTable();
            if (table is null) return;
            var panel = CoachPanel(table);
            if (panel is null) return;
            string name = CoachPanelName(panel);
            float now = Time.realtimeSinceStartup;
            StaffInfo s;
            string how;
            if (panel.Pointer == _asgPanel && name == _asgName && now - _asgAt < (_asgS != null ? 3f : 1f)) { s = _asgS; how = _asgHow; }
            else
            {
                s = PanelBound(panel, name, out how);
                _asgPanel = panel.Pointer; _asgName = name; _asgS = s; _asgHow = how; _asgAt = now;
            }
            PaintAttrs(panel, s, "assignments");
            string key = (s?.Index ?? -1) + "/" + name;
            if (s != null && _assignLogs < 30 && _assignLogged.Add(key))
            {
                _assignLogs++;
                Log.W($"coach assignments panel: {s.Name} (person index {s.Index}; {how})");
            }
            else if (s == null && _assignMissLogs < 10 && _assignLogged.Add(key))
            {
                _assignMissLogs++;
                Log.W($"coach assignments panel: '{name}' not found ({how}) - FM's words stay");
            }
        }

        /// The coach panel: the sibling of the table (or of one of its two parents) holding attribute rows.
        static VisualElement CoachPanel(VisualElement table)
        {
            var e = table;
            for (int up = 0; up < 3 && !(e is null); up++)
            {
                var p = e.hierarchy.parent;
                if (p is null) break;
                int n = p.hierarchy.childCount;
                for (int i = 0; i < n; i++)
                {
                    var c = p.hierarchy.ElementAt(i);
                    if (c is null || Ui.Same(c, e)) continue;
                    if (!(Ui.Q(c, "attribute-name", null) is null)) return c;
                }
                e = p;
            }
            return null;
        }

        /// The coach's name in the panel (its person cell's first #text).
        static string CoachPanelName(VisualElement panel)
        {
            try
            {
                var cell = Ui.Q(panel, "data_display-table-cell-default-default-0", null) ?? panel;
                return Ui.StripTags(Ui.Q(cell, "text", null)?.TryCast<TextElement>()?.text ?? "").Trim();
            }
            catch { return ""; }
        }

        /// The staff member a panel shows: the first person reference with that name on the panel's bound elements
        /// (breadth first), else the person the same name's table row showed (only when the panel named no one else).
        static StaffInfo PanelBound(VisualElement panel, string name, out string how)
        {
            if (string.IsNullOrEmpty(name)) { how = "no name on the panel"; return null; }
            var notes = new List<string>();
            var q = new Queue<(VisualElement e, int d)>();
            q.Enqueue((panel, 0));
            int looked = 0;
            while (q.Count > 0 && looked++ < 300)
            {
                var (e, d) = q.Dequeue();
                try
                {
                    var k = BindingUtils.GetViewKey(e);
                    if (k.m_key != 0)
                    {
                        var n = Game.NodeFor(k);
                        if (!(n is null) && NameOf(n) != ".")
                        {
                            var s = Named(n, true, name, notes, out string at);
                            if (s != null) { how = "panel binding " + at; return s; }
                        }
                    }
                }
                catch { }
                if (d >= 8) continue;
                int cc = 0;
                try { cc = e.hierarchy.childCount; } catch { }
                for (int i = 0; i < cc; i++)
                {
                    VisualElement ch = null;
                    try { ch = e.hierarchy.ElementAt(i); } catch { }
                    if (!(ch is null)) q.Enqueue((ch, d + 1));
                }
            }
            var byRow = notes.Count == 0 ? TableColumns.StaffByRowName(name) : null;
            if (byRow != null) { how = "the table row with that name"; return byRow; }
            how = notes.Count > 0 ? "panel bindings: " + string.Join(", ", notes) : "no person on the panel's bindings";
            return null;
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
