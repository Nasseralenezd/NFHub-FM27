using System;
using System.Linq;
using SI.Bindable;
using UnityEngine;
using UnityEngine.UIElements;

namespace FM27CAPA
{
    /// The player's position numbers on FM's player card (the pop-up over a squad / tactics list, 0.9.15), in its
    /// "Positional Ability" tile. FM's mini pitch there is 60x42 px with 7x6 px dots 7-10 px apart, too small for
    /// numbers, so a small NFHub pitch (numbered badges for 10+, faint dots for the rest, attack to the right like FM's)
    /// is laid over it. Found from the UI dump of 5 Dec 2026: FloatingElement > ... BindingRoot .sitooltip > ... >
    /// BindableVariableSizedGridElement #PlayerPositionalTooltip > VisualElement
    /// .tactics-accent-pitch-container-positional-ability. The player: the first person value bound on the tile or
    /// one of its ancestors (Game.FindPersonValue), its index from the reference (Game.IndexOfRef).
    static partial class Hub
    {
        const string TipPitchName = "capa-tip-pitch";
        const float TipBadge = 15f, TipColW = 17f, TipRowH = 16f, TipPad = 4f;
        static float _tpNext;
        static int _tpLogs;
        static bool _tpNoPersonLogged;

        // (column, row) of each MemReader.PosNames index on a pitch with the attack to the right, the left flank on top
        static readonly (int col, int row)[] TipCells =
        {
            (0, 1), (-1, -1), (1, 0), (1, 1), (1, 2), (2, 1), (3, 0), (3, 1), (3, 2), (4, 0), (4, 1), (4, 2), (5, 1), (2, 0), (2, 2),
        };

        /// From Plugin.Update (main thread, outside FM's callbacks).
        public static void TipPitchTick()
        {
            if (!Plugin.PositionNumbersInProfile.Value) return;
            float now = Time.realtimeSinceStartup;
            if (now < _tpNext) return;
            _tpNext = now + 0.2f;
            try
            {
                var root = Ui.MainRoot();
                var layer = root is null ? null : StaffProfile.FloatingLayer(root);   // 1.0.1 (S31): no walk over FM's whole screen
                if (layer is null || layer.childCount == 0) { HideStaleTipPitches(); return; }
                var tiles = UQueryExtensions.Query(layer, "PlayerPositionalTooltip", (string)null).ToList();
                for (int i = 0; i < tiles.Count; i++) PaintTipTile(tiles[i]);
                HideStaleTipPitches();
            }
            catch (Exception e) { Log.ErrOnce("card pitch numbers", e); }
        }

        static readonly System.Collections.Generic.List<VisualElement> _tpMine = new();   // our pitches, for hiding the stale ones
        static readonly System.Collections.Generic.HashSet<IntPtr> _tpShown = new();

        /// Hide our pitches that no card asked for in this pass (the card closed or shows another tile).
        static void HideStaleTipPitches()
        {
            for (int i = _tpMine.Count - 1; i >= 0; i--)
            {
                var m = _tpMine[i];
                if (!Ui.Attached(m)) { _tpMine.RemoveAt(i); continue; }
                if (!_tpShown.Contains(m.Pointer)) m.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
            }
            _tpShown.Clear();
        }

        static string TipPitchNameOf(VisualElement tile) => TipPitchName + "-" + tile.Pointer.ToInt64().ToString("X");

        /// 1.0.1 (S33): FM rebuilt the tile inside a card's frame: the pitch made for the old tile (named after it) goes, it
        /// would stay in the frame unseen. Only NFHub's own pitches, and only when no tile in the frame has that name now.
        /// From TipPitchTick (Plugin.Update), outside FM's callbacks.
        static void RemoveLeftoverTipPitches(VisualElement host)
        {
            var tiles = UQueryExtensions.Query(host, "PlayerPositionalTooltip", (string)null).ToList();
            for (int i = host.childCount - 1; i >= 0; i--)
            {
                var c = host.ElementAt(i);
                string n = c?.name;
                if (n == null || !n.StartsWith(TipPitchName + "-", StringComparison.Ordinal)) continue;
                bool used = false;
                for (int k = 0; k < tiles.Count && !used; k++) used = n == TipPitchNameOf(tiles[k]);
                if (used) continue;
                _tpLook.Remove(c.Pointer);
                c.RemoveFromHierarchy();   // HideStaleTipPitches drops it from _tpMine in this pass
            }
        }

