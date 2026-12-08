using System;
using Il2CppInterop.Runtime;
using SI.Bindable;
using SI.Core;
using UnityEngine;
using UnityEngine.AddressableAssets;

namespace FM27CAPA
{
    /// Opens a player's or staff member's FM profile from NFHub.
    ///
    /// Not through FM's link click: FM's PersonReferenceClickedHandler looks up a team context
    /// from the screen the clicked text sits in, NFHub isn't an FM screen, and that lookup threw
    /// inside FM's data update, which FM treats as fatal (0.5.0/0.5.1).
    ///
    /// Instead this makes the same request FM's handler makes once it knows the person's report
    /// type (read from FM's compiled code, PersonReferenceClickedHandler.TryProcessReportType and
    /// the retired/agent branch that uses this exact overload):
    ///   ManualSingleton&lt;PanelManager&gt;.Instance.Open(panelRef, paramName,
    ///       &lt;fresh person TypedValue&gt;, null, null, RebindMethod.None)
    /// Report type Player (0): m_playerPanelRef / m_playerParamName; FM uses other player panels
    /// during a match or a fantasy draft. Report type NonPlayer (1, staff): m_nonPlayerPanelRef /
    /// m_nonPlayerParamName, which FM doesn't open during a match. The team argument FM adds when
    /// it has one is optional in both branches. The caller checks the report type, this checks the scene.
    static class ProfileOpener
    {
        sealed class Target
        {
            public readonly string What;
            public AssetReferenceT<PanelID> Ref;
            public string Param;
            public float NextLook;
            public bool Logged;
            public Target(string what) { What = what; }
        }

        static readonly Target Player = new("player screen"), NonPlayer = new("staff screen");

        /// FM's panel manager, read fresh each time (a MonoBehaviour singleton; null when not up).
        static PanelManager Manager()
        {
            try
            {
                if (!ManualSingleton<PanelManager>.Exists()) return null;
                var pm = ManualSingleton<PanelManager>.Instance;
                return pm == null ? null : pm;
            }
            catch (Exception e) { Log.ErrOnce("panel manager", e); return null; }
        }

        /// The panel and its parameter name, from FM's own person-click handler.
        static bool FindPanel(Target t, out string why)
        {
            why = null;
            if (!(t.Ref is null) && !string.IsNullOrEmpty(t.Param)) return true;
            float now = Time.realtimeSinceStartup;
            if (now < t.NextLook) { why = $"FM's {t.What} not found"; return false; }
            t.NextLook = now + 10f;
            try
            {
                var all = Resources.FindObjectsOfTypeAll(Il2CppType.Of<FM.UI.EmbeddedDataHandler>());
                for (int i = 0; all != null && i < all.Length; i++)
                {
                    var h = all[i]?.TryCast<FM.UI.EmbeddedDataHandler>()?.m_personReferenceClickedHandler;
                    if (h is null) continue;
                    var r = ReferenceEquals(t, NonPlayer) ? h.m_nonPlayerPanelRef : h.m_playerPanelRef;
                    var param = ReferenceEquals(t, NonPlayer) ? h.m_nonPlayerParamName : h.m_playerParamName;
                    bool ok = false;
                    try { ok = !(r is null) && r.RuntimeKeyIsValid(); } catch { }
                    if (!ok || string.IsNullOrEmpty(param)) continue;
                    t.Ref = r;
                    t.Param = param;
                    break;
                }
                if (!t.Logged || t.Ref is null)
                {
                    t.Logged = true;
                    Log.W($"profile opener: {t.What} {(t.Ref is null ? "NOT found" : "found")}, parameter '{t.Param}'");
                }
                if (t.Ref is null) { why = $"FM's {t.What} not found"; return false; }
                return true;
            }
            catch (Exception e)
            {
                Log.Err("profile opener lookup", e);
                t.Ref = null;
                why = "lookup failed";
                return false;
            }
        }

        /// Asks FM to open the player panel (staff: false) or the staff panel (staff: true) for this
        /// person reference, whose report type the caller confirmed. True when FM took the request
        /// (the panel itself loads a moment later).
        public static bool TryOpen(TypedValue person, string label, out string why) => TryOpen(person, label, false, out why);

        public static bool TryOpen(TypedValue person, string label, bool staff, out string why)
        {
            why = null;
            if (person is null) { why = "no person reference"; return false; }
            if (!SceneAllowsOpen()) { why = "not during a match or draft"; return false; }
            var pm = Manager();
            if (pm is null) { why = "FM's panel manager not found"; return false; }
            var t = staff ? NonPlayer : Player;
            if (!FindPanel(t, out why)) return false;
            try
            {
                bool before = pm.IsOpenOrOpening(t.Ref);
                var value = TypedValue.CreateCopyFrom(person);   // FM hands each request a fresh value
                pm.Open(t.Ref, t.Param, value, null, null, RebindMethod.None);
                bool after = pm.IsOpenOrOpening(t.Ref);
                Log.W($"profile opener: asked FM to open the profile of {label} ({t.What} open before {before}, after {after})");
                if (!after) { why = "FM didn't take the request"; return false; }
                return true;
            }
            catch (Exception e)
            {
                Log.Err("profile opener", e);
                why = e.GetType().Name;
                return false;
            }
        }

        /// False during a match or fantasy draft (FM uses other player screens there and opens no
        /// staff screen during a match) or when unknown.
        public static bool SceneAllowsOpen()
        {
            try { return !FM.UI.FMUtilities.IsMatchScene() && !FM.UI.FMUtilities.IsFantasyDraftScene(); }
            catch (Exception e) { Log.ErrOnce("scene check", e); return false; }
        }

        /// Puts text on the Windows clipboard.
        public static bool Copy(string text)
        {
            try { GUIUtility.systemCopyBuffer = text ?? ""; return true; }
            catch (Exception e) { Log.ErrOnce("clipboard", e); return false; }
        }
    }
}
