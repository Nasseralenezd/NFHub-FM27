using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace FM27CAPA
{
    /// The player's position numbers (1-20, as on NFHub's pitch) on the dots of FM's own pitch on a player's profile
    /// (0.9.13). FM's pitch: FMPitchIndicator elements named after the position (DL, DC, AMC...), each with a 12x12
    /// TemplateContainer dot of class "position--filled" where FM colours it ("position--filled--selected" for the
    /// position picked). Our badge (NFHub's colours, ringed when selected) is the indicator's last child, centred on the
    /// dot's screen position (the dot's own 12 px row would clip it); it ignores the mouse, so a click still picks FM's
    /// position. It is re-checked a few times per second (another player, another selection). Nothing of FM's is changed.
    static partial class Hub
    {
        const string PitchNumName = "capa-posnum";
        const float PitchNumSize = 20f;
        static float _pnNext;
        static int _pnLogs;

        /// From Plugin.Update (main thread, outside FM's callbacks).
        public static void PitchTick()
        {
            if (!Plugin.PositionNumbersInProfile.Value) return;
            float now = Time.realtimeSinceStartup;
            if (now < _pnNext) return;
            _pnNext = now + 0.25f;
            try
            {
                if (IsOpen) return;
                var main = RoleCard();
                var info = main is null ? null : ProfilePlayer();
                if (info == null)
                {
                    // 1.0.1 (S3): prev / next keeps FM's pitch: a player who isn't in NFHub's list must not show the last one's numbers
                    if (!(main is null)) HidePitchNums(main);
                    return;
                }
                var pitch = Ui.Q(main, "position-selector-pitch", null);
                if (pitch is null) return;
                var inds = UQueryExtensions.Query(pitch, null, (string)null).ToList();
                int painted = 0;
                for (int i = 0; i < inds.Count; i++)
                {
                    var ind = inds[i];
                    string n = ind.name;
                    if (string.IsNullOrEmpty(n) || !_pitchPos.TryGetValue(n, out int pos)) continue;
                    if (ind.TryCast<FM.UI.FMPitchIndicator>() is null) continue;   // only FM's position indicators
                    if (PaintPitchDot(ind, info.Rec.Positions[pos])) painted++;
                }
                if (painted > 0 && _pnLast.Length > 0 && _pnLogs < 5 && _pnPlayer != info.Index)
                {
                    _pnLogs++;
                    _pnPlayer = info.Index;
                    Log.W($"position numbers on FM's pitch: {info.Name} - {painted} dots ({_pnLast})");
                    _pnLast = "";
                }
            }
            catch (Exception e) { Log.ErrOnce("pitch numbers", e); }
        }

        static int _pnPlayer = -1;
        static float _psNext;
        static int _psLogs, _psPlayer = -1;

        /// FM's "positions suitability" pitches outside the profile (0.9.17; the Training screen's player header, from the
        /// UI dump of 5 Dec 2026): VisualElement #data_display-positions-suitability-* > FMTacticsPanel #PositionSelector >
        /// FMPitchIndicator (17x12 slots, 6x6 dots). Numbers sized to the slot; the player is the person bound above
        /// the pitch (TipPlayer). From Plugin.Update, outside FM's callbacks.
        public static void SuitabilityTick()
        {
            if (!Plugin.PositionNumbersInProfile.Value) return;
            float now = Time.realtimeSinceStartup;
            if (now < _psNext) return;
            _psNext = now + 0.4f;
            try
            {
                if (IsOpen) return;
                var root = Ui.MainRoot();
                if (root is null) return;
                var sels = UQueryExtensions.Query(root, "PositionSelector", (string)null).ToList();
                for (int s = 0; s < sels.Count; s++)
                {
                    var sel = sels[s];
                    var host = sel.hierarchy.parent;
                    if (host is null || host.name == null || !host.name.StartsWith("data_display-positions-suitability")) continue;
                    if (!(sel.worldBound.width > 0f)) continue;
                    var info = TipPlayer(sel);
                    if (info == null) { HidePitchNums(sel); continue; }   // 1.0.1 (S3): not the last player's numbers
                    int painted = 0;
                    float slot = 0f;
                    var inds = UQueryExtensions.Query(sel, null, (string)null).ToList();
                    for (int i = 0; i < inds.Count; i++)
                    {
                        var ind = inds[i];
                        string n = ind.name;
                        if (string.IsNullOrEmpty(n) || !_pitchPos.TryGetValue(n, out int pos) || n == "GK") continue;
                        if (ind.TryCast<FM.UI.FMPitchIndicator>() is null) continue;
                        slot = ind.layout.width;
                        break;
                    }
                    float size = Mathf.Clamp(slot - 2f, 12f, PitchNumSize);
                    for (int i = 0; i < inds.Count; i++)
                    {
                        var ind = inds[i];
                        string n = ind.name;
                        if (string.IsNullOrEmpty(n) || !_pitchPos.TryGetValue(n, out int pos)) continue;
                        if (ind.TryCast<FM.UI.FMPitchIndicator>() is null) continue;
                        if (PaintPitchDot(ind, info.Rec.Positions[pos], size)) painted++;
                    }
                    if (painted > 0 && _psLogs < 6 && _psPlayer != info.Index)
                    {
                        _psLogs++;
                        _psPlayer = info.Index;
                        Log.W($"position numbers on FM's {host.name}: {info.Name} - {painted} dots, slot {slot:0} -> badge {size:0}");
                    }
                }
            }
            catch (Exception e) { Log.ErrOnce("suitability pitch numbers", e); }
        }
        static readonly System.Collections.Generic.Dictionary<IntPtr, string> _pnLook = new();   // what each badge shows
        static string _pnLast = "";

        /// 1.0.1 (S3): our numbers on this pitch hidden (PaintPitchDot shows them again on its next pass for a listed player).
        static void HidePitchNums(VisualElement pitch)
        {
            var nums = UQueryExtensions.Query(pitch, PitchNumName, (string)null).ToList();
            for (int i = 0; i < nums.Count; i++) nums[i].style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
        }

        /// One of FM's indicators: our number on its coloured dot, or none. True when a number is shown.
        /// size: the badge's diameter (local units of the indicator).
        static bool PaintPitchDot(VisualElement ind, int v, float size = PitchNumSize)
        {
            var dot = Ui.Q(ind, null, "position--filled");
            // FM marks its dark dots "filled" too: numbers where NFHub's pitch has them (10+, the dots FM colours)
            bool show = !(dot is null) && v >= 10 && v <= 20;
            var badge = Ui.Q(ind, PitchNumName, null)?.TryCast<Label>();
            if (!show)
            {
                if (!(badge is null)) badge.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
                return false;
            }
            if (badge is null)
            {
                badge = Ui.Text("", 11f, Th.Fm("#0D1117"), true);
                badge.name = PitchNumName;
                badge.pickingMode = PickingMode.Ignore;
                badge.style.unityTextAlign = new StyleEnum<TextAnchor>(TextAnchor.MiddleCenter);
                Ui.Pad(badge, 0f, 0f);
                ind.Add(badge);   // the indicator (20+ px high), not the dot's 12 px row: nothing clips it
                _pnLook.Remove(badge.Pointer);   // 1.0.1 (S17): a new label can reuse a freed label's address
            }
            // centred on the dot as laid out on screen (FM's card sizes differ)
            Rect d = dot.worldBound, o = ind.worldBound;
            // not laid out yet (the first frame gives -8388466): wait
            if (!(d.width > 0f) || !(o.width > 0f) || !o.Overlaps(d)) { badge.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None); return false; }
            var c = ind.WorldToLocal(d.center);   // the card may be scaled: local units, not screen pixels
            Ui.Absolute(badge, c.x - size / 2f, c.y - size / 2f);
            var bb = badge.worldBound;
            if (bb.width > 0f) _pnLast = $"dot {d.width:0}x{d.height:0} at {d.center.x:0},{d.center.y:0}, badge {badge.worldBound.width:0}x{badge.worldBound.height:0} at {badge.worldBound.center.x:0},{badge.worldBound.center.y:0}";
            bool selected = dot.ClassListContains("position--filled--selected");
            string text = v.ToString();
            string look = text + (selected ? "s" : "n") + size.ToString("0");
            if (!_pnLook.TryGetValue(badge.Pointer, out var was) || was != look)
            {
                if (_pnLook.Count > 400) _pnLook.Clear();   // badges FM threw away with its dots
                _pnLook[badge.Pointer] = look;
                badge.text = text;
                badge.style.width = new StyleLength(size);
                badge.style.height = new StyleLength(size);
                badge.style.fontSize = new StyleLength(size >= 18f ? 11f : 8f);
                Ui.Box(badge, FmPosColor(v), size / 2f, selected ? Th.Fm("#FFFFFF") : Color.clear, selected ? (size >= 18f ? 2f : 1f) : 0f);
            }
            badge.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.Flex);
            return true;
        }
    }
}
