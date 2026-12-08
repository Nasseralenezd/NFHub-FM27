using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace FM27CAPA
{
    /// NFHub's side of the updater (0.10.9, Updater.cs): the refresh button in the top bar (the user: "add refresh icon
    /// inside the nfhub for check if there is new update") and the line under the match count that says what it found
    /// ("NFHub 0.10.10 downloaded - restart the game to install it").
    static partial class Hub
    {
        static Label _updateNote;
        static string _updateShown;

        /// Skin: a square with FM's own refresh icon; Classic (or no icon painted): "Check update".
        static Button BuildUpdateButton()
        {
            var b = Btn("Check update", () => { Updater.CheckNow(); UpdateNoteTick(); }, -1f, 11f);
            Th.IconButton(b, "ui-concepts-refresh_small");
            Ui.Margin(b, 16f, 0f, 0f, 0f);
            return b;
        }

        static Label BuildUpdateNote()
        {
            _updateNote = Th.Text("", 12f, Gold, true);
            _updateNote.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
            _updateShown = null;
            return _updateNote;
        }

        /// From Hub.Tick: the updater's latest word (written by its thread) into the top bar.
        static void UpdateNoteTick()
        {
            if (_updateNote is null) return;
            string m = Updater.Message ?? "";
            if (m == _updateShown) return;
            _updateShown = m;
            _updateNote.text = Th.G(m.Length == 0 ? "" : "Update: " + m);
            _updateNote.style.display = new StyleEnum<DisplayStyle>(m.Length == 0 ? DisplayStyle.None : DisplayStyle.Flex);
        }
    }
}
