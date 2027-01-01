using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace FM27CAPA
{
    /// NFHub's NOTE tab (1.0.1; the user: "a note tab, inside you can type anything you want and it's saved across the saves you
    /// have, next to the list tab"). One free text for every save, kept in note.txt (NoteText.cs, SavedStore.cs).
    ///
    /// An overlay over the list or the page, as Compare (HubCompare.cs), not a mode: it has no filters, sort or tabs. Whatever
    /// closes Compare closes it (CloseCompare calls CloseNote). It saves by itself: a second after the last key (30 s at most
    /// while typing goes on), and at once when it closes.
    static partial class Hub
    {
        static bool _noteOpen;
        static VisualElement _notePanel;
        static TextField _noteBox;
        static Label _noteState;
        static Button _modeNote;
        static NoteFile _noteFile;        // note.txt in memory (the source of truth)
        static bool _noteCaret;           // the caret was in the box at the last look
        static string _noteAtFocus;       // the box's text when the caret went in
        static int _noteTypeFrame = -100; // the last frame the caret was in the box
        static int _noteLogs;

        public static bool NoteOpen => _noteOpen;

        static void NoteLog(string s) { if (_noteLogs++ < 60) Log.W("NFHub note: " + s); }   // (never its text)

        static NoteFile Note() => _noteFile ??= NoteFile.Read(SavedStore.Load(SavedStore.Notes)?.Doc);

        // ------------------------------------------------------------ open / close

        static void ToggleNote()
        {
            try { if (_noteOpen) CloseNote("top bar"); else OpenNote(); }
            catch (Exception e) { Log.Err("NFHub note", e); }
        }

        static void OpenNote()
        {
            if (_notePanel is null) return;
            CloseCompare("note");
            if (FilterPanelOpen) DoneFilterPanel();
            _noteCaret = false;
            _noteAtFocus = null;
            _noteTypeFrame = -100;
            string t = Note().Text;
            // a longer note (the file changed by hand) is shown whole, never cut
            _noteBox.maxLength = Math.Max(NoteFile.Max, t.Length);
            if ((_noteBox.value ?? "") != t) _noteBox.value = t;
            _noteBox.isReadOnly = !SavedStore.CanStillWrite(SavedStore.Notes);   // nothing typed that can't be kept
            _noteOpen = true;
            _notePanel.style.display = Shown(true);
            _notePanel.BringToFront();
            PaintModes();
            PaintNoteState();
            NoteLog($"opened ({t.Length:N0} characters)");
        }

        /// NOTE again, Back, Esc, a mode, a tab, FILTERS, Compare, a page, NFHub's close. Never throws (it runs inside others).
        static void CloseNote(string why)
        {
            if (!_noteOpen) return;
            try { TakeNote(); } catch (Exception e) { Log.ErrOnce("NFHub note close", e); }
            _noteOpen = false;
            try
            {
                if (SavedStore.Pending(SavedStore.Notes)) SavedStore.FlushNow(SavedStore.Notes);
                _noteBox?.Blur();
                if (!(_notePanel is null)) _notePanel.style.display = Shown(false);
                PaintModes();
                NoteLog("closed - " + why);
            }
            catch (Exception e) { Log.ErrOnce("NFHub note close", e); }
        }

        // ------------------------------------------------------------ typing and saving

        /// UpdateTyping, first thing every frame: the box has the focus (FM's shortcuts pause), and where the caret is.
        static bool NoteHasFocus()
        {
            if (!_noteOpen) return false;
            if (CaretIn(_noteBox)) _noteTypeFrame = Time.frameCount;
            return HasFocus(_noteBox);
        }

        /// The box's text into the note (NoteRule.Look), and a save on its way when it changed.
        static void TakeNote()
        {
            if (_noteBox is null) return;
            string box = NoteFile.Clean(_noteBox.value);
            bool caret = CaretIn(_noteBox);
            if (caret && !_noteCaret) _noteAtFocus = box;
            _noteCaret = caret;
            var n = Note();
            string now = NoteRule.Look(n.Text, box, caret, _noteAtFocus, out bool putBack);
            if (putBack) { _noteBox.value = n.Text; NoteLog("the text box put its old text back - the note stays as typed"); }
            if (now == n.Text) return;
            n.Text = now;
            SavedStore.MarkDirty(SavedStore.Notes, () => SavedText.Write(Note().ToDoc()), 1f, Time.realtimeSinceStartup);
        }

        /// Hub.Tick, every frame while NFHub is open.
        static void NoteTick()
        {
            if (!_noteOpen) return;
            try { TakeNote(); PaintNoteState(); }
            catch (Exception e) { Log.ErrOnce("NFHub note", e); }
        }

        /// This frame's Esc, when the caret is in the box or was up to 2 frames ago (EscLeftNameBox's rule): it only leaves the
        /// box, what was typed stays. The next Esc closes NOTE.
        static bool EscLeftNote()
        {
            if (!_noteOpen || _noteBox is null) return false;
            int ago = Time.frameCount - _noteTypeFrame;
            if (ago < 0 || ago > 2) return false;
            _noteTypeFrame = -100;
            try { TakeNote(); _noteBox.Blur(); }
            catch (Exception e) { Log.ErrOnce("NFHub note Esc", e); }
            return true;
        }

        // ------------------------------------------------------------ the screen

        static void PaintNoteState()
        {
            if (_noteState is null) return;
            string bad = SavedStore.Note(SavedStore.Notes);
            int n = Note().Text.Length;
            string t = Th.G(bad ?? $"{n:N0} of {Math.Max(NoteFile.Max, n):N0} characters   ·   " + (SavedStore.Pending(SavedStore.Notes) ? "saving…" : n == 0 ? "empty" : "saved"));
            if (_noteState.text == t) return;
            _noteState.text = t;
            _noteState.style.color = new StyleColor(bad != null ? Th.Hex("#F0A04B") : Dim);
        }

        /// Hub.Open's first build. A text box this FM can't make takes only NOTE away, never NFHub's opening.
        static void AddNote(VisualElement content)
        {
            try { _notePanel = BuildNote(); content.Add(_notePanel); }
            catch (Exception e)
            {
                _notePanel = null;
                _noteBox = null;
                if (!(_modeNote is null)) _modeNote.style.display = Shown(false);
                Log.Err("NFHub note (the NOTE tab is off)", e);
            }
        }

        static VisualElement BuildNote()
        {
            var p = new VisualElement { name = "nfhub-note" };
            Ui.Absolute(p, 0f, 0f, 0f, 0f);
            Ui.Column(p);
            if (Th.Skin) Th.Sheet(p);
            else Ui.Box(p, Th.Hex("#10151C", 0.995f), 8f, Th.Hex("#F5C542", 0.35f), 1f);
            Ui.Pad(p, 16f, 14f);
            p.style.display = Shown(false);

            var bar = new VisualElement();
            Ui.Row(bar);
            bar.style.flexShrink = new StyleFloat(0f);
            Ui.Margin(bar, 0f, 0f, 0f, 10f);
            bar.Add(Btn("‹  Back", () => CloseNote("Back"), -1f, 14f));
            var title = Th.Text("NOTE", 14f, Gold, true);
            Ui.Margin(title, 12f, 0f, 0f, 0f);
            bar.Add(title);
            var hint = Th.Text("Type anything  ·  the same note in all your saves  ·  it saves by itself", 12f, Dim);
            Ui.Margin(hint, 14f, 0f, 0f, 0f);
            bar.Add(hint);
            _noteState = Th.Text("", 12f, Dim);
            Ui.Margin(_noteState, 24f, 0f, 0f, 0f);
            bar.Add(_noteState);
            p.Add(bar);

            var f = new TextField { name = "nfhub-note-box" };
            f.multiline = true;
            f.maxLength = NoteFile.Max;
            // a click puts the caret there: Unity selects all the text on the first one, and the next key would replace the note
            f.selectAllOnFocus = false;
            f.selectAllOnMouseUp = false;
            f.verticalScrollerVisibility = ScrollerVisibility.Auto;
            f.style.flexGrow = new StyleFloat(1f);
            f.style.flexShrink = new StyleFloat(1f);
            f.style.minHeight = new StyleLength(0f);
            f.style.fontSize = new StyleLength(15f);
            f.style.color = new StyleColor(Txt);
            f.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.PreWrap);
            Ui.Margin(f, 0f, 0f, 0f, 0f);
            StyleInput(f);
            _noteBox = f;
            p.Add(f);
            try
            {
                var input = Ui.Q(f, null, "unity-text-input") ?? Ui.Q(f, "unity-text-input", null);
                if (!(input is null))
                {
                    input.style.flexGrow = new StyleFloat(1f);
                    input.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.PreWrap);
                    input.style.unityTextAlign = new StyleEnum<TextAnchor>(TextAnchor.UpperLeft);
                    Ui.Pad(input, 12f, 10f);
                }
                var sv = UQueryExtensions.Query<ScrollView>(f, null, (string)null).First();
                if (!(sv is null)) Th.Scroll(sv);   // Skin: FM's thin scroll bar
            }
            catch (Exception e) { Log.ErrOnce("NFHub note box look", e); }
            return p;
        }
    }
}
