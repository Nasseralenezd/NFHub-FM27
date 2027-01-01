using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace FM27CAPA
{
    /// The NFHUB tab in FM's top navigation bar, after its last tab (CLUB in a club save, NATION in a
    /// national-team save). FM may rebuild the bar when screens change, so the tab is re-inserted whenever
    /// it goes missing or FM shows another bar.
    static class HubTab
    {
        static VisualElement _tab, _chip, _dot;   // _dot: an update is ready (0.10.9)
        static Label _label;
        static float _next;
        static int _inserts;
        static string _noGroupSeen;   // the menu bar outline last logged without a tab group
        static int _noGroupLogs;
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
                var group = TabGroup(root);
                if (group is null) return;
                if (!(Ui.Attached(_tab) && Ui.Same(_tab.parent, group))) Build(group);
                else FollowLook(group);
                _chip.style.display = new StyleEnum<DisplayStyle>(Hub.IsOpen ? DisplayStyle.Flex : DisplayStyle.None);
                _dot.style.display = new StyleEnum<DisplayStyle>(Updater.ReadyVersion != null ? DisplayStyle.Flex : DisplayStyle.None);
            }
            catch (Exception e) { Log.ErrOnce("HubTab", e); }
        }

        /// The tab group FM's menu bar shows. 0.10.18: FM's bar is a switch that holds only the bar in use -
        /// ButtonGroup #ManagingClubButtons in a club save, another group in a national-team save (Norway: no
        /// NFHUB tab before) - so the first shown ButtonGroup (class "buttongroup") under #MenuBar is taken,
        /// whatever its name. No #MenuBar (an old layout): the club group by name, as before.
        static VisualElement TabGroup(VisualElement root)
        {
            var bar = Ui.Q(root, "MenuBar", null);
            if (bar is null)
            {
                var club = Ui.Q(root, "ManagingClubButtons", null);
                if (club is null && SaveLoaded && !_noBarLogged)
                {
                    _noBarLogged = true;   // once: without this line a missing tab would leave no trace (Norway, 9 Dec)
                    Log.W($"NFHUB tab: no #MenuBar on FM's main screen; its top parts: {Outline(root, 0, 3)}");
                }
                return club;
            }
            var found = new List<VisualElement>();
            try { FindGroups(bar, 0, found); }
            catch (Exception e)
            {
                Log.ErrOnce("HubTab menu bar", e);   // the club bar by name still works
                return Ui.Q(root, "ManagingClubButtons", null);
            }
            var hidden = new List<string>();
            foreach (var g in found)
            {
                string hider = HiddenBy(g, bar);
                if (hider == null) return g;
                hidden.Add($"#{g.name} (hidden by {hider})");
            }
            // a bar without tabs before a save is loaded (start-up screens) is expected: not logged; after that,
            // up to 3 times, whenever the bar looks different
            if (SaveLoaded && _noGroupLogs < 3)
            {
                string outline = Outline(bar, 0, 8);
                if (outline != _noGroupSeen)
                {
                    _noGroupSeen = outline;
                    _noGroupLogs++;
                    Log.W($"NFHUB tab: FM's menu bar shows no tab group (found but hidden: {(hidden.Count == 0 ? "none" : string.Join(", ", hidden))}); its parts: {outline}");
                }
            }
            return null;
        }

        /// 1.0.1 (N1): FM's menu bar shows its tabs now: a save is on screen (it isn't there on the start-up screens, in a
        /// match and while FM makes a new game; it is back on the Choose Team screen, where the new game is finished). While another save loads from inside a career, the old save's bar
        /// stays until about 1 s before the new one. Main thread.
        public static bool BarShown()
        {
            try
            {
                var root = Ui.MainRoot();
                return !(root is null) && !(TabGroup(root) is null);
            }
            catch (Exception e) { Log.ErrOnce("HubTab bar", e); return false; }
        }

        static bool _noBarLogged;
        /// A save is loaded (the player index is built): from then on the top bar should have its tabs.
        static bool SaveLoaded => MemReader.IndexVersion > 0;

        static void FindGroups(VisualElement ve, int depth, List<VisualElement> found)
        {
            if (ve is null || depth > 8) return;
            if (depth > 0 && ve.ClassListContains("buttongroup")) { found.Add(ve); return; }
            int cc = ve.hierarchy.childCount;   // the physical tree, as the UI dump (Ctrl+F8) walks it
            for (int i = 0; i < cc; i++) FindGroups(ve.hierarchy.ElementAt(i), depth + 1, found);
        }

        /// Null when shown; otherwise the part that hides it (display: none or visibility: hidden), itself or
        /// anywhere up to the menu bar.
        static string HiddenBy(VisualElement g, VisualElement bar)
        {
            for (var ve = g; !(ve is null); ve = ve.parent)
            {
                var rs = ve.resolvedStyle;
                if (rs.display == DisplayStyle.None || rs.visibility == Visibility.Hidden) return Describe(ve);
                if (Ui.Same(ve, bar)) return null;
            }
            return null;
        }

        /// Type, name and first classes of a part, as the UI dump (Ctrl+F8) writes them.
        static string Describe(VisualElement ve)
        {
            var sb = new System.Text.StringBuilder();
            try { sb.Append(ve.GetIl2CppType().Name); } catch { sb.Append('?'); }
            try { if (!string.IsNullOrEmpty(ve.name)) sb.Append(" #").Append(ve.name); } catch { }
            try
            {
                var cl = ve.classList;
                for (int i = 0; !(cl is null) && i < cl.Count && i < 3; i++) sb.Append('.').Append(cl[i]);
            }
            catch { }
            return sb.ToString();
        }

        /// A part and its children by type, name and classes, down to maxDepth (for the log when no tab group
        /// is found, so the next fix needs no UI dump).
        static string Outline(VisualElement ve, int depth, int maxDepth)
        {
            if (ve is null) return "";
            var sb = new System.Text.StringBuilder(Describe(ve));
            int cc = ve.hierarchy.childCount;
            if (cc > 0 && depth < maxDepth)
            {
                sb.Append(" [");
                for (int i = 0; i < cc && i < 14; i++) { if (i > 0) sb.Append(", "); sb.Append(Outline(ve.hierarchy.ElementAt(i), depth + 1, maxDepth)); }
                if (cc > 14) sb.Append($", +{cc - 14}");
                sb.Append(']');
            }
            return sb.ToString();
        }

        /// FM's last tab in the group (CLUB, NATION): the last child named "...Button" (its tabs are
        /// TemplateContainers #PortalButton ... #ClubButton). Null: none found.
        static VisualElement LastTab(VisualElement group)
        {
            for (int i = group.childCount - 1; i >= 0; i--)
            {
                var c = group[i];
                if (c is null || Ui.Same(c, _tab)) continue;
                string n = c.name;
                if (!string.IsNullOrEmpty(n) && n.EndsWith("Button", StringComparison.Ordinal) && n != "nfhub-tab") return c;
            }
            return null;
        }

        static void Build(VisualElement group)
        {
            try { _tab?.RemoveFromHierarchy(); } catch { }
            var club = LastTab(group);   // the tab NFHUB goes after and copies its look from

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

            // the line under the tab while NFHub is open (its gold: PaintLook)
            _chip = new VisualElement { pickingMode = PickingMode.Ignore };
            _chip.style.height = new StyleLength(3f);
            _chip.style.width = new StyleLength(new Length(100f, LengthUnit.Percent));
            _chip.style.marginTop = new StyleLength(3f);
            _color = null;
            _size = 0f;
            _looks = 0;
            PaintLook(group, club);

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
            Game.BarIsNew();   // 1.0.1 (N7)
            if (++_inserts <= 3 || _inserts % 50 == 0)
                Log.W($"NFHUB tab inserted (#{_inserts}) in FM's tab group #{group.name} after " +
                      (club is null ? $"its last part - no tab named ...Button; its parts: {Outline(group, 0, 1)}" : "#" + club.name));
        }

        static Color? _color;    // what the tab wears now (null: nothing read yet)
        static float _size;
        static int _looks;       // checks since the tab was made
        static int _lookLogs;

        /// 1.0.1 (31 Dec): the skin can colour FM's bar after NFHUB was put in it (a save loading from inside another
        /// one), and a colour copied once then stayed: near-white NFHUB on a light bar. So the look is checked again on
        /// every tick (0.5 s) and set only when it changed.
        static void FollowLook(VisualElement group)
        {
            _looks++;
            PaintLook(group, LastTab(group));
        }

        /// Same font and size as FM's own last tab's text (CLUB / NATION) and the colour most of FM's tabs have (one
        /// under the mouse can differ for a moment), whatever skin is active.
        static void PaintLook(VisualElement group, VisualElement club)
        {
            try
            {
                var te = TabText(club);
                if (te is null)
                {
                    if (_size <= 0f) { _size = 18f; _label.style.fontSize = new StyleLength(18f); PaintChip(null); }
                    return;
                }
                var rs = te.resolvedStyle;
                var color = TabColor(group) ?? _color ?? rs.color;
                float size = rs.fontSize;
                bool recolour = !_color.HasValue || !Near(_color.Value, color);
                bool resize = size > 0f && Mathf.Abs(size - _size) > 0.1f;
                if (recolour)
                {
                    if (_looks > 0 && _lookLogs < 10)
                    {
                        _lookLogs++;
                        Log.W($"NFHUB tab: colour follows FM's tabs: {Show(_color)} > {Show(color)}");
                    }
                    _color = color;
                    _label.style.color = new StyleColor(color);
                    PaintChip(color);
                }
                if (resize) { _size = size; _label.style.fontSize = new StyleLength(size); }
                // the font can come late too: again with every change and for the first 10 s
                if (recolour || resize || _looks < 20)
                {
                    _label.style.unityFontDefinition = new StyleFontDefinition(rs.unityFontDefinition);
                    _label.style.unityFontStyleAndWeight = new StyleEnum<FontStyle>(rs.unityFontStyleAndWeight);
                }
            }
            catch (Exception e) { Log.ErrOnce("HubTab look", e); }
        }

        /// NFHub's gold, a darker gold where FM's tab text is dark (a light top bar, 0.10.4) - decided by the bar itself,
        /// which can differ from the paper below it. A see-through colour = FM had not styled its tab yet: the usual gold.
        static void PaintChip(Color? text) =>
            _chip.style.backgroundColor = new StyleColor(Ui.Hex(text.HasValue && text.Value.a > 0.5f && Th.IsDarkText(text.Value) ? "#9E6400" : "#F5C542"));

        static TextElement TabText(VisualElement tab) => tab is null ? null : Ui.Q(tab, "text", null)?.TryCast<TextElement>();

        /// The colour most of FM's tabs in the group have (a tie: the later tab's). Null: none can be read yet.
        static Color? TabColor(VisualElement group)
        {
            var seen = new List<Color>();
            for (int i = 0; i < group.childCount; i++)
            {
                var c = group[i];
                if (c is null || Ui.Same(c, _tab)) continue;
                string n = c.name;
                if (string.IsNullOrEmpty(n) || n == "nfhub-tab" || !n.EndsWith("Button", StringComparison.Ordinal)) continue;
                var te = TabText(c);
                if (te is null) continue;
                var col = te.resolvedStyle.color;
                if (col.a > 0.5f) seen.Add(col);
            }
            Color? best = null;
            int most = 0;
            foreach (var a in seen)
            {
                int count = 0;
                foreach (var b in seen) if (Near(a, b)) count++;
                if (count >= most) { most = count; best = a; }
            }
            return best;
        }

        static bool Near(Color a, Color b) =>
            Mathf.Abs(a.r - b.r) < 0.01f && Mathf.Abs(a.g - b.g) < 0.01f && Mathf.Abs(a.b - b.b) < 0.01f && Mathf.Abs(a.a - b.a) < 0.01f;

        static string Show(Color? c) => c.HasValue
            ? $"#{(int)(c.Value.r * 255f + 0.5f):X2}{(int)(c.Value.g * 255f + 0.5f):X2}{(int)(c.Value.b * 255f + 0.5f):X2} ({c.Value.a:0.##})"
            : "none";
    }
}
