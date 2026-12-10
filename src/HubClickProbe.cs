using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UIElements;

namespace FM27CAPA
{
    /// 0.10.21 diagnostic: NFHub buttons over FM's top-right Portal tile did not react to clicks (10 Dec, 20:35 run),
    /// while the UI dump showed nothing of FM's above them. For the first clicks over NFHub in a session this logs
    /// what each part of the input path sees at the cursor: FM's EventSystem raycast (which UI layer wins), the main
    /// panel's own pick (what UI Toolkit puts on top, also elements outside the UI documents), the pointer capture,
    /// the element the panel tracks under the pointer - and after the release whether an NFHub button ran.
    /// Read only: nothing here changes FM or NFHub. Every step has its own try.
    static partial class Hub
    {
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] static extern bool GetCursorPos(out ProbePoint p);
        [DllImport("user32.dll")] static extern bool ScreenToClient(IntPtr h, ref ProbePoint p);
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h, out ProbeRect r);
        [StructLayout(LayoutKind.Sequential)] struct ProbePoint { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] struct ProbeRect { public int L, T, R, B; }

        const int ProbeMax = 12;          // clicks logged per game session
        static readonly uint ProbePid = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
        static int _probeLogs;
        static bool _probeDown, _probeLayersLogged;
        static int _probeUpFrame = -1, _probeNo;
        static bool _probeBtnRan;         // set by Btn's action (Hub.cs)

        internal static void ClickProbeTick()
        {
            if (_probeLogs >= ProbeMax && _probeUpFrame == -1) return;
            bool down = (GetAsyncKeyState(0x01) & 0x8000) != 0;
            bool edgeDown = down && !_probeDown, edgeUp = !down && _probeDown;
            _probeDown = down;
            if (_probeUpFrame >= 0 && Time.frameCount >= _probeUpFrame)
            {
                _probeUpFrame = -1;
                Log.W($"click probe #{_probeNo}: after the release an NFHub button {(_probeBtnRan ? "ran" : "did NOT run")}");
            }
            if (edgeUp && _probeNo > 0 && _probeUpFrame == -2) _probeUpFrame = Time.frameCount + 3;
            if (!edgeDown || _probeLogs >= ProbeMax || !IsOpen) return;
            GetWindowThreadProcessId(GetForegroundWindow(), out uint pid);
            if (pid != ProbePid) return;
            var main = Ui.MainRoot();
            var panel = main?.panel;
            if (panel is null || _tree is null) return;

            var win = GetForegroundWindow();
            GetCursorPos(out var sp);
            var cp = sp;
            ScreenToClient(win, ref cp);
            GetClientRect(win, out var cr);
            Vector2 pp = new Vector2(float.NaN, float.NaN);
            try { pp = RuntimePanelUtils.ScreenToPanel(panel, new Vector2(cp.X, cp.Y)); } catch (Exception e) { Log.ErrOnce("click probe: ScreenToPanel", e); }
            bool overHub = false;
            try { overHub = _tree.worldBound.Contains(pp); } catch { }
            if (!overHub) return;   // only clicks over NFHub are of interest

            _probeLogs++;
            _probeNo = _probeLogs;
            _probeBtnRan = false;
            _probeUpFrame = -2;   // armed: the release sets the check 3 frames later
            var sb = new StringBuilder();
            sb.Append($"click probe #{_probeNo}: cursor client ({cp.X},{cp.Y}) of {cr.R - cr.L}x{cr.B - cr.T}, Screen {Screen.width}x{Screen.height} -> panel ({pp.x:0},{pp.y:0})");

            try
            {
                var top = panel.Pick(pp);
                sb.Append(" | pick: ").Append(ProbePath(top)).Append(InHub(top) ? " (in NFHub)" : " (NOT in NFHub)");
                try { if (!(top is null)) sb.Append($" pseudo={(int)top.pseudoStates}"); } catch { }
            }
            catch (Exception e) { sb.Append(" | pick failed: " + e.GetType().Name); }
            try
            {
                var all = new Il2CppSystem.Collections.Generic.List<VisualElement>();
                panel.PickAll(pp, all);
                sb.Append($" | all at point ({all.Count}):");
                for (int i = 0; i < all.Count && i < 5; i++) sb.Append(i == 0 ? " " : " / ").Append(ProbeName(all[i])).Append(InHub(all[i]) ? "[hub]" : "");
            }
            catch (Exception e) { sb.Append(" | pickall failed: " + e.GetType().Name); }
            try
            {
                var cap = PointerCaptureHelper.GetCapturingElement(panel, 0);
                sb.Append(" | capture: ").Append(cap is null ? "none" : ProbePath(cap.TryCast<VisualElement>()));
            }
            catch (Exception e) { sb.Append(" | capture failed: " + e.GetType().Name); }
            try
            {
                var bp = panel.TryCast<BaseVisualElementPanel>();
                var under = bp?.GetTopElementUnderPointer(0);
                sb.Append(" | under pointer (panel's own): ").Append(under is null ? "none" : ProbePath(under));
            }
            catch (Exception e) { sb.Append(" | under pointer failed: " + e.GetType().Name); }
            try
            {
                var es = EventSystem.current;
                if (es is null) sb.Append(" | EventSystem: none");
                else
                {
                    string mod = "?";
                    try { mod = es.currentInputModule is null ? "none" : es.currentInputModule.GetIl2CppType().Name; } catch { }
                    var ped = new PointerEventData(es) { position = new Vector2(cp.X, Screen.height - cp.Y) };
                    var hits = new Il2CppSystem.Collections.Generic.List<RaycastResult>();
                    es.RaycastAll(ped, hits);
                    sb.Append($" | EventSystem '{es.gameObject.name}' module {mod}, raycast hits {hits.Count}:");
                    for (int i = 0; i < hits.Count && i < 6; i++)
                    {
                        var h = hits[i];
                        string go = "?", m = "?";
                        try { go = h.gameObject is null ? "null" : h.gameObject.name; } catch { }
                        try { m = h.module is null ? "null" : h.module.GetIl2CppType().Name + " on '" + h.module.gameObject.name + "'"; } catch { }
                        sb.Append($" [{i + 1}] '{go}' by {m} order {h.sortingOrder} layer {h.sortingLayer} depth {h.depth} dist {h.distance:0.##}");
                    }
                }
            }
            catch (Exception e) { sb.Append(" | EventSystem failed: " + e.GetType().Name + " " + e.Message); }
            Log.W(sb.ToString());

            if (!_probeLayersLogged)
            {
                _probeLayersLogged = true;
                ProbeLayers(main, panel);
            }
        }

        /// Once per session: every UI document with its panel and sort order, and anything FM added straight to the
        /// main panel's tree outside the UI documents (the Ctrl+F8 dump walks the documents only).
        static void ProbeLayers(VisualElement main, IPanel mainPanel)
        {
            try
            {
                var arr = Resources.FindObjectsOfTypeAll(Il2CppInterop.Runtime.Il2CppType.Of<UIDocument>());
                var sb = new StringBuilder("click probe: UI documents:");
                var roots = new List<IntPtr>();
                for (int i = 0; i < arr.Length; i++)
                {
                    var d = arr[i]?.TryCast<UIDocument>();
                    if (d is null) continue;
                    string ps = "?", so = "?", dso = "?", same = "?";
                    try { ps = d.panelSettings is null ? "none" : d.panelSettings.name; } catch { }
                    try { so = d.panelSettings is null ? "-" : d.panelSettings.sortingOrder.ToString("0.##"); } catch { }
                    try { dso = d.sortingOrder.ToString("0.##"); } catch { }
                    try { var r = d.rootVisualElement; if (!(r is null)) { roots.Add(r.Pointer); same = r.panel is null ? "no panel" : (r.panel.Pointer == mainPanel.Pointer ? "main panel" : "own panel"); } } catch { }
                    sb.Append($" '{d.name}' (enabled {d.isActiveAndEnabled}, settings '{ps}' order {so}, doc order {dso}, {same});");
                }
                Log.W(sb.ToString());

                var vt = mainPanel.visualTree;
                var sb2 = new StringBuilder($"click probe: main panel tree has {vt.childCount} top element(s):");
                for (int i = 0; i < vt.childCount; i++)
                {
                    var c = vt[i];
                    bool isDoc = roots.Contains(c.Pointer);
                    string pm = "?";
                    try { pm = c.pickingMode.ToString(); } catch { }
                    sb2.Append($" [{i}] {ProbeName(c)}{(isDoc ? " (a UI document)" : " (NOT a UI document)")} {ProbeRectText(c.worldBound)} children {c.childCount} picking {pm};");
                    if (!isDoc)
                        for (int j = 0; j < c.childCount && j < 8; j++)
                            sb2.Append($" child {ProbeName(c[j])} {ProbeRectText(c[j].worldBound)};");
                }
                Log.W(sb2.ToString());
            }
            catch (Exception e) { Log.ErrOnce("click probe: layers", e); }
        }

        static string ProbeRectText(UnityEngine.Rect r) => $"({r.x:0},{r.y:0} {r.width:0}x{r.height:0})";

        static bool InHub(VisualElement ve)
        {
            try
            {
                for (var p = ve; !(p is null); p = p.parent)
                    if (p.Pointer == _tree.Pointer) return true;
            }
            catch { }
            return false;
        }

        static string ProbeName(VisualElement ve)
        {
            if (ve is null) return "null";
            var sb = new StringBuilder();
            try { sb.Append(ve.GetIl2CppType().Name); } catch { sb.Append('?'); }
            try { var n = ve.name; if (!string.IsNullOrEmpty(n)) sb.Append('#').Append(n); } catch { }
            try { var tx = ve.TryCast<TextElement>()?.text; if (!string.IsNullOrEmpty(tx)) sb.Append(" '").Append(tx.Length > 24 ? tx.Substring(0, 24) : tx).Append('\''); } catch { }
            try { var cl = ve.classList; if (!(cl is null) && cl.Count > 0) sb.Append('.').Append(cl[0]); } catch { }
            return sb.ToString();
        }

        static string ProbePath(VisualElement ve)
        {
            if (ve is null) return "none";
            var sb = new StringBuilder(ProbeName(ve));
            try { sb.Append(' ').Append(ProbeRectText(ve.worldBound)); } catch { }
            int n = 0;
            try
            {
                for (var p = ve.parent; !(p is null) && n < 10; p = p.parent, n++)
                    sb.Append(" < ").Append(ProbeName(p));
            }
            catch { }
            return sb.ToString();
        }
    }
}