        static void PaintTipTile(VisualElement tile)
        {
            var fm = Ui.Q(tile, null, "tactics-accent-pitch-container-positional-ability");
            var p = fm is null ? null : TipPlayer(tile);
            Rect fb = fm is null ? default : fm.worldBound;
            if (p == null || !(fb.width > 0f) || !tile.worldBound.Overlaps(fb))
            {
                if (!(fm is null) && p == null && fb.width > 0f && !_tpNoPersonLogged) { _tpNoPersonLogged = true; Log.W("player card: its positional tile is on screen but no person is bound to it or above it"); }
                return;
            }
            // the card's frame (BindingRoot .sitooltip): larger cards scale and clip their tiles, the frame doesn't
            var host = tile;
            for (var e = tile.hierarchy.parent; !(e is null); e = e.hierarchy.parent)
                if (e.ClassListContains("sitooltip")) { host = e; break; }
            // sizes in screen pixels whatever the frame's scale
            float s = host.layout.width > 1f ? host.worldBound.width / host.layout.width : 1f;
            float k = s > 0.2f && s < 5f ? 1f / s : 1f;
            float w = (6 * TipColW + 2 * TipPad) * k, h = (3 * TipRowH + 2 * TipPad) * k;
            string myName = TipPitchNameOf(tile);
            var mine = Ui.Q(host, myName, null);
            if (mine is null)
            {
                RemoveLeftoverTipPitches(host);   // 1.0.1 (S33)
                mine = new VisualElement { name = myName };
                mine.pickingMode = PickingMode.Ignore;
                host.Add(mine);
                _tpLook.Remove(mine.Pointer);   // 1.0.1 (S17): a new pitch can reuse a freed pitch's address
                _tpMine.Add(mine);
            }
            _tpShown.Add(mine.Pointer);
            mine.style.width = new StyleLength(w);
            mine.style.height = new StyleLength(h);
            // right edge on FM's pitch's right edge, centred on it vertically (it grows to the left, over empty space)
            var c = host.WorldToLocal(new Vector2(fb.xMax, fb.center.y));
            Ui.Absolute(mine, c.x - w, c.y - h / 2f);
            mine.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.Flex);
            string key = p.Index + "/" + k.ToString("0.00") + "/" + string.Join(",", p.Rec.Positions);
            if (_tpLook.TryGetValue(mine.Pointer, out var was) && was == key) return;
            if (_tpLook.Count > 200) _tpLook.Clear();
            _tpLook[mine.Pointer] = key;
            FillTipPitch(mine, p.Rec, k);
            if (_tpLogs++ < 8)
                Log.W($"position numbers on FM's player card: {p.Name} ({string.Join(" ", Enumerable.Range(0, 15).Where(i => p.Rec.Positions[i] >= 10).Select(i => MemReader.PosNames[i] + " " + p.Rec.Positions[i]))}; " +
                      $"FM pitch {fb.width:0}x{fb.height:0} at {fb.x:0},{fb.y:0}, on {(ReferenceEquals(host, tile) ? "the tile" : "the card frame")}, scale {s:0.00})");
        }

        static readonly System.Collections.Generic.Dictionary<IntPtr, string> _tpLook = new();   // whose numbers each pitch shows

        /// k: local units per screen pixel of the host.
        static void FillTipPitch(VisualElement pitch, PlayerRecord r, float k)
        {
            pitch.Clear();
            float w = (6 * TipColW + 2 * TipPad) * k, h = (3 * TipRowH + 2 * TipPad) * k;
            Ui.Box(pitch, Th.Fm("#1D4D2E"), 4f * k, Th.Fm("#FFFFFF", 0.30f), Math.Max(1f, k));
            var half = new VisualElement();   // halfway line
            half.pickingMode = PickingMode.Ignore;
            Ui.Absolute(half, w / 2f, 0f);
            half.style.width = new StyleLength(Math.Max(1f, k));
            half.style.height = new StyleLength(h);
            Ui.Box(half, Th.Fm("#FFFFFF", 0.22f), 0f);
            pitch.Add(half);
            int best = r.Positions.Max();
            for (int i = 0; i < 15; i++)
            {
                var (col, row) = TipCells[i];
                if (col < 0) continue;   // the sweeper: not on FM's pitch either
                int v = r.Positions[i];
                bool shown = v >= 10;
                float size = (shown ? TipBadge : 5f) * k;
                float cx = (TipPad + col * TipColW + TipColW / 2f) * k, cy = (TipPad + row * TipRowH + TipRowH / 2f) * k;
                var dot = Ui.Text(shown ? v.ToString() : "", 8f * k, Th.Fm("#0D1117"), true);
                dot.pickingMode = PickingMode.Ignore;
                Ui.Absolute(dot, cx - size / 2f, cy - size / 2f);
                dot.style.width = new StyleLength(size);
                dot.style.height = new StyleLength(size);
                dot.style.unityTextAlign = new StyleEnum<TextAnchor>(TextAnchor.MiddleCenter);
                Ui.Pad(dot, 0f, 0f);
                Ui.Box(dot, shown ? FmPosColor(v) : Th.Fm("#FFFFFF", 0.16f), size / 2f,
                       shown && v == best ? Th.Fm("#FFFFFF") : Color.clear, shown && v == best ? Math.Max(1f, k) : 0f);
                pitch.Add(dot);
            }
        }

        /// The player the card shows, as NFHub's index knows him, or null.
        static PlayerInfo TipPlayer(VisualElement tile)
        {
            var e = tile;
            for (int up = 0; up < 20 && !(e is null); up++, e = e.hierarchy.parent)
            {
                Bindings.Key k;
                try { k = BindingUtils.GetViewKey(e); } catch { continue; }
                if (k.m_key == 0) continue;
                var pv = Game.FindPersonValue(Game.NodeFor(k), 2, out var r, out _);
                if (pv is null) continue;
                int idx = Game.IndexOfRef(r);
                var p = idx >= 0 ? MemReader.ByIndex(idx) : null;
                if (p == null && _tpLogs < 5) { _tpLogs++; Log.W($"player card: person index {idx} isn't in NFHub's list"); }
                return p;
            }
            return null;
        }
    }
}
