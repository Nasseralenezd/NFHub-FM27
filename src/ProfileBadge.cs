using System;
using System.Collections.Generic;
using SI.Bindable;
using SI.Interop;
using SI.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace FM27CAPA
{
    /// CA / PA tiles in the player profile header.
    /// With Jonukas Skin Enhanced they sit at the right end of the name row
    /// (next to the ABILITY / POTENTIAL stars); otherwise top-right of the panel. On FM's Contract and Transfer pages, which
    /// keep FM's plain header under every skin, they sit right of the name in that header (1.0.1, N4: PlainRow).
    /// The NFHUB button sits left of CA, or in a small chip above the tiles when the row has no room for it (FitBadge).
    static class ProfileBadge
    {
        static VisualElement _badge, _host, _panel, _paTile;
        static Label _caNum, _paNum, _ng;   // _ng: the NEWGEN stamp after the CA number (0.10.22)
        static int _ngLogs;
        static PersonData _pd;
        static int _shown = -1;
        static float _next;
        // 0.10.28: the PA tile's caption, which says the state of the numbers in FM's attribute panel while they are on
        static Label _paCap;
        static string _capText;
        static int _capKind = -1;

        public static PersonData Current => _pd;
        static int _attachCount;

        /// Ctrl+F6: same as clicking the PA tile (PaTileClick: the numbers in FM's attribute panel, or the pop-up).
        public static void ToggleProjection() { Log.W("projection hotkey"); OnPaClick(); }

        public static void Tick()
        {
            float now = Time.realtimeSinceStartup;
            if (now < _next)
            {
                if (now >= _quick) { _quick = now + 0.05f; QuickLook(); QuickFit(); }
                return;
            }
            _next = now + 0.25f;
            _quick = now + 0.05f;
            try { Step(); }
            catch (Exception e) { Log.ErrOnce("ProfileBadge", e); }
        }

        static float _quick;

        /// 0.10.28 (a review fix): while NFHub's numbers sit in FM's attribute panel, a quick look every 0.05 s between
        /// the 0.25 s passes. FM's prev / next rebinds the rows in place at once; when the profile shows another person
        /// (or none), the numbers are hidden now and the full pass runs on the next frame, so the old player's numbers
        /// sit next to the new player's for at most about 0.05 s. Nothing else is done here; nothing when nothing is
        /// painted on this panel or NFHub is open.
        static void QuickLook()
        {
            try
            {
                var panel = _panel;
                if (_pd == null || panel is null || Hub.IsOpen || !AttrProjection.Painted(panel)) return;
                var pv = PersonForPanel(panel, out var r, out _);
                if (!(pv is null) && ReferenceEquals(Game.Person(pv, r), _pd)) return;
                AttrProjection.Blank(panel);
                _next = 0f;
            }
            catch (Exception e) { Log.ErrOnce("ProfileBadge quick look", e); }
        }

        /// The player profile on screen (its Profile or Personal page), or null: also when one of the pages below is on top of it.
        internal static VisualElement FindPanel(VisualElement root)
        {
            var p = FindPage(root, out bool own);
            return own ? null : p;
        }

        // 1.0.1 (N4): the profile's other pages with FM's player header: panels of their own (UI dumps of 22 Dec 2026). The other pages
        // have no such header: Comparison a small one, Performance and Career none, Development is a training panel
        static readonly string[] OwnPages = { "PlayerContractCard", "TransferStatus" };

        /// The player page on screen, or null. own: it is one of OwnPages. Walked in the order FM paints, so the last one is on top.
        static VisualElement FindPage(VisualElement root, out bool own)
        {
            VisualElement best = null;
            bool bestOwn = false;
            void Walk(VisualElement e, int depth)
            {
                string n = null;
                try { n = e.name; } catch { }
                bool page = n == "PlayerReport", ownPage = !page && !string.IsNullOrEmpty(n) && Array.IndexOf(OwnPages, n) >= 0;
                if (page || ownPage)
                    try
                    {
                        var wb = e.worldBound;
                        if (e.visible && wb.width >= 50 && wb.height >= 50) { best = e; bestOwn = ownPage; }
                    }
                    catch { }
                if (depth >= 5) return;
                int cc = 0;
                try { cc = e.hierarchy.childCount; } catch { }
                for (int i = 0; i < cc; i++)
                {
                    VisualElement ch = null;
                    try { ch = e.hierarchy.ElementAt(i); } catch { }
                    if (!(ch is null)) Walk(ch, depth + 1);
                }
            }
            Walk(root, 0);
            own = bestOwn;
            return best;
        }

        static readonly string[] Banners = { "report-player-banner-max-human-mockup", "report-player-banner-mid-human-mockup", "report-player-banner-min-human-mockup" };

        /// 1.0.1 (N4): where the tiles go in FM's plain player header: its first part (#Frame), which holds the name block at its
        /// left end and is empty right of it, up to the status flags (560 px free in the dump). Null: no such header there (yet), or
        /// a staff member's: that one is named #report-non-player-full-header-max-type-player. The banner is -max in FM's large
        /// layout, -mid and -min in a smaller window (FM's own template; never seen on screen): by class, as -mid's wrapper has its
        /// name too. FM keeps one it showed before beside the new one, hidden and 0 px wide: the one with a width counts. FitBadge
        /// hides what doesn't fit there.
        static VisualElement PlainRow(VisualElement panel)
        {
            var head = Ui.Q(panel, "report-player-full-header-max", null);
            if (head is null) return null;
            VisualElement banner = null;
            foreach (var cls in Banners)
            {
                var b = Ui.Q(head, null, cls);
                if (b is null) continue;
                if (Width(b) > 0f) { banner = b; break; }
                if (banner is null) banner = b;   // none laid out yet: the first
            }
            if (banner is null || banner.hierarchy.childCount == 0) return null;
            var row = banner.hierarchy.ElementAt(0);
            return !(row is null) && row.name == "Frame" ? row : null;
        }

        /// 1.0.1 (N4): the page has no FM attribute panel for the projected numbers (AttrProjection): the PA tile opens the pop-up there.
        static bool NoAttrPanel(VisualElement panel, bool own)
        {
            if (own) return true;
            try { return panel.hierarchy.parent?.name == "PlayerReportPersonal"; } catch { return false; }
        }

        static readonly Dictionary<string, int> _said = new();
        /// A capa.log line of this kind may still be written (max per launch).
        static bool MaySay(string kind, int max)
        {
            _said.TryGetValue(kind, out int n);
            if (n >= max) return false;
            _said[kind] = n + 1;
            return true;
        }

        static string PageName(VisualElement panel, bool own)
        {
            try
            {
                // the profile's own part is #PlayerReport on both its pages: FM's panel itself on the first, inside #PlayerReportPersonal on the other
                string up = own || panel.ClassListContains("panel") ? null : panel.hierarchy.parent?.name;
                return "#" + (string.IsNullOrEmpty(up) ? panel.name : up);
            }
            catch { return "?"; }
        }

        static TypedValue PersonForPanel(VisualElement panel, out InteropReference r, out IReadOnlyNode at)
        {
            r = null; at = null;
            var comp = Ui.Q(panel, "ComponentElement", null);
            if (!(comp is null))
            {
                var pv = Game.FindPersonValue(Game.NodeFor(BindingUtils.GetViewKey(comp)), 1, out r, out at);
                if (!(pv is null)) return pv;
            }
            return PersonAbove(panel, false, out r, out at);
        }

        static float _noPersonSince = -1f;

        /// 1.0.1 (N4): on the Personal page the profile's first part leads to nobody, so FM's header is asked: from it upwards, the
        /// first part whose binding node has a child "Player" with a person in it. The Contract and Transfer pages (own) have the
        /// same header.
        static TypedValue PersonAbove(VisualElement panel, bool own, out InteropReference r, out IReadOnlyNode at)
        {
            r = null; at = null;
            var e = Ui.Q(panel, "report-player-full-header-max-body", null) ?? Ui.Q(panel, "report-player-full-header-max", null);
            for (int up = 0; up < 60 && !(e is null); up++, e = e.hierarchy.parent)
            {
                var pv = Game.PlayerUnder(Game.NodeFor(ScopeKey(e)), out r, out at) ?? Game.PlayerUnder(Game.NodeFor(ViewKey(e)), out r, out at);
                if (!(pv is null))
                {
                    string page = PageName(panel, own);
                    if (MaySay("above/" + page, 2)) Log.W($"profile: the person comes from FM's header on {page} ({up} parts above it: #{e.name})");
                    return pv;
                }
                if (Ui.Same(e, panel)) break;
            }
            return null;
        }

        /// The binding scope a part makes for its children (default: none).
        static Bindings.Key ScopeKey(VisualElement e)
        {
            try
            {
                var remap = e.TryCast<BindingRemapper>();
                if (!(remap is null)) return remap.Key;
                var vars = e.TryCast<BindingVariables>();
                if (!(vars is null)) return vars.Key;
                var root = e.TryCast<BindingRoot>();
                if (!(root is null)) return root.Key;
            }
            catch { }
            return default;
        }

        static Bindings.Key ViewKey(VisualElement e)
        {
            try { return BindingUtils.GetViewKey(e); } catch { return default; }
        }

        /// 1.0.1 (N4): a profile on screen for 2 s and nobody found on it: said in capa.log, with what is there.
        static void NoPerson(VisualElement panel, bool own)
        {
            float now = Time.realtimeSinceStartup;
            if (_noPersonSince < 0f) { _noPersonSince = now; return; }
            if (now - _noPersonSince < 2f) return;
            _noPersonSince = float.MaxValue;   // once per profile shown
            if (Ui.Attached(_badge)) Display(_badge, false);   // still in this header: the last player's numbers must not stay (EnsureBadge shows it again)
            string page = PageName(panel, own);
            bool staff = !(Ui.Q(panel, "report-non-player-full-header-max-type-player", null) is null);
            if (!MaySay((staff ? "staff/" : "nobody/") + page, staff ? 1 : 3)) return;
            bool header = !(Ui.Q(panel, "report-player-full-header-max-body", null) is null), row = !(Ui.Q(panel, null, "pf-namenszeile") is null);
            Log.W(staff ? $"profile: {page} shows a staff member - no tiles there"
                : own && header && PlainRow(panel) is null ? $"profile: FM's header on {page} has no name block NFHub knows - no tiles (a small window?)"
                : $"profile: no player found on {page} - no tiles (FM's header {(header ? "there" : "missing")}, {(own ? "its name block " + (PlainRow(panel) is null ? "missing" : "there") : "the skin's name row " + (row ? "there" : "missing"))})");
        }

        // 1.0.1 (N6): the skin builds its header a moment after FM shows the page (it gives up after 1.5 s): the tiles wait for
        // its name row instead of landing in FM's plain spot first. A wait without a row (the skin's own views without one, FM's
        // original look) is not repeated until a row was seen again
        static float _rowWaitSince = -1f;
        static bool _rowSeen, _rowGivenUp;
        static int _skinThere = -1, _rowWaitLogs;
        const float RowWait = 1.6f, RowLook = 0.05f;

        static bool WaitForRow(float now)
        {
            if (_rowGivenUp || !(_rowSeen || SkinLoaded())) return false;
            if (_rowWaitSince < 0f) _rowWaitSince = now;
            if (now - _rowWaitSince < RowWait) return true;
            _rowGivenUp = true;
            if (_rowWaitLogs++ < 5) Log.W($"profile: no name row from the skin within {RowWait:0.0} s - the tiles go to FM's plain spot");
            return false;
        }

        static bool SkinLoaded()
        {
            if (_skinThere < 0)
            {
                _skinThere = 0;
                try { if (BepInEx.Unity.IL2CPP.IL2CPPChainloader.Instance.Plugins.ContainsKey("de.jonukas.skin.enhanced")) _skinThere = 1; }
                catch (Exception e) { Log.ErrOnce("ProfileBadge skin", e); }
            }
            return _skinThere == 1;
        }

        static void Step()
        {
            if (!Plugin.ShowProfileBadge.Value) { AttrProjection.SweepIfPainted(); Detach(); return; }
            var root = Ui.MainRoot();
            if (root is null) { _row = null; HideChip(); return; }
            var panel = FindPage(root, out bool own);
            if (panel is null) { _rowWaitSince = _noPersonSince = -1f; Detach(); return; }

            // 1.0.1 (N4): the Contract and Transfer pages: FM's plain header (the skin leaves it alone: no waiting for its name row, and a
            // wait begun on the profile starts over there)
            VisualElement host = null;
            if (own)
            {
                _rowWaitSince = -1f;
                host = PlainRow(panel);
                if (host is null) { Detach(); NoPerson(panel, true); return; }
            }
            InteropReference r;
            var pv = own ? PersonAbove(panel, true, out r, out _) : PersonForPanel(panel, out r, out _);
            if (pv is null) { AttrProjection.Blank(panel); Detach(); NoPerson(panel, own); return; }
            _noPersonSince = -1f;

            if (!own) host = Ui.Q(panel, null, "pf-namenszeile");
            bool jonukas = !own && !(host is null), inRow = own || jonukas;   // inRow: right of the name block, with FitBadge
            if (jonukas) { _rowSeen = true; _rowGivenUp = false; _rowWaitSince = -1f; }
            if (!inRow && WaitForRow(Time.realtimeSinceStartup))   // 1.0.1 (N6): the tiles only; the person is read meanwhile
            {
                _panel = panel;
                _next = Time.realtimeSinceStartup + RowLook;
            }
            else
            {
                if (!inRow) host = Ui.Q(panel, "ComponentElement", null) ?? panel;
                EnsureBadge(host, inRow, panel, own ? "FM's header on " + PageName(panel, true) : jonukas ? "Jonukas header" : "vanilla panel");
            }
            _row = inRow ? host : null;
            _plainRow = own;
            bool noAttrs = NoAttrPanel(panel, own);
            if (_noAttrs && !noAttrs && AttrProjection.PanelMode) Projection.Close();   // back on the attributes: their panel shows the numbers there
            _noAttrs = noAttrs;

            var pd = Game.Person(pv, r);
            if (!ReferenceEquals(pd, _pd))
            {
                _pd = pd;
                _shown = -1;
                Projection.Close();
                Log.W($"profile now shows {pd.Id}");
                Game.EnsureCAPA(pd, true);
                Game.OfferDiscovery(pd);
            }
            if (inRow) Fit(host, pd); else HideChip();   // the vanilla spot is left as it was (never seen in a dump)
            if (pd.Version != _shown) { _shown = pd.Version; Render(); }
            if (Hub.IsOpen) Projection.Close(); else Projection.Refresh(pd);
            if (noAttrs) AttrProjection.Forget();   // 1.0.1 (N4): no attributes on this page
            else AttrProjection.Step(panel, pd);   // 0.10.28: the projected numbers in FM's attribute panel (own try / catch)
            PaintPaState();
        }

        static bool _noAttrs;    // the page on screen has no FM attribute panel (NoAttrPanel)
        static bool _plainRow;   // _row is in FM's plain header (PlainRow), not the skin's

        static void Detach()
        {
            HideChip();   // the chip lives in the skin's header, outside the badge: never left on another screen
            _row = null;
            _fitSaid = 0; _fitSeen = -1; _fitPd = null; _fitFor = null; _fitEdge = float.NaN;
            AttrProjection.Forget();
            if (_pd == null && _badge is null) return;
            Projection.Close();
            _pd = null;
            _shown = -1;
        }

        static void EnsureBadge(VisualElement host, bool inRow, VisualElement panel, string where)
        {
            if (Ui.Attached(_badge) && !(_badge.parent is null) && Ui.Same(_badge.parent, host)) { Display(_badge, true); return; }
            try { _badge?.RemoveFromHierarchy(); } catch { }
            Build(inRow);
            HideChip();   // the new badge shows its button until FitBadge decides (it may wait for the row's layout)
            host.Add(_badge);
            _host = host;
            _panel = panel;
            _shown = -1;
            if (MaySay("attached/" + where, 5) | ++_attachCount % 50 == 0) Log.W($"badge attached #{_attachCount} ({where})");
        }

        static void Build(bool inRow)
        {
            _badge = new VisualElement { name = "capa-badge" };
            if (inRow) Ui.Absolute(_badge, right: 24f, top: 0f, bottom: 0f);
            else Ui.Absolute(_badge, right: 430f, top: 18f);
            Ui.Row(_badge);
            _badge.pickingMode = PickingMode.Ignore;

            _hubInline = null;
            if (Plugin.ShowHub.Value) { _hubInline = HubButton(OnHubClick, ref _hubAction); _badge.Add(_hubInline); }   // 0.9.19: in the free space left of CA
            var caTile = Tile("CURRENT ABILITY", out _caNum, false);
            _caTile = caTile;
            _fit = -1;   // new elements, all shown: FitBadge decides again in this pass
            // 0.10.22: NEWGEN after the CA number for a player FM made in the save (the user, 11 Dec 2026: "in his FM
            // profile dosent say anything"; FM never shows it). The number and the stamp share a line inside the tile.
            _ng = NewgenStamp();
            var caLine = new VisualElement { pickingMode = PickingMode.Ignore };
            Ui.Row(caLine);
            _caNum.RemoveFromHierarchy();
            caLine.Add(_caNum);
            caLine.Add(_ng);
            caTile.Add(caLine);
            _paTile = Tile(PaCaption, out _paNum, true);
            Ui.Margin(_paTile, 10f, 0f, 0f, 0f);
            _paCap = Ui.Q(_paTile, null, "pf-etikett")?.TryCast<Label>();   // Tile's caption (child 0)
            if (!(_paCap is null))
            {
                // one line, cut with "…" inside the tile when a caption is wider than it (the tile keeps its width
                // while the panel numbers are on: LockPaWidth)
                _paCap.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.NoWrap);
                _paCap.style.overflow = new StyleEnum<Overflow>(Overflow.Hidden);
                _paCap.style.textOverflow = new StyleEnum<TextOverflow>(TextOverflow.Ellipsis);
            }
            _capText = null;
            _capKind = -1;
            _paLockW = 0f;
            _badge.Add(caTile);
            _badge.Add(_paTile);
        }

        /// A CA / PA tile: caption (child 0) over the number (child 1). Shared with the staff profile header
        /// (StaffProfile, 12 Dec 2026: not clickable, named by the caller).
        internal static VisualElement Tile(string caption, out Label num, bool clickable, string name = null)
        {
            VisualElement t;
            if (clickable)
            {
                var b = new Button { text = "", name = "capa-pa" };
                _paAction ??= (Action)OnPaClick;   // kept referenced for the process lifetime
                Il2CppSystem.Action act = _paAction;
                b.add_clicked(act);
                t = b;
            }
            else t = new VisualElement { name = name ?? "capa-ca" };

            Ui.Column(t);
            TileFrame(t, clickable);
            Ui.Pad(t, 12f, 3f);
            Ui.Margin(t, 0f, 0f, 0f, 0f);
            t.style.minWidth = new StyleLength(138f);
            t.style.alignItems = new StyleEnum<Align>(Align.FlexStart);
            t.style.justifyContent = new StyleEnum<Justify>(Justify.Center);

            var cap = Ui.Text(caption, 11f, Th.Fm("#AEB6BF"));
            cap.AddToClassList("pf-etikett");
            cap.style.fontSize = new StyleLength(11f);
            num = Ui.Text("…", 26f, Th.Fm("#FFFFFF"), true);
            t.Add(cap);
            t.Add(num);
            return t;
        }

        /// A tile's frame in FM's colours (Th.Fm). StaffProfile sets it again when FM's paper is decided after the build.
        internal static void TileFrame(VisualElement t, bool clickable)
            => Ui.Box(t, Th.Fm("#FFFFFF", clickable ? 0.09f : 0.05f), 6f, Th.Fm("#FFFFFF", clickable ? 0.28f : 0.12f), 1f);

        /// The NEWGEN stamp of FM's profile: sky blue letters in a hairline box, as NFHub's (Th.Stamp), in FM's colours
        /// (Th.Fm: the same on dark paper, FM's blue and ink on light paper). Built hidden; Render shows and paints it.
        static Label NewgenStamp()
        {
            var l = Ui.Text("NEWGEN", 10f, Th.Fm("#79C0FF"), true);
            l.AddToClassList("pf-etikett");   // the skin's caption font, as the tile captions; size and colour stay inline
            l.style.fontSize = new StyleLength(10f);
            Ui.Box(l, Color.clear, 2f, Th.Fm("#FFFFFF", 0.25f), 1f);
            Ui.Pad(l, 4f, 0f);
            Ui.Margin(l, 8f, 0f, 0f, 0f);
            l.style.flexShrink = new StyleFloat(0f);
            l.style.unityTextAlign = new StyleEnum<TextAnchor>(TextAnchor.MiddleCenter);
            l.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
            l.pickingMode = PickingMode.Ignore;
            return l;
        }

        static Il2CppSystem.Action _paAction, _hubAction;

        /// "OPEN IN / NFHUB ›": a tile like CA / PA, smaller. Shared with the staff profile (StaffProfile).
        internal static VisualElement HubButton(Action onClick, ref Il2CppSystem.Action keep)
        {
            var b = new Button { text = "", name = "capa-hub-open" };
            keep ??= onClick;   // kept referenced for the process lifetime
            b.add_clicked(keep);
            Ui.Column(b);
            Ui.Box(b, Th.Fm("#F5C542", 0.12f), 6f, Th.Fm("#F5C542", 0.55f), 1f);
            Ui.Pad(b, 12f, 3f);
            Ui.Margin(b, 0f, 0f, 10f, 0f);
            b.style.minWidth = new StyleLength(96f);
            b.style.alignItems = new StyleEnum<Align>(Align.FlexStart);
            b.style.justifyContent = new StyleEnum<Justify>(Justify.Center);
            var cap = Ui.Text("OPEN IN", 11f, Th.Fm("#AEB6BF"));
            cap.AddToClassList("pf-etikett");
            cap.style.fontSize = new StyleLength(11f);
            b.Add(cap);
            b.Add(Ui.Text("NFHUB  ›", 20f, Th.Fm("#F5C542"), true));
            return b;
        }

        static void OnHubClick()
        {
            try
            {
                if (Hub.IsOpen || _pd == null) return;
                var p = _pd.Index >= 0 ? MemReader.ByIndex(_pd.Index) : null;
                if (p != null && _pd.Uid > 0 && p.Uid != _pd.Uid) p = null;   // another save's index or a reused slot
                Log.W($"NFHub button on the player profile: {_pd.Label} (index {_pd.Index}, {(p == null ? "not in the index" : "found")})");
                Hub.OpenOnPlayer(p, _pd.Label == _pd.Id ? "" : _pd.Label);
            }
            catch (Exception e) { Log.Err("NFHub button (player)", e); }
        }

        static void OnPaClick()
        {
            try
            {
                if (Hub.IsOpen) return;   // the profile under NFHub is not what the user is looking at
                Log.W($"PA clicked (person {(_pd == null ? "none" : _pd.Label)})");
                if (_pd == null || _panel is null || _paTile is null) return;
                if (AttrProjection.PanelMode && !_noAttrs)
                {
                    // 0.10.28 (the user, 14 Dec 2026): the numbers in FM's own attribute panel, on / off; painted by the
                    // next Step (main thread, outside this click), which runs on the next frame
                    Projection.Close();
                    AttrProjection.Toggle(_pd);
                    _next = 0f;
                    return;
                }
                // the PA tile hidden (no room in the name row, FitBadge; Ctrl+F6): a hidden element's rect is 0 x 0 at the
                // row's top, so the pop-up hangs off the badge instead (absolute over the row's full height: it opens
                // below the name row, about where the tile's bottom would be)
                bool tile = Shown(_paTile) && Width(_paTile) > 0f;
                Projection.Toggle(_pd, tile || _badge is null ? _paTile : _badge, _panel);
            }
            catch (Exception e) { Log.Err("PA click", e); }
        }

        const string PaCaption = "POTENTIAL ABILITY  ›";

        static float _paLockW;   // the PA tile's width while the panel numbers are on (0: not locked)

        /// 0.10.28 (a review fix): while the numbers in FM's attribute panel are on, the PA tile keeps the width it had
        /// when they were switched on (at least its 138 px), and its caption is cut with "…" past it. The badge is
        /// anchored on the right, so a caption of another width moved the NFHUB button and the CA tile sideways on
        /// every step through the players. Off: FM's tile as before (width from its content).
        static void LockPaWidth(bool on)
        {
            if (on == (_paLockW > 0f)) return;
            if (!on)
            {
                _paTile.style.width = new StyleLength(StyleKeyword.Null);
                _paTile.style.maxWidth = new StyleLength(StyleKeyword.Null);
                _paCap.style.maxWidth = new StyleLength(StyleKeyword.Null);
                _paLockW = 0f;
                return;
            }
            float w = 138f;
            try { float rw = _paTile.resolvedStyle.width; if (!float.IsNaN(rw) && rw > w && rw < 400f) w = rw; } catch { }
            _paTile.style.width = new StyleLength(w);
            _paTile.style.maxWidth = new StyleLength(w);
            _paCap.style.maxWidth = new StyleLength(w - 26f);   // 12 px padding each side, 1 px frame each side
            _paLockW = w;
        }

        /// 0.10.28: while the numbers in FM's attribute panel are on, the PA tile says so (gold frame, "ATTRIBUTES AT
        /// PA: ON"), or says why nothing shows (amber: "No growth (age 39)", "Window too narrow"...), at the width it had
        /// (LockPaWidth). Off, or on a page without FM's attribute panel (1.0.1, N4): the tile as before. Set only when it changes.
        static void PaintPaState()
        {
            if (_paCap is null || _paTile is null) return;
            var st = _noAttrs ? AttrProjection.State.Off : AttrProjection.Current;
            int kind = st == AttrProjection.State.Off ? 0 : st == AttrProjection.State.Shown ? 1 : st == AttrProjection.State.Waiting ? 2 : 3;
            LockPaWidth(kind != 0);
            string text = kind == 0 ? PaCaption : AttrProjection.Note(st);
            if (text == _capText && kind == _capKind) return;
            bool frame = (kind == 0) != (_capKind <= 0);   // on <-> off: the frame changes
            _capText = text;
            _capKind = kind;
            _paCap.text = Th.G(text);
            _paCap.style.color = new StyleColor(kind == 1 ? Th.Fm("#F5C542") : kind == 3 ? Th.Fm("#F0A04B") : Th.Fm("#AEB6BF"));
            if (!frame) return;
            if (kind == 0) TileFrame(_paTile, true);
            else Ui.Box(_paTile, Th.Fm("#F5C542", 0.14f), 6f, Th.Fm("#F5C542", 0.8f), 1f);
        }

        static void Render()
        {
            if (_pd == null || _caNum is null) return;
            SetNum(_caNum, _pd.CA);
            SetNum(_paNum, _pd.PA);
            PaintNewgen();
        }

        /// 0.10.22: NEWGEN shows when memory has his record and its newgen bit (PlayerRecord.Newgen); the colours are
        /// set on every paint, as FM's paper (light / dark) may be decided only after the badge was built.
        static void PaintNewgen()
        {
            if (_ng is null) return;
            bool on = _pd != null && _pd.CA >= 0 && _pd.Rec != null && _pd.Rec.Newgen;
            _ng.style.display = new StyleEnum<DisplayStyle>(on ? DisplayStyle.Flex : DisplayStyle.None);
            if (!on) return;
            _ng.style.color = new StyleColor(Th.Fm("#79C0FF"));
            Ui.Box(_ng, Color.clear, 2f, Th.Fm("#FFFFFF", 0.25f), 1f);
            if (_ngLogs++ < 5) Log.W($"profile: NEWGEN shown for {_pd.Label} (CA {_pd.CA})");
        }

        static void SetNum(Label l, int v)
        {
            l.text = Ui.Num(v);
            l.style.color = new StyleColor(Th.FmTier(v));
        }

        // ------------------------------------------------------------ room in Jonukas's name row (14 Dec 2026)
        //
        // The badge (NFHUB button + CA + PA, about 421 px) is placed absolutely at the row's right end, so nothing made
        // room for it: an unscouted player's stars block carries the skin's "Unknown" and "Scout player" box (about 95 px
        // wider), and with a long name the button covered them and took their clicks (Mastantuono, UI dump of 14 Dec: the
        // skin's blocks end at x 1015, the badge starts at 966). The user picked: the button stays left of CA (their spot
        // of 5 Dec) whenever it fits; else a small "NFHUB ›" chip above the tiles; if even the tiles don't fit, the CA
        // tile is hidden too and the PA tile stays when it alone fits (it is the switch and the state caption of the
        // numbers in FM's attribute panel); only when even PA doesn't fit are both hidden. The chip stays. The button
        // keeps 12 px clear of the skin's blocks (SkinGap), the tiles only 4 px (TileGap): they are hidden only when they
        // would really touch them (review fix). Measured on every pass (the skin lays the row out again on FM's prev /
        // next without a new badge), from the skin's own blocks only: ours never move them, so the fit can't flip back
        // and forth. Back to a roomier fit only with Slack to spare, and only for the person the fit was decided for.
        // The chip goes into the name row's parent (.pf-lage), after .pf-st-reihe and kept last: that strip (the status
        // flags, y 111..133 across the row's whole width) is a later sibling of the name row and would take its clicks.

        const float BadgeRight = 24f, SkinGap = 12f, TileGap = 4f, ChipH = 24f, ChipGap = 6f, FlagGap = 6f, Slack = 4f;
        // 1.0.1 (N4): in FM's plain header (PlainRow) the same: the row is FM's name block with the empty room beside it, the
        // chip goes into #report-player-banner-max.
        static VisualElement _hubInline, _caTile, _row, _edgeEl;   // _row: the name row the badge is in (the skin's, or FM's: _plainRow)
        static Button _chip;
        static Label _chipText;
        static bool _chipLight, _chipAfterFlags;
        // 0: as before; 1: NFHUB in the chip; 2: the CA tile hidden too, PA kept; 3: both tiles hidden (ShowHub off: 0 / 2 / 3)
        static int _fit = -1, _chipAttach;
        // the widths last measured while shown (a hidden element measures 0), with the margins between them (_paW: the
        // PA tile alone; its left margin is empty space in the badge, which takes no clicks)
        static float _hubW = 136f, _tilesW = 286f, _paW = 139f, _chipW = 80f;
        // _room: for the button (SkinGap clear of the skin's blocks); _roomT: for the tiles (TileGap clear)
        static float _room, _roomT, _edge, _badgeX, _rowTop, _flagsEnd = -1f;
        static float _chipL = float.NaN, _chipR = float.NaN, _chipT = float.NaN;   // the chip's offsets last set
        static PersonData _fitPd;
        static PersonData _fitFor;   // the person _fit was decided for: the Slack applies only while it is still him
        static float _fitEdge = float.NaN;   // and the skin edge it was decided at (the first pass after prev / next can still measure the last player's row)
        static int _fitSeen = -1, _fitHeld, _fitSaid, _fitLogs;
        static readonly HashSet<string> _fitLogged = new();

        /// FitBadge and its capa.log line in their own try: a failure must not stop the rest of the pass; the badge then
        /// shows as before (button left of CA, no chip).
        static void Fit(VisualElement row, PersonData pd)
        {
            try { FitBadge(row); LogFit(pd); }
            catch (Exception e) { Log.ErrOnce("profile badge fit", e); Unfit(); }
        }

        /// Between the 0.25 s passes (Tick's 0.05 s look): FM's prev / next lays the skin's row out again at once.
        static void QuickFit()
        {
            try
            {
                var row = _row;
                if (row is null || !Ui.Attached(_badge) || !Ui.Same(_badge.parent, row)) return;
                FitBadge(row);
            }
            catch (Exception e) { Log.ErrOnce("profile badge fit", e); Unfit(); }
        }

        static void Unfit()
        {
            try { _fit = -1; Display(_hubInline, true); Display(_caTile, true); Display(_paTile, true); HideChip(); }
            catch { }
        }

        static void FitBadge(VisualElement row)
        {
            if (!Ui.Attached(_badge) || _caTile is null || _paTile is null) return;
            var rb = row.worldBound;
            if (float.IsNaN(rb.width) || rb.width <= 0f) return;   // not laid out yet: as it is
            // the skin's right edge; ours and anything placed absolutely are left out (an overlay as wide as the row
            // would hide the tiles for everyone)
            float edge = float.NaN;
            VisualElement edgeEl = null;
            int n = row.hierarchy.childCount;
            for (int i = 0; i < n; i++)
            {
                var c = row.hierarchy.ElementAt(i);
                if (c is null || Ui.Same(c, _badge)) continue;
                var rs = c.resolvedStyle;
                if (rs.display == DisplayStyle.None || rs.position == Position.Absolute) continue;
                var wb = c.worldBound;
                if (float.IsNaN(wb.xMax) || !(wb.width > 0f)) continue;
                if (float.IsNaN(edge) || wb.xMax > edge) { edge = wb.xMax; edgeEl = c; }
            }
            if (float.IsNaN(edge)) return;   // none of the skin's blocks measured yet: as it is
            // the badge is anchored right: 24 whatever it shows (an empty badge too); the row's end - 24 until it is laid out
            var bb = _badge.worldBound;
            _badgeX = !float.IsNaN(bb.xMax) && bb.xMax > rb.xMin && bb.xMax <= rb.xMax + 1f ? bb.xMax : rb.xMax - BadgeRight;
            _rowTop = rb.yMin;
            _edge = edge;
            _edgeEl = edgeEl;
            _room = _badgeX - edge - SkinGap;    // the button keeps 12 px clear
            _roomT = _badgeX - edge - TileGap;   // the tiles only 4 px: hidden only when they would touch the skin's blocks

            float w;
            if (Shown(_hubInline) && (w = Width(_hubInline)) > 0f) _hubW = w + 10f;   // + its right margin
            if (Shown(_caTile) && Shown(_paTile))
            {
                float ca = Width(_caTile), pa = Width(_paTile);
                if (ca > 0f && pa > 0f) _tilesW = ca + 10f + pa;   // + the PA tile's left margin (NEWGEN, LockPaWidth: live)
            }
            if (Shown(_paTile) && (w = Width(_paTile)) > 0f) _paW = w;
            bool hub = HubOn;
            // back to a roomier fit only with a few px to spare, and only for the person this fit was decided for (a new
            // one is decided without it: the last player's fit must not hold the next one's tiles hidden). The edge must be the
            // one it was decided at too: our own pieces never move the skin's blocks, so a moved edge means another row
            int was = ReferenceEquals(_fitFor, _pd) && Math.Abs(edge - _fitEdge) < 0.5f ? _fit : -1;
            float back0 = was > 0 ? Slack : 0f, backT = was > 1 ? Slack : 0f, backP = was > 2 ? Slack : 0f;
            _fit = hub && _room >= _hubW + _tilesW + back0 ? 0
                : _roomT >= _tilesW + backT ? (hub ? 1 : 0)
                : _roomT >= _paW + backP ? 2 : 3;
            _fitFor = _pd; _fitEdge = edge;

            Display(_hubInline, hub && _fit == 0);
            Display(_caTile, _fit < 2);
            Display(_paTile, _fit < 3);   // fit 2: the PA tile alone (the switch of the numbers in FM's attribute panel)
            if (hub && _fit > 0) ShowChip(row); else HideChip();
        }

        /// The NFHUB button is on (ShowHub, and the badge was built with it); off: no chip, and the tiles fit alone.
        static bool HubOn => !(_hubInline is null) && Plugin.ShowHub.Value;

        /// One line when the fit changes (not for a profile that simply fits), once it held for 2 passes with the same
        /// person (the first pass after prev / next can still measure the last player's row); once per person and fit.
        static void LogFit(PersonData pd)
        {
            if (_fit < 0 || pd == null) return;
            if (_fit != _fitSeen || !ReferenceEquals(pd, _fitPd)) { _fitSeen = _fit; _fitPd = pd; _fitHeld = 0; return; }
            if (++_fitHeld != 1) return;
            if (_fit == 0 && _fitSaid == 0) return;   // a profile that simply fits: no line
            _fitSaid = _fit;
            if (_fitLogs >= 60 || !_fitLogged.Add(pd.Id + "/" + _fit)) return;
            _fitLogs++;
            // the room that decided: the button's (12 px clear) for fit 0 with the button on, else the tiles' (4 px clear)
            bool hub = HubOn;
            string end = $"{(_plainRow ? "FM's" : "the skin's")} blocks end at x {_edge:0} ({Cls(_edgeEl)})";
            string btn = $"room {_room:0} px for the button ({SkinGap:0} px clear)";
            string tiles = $"room {_roomT:0} px for the tiles ({TileGap:0} px clear)";
            string flags = hub && _fit > 0 && _chipAfterFlags ? $"; chip after the status flags (they end at x {_flagsEnd:0})" : "";
            string off = hub ? "" : "; NFHUB button off";
            Log.W(_fit == 0 && hub ? $"profile badge: NFHUB button back left of the CA tile for {pd.Id} ({btn}, {end}; button and tiles need {_hubW + _tilesW:0})"
                : _fit == 0 ? $"profile badge: CA / PA tiles shown again for {pd.Id} ({tiles}, {end}; tiles need {_tilesW:0}{off})"
                : _fit == 1 ? $"profile badge: NFHUB button moved above the tiles for {pd.Id} ({btn}, {tiles}, {end}; button and tiles need {_hubW + _tilesW:0}, tiles {_tilesW:0}{flags})"
                : _fit == 2 ? $"profile badge: CA tile hidden for {pd.Id}, PA tile kept{(hub ? ", NFHUB above it" : "")} ({tiles}, {end}; tiles need {_tilesW:0}, PA alone {_paW:0}{flags}{off})"
                : $"profile badge: CA / PA tiles hidden for {pd.Id}{(hub ? ", NFHUB above them" : "")} ({tiles}, {end}; tiles need {_tilesW:0}, PA alone {_paW:0}{flags}{off})");
        }

        static void ShowChip(VisualElement row)
        {
            var lage = row.hierarchy.parent;
            if (lage is null) return;
            if (!(Ui.Attached(_chip) && Ui.Same(_chip.hierarchy.parent, lage)))
            {
                try { _chip?.RemoveFromHierarchy(); } catch { }
                BuildChip();
                lage.hierarchy.Add(_chip);
                _chipL = _chipR = _chipT = float.NaN;
                if (++_chipAttach <= 5 || _chipAttach % 50 == 0)
                    Log.W($"profile badge: NFHUB chip attached #{_chipAttach} (in {Cls(lage)}, {lage.hierarchy.childCount} children)");
            }
            if (Th.FmLight != _chipLight) PaintChip();   // FM's paper decided (or switched) after the build
            int n = lage.hierarchy.childCount;
            if (n > 0 && !Ui.Same(lage.hierarchy.ElementAt(n - 1), _chip)) _chip.BringToFront();
            PlaceChip(lage);
            Display(_chip, true);
        }

        /// Right-aligned with the badge, just above the tiles; after the last status flag if the flags reach that far.
        static void PlaceChip(VisualElement lage)
        {
            float cw;
            if (Shown(_chip) && (cw = Width(_chip)) > 0f) _chipW = cw;
            _flagsEnd = FlagsEnd(lage);
            bool after = _flagsEnd > 0f && _badgeX - _chipW < _flagsEnd + FlagGap;
            _chipAfterFlags = after;
            // local units of .pf-lage (FM's UI scale), offsets from inside its border
            var p = lage.WorldToLocal(new Vector2(after ? _flagsEnd + FlagGap : _badgeX, _rowTop));
            var ls = lage.resolvedStyle;
            float top = p.y - ls.borderTopWidth - ChipH - ChipGap;
            if (after) Offsets(p.x - ls.borderLeftWidth, float.NaN, top);
            else Offsets(float.NaN, lage.layout.width - ls.borderRightWidth - p.x, top);
        }

        /// The right end of the skin's status flags (.pf-st-reihe > .pf-st-badge, there only when the player has any), or -1.
        static float FlagsEnd(VisualElement lage)
        {
            float end = -1f;
            int n = lage.hierarchy.childCount;
            for (int i = 0; i < n; i++)
            {
                var strip = lage.hierarchy.ElementAt(i);
                if (strip is null || !strip.ClassListContains("pf-st-reihe") || strip.resolvedStyle.display == DisplayStyle.None) continue;
                int m = strip.hierarchy.childCount;
                for (int j = 0; j < m; j++)
                {
                    var f = strip.hierarchy.ElementAt(j);
                    if (f is null || !f.ClassListContains("pf-st-badge") || f.resolvedStyle.display == DisplayStyle.None) continue;
                    var wb = f.worldBound;
                    if (!float.IsNaN(wb.xMax) && wb.width > 0f) end = Math.Max(end, wb.xMax);
                }
            }
            return end;
        }

        /// Set only what changed (NaN: not set), so the header isn't laid out again on every pass.
        static void Offsets(float left, float right, float top)
        {
            var s = _chip.style;
            if (!Near(left, _chipL)) { s.left = float.IsNaN(left) ? new StyleLength(StyleKeyword.Null) : new StyleLength(left); _chipL = left; }
            if (!Near(right, _chipR)) { s.right = float.IsNaN(right) ? new StyleLength(StyleKeyword.Null) : new StyleLength(right); _chipR = right; }
            if (!Near(top, _chipT)) { s.top = new StyleLength(top); _chipT = top; }
        }

        static bool Near(float a, float b) => float.IsNaN(a) ? float.IsNaN(b) : !float.IsNaN(b) && Math.Abs(a - b) < 0.5f;

        /// "NFHUB ›": the staff profile's NFHUB button (StaffProfile.Build), compact. Built hidden; ShowChip places it.
        static void BuildChip()
        {
            var b = new Button { text = "", name = "capa-hub-chip" };
            _hubAction ??= (Action)OnHubClick;   // kept referenced for the process lifetime
            b.add_clicked(_hubAction);
            Ui.Absolute(b);
            Ui.Row(b);
            Ui.Pad(b, 10f, 0f);
            Ui.Margin(b, 0f, 0f, 0f, 0f);   // unity-button brings margins of its own
            b.style.height = new StyleLength(ChipH);
            b.style.justifyContent = new StyleEnum<Justify>(Justify.Center);
            b.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
            _chipText = Ui.Text(Th.G("NFHUB ›"), 13f, Th.Fm("#F5C542"), true);
            _chipText.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.NoWrap);
            b.Add(_chipText);
            _chip = b;
            PaintChip();
        }

        static void PaintChip()
        {
            _chipLight = Th.FmLight;
            Ui.Box(_chip, Th.Fm("#F5C542", 0.12f), 5f, Th.Fm("#F5C542", 0.55f), 1f);
            _chipText.style.color = new StyleColor(Th.Fm("#F5C542"));
        }

        static void HideChip()
        {
            try { if (!(_chip is null)) Display(_chip, false); } catch { }
        }

        /// display set only when it differs (the inline value too: resolvedStyle lags a frame behind it).
        static void Display(VisualElement e, bool on)
        {
            if (e is null) return;
            var want = on ? DisplayStyle.Flex : DisplayStyle.None;
            if (e.resolvedStyle.display != want || e.style.display.value != want) e.style.display = new StyleEnum<DisplayStyle>(want);
        }

        static bool Shown(VisualElement e) => !(e is null) && e.resolvedStyle.display != DisplayStyle.None;

        static float Width(VisualElement e)
        {
            float w = e.worldBound.width;
            return float.IsNaN(w) ? 0f : w;
        }

        /// The element's first skin class (pf-...), else its first class, for capa.log.
        static string Cls(VisualElement e)
        {
            try
            {
                var cl = e?.classList;
                if (cl is null || cl.Count == 0) return "no class";
                for (int i = 0; i < cl.Count; i++) if (cl[i].StartsWith("pf-")) return "." + cl[i];
                return "." + cl[0];
            }
            catch { return "?"; }
        }
    }
}
