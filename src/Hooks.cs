using System;
using FM.GamePlugin;
using HarmonyLib;
using SI.Bindable;
using SI.Bindable.Reference.Core;
using SI.Interop;

namespace FM27CAPA
{
    /// Typing in NFHub's text boxes must not trigger FM's keyboard shortcuts ("H" opened FMPedia, 0.9.1).
    /// The main fix is Hub.UpdateTyping (FM's exclusive input, as FM's own edit boxes do). This covers FM's other
    /// route: its input dispatcher (FMNavigationManager.InvokeInputExecutedDelegate, with an inlined
    /// AreNonNavigationalInputsBlocked) skips actions while FMNavigationManager.IsEditingText() is true. That checks
    /// FocusSubsystem.CurrentFocus's focused element, and FM's focus subsystem doesn't know NFHub's overlay, so it is
    /// false for NFHub's boxes. The postfix makes it true while one of them has the focus (Hub.Typing).
    [HarmonyPatch]
    static class TypingHooks
    {
        [HarmonyPatch(typeof(FM.UI.FMNavigationManager), nameof(FM.UI.FMNavigationManager.IsEditingText))]
        [HarmonyPostfix]
        static void IsEditingTextPost(ref bool __result)
        {
            if (!__result && Hub.Typing) __result = true;   // a plain static read: can't throw inside FM's input code
        }
    }

    /// Diagnostics only (config: Diagnostics.LogChannels): every property request the UI makes.
    [HarmonyPatch]
    static class DiagHooks
    {
        [HarmonyPatch(typeof(GameInteropSubsystem), nameof(GameInteropSubsystem.OpenChannel))]
        [HarmonyPostfix]
        static void OpenChannelPost(InteropReference reference, PropertyID identifier, Bindings.Key key)
        {
            try { Diag.OnOpen(reference, identifier, key); }
            catch (Exception e) { Log.ErrOnce("OnOpen", e); }
        }
    }
}
