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
    /// (next to the ABILITY / POTENTIAL stars); otherwise top-right of the panel.
    static class ProfileBadge
    {
        static VisualElement _badge, _host, _panel, _paTile;
        static Label _caNum, _paNum;
        static PersonData _pd;
        static int _shown = -1;
        static float _next;

        public static PersonData Current => _pd;
        static int _attachCount;

        /// Ctrl+F6: same as clicking the PA tile.
        public static void ToggleProjection() { Log.W("projection hotkey"); OnPaClick(); }

        public static void Tick()
        {
            float now = Time.realtimeSinceStartup;
            if (now < _next) return;
            _next = now + 0.25f;
            try { Step(); }
            catch (Exception e) { Log.ErrOnce("ProfileBadge", e); }
        }

        /// The player profile on screen, or null.
        internal static VisualElement FindPanel(VisualElement root)
        {
            var list = new List<VisualElement>();
            Ui.FindByName(root, "PlayerReport", 5, list);
            VisualElement best = null;
            foreach (var p in list)
            {
                try
                {
                    if (!p.visible) continue;
                    var wb = p.worldBound;
                    if (wb.width < 50 || wb.height < 50) continue;
                    best = p; // later = higher in the stack
                }
                catch { }
            }
            return best;
        }

        static TypedValue PersonForPanel(VisualElement panel, out InteropReference r, out IReadOnlyNode at)
        {
            r = null; at = null;
            var comp = Ui.Q(panel, "ComponentElement", null);
            if (comp is null) return null;
            var key = BindingUtils.GetViewKey(comp);
            var node = Game.NodeFor(key);
            return Game.FindPersonValue(node, 1, out r, out at);
        }

        static void Step()
        {
            if (!Plugin.ShowProfileBadge.Value) { Detach(); return; }
            var root = Ui.MainRoot();
            if (root is null) return;
            var panel = FindPanel(root);
            if (panel is null) { Detach(); return; }

            var pv = PersonForPanel(panel, out var r, out var at);
            if (pv is null) { Detach(); return; }

            var host = Ui.Q(panel, null, "pf-namenszeile");
            bool jonukas = !(host is null);
            if (!jonukas) host = Ui.Q(panel, "ComponentElement", null) ?? panel;
            EnsureBadge(host, jonukas, panel);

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
            if (pd.Version != _shown) { _shown = pd.Version; Render(); }
            if (Hub.IsOpen) Projection.Close(); else Projection.Refresh(pd);
        }

        static void Detach()
        {
            if (_pd == null && _badge is null) return;
            Projection.Close();
            _pd = null;
            _shown = -1;
        }

        static void EnsureBadge(VisualElement host, bool jonukas, VisualElement panel)
        {
            if (Ui.Attached(_badge) && !(_badge.parent is null) && Ui.Same(_badge.parent, host)) return;
            try { _badge?.RemoveFromHierarchy(); } catch { }
            Build(jonukas);
            host.Add(_badge);
            _host = host;
            _panel = panel;
            _shown = -1;
            if (++_attachCount <= 5 || _attachCount % 50 == 0) Log.W($"badge attached #{_attachCount} ({(jonukas ? "Jonukas header" : "vanilla panel")})");
        }

        static void Build(bool jonukas)
        {
            _badge = new VisualElement { name = "capa-badge" };
            if (jonukas) Ui.Absolute(_badge, right: 24f, top: 0f, bottom: 0f);
            else Ui.Absolute(_badge, right: 430f, top: 18f);
            Ui.Row(_badge);
            _badge.pickingMode = PickingMode.Ignore;

            if (Plugin.ShowHub.Value) _badge.Add(HubButton(OnHubClick, ref _hubAction));   // 0.9.19: in the free space left of CA
            var caTile = Tile("CURRENT ABILITY", out _caNum, false);
            _paTile = Tile("POTENTIAL ABILITY  ›", out _paNum, true);
            Ui.Margin(_paTile, 10f, 0f, 0f, 0f);
            _badge.Add(caTile);
            _badge.Add(_paTile);
        }

        static VisualElement Tile(string caption, out Label num, bool clickable)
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
            else t = new VisualElement { name = "capa-ca" };

            Ui.Column(t);
            Ui.Box(t, Th.Fm("#FFFFFF", clickable ? 0.09f : 0.05f), 6f, Th.Fm("#FFFFFF", clickable ? 0.28f : 0.12f), 1f);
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
                Projection.Toggle(_pd, _paTile, _panel);
            }
            catch (Exception e) { Log.Err("PA click", e); }
        }

        static void Render()
        {
            if (_pd == null || _caNum is null) return;
            SetNum(_caNum, _pd.CA);
            SetNum(_paNum, _pd.PA);
        }

        static void SetNum(Label l, int v)
        {
            l.text = Ui.Num(v);
            l.style.color = new StyleColor(Th.FmTier(v));
        }
    }
}
