using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace FM27CAPA
{
    // 1.0.1, the user's own note (the NOTE tab). This file is the text side only, as ListText.cs: note.txt's format. No Unity,
    // FM or BepInEx code in here on purpose (the offline harness compiles this very file). SavedStore.cs does the disk,
    // HubNote.cs the screen.
    //
    // note.txt: "NFHUB NOTE 1", written-by=, then one block (none while the note is empty):
    //   [note]
    //   text=...      (SavedText.Esc, a line break is %0A; a long note takes several lines, put together as they stand)
    //   [end]
    // One note for every save: no career in it. What this NFHub doesn't know is written back (T5).
    sealed class NoteFile
    {
        /// Characters the box takes: one text element draws about 16,000 at most.
        public const int Max = 10000;
        /// Characters a text= line takes: the longest escape is 9 for one (a line separator), so a line stays under SavedText.MaxLine.
        public const int Chunk = 800;

        public string Text = "";
        readonly List<SavedEntry> _headerExtra = new List<SavedEntry>(), _extra = new List<SavedEntry>();
        readonly List<SavedBlock> _extraBlocks = new List<SavedBlock>(), _otherBlocks = new List<SavedBlock>();

        /// The note of a read file (doc null: empty). A second [note] block (put in by hand) goes under the first: no text is lost.
        public static NoteFile Read(SavedDoc doc)
        {
            var f = new NoteFile();
            if (doc == null) return f;
            foreach (var e in doc.Keys) if (e.Key != "written-by") f._headerExtra.Add(e);
            foreach (var b in doc.Blocks)
            {
                if (b.Kind != "note") { f._otherBlocks.Add(b); continue; }
                string t = Clean(string.Concat(b.All("text")));
                f.Text = f.Text.Length == 0 ? t : t.Length == 0 ? f.Text : f.Text + "\n" + t;
                f._extra.AddRange(b.Keys.Where(e => e.Key != "text"));
                f._extraBlocks.AddRange(b.Children);
            }
            return f;
        }

        /// Line breaks as the text box has them.
        public static string Clean(string s) => (s ?? "").Replace("\r\n", "\n").Replace('\r', '\n');

        public SavedDoc ToDoc()
        {
            var d = new SavedDoc(SavedText.NoteHeader);
            d.Keys.AddRange(_headerExtra);
            if (Text.Length > 0 || _extra.Count > 0 || _extraBlocks.Count > 0)
            {
                var b = new SavedBlock("note");
                foreach (var part in Parts(Text)) b.Add("text", part);
                foreach (var e in _extra) if (b.Keys.Count < SavedText.MaxKeys) b.Keys.Add(e);
                b.Children.AddRange(_extraBlocks);
                d.Blocks.Add(b);
            }
            d.Blocks.AddRange(_otherBlocks);
            return d;
        }

        /// The text in pieces of up to Chunk characters, never cut inside a surrogate pair (an emoji).
        static IEnumerable<string> Parts(string s)
        {
            for (int at = 0; at < s.Length;)
            {
                int n = Math.Min(Chunk, s.Length - at);
                if (at + n < s.Length && char.IsHighSurrogate(s[at + n - 1]) && char.IsLowSurrogate(s[at + n])) n--;
                yield return s.Substring(at, n);
                at += n;
            }
        }
    }

    static class NoteRule
    {
        /// What the note is after a look at the box. Pure.
        ///   note: the note as NFHub has it; box: the box's text now; caret: the caret is in the box;
        ///   atFocus: the box's text when the caret went in.
        /// While typing, and for what was typed right before the caret left, the box is right. But on Esc Unity's TextField puts
        /// back the text it had when the caret went in, which would throw away everything typed since: that exact text, with the
        /// caret gone, isn't the user's (putBack: the note goes into the box again).
        public static string Look(string note, string box, bool caret, string atFocus, out bool putBack)
        {
            putBack = false;
            if (box == note || caret) return box;
            putBack = atFocus != null && box == atFocus;
            return putBack ? note : box;
        }
    }
}
