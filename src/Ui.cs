using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.UIElements;

namespace FM27CAPA
{
    /// Small helpers for building UI Toolkit elements from C#.
    static class Ui
    {
        static VisualElement _mainRoot;

        public static VisualElement MainRoot()
        {
            try
            {
                if (!(_mainRoot is null) && !(_mainRoot.panel is null)) return _mainRoot;
                var arr = Resources.FindObjectsOfTypeAll(Il2CppType.Of<UIDocument>());
                for (int i = 0; i < arr.Length; i++)
                {
                    var d = arr[i]?.TryCast<UIDocument>();
                    if (d is null) continue;
                    if (d.name == "MainUIDocument") { _mainRoot = d.rootVisualElement; return _mainRoot; }
                }
            }
            catch (Exception e) { Log.Err("MainRoot", e); }
            return null;
        }

        public static bool Same(VisualElement a, VisualElement b)
            => !(a is null) && !(b is null) && a.Pointer == b.Pointer;

        public static bool Attached(VisualElement e)
        {
            try { return !(e is null) && !(e.panel is null); } catch { return false; }
        }

        public static Color Hex(string hex, float a = 1f)
        {
            ColorUtility.TryParseHtmlString(hex, out var c);
            c.a = a;
            return c;
        }

        public static Label Text(string text, float size, Color color, bool bold = false)
        {
            var l = new Label(text);
            var s = l.style;
            s.fontSize = new StyleLength(size);
            s.color = new StyleColor(color);
            s.marginLeft = new StyleLength(0f); s.marginRight = new StyleLength(0f);
            s.marginTop = new StyleLength(0f); s.marginBottom = new StyleLength(0f);
            s.paddingLeft = new StyleLength(0f); s.paddingRight = new StyleLength(0f);
            s.paddingTop = new StyleLength(0f); s.paddingBottom = new StyleLength(0f);
            if (bold) s.unityFontStyleAndWeight = new StyleEnum<FontStyle>(FontStyle.Bold);
            l.pickingMode = PickingMode.Ignore;
            return l;
        }

        public static void Absolute(VisualElement e, float? left = null, float? top = null, float? right = null, float? bottom = null)
        {
            var s = e.style;
            s.position = new StyleEnum<Position>(Position.Absolute);
            if (left.HasValue) s.left = new StyleLength(left.Value);
            if (top.HasValue) s.top = new StyleLength(top.Value);
            if (right.HasValue) s.right = new StyleLength(right.Value);
            if (bottom.HasValue) s.bottom = new StyleLength(bottom.Value);
        }

        public static void Row(VisualElement e, bool center = true)
        {
            e.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
            if (center) e.style.alignItems = new StyleEnum<Align>(Align.Center);
        }

        public static void Column(VisualElement e)
        {
            e.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Column);
        }

        public static void Box(VisualElement e, Color bg, float radius, Color? border = null, float borderWidth = 0f)
        {
            var s = e.style;
            s.backgroundColor = new StyleColor(bg);
            s.borderTopLeftRadius = new StyleLength(radius); s.borderTopRightRadius = new StyleLength(radius);
            s.borderBottomLeftRadius = new StyleLength(radius); s.borderBottomRightRadius = new StyleLength(radius);
            var bc = border ?? Color.clear;
            s.borderTopWidth = new StyleFloat(borderWidth); s.borderBottomWidth = new StyleFloat(borderWidth);
            s.borderLeftWidth = new StyleFloat(borderWidth); s.borderRightWidth = new StyleFloat(borderWidth);
            s.borderTopColor = new StyleColor(bc); s.borderBottomColor = new StyleColor(bc);
            s.borderLeftColor = new StyleColor(bc); s.borderRightColor = new StyleColor(bc);
        }

        public static void Pad(VisualElement e, float h, float v)
        {
            var s = e.style;
            s.paddingLeft = new StyleLength(h); s.paddingRight = new StyleLength(h);
            s.paddingTop = new StyleLength(v); s.paddingBottom = new StyleLength(v);
        }

        public static void Margin(VisualElement e, float l, float t, float r, float b)
        {
            var s = e.style;
            s.marginLeft = new StyleLength(l); s.marginTop = new StyleLength(t);
            s.marginRight = new StyleLength(r); s.marginBottom = new StyleLength(b);
        }

        /// "…" while loading, "–" when not available (e.g. staff, or memory lookup failed).
        public static string Num(int v) => v == -1 ? "…" : v == -2 ? "–" : v.ToString();

        /// Colour for an ability value on FM's 1-200 scale.
        public static Color Tier(int v)
        {
            if (v < 0) return Hex("#9AA4AE");
            if (v >= 170) return Hex("#F5C542");
            if (v >= 150) return Hex("#4CD68A");
            if (v >= 130) return Hex("#A8DE6E");
            if (v >= 110) return Hex("#E8D25A");
            if (v >= 90) return Hex("#F0A04B");
            return Hex("#E06C5A");
        }

        /// Breadth-first search for elements with a given name, limited depth.
        public static void FindByName(VisualElement root, string name, int maxDepth, List<VisualElement> into)
        {
            var q = new Queue<(VisualElement, int)>();
            q.Enqueue((root, 0));
            while (q.Count > 0)
            {
                var (e, d) = q.Dequeue();
                try { if (e.name == name) into.Add(e); } catch { }
                if (d >= maxDepth) continue;
                int cc = 0;
                try { cc = e.hierarchy.childCount; } catch { }
                for (int i = 0; i < cc; i++)
                {
                    VisualElement ch = null;
                    try { ch = e.hierarchy.ElementAt(i); } catch { }
                    if (!(ch is null)) q.Enqueue((ch, d + 1));
                }
            }
        }

        public static string StripTags(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            var sb = new System.Text.StringBuilder(s.Length);
            bool tag = false;
            foreach (var ch in s)
            {
                if (ch == '<') { tag = true; continue; }
                if (ch == '>') { tag = false; continue; }
                if (!tag) sb.Append(ch);
            }
            return sb.ToString().Trim();
        }

        public static VisualElement Q(VisualElement root, string name, string cls)
        {
            try { return UQueryExtensions.Q(root, name, cls); } catch { return null; }
        }
    }
}
