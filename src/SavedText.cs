using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace FM27CAPA
{
    // 0.10.28, saved files: NFHub's own presets and the tabs that come back after an FM restart (presets.txt, tabs.txt in
    // <plugin>\nfhub). This file is the text side only: the format, the value checks, the club / league / nation and
    // person matching, and the per-save tab sets. No Unity, FM binding, BepInEx or game types in here on purpose: the
    // offline harness (scratchpad savedtest) compiles this very file. SavedStore.cs does the disk, HubSaved.cs the game side.
    //
    // The format (T3): UTF-8 without BOM, '\n' ('\r\n' read too). A header line "NFHUB PRESETS 1" / "NFHUB TABS 1", then
    // key=value lines (written-by=...), then blocks: "[preset]" ... "[end]", nested ("[tabset]" > "[tab]" > "[filters
    // players]"), one explicit [end] per block. Repeated keys carry lists. Free text goes through Esc. A key or block
    // this NFHub doesn't know is kept as read and written back byte for byte (T5), so an older NFHub after a rollback
    // never erases a newer one's fields.

    /// One line of a saved file: "key=value" (Key lower-case, Raw the value as it stands in the file, still escaped) or a
    /// comment ("# ...": Key null, Raw the whole line). Line keeps the line exactly as read, so a line is written back byte
    /// for byte; entries made in code have none.
    sealed class SavedEntry
    {
        public readonly string Key, Raw, Line;
        public SavedEntry(string key, string raw, string line = null) { Key = key; Raw = raw ?? ""; Line = line; }
        /// The value unescaped (a hand-edited value may carry spaces around it: they don't count).
        public string Value => SavedText.Unesc(Raw.Trim());
        public bool Comment => Key == null;
        /// The line as it is written.
        public string Text => Line ?? (Key == null ? Raw : Key + "=" + Raw);
    }

    /// One "[kind]" ... "[end]" block: its lines in file order and its blocks.
    sealed class SavedBlock
    {
        /// "preset", "tab", "tabset", "filters players"... (lower-case, single spaces).
        public readonly string Kind;
        public readonly List<SavedEntry> Keys = new List<SavedEntry>();
        public readonly List<SavedBlock> Children = new List<SavedBlock>();
        /// The "[...]" line as read (written back byte for byte); null when made in code.
        internal string Head;
        public SavedBlock(string kind) { Kind = kind; }

        /// The first value of the key (unescaped), or null.
        public string Get(string key)
        {
            foreach (var e in Keys) if (e.Key == key) return e.Value;
            return null;
        }

        /// The first value of the key as it stands in the file (escaped; places and people split it first), or null.
        public string GetRaw(string key)
        {
            foreach (var e in Keys) if (e.Key == key) return e.Raw.Trim();
            return null;
        }

        public IEnumerable<string> All(string key) => Keys.Where(e => e.Key == key).Select(e => e.Value);

        public SavedBlock Add(string key, string value) { Keys.Add(new SavedEntry(key, SavedText.Esc(value))); return this; }
        public SavedBlock Add(string key, int value) => AddRaw(key, value.ToString(CultureInfo.InvariantCulture));
        public SavedBlock Add(string key, bool value) => AddRaw(key, value ? "1" : "0");
        /// A value already in file form (FormatPlace / FormatPerson: their parts escaped one by one).
        public SavedBlock AddRaw(string key, string raw) { Keys.Add(new SavedEntry(key, raw)); return this; }

        /// Every line of this key goes; one with the new value takes the first one's place (the end when there was none).
        public void Set(string key, string value)
        {
            int at = Keys.FindIndex(e => e.Key == key);
            Keys.RemoveAll(e => e.Key == key);
            var n = new SavedEntry(key, SavedText.Esc(value));
            if (at < 0 || at > Keys.Count) Keys.Add(n); else Keys.Insert(at, n);
        }

        public SavedBlock Child(string kind) => Children.FirstOrDefault(c => c.Kind == kind);
        public SavedBlock AddChild(SavedBlock b) { Children.Add(b); return b; }

        /// The lines a reader doesn't know (comments too), to write back unchanged after its own (T5).
        public List<SavedEntry> Unknown(ICollection<string> known) => Keys.Where(e => e.Key == null || !known.Contains(e.Key)).ToList();
    }

    /// A whole saved file.
    sealed class SavedDoc
    {
        /// "NFHUB PRESETS" / "NFHUB TABS".
        public string Header;
        /// The format number of the header line (SavedText.Format; a higher one = a newer NFHub's file: never written).
        public int Version = SavedText.Format;
        /// The lines between the header and the first block (written-by=, next=...).
        public readonly List<SavedEntry> Keys = new List<SavedEntry>();
        public readonly List<SavedBlock> Blocks = new List<SavedBlock>();
        /// Blocks (and loose lines) left out while reading: SavedStore keeps a .bad copy before the first rewrite (T8).
        public int BadBlocks;
        public string WrittenBy => Keys.FirstOrDefault(e => e.Key == "written-by")?.Value;
        public SavedDoc(string header) { Header = header; }
    }

    /// A club, league or nation pick by name, not only by id (T10): the id is the save's database index, and another save
    /// gives the same club another id (Leeds United 394 in one career, 426 in another; design 1.1). Kind "nation" |
    /// "club" | "league"; Code: the nation's 3-letter code (a club / league: its country's); Short: the club's / league's
    /// short name ("" for a nation). Found again by SavedText.ResolvePlace.
    sealed class PlaceRef
    {
        public string Kind;
        public int Id = -1;
        public string Code = "", Short = "", Name = "";
        public PlaceRef Copy() => new PlaceRef { Kind = Kind, Id = Id, Code = Code, Short = Short, Name = Name };
        /// For logs and notes: its name, else its short name, else "#id".
        public string Label => !string.IsNullOrEmpty(Name) ? Name : !string.IsNullOrEmpty(Short) ? Short : "#" + Id.ToString(CultureInfo.InvariantCulture);
    }

    /// A person by unique id + fingerprint (T13), never by name and never by Index alone: Index is per save, and FM's
    /// newgen uids (2,002,000,000+) belong to other people in other careers. Hash = SavedText.PersonHash (null when he has
    /// no first or last name: then birth date + newgen flag decide). IndexHint: his Index when saved, a hint only.
    sealed class PersonRef
    {
        public int Uid;
        public uint? Hash;
        public int DobYear, DobDay;
        public bool Newgen, Staff;
        public int IndexHint = -1;
        public PersonRef Copy() => new PersonRef { Uid = Uid, Hash = Hash, DobYear = DobYear, DobDay = DobDay, Newgen = Newgen, Staff = Staff, IndexHint = IndexHint };
    }

    /// Every Hub.Filters field as plain values (HubSaved.ToRec / FromRec map them): enums, positions, attributes and roles by
    /// NAME, so a reorder in a later NFHub or FM can't shift them. Kind: "players" | "staff" | "club" | "list" (which mode's
    /// filters; a preset is "players" or "staff"). Like / LikePos: the Similar players target, tabs only.
    sealed class FilterRec
    {
        public string Kind = "players";
        public string Name = "";
        public int AgeMin = 14, AgeMax = 45, CaMin = 1, CaMax = 200, PaMin = 1, PaMax = 200, GrowthMin;
        public List<PlaceRef> Places = new List<PlaceRef>();   // nations, clubs, leagues
        public bool FreeAgents, LoanListed, TransferListed, Newgens, TooGood, JobMatch = true;
        public bool Intake;   // 0.10.28: New youth, the intake radar (the rule only: "intake=1"; yes / true read too)
        public int Loans, RolePhase = -1, RoleBit, RoleMin, ChangeDir, ChangeMin = 1, PosMin = 15, Foot, UnderMin, ContractMonths, TrainMinHalves;
        public string RoleName, StaffRole = "Any", Train = "None";
        public List<string> Pers = new List<string>(), Pos = new List<string>();
        public string[] AttrKey = new string[SavedText.AttrSlots], StaffAttrKey = new string[SavedText.AttrSlots];
        public int[] AttrMin = new int[SavedText.AttrSlots], StaffAttrMin = new int[SavedText.AttrSlots];
        public bool[] AttrPa = new bool[SavedText.AttrSlots];   // 1.0.1: that minimum counts at the player's PA
        public PersonRef Like;
        public int LikePos = -1;   // a Positions index
        /// Lines of the filters block this NFHub doesn't know: written back unchanged (T5).
        public List<SavedEntry> Extra = new List<SavedEntry>();

        /// The kind's defaults (staff: ages up to 90, as Hub's _staffF; the others 45).
        public static FilterRec For(string kind) => new FilterRec { Kind = kind, AgeMax = SavedText.AgeTop(kind) };
    }

    /// The names the value checks accept (T20), filled from the game's own tables (Hub.SavedWords) or, in the harness, from
    /// their source text: SavedText can't see MemReader, Staff, Personality, RoleData or Hub. Exact names only (any case
    /// on read, written in the table's spelling), so all-digit text never passes as an enum.
    sealed class SavedVocab
    {
        public string[] Positions = Array.Empty<string>();     // MemReader.PosNames (the index = Filters.Pos slot)
        public string[] PlayerAttrs = Array.Empty<string>();   // MemReader.AttrOrder + Personality.Names (a player attribute slot)
        public string[] StaffAttrs = Array.Empty<string>();    // Staff.Attrs keys
        public string[] PersLabels = Array.Empty<string>();    // FILTERS' personality labels (Hub.PersGroups)
        public string[] StaffRoles = Array.Empty<string>();    // Staff.Role names
        public string[] Trains = Array.Empty<string>();        // Staff.Train names ("None" included)
        public string[] Sorts = Array.Empty<string>();         // Hub.SortKey names
        public (int bit, string name)[] RolesIp = Array.Empty<(int, string)>(), RolesOop = Array.Empty<(int, string)>();   // RoleData

        /// The table's spelling of v (any case), or null.
        public static string Find(string[] names, string v)
        {
            if (names == null || string.IsNullOrEmpty(v)) return null;
            foreach (var n in names) if (string.Equals(n, v, StringComparison.Ordinal)) return n;
            foreach (var n in names) if (string.Equals(n, v, StringComparison.OrdinalIgnoreCase)) return n;
            return null;
        }

        public int PosIndex(string name)
        {
            var n = Find(Positions, name);
            return n == null ? -1 : Array.IndexOf(Positions, n);
        }

        /// The role's name in this FM's tables ("" = known bit without a name), or null when the bit isn't a role of that phase.
        public string RoleName(int phase, int bit)
        {
            var t = phase == 0 ? RolesIp : phase == 1 ? RolesOop : null;
            if (t == null) return null;
            foreach (var (b, n) in t) if (b == bit) return n ?? "";
            return null;
        }
    }

    static class SavedText
    {
        public const string PresetsHeader = "NFHUB PRESETS", TabsHeader = "NFHUB TABS", ListHeader = "NFHUB LIST", NoteHeader = "NFHUB NOTE";   // 1.0.1: list.txt (ListText.cs), note.txt (NoteText.cs)
        /// The format number this NFHub writes and fully understands (T4: it goes up only when an existing key changes
        /// meaning; new keys never bump it).
        public const int Format = 1;
        public const int AttrSlots = 6;
        /// T9 caps: a longer line, more lines in one block or deeper blocks make the block damaged (a hand-edited or
        /// foreign file can't stall FM). Repeated keys carry lists (39 personality labels alone), hence 256 lines, not 64.
        public const int MaxLine = 8192, MaxKeys = 256, MaxDepth = 4;
        /// Free-text caps: the name filter and FIND 60 characters, a preset's name 24 (fits FILTERS' cells and the tab cut).
        public const int NameMax = 60, FindMax = 60, PresetNameMax = 24;
        /// Per-save tab sets (D1 = b): 8 tabs a set (MaxTabs), 40 career sets plus the shared one.
        public const int MaxTabsPerSet = 8, MaxCareerSets = 40;

        /// The NFHub version stamped as written-by= (Plugin.Load sets Plugin.VERSION; this file can't see Plugin).
        public static string WrittenBy;

        static SavedVocab _vocab;
        /// Plugin.Load: where the names come from (Hub.SavedWords), asked on the first read: Hub's tables are built then.
        public static Func<SavedVocab> VocabSource;
        public static SavedVocab Vocab
        {
            get
            {
                if (_vocab == null && VocabSource != null) _vocab = VocabSource();
                return _vocab;
            }
            set => _vocab = value;
        }

        // ------------------------------------------------------------ parse / write

        /// The file as blocks, or null with damage = "bad header" (no "<header> <n>" first line) or "no block could be read"
        /// (block lines, none of them good). A block with a broken line, a stray [end], too many lines or no [end] before the
        /// file ends is left out and counted in BadBlocks (T8: the good ones are kept). Never throws on any text.
        public static SavedDoc Parse(string text, string header, out string damage)
        {
            damage = null;
            if (text == null) { damage = "bad header"; return null; }
            if (text.Length > 0 && text[0] == '\uFEFF') text = text.Substring(1);   // Notepad's BOM
            var doc = new SavedDoc(header);
            var stack = new List<SavedBlock>();
            bool headSeen = false, topBad = false;
            int heads = 0, pos = 0;
            while (pos <= text.Length)
            {
                int nl = text.IndexOf('\n', pos);
                int end = nl < 0 ? text.Length : nl;
                int len = end - pos;
                if (len > 0 && text[end - 1] == '\r') len--;
                bool tooLong = len > MaxLine;
                string line = tooLong ? null : text.Substring(pos, len);
                pos = end + 1;
                if (!headSeen)
                {
                    if (tooLong) { damage = "bad header"; return null; }
                    string h = line.Trim();
                    if (h.Length == 0) { if (nl < 0) break; continue; }
                    if (!HeaderOk(h, header, out int ver)) { damage = "bad header"; return null; }
                    doc.Version = ver;
                    headSeen = true;
                    if (nl < 0) break;
                    continue;
                }
                if (tooLong) Bad();
                else
                {
                    string t = line.Trim();
                    if (t.Length == 0) { }
                    else if (t[0] == '#') Put(new SavedEntry(null, line, line));
                    else if (t[0] == '[' && t[t.Length - 1] == ']')
                    {
                        string kind = NormKind(t.Substring(1, t.Length - 2));
                        if (kind == "end")
                        {
                            if (stack.Count == 0) doc.BadBlocks++;   // a stray [end]
                            else
                            {
                                var b = stack[stack.Count - 1];
                                stack.RemoveAt(stack.Count - 1);
                                if (stack.Count == 0)
                                {
                                    if (topBad) doc.BadBlocks++;
                                    else doc.Blocks.Add(b);
                                    topBad = false;
                                }
                            }
                        }
                        else
                        {
                            var nb = new SavedBlock(kind) { Head = line };
                            heads++;
                            if (stack.Count == 0) topBad = false;
                            else stack[stack.Count - 1].Children.Add(nb);
                            if (!KindOk(kind) || stack.Count >= MaxDepth) topBad = true;
                            stack.Add(nb);
                        }
                    }
                    else
                    {
                        int eq = line.IndexOf('=');
                        string key = eq > 0 ? AsciiLower(line.Substring(0, eq).Trim()) : null;
                        if (key != null && KeyOk(key)) Put(new SavedEntry(key, line.Substring(eq + 1), line));
                        else Bad();
                    }
                }
                if (nl < 0) break;
            }
            if (!headSeen) { damage = "bad header"; return null; }
            if (stack.Count > 0) doc.BadBlocks++;   // the file ended inside a block (cut off): left out
            if (heads > 0 && doc.Blocks.Count == 0 && doc.BadBlocks > 0) { damage = "no block could be read"; return null; }
            return doc;

            void Bad()
            {
                if (stack.Count > 0) topBad = true;
                else doc.BadBlocks++;
            }

            void Put(SavedEntry e)
            {
                if (stack.Count == 0) { if (doc.Keys.Count < MaxKeys) doc.Keys.Add(e); else doc.BadBlocks++; return; }
                var b = stack[stack.Count - 1];
                if (b.Keys.Count >= MaxKeys) { topBad = true; return; }
                b.Keys.Add(e);
            }
        }

        static bool HeaderOk(string line, string header, out int version)
        {
            version = 0;
            if (header == null || !line.StartsWith(header + " ", StringComparison.Ordinal)) return false;
            return ParseInt(line.Substring(header.Length + 1), out version) && version >= 1;
        }

        static string NormKind(string s)
        {
            var parts = s.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            return AsciiLower(string.Join(" ", parts));
        }

        static bool KindOk(string k)
        {
            if (k.Length == 0 || k.Length > 40) return false;
            foreach (char c in k) if (!(c >= 'a' && c <= 'z' || c >= '0' && c <= '9' || c == ' ' || c == '-' || c == '_' || c == '.')) return false;
            return true;
        }

        static bool KeyOk(string k)
        {
            if (k.Length == 0 || k.Length > 40) return false;
            foreach (char c in k) if (!(c >= 'a' && c <= 'z' || c >= '0' && c <= '9' || c == '-' || c == '_' || c == '.')) return false;
            return true;
        }

        /// ASCII letters lower-cased, nothing else touched (never the culture's ToLower: Turkish "I").
        static string AsciiLower(string s)
        {
            if (s == null) return null;
            var a = s.ToCharArray();
            for (int i = 0; i < a.Length; i++) if (a[i] >= 'A' && a[i] <= 'Z') a[i] = (char)(a[i] + 32);
            return new string(a);
        }

        /// The file's text: the header line, the header keys (written-by= stamped with WrittenBy), a blank line before each
        /// top-level block. Lines read from a file are written as read, so Write(Parse(x)) == x for a file NFHub wrote.
        public static string Write(SavedDoc d)
        {
            var sb = new StringBuilder(1024);
            sb.Append(d.Header).Append(' ').Append(Math.Max(1, d.Version).ToString(CultureInfo.InvariantCulture)).Append('\n');
            bool stamped = WrittenBy == null;
            if (!stamped && !d.Keys.Any(e => e.Key == "written-by")) { sb.Append("written-by=").Append(Esc(WrittenBy)).Append('\n'); stamped = true; }
            foreach (var e in d.Keys)
            {
                if (e.Key == "written-by" && WrittenBy != null)
                {
                    if (stamped) continue;   // only one
                    sb.Append(e.Value == WrittenBy ? e.Text : "written-by=" + Esc(WrittenBy)).Append('\n');
                    stamped = true;
                    continue;
                }
                sb.Append(e.Text).Append('\n');
            }
            foreach (var b in d.Blocks)
            {
                sb.Append('\n');
                WriteBlock(sb, b);
            }
            return sb.ToString();
        }

        static void WriteBlock(StringBuilder sb, SavedBlock b)
        {
            sb.Append(b.Head ?? "[" + b.Kind + "]").Append('\n');
            foreach (var e in b.Keys) sb.Append(e.Text).Append('\n');
            foreach (var c in b.Children) WriteBlock(sb, c);
            sb.Append("[end]").Append('\n');
        }

        // ------------------------------------------------------------ escaping and plain values

        /// Free text for a value: '%' '|' ',' '=', control / line-separator characters and white space at either end (a
        /// space: %20) as %XX (UTF-8), a lone surrogate (it has no UTF-8) as U+FFFD. Everything else stays as typed, so a
        /// file stays readable ("Leeds United", "Kadıoğlu"). Unesc also reads Uri.EscapeDataString's form. Never throws.
        public static string Esc(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            int n = s.Length, lead = 0, trail = n;
            // white space at either end (a space, a no-break space ...) is escaped: a value is read trimmed
            while (lead < n && char.IsWhiteSpace(s[lead])) lead++;
            while (trail > lead && char.IsWhiteSpace(s[trail - 1])) trail--;
            var sb = new StringBuilder(n + 8);
            for (int i = 0; i < n; i++)
            {
                char c = s[i];
                if (char.IsHighSurrogate(c) && i + 1 < n && char.IsLowSurrogate(s[i + 1])) { sb.Append(c).Append(s[i + 1]); i++; continue; }
                if (char.IsSurrogate(c)) { sb.Append('\uFFFD'); continue; }
                if (i < lead || i >= trail || c < 0x20 || (c >= 0x7F && c <= 0x9F) || c == '%' || c == '|' || c == ',' || c == '=' || c == '\u2028' || c == '\u2029')
                {
                    foreach (byte b in Encoding.UTF8.GetBytes(c.ToString())) sb.Append('%').Append(((int)b).ToString("X2", CultureInfo.InvariantCulture));
                    continue;
                }
                sb.Append(c);
            }
            return sb.ToString();
        }

        /// Esc back: %XX runs decode as UTF-8 (a broken run gives U+FFFD), a '%' without two hex digits stays as it is.
        public static string Unesc(string s)
        {
            if (string.IsNullOrEmpty(s) || s.IndexOf('%') < 0) return s ?? "";
            var sb = new StringBuilder(s.Length);
            var bytes = new List<byte>();
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] == '%' && i + 2 < s.Length && Hex(s[i + 1]) >= 0 && Hex(s[i + 2]) >= 0)
                {
                    bytes.Add((byte)(Hex(s[i + 1]) * 16 + Hex(s[i + 2])));
                    i += 2;
                    continue;
                }
                Flush();
                sb.Append(s[i]);
            }
            Flush();
            return sb.ToString();

            void Flush()
            {
                if (bytes.Count == 0) return;
                sb.Append(Encoding.UTF8.GetString(bytes.ToArray()));   // invalid UTF-8: U+FFFD, never an exception
                bytes.Clear();
            }
        }

        static int Hex(char c) => c >= '0' && c <= '9' ? c - '0' : c >= 'a' && c <= 'f' ? c - 'a' + 10 : c >= 'A' && c <= 'F' ? c - 'A' + 10 : -1;

        /// Typed text made safe to keep: control and line-separator characters and lone surrogates out, trimmed, at most max
        /// characters (never half a surrogate pair). Null -> "".
        public static string Clean(string s, int max)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (char.IsHighSurrogate(c) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1])) { sb.Append(c).Append(s[i + 1]); i++; continue; }
                if (char.IsSurrogate(c) || c < 0x20 || (c >= 0x7F && c <= 0x9F) || c == '\u2028' || c == '\u2029') continue;
                sb.Append(c);
            }
            string t = sb.ToString().Trim();
            if (t.Length <= max) return t;
            int cut = max;
            if (cut > 0 && char.IsHighSurrogate(t[cut - 1])) cut--;
            return t.Substring(0, cut).TrimEnd();
        }

        /// An int in plain ASCII digits with an optional '-' (no '+', spaces, other digits or culture rules).
        public static bool ParseInt(string s, out int v)
        {
            v = 0;
            if (string.IsNullOrEmpty(s) || s.Length > 11) return false;
            int i = 0;
            bool neg = s[0] == '-';
            if (neg) i = 1;
            if (i >= s.Length) return false;
            long x = 0;
            for (; i < s.Length; i++)
            {
                char c = s[i];
                if (c < '0' || c > '9') return false;
                x = x * 10 + (c - '0');
            }
            if (neg) x = -x;
            if (x < int.MinValue || x > int.MaxValue) return false;
            v = (int)x;
            return true;
        }

        /// 1/0 (true/false, yes/no read too).
        public static bool ParseBool(string s, out bool v)
        {
            v = false;
            switch (AsciiLower((s ?? "").Trim()))
            {
                case "1": case "true": case "yes": v = true; return true;
                case "0": case "false": case "no": return true;
                default: return false;
            }
        }

        static bool AllDigits(string s) => !string.IsNullOrEmpty(s) && s.All(c => (c >= '0' && c <= '9') || c == '-' || c == '+');

        static string I(int v) => v.ToString(CultureInfo.InvariantCulture);

        /// "PA desc" / "Name asc": a sort by its SortKey NAME (Hub.SortKey is implicitly numbered: a number would shift).
        public static string FormatSort(string key, bool desc) => key + (desc ? " desc" : " asc");

        /// A sort= value: a SortKey name the vocabulary knows (in its spelling) and the direction; false = left out.
        public static bool ParseSort(string v, SavedVocab words, out string key, out bool desc)
        {
            key = null;
            desc = true;
            var p = (v ?? "").Trim().Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            if (p.Length < 1 || p.Length > 2) return false;
            key = SavedVocab.Find((words ?? Vocab)?.Sorts, p[0]);
            if (key == null) return false;
            if (p.Length == 2)
            {
                var d = AsciiLower(p[1]);
                if (d == "asc") desc = false;
                else if (d != "desc") { key = null; return false; }
            }
            return true;
        }

        // ------------------------------------------------------------ filters (T16, T20)

        public static readonly string[] FilterKinds = { "players", "staff", "club", "list" };   // "list": 1.0.1 (an older NFHub keeps that block unread)
        static readonly string[] FootWords = { "any", "left", "right", "either" };          // Filters.Foot 0..3
        static readonly string[] LoanWords = { "any", "out", "hide" };                      // Filters.Loans 0..2
        static readonly string[] ChangeWords = { "off", "show", "risers", "fallers" };      // Filters.ChangeDir 0..3
        static readonly int[] ContractSteps = { 0, 6, 12, 18, 24 };                         // FILTERS' contract choices
        static readonly int[] PosMinSteps = { 10, 15, 18 };
        static readonly int[] RoleMinSteps = { 0, 100, 120, 140, 160 };                     // HubRoleSearch.RoleMins
        static readonly int[] TrainHalfSteps = { 0, 6, 7, 8, 9, 10 };

        /// Oldest age on the kind's age stepper: staff 90, players, CLUB and LIST 45 (Hub.AgeTop).
        public static int AgeTop(string kind) => kind == "staff" ? 90 : 45;

        /// "filters players" -> "players" (null when the block isn't a filters block of a known kind).
        public static string FiltersKindOf(SavedBlock b)
        {
            if (b == null || !b.Kind.StartsWith("filters ", StringComparison.Ordinal)) return null;
            string k = b.Kind.Substring(8);
            return Array.IndexOf(FilterKinds, k) >= 0 ? k : null;
        }

        public static SavedBlock NewFiltersBlock(string kind) => new SavedBlock("filters " + kind);

        /// The filters block as a record with the kind's defaults where a key is missing, every value checked (the T20
        /// table): out of range clamped, off-step values snapped to FILTERS' steps, unknown names (positions, attributes,
        /// personality labels, jobs, training categories, roles) and broken values left out - each one said in simple
        /// words in dropped. Then normalised as the UI does (Free agents clears clubs, leagues, listings, Out on loan and Too
        /// good; no role -> bit and minimum 0; CA change off -> by at least 1; no training category -> stars 0). Lines it
        /// doesn't know go to Extra. b null -> the defaults. Never throws on any block.
        public static FilterRec ReadFilters(SavedBlock b, string kind, List<string> dropped, SavedVocab words = null)
        {
            words ??= Vocab ?? new SavedVocab();
            dropped ??= new List<string>();
            if (Array.IndexOf(FilterKinds, kind) < 0) kind = "players";
            var r = FilterRec.For(kind);
            if (b == null) return r;
            int top = AgeTop(kind);
            string roleName = null;
            var atPa = new List<string>();   // 1.0.1: attr-pa's attributes, put on their slots at the end
            int n = 0;
            foreach (var e in b.Keys)
            {
                if (++n > MaxKeys) { dropped.Add("lines after the first " + MaxKeys); break; }
                if (e.Key == null) { r.Extra.Add(e); continue; }
                string v = e.Value;
                switch (e.Key)
                {
                    case "name": r.Name = Clean(v, NameMax); break;
                    case "age": Range(v, 14, top, ref r.AgeMin, ref r.AgeMax, "age"); break;
                    case "ca": Range(v, 1, 200, ref r.CaMin, ref r.CaMax, "CA"); break;
                    case "pa": Range(v, 1, 200, ref r.PaMin, ref r.PaMax, "PA"); break;
                    case "growth": r.GrowthMin = Clamped(v, 0, 100, r.GrowthMin, "growth"); break;
                    case "under": r.UnderMin = Clamped(v, 0, 100, r.UnderMin, "FM underrates"); break;
                    case "contract": r.ContractMonths = Snapped(v, ContractSteps, r.ContractMonths, "contract months"); break;
                    case "pos":
                        foreach (var x in v.Split(','))
                        {
                            var t = x.Trim();
                            if (t.Length == 0) continue;
                            int pi = words.PosIndex(t);
                            if (pi < 0) dropped.Add($"position '{Clean(t, 20)}' (unknown)");
                            else if (!r.Pos.Contains(words.Positions[pi])) r.Pos.Add(words.Positions[pi]);
                        }
                        break;
                    case "attr-pa":   // 1.0.1, by name: an older NFHub keeps the line and may move or remove the slots
                        foreach (var x in v.Split(','))
                        {
                            var t = x.Trim();
                            if (t.Length == 0) continue;
                            var k = SavedVocab.Find(words.PlayerAttrs, t);
                            if (k == null) dropped.Add($"attribute '{Clean(t, 40)}' at PA (unknown)");
                            else atPa.Add(k);
                        }
                        break;
                    case "pos-min": r.PosMin = Snapped(v, PosMinSteps, r.PosMin, "position level"); break;
                    case "foot": r.Foot = Word(v, FootWords, r.Foot, "foot"); break;
                    case "free-agents": r.FreeAgents = Bool(v, r.FreeAgents, "free agents"); break;
                    case "loan-listed": r.LoanListed = Bool(v, r.LoanListed, "listed for loan"); break;
                    case "transfer-listed": r.TransferListed = Bool(v, r.TransferListed, "transfer listed"); break;
                    case "loans": r.Loans = Word(v, LoanWords, r.Loans, "loans"); break;
                    case "newgens": r.Newgens = Bool(v, r.Newgens, "newgens"); break;
                    case "too-good": r.TooGood = Bool(v, r.TooGood, "too good for club"); break;
                    case "intake": r.Intake = Bool(v, r.Intake, "new youth"); break;
                    case "role":
                    {
                        int c = v.IndexOf(':');
                        string ph = c > 0 ? AsciiLower(v.Substring(0, c).Trim()) : "";
                        int phase = ph == "ip" ? 0 : ph == "oop" ? 1 : -1;
                        if (phase < 0 || !ParseInt(v.Substring(c + 1).Trim(), out int bit) || words.RoleName(phase, bit) == null)
                            dropped.Add($"role '{Clean(v, 20)}' (not a role of this FM)");
                        else { r.RolePhase = phase; r.RoleBit = bit; }
                        break;
                    }
                    case "role-name": roleName = Clean(v, 60); break;
                    case "role-min": r.RoleMin = Snapped(v, RoleMinSteps, r.RoleMin, "role minimum"); break;
                    case "change": r.ChangeDir = Word(v, ChangeWords, r.ChangeDir, "CA change"); break;
                    case "change-min": r.ChangeMin = Clamped(v, 1, 50, r.ChangeMin, "CA change minimum"); break;
                    case "pers":
                    {
                        var l = SavedVocab.Find(words.PersLabels, v.Trim());
                        if (l == null) dropped.Add($"personality '{Clean(v, 30)}' (unknown)");
                        else if (!r.Pers.Contains(l)) r.Pers.Add(l);
                        break;
                    }
                    case "job":
                    {
                        var j = SavedVocab.Find(words.StaffRoles, v.Trim());
                        if (j == null) dropped.Add($"job '{Clean(v, 30)}' (unknown)");
                        else r.StaffRole = j;
                        break;
                    }
                    case "job-only": r.JobMatch = Bool(v, r.JobMatch, "job only"); break;
                    case "training":
                    {
                        var t = SavedVocab.Find(words.Trains, v.Trim());
                        if (t == null) dropped.Add($"training category '{Clean(v, 30)}' (unknown)");
                        else r.Train = t;
                        break;
                    }
                    case "training-halves": r.TrainMinHalves = Snapped(v, TrainHalfSteps, r.TrainMinHalves, "training stars"); break;
                    case "nation":
                    case "club":
                    case "league":
                    {
                        var p = ParsePlace(e.Key, e.Raw.Trim());
                        if (p == null) dropped.Add($"{e.Key} '{Clean(v, 40)}' (can't be read)");
                        else if (!r.Places.Any(q => q.Kind == p.Kind && q.Id == p.Id && q.Id >= 0)) r.Places.Add(p);
                        break;
                    }
                    case "like":
                        if (kind == "staff") { dropped.Add("Similar players target (not a staff filter)"); break; }
                        r.Like = ParsePerson(e.Raw.Trim());
                        if (r.Like == null || r.Like.Uid <= 0) { r.Like = null; dropped.Add("Similar players target (can't be read)"); }
                        break;
                    case "like-pos":
                    {
                        int pi = words.PosIndex(v.Trim());
                        if (pi < 0) dropped.Add($"Similar players position '{Clean(v, 20)}' (unknown)");
                        else r.LikePos = pi;
                        break;
                    }
                    default:
                        if (!Attr(e.Key, v)) r.Extra.Add(e);   // a key of a newer NFHub: kept as it is (T5)
                        break;
                }
            }
            // the role's name in the file must still be the bit's name in this FM (bits follow game_plugin.dll, RoleData.cs:3-6;
            // many have no name: then the bit alone)
            if (r.RolePhase >= 0)
            {
                string now = words.RoleName(r.RolePhase, r.RoleBit);
                if (!string.IsNullOrEmpty(roleName) && !string.IsNullOrEmpty(now) && !string.Equals(roleName, now, StringComparison.OrdinalIgnoreCase))
                {
                    dropped.Add($"role '{roleName}' (it is another role in this FM)");
                    r.RolePhase = -1;
                }
                else r.RoleName = string.IsNullOrEmpty(now) ? (string.IsNullOrEmpty(roleName) ? null : roleName) : now;
            }
            for (int j = 0; j < AttrSlots; j++) r.AttrPa[j] = r.AttrKey[j] != null && atPa.Contains(r.AttrKey[j]);   // (one without a slot: gone meanwhile)
            Normalize(r);
            return r;

            bool Attr(string key, string v)
            {
                bool staff = key.StartsWith("staff-attr", StringComparison.Ordinal);
                string pre = staff ? "staff-attr" : "attr";
                if (!key.StartsWith(pre, StringComparison.Ordinal) || key.Length != pre.Length + 1) return false;
                int slot = key[pre.Length] - '0';
                if (slot < 0 || slot >= AttrSlots) return false;
                var keys = staff ? r.StaffAttrKey : r.AttrKey;
                var mins = staff ? r.StaffAttrMin : r.AttrMin;
                int sp = v.LastIndexOf(' ');
                string name = sp > 0 ? v.Substring(0, sp).Trim() : v.Trim();
                string k = SavedVocab.Find(staff ? words.StaffAttrs : words.PlayerAttrs, name);
                if (k == null || sp <= 0 || !ParseInt(v.Substring(sp + 1).Trim(), out int min) || min < 1)
                    dropped.Add($"{(staff ? "staff " : "")}attribute '{Clean(v, 40)}' ({(k == null ? "unknown" : "no value")})");
                else if (keys[slot] != null || Array.IndexOf(keys, k) >= 0)
                    dropped.Add($"{(staff ? "staff " : "")}attribute '{k}' (twice)");
                else
                {
                    if (min > 20) dropped.Add($"{(staff ? "staff " : "")}attribute '{k}' {min} (20 used)");
                    keys[slot] = k;
                    mins[slot] = Math.Min(20, min);
                }
                return true;
            }

            void Range(string v, int lo, int hi, ref int min, ref int max, string what)
            {
                int d = v.IndexOf('-', 1 < v.Length ? 1 : 0);
                if (d <= 0 || !ParseInt(v.Substring(0, d).Trim(), out int a) || !ParseInt(v.Substring(d + 1).Trim(), out int z))
                {
                    dropped.Add($"{what} '{Clean(v, 20)}' (not a range)");
                    return;
                }
                int ca = Math.Max(lo, Math.Min(hi, a)), cz = Math.Max(lo, Math.Min(hi, z));
                if (ca > cz) (ca, cz) = (cz, ca);   // 1.0.1 (S10): saved with the minimum over the maximum (CA 140-130 matches nobody): put in order
                if (ca != a || cz != z) dropped.Add($"{what} {a}-{z} ({ca}-{cz} used)");
                min = ca;
                max = cz;
            }

            int Clamped(string v, int lo, int hi, int def, string what)
            {
                if (!ParseInt(v.Trim(), out int x)) { dropped.Add($"{what} '{Clean(v, 20)}' (not a number)"); return def; }
                int c = Math.Max(lo, Math.Min(hi, x));
                if (c != x) dropped.Add($"{what} {x} ({c} used)");
                return c;
            }

            int Snapped(string v, int[] steps, int def, string what)
            {
                if (!ParseInt(v.Trim(), out int x)) { dropped.Add($"{what} '{Clean(v, 20)}' (not a number)"); return def; }
                int best = steps[0];
                foreach (var s in steps) if (Math.Abs((long)s - x) < Math.Abs((long)best - x)) best = s;
                if (best != x) dropped.Add($"{what} {x} (not offered: {best} used)");
                return best;
            }

            int Word(string v, string[] names, int def, string what)
            {
                int i = Array.IndexOf(names, AsciiLower(v.Trim()));
                if (i < 0) { dropped.Add($"{what} '{Clean(v, 20)}' (unknown)"); return def; }
                return i;
            }

            bool Bool(string v, bool def, string what)
            {
                if (ParseBool(v, out bool x)) return x;
                dropped.Add($"{what} '{Clean(v, 20)}' (not 1 or 0)");
                return def;
            }
        }

        /// The UI's own rules on a record (ReadFilters ends with it; the harness compares records through it).
        public static void Normalize(FilterRec r)
        {
            if (r.FreeAgents)
            {
                r.Places.RemoveAll(p => p.Kind == "club" || p.Kind == "league");
                r.LoanListed = r.TransferListed = false;
                if (r.Loans == 1) r.Loans = 0;
                r.TooGood = false;
            }
            if (r.RolePhase < 0) { r.RolePhase = -1; r.RoleBit = 0; r.RoleMin = 0; r.RoleName = null; }
            if (r.ChangeDir == 0) r.ChangeMin = 1;
            if (r.Train == "None") r.TrainMinHalves = 0;
            for (int j = 0; j < AttrSlots; j++) if (r.AttrKey[j] == null || r.AttrMin[j] <= 0) r.AttrPa[j] = false;   // 1.0.1
            if (r.Kind == "staff") { r.Like = null; r.LikePos = -1; }
            if (r.Like == null) r.LikePos = -1;
        }

        /// The record into the block: only values that differ from the kind's defaults (an empty record writes nothing),
        /// then the lines it read and didn't know (Extra), unchanged. Returns how many lines were left out to keep the block
        /// within MaxKeys (review R4-2; 0 normally): club, then league, then nation picks first, then personality labels.
        public static int WriteFilters(SavedBlock b, FilterRec r, SavedVocab words = null)
        {
            words ??= Vocab;
            var d = FilterRec.For(r.Kind);
            if (!string.IsNullOrEmpty(r.Name)) b.Add("name", r.Name);
            if (r.AgeMin != d.AgeMin || r.AgeMax != d.AgeMax) b.AddRaw("age", I(r.AgeMin) + "-" + I(r.AgeMax));
            if (r.CaMin != d.CaMin || r.CaMax != d.CaMax) b.AddRaw("ca", I(r.CaMin) + "-" + I(r.CaMax));
            if (r.PaMin != d.PaMin || r.PaMax != d.PaMax) b.AddRaw("pa", I(r.PaMin) + "-" + I(r.PaMax));
            if (r.GrowthMin != d.GrowthMin) b.Add("growth", r.GrowthMin);
            if (r.UnderMin != d.UnderMin) b.Add("under", r.UnderMin);
            if (r.ContractMonths != d.ContractMonths) b.Add("contract", r.ContractMonths);
            if (r.Pos.Count > 0) b.AddRaw("pos", string.Join(",", r.Pos.Select(Esc)));
            if (r.PosMin != d.PosMin) b.Add("pos-min", r.PosMin);
            if (r.Foot != d.Foot && r.Foot >= 0 && r.Foot < FootWords.Length) b.AddRaw("foot", FootWords[r.Foot]);
            if (r.FreeAgents) b.Add("free-agents", true);
            if (r.LoanListed) b.Add("loan-listed", true);
            if (r.TransferListed) b.Add("transfer-listed", true);
            if (r.Loans != d.Loans && r.Loans >= 0 && r.Loans < LoanWords.Length) b.AddRaw("loans", LoanWords[r.Loans]);
            if (r.Newgens) b.Add("newgens", true);
            if (r.TooGood) b.Add("too-good", true);
            if (r.Intake) b.Add("intake", true);
            if (r.RolePhase >= 0)
            {
                b.AddRaw("role", (r.RolePhase == 0 ? "ip:" : "oop:") + I(r.RoleBit));
                if (!string.IsNullOrEmpty(r.RoleName)) b.Add("role-name", r.RoleName);
                if (r.RoleMin != d.RoleMin) b.Add("role-min", r.RoleMin);
            }
            if (r.ChangeDir != d.ChangeDir && r.ChangeDir >= 0 && r.ChangeDir < ChangeWords.Length)
            {
                b.AddRaw("change", ChangeWords[r.ChangeDir]);
                if (r.ChangeMin != d.ChangeMin) b.Add("change-min", r.ChangeMin);
            }
            int persAt = b.Keys.Count;
            foreach (var p in r.Pers) b.Add("pers", p);
            int persEnd = b.Keys.Count;
            for (int j = 0; j < AttrSlots; j++)
                if (r.AttrKey[j] != null && r.AttrMin[j] > 0) b.AddRaw("attr" + I(j), Esc(r.AttrKey[j]) + " " + I(r.AttrMin[j]));
            var atPa = Enumerable.Range(0, AttrSlots).Where(j => r.AttrPa[j] && r.AttrKey[j] != null && r.AttrMin[j] > 0).Select(j => Esc(r.AttrKey[j])).ToList();
            if (atPa.Count > 0) b.AddRaw("attr-pa", string.Join(",", atPa));   // 1.0.1
            for (int j = 0; j < AttrSlots; j++)
                if (r.StaffAttrKey[j] != null && r.StaffAttrMin[j] > 0) b.AddRaw("staff-attr" + I(j), Esc(r.StaffAttrKey[j]) + " " + I(r.StaffAttrMin[j]));
            if (!string.IsNullOrEmpty(r.StaffRole) && r.StaffRole != d.StaffRole) b.Add("job", r.StaffRole);
            if (r.JobMatch != d.JobMatch) b.Add("job-only", r.JobMatch);
            if (!string.IsNullOrEmpty(r.Train) && r.Train != d.Train)
            {
                b.Add("training", r.Train);
                if (r.TrainMinHalves != d.TrainMinHalves) b.Add("training-halves", r.TrainMinHalves);
            }
            int placesAt = b.Keys.Count;
            foreach (var k in new[] { "nation", "league", "club" })
                foreach (var p in r.Places)
                    if (p.Kind == k) b.AddRaw(k, FormatPlace(p));
            int placesEnd = b.Keys.Count;
            if (r.Like != null && r.Kind != "staff")
            {
                b.AddRaw("like", FormatPerson(r.Like));
                if (r.LikePos >= 0 && words != null && r.LikePos < words.Positions.Length) b.AddRaw("like-pos", Esc(words.Positions[r.LikePos]));
            }
            foreach (var e in r.Extra) b.Keys.Add(e);
            // review R4-2: Parse drops the whole [preset] / [tabset] when one block has more than MaxKeys lines, so never write
            // one: the picks written last go first (clubs, then leagues, then nations: the places are written in that order),
            // then personality labels; last resort (only a hand-edited file's unknown lines get that far) the lines at the end
            int over = b.Keys.Count - MaxKeys;
            if (over <= 0) return 0;
            int cut = Math.Min(over, placesEnd - placesAt);
            b.Keys.RemoveRange(placesEnd - cut, cut);
            int pc = Math.Min(over - cut, persEnd - persAt);
            b.Keys.RemoveRange(persEnd - pc, pc);
            cut += pc;
            if (b.Keys.Count > MaxKeys) { cut += b.Keys.Count - MaxKeys; b.Keys.RemoveRange(MaxKeys, b.Keys.Count - MaxKeys); }
            return cut;
        }

        /// Every field of the record in one canonical line (sets in a fixed order): the harness's round-trip key. Not a
        /// file format and never written.
        public static string RecSig(FilterRec r)
        {
            var s = new StringBuilder(256);
            s.Append(r.Kind).Append('|').Append(Esc(r.Name)).Append('|')
             .Append(I(r.AgeMin)).Append(',').Append(I(r.AgeMax)).Append(',').Append(I(r.CaMin)).Append(',').Append(I(r.CaMax)).Append(',')
             .Append(I(r.PaMin)).Append(',').Append(I(r.PaMax)).Append(',').Append(I(r.GrowthMin)).Append('|')
             .Append(r.FreeAgents ? 1 : 0).Append(r.LoanListed ? 1 : 0).Append(r.TransferListed ? 1 : 0).Append(r.Newgens ? 1 : 0)
             .Append(r.TooGood ? 1 : 0).Append(r.JobMatch ? 1 : 0).Append(r.Intake ? "1" : "").Append('|')   // 0.10.28: New youth (off = no trace)
             .Append(I(r.Loans)).Append(',').Append(I(r.RolePhase)).Append(',').Append(I(r.RoleBit)).Append(',').Append(I(r.RoleMin)).Append(',')
             .Append(I(r.ChangeDir)).Append(',').Append(I(r.ChangeMin)).Append(',').Append(I(r.PosMin)).Append(',').Append(I(r.Foot)).Append(',')
             .Append(I(r.UnderMin)).Append(',').Append(I(r.ContractMonths)).Append(',').Append(I(r.TrainMinHalves)).Append('|')
             .Append(Esc(r.RoleName)).Append('|').Append(Esc(r.StaffRole)).Append('|').Append(Esc(r.Train)).Append('|');
            foreach (var x in r.Pers.OrderBy(x => x, StringComparer.Ordinal)) s.Append(Esc(x)).Append(',');
            s.Append('|');
            foreach (var x in r.Pos.OrderBy(x => x, StringComparer.Ordinal)) s.Append(Esc(x)).Append(',');
            s.Append('|');
            for (int j = 0; j < AttrSlots; j++) s.Append(Esc(r.AttrKey[j])).Append(':').Append(I(r.AttrMin[j])).Append(r.AttrPa[j] ? "p" : "").Append(',');
            s.Append('|');
            for (int j = 0; j < AttrSlots; j++) s.Append(Esc(r.StaffAttrKey[j])).Append(':').Append(I(r.StaffAttrMin[j])).Append(',');
            s.Append('|');
            foreach (var p in r.Places.OrderBy(p => p.Kind, StringComparer.Ordinal).ThenBy(p => p.Id).ThenBy(p => FormatPlace(p), StringComparer.Ordinal))
                s.Append(p.Kind).Append(':').Append(FormatPlace(p)).Append(';');
            s.Append('|').Append(r.Like == null ? "-" : FormatPerson(r.Like)).Append('@').Append(I(r.LikePos)).Append('|');
            foreach (var e in r.Extra) s.Append(e.Text).Append('\u0001');
            return s.ToString();
        }

        // ------------------------------------------------------------ places (T10)

        /// The value as it stands in the file, each part escaped: nation "id|code|name", club / league
        /// "id|countryCode|short|name".
        public static string FormatPlace(PlaceRef p)
        {
            if (p == null) return "";
            string id = I(p.Id);
            return p.Kind == "nation"
                ? id + "|" + Esc(p.Code) + "|" + Esc(p.Name)
                : id + "|" + Esc(p.Code) + "|" + Esc(p.Short) + "|" + Esc(p.Name);
        }

        /// v = the value as it stands in the file (parts escaped; split before unescaping). Null when it can't be read. A
        /// nation also reads the 4-part form; an id of -1 is allowed (found by name only).
        public static PlaceRef ParsePlace(string kind, string v)
        {
            if (kind != "nation" && kind != "club" && kind != "league") return null;
            if (string.IsNullOrEmpty(v)) return null;
            var parts = v.Split('|');
            if (!ParseInt(parts[0].Trim(), out int id) || id < -1) return null;
            var p = new PlaceRef { Kind = kind, Id = id };
            string U(int i) => i < parts.Length ? Clean(Unesc(parts[i].Trim()), 80) : "";
            if (kind == "nation")
            {
                if (parts.Length != 3 && parts.Length != 4) return null;
                p.Code = U(1);
                p.Name = parts.Length == 3 ? U(2) : U(3);
            }
            else
            {
                if (parts.Length != 4) return null;
                p.Code = U(1);
                p.Short = U(2);
                p.Name = U(3);
            }
            return p;
        }

        /// The live id of a saved pick in the list read now, or -1 (left out). T10, single matches only (as NationTick):
        /// 1. its id, when that item's (folded) name or short name is the saved one (a nation: also its code) and, when both
        ///    codes are known, the codes agree (review R1-4);
        /// 2. else by name: a league by short name + country code first (sponsor names change), then by name; a club by name,
        ///    then short name + country code; a nation by name, then by code. Two or more matches are narrowed by the
        ///    country code; still not one -> left out. A step needing a code is skipped when either code is "" (MemIndex
        ///    reads a missing code as ""). Never the bare id: an id whose item has another name is someone else in this save.
        /// how: "id" | "by name" | "N matches" | "not in this list" | "no name to check" (a ref with no name, short name or
        /// code). live: the list read now as (id, code, short, name); fold: MemReader.FoldText in game. liveFolded: the
        /// live names are already folded (the game caches them per list), so only the saved ones are.
        public static int ResolvePlace(PlaceRef r, IReadOnlyList<(int id, string code, string shortName, string name)> live,
                                       Func<string, string> fold, out string how, bool liveFolded = false)
        {
            how = "not in this list";
            if (r == null || live == null) return -1;
            string Fd(string s) => string.IsNullOrEmpty(s) ? "" : (fold == null ? s : fold(s) ?? "");
            string L(string s) => liveFolded ? (s ?? "") : Fd(s);
            string rn = Fd(r.Name), rs = Fd(r.Short), rc = (r.Code ?? "").Trim();
            bool nation = r.Kind == "nation", league = r.Kind == "league";
            if (rn.Length == 0 && rs.Length == 0 && !(nation && rc.Length > 0)) { how = "no name to check"; return -1; }
            if (r.Id >= 0)
                foreach (var x in live)
                {
                    if (x.id != r.Id) continue;
                    // review R1-4: presets, the shared set and carried tabs come from another save, where a reused id can be a
                    // same-named place of another country ("Premier League", "Liverpool"): when both codes are known they must
                    // agree too, else the by-name steps below (which narrow by code) decide. An empty code keeps the name test.
                    if (((rn.Length > 0 && L(x.name) == rn) || (rs.Length > 0 && L(x.shortName) == rs) || (nation && CodeEq(x.code, rc)))
                        && (rc.Length == 0 || (x.code ?? "").Trim().Length == 0 || CodeEq(x.code, rc)))
                    {
                        how = "id";
                        return x.id;
                    }
                    break;
                }
            int most = 0, got = -1;
            if (league && rs.Length > 0 && rc.Length > 0) got = One(x => L(x.shortName) == rs && CodeEq(x.code, rc));
            if (got < 0 && rn.Length > 0) got = One(x => L(x.name) == rn, true);
            if (got < 0 && !nation && !league && rs.Length > 0 && rc.Length > 0) got = One(x => L(x.shortName) == rs && CodeEq(x.code, rc));
            if (got < 0 && league && rs.Length > 0) got = One(x => L(x.shortName) == rs, true);
            if (got < 0 && nation && rc.Length > 0) got = One(x => CodeEq(x.code, rc));
            if (got >= 0) { how = "by name"; return got; }
            if (most > 1) how = most.ToString(CultureInfo.InvariantCulture) + " matches";
            return -1;


            // the one item that matches (narrowed by the country code when more do and narrow is set), else -1
            int One(Func<(int id, string code, string shortName, string name), bool> match, bool narrow = false)
            {
                int count = 0, id = -1;
                foreach (var x in live) if (match(x)) { if (++count == 1) id = x.id; }
                if (count == 1) return id;
                if (count > 1 && narrow && rc.Length > 0)
                {
                    int c2 = 0, id2 = -1;
                    foreach (var x in live) if (match(x) && CodeEq(x.code, rc)) { if (++c2 == 1) id2 = x.id; }
                    if (c2 == 1) return id2;
                }
                if (count > most) most = count;
                return -1;
            }
        }

        static bool CodeEq(string a, string b)
        {
            a = (a ?? "").Trim();
            b = (b ?? "").Trim();
            return a.Length > 0 && b.Length > 0 && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }

        // ------------------------------------------------------------ people (T13)

        /// "uid|hash|year|day|newgen|staff|index": hash = 8 hex digits or "-" (no fingerprint), newgen / staff 1 or 0, index
        /// the Index when saved (a hint only, -1 none). No name ever (T15).
        public static string FormatPerson(PersonRef p)
        {
            if (p == null) return "";
            return I(p.Uid) + "|" + (p.Hash.HasValue ? p.Hash.Value.ToString("x8", CultureInfo.InvariantCulture) : "-") + "|" +
                   I(p.DobYear) + "|" + I(p.DobDay) + "|" + (p.Newgen ? "1" : "0") + "|" + (p.Staff ? "1" : "0") + "|" + I(p.IndexHint);
        }

        /// Null when it can't be read (at least uid|hash|year|day; the rest default to 0 / -1).
        public static PersonRef ParsePerson(string v)
        {
            if (string.IsNullOrEmpty(v)) return null;
            var p = v.Split('|');
            if (p.Length < 4 || p.Length > 7) return null;
            var r = new PersonRef();
            if (!ParseInt(p[0].Trim(), out r.Uid)) return null;
            string h = p[1].Trim();
            if (h != "-")
            {
                if (h.Length != 8 || !uint.TryParse(h, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint hv)) return null;
                r.Hash = hv;
            }
            if (!ParseInt(p[2].Trim(), out r.DobYear) || !ParseInt(p[3].Trim(), out r.DobDay)) return null;
            if (p.Length > 4) { if (!ParseBool(p[4], out bool ng)) return null; r.Newgen = ng; }
            if (p.Length > 5) { if (!ParseBool(p[5], out bool st)) return null; r.Staff = st; }
            if (p.Length > 6) { if (!ParseInt(p[6].Trim(), out int ix)) return null; r.IndexHint = ix < 0 ? -1 : ix; }
            return r;
        }

        const uint FnvOffset = 2166136261, FnvPrime = 16777619;

        /// A copy of History.PersonHash (FNV-1a 32 over the UTF-16LE bytes of "First|Last|DobYear|DobDay", invariant digits;
        /// null when First or Last is missing), so this file stays standalone; the harness checks the two agree.
        public static uint? PersonHash(string first, string last, int dobYear, int dobDay)
        {
            if (string.IsNullOrEmpty(first) || string.IsNullOrEmpty(last)) return null;
            string s = first + "|" + last + "|" + dobYear.ToString(CultureInfo.InvariantCulture) + "|" + dobDay.ToString(CultureInfo.InvariantCulture);
            uint h = FnvOffset;
            foreach (char c in s)
            {
                h ^= (byte)c; h *= FnvPrime;
                h ^= (byte)(c >> 8); h *= FnvPrime;
            }
            return h;
        }

        /// Is this the saved person? The same unique id (never 0: Hub.SamePerson treats 0 as anyone) and, with a fingerprint,
        /// the same fingerprint (a newgen uid reused in another career is another person); without one, the same birth date
        /// and newgen flag (History's body check). A duplicated uid in the list is the caller's to refuse (MemReader.ByUid).
        public static bool PersonMatches(PersonRef r, int uid, string first, string last, int dobYear, int dobDay, bool newgen)
        {
            if (r == null || r.Uid <= 0 || uid != r.Uid) return false;
            if (r.Hash.HasValue)
            {
                var h = PersonHash(first, last, dobYear, dobDay);
                return h.HasValue && h.Value == r.Hash.Value;
            }
            return dobYear == r.DobYear && dobDay == r.DobDay && newgen == r.Newgen;
        }

        // ------------------------------------------------------------ per-save tab sets (D1 = b, decisions "Per-save tabs")

        /// "cdd05f47" (8 hex) or "0" (the shared set).
        public static string CareerText(uint career) => career == 0 ? "0" : career.ToString("x8", CultureInfo.InvariantCulture);
        /// "career c_cdd05f47" / "the shared set" for logs.
        public static string CareerLabel(uint career) => career == 0 ? "the shared set" : "career c_" + career.ToString("x8", CultureInfo.InvariantCulture);

        public static bool ParseCareer(string v, out uint career)
        {
            career = 0;
            v = (v ?? "").Trim();
            if (v == "0") return true;
            if (v.StartsWith("c_", StringComparison.Ordinal)) v = v.Substring(2);
            if (v.Length != 8) return false;
            foreach (char c in v) if (Hex(c) < 0) return false;
            if (!uint.TryParse(v, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out career)) return false;
            return career != 0;
        }

        public static TabSetFile ReadTabSets(SavedDoc doc, List<string> notes) => TabSetFile.Read(doc, notes);
        public static string WriteTabSets(TabSetFile f) => Write(f.ToDoc());

        /// What to do with the tabs when a list is published (decisions "Per-save tabs" rule 2 + ADDENDUM A/B/C). Pure: the
        /// caller (HubTabsSaved, Part C) does the UI side and the writes.
        ///   career: the published list's career (MemReader.Hist?.CareerId; 0 = the save can't be told apart: history off,
        ///     no folder, under 100 newgens, no exact date); null = no list yet.
        ///   shownCareer: the career the shown tabs already belong to in THIS save (Hub's cached _tabCareer); null = this is
        ///     the save's first list (FM start, or after a save switch: ResetSession forgets it).
        ///   start: the shown tabs since this save started loading (Untouched / Carried from the save before / Changed by the
        ///     user after the switch or FM start / CarriedEdited: carried, and some of them are the user's - made after the
        ///     switch, or carried and then edited; review R1-1: after a switch, pass this with yours rather than Changed, so
        ///     the carried tabs the user didn't touch never count as theirs).
        ///   shownCount: tabs shown now; sets: every set in tabs.txt (TabSetFile.Sets; empty with no file).
        ///   yours: CarriedEdited only - the 0-based indexes of the shown tabs that are the user's, in tab order. Null / empty
        ///     (or no index of a shown tab) = Carried.
        /// Branches:
        ///   - career unknown (no list yet): Wait. Tab changes stay in memory; nothing is written (rule 5).
        ///   - same save, a later list with the same career, or 0 after a known X (history went off, a re-read with few
        ///     newgens): Stay. Writes keep going to the career the tabs belong to.
        ///   - same save, the career went 0 -> X (a brand-new career's first history write): Flip. The shown tabs become X's
        ///     set from now on; the shared set isn't written again by this save. If X already has a saved set (rare: history
        ///     switched on mid-run in an old career) it is Merge instead: nothing saved is lost silently.
        ///   - 1.0.1 (S14) the career went X -> Y, both known: another save, whose load NFHub hasn't noticed yet. X's tabs never
        ///     become Y's: as a save switch (the first-list branches below), the shown tabs counted as carried but for yours.
        ///   - first list, the career (0: the shared set) has a saved set with tabs:
        ///       untouched or carried tabs -> Replace (the saved set takes their place; pages and places wait for the list
        ///       as in T22, which is already there);
        ///       the user changed them while the list was read -> Merge: the user's tabs stay first, the saved ones are added
        ///       after them up to 8 (the most recently used first, in their order), the rest counted as left out (logged);
        ///       carried tabs, some the user's (CarriedEdited) -> Merge keeping ONLY the user's tabs (KeepTabs; the other
        ///       carried ones are closed), the saved ones added after them as above.
        ///   - first list, no saved set:
        ///       carried tabs -> Plain: the save starts with ONE plain tab (D1's promise); the tabs of the save before are
        ///       never adopted, and their set stays as it is on disk;
        ///       carried tabs, some the user's (CarriedEdited) -> Adopt of ONLY the user's tabs (KeepTabs; the other carried
        ///       ones are closed): those become this career's set;
        ///       untouched or changed tabs -> Adopt: the shown tabs are kept and saved as this career's set from now on.
        /// Log: the TabLog line (simple words, no folder path, no names).
        public static TabPlan PlanTabs(uint? career, uint? shownCareer, TabStart start, int shownCount, IReadOnlyList<TabSet> sets, int maxTabs = MaxTabsPerSet,
                                       IReadOnlyList<int> yours = null)
        {
            if (!career.HasValue)
                return new TabPlan { Kind = TabPlanKind.Wait, Log = "the save isn't known yet (no player list): tab changes are kept in memory only" };
            // review R1-1: carried tabs never take Merge room or become the new save's set unless the user made or edited them
            // after the switch (ADDENDUM A). mine: the user's shown tabs (in range, once each, in tab order, 8 max); none ->
            // the tabs are just carried
            List<int> mine = null;
            if (start == TabStart.CarriedEdited)
            {
                if (yours != null) mine = yours.Where(i => i >= 0 && i < shownCount).Distinct().OrderBy(i => i).Take(Math.Max(0, maxTabs)).ToList();
                if (mine == null || mine.Count == 0) { mine = null; start = TabStart.Carried; }
            }
            uint c = career.Value;
            var set = TabSetFile.Find(sets, c);
            bool has = set != null && set.Tabs.Count > 0;
            if (shownCareer.HasValue)
            {
                uint was = shownCareer.Value;
                if (c == was || c == 0) return new TabPlan { Kind = TabPlanKind.Stay, Career = was };
                if (was == 0)
                {
                    if (has) return Merge(TabPlanKind.Merge, was);
                    return new TabPlan
                    {
                        Kind = TabPlanKind.Flip, Career = c, From = was,
                        Log = $"this save got its own id ({CareerLabel(c)}): its {Tabs(shownCount)} are its set from now on (the shared set isn't touched again by this save)",
                    };
                }
                if (mine == null) start = TabStart.Carried;   // 1.0.1 (S14): another save - X's tabs are only carried here
            }
            string who = c == 0 ? "save not told apart (history off / few newgens / no date): the shared tab set is used - " : $"this save's tabs ({CareerLabel(c)}): ";
            if (has)
            {
                if (mine != null) return Merge(TabPlanKind.Merge, null, mine);   // review R1-1: only the user's tabs kept
                if (start == TabStart.Changed) return Merge(TabPlanKind.Merge, null);
                int shown = Math.Max(0, Math.Min(set.Tabs.Count - 1, set.Shown));
                int n = Math.Min(set.Tabs.Count, maxTabs);
                return new TabPlan
                {
                    Kind = TabPlanKind.Replace, Career = c, Set = set, Add = n, AddFrom = Enumerable.Range(0, n).ToList(),
                    Drop = set.Tabs.Count - n,
                    Log = who + $"{Tabs(n)} brought back, tab {Math.Min(shown, n - 1) + 1} shown" + (start == TabStart.Carried ? " (in place of the tabs of the save before)" : ""),
                };
            }
            if (start == TabStart.Carried)
                return new TabPlan
                {
                    Kind = TabPlanKind.Plain, Career = c,
                    Log = (c == 0 ? "save not told apart (history off / few newgens / no date), no shared tab set yet" : $"no saved tabs for this save ({CareerLabel(c)})") +
                          " - it starts with one plain tab (the tabs of the save before stay saved for that save)",
                };
            // review R1-1: no set, some carried tabs are the user's: only those become this save's set, the other carried ones close
            if (mine != null)
                return new TabPlan
                {
                    Kind = TabPlanKind.Adopt, Career = c, KeepTabs = mine, Keep = mine.Count,
                    Log = (c == 0 ? "save not told apart (history off / few newgens / no date), no shared tab set yet - " : $"no saved tabs for this save ({CareerLabel(c)}) - ") +
                          $"kept {Tabs(mine.Count)} you made or changed after the save switch as {(c == 0 ? "the shared tabs" : "this save's tabs")}" + Closed(mine.Count),
                };
            return new TabPlan
            {
                Kind = TabPlanKind.Adopt, Career = c,
                Log = c == 0 ? "save not told apart (history off / few newgens / no date), no shared tab set yet - the shown tabs are kept and saved as it"
                             : $"no saved tabs for this save ({CareerLabel(c)}) - the shown {(shownCount == 1 ? "tab is" : "tabs are")} kept and saved for it",
            };

            // keep: review R1-1 - the shown tabs kept (KeepTabs; the other shown ones close); null = all shown tabs (Keep = shownCount)
            TabPlan Merge(TabPlanKind kind, uint? from, List<int> keep = null)
            {
                int kept = keep?.Count ?? shownCount;
                int room = Math.Max(0, maxTabs - Math.Max(0, kept));
                int add = Math.Min(room, set.Tabs.Count);
                // the most recently used saved tabs get the room, kept in their own order
                var pick = Enumerable.Range(0, set.Tabs.Count)
                    .OrderByDescending(i => i < set.Used.Count ? set.Used[i] : 0).ThenBy(i => i)
                    .Take(add).OrderBy(i => i).ToList();
                int drop = set.Tabs.Count - add;
                string left = drop > 0 ? $" ({drop} left out: {maxTabs} tabs max)" : "";
                return new TabPlan
                {
                    Kind = kind, Career = c, Set = set, Keep = kept, Add = add, Drop = drop, AddFrom = pick, From = from, KeepTabs = keep,
                    Log = keep != null
                        ? (c == 0 ? "save not told apart: the shared tab set is used, but you" : "you") +
                          $" changed {Tabs(kept)} after the save switch: kept yours, added {add} saved tab{(add == 1 ? "" : "s")}" + left + Closed(kept)
                        : (from.HasValue ? $"this save got its own id ({CareerLabel(c)}), which has saved tabs" : c == 0 ? "save not told apart: the shared tab set is used, but you" : "you") +
                          $" changed the tabs while the list was read: kept yours, added {Tabs(add)} saved" + left,
                };
            }

            // "; 7 carried tabs closed" (review R1-1): the shown tabs a KeepTabs plan doesn't keep
            string Closed(int kept)
            {
                int n = Math.Max(0, shownCount - kept);
                return n == 0 ? "" : $"; {n} carried tab{(n == 1 ? "" : "s")} closed";
            }
        }

        static string Tabs(int n) => n == 1 ? "1 tab" : n.ToString(CultureInfo.InvariantCulture) + " tabs";

        /// The tab-write guard (decisions rule 5, T7). False while the shown career is unknown (no list yet: memory only),
        /// before PlanTabs ran for that career in this save (restoreCheckedFor: the career it ran for, null = not yet), and
        /// while the shown tabs are still untouched or carried over a saved set of that career: a plain or carried tab never
        /// overwrites a saved set. After a plan is applied the shown tabs are that career's (no longer untouched / carried).
        public static bool CanWrite(uint? career, uint? restoreCheckedFor, bool untouchedOrCarried, IReadOnlyList<TabSet> sets)
        {
            if (!career.HasValue || !restoreCheckedFor.HasValue || career.Value != restoreCheckedFor.Value) return false;
            if (untouchedOrCarried && TabSetFile.Find(sets, career.Value) is TabSet s && s.Tabs.Count > 0) return false;
            return true;
        }

        /// The 40-set cap (rule 1): while more than max CAREER sets (the shared set, career 0, is never counted or dropped),
        /// the one used longest ago (last=) goes; on the same date the one earlier in the file. keep: never dropped (the set
        /// being written now). Returns the dropped sets; each is logged ("tab sets: 41 saves, the oldest (last used
        /// 2026-10-01) dropped").
        public static List<TabSet> ApplyCap(List<TabSet> sets, int max, uint? keep, List<string> log)
        {
            var gone = new List<TabSet>();
            if (sets == null) return gone;
            while (sets.Count(s => s.Career != 0) > Math.Max(0, max))
            {
                TabSet oldest = null;
                foreach (var s in sets)
                    if (s.Career != 0 && (!keep.HasValue || s.Career != keep.Value) && (oldest == null || s.Last < oldest.Last)) oldest = s;
                if (oldest == null) break;
                int count = sets.Count(s => s.Career != 0);
                sets.Remove(oldest);
                gone.Add(oldest);
                log?.Add($"tab sets: {count} saves, the oldest (last used {DateText(oldest.Last)}) dropped");
            }
            return gone;
        }

        public static string DateText(DateTime d) => d == DateTime.MinValue ? "unknown" : d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    /// The shown tabs when a save's first list is published (SavedText.PlanTabs).
    enum TabStart
    {
        Untouched,   // since the save started loading: one tab, default filters, no page, no user change
        Carried,     // carried over from the save before by a save switch (ResetSession), not changed since
        Changed,     // the user changed the tabs after the switch / FM start, while the list was read
        CarriedEdited, // review R1-1: carried, and some shown tabs are the user's (made after the switch, or carried and then
                       // edited): PlanTabs' yours lists them; only those are kept, the other carried ones close
    }

    enum TabPlanKind { Wait, Stay, Replace, Adopt, Plain, Merge, Flip }

    /// SavedText.PlanTabs' answer.
    sealed class TabPlan
    {
        public TabPlanKind Kind;
        /// The set the tabs belong to from now on (writes go there); 0 = the shared set. Wait: none yet.
        public uint Career;
        public bool Shared => Kind != TabPlanKind.Wait && Career == 0;
        /// Replace / Merge: the saved set to load tabs from (its Tabs[AddFrom[i]], in order); else null.
        public TabSet Set;
        /// Merge: the user's tabs kept (first), saved tabs added after them, saved tabs left out (8 max).
        /// Replace: Add = tabs brought back (AddFrom = 0..Add-1), Drop = tabs over 8 in a hand-edited file.
        public int Keep, Add, Drop;
        public List<int> AddFrom = new List<int>();
        /// review R1-1 (TabStart.CarriedEdited; Merge / Adopt): the 0-based indexes of the shown tabs to keep, in this order;
        /// every other shown tab closes (Keep == KeepTabs.Count). Null = as before: a Merge keeps every shown tab, an Adopt
        /// keeps them all as they are.
        public List<int> KeepTabs;
        /// Flip / a Merge on a flip: the career the tabs belonged to before.
        public uint? From;
        /// The TabLog line (no folder path, no names); null for Stay.
        public string Log;
    }

    /// One save's tabs (rule 1): its [tab] blocks in tab-row order (Part C reads and writes their keys), the shown one,
    /// when each was last left (ViewTab.Used ranks, the same order), and the UTC date the set was last used (the 40-set cap
    /// drops the oldest). Lines and blocks of [tabset] this NFHub doesn't know are kept (T5).
    sealed class TabSet
    {
        public uint Career;                                   // 0 = the shared set (saves NFHub can't tell apart)
        public readonly List<SavedBlock> Tabs = new List<SavedBlock>();
        public int Shown;                                     // an index into Tabs
        public readonly List<int> Used = new List<int>();     // per tab (bigger = left later); JumpTab picks the latest
        public DateTime Last = DateTime.MinValue;             // UTC date the set was last used
        public readonly List<SavedEntry> Extra = new List<SavedEntry>();
        public readonly List<SavedBlock> ExtraBlocks = new List<SavedBlock>();

        static readonly string[] Known = { "career", "shown", "used", "last" };

        /// Used today (the cap's age).
        public void Touch(DateTime utcNow) => Last = utcNow.Date;

        internal static TabSet Read(SavedBlock b, List<string> notes)
        {
            if (!SavedText.ParseCareer(b.Get("career"), out uint career)) { notes?.Add($"a tab set with career '{SavedText.Clean(b.Get("career"), 20)}' can't be read - left out"); return null; }
            var s = new TabSet { Career = career };
            foreach (var c in b.Children)
            {
                if (c.Kind != "tab") { s.ExtraBlocks.Add(c); continue; }
                if (s.Tabs.Count < SavedText.MaxTabsPerSet) s.Tabs.Add(c);
                else notes?.Add($"{SavedText.CareerLabel(career)}: more than {SavedText.MaxTabsPerSet} tabs - the rest left out");
            }
            if (s.Tabs.Count == 0) { notes?.Add($"{SavedText.CareerLabel(career)}: a tab set without tabs - left out"); return null; }
            s.Shown = SavedText.ParseInt((b.Get("shown") ?? "").Trim(), out int sh) ? Math.Max(0, Math.Min(s.Tabs.Count - 1, sh - 1)) : 0;
            var used = (b.Get("used") ?? "").Split(',').Select(x => SavedText.ParseInt(x.Trim(), out int u) && u >= 0 ? u : -1).ToList();
            if (used.Count >= s.Tabs.Count && used.Take(s.Tabs.Count).All(u => u >= 0)) s.Used.AddRange(used.Take(s.Tabs.Count));
            else for (int i = 0; i < s.Tabs.Count; i++) s.Used.Add(i == s.Shown ? 1 : 0);
            if (DateTime.TryParseExact((b.Get("last") ?? "").Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture,
                                       DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var last))
                s.Last = DateTime.SpecifyKind(last.Date, DateTimeKind.Utc);
            s.Extra.AddRange(b.Unknown(Known));
            return s;
        }

        internal SavedBlock ToBlock()
        {
            var b = new SavedBlock("tabset");
            b.AddRaw("career", SavedText.CareerText(Career));
            b.AddRaw("last", SavedText.DateText(Last) == "unknown" ? "0000-00-00" : SavedText.DateText(Last));
            b.Add("shown", Math.Max(0, Math.Min(Math.Max(0, Tabs.Count - 1), Shown)) + 1);
            b.AddRaw("used", string.Join(",", Enumerable.Range(0, Tabs.Count).Select(i => (i < Used.Count ? Math.Max(0, Used[i]) : 0).ToString(CultureInfo.InvariantCulture))));
            foreach (var e in Extra) b.Keys.Add(e);
            foreach (var t in Tabs.Take(SavedText.MaxTabsPerSet)) b.Children.Add(t);
            foreach (var x in ExtraBlocks) b.Children.Add(x);
            return b;
        }
    }

    /// All of tabs.txt: every save's set, plus header lines and top-level blocks this NFHub doesn't know (kept, T5). Each
    /// write rewrites the whole file from this, so it is the source of truth in memory (Part C puts the shown career's set
    /// into it, then hands SavedStore a producer that writes it).
    sealed class TabSetFile
    {
        public readonly List<TabSet> Sets = new List<TabSet>();
        public readonly List<SavedEntry> HeaderExtra = new List<SavedEntry>();
        public readonly List<SavedBlock> OtherBlocks = new List<SavedBlock>();

        public TabSet Get(uint career) => Find(Sets, career);
        public static TabSet Find(IReadOnlyList<TabSet> sets, uint career)
        {
            if (sets == null) return null;
            foreach (var s in sets) if (s.Career == career) return s;
            return null;
        }

        /// The sets of a read file (doc null: none). A set that can't be read (kept in OtherBlocks, written back unchanged),
        /// a second set of one career (the one used later is kept), more than 8 tabs: left out, each said in notes.
        public static TabSetFile Read(SavedDoc doc, List<string> notes)
        {
            var f = new TabSetFile();
            if (doc == null) return f;
            foreach (var e in doc.Keys) if (e.Key != "written-by") f.HeaderExtra.Add(e);
            foreach (var b in doc.Blocks)
            {
                if (b.Kind != "tabset") { f.OtherBlocks.Add(b); continue; }
                var s = TabSet.Read(b, notes);
                // review R1-5: a set that can't be read (its note said) is kept as it is and written back unchanged (T5), never
                // dropped by the next write; it is never read as a set, so it can't count as a twin either
                if (s == null) { f.OtherBlocks.Add(b); continue; }
                var twin = f.Get(s.Career);
                if (twin == null) { f.Sets.Add(s); continue; }
                notes?.Add($"{SavedText.CareerLabel(s.Career)} is in the file twice - the one used later kept");
                if (s.Last > twin.Last) f.Sets[f.Sets.IndexOf(twin)] = s;
            }
            return f;
        }

        /// This career's set in place of the old one (or added at the end), stamped as used today, then the 40-set cap
        /// (never dropping this one). Its log lines go to log.
        public void Put(TabSet set, DateTime utcNow, List<string> log)
        {
            set.Touch(utcNow);
            var old = Get(set.Career);
            if (old != null) Sets[Sets.IndexOf(old)] = set;
            else Sets.Add(set);
            SavedText.ApplyCap(Sets, SavedText.MaxCareerSets, set.Career, log);
        }

        public SavedDoc ToDoc()
        {
            var d = new SavedDoc(SavedText.TabsHeader);
            d.Keys.AddRange(HeaderExtra);
            foreach (var s in Sets) d.Blocks.Add(s.ToBlock());
            d.Blocks.AddRange(OtherBlocks);
            return d;
        }
    }
}
