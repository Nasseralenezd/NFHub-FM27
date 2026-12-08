using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace FM27CAPA
{
    /// The NFHUB tab in FM's top navigation bar (after CLUB). FM may rebuild the bar
    /// when screens change, so the tab is re-inserted whenever it goes missing.
    static class HubTab
    {
        static VisualElement _tab, _chip, _dot;   // _dot: an update is ready (0.10.9)
        static Label _label;
        static float _next;
        static int _inserts;
        static Il2CppSystem.Action _toggle;   // converted once, shared by every re-inserted tab, kept for the process lifetime

        public static void Tick()
        {
            if (!Plugin.ShowHub.Value) return;
            float now = Time.realtimeSinceStartup;
            if (now < _next) return;
            _next = now + 0.5f;
            try
            {
                var root = Ui.MainRoot();
                if (root is null) return;
                var group = Ui.Q(root, "ManagingClubButtons", null);
                if (group is null) return;
                if (!(Ui.Attached(_tab) && Ui.Same(_tab.parent, group))) Build(group);
                _chip.style.display = new StyleEnum<DisplayStyle>(Hub.IsOpen ? DisplayStyle.Flex : DisplayStyle.None);
                _dot.style.display = new StyleEnum<DisplayStyle>(Updater.ReadyVersion != null ? DisplayStyle.Flex : DisplayStyle.None);
            }
            catch (Exception e) { Log.ErrOnce("HubTab", e); }
        }

        static void Build(VisualElement group)
        {
            try { _tab?.RemoveFromHierarchy(); } catch { }
            var club = Ui.Q(group, "ClubButton", null);

            var b = new Button { name = "nfhub-tab", text = "" };
            _toggle ??= (Action)Hub.Toggle;
            b.add_clicked(_toggle);
            Ui.Box(b, Color.clear, 0f);
            Ui.Margin(b, 0f, 0f, 0f, 0f);
            Ui.Pad(b, 14f, 0f);
            b.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Column);
            b.style.justifyContent = new StyleEnum<Justify>(Justify.Center);
            b.style.alignItems = new StyleEnum<Align>(Align.Center);
            b.style.alignSelf = new StyleEnum<Align>(Align.Stretch);

            _label = new Label("NFHUB");
            _label.AddToClassList("sitext");
            _label.AddToClassList("portal-text");
            _label.AddToClassList("thematic-md");
            _label.pickingMode = PickingMode.Ignore;
            Ui.Margin(_label, 0f, 0f, 0f, 0f);
            Ui.Pad(_label, 0f, 0f);
            var fmText = CopyLook(club, _label);

            // the line under the tab while NFHub is open: NFHub's gold, a darker gold where FM's tab text is dark (a
            // light top bar, 0.10.4) - decided by the bar itself, which can differ from the paper below it
            _chip = new VisualElement { pickingMode = PickingMode.Ignore };
            _chip.style.height = new StyleLength(3f);
            _chip.style.width = new StyleLength(new Length(100f, LengthUnit.Percent));
            _chip.style.marginTop = new StyleLength(3f);
            // (a see-through colour = FM had not styled its tab yet: keep the gold of 0.10.2)
            _chip.style.backgroundColor = new StyleColor(Ui.Hex(fmText.HasValue && fmText.Value.a > 0.5f && Th.IsDarkText(fmText.Value) ? "#9E6400" : "#F5C542"));

            b.Add(_label);
            b.Add(_chip);
            // a gold dot at the top right of the tab while a downloaded update waits for the restart (Updater)
            _dot = new VisualElement { pickingMode = PickingMode.Ignore };
            _dot.style.position = new StyleEnum<Position>(Position.Absolute);
            _dot.style.top = new StyleLength(6f);
            _dot.style.right = new StyleLength(4f);
            _dot.style.width = new StyleLength(8f);
            _dot.style.height = new StyleLength(8f);
            Ui.Box(_dot, Ui.Hex("#F5C542"), 4f);
            _dot.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
            b.Add(_dot);
            int at = club is null ? group.childCount : group.IndexOf(club) + 1;
            group.Insert(Math.Max(0, Math.Min(at, group.childCount)), b);
            _tab = b;
            if (++_inserts <= 3 || _inserts % 50 == 0) Log.W($"NFHUB tab inserted (#{_inserts})");
        }

        /// Same font, size and colour as FM's own CLUB tab text, whatever skin is active. Returns that colour (null:
        /// none found).
        static Color? CopyLook(VisualElement club, Label target)
        {
            try
            {
                var te = club is null ? null : Ui.Q(club, "text", null)?.TryCast<TextElement>();
                if (te is null) { target.style.fontSize = new StyleLength(18f); return null; }
                var rs = te.resolvedStyle;
                var color = rs.color;
                target.style.color = new StyleColor(color);
                target.style.fontSize = new StyleLength(rs.fontSize);
                target.style.unityFontDefinition = new StyleFontDefinition(rs.unityFontDefinition);
                target.style.unityFontStyleAndWeight = new StyleEnum<FontStyle>(rs.unityFontStyleAndWeight);
                return color;
            }
            catch (Exception e) { Log.ErrOnce("HubTab look", e); return null; }
        }
    }
}
