using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Threading;

namespace FM27CAPA
{
    /// 0.10.28, Risers and fallers: what the CA history found for one player list (MemReader.Hist; it travels on the
    /// published list, so another save or a new list needs no extra reset). Made on the index thread before the list is
    /// published and not changed after that, except Readings and Saved, which History.AfterPublish sets once the reading
    /// of this list is written (or not).
    public enum HistState
    {
        Changes,      // BaseDate is set: PlayerInfo.CaChg holds the changes
        Off,          // config HubHistory is off: nothing read, written or shown
        NoFolder,     // no history folder can be written this launch
        NoDate,       // no exact in-game date for this list, or (1.0.1, ListDate is set) it is from before the save's first day
        FewNewgens,   // under History.MinNewgens newgens: the save can't be told apart from others
        NoEarlier,    // no reading of this save at least 7 in-game days older than this list
        Misread,      // the tripwire: too many big changes in a short time (an FM update moved something?)
        Failed,       // an exception (capa.log has it)
        SaveChanged,  // another save was loaded while the list was read
    }

    public sealed class HistInfo
    {
        /// NFHub's readings of this save line dated up to this list's date (header-level line check only).
        public sealed class ReadingSet
        {
            public readonly int Count;
            public readonly DateTime? First, Last;
            public ReadingSet(int count, DateTime? first, DateTime? last) { Count = count; First = first; Last = last; }
            public static readonly ReadingSet None = new ReadingSet(0, null, null);
        }

        static int _serials;
        /// This HistInfo's own number (1, 2, ... for the launch; never reused). The UI's "already logged" and "what the
        /// page was drawn from" checks keep this, not the HistInfo, which holds the attribute baseline's arrays (about
        /// 6-10 MB at 105k-180k players: a static holding it kept an old list's arrays alive for the session).
        public readonly int Serial = Interlocked.Increment(ref _serials);

        public HistState State { get; internal set; }
        /// The UI text when there are no changes (null with State Changes), e.g. "waiting for FM's exact in-game date".
        public string Why { get; internal set; }
        /// The exact in-game date of this list (null: none) and where it came from: 1 FM's memory, 2 FM's top bar, 0 none.
        public DateTime? ListDate { get; internal set; }
        public int DateFrom { get; internal set; }
        /// The in-game date of the reading the changes are measured from (null: no changes).
        public DateTime? BaseDate { get; internal set; }
        /// The window asked for (config HubChangeMonths when the list was read; 0 = since NFHub's first reading).
        public int WindowMonths { get; internal set; }
        /// A window was asked for but no reading was that old: the oldest one was used ("only since <BaseDate>").
        public bool OnlySince { get; internal set; }
        /// Players with a change value (InBoth = Up + Down + Unchanged); NotInBase: players now without one (new since,
        /// not read then, or a duplicate unique id); Gone: in the earlier reading, not in this list (retired, removed,
        /// staff now) - never fallers; DobMismatch: the same unique id with another birth date or newgen flag ('–').
        public int InBoth { get; internal set; }
        public int Up { get; internal set; }
        public int Down { get; internal set; }
        public int Unchanged { get; internal set; }
        public int NotInBase { get; internal set; }
        public int Gone { get; internal set; }
        public int DobMismatch { get; internal set; }
        /// The career folder (c_<8 hex>); 0 = none matched or made yet.
        public uint CareerId { get; internal set; }
        /// The person table ended early during the read: changes shown, nothing written.
        public bool Partial { get; internal set; }

        // ------------------------------------------------------------ 0.10.28, the intake radar (HubIntake.cs)
        // The reading "new youth" counts from (History.IntakeAnchor, the user's pick: last month's reading): NFHub's newest
        // reading of this save line dated before the 1st of this list's in-game month, or the line's first reading when it
        // is dated before the list (kept for its whole month). Made before the list is published, never changed after. The
        // date holds for the month - unless an older save of this career, dated after the anchor and before this month, is
        // read meanwhile (its reading replaces the anchor, or is newer than it).

        /// That reading's in-game date (null: no anchor).
        public DateTime? IntakeSince { get; internal set; }
        /// Its newest newgen's unique id: FM hands newgen ids out from a counter that only grows along one save line, so
        /// the newgens made since then have higher ones. 0: no anchor (IntakeWhy says why).
        public int IntakeUid { get; internal set; }
        /// Review 15 Dec: the anchor reading's players with a unique id above IntakeUid, sorted - they existed then, so they are
        /// never new youth (players FM made in the same FM session may lack the newgen bit when that reading was taken, so
        /// its newest-newgen id can sit below them). Usually empty. Never null.
        public int[] IntakeKnown { get; internal set; } = Array.Empty<int>();
        string _intakeWhy;
        /// Why there is no anchor, for the UI (null with one): the radar's own reason, else the history's (off, no date...).
        public string IntakeWhy
        {
            get => IntakeUid > 0 ? null : _intakeWhy ?? (string.IsNullOrEmpty(Why) ? History.WhyIntakeNone : Why);
            internal set => _intakeWhy = value;
        }
        public bool HasIntake => IntakeUid > 0 && IntakeSince.HasValue;

        volatile ReadingSet _readings = ReadingSet.None;
        public ReadingSet Readings { get => _readings; internal set => _readings = value ?? ReadingSet.None; }

        volatile int _saved;
        volatile string _saveWhy;
        /// 0 = not decided yet, 1 = this list's reading was written, -1 = not written (SaveWhy says why).
        public int Saved => _saved;
        public string SaveWhy => _saveWhy;
        internal void SetSaved(int saved, string why) { _saveWhy = why; _saved = saved; }

        public bool HasChanges => State == HistState.Changes && BaseDate.HasValue;
        public bool Off => State == HistState.Off || State == HistState.NoFolder;

        // ------------------------------------------------------------ 0.10.28, attribute changes (the .nfa readings)
        // Their own baseline: NFHub's attribute reading of this save line (History.cs, "attribute readings"), picked like
        // the CA one but from .nfa files only. Made on the index thread before the list is published and not changed after
        // that, except AttrFirst, AttrSaved and AttrSaveWhy (History.AfterPublish sets them once this list's attribute
        // reading is written or not; AttrWhy follows AttrFirst): read those each time.

        HistState? _attrState;
        string _attrWhy;
        /// Changes: AttrThen holds the then-values (AttrBaseDate is set). NoEarlier: no attribute reading of this save at
        /// least 7 in-game days older than this list (AttrWhy says when changes show). Otherwise the CA part's state (Off,
        /// NoFolder, NoDate, FewNewgens, Misread, SaveChanged: nothing looked at) or Failed. A HistInfo made outside
        /// BeforePublish (MemIndex's catch): Failed when State is Changes, else State.
        public HistState AttrState
        {
            get => _attrState ?? (State == HistState.Changes ? HistState.Failed : State);
            internal set => _attrState = value;
        }
        /// The UI text when there are no attribute changes (null with AttrState Changes). NoEarlier: when changes show
        /// (History.WhyAttrNoEarlier, worked out from AttrFirst each time).
        public string AttrWhy
        {
            get
            {
                var s = AttrState;
                if (s == HistState.Changes) return null;
                if (s == HistState.NoEarlier) return History.WhyAttrNoEarlier(AttrFirst);
                return _attrWhy ?? (s == HistState.Failed ? History.WhyAttrFailed : s == HistState.Off ? History.WhyAttrOff : Why);
            }
            internal set => _attrWhy = value;
        }
        /// The in-game date of the attribute reading the attribute changes are measured from (null: none).
        public DateTime? AttrBaseDate { get; internal set; }
        /// A window was asked for (WindowMonths) but no attribute reading was that old: the oldest one was used.
        public bool AttrOnlySince { get; internal set; }
        long _attrFirst;
        /// The first attribute reading of this save line dated up to this list (null: none). When this list's own reading
        /// is to be the first, its date is set before publish and taken back by AfterPublish if the write doesn't happen.
        public DateTime? AttrFirst
        {
            get { long t = Interlocked.Read(ref _attrFirst); return t == 0 ? (DateTime?)null : new DateTime(t); }
            internal set => Interlocked.Exchange(ref _attrFirst, value.HasValue ? value.Value.Ticks : 0L);
        }
        /// Players with a then-row (PlayerInfo.AttrRow >= 0); AttrChanged: of them, those with at least one of the 54
        /// attributes up or down on the 1-20 scale; AttrNotInBase: players without a row (new since, not read then, a
        /// duplicate unique id); AttrDobMismatch: the same unique id with another birth date or newgen flag; AttrGone: in
        /// the attribute baseline, not in this list.
        public int AttrInBoth { get; internal set; }
        public int AttrChanged { get; internal set; }
        public int AttrNotInBase { get; internal set; }
        public int AttrDobMismatch { get; internal set; }
        public int AttrGone { get; internal set; }

        /// The then-values: History.AttrN (54) raw 1-100 bytes per row in MemReader.AttrOrder order (row r at r * 54),
        /// and each row's unique id. Null without AttrState Changes. Read them through AttrThenRaw or History.AttrThen.
        internal byte[] AttrThen;
        internal int[] AttrRowUid;

        volatile int _attrSaved;
        volatile string _attrSaveWhy;
        /// 0 = not decided yet, 1 = this list's attribute reading was written, -1 = not written (AttrSaveWhy says why).
        public int AttrSaved => _attrSaved;
        public string AttrSaveWhy => _attrSaveWhy;
        internal void SetAttrSaved(int saved, string why) { _attrSaveWhy = why; _attrSaved = saved; }

        public bool HasAttrChanges => AttrState == HistState.Changes && AttrBaseDate.HasValue && AttrThen != null;

        /// Attribute k's (a MemReader.AttrOrder index) raw 1-100 value in this list's attribute baseline for this player;
        /// -1 when there is none (no row, k out of range, or p's row belongs to another list: its unique id differs). O(1),
        /// no stale-list guard: the caller pairs this HistInfo with p's own list (History.AttrThen does that).
        public int AttrThenRaw(PlayerInfo p, int k)
        {
            var then = AttrThen;
            var uids = AttrRowUid;
            if (p == null || then == null || uids == null || (uint)k >= (uint)History.AttrN) return -1;
            int r = p.AttrRow;
            if (r < 0 || r >= uids.Length || uids[r] != p.Uid) return -1;
            return then[r * History.AttrN + k];
        }
    }

    /// 0.10.28, Risers and fallers: NFHub keeps one reading of every player's CA per in-game month of each save line and
    /// fills PlayerInfo.CaChg with the change since an earlier reading of the same save.
    ///
    /// No Unity, FM binding or BepInEx code in here on purpose: the offline harness (scratchpad histtest) compiles this
    /// very file with small stubs and runs it over real player dumps. Everything here runs on the index thread
    /// (BeforePublish / AfterPublish, logging through MemReader.Q) except MainTick, ResetSession and ReadAgain (main thread,
    /// no file access). Nothing here ever writes game memory.
    ///
    /// Storage: <plugin>\history\c_<8 hex>\ per career (found again through the 32 lowest-uid newgens in career.bin), one
    /// <yyyy>-<MM>_<fp8>.nfs per in-game month and save line (fp8 = FNV-1a of the 32 newest newgens' fingerprints).
    /// No names, paths or the manager's name go to disk or capa.log: people are fingerprinted by FNV-1a hashes only.
    /// A file is only ever used for a list it passes the LINE CHECK against (CheckTips + CheckBody): that, not the folder,
    /// proves it belongs to this save line.
    ///
    /// 0.10.28, attribute changes: beside them, <yyyy>-<MM>_<fp8>.nfa ATTRIBUTE READINGS ('NFHA', AttrFmt 1): the same
    /// header and fmt-1 body plus the 54 raw 1-100 attributes, self-contained. Normally one per save line (config
    /// HubChangeMonths 0), one per month with W > 0. The .nfs format and Fmt never change for them (career.bin shares Fmt,
    /// and an older NFHub after a rollback keeps reading its .nfs history: the '*.nfs' glob never sees an .nfa).
    static class History
    {
        // ------------------------------------------------------------ config (Plugin.Load sets these; EnsureIndex reads
        // Enabled and WindowMonths on the main thread when a list read starts)

        /// Config HubHistory: false = nothing read, written or shown.
        public static volatile bool Enabled = true;
        /// Config HubChangeMonths: compare with the reading about this many in-game months back; 0 = the oldest one
        /// ("since first seen", the user's choice on 14 Dec 2026).
        public static volatile int WindowMonths;
        /// Config HubHistoryMonthlyRead: also read the list by itself at the in-game month turn (default off; the user:
        /// "only on load", plus the Read again button).
        public static volatile bool MonthlyRead;

        // ------------------------------------------------------------ rules (one place)

        public const int MinNewgens = 100;          // fewer: the save can't be told apart (no changes, nothing written)
        const int TipCount = 32;                    // fingerprints kept per file (newest newgens) and in career.bin (lowest)
        const int MinGapDays = 7;                   // a baseline is at least this many in-game days older than the list
        const int SlackDays = 10;                   // window slack: "3 months back" takes a reading up to 10 days younger
        const int TripDays = 62;                    // the tripwire looks at readings this close
        const int TripCa = 25;                      // a change this big counts for the tripwire
        const int SameLineDays = 45;                // rule (3): the list must hold 90% of a reading this recent
        const int KeepMonths = 36;                  // retention per career (plus its first month)
        const int MaxCareers = 20;                  // career folders kept
        const int MaxPlayers = 2_000_000;           // a header saying more is damaged
        const int Fmt = 1;
        const int TrailerLen = 12;                  // 'END1' + i32 count + u32 FNV of the uncompressed body
        static readonly Regex MonthName = new Regex(@"^(\d{4})-(\d{2})_([0-9a-f]{8})\.nfs$", RegexOptions.CultureInvariant);
        static readonly Regex CareerName = new Regex(@"^c_([0-9a-f]{8})$", RegexOptions.CultureInvariant);
        // attribute readings (.nfa): their own format number - never Fmt, which career.bin and the .nfs share
        const int AttrFmt = 1;
        /// Attributes per player in an attribute reading and in HistInfo.AttrThen rows (MemReader.AttrOrder order).
        internal const int AttrN = MemReader.AttrCount;
        static readonly Regex AttrName = new Regex(@"^(\d{4})-(\d{2})_([0-9a-f]{8})\.nfa$", RegexOptions.CultureInvariant);

        // ------------------------------------------------------------ folders

        static string _primary, _fallback;          // <plugin>\history, %LOCALAPPDATA%\FM27CAPA\history
        static string _root;                        // the one in use (index thread)
        static int _rootState;                      // 0 not tried, 1 primary, 2 fallback, -1 none this launch
        static volatile bool _writesOff;            // an exception while writing: no more writes this launch
        static volatile bool _attrWritesOff;        // the same for attribute readings only (the CA readings go on)
        static bool _tmpSwept;
        static readonly HashSet<string> _badLogged = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// Plugin.Load (main thread): only remembers where the folders are; nothing is created until a list is read.
        public static void Init(string pluginDir)
        {
            try
            {
                _primary = Path.Combine(pluginDir, "history");
                _fallback = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FM27CAPA", "history");
            }
            catch { }
        }

        /// The offline harness: other folders, and every launch-wide state back to its start.
        internal static void ResetForTests(string primary, string fallback)
        {
            _primary = primary;
            _fallback = fallback;
            _root = null;
            _rootState = 0;
            _writesOff = false;
            _attrWritesOff = false;
            AttrFailForTests = false;
            BeforeAttrForTests = null;
            _tmpSwept = false;
            _gzipState = 0;
            _gzipSkipLogged = false;
            _badLogged.Clear();
        }

        /// The history folder to use, made on first use; the mod's folder first, else the local app-data one (logged
        /// once, never the path: it holds the Windows user name); null = history off for this launch (logged once).
        static string Root()
        {
            if (_rootState > 0)
            {
                if (Directory.Exists(_root)) return _root;
                // 0.10.28: the folder went while FM runs (deleted by hand to start the history over): found or made again,
                // as at the launch's first use (else every later list would fail on the missing folder until a restart)
                _rootState = 0;
                Say("history: the history folder is gone - made again");
            }
            if (_rootState < 0) return null;
            if (Usable(_primary)) { _root = _primary; _rootState = 1; return _root; }
            if (Usable(_fallback))
            {
                _root = _fallback;
                _rootState = 2;
                Say("history: using the local app-data folder (the mod's folder can't be written)");
                return _root;
            }
            _rootState = -1;
            Say("history: off for this launch - no history folder can be written");
            return null;
        }

        static bool Usable(string dir)
        {
            if (string.IsNullOrEmpty(dir)) return false;
            try
            {
                Directory.CreateDirectory(dir);
                string probe = Path.Combine(dir, ".probe.tmp");
                File.WriteAllBytes(probe, new byte[] { 1 });
                File.Delete(probe);
                return true;
            }
            catch { return false; }
        }

        static void Say(string s) => MemReader.Q(s);

        // ------------------------------------------------------------ dates and fingerprints

        /// (year, 1-based day of year) as a date, or null when that day doesn't exist (day 366 of a non-leap year...).
        public static DateTime? ToDate(int year, int dayOfYear)
        {
            if (year < 1 || year > 9998 || dayOfYear < 1 || dayOfYear > (DateTime.IsLeapYear(year) ? 366 : 365)) return null;
            return new DateTime(year, 1, 1).AddDays(dayOfYear - 1);
        }

        /// "11 Sep 2027" / "Sep 2027" (invariant: the UI writes them through Th.G).
        public static string DateText(DateTime d) => d.ToString("d MMM yyyy", CultureInfo.InvariantCulture);
        public static string MonthText(DateTime d) => d.ToString("MMM yyyy", CultureInfo.InvariantCulture);

        const uint FnvOffset = 2166136261, FnvPrime = 16777619;

        static uint FnvInt(uint h, int v)
        {
            for (int i = 0; i < 4; i++) { h ^= (byte)(v >> (8 * i)); h *= FnvPrime; }
            return h;
        }

        internal static uint FnvBytes(byte[] b, int off, int len, uint h = FnvOffset)
        {
            for (int i = off; i < off + len; i++) { h ^= b[i]; h *= FnvPrime; }
            return h;
        }

        /// A person's fingerprint: FNV-1a 32 over the UTF-16LE bytes of "First|Last|DobYear|DobDay" (invariant digits).
        /// Null when First or Last is missing: such a newgen is left out of fingerprints. Never string.GetHashCode (it
        /// changes per process).
        internal static uint? PersonHash(string first, string last, int dobYear, int dobDay)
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

        static uint? HashOf(PlayerInfo p) => p?.Rec == null ? null : PersonHash(p.First, p.Last, p.Rec.DobYear, p.Rec.DobDay);

        // ------------------------------------------------------------ the list being read

        /// This list as History sees it: unique ids that appear more than once are left out everywhere (they show '–').
        internal sealed class ListIndex
        {
            public List<PlayerInfo> List;
            public Dictionary<int, PlayerInfo> ByUid;
            public HashSet<int> Dup;
            public int Kept, Newgens, MaxNewgenUid;
            /// The one player with this unique id, or null (none, or more than one).
            public PlayerInfo Get(int uid) => uid > 0 && !Dup.Contains(uid) && ByUid.TryGetValue(uid, out var p) && p != null && p.Uid == uid && p.Rec != null ? p : null;
            /// Written to the file: a unique id of his own and a birth date the format holds.
            public bool Keep(PlayerInfo p) => p != null && p.Rec != null && p.Uid > 0 && !Dup.Contains(p.Uid) &&
                p.Rec.DobDay >= 1 && p.Rec.DobDay <= 366 && p.Rec.DobYear >= 1 && p.Rec.DobYear <= 9998;
        }

        internal static ListIndex IndexOf(List<PlayerInfo> list, Dictionary<int, PlayerInfo> byUid)
        {
            var li = new ListIndex { List = list, ByUid = byUid, Dup = new HashSet<int>() };
            var seen = new HashSet<int>();
            foreach (var p in list) if (p != null && p.Uid > 0 && !seen.Add(p.Uid)) li.Dup.Add(p.Uid);
            foreach (var p in list)
            {
                if (!li.Keep(p)) continue;
                li.Kept++;
                if (!p.Newgen) continue;
                li.Newgens++;
                if (p.Uid > li.MaxNewgenUid) li.MaxNewgenUid = p.Uid;
            }
            return li;
        }

        // ------------------------------------------------------------ one reading (a file, or this list in that shape)

        internal sealed class Reading
        {
            public int Year, Day, DateFrom, Players, Newgens, MaxNewgenUid, BodyKind, BodyLen, HeadLen;
            public uint Image, Stamp;
            public long Written;                    // UTC ticks
            public int[] TipUid = Array.Empty<int>();
            public uint[] TipHash = Array.Empty<uint>();
            // the body, sorted by unique id (null: header only)
            public int[] Uid;
            public byte[] Ca, Flags;                // flags: bit 0 newgen, bit 1 woman
            public short[] Pa;
            public ushort[] DobY, DobD;
            /// 0.10.28: an attribute reading (.nfa); Attr = its 54 raw 1-100 planes, attribute-major in MemReader.AttrOrder
            /// order (attribute k of player i at k * Players + i; null: header only, or a CA reading).
            public bool IsAttr;
            public byte[] Attr;
            // on disk
            public string Path, Name;
            public DateTime Date;
            public TipResult Tips;
            public bool HeadOk, BodyChecked, BodyOk, Unavailable;
            public BodyResult Body;
            /// Passes the line check as far as known: the header check, and the body check once it was made (a body that
            /// can't be inflated because GZip is missing stays header-only). A file renamed .bad fails it.
            public bool LineOk => HeadOk && (!BodyChecked || BodyOk || Unavailable);
            public bool Newgen(int i) => (Flags[i] & 1) != 0;
            public void DropBody() { Uid = null; Ca = Flags = null; Pa = null; DobY = DobD = null; Attr = null; }
        }

        /// The header line check: (a) of the file's newest newgens present in this list, at most 2 are someone else (or no
        /// newgen any more); (b) at most 2 of them are missing with a unique id above this list's newest newgen (along one
        /// save line FM's id counter only grows).
        internal struct TipResult
        {
            public int Present, Same, Different, AboveAbsent;
            public bool Ok => Different <= 2 && AboveAbsent <= 2;
        }

        /// The body line check: (c) at least 50 unique ids are newgens on both sides and at most 2 of those have another
        /// birth date (an absolute count: a sibling branch with dozens of new people since the fork fails); (d) birth-date
        /// mismatches among all shared unique ids at most 0.5%.
        internal struct BodyResult
        {
            public int Shared, DobDiff, NgShared, NgDobDiff;
            public int DbShared, DbDobDiff;   // 1.0.1 (M5): of them, players who are newgens on neither side (OtherCareer)
            public bool Ok => NgShared >= 50 && NgDobDiff <= 2 && DobDiff * 200L <= Shared;
        }

        /// 54 attributes, each 1-100 (what an attribute reading holds; FM's records always have them, MemReader.Parse).
        internal static bool AttrsOk(byte[] a)
        {
            if (a == null || a.Length < AttrN) return false;
            for (int k = 0; k < AttrN; k++) if (a[k] < 1 || a[k] > 100) return false;
            return true;
        }

        /// This list as a reading: every kept player sorted by unique id, and the 32 newest named newgens as tips.
        /// attrs: an attribute reading (.nfa) - only kept players with 54 attributes of 1-100, with their planes.
        internal static Reading FromList(ListIndex li, DateTime date, int dateFrom, uint image, uint stamp, long written, bool attrs = false)
        {
            var kept = new List<PlayerInfo>(li.Kept);
            foreach (var p in li.List) if (li.Keep(p) && (!attrs || AttrsOk(p.Rec.Attrs))) kept.Add(p);
            kept.Sort((a, b) => a.Uid.CompareTo(b.Uid));
            int n = kept.Count;
            var r = new Reading
            {
                Year = date.Year, Day = date.DayOfYear, Date = date.Date, DateFrom = dateFrom, Players = n, Image = image, Stamp = stamp, Written = written,
                Uid = new int[n], Ca = new byte[n], Pa = new short[n], DobY = new ushort[n], DobD = new ushort[n], Flags = new byte[n],
            };
            if (attrs)
            {
                r.IsAttr = true;
                r.Attr = new byte[AttrN * n];
                for (int i = 0; i < n; i++)
                {
                    var a = kept[i].Rec.Attrs;
                    for (int k = 0, at = i; k < AttrN; k++, at += n) r.Attr[at] = a[k];
                }
            }
            for (int i = 0; i < n; i++)
            {
                var p = kept[i];
                r.Uid[i] = p.Uid;
                r.Ca[i] = (byte)Math.Clamp(p.Rec.CA, 1, 200);
                r.Pa[i] = (short)Math.Clamp(p.Rec.PA, -200, 200);
                r.DobY[i] = (ushort)p.Rec.DobYear;
                r.DobD[i] = (ushort)p.Rec.DobDay;
                r.Flags[i] = (byte)((p.Newgen ? 1 : 0) | (p.Female ? 2 : 0));
                if (p.Newgen) { r.Newgens++; if (p.Uid > r.MaxNewgenUid) r.MaxNewgenUid = p.Uid; }
            }
            var tips = Fingerprints(kept, newest: true);
            r.TipUid = tips.Select(t => t.uid).ToArray();
            r.TipHash = tips.Select(t => t.hash).ToArray();
            return r;
        }

        /// Up to 32 named newgens with their fingerprints: the newest (highest unique ids, a file's tips) or the lowest
        /// (career.bin). sortedKept: kept players sorted by unique id.
        static List<(int uid, uint hash)> Fingerprints(List<PlayerInfo> sortedKept, bool newest)
        {
            var res = new List<(int, uint)>(TipCount);
            int n = sortedKept.Count;
            for (int k = 0; k < n && res.Count < TipCount; k++)
            {
                var p = sortedKept[newest ? n - 1 - k : k];
                if (!p.Newgen) continue;
                var h = HashOf(p);
                if (h.HasValue) res.Add((p.Uid, h.Value));
            }
            return res;
        }

        /// The file name's fp8: FNV-1a over the tips (unique id, fingerprint), so a sibling save line's month gets a file
        /// of its own.
        internal static uint TipsFp(Reading r)
        {
            uint h = FnvOffset;
            for (int k = 0; k < r.TipUid.Length; k++) { h = FnvInt(h, r.TipUid[k]); h = FnvInt(h, unchecked((int)r.TipHash[k])); }
            return h;
        }

        // ------------------------------------------------------------ the file format (little-endian)
        //  0 'NFHS'   4 u16 fmt 1   6 u8 body (0 raw, 1 GZip)   7 u16 year   9 u16 day of year (as FM's memory holds it, 1-based)
        // 11 u8 date from (1 memory, 2 top bar)   12 i32 players   16 i32 newgens   20 i32 newest newgen's unique id
        // 24 u32 game_plugin image   28 u32 its stamp   32 i64 written (UTC ticks)   40 u8 m (<= 32), m x {i32 uid, u32 hash}
        // then i32 body length, the body, and the trailer 'END1' + i32 players + u32 FNV-1a of the uncompressed body.
        // Body (uncompressed): unique ids as LEB128 deltas, then columns CA u8, PA i16, birth year u16, birth day u16, flags u8;
        // each 16-bit column as its low bytes, then its high bytes (byte planes: about 11% smaller after GZip).
        //
        // 0.10.28, an attribute reading (.nfa): the same layout with 'NFHA' and u16 AttrFmt 1 at 4; its body is the fmt-1 body
        // above (of its own players: kept ones with 54 attributes of 1-100) followed by 54 attribute planes of raw 1-100 bytes,
        // attribute-major in MemReader.AttrOrder order (8 + 54 = 62 bytes a player after the unique ids). The trailer's FNV
        // covers the whole uncompressed body. A file of another AttrFmt is another NFHub version's (skipped, kept).

        /// A CA reading (.nfs, format 1). Its bytes never change with the attribute readings (the harness checks them
        /// against the encoder from before them).
        internal static byte[] Encode(Reading r, bool gzip) => Pack(r, BodyBytes(r), gzip, (byte)'S', Fmt);

        /// An attribute reading (.nfa): r from FromList(..., attrs: true).
        internal static byte[] EncodeAttr(Reading r, bool gzip)
        {
            int n = r.Uid.Length;
            if (r.Attr == null || r.Attr.Length != (long)AttrN * n) throw new InvalidOperationException("no attribute planes");
            byte[] head = BodyBytes(r);
            var body = new byte[head.Length + r.Attr.Length];
            Buffer.BlockCopy(head, 0, body, 0, head.Length);
            Buffer.BlockCopy(r.Attr, 0, body, head.Length, r.Attr.Length);
            return Pack(r, body, gzip, (byte)'A', AttrFmt);
        }

        static byte[] Pack(Reading r, byte[] body, bool gzip, byte magic, int fmt)
        {
            byte[] stored = gzip ? GzipBytes(body) : body;
            int m = Math.Min(TipCount, r.TipUid.Length);
            using var ms = new MemoryStream(stored.Length + 64 + 8 * m);
            using (var w = new BinaryWriter(ms, System.Text.Encoding.UTF8, true))
            {
                w.Write((byte)'N'); w.Write((byte)'F'); w.Write((byte)'H'); w.Write(magic);
                w.Write((ushort)fmt);
                w.Write((byte)(gzip ? 1 : 0));
                w.Write((ushort)r.Year);
                w.Write((ushort)r.Day);
                w.Write((byte)r.DateFrom);
                w.Write(r.Uid.Length);
                w.Write(r.Newgens);
                w.Write(r.MaxNewgenUid);
                w.Write(r.Image);
                w.Write(r.Stamp);
                w.Write(r.Written);
                w.Write((byte)m);
                for (int k = 0; k < m; k++) { w.Write(r.TipUid[k]); w.Write(r.TipHash[k]); }
                w.Write(stored.Length);
                w.Write(stored);
                w.Write((byte)'E'); w.Write((byte)'N'); w.Write((byte)'D'); w.Write((byte)'1');
                w.Write(r.Uid.Length);
                w.Write(FnvBytes(body, 0, body.Length));
            }
            return ms.ToArray();
        }

        static byte[] BodyBytes(Reading r)
        {
            int n = r.Uid.Length;
            using var ms = new MemoryStream(n * 11 + 16);
            int prev = 0;
            for (int i = 0; i < n; i++)
            {
                uint d = unchecked((uint)(r.Uid[i] - prev));
                prev = r.Uid[i];
                while (d >= 0x80) { ms.WriteByte((byte)(d | 0x80)); d >>= 7; }
                ms.WriteByte((byte)d);
            }
            ms.Write(r.Ca, 0, n);
            var b = new byte[n * 2];
            for (int i = 0; i < n; i++) { b[i] = (byte)r.Pa[i]; b[n + i] = (byte)(r.Pa[i] >> 8); }
            ms.Write(b, 0, b.Length);
            for (int i = 0; i < n; i++) { b[i] = (byte)r.DobY[i]; b[n + i] = (byte)(r.DobY[i] >> 8); }
            ms.Write(b, 0, b.Length);
            for (int i = 0; i < n; i++) { b[i] = (byte)r.DobD[i]; b[n + i] = (byte)(r.DobD[i] >> 8); }
            ms.Write(b, 0, b.Length);
            ms.Write(r.Flags, 0, n);
            return ms.ToArray();
        }

        /// ParseHeader / Decode's bad for a reading of another NFHub version (another format number or body kind): it may
        /// be fine for that version, so it is skipped and kept, never renamed .bad (a rollback after an update keeps them).
        internal const string BadForeign = "another NFHub format";

        /// The header (data may be only the file's first bytes); null and bad = why when it isn't one of ours. attr: an
        /// attribute reading ('NFHA', AttrFmt) is expected instead of a CA one ('NFHS', Fmt).
        internal static Reading ParseHeader(byte[] d, int len, out string bad, bool attr = false)
        {
            bad = null;
            if (len < 45 || d[0] != 'N' || d[1] != 'F' || d[2] != 'H' || d[3] != (attr ? 'A' : 'S')) { bad = "not a reading"; return null; }
            if (BitConverter.ToUInt16(d, 4) != (attr ? AttrFmt : Fmt) || d[6] > 1) { bad = BadForeign; return null; }
            var r = new Reading
            {
                IsAttr = attr,
                BodyKind = d[6], Year = BitConverter.ToUInt16(d, 7), Day = BitConverter.ToUInt16(d, 9), DateFrom = d[11],
                Players = BitConverter.ToInt32(d, 12), Newgens = BitConverter.ToInt32(d, 16), MaxNewgenUid = BitConverter.ToInt32(d, 20),
                Image = BitConverter.ToUInt32(d, 24), Stamp = BitConverter.ToUInt32(d, 28), Written = BitConverter.ToInt64(d, 32),
            };
            int m = d[40];
            r.HeadLen = 41 + 8 * m + 4;
            if (m > TipCount || r.Players < 0 || r.Players > MaxPlayers || r.Newgens < 0 || r.Newgens > r.Players || r.DateFrom > 2) { bad = "bad header values"; return null; }
            var date = ToDate(r.Year, r.Day);
            if (!date.HasValue) { bad = "bad date"; return null; }
            r.Date = date.Value;
            if (len < r.HeadLen) { bad = "truncated header"; return null; }
            r.TipUid = new int[m];
            r.TipHash = new uint[m];
            for (int k = 0; k < m; k++) { r.TipUid[k] = BitConverter.ToInt32(d, 41 + 8 * k); r.TipHash[k] = BitConverter.ToUInt32(d, 45 + 8 * k); }
            r.BodyLen = BitConverter.ToInt32(d, 41 + 8 * m);
            if (r.BodyLen < 0 || r.BodyLen > 64 * 1024 * 1024) { bad = "bad body length"; return null; }
            return r;
        }

        /// A whole file: header, body and trailer, every value checked. Null with bad = why (damaged), or with
        /// unavailable = true when GZip is missing at runtime or the file is another NFHub version's (bad = BadForeign):
        /// the file may be fine, so it is skipped, not renamed. attr: an attribute reading (.nfa) is expected; its 54
        /// planes must all be 1-100.
        internal static Reading Decode(byte[] all, out string bad, out bool unavailable, bool attr = false)
        {
            unavailable = false;
            var r = ParseHeader(all, all.Length, out bad, attr);
            if (r == null) { unavailable = bad == BadForeign; return null; }
            long total = (long)r.HeadLen + r.BodyLen + TrailerLen;
            if (all.Length != total) { bad = all.Length < total ? "truncated" : "extra bytes"; return null; }
            int t = r.HeadLen + r.BodyLen;
            if (all[t] != 'E' || all[t + 1] != 'N' || all[t + 2] != 'D' || all[t + 3] != '1' || BitConverter.ToInt32(all, t + 4) != r.Players) { bad = "bad trailer"; return null; }
            int n = r.Players;
            byte[] raw;
            if (r.BodyKind == 1)
            {
                if (!GzipOk()) { unavailable = true; bad = "GZip isn't available"; return null; }
                try { raw = GunzipBytes(all, r.HeadLen, r.BodyLen, (long)n * (attr ? 13 + AttrN : 13) + 64); }
                catch (Exception e) { bad = "body doesn't inflate (" + e.GetType().Name + ")"; return null; }
                if (raw == null) { bad = "body too long"; return null; }
            }
            else
            {
                raw = new byte[r.BodyLen];
                Buffer.BlockCopy(all, r.HeadLen, raw, 0, r.BodyLen);
            }
            if (FnvBytes(raw, 0, raw.Length) != BitConverter.ToUInt32(all, t + 8)) { bad = "body checksum"; return null; }
            int pos = 0;
            r.Uid = new int[n];
            long prev = 0;
            for (int i = 0; i < n; i++)
            {
                uint v = 0;
                int shift = 0;
                byte b;
                do
                {
                    if (pos >= raw.Length || shift > 28) { bad = "bad unique ids"; return null; }
                    b = raw[pos++];
                    v |= (uint)(b & 0x7F) << shift;
                    shift += 7;
                } while ((b & 0x80) != 0);
                long u = prev + v;
                if (v == 0 || u > int.MaxValue) { bad = "unique ids not ascending"; return null; }
                r.Uid[i] = (int)u;
                prev = u;
            }
            if (raw.Length - pos != (attr ? 8L + AttrN : 8L) * n) { bad = "bad body size"; return null; }
            r.Ca = new byte[n];
            Buffer.BlockCopy(raw, pos, r.Ca, 0, n);
            pos += n;
            r.Pa = new short[n];
            for (int i = 0; i < n; i++) r.Pa[i] = (short)(raw[pos + i] | raw[pos + n + i] << 8);
            pos += 2 * n;
            r.DobY = new ushort[n];
            for (int i = 0; i < n; i++) r.DobY[i] = (ushort)(raw[pos + i] | raw[pos + n + i] << 8);
            pos += 2 * n;
            r.DobD = new ushort[n];
            for (int i = 0; i < n; i++) r.DobD[i] = (ushort)(raw[pos + i] | raw[pos + n + i] << 8);
            pos += 2 * n;
            r.Flags = new byte[n];
            Buffer.BlockCopy(raw, pos, r.Flags, 0, n);
            pos += n;
            if (attr)
            {
                r.Attr = new byte[AttrN * n];
                Buffer.BlockCopy(raw, pos, r.Attr, 0, r.Attr.Length);
                foreach (byte v in r.Attr) if (v < 1 || v > 100) { bad = "attribute out of range"; return null; }
            }
            int ng = 0;
            for (int i = 0; i < n; i++)
            {
                if (r.Ca[i] < 1 || r.Ca[i] > 200) { bad = "CA out of range"; return null; }
                if (r.Pa[i] < -200 || r.Pa[i] > 200) { bad = "PA out of range"; return null; }
                if (r.DobD[i] < 1 || r.DobD[i] > 366 || r.DobY[i] < 1 || r.DobY[i] > 9998) { bad = "birth date out of range"; return null; }
                if ((r.Flags[i] & ~3) != 0) { bad = "bad flags"; return null; }
                if ((r.Flags[i] & 1) != 0) ng++;
            }
            if (ng != r.Newgens) { bad = "newgen count"; return null; }
            return r;
        }

        // GZip: System.IO.Compression is a separate assembly. If it is missing at runtime the JIT throws when it compiles
        // the method that names GZipStream, so those two live alone (never inlined) and GzipOk tests them once.
        static int _gzipState;                      // 0 untested, 1 works, -1 not available (raw bodies)
        static bool _gzipSkipLogged;
        /// The harness: act as if GZip were missing (raw bodies; GZip files skipped, not renamed).
        internal static bool ForceRaw = false;

        static bool GzipOk()
        {
            if (ForceRaw) return false;
            if (_gzipState == 0)
            {
                try
                {
                    var probe = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 };
                    var z = GzipBytes(probe);
                    var back = GunzipBytes(z, 0, z.Length, 64);
                    _gzipState = back != null && back.SequenceEqual(probe) ? 1 : -1;
                    if (_gzipState < 0) Say("history: GZip gave back other bytes - readings are written uncompressed this launch");
                }
                catch (Exception e)
                {
                    _gzipState = -1;
                    Say($"history: GZip isn't available ({e.GetType().Name}) - readings are written uncompressed this launch");
                }
            }
            return _gzipState == 1;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static byte[] GzipBytes(byte[] raw)
        {
            using var ms = new MemoryStream(raw.Length / 3 + 64);
            using (var gz = new GZipStream(ms, CompressionLevel.Fastest, true)) gz.Write(raw, 0, raw.Length);
            return ms.ToArray();
        }

        /// Null when it inflates to more than cap bytes (a damaged file can't fill the memory).
        [MethodImpl(MethodImplOptions.NoInlining)]
        static byte[] GunzipBytes(byte[] data, int off, int len, long cap)
        {
            using var src = new MemoryStream(data, off, len, false);
            using var gz = new GZipStream(src, CompressionMode.Decompress);
            using var ms = new MemoryStream();
            var buf = new byte[81920];
            int got;
            while ((got = gz.Read(buf, 0, buf.Length)) > 0)
            {
                if (ms.Length + got > cap) return null;
                ms.Write(buf, 0, got);
            }
            return ms.ToArray();
        }

        // ------------------------------------------------------------ line checks and changes

        internal static TipResult CheckTips(Reading f, ListIndex li)
        {
            var t = new TipResult();
            for (int k = 0; k < f.TipUid.Length; k++)
            {
                int uid = f.TipUid[k];
                var p = li.Get(uid);
                if (p == null) { if (uid > li.MaxNewgenUid) t.AboveAbsent++; continue; }
                if (!p.Newgen) { t.Present++; t.Different++; continue; }
                var h = HashOf(p);
                if (!h.HasValue) continue;   // no name read for him now: neither
                t.Present++;
                if (h.Value == f.TipHash[k]) t.Same++; else t.Different++;
            }
            return t;
        }

        internal static BodyResult CheckBody(Reading f, ListIndex li)
        {
            var r = new BodyResult();
            for (int i = 0; i < f.Uid.Length; i++)
            {
                var p = li.Get(f.Uid[i]);
                if (p == null) continue;
                r.Shared++;
                bool dob = p.Rec.DobYear != f.DobY[i] || p.Rec.DobDay != f.DobD[i];
                if (dob) r.DobDiff++;
                if (p.Newgen && f.Newgen(i)) { r.NgShared++; if (dob) r.NgDobDiff++; }
                else if (!p.Newgen && !f.Newgen(i)) { r.DbShared++; if (dob) r.DbDobDiff++; }   // 1.0.1 (M5)
            }
            return r;
        }

        /// Each player's CA now minus his CA in reading b (PlayerInfo.NoChg when there is no such value), in list order;
        /// the counts go to h when it isn't null. A value only for a unique id of his own (> 0, once in the list) found
        /// in b with the same birth date and newgen flag.
        internal static short[] Deltas(Reading b, ListIndex li, HistInfo h)
        {
            var list = li.List;
            var d = new short[list.Count];
            int inBoth = 0, up = 0, down = 0, same = 0, notIn = 0, mism = 0, gone = 0;
            for (int i = 0; i < list.Count; i++)
            {
                d[i] = PlayerInfo.NoChg;
                var p = list[i];
                if (p == null || p.Rec == null || p.Uid <= 0 || li.Dup.Contains(p.Uid)) { notIn++; continue; }
                int j = Array.BinarySearch(b.Uid, p.Uid);
                if (j < 0) { notIn++; continue; }
                if (b.DobY[j] != p.Rec.DobYear || b.DobD[j] != p.Rec.DobDay || b.Newgen(j) != p.Newgen) { mism++; continue; }
                int c = p.Rec.CA - b.Ca[j];
                d[i] = (short)c;
                inBoth++;
                if (c > 0) up++; else if (c < 0) down++; else same++;
            }
            for (int j = 0; j < b.Uid.Length; j++) if (li.Get(b.Uid[j]) == null) gone++;
            if (h != null)
            {
                h.InBoth = inBoth; h.Up = up; h.Down = down; h.Unchanged = same;
                h.NotInBase = notIn; h.DobMismatch = mism; h.Gone = gone;
            }
            return d;
        }

        /// The misread tripwire against a reading at most 62 in-game days old: how many matched players changed by 25 CA
        /// or more, of how many, and the 99th percentile of |change|.
        internal static (int big, int matched, int p99) Trip(Reading b, ListIndex li)
        {
            var d = Deltas(b, li, null);
            var hist = new int[256];
            int matched = 0, big = 0;
            foreach (var v in d)
            {
                if (v == PlayerInfo.NoChg) continue;
                int a = Math.Min(255, Math.Abs((int)v));
                hist[a]++;
                matched++;
                if (a >= TripCa) big++;
            }
            int p99 = 0;
            long want = (long)Math.Ceiling(matched * 0.99), run = 0;
            for (int a = 0; a < 256; a++) { run += hist[a]; if (run >= want) { p99 = a; break; } }
            return (big, matched, p99);
        }

        internal static bool TripFires(int big, int matched) => matched >= 100 && big * 50L >= matched;   // 2% or more

        /// 0.10.28, attribute changes against an attribute reading b (with its planes): per list index the player's row
        /// (-1: none) and how many of the player's 54 attributes are up / down on the 1-20 scale; the rows' then-values,
        /// player-major, and each row's unique id. The same per-player rule as Deltas: a unique id of their own (> 0, once in the list)
        /// found in b with the same birth date and newgen flag (and 54 attributes now).
        internal sealed class AttrSet
        {
            public int[] Rows;
            public byte[] Up, Down;
            public byte[] Then;
            public int[] RowUid;
            public int InBoth, Changed, NotIn, Mismatch, Gone;
        }

        internal static AttrSet AttrDeltas(Reading b, ListIndex li)
        {
            var list = li.List;
            int n = b.Uid.Length, cnt = list.Count;
            if (b.Attr == null || b.Attr.Length != (long)AttrN * n) throw new InvalidOperationException("no attribute planes");
            var s = new AttrSet { Rows = new int[cnt], Up = new byte[cnt], Down = new byte[cnt] };
            var at = new int[cnt];   // the player's place in b
            int rows = 0;
            for (int i = 0; i < cnt; i++)
            {
                s.Rows[i] = -1;
                var p = list[i];
                var a = p?.Rec?.Attrs;
                if (p == null || p.Rec == null || p.Uid <= 0 || li.Dup.Contains(p.Uid) || a == null || a.Length < AttrN) { s.NotIn++; continue; }
                int j = Array.BinarySearch(b.Uid, p.Uid);
                if (j < 0) { s.NotIn++; continue; }
                if (b.DobY[j] != p.Rec.DobYear || b.DobD[j] != p.Rec.DobDay || b.Newgen(j) != p.Newgen) { s.Mismatch++; continue; }
                at[i] = j;
                s.Rows[i] = rows++;
            }
            s.Then = new byte[rows * AttrN];
            s.RowUid = new int[rows];
            for (int i = 0; i < cnt; i++) if (s.Rows[i] >= 0) s.RowUid[s.Rows[i]] = list[i].Uid;
            // one plane of the reading at a time (it stays in the cache), into the player-major rows
            for (int k = 0; k < AttrN; k++)
            {
                int plane = k * n;
                for (int i = 0; i < cnt; i++)
                {
                    int r = s.Rows[i];
                    if (r < 0) continue;
                    byte then = b.Attr[plane + at[i]];
                    s.Then[r * AttrN + k] = then;
                    int d = MemReader.Display(list[i].Rec.Attrs[k]) - MemReader.Display(then);
                    if (d > 0) s.Up[i]++; else if (d < 0) s.Down[i]++;
                }
            }
            s.InBoth = rows;
            for (int i = 0; i < cnt; i++) if (s.Rows[i] >= 0 && (s.Up[i] | s.Down[i]) != 0) s.Changed++;
            for (int j = 0; j < n; j++) if (li.Get(b.Uid[j]) == null) s.Gone++;
            return s;
        }

        // ------------------------------------------------------------ reading the folder

        /// What BeforePublish found, for AfterPublish (index thread; dropped once the reading is written or not).
        internal sealed class Work
        {
            public ListRead Ctx;
            public ListIndex Li;
            public string Root, CareerDir;
            public uint CareerId;
            public List<Reading> Files = new List<Reading>();
            public List<Reading> Replace = new List<Reading>();
            public string NoWrite;                  // why this list's reading isn't written (null: it is)
            public Career Known;                    // 1.0.1 (M5): the career.bin that matched (null: found by a reading, or none)
            public bool KeepBin;                    // 1.0.1 (S34): the folder's career.bin is there but can't be read: never written over
            public bool Locked;                     // 1.0.1 (S34): no folder found, and a career.bin couldn't be opened: it may be this save's
            // 0.10.28, attribute readings (.nfa): the folder's ones, those to replace, why this list's isn't written (null:
            // it is; set only by the attribute check, so anything that skips it writes none), this line's first one dated
            // up to the list (null: none yet) and the attribute baseline
            public List<Reading> AttrFiles = new List<Reading>();
            public List<Reading> AttrReplace = new List<Reading>();
            public string AttrNoWrite = "no attribute check";
            public Reading AttrFirstFile, AttrBase;
            // 1.0.1 (N8): the files LeaveOutSetUp left out, .nfs and .nfa: they stay, so a new reading never takes their name
            public HashSet<string> LeftOut = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        /// One list read, as EnsureIndex saw it on the main thread and the index thread found it.
        public sealed class ListRead
        {
            public DateTime? Date;                  // the exact in-game date of the read, null: none
            public DateTime? Start;                 // 1.0.1 (N1): the save's first day, null: not known (another FM build)
            public bool OnScreen;                   // 1.0.1 (N1): FM's menu bar was there when the read started, or a real list was read again: a save is on screen
            public int DateFrom;                    // 1 FM's memory (the same before and after the scan), 2 FM's top bar
            public bool Partial;                    // the person table ended early (a later chunk didn't read)
            public int Gen;                         // MemReader.Generation the read belongs to
            public uint Image, Stamp;               // game_plugin.dll's SizeOfImage and TimeDateStamp
            public bool Enabled = true;             // History.Enabled when the read started
            public int Months;                      // History.WindowMonths when the read started
        }

        internal sealed class Career
        {
            public uint Id;
            public long Updated;
            public int[] Uid;
            public uint[] Hash;
        }

        static Career ReadCareer(string path) => ReadCareer(path, out _);

        /// 1.0.1 (S34): locked = it is there but couldn't be opened, also not 0.1 s later (a virus scanner, backup or sync tool
        /// has it): not the same as no career.bin, or one of another NFHub version / a damaged one (null, locked false).
        static Career ReadCareer(string path, out bool locked)
        {
            locked = false;
            byte[] b = null;
            for (int go = 0; b == null; go++)
            {
                try
                {
                    if (!File.Exists(path)) return null;
                    b = File.ReadAllBytes(path);
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                {
                    if (go > 0) { locked = true; return null; }
                    Thread.Sleep(100);
                }
                catch { return null; }
            }
            try
            {
                if (b.Length < 19 || b[0] != 'N' || b[1] != 'F' || b[2] != 'H' || b[3] != 'C' || BitConverter.ToUInt16(b, 4) != Fmt) return null;
                int n = b[18];
                if (n > TipCount || b.Length != 19 + 8 * n) return null;
                var c = new Career { Id = BitConverter.ToUInt32(b, 6), Updated = BitConverter.ToInt64(b, 10), Uid = new int[n], Hash = new uint[n] };
                for (int k = 0; k < n; k++) { c.Uid[k] = BitConverter.ToInt32(b, 19 + 8 * k); c.Hash[k] = BitConverter.ToUInt32(b, 23 + 8 * k); }
                return c;
            }
            catch { return null; }
        }

        internal static byte[] CareerBytes(uint id, long updated, List<(int uid, uint hash)> low)
        {
            int n = Math.Min(TipCount, low.Count);
            var b = new byte[19 + 8 * n];
            b[0] = (byte)'N'; b[1] = (byte)'F'; b[2] = (byte)'H'; b[3] = (byte)'C';
            BitConverter.GetBytes((ushort)Fmt).CopyTo(b, 4);
            BitConverter.GetBytes(id).CopyTo(b, 6);
            BitConverter.GetBytes(updated).CopyTo(b, 10);
            b[18] = (byte)n;
            for (int k = 0; k < n; k++) { BitConverter.GetBytes(low[k].uid).CopyTo(b, 19 + 8 * k); BitConverter.GetBytes(low[k].hash).CopyTo(b, 23 + 8 * k); }
            return b;
        }

        static List<(int uid, uint hash)> LowestNewgens(ListIndex li)
        {
            var kept = new List<PlayerInfo>(li.Newgens);
            foreach (var p in li.List) if (li.Keep(p) && p.Newgen) kept.Add(p);
            kept.Sort((a, b) => a.Uid.CompareTo(b.Uid));
            return Fingerprints(kept, newest: false);
        }

        /// Of `present` stored newgens found in this list, how many must be the same people for a match: max(6, 75%).
        static int EnoughSame(int present) => Math.Max(6, (int)Math.Ceiling(0.75 * present));

        /// The career folder of this list: the one whose career.bin newgens are still here as the same people (most first).
        /// A match needs at least max(6, 75%) of the comparable ones the same, and at most 2 someone else.
        /// 1.0.1 (M5): a folder whose readings are another career's is passed over (OtherCareer), and when no career.bin
        /// matches, a folder that holds a reading of this very save line is taken (OwnReadings). The folder's readings are
        /// loaded here (w.Files).
        static void MatchCareer(Work w)
        {
            int locked = 0;
            var dirs = new List<(string dir, uint id)>();
            var hits = new List<(string dir, uint id, Career c, int same, int diff)>();
            foreach (var dir in Directory.GetDirectories(w.Root, "c_*"))
            {
                var m = CareerName.Match(Path.GetFileName(dir));
                if (!m.Success) continue;
                uint id = uint.Parse(m.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                dirs.Add((dir, id));
                var c = ReadCareer(Path.Combine(dir, "career.bin"), out bool isLocked);
                if (isLocked) { locked++; Say($"history: c_{id:x8}'s career.bin can't be opened now (tried twice)"); }   // 1.0.1 (S34)
                if (c == null) continue;
                int present = 0, same = 0, diff = 0;
                for (int k = 0; k < c.Uid.Length; k++)
                {
                    var p = w.Li.Get(c.Uid[k]);
                    if (p == null) continue;
                    if (!p.Newgen) { present++; diff++; continue; }
                    var h = HashOf(p);
                    if (!h.HasValue) continue;
                    present++;
                    if (h.Value == c.Hash[k]) same++; else diff++;
                }
                if (same < EnoughSame(present) || diff > 2) continue;
                hits.Add((dir, id, c, same, diff));
            }
            foreach (var x in hits.OrderByDescending(x => x.same))   // (a stable sort: the first one listed on a tie, as before)
            {
                w.CareerDir = x.dir;
                w.CareerId = x.id;
                w.Known = x.c;
                Say($"history: career c_{x.id:x8} (lowest newgens: {x.same} same, {x.diff} different of {x.c.Uid.Length} kept)");
                LoadHeads(w);
                if (!OtherCareer(w)) return;
                w.CareerDir = null;
                w.CareerId = 0;
                w.Known = null;
                w.Files.Clear();
            }
            // 1.0.1 (M5, S34): career.bin holds the newgens of the last save written, so another save's write or a lock can hide
            // the folder - its own readings still prove it (CheckTips + CheckBody: the proof every reading needs anyway)
            var own = new List<(string dir, uint id, Reading f)>();
            foreach (var (dir, id) in dirs) foreach (var f in OwnReadings(dir, w.Li, ref locked)) own.Add((dir, id, f));
            foreach (var (dir, id, f) in own.OrderByDescending(x => x.f.Tips.Same).ThenByDescending(x => x.f.Date))
            {
                if (!LoadBody(f, w.Li)) continue;
                f.DropBody();
                w.CareerDir = dir;
                w.CareerId = id;
                string bin = Path.Combine(dir, "career.bin");
                bool there = File.Exists(bin);
                w.KeepBin = there && ReadCareer(bin) == null;
                Say($"history: career c_{id:x8} (found by its own reading {f.Name}: {f.Tips.Same} newest newgens the same; its career.bin " +
                    $"{(!there ? "is missing" : w.KeepBin ? "can't be read" : "names other newgens")})");
                LoadHeads(w);
                return;
            }
            w.Locked = locked > 0;
            Say($"history: no career folder matches this save ({dirs.Count} checked) - " +
                (w.Locked ? $"{locked} history files can't be opened now, so no new one is made for this list" : "a new one is made at the first reading written"));
        }

        /// 1.0.1 (M5): the folder career.bin led to holds another career's readings. A few early newgens can be the same people
        /// in two careers, and career.bin's others are then just absent: on 18 Dec 2026 a list dated Nov 2024 matched (11 of 11)
        /// and took over a folder of Dec 2027 - Mar 2028 readings, whose own save no longer found it (it was read while FM was
        /// still making another career: BeforePublishCa's first day, N1, stops those now). FM gives some of the
        /// database's players other birth dates at every game start: 1.4% or more between two careers (the user's 6 careers,
        /// pair by pair), none at all within one. So: no reading of the folder is this line's, and the nearest ones (4) all
        /// differ in more than 0.5% of the players who aren't newgens (20 at least). An older save or a branch of the career
        /// has other or fewer newgens, but the same birth dates: still its folder. Can't be told (no reading, a locked one,
        /// GZip missing, hardly any of those players left): not another career, as before.
        static bool OtherCareer(Work w)
        {
            // (the oldest first: the baseline and WriteRule read that body anyway)
            foreach (var f in w.Files.Where(f => f.HeadOk).OrderBy(f => f.Date).ThenBy(f => f.Written).ToList())
                if (LoadBody(f, w.Li) || f.Unavailable) return false;
            var d = w.Ctx.Date ?? DateTime.MaxValue;
            Reading far = null;
            foreach (var f in w.Files.OrderBy(f => Math.Abs((f.Date - d).TotalDays)).Take(4))
            {
                LoadBody(f, w.Li);
                f.DropBody();   // (only its counts are used from here)
                if (f.Unavailable) return false;
                if (f.Body.DbShared == 0) continue;   // damaged (renamed .bad), or nobody left to compare
                if (f.Body.DbDobDiff < 20 || f.Body.DbDobDiff * 200L <= f.Body.DbShared) return false;
                far ??= f;
            }
            if (far == null) return false;
            Say($"history: c_{w.CareerId:x8} is another career's ({far.Name}: {far.Body.DbDobDiff:N0} of {far.Body.DbShared:N0} database players have another birth date) - not used for this save");
            return true;
        }

        /// 1.0.1 (M5): a folder's CA readings whose newest newgens are in this list as the same people (as many as a career
        /// match needs), newest name first; headers only (the caller checks the body). Any folder's: nothing is renamed or
        /// changed here. One that can't be opened now counts in locked: it could be the proof, so no new folder is made.
        static List<Reading> OwnReadings(string dir, ListIndex li, ref int locked)
        {
            var res = new List<Reading>();
            try
            {
                foreach (var path in Directory.GetFiles(dir, "*.nfs").OrderByDescending(p => p, StringComparer.Ordinal))
                {
                    if (!MonthName.IsMatch(Path.GetFileName(path))) continue;
                    Reading f;
                    try { f = ReadHead(path, out _); }
                    catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { locked++; continue; }
                    catch { continue; }
                    if (f == null) continue;
                    f.Tips = CheckTips(f, li);
                    if (!f.Tips.Ok || f.Tips.Same < EnoughSame(f.Tips.Present)) continue;
                    f.HeadOk = true;
                    f.Path = path;
                    f.Name = Path.GetFileName(path);
                    res.Add(f);
                }
            }
            catch { }
            return res;
        }

        /// The career folder's readings (headers only, line-checked by their tips): CA readings into w.Files, or with attr
        /// the attribute readings (.nfa) into w.AttrFiles.
        static void LoadHeads(Work w, bool attr = false)
        {
            foreach (var path in Directory.GetFiles(w.CareerDir, attr ? "*.nfa" : "*.nfs"))
            {
                string name = Path.GetFileName(path);
                var m = (attr ? AttrName : MonthName).Match(name);
                if (!m.Success) continue;
                Reading f;
                string bad;
                try { f = ReadHead(path, out bad, attr); }
                catch (Exception e) { Say($"history: {name} can't be read now ({e.GetType().Name}) - skipped"); continue; }
                if (f == null && bad == BadForeign) { SkipForeign(name); continue; }
                if (f == null) { Quarantine(path, name, bad); continue; }
                if (f.Date.Year != int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) || f.Date.Month != int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture))
                {
                    Quarantine(path, name, "its date isn't its name's month");
                    continue;
                }
                f.Path = path;
                f.Name = name;
                f.Tips = CheckTips(f, w.Li);
                f.HeadOk = f.Tips.Ok;
                (attr ? w.AttrFiles : w.Files).Add(f);
            }
        }

        static Reading ReadHead(string path, out string bad, bool attr = false)
        {
            byte[] b;
            long len;
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                len = fs.Length;
                int want = (int)Math.Min(len, 512);
                b = new byte[want];
                int got = 0;
                while (got < want)
                {
                    int r = fs.Read(b, got, want - got);
                    if (r <= 0) break;
                    got += r;
                }
                if (got < want) { bad = "truncated"; return null; }
            }
            var f = ParseHeader(b, b.Length, out bad, attr);
            if (f == null) return null;
            if (len != (long)f.HeadLen + f.BodyLen + TrailerLen) { bad = len < (long)f.HeadLen + f.BodyLen + TrailerLen ? "truncated" : "extra bytes"; return null; }
            return f;
        }

        /// Reads and checks a file's body once (BodyOk: it passed the body line check against this list).
        static bool LoadBody(Reading f, ListIndex li)
        {
            if (f.BodyChecked) return f.BodyOk;
            f.BodyChecked = true;
            byte[] all;
            try { all = File.ReadAllBytes(f.Path); }
            catch (Exception e)
            {
                f.Unavailable = true;   // can't be read now: not another save line, and never replaced
                Say($"history: {f.Name} can't be read now ({e.GetType().Name}) - skipped");
                return false;
            }
            var r = Decode(all, out string bad, out bool unavailable, f.IsAttr);
            if (r == null)
            {
                f.Unavailable = unavailable;
                if (unavailable && bad == BadForeign) SkipForeign(f.Name);
                else if (unavailable)
                {
                    if (!_gzipSkipLogged) Say("history: GZip isn't available - compressed readings are skipped this launch (kept on disk)");
                    _gzipSkipLogged = true;
                }
                else Quarantine(f.Path, f.Name, bad);
                return false;
            }
            f.Uid = r.Uid; f.Ca = r.Ca; f.Pa = r.Pa; f.DobY = r.DobY; f.DobD = r.DobD; f.Flags = r.Flags; f.Attr = r.Attr;
            f.Body = CheckBody(f, li);
            f.BodyOk = f.Body.Ok;
            if (!f.BodyOk)
            {
                Say($"history: skipped {f.Name} - another save line (newgens: {f.Body.NgShared:N0} shared, {f.Body.NgDobDiff:N0} different; " +
                    $"birth dates: {f.Body.DobDiff:N0} of {f.Body.Shared:N0} different)");
                f.DropBody();
            }
            return f.BodyOk;
        }

        /// A reading of another NFHub version: skipped and kept (logged once per file).
        static void SkipForeign(string name)
        {
            if (_badLogged.Add("foreign:" + name)) Say($"history: {name} is another NFHub version's reading - skipped, kept on disk");
        }

        static void Quarantine(string path, string name, string why)
        {
            try { File.Move(path, path + ".bad", true); } catch { }
            if (_badLogged.Add(name)) Say($"history: {name} is damaged ({why}) - renamed .bad");
        }

        /// Baseline candidates in the order they are tried, each with OnlySince. Dated at least 7 in-game days before
        /// the list (files dated after it are a later point of the career: never used, never touched) and passing the
        /// header line check. Window 0: oldest first (within its month the latest written first). Window W: the newest
        /// DATED up to D minus W months (+10 days) first (0.10.28: by date, not by when it was written - an older save
        /// loaded later wrote an older-dated reading after a newer one, and both are this line's past; the reading of an
        /// abandoned branch fails the line check against this list once either branch made new people), then if none
        /// passes, the younger ones oldest first (OnlySince).
        internal static List<(Reading f, bool onlySince)> Candidates(List<Reading> files, DateTime D, int months)
        {
            var c = files.Where(f => f.LineOk && f.Date <= D.AddDays(-MinGapDays)).ToList();
            static int MonthKey(Reading f) => f.Date.Year * 12 + f.Date.Month;
            IEnumerable<Reading> Asc(IEnumerable<Reading> s) => s.OrderBy(MonthKey).ThenByDescending(f => f.Written).ThenBy(f => f.Date);
            IEnumerable<Reading> Desc(IEnumerable<Reading> s) => s.OrderByDescending(f => f.Date).ThenByDescending(f => f.Written);
            if (months <= 0) return Asc(c).Select(f => (f, false)).ToList();
            var cutoff = D.AddMonths(-months).AddDays(SlackDays);
            return Desc(c.Where(f => f.Date <= cutoff)).Select(f => (f, false))
                .Concat(Asc(c.Where(f => f.Date > cutoff)).Select(f => (f, true))).ToList();
        }

        // ------------------------------------------------------------ before the list is published (index thread)

        public static string WhyOff => "CA history is off (config HubHistory)";
        public static string WhyNoFolder => "NFHub can't write its history folder";
        public static string WhyFewNewgens => "this save has too few newgens to be told apart from other saves";
        public static string WhyMisread => "the changes look wrong (FM update?)";
        public static string WhyFailed => "CA history failed for this list (see capa.log)";
        public static string WhySaveChanged => "another save was loaded while the list was read";
        internal static string WhyLocked => "a history file is in use by another program";   // 1.0.1 (S34)
        public static string WhyNoDate => MonthlyRead ? "waiting for FM's exact in-game date"
            : "waiting for FM's exact in-game date - press Read again once FM's date shows";
        /// 1.0.1 (N1): the list was read while FM still made the new game (HistState.NoDate).
        public static string WhySetUp => "this list was read while FM was still making the game - press Read again";
        /// 0.10.28, the intake radar (HistInfo.IntakeWhy) without an anchor: no reading of this save before this list's date.
        public static string WhyIntakeNone =>
            "Nothing to count from yet: NFHub needs a reading of this save from an earlier in-game day. Play on a day or more, " +
            "then press Read again (or load the save, or open NFHub in a new in-game month).";
        static string WhyNoEarlier(DateTime first) =>
            $"No earlier reading of this save yet: NFHub keeps about one CA reading per in-game month (first: {DateText(first)}). " +
            $"Changes show from {DateText(first.AddDays(MinGapDays))} once the list is read again (press Read again, or open NFHub in a " +
            "new in-game month) - or load an older save of this career once.";

        // 0.10.28, attribute changes (HistInfo.AttrWhy)
        public static string WhyAttrOff => "attribute changes are off (config HubHistory)";
        public static string WhyAttrFailed => "attribute changes failed for this list (see capa.log)";
        /// No attribute baseline yet: when attribute changes show. first: this save line's first attribute reading dated up
        /// to the list (null: none yet).
        internal static string WhyAttrNoEarlier(DateTime? first) => first.HasValue
            ? $"Attribute changes show from {DateText(first.Value.AddDays(MinGapDays))} (first attribute reading {DateText(first.Value)}) - press Read again or open NFHub then."
            : $"No attribute reading of this save yet: NFHub keeps one from the next list read; attribute changes show {MinGapDays} in-game days after it.";

        // ------------------------------------------------------------ the UI's lookups (main thread, O(1), no file access)

        /// Attribute k's (a MemReader.AttrOrder index) raw 1-100 value in the published list's attribute baseline
        /// (MemReader.Hist.AttrBaseDate) for this player; -1 when there is none, or when p isn't from the published list
        /// (a page of an older list). Never throws.
        public static int AttrThen(PlayerInfo p, int k)
        {
            if (p == null || !ReferenceEquals(MemReader.ByIndex(p.Index), p)) return -1;
            var h = MemReader.Hist;
            return h == null ? -1 : h.AttrThenRaw(p, k);
        }

        /// Attribute k's change since the attribute baseline on the 1-20 scale: Display(now) - Display(then), now =
        /// p.Rec.Attrs[k] (what the page shows), so it always agrees with the numbers beside it. PlayerInfo.NoChg when
        /// there is no then-value (AttrThen -1). Never throws.
        public static int AttrChange(PlayerInfo p, int k) => AttrChange(p, k, AttrThen(p, k));

        /// The same against a given HistInfo (no stale-list guard: h must be the HistInfo of p's own list).
        public static int AttrChange(HistInfo h, PlayerInfo p, int k) => AttrChange(p, k, h == null ? -1 : h.AttrThenRaw(p, k));

        static int AttrChange(PlayerInfo p, int k, int then)
        {
            var a = p?.Rec?.Attrs;
            if (then < 1 || a == null || (uint)k >= (uint)a.Length) return PlayerInfo.NoChg;
            return MemReader.Display(a[k]) - MemReader.Display((byte)then);
        }

        /// The harness: throw inside the attribute check once the rows are set (they must all go back to -1).
        internal static bool AttrFailForTests;
        /// The harness: runs between the CA part and the attribute part of BeforePublish (e.g. another save "loaded"
        /// there, so the attribute part's own generation check is tested). Null in the game.
        internal static Action BeforeAttrForTests;

        /// Matches the career, picks and checks the baseline and fills every player's PlayerInfo.CaChg (all at once, at
        /// the end: on any problem every player stays NoChg), then the attribute part (Attributes: AttrRow, AttrUp,
        /// AttrDown and HistInfo's Attr* values; on any problem of its own no player has a row and CA is untouched). The
        /// list publishes whatever this returns. work: what AfterPublish needs (null: nothing to write).
        public static HistInfo BeforePublish(List<PlayerInfo> list, Dictionary<int, PlayerInfo> byUid, ListRead ctx, out Work work)
        {
            var h = BeforePublishCa(list, byUid, ctx, out work);
            try
            {
                if (work != null && work.Li != null && ctx.Date.HasValue && (h.State == HistState.Changes || h.State == HistState.NoEarlier))
                {
                    BeforeAttrForTests?.Invoke();
                    Attributes(list, work, h, ctx.Date.Value);
                }
                else
                {
                    // the CA part stopped first (off, no folder or date, too few newgens, tripwire, another save, failed):
                    // its state and text, and no attribute reading is written either
                    h.AttrState = h.State == HistState.Changes || h.State == HistState.NoEarlier ? HistState.Failed : h.State;
                    if (work != null) work.AttrNoWrite = work.NoWrite ?? "no attribute check";
                    else if (h.Saved == -1) h.SetAttrSaved(-1, h.SaveWhy);
                }
            }
            catch (Exception e)
            {
                // Attributes never throws; this is the last guard of the publish
                h.AttrState = HistState.Failed;
                if (work != null) work.AttrNoWrite = "the attribute check failed";
                Say("history: attribute changes failed for this list - " + Scrub(e));
            }
            return h;
        }

        /// The CA part of BeforePublish (as before the attribute readings).
        static HistInfo BeforePublishCa(List<PlayerInfo> list, Dictionary<int, PlayerInfo> byUid, ListRead ctx, out Work work)
        {
            work = null;
            var h = new HistInfo { ListDate = ctx.Date, DateFrom = ctx.Date.HasValue ? ctx.DateFrom : 0, WindowMonths = Math.Max(0, ctx.Months), Partial = ctx.Partial };
            var t0 = DateTime.UtcNow;
            bool assigned = false;
            try
            {
                if (!ctx.Enabled) { h.State = HistState.Off; h.Why = WhyOff; h.SetSaved(-1, NotSaved(h.State)); return h; }
                Say(ctx.Date.HasValue
                    ? $"history: list date {ctx.Date.Value:yyyy-MM-dd} from {(ctx.DateFrom == 1 ? "FM's memory (the same before and after the read)" : "FM's top bar")}{(ctx.Partial ? " - the read ended early (partial): changes shown, nothing written" : "")}"
                    : "history: no exact in-game date for this list - no changes, nothing written");
                string root = Root();
                if (root == null) { h.State = HistState.NoFolder; h.Why = WhyNoFolder; h.SetSaved(-1, NotSaved(h.State)); return h; }
                // 1.0.1 (N1): FM still makes the game while its date is before the save's first day: such a list has no newgens of
                // its own yet and is no point of any career
                if (ctx.Start.HasValue && ctx.Date.HasValue && FromSetUp(ctx.Date.Value, ctx.Start.Value, ctx.OnScreen))
                {
                    Say($"history: this list ({ctx.Date.Value:yyyy-MM-dd}) is from before the save's first day ({ctx.Start.Value:yyyy-MM-dd}) - no changes, nothing written");
                    h.State = HistState.NoDate;
                    h.Why = WhySetUp;
                    h.SetSaved(-1, "read before the save's first day");
                    return h;
                }
                var li = IndexOf(list, byUid);
                if (li.Newgens < MinNewgens)
                {
                    h.State = HistState.FewNewgens;
                    h.Why = WhyFewNewgens;
                    Say($"history: {li.Newgens:N0} newgens - too few to tell this save apart from others: no changes, nothing written");
                    h.SetSaved(-1, NotSaved(h.State));
                    return h;
                }
                var w = new Work { Ctx = ctx, Li = li, Root = root };
                MatchCareer(w);   // 1.0.1 (M5): loads the folder's readings (headers) too: they say whose folder it is
                h.CareerId = w.CareerId;
                // 1.0.1 (N1): a reading of such a half-made list that an earlier NFHub wrote is left out (after the match: it still
                // helps to prove whose folder it is; the file stays)
                if (ctx.Start.HasValue) LeaveOutSetUp(w, w.Files, ctx.Start.Value, ctx.Date, "");
                var D = ctx.Date;
                var line = w.Files.Where(f => f.HeadOk && (!D.HasValue || f.Date <= D.Value)).ToList();
                h.Readings = new HistInfo.ReadingSet(line.Count, line.Count > 0 ? line.Min(f => f.Date) : (DateTime?)null, line.Count > 0 ? line.Max(f => f.Date) : (DateTime?)null);
                work = w;
                if (!D.HasValue) { h.State = HistState.NoDate; h.Why = WhyNoDate; w.NoWrite = "no exact in-game date"; return h; }
                var d0 = D.Value;
                if (w.CareerDir != null)
                {
                    int after = w.Files.Count(f => f.Date > d0), other = w.Files.Count(f => !f.HeadOk && f.Date <= d0);
                    int recent = w.Files.Count(f => f.HeadOk && f.Date <= d0 && f.Date > d0.AddDays(-MinGapDays));
                    int usable = w.Files.Count(f => f.HeadOk && f.Date <= d0.AddDays(-MinGapDays));
                    var worst = w.Files.Where(f => !f.HeadOk && f.Date <= d0).Select(f => f.Tips).DefaultIfEmpty().Max(t => t.Different + t.AboveAbsent);
                    Say($"history: {w.Files.Count} readings in c_{w.CareerId:x8}: {usable} usable, {after} dated after this list, " +
                        $"{other} another save line{(other > 0 ? $" (tips up to {worst} different or newer)" : "")}, {recent} too recent (under {MinGapDays} days)");
                }

                // the baseline
                Reading bl = null;
                bool onlySince = false;
                foreach (var (f, os) in Candidates(w.Files, d0, h.WindowMonths))
                {
                    if (!LoadBody(f, li)) continue;
                    bl = f;
                    onlySince = os;
                    break;
                }
                // the tripwire: the newest same-line reading at most 62 days old (also with no baseline: nothing misread is kept)
                foreach (var f in w.Files.Where(f => f.LineOk && f.Date <= d0 && (d0 - f.Date).TotalDays <= TripDays)
                                         .OrderByDescending(f => f.Date).ThenByDescending(f => f.Written))
                {
                    if (!LoadBody(f, li)) continue;
                    var (big, matched, p99) = Trip(f, li);
                    if (TripFires(big, matched))
                    {
                        Say($"history: the changes look wrong - {big:N0} of {matched:N0} players changed by {TripCa}+ CA since {f.Date:yyyy-MM-dd} (p99 |dCA| {p99}): no changes, nothing written (FM update?)");
                        h.State = HistState.Misread;
                        h.Why = WhyMisread;
                        w.NoWrite = $"tripwire (p99 |dCA| {p99})";
                        DropBodies(w);
                        return h;
                    }
                    break;
                }
                if (bl == null)
                {
                    h.State = HistState.NoEarlier;
                    h.Why = WhyNoEarlier(h.Readings.First ?? d0);
                    Say($"history: no earlier reading of this save line at least {MinGapDays} days older than this list - no changes yet");
                }
                else
                {
                    var deltas = Deltas(bl, li, h);
                    if (ctx.Gen != MemReader.Generation)
                    {
                        h.State = HistState.SaveChanged;
                        h.Why = WhySaveChanged;
                        w.NoWrite = "another save was loaded";
                        DropBodies(w);
                        return h;
                    }
                    assigned = true;
                    for (int i = 0; i < list.Count; i++) if (list[i] != null) list[i].CaChg = deltas[i];
                    h.BaseDate = bl.Date;
                    h.OnlySince = onlySince;
                    h.State = HistState.Changes;
                    Say($"history: baseline {bl.Date:yyyy-MM-dd} ({(h.WindowMonths == 0 ? "since first seen" : $"window {h.WindowMonths} month{(h.WindowMonths == 1 ? "" : "s")}{(onlySince ? ", none that old: the oldest" : "")}")}): " +
                        $"{h.InBoth:N0} in both, {h.Up:N0} up, {h.Down:N0} down, {h.NotInBase:N0} not in it, {h.Gone:N0} gone since, {h.DobMismatch:N0} date-of-birth mismatches, " +
                        $"newgen check {bl.Body.NgShared:N0} shared / {bl.Body.NgDobDiff:N0} different; {(DateTime.UtcNow - t0).TotalMilliseconds:0} ms");
                }
                // 0.10.28, the intake radar: its own reading (headers only), once the tripwire and the save check passed -
                // before WriteRule, which may replace this month's readings (not the ones the radar may use)
                if (ctx.Gen == MemReader.Generation) IntakeAnchor(w, h, d0);
                try { w.NoWrite = WriteRule(w, h); }
                catch (Exception e) { w.NoWrite = "the write check failed"; Say("history: the write check failed - " + Scrub(e)); }
                DropBodies(w);
                return h;
            }
            catch (Exception e)
            {
                if (assigned) foreach (var p in list) if (p != null) p.CaChg = PlayerInfo.NoChg;
                h.State = HistState.Failed;
                h.Why = WhyFailed;
                h.BaseDate = null;
                h.IntakeSince = null;   // 0.10.28: no intake radar from a failed check
                h.IntakeUid = 0;
                h.IntakeKnown = Array.Empty<int>();
                h.IntakeWhy = null;
                work = null;
                h.SetSaved(-1, NotSaved(h.State));
                Say("history: failed for this list - " + Scrub(e));
                return h;
            }
        }

        static void DropBodies(Work w) { foreach (var f in w.Files) f.DropBody(); }

        /// 1.0.1 (N1): whether a list of this date is from FM making the game. FM does that at its database's date: 30 Nov 2024 for
        /// a career from 13 Jul 2026, so a year or more before the first day it surely is. Nearer to it (28 Nov 2025 was seen too)
        /// only while no save is on screen: every career has its own first day (13 Jul 2026, 9 Feb 2026 for one from Norway), so
        /// one on screen before it was never seen, but should FM have such a career, it isn't left without a list.
        internal static bool FromSetUp(DateTime date, DateTime start, bool onScreen) =>
            date < start && (!onScreen || LongBefore(date, start));

        internal static bool LongBefore(DateTime date, DateTime start) => date <= start.AddYears(-1);

        /// 1.0.1 (N1, N8): the readings from before the save's first day are no part of the career: left out, never deleted. For a
        /// list that is itself from before that day only those from long before it, as in FromSetUp.
        static void LeaveOutSetUp(Work w, List<Reading> files, DateTime start, DateTime? list, string kind)
        {
            bool Before(Reading f) => list < start ? LongBefore(f.Date, start) : f.Date < start;   // (no exact date: the second)
            var old = files.Where(Before).ToList();
            if (old.Count == 0) return;
            files.RemoveAll(Before);
            foreach (var f in old) if (f.Path != null) w.LeftOut.Add(f.Path);
            Say($"history: {old.Count} {kind}reading{(old.Count == 1 ? "" : "s")} in c_{w.CareerId:x8} from before the save's first day ({start:yyyy-MM-dd}) left out " +
                $"({string.Join(", ", old.Take(3).Select(f => f.Date.ToString("yyyy-MM-dd")))}: read while FM was still making the game)");
        }

        /// The path of a new reading: <yyyy>-<MM>_<8 hex of the newest newgens>, or the next free number when a reading left out has
        /// that name (1.0.1, N8: one from the days before the first day in the same month; the number is only ever a name).
        static string NewPath(Work w, string dir, DateTime d, Reading r, string ext)
        {
            uint fp = TipsFp(r);
            string At() => Path.Combine(dir, $"{d.Year:D4}-{d.Month:D2}_{fp:x8}{ext}");
            while (w.LeftOut.Contains(At())) fp++;
            return At();
        }

        /// HistInfo.SaveWhy when there is nothing to write at all (no Work).
        internal static string NotSaved(HistState s) => s switch
        {
            HistState.Off => "the history is off",
            HistState.NoFolder => "no folder to keep readings in",
            HistState.FewNewgens => "too few newgens to tell this save apart",
            _ => "the history failed for this list",
        };

        /// Why this list's reading isn't written (null: it is). Rules: an exact date, a full read, at least 90% of the
        /// players of a same-line reading at most 45 days old, enough newgens (checked before), the tripwire passed
        /// (checked before), and one reading per month and line: a same-month reading of this line dated before this
        /// list is replaced, unless it is the line's first reading (kept: "since first seen" stays put). A reading of
        /// the same date, or a later one of this month (an older save loaded again), keeps it as it is. Every same-month
        /// reading has its body checked first: only one whose body proved this line is ever replaced (one that can't be
        /// read now - GZip missing, another NFHub version, locked - stays beside the new one).
        static string WriteRule(Work w, HistInfo h)
        {
            var ctx = w.Ctx;
            if (!ctx.Date.HasValue) return "no exact in-game date";
            if (ctx.Partial) return "partial read";
            if (w.Locked) return WhyLocked;   // 1.0.1 (S34): never a second folder for a career whose own can't be read now
            var D = ctx.Date.Value;
            var newest = w.Files.Where(f => f.LineOk && f.Date <= D && (D - f.Date).TotalDays <= SameLineDays)
                                .OrderByDescending(f => f.Date).ThenByDescending(f => f.Written).FirstOrDefault();
            if (newest != null && w.Li.Kept * 10L < newest.Players * 9L)
                return $"{100L * w.Li.Kept / Math.Max(1, newest.Players)}% of the last reading's players ({newest.Date:yyyy-MM-dd})";
            bool sameMon(Reading f) => f.Date.Year == D.Year && f.Date.Month == D.Month;
            foreach (var f in w.Files.Where(f => f.LineOk && sameMon(f)).ToList()) LoadBody(f, w.Li);
            var sameMonth = w.Files.Where(f => f.LineOk && sameMon(f)).ToList();
            if (sameMonth.Any(f => f.Date == D)) return "same date already kept";
            if (sameMonth.Any(f => f.Date > D)) return "a later reading of this month is kept";
            // the line's first reading: the oldest whose body proves the line (or can't be read now: then it may be)
            Reading first = null;
            foreach (var f in w.Files.Where(f => f.LineOk).OrderBy(f => f.Date).ThenBy(f => f.Written).ToList())
            {
                if (!f.BodyChecked) LoadBody(f, w.Li);
                if (f.LineOk) { first = f; break; }
            }
            if (first != null && sameMonth.Contains(first)) return "the first reading of this save is kept for its month";
            // 1.0.1 (N8): then the first one can be from FM's set-up, and the career's real first one be in this month
            if (sameMonth.Count > 0 && !ctx.Start.HasValue) return "this month's reading is kept: the save's first day isn't known";
            w.Replace = sameMonth.Where(f => f.BodyChecked && f.BodyOk && !f.Unavailable).ToList();
            return null;
        }

        // ------------------------------------------------------------ 0.10.28, the intake radar's anchor (index thread)

        /// HistInfo.IntakeSince / IntakeUid / IntakeKnown (no file write): of this save line's readings dated before this list
        /// (d0), the newest one dated before the 1st of d0's in-game month - or the line's first reading. WriteRule keeps about
        /// one reading per month and line (a newer list read replaces this month's earlier one) and never replaces the line's
        /// first, so the date the radar names holds for the whole month (the user's pick: "last month's reading") instead of
        /// moving past an intake at the next save load - unless an older save of this career, dated after the anchor and
        /// before this month, is read meanwhile (its reading replaces the anchor, or is newer than it). The line's first reading is found as WriteRule finds it (review 15 Dec round 2):
        /// the oldest whose body proves the line, or can't be read now. Readings dated after the list (a newer save of this career)
        /// are left out, as everywhere. Review 15 Dec: the chosen reading's body is loaded (LoadBody: its line check, and a
        /// damaged file is renamed .bad and skipped on this read as on every later one); one whose body is another save line's
        /// or damaged is passed over for the next older one. A body that can't be read now (GZip missing, file locked) still
        /// counts, by its header alone. Never throws.
        static void IntakeAnchor(Work w, HistInfo h, DateTime d0)
        {
            try
            {
                var month0 = new DateTime(d0.Year, d0.Month, 1);
                var before = w.Files.Where(f => f.LineOk && f.Date < d0 && f.MaxNewgenUid > 0).ToList();
                Reading first = null;
                foreach (var f in before.OrderBy(f => f.Date).ThenBy(f => f.Written))
                {
                    if (!f.BodyChecked) LoadBody(f, w.Li);
                    if (f.LineOk) { first = f; break; }
                }
                Reading a = null;
                int passed = 0;
                foreach (var f in before.Where(f => f.Date < month0 || ReferenceEquals(f, first))
                                        .OrderByDescending(f => f.Date).ThenByDescending(f => f.Written))
                {
                    if (LoadBody(f, w.Li) || f.Unavailable) { a = f; break; }
                    passed++;
                }
                if (a == null)
                {
                    h.IntakeWhy = WhyIntakeNone;
                    Say($"history: intake radar - no reading of this save line before {d0:yyyy-MM-dd} to count from ({before.Count} before it, {passed} passed over)");
                    return;
                }
                int uid = a.MaxNewgenUid;
                var known = new List<int>();
                if (a.Uid != null)
                    foreach (int u in a.Uid) if (u > uid) known.Add(u);   // the body is sorted by unique id
                known.Sort();
                var knownArr = known.ToArray();
                int above = 0;
                foreach (var p in w.Li.List)
                    if (p != null && p.Newgen && p.Uid > uid && Array.BinarySearch(knownArr, p.Uid) < 0) above++;
                h.IntakeSince = a.Date;
                h.IntakeUid = uid;
                h.IntakeKnown = knownArr;
                bool isFirst = ReferenceEquals(a, first) && a.Date >= month0;
                Say($"history: intake radar from {a.Date:yyyy-MM-dd} ({(isFirst ? "this save's first reading, kept for its month" : $"the newest reading before {MonthText(d0)}")}" +
                    $"; {before.Count} reading{(before.Count == 1 ? "" : "s")} before this list{(passed > 0 ? $", {passed} passed over" : "")}" +
                    $"{(a.Uid == null ? ", header only" : "")}): {above:N0} players with the newgen bit (men and women) above its newest newgen's unique id ({uid})" +
                    $"{(knownArr.Length > 0 ? $", {knownArr.Length:N0} of its own players above that id left out" : "")}");
            }
            catch (Exception e)
            {
                h.IntakeSince = null;
                h.IntakeUid = 0;
                h.IntakeKnown = Array.Empty<int>();
                h.IntakeWhy = "the intake radar failed for this list (see capa.log)";
                Say("history: intake radar failed for this list - " + Scrub(e));
            }
        }

        // ------------------------------------------------------------ 0.10.28, attribute changes (index thread)

        /// After the CA part (whose results it never changes): the attribute baseline - the attribute readings (.nfa) of
        /// this career, picked with the same Candidates (7 days at least, window HubChangeMonths) and line check as CA; only
        /// the chosen one is inflated - then every matched player's then-row (HistInfo.AttrThen, one shared array, and
        /// PlayerInfo.AttrRow / AttrUp / AttrDown, all set at once at the end) and whether this list's attribute reading
        /// is written (AttrWriteRule). Never throws: on any problem no player has a row (CA untouched) and none is written.
        static void Attributes(List<PlayerInfo> list, Work w, HistInfo h, DateTime d0)
        {
            var t0 = DateTime.UtcNow;
            bool assigned = false;
            w.AttrNoWrite = "the attribute check failed";
            try
            {
                var li = w.Li;
                if (w.CareerDir != null) LoadHeads(w, attr: true);
                if (w.Ctx.Start.HasValue) LeaveOutSetUp(w, w.AttrFiles, w.Ctx.Start.Value, w.Ctx.Date, "attribute ");   // 1.0.1 (N1)
                if (w.AttrFiles.Count > 0)
                {
                    int after = w.AttrFiles.Count(f => f.Date > d0), other = w.AttrFiles.Count(f => !f.HeadOk && f.Date <= d0);
                    int recent = w.AttrFiles.Count(f => f.HeadOk && f.Date <= d0 && f.Date > d0.AddDays(-MinGapDays));
                    int usable = w.AttrFiles.Count(f => f.HeadOk && f.Date <= d0.AddDays(-MinGapDays));
                    Say($"history: {w.AttrFiles.Count} attribute reading{(w.AttrFiles.Count == 1 ? "" : "s")} in c_{w.CareerId:x8}: {usable} usable, " +
                        $"{after} dated after this list, {other} another save line, {recent} too recent (under {MinGapDays} days)");
                }
                // the attribute baseline: the first candidate whose body passes the line check (the only one inflated, normally)
                Reading ab = null;
                bool onlySince = false;
                foreach (var (f, os) in Candidates(w.AttrFiles, d0, h.WindowMonths))
                {
                    if (!LoadBody(f, li)) continue;
                    ab = f;
                    onlySince = os;
                    break;
                }
                w.AttrBase = ab;
                if (ab == null)
                {
                    h.AttrState = HistState.NoEarlier;
                    Say($"history: no attribute reading of this save line at least {MinGapDays} days older than this list - no attribute changes yet");
                }
                else
                {
                    var s = AttrDeltas(ab, li);
                    ab.DropBody();
                    if (w.Ctx.Gen != MemReader.Generation)
                    {
                        h.AttrState = HistState.SaveChanged;
                        h.AttrWhy = WhySaveChanged;
                        w.AttrNoWrite = "another save was loaded";
                        return;
                    }
                    assigned = true;
                    for (int i = 0; i < list.Count; i++)
                    {
                        var p = list[i];
                        if (p == null) continue;
                        p.AttrRow = s.Rows[i];
                        p.AttrUp = s.Up[i];
                        p.AttrDown = s.Down[i];
                    }
                    if (AttrFailForTests) throw new InvalidOperationException("attribute check test failure");
                    h.AttrThen = s.Then;
                    h.AttrRowUid = s.RowUid;
                    h.AttrBaseDate = ab.Date;
                    h.AttrOnlySince = onlySince;
                    h.AttrInBoth = s.InBoth;
                    h.AttrChanged = s.Changed;
                    h.AttrNotInBase = s.NotIn;
                    h.AttrDobMismatch = s.Mismatch;
                    h.AttrGone = s.Gone;
                    h.AttrState = HistState.Changes;
                    Say($"history: attribute baseline {ab.Date:yyyy-MM-dd} ({(h.WindowMonths == 0 ? "since first seen" : $"window {h.WindowMonths} month{(h.WindowMonths == 1 ? "" : "s")}{(onlySince ? ", none that old: the oldest" : "")}")}) - " +
                        $"{s.InBoth:N0} players, {s.Changed:N0} with a change; {s.NotIn:N0} not in it, {s.Gone:N0} gone since, {s.Mismatch:N0} date-of-birth mismatches; " +
                        $"{(DateTime.UtcNow - t0).TotalMilliseconds:0} ms");
                }
                try { w.AttrNoWrite = AttrWriteRule(w, h); }
                catch (Exception e) { w.AttrNoWrite = "the attribute write check failed"; Say("history: the attribute write check failed - " + Scrub(e)); }
                // this line's first attribute reading up to the list; none yet and this list's to be written: this list's date
                // (AfterPublish takes it back if the write doesn't happen)
                h.AttrFirst = w.AttrFirstFile?.Date ?? (w.AttrNoWrite == null ? d0 : (DateTime?)null);
            }
            catch (Exception e)
            {
                if (assigned)
                    foreach (var p in list)
                        if (p != null) { p.AttrRow = -1; p.AttrUp = p.AttrDown = 0; }
                h.AttrThen = null;
                h.AttrRowUid = null;
                h.AttrBaseDate = null;
                h.AttrOnlySince = false;
                h.AttrInBoth = h.AttrChanged = h.AttrNotInBase = h.AttrDobMismatch = h.AttrGone = 0;
                h.AttrState = HistState.Failed;
                h.AttrWhy = WhyAttrFailed;
                w.AttrNoWrite = "the attribute check failed";
                w.AttrBase = null;
                Say("history: attribute changes failed for this list - " + Scrub(e));
            }
            finally
            {
                if (w.AttrFiles != null) foreach (var f in w.AttrFiles) f.DropBody();
            }
        }

        /// Why this list's attribute reading isn't written (null: it is). The CA gates - an exact date, a full read, at
        /// least 90% of the players of a same-line reading (CA or attribute) at most 45 days old; enough newgens, the
        /// tripwire, HubHistory on and the same save were checked before - and: window 0 (HubChangeMonths 0) only when
        /// this save line has no attribute reading dated up to the list yet (one per save line, even when the CA reading
        /// isn't written); window W > 0 also one per month, replacing a same-month one dated before the list whose body
        /// proved this line, never the line's first one. Sets w.AttrFirstFile (this line's first, null: none yet) before
        /// any write gate, so HistInfo.AttrFirst (and the note "Attribute changes show from ...") is right also when this
        /// list's reading isn't written (a partial read, under 90%: a review fix).
        static string AttrWriteRule(Work w, HistInfo h)
        {
            var ctx = w.Ctx;
            if (!ctx.Date.HasValue) return "no exact in-game date";
            var D = ctx.Date.Value;
            // this line's first attribute reading dated up to the list: the oldest whose body proves the line (or can't be
            // read now: then it may be). Bodies checked here are dropped at once (only the line check is kept).
            Reading first = null;
            foreach (var f in w.AttrFiles.Where(f => f.LineOk && f.Date <= D).OrderBy(f => f.Date).ThenBy(f => f.Written).ToList())
            {
                if (!f.BodyChecked) { LoadBody(f, w.Li); f.DropBody(); }
                if (f.LineOk) { first = f; break; }
            }
            w.AttrFirstFile = first;
            if (ctx.Partial) return "partial read";
            if (w.Locked) return WhyLocked;   // 1.0.1 (S34): it would make the folder
            var newest = w.Files.Concat(w.AttrFiles).Where(f => f.LineOk && f.Date <= D && (D - f.Date).TotalDays <= SameLineDays)
                                .OrderByDescending(f => f.Date).ThenByDescending(f => f.Written).FirstOrDefault();
            if (newest != null && w.Li.Kept * 10L < newest.Players * 9L)
                return $"{100L * w.Li.Kept / Math.Max(1, newest.Players)}% of the last reading's players ({newest.Date:yyyy-MM-dd})";
            if (first == null) return null;
            if (h.WindowMonths <= 0) return $"an attribute reading of this save is kept ({first.Date:yyyy-MM-dd})";
            bool sameMon(Reading f) => f.Date.Year == D.Year && f.Date.Month == D.Month;
            foreach (var f in w.AttrFiles.Where(f => f.LineOk && sameMon(f) && !f.BodyChecked).ToList()) { LoadBody(f, w.Li); f.DropBody(); }
            var sameMonth = w.AttrFiles.Where(f => f.LineOk && sameMon(f)).ToList();
            if (sameMonth.Any(f => f.Date == D)) return "same date already kept";
            if (sameMonth.Any(f => f.Date > D)) return "a later attribute reading of this month is kept";
            if (sameMonth.Contains(first)) return "the first attribute reading of this save is kept for its month";
            if (sameMonth.Count > 0 && !ctx.Start.HasValue) return "this month's attribute reading is kept: the save's first day isn't known";   // 1.0.1 (N8): as in WriteRule
            w.AttrReplace = sameMonth.Where(f => f.BodyChecked && f.BodyOk && !f.Unavailable).ToList();
            return null;
        }

        // ------------------------------------------------------------ after the list is published (index thread)

        /// Writes this list's reading (atomic tmp + move), career.bin and the retention rules, then (0.10.28) its attribute
        /// reading, which has rules of its own (WriteAttr: also when the CA reading isn't written). Never throws: an
        /// exception turns writes off for the launch (one log line; an attribute one only the attribute writes).
        public static void AfterPublish(HistInfo h, Work w, int gen)
        {
            if (h == null) return;
            if (w == null)
            {
                if (h.Saved == 0) h.SetSaved(-1, NotSaved(h.State));
                if (h.AttrSaved == 0) h.SetAttrSaved(-1, NotSaved(h.State));
                return;
            }
            try
            {
                WriteCa(h, w, gen);
                WriteAttr(h, w, gen);
            }
            finally
            {
                w.Li = null;
                w.Files = null;
                w.Replace = null;
                w.AttrFiles = null;
                w.AttrReplace = null;
                w.AttrFirstFile = w.AttrBase = null;
            }
        }

        /// The CA reading (.nfs) of AfterPublish, as before the attribute readings.
        static void WriteCa(HistInfo h, Work w, int gen)
        {
            try
            {
                if (w.NoWrite != null) { h.SetSaved(-1, w.NoWrite); Say("history: not written - " + w.NoWrite); return; }
                if (_writesOff) { h.SetSaved(-1, "writes are off for this launch"); return; }
                if (gen != MemReader.Generation) { h.SetSaved(-1, "another save was loaded"); Say("history: not written - another save was loaded"); return; }
                var t0 = DateTime.UtcNow;
                var D = w.Ctx.Date.Value;
                var r = FromList(w.Li, D, w.Ctx.DateFrom, w.Ctx.Image, w.Ctx.Stamp, DateTime.UtcNow.Ticks);
                bool gz = GzipOk();
                byte[] data = Encode(r, gz);
                string dir = w.CareerDir;
                uint id = w.CareerId;
                var low = LowestNewgens(w.Li);
                bool fresh = dir == null;
                if (fresh) (dir, id) = NewCareer(w.Root, low);
                else Directory.CreateDirectory(dir);   // 0.10.28: removed by hand since BeforePublish matched it
                if (!_tmpSwept) { _tmpSwept = true; SweepTmp(w.Root); SweepTmp(dir); }
                string path = NewPath(w, dir, D, r, ".nfs"), name = Path.GetFileName(path);
                if (File.Exists(path) && !w.Replace.Any(f => string.Equals(f.Path, path, StringComparison.OrdinalIgnoreCase)))
                {
                    h.SetSaved(-1, "a reading of that name is kept");
                    Say($"history: not written - {name} is kept as it is");
                    return;
                }
                if (gen != MemReader.Generation)
                {
                    if (fresh) RemoveCareer(dir);
                    h.SetSaved(-1, "another save was loaded");
                    Say("history: not written - another save was loaded");
                    return;
                }
                WriteAtomic(path, data);
                int replaced = 0;
                foreach (var f in w.Replace)
                {
                    if (string.Equals(f.Path, path, StringComparison.OrdinalIgnoreCase)) { replaced++; continue; }
                    try { File.Delete(f.Path); replaced++; } catch { }
                }
                // 1.0.1 (M5): career.bin rolls along one save line only. When no reading of the folder is this line's (an older
                // save or a branch of the career), the newgens it had stay in it: with this list's instead, the save that made
                // the folder would no longer be recognised. This line's next reading finds this one and rolls it on
                if (w.Known != null && w.Files.Count > 0 && !w.Files.Any(f => f.LineOk))
                    low = w.Known.Uid.Zip(w.Known.Hash, (u, hs) => (u, hs)).ToList();
                if (!w.KeepBin) WriteAtomic(Path.Combine(dir, "career.bin"), CareerBytes(id, DateTime.UtcNow.Ticks, low));
                if (fresh) { w.CareerDir = dir; w.CareerId = id; }   // 0.10.28: the attribute reading goes beside it
                if (fresh) CapCareers(w.Root, dir);
                // 0.10.28: retention counts from this list's date and never takes the reading just written; the readings
                // the FILTERS note counts are the ones still on disk
                var gone = Retention(dir, D, path, w.Ctx.Start, w.LeftOut);
                int removed = gone.Count;
                var kept = w.Files.Where(f => f.LineOk && f.Date <= D && !w.Replace.Contains(f) && !gone.Contains(f.Path)).Select(f => f.Date).Append(D).ToList();
                h.Readings = new HistInfo.ReadingSet(kept.Count, kept.Min(), kept.Max());
                if (h.CareerId == 0) h.CareerId = id;
                h.SetSaved(1, null);
                Say($"history: wrote c_{id:x8}/{name} - {r.Players:N0} players, {(data.Length + 1023) / 1024:N0} KB{(gz ? "" : " uncompressed")}, " +
                    $"{(DateTime.UtcNow - t0).TotalMilliseconds:0} ms{(replaced > 0 ? $" (replaces {replaced} earlier reading{(replaced == 1 ? "" : "s")} of this month)" : "")}");
                if (removed > 0) Say($"history: removed {removed} old file{(removed == 1 ? "" : "s")} ({KeepMonths}-month rule)");
            }
            catch (Exception e)
            {
                _writesOff = true;
                h.SetSaved(-1, "the write failed");
                Say("history: writes off for this launch - " + Scrub(e));
            }
        }

        /// The attribute reading (.nfa) of AfterPublish (index thread): written when AttrWriteRule allowed it (w.AttrNoWrite
        /// null), atomic tmp + move; then the attribute retention. HistInfo.AttrSaved / AttrFirst follow. Never throws: an
        /// exception turns the attribute writes off for the launch (the CA readings go on).
        static void WriteAttr(HistInfo h, Work w, int gen)
        {
            bool firstHere = w.AttrFirstFile == null;   // no attribute reading of this line up to the list: this one is the first
            try
            {
                if (w.AttrNoWrite != null) { NotAttr(h, w, w.AttrNoWrite, firstHere); return; }
                if (_writesOff || _attrWritesOff) { NotAttr(h, w, "writes are off for this launch", firstHere, log: false); return; }
                if (gen != MemReader.Generation) { NotAttr(h, w, "another save was loaded", firstHere); return; }
                var t0 = DateTime.UtcNow;
                var D = w.Ctx.Date.Value;
                var r = FromList(w.Li, D, w.Ctx.DateFrom, w.Ctx.Image, w.Ctx.Stamp, DateTime.UtcNow.Ticks, attrs: true);
                int without = w.Li.Kept - r.Players;
                if (r.Newgens < MinNewgens) { NotAttr(h, w, $"too few players with attributes ({without:N0} without)", firstHere); return; }
                bool gz = GzipOk();
                byte[] data = EncodeAttr(r, gz);
                string dir = w.CareerDir;
                uint id = w.CareerId;
                bool fresh = dir == null;   // only when the CA reading wasn't written either and there was no folder
                List<(int uid, uint hash)> low = null;
                if (fresh) { low = LowestNewgens(w.Li); (dir, id) = NewCareer(w.Root, low); }
                else Directory.CreateDirectory(dir);
                if (!_tmpSwept) { _tmpSwept = true; SweepTmp(w.Root); SweepTmp(dir); }
                string path = NewPath(w, dir, D, r, ".nfa"), name = Path.GetFileName(path);
                if (File.Exists(path) && !w.AttrReplace.Any(f => string.Equals(f.Path, path, StringComparison.OrdinalIgnoreCase)))
                {
                    NotAttr(h, w, "an attribute reading of that name is kept", firstHere, log: false);
                    Say($"history: attribute reading not written - {name} is kept as it is");
                    return;
                }
                if (gen != MemReader.Generation)
                {
                    if (fresh) RemoveCareer(dir);
                    NotAttr(h, w, "another save was loaded", firstHere);
                    return;
                }
                WriteAtomic(path, data);
                int replaced = 0;
                foreach (var f in w.AttrReplace)
                {
                    if (string.Equals(f.Path, path, StringComparison.OrdinalIgnoreCase)) { replaced++; continue; }
                    try { File.Delete(f.Path); replaced++; } catch { }
                }
                if (fresh)
                {
                    WriteAtomic(Path.Combine(dir, "career.bin"), CareerBytes(id, DateTime.UtcNow.Ticks, low));
                    w.CareerDir = dir;
                    w.CareerId = id;
                    if (h.CareerId == 0) h.CareerId = id;
                    CapCareers(w.Root, dir);
                }
                var gone = AttrRetention(w, dir, D, path, h.WindowMonths);
                if (firstHere) h.AttrFirst = D;
                h.SetAttrSaved(1, null);
                Say($"history: wrote c_{id:x8}/{name} - {r.Players:N0} players, {(data.Length + 1023) / 1024:N0} KB{(gz ? "" : " uncompressed")}, " +
                    $"{(DateTime.UtcNow - t0).TotalMilliseconds:0} ms{(replaced > 0 ? $" (replaces {replaced} earlier attribute reading{(replaced == 1 ? "" : "s")} of this month)" : "")}" +
                    $"{(without > 0 ? $"; {without:N0} players without attributes left out" : "")}");
                if (gone.Count > 0)
                    Say($"history: removed {gone.Count} old attribute reading{(gone.Count == 1 ? "" : "s")} (kept: the first, {(h.WindowMonths > 0 ? $"the newest {h.WindowMonths + 2} months, " : "")}later ones)");
            }
            catch (Exception e)
            {
                _attrWritesOff = true;
                NotAttr(h, w, "the write failed", firstHere, log: false);
                Say("history: attribute writes off for this launch - " + Scrub(e));
            }
        }

        /// This list's attribute reading isn't written: AttrSaved -1, and AttrFirst back to none when it was to be the first.
        static void NotAttr(HistInfo h, Work w, string why, bool firstHere, bool log = true)
        {
            h.SetAttrSaved(-1, why);
            if (firstHere) h.AttrFirst = null;
            if (log) Say("history: attribute reading not written - " + why);
        }

        /// Retention of the attribute readings after one dated D was written (justWritten). Kept: every one dated after D
        /// (a later point of the career, never touched), the folder's first month, this line's first one, the baseline in
        /// use and with window W > 0 the newest W + 2 months of this line up to D. Of the rest only those whose body proved
        /// THIS line go (stricter than the CA rule: at window 0 the other .nfa files up to D are other save lines'
        /// baselines). The 36-month CA rule never touches them. Without the save's first day nothing goes (as in Retention).
        /// Returns the paths deleted.
        internal static HashSet<string> AttrRetention(Work w, string dir, DateTime D, string justWritten, int months)
        {
            var gone = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var keys = new List<int>();
            foreach (var p in Directory.GetFiles(dir, "*.nfa"))
            {
                var m = AttrName.Match(Path.GetFileName(p));
                if (m.Success) keys.Add(int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) * 12 + int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) - 1);
            }
            if (keys.Count == 0 || w.AttrFiles == null || !w.Ctx.Start.HasValue) return gone;
            static int Key(DateTime d) => d.Year * 12 + d.Month - 1;
            int folderFirst = keys.Min(), dKey = Key(D);
            var files = w.AttrFiles.Where(f => f.Path != null && !string.Equals(f.Path, justWritten, StringComparison.OrdinalIgnoreCase) && File.Exists(f.Path)).ToList();
            var keepMonths = new HashSet<int>();
            if (months > 0)
                foreach (var k in files.Where(f => f.HeadOk && f.Date <= D).Select(f => Key(f.Date)).Append(dKey).Distinct().OrderByDescending(k => k).Take(months + 2))
                    keepMonths.Add(k);
            foreach (var f in files)
            {
                int key = Key(f.Date);
                if (f.Date > D || key == folderFirst || ReferenceEquals(f, w.AttrFirstFile) || ReferenceEquals(f, w.AttrBase) || keepMonths.Contains(key)) continue;
                if (!f.HeadOk) continue;   // another save line's: never touched
                if (!f.BodyChecked) { LoadBody(f, w.Li); f.DropBody(); }
                if (!(f.BodyChecked && f.BodyOk && !f.Unavailable)) continue;
                try { File.Delete(f.Path); gone.Add(f.Path); } catch { }
            }
            return gone;
        }

        static void WriteAtomic(string path, byte[] data)
        {
            string tmp = path + ".tmp";
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                fs.Write(data, 0, data.Length);
                fs.Flush(true);
            }
            File.Move(tmp, path, true);
        }

        /// A new career folder (c_ + FNV-1a of its lowest newgens' fingerprints; the next free number on a clash).
        /// AfterPublish applies the 20-folder rule once its first reading is written (CapCareers).
        static (string dir, uint id) NewCareer(string root, List<(int uid, uint hash)> low)
        {
            uint id = FnvOffset;
            foreach (var (u, hs) in low) { id = FnvInt(id, u); id = FnvInt(id, unchecked((int)hs)); }
            string dir = Path.Combine(root, $"c_{id:x8}");
            for (int i = 0; i < 1000 && Directory.Exists(dir); i++) { id++; dir = Path.Combine(root, $"c_{id:x8}"); }
            Directory.CreateDirectory(dir);
            Say($"history: new career folder c_{id:x8}");
            return (dir, id);
        }

        /// The 20-folder rule: the folders whose career.bin was written longest ago go (never current). 0.10.28: a folder
        /// whose career.bin is there but can't be read (another NFHub version's, damaged, locked) is skipped and kept, as
        /// such readings are; one without a career.bin ranks by its newest file. Too few to remove: the cap waits (logged).
        internal static void CapCareers(string root, string current)
        {
            var dirs = Directory.GetDirectories(root, "c_*").Where(d => CareerName.IsMatch(Path.GetFileName(d))).ToList();
            if (dirs.Count <= MaxCareers) return;
            var ranked = new List<(string dir, long updated)>();
            int skipped = 0;
            foreach (var d in dirs)
            {
                if (string.Equals(d, current, StringComparison.OrdinalIgnoreCase)) continue;
                string bin = Path.Combine(d, "career.bin");
                long updated;
                if (File.Exists(bin))
                {
                    var c = ReadCareer(bin);
                    if (c == null) { skipped++; continue; }
                    updated = c.Updated;
                }
                else updated = NewestWrite(d);
                ranked.Add((d, updated));
            }
            var old = ranked.OrderBy(x => x.updated).Take(dirs.Count - MaxCareers).Select(x => x.dir).ToList();
            foreach (var d in old) RemoveCareer(d);
            Say($"history: removed {old.Count} save histor{(old.Count == 1 ? "y" : "ies")} written longest ago ({MaxCareers}-folder rule)" +
                (skipped > 0 ? $"; {skipped} folder{(skipped == 1 ? "" : "s")} with a career.bin NFHub can't read now kept" : "") +
                (old.Count < dirs.Count - MaxCareers ? $"; {dirs.Count - old.Count} folders kept, over the {MaxCareers}" : ""));
        }

        /// UTC ticks of the newest NFHub file of a career folder (0: none).
        static long NewestWrite(string dir)
        {
            long t = 0;
            try
            {
                foreach (var f in Directory.GetFiles(dir))
                {
                    string n = Path.GetFileName(f);
                    if (n != "career.bin" && !MonthName.IsMatch(n) && !AttrName.IsMatch(n)) continue;
                    t = Math.Max(t, File.GetLastWriteTimeUtc(f).Ticks);
                }
            }
            catch { }
            return t;
        }

        /// Deletes only NFHub's own files of a career folder (0.10.28: attribute readings too), then the folder if it is empty.
        static void RemoveCareer(string dir)
        {
            foreach (var f in Directory.GetFiles(dir))
            {
                string n = Path.GetFileName(f);
                string core = n.EndsWith(".bad", StringComparison.Ordinal) ? n.Substring(0, n.Length - 4)
                            : n.EndsWith(".tmp", StringComparison.Ordinal) ? n.Substring(0, n.Length - 4) : n;
                if (core == "career.bin" || MonthName.IsMatch(core) || AttrName.IsMatch(core)) { try { File.Delete(f); } catch { } }
            }
            try { if (Directory.GetFileSystemEntries(dir).Length == 0) Directory.Delete(dir, false); } catch { }
        }

        /// Retention after a write dated D (0.10.28: counted from D, not from the folder's newest month, so an older save
        /// of the career - another branch, or one loaded on purpose - builds a history of its own): kept are every month
        /// after D's (a later point of the career: never touched), the newest 36 months up to D's, and the folder's first
        /// month (1.0.1, N1: also the first one not before the save's first day, a reading left out not counted); older readings go, never justWritten.
        /// Without that day (an FM build NFHub doesn't know) nothing goes (1.0.1, N8): the folder's first month can be a reading
        /// from FM's set-up, and the career's real first one would be deleted; the next write that knows the day catches up. Only
        /// names <yyyy>-<MM>_<8 hex>.nfs are ever deleted. Returns the paths deleted.
        internal static HashSet<string> Retention(string dir, DateTime D, string justWritten, DateTime? start = null, HashSet<string> leftOut = null)
        {
            var gone = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var files = new List<(string path, int key)>();
            foreach (var p in Directory.GetFiles(dir, "*.nfs"))
            {
                var m = MonthName.Match(Path.GetFileName(p));
                if (!m.Success) continue;
                files.Add((p, int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) * 12 + int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) - 1));
            }
            if (files.Count == 0) return gone;
            int dKey = D.Year * 12 + D.Month - 1;
            var upToD = files.Select(x => x.key).Where(k => k <= dKey).Distinct().OrderByDescending(k => k).ToList();
            if (upToD.Count <= KeepMonths || !start.HasValue) return gone;
            int sKey = start.Value.Year * 12 + start.Value.Month - 1;
            var keep = new HashSet<int>(upToD.Take(KeepMonths))
            {
                files.Min(x => x.key),
                files.Where(x => x.key >= sKey && leftOut?.Contains(x.path) != true).Select(x => x.key).DefaultIfEmpty(sKey).Min()
            };
            foreach (var (p, key) in files)
            {
                if (key > dKey || keep.Contains(key) || string.Equals(p, justWritten, StringComparison.OrdinalIgnoreCase)) continue;
                try { File.Delete(p); gone.Add(p); } catch { }
            }
            return gone;
        }

        /// Leftover *.tmp files (a write cut off) older than 10 minutes; once per launch, at the first write.
        static void SweepTmp(string dir)
        {
            try
            {
                foreach (var f in Directory.GetFiles(dir, "*.tmp"))
                    if ((DateTime.UtcNow - File.GetLastWriteTimeUtc(f)).TotalMinutes > 10) { try { File.Delete(f); } catch { } }
            }
            catch { }
        }

        /// An exception for capa.log without paths or the Windows user name (file errors: their type and code only).
        static string Scrub(Exception e) =>
            Scrub(e is IOException || e is UnauthorizedAccessException ? $"{e.GetType().Name} 0x{e.HResult:X8}" : e.ToString());

        internal static string Scrub(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            try
            {
                foreach (var p in new[] { _root, _primary, _fallback,
                             Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                             Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) })
                    if (!string.IsNullOrEmpty(p)) s = s.Replace(p, "<folder>", StringComparison.OrdinalIgnoreCase);
                string u = Environment.UserName;
                if (!string.IsNullOrEmpty(u) && u.Length >= 3) s = s.Replace(u, "<user>", StringComparison.OrdinalIgnoreCase);
            }
            catch { }
            return s;
        }

        // ------------------------------------------------------------ main thread

        static float _nextTick, _stillSince = -1, _sessionAt = -1000f, _lastTrigger = -1000f;
        static bool _sessionPending;
        static DateTime? _lastExact;
        static int _cmpVer = -1, _catchupVer = -1, _tickErrs;

        /// Game.Tick, after GameDate.TickUi (main thread, every frame; works every 5 s): (a) once per list, FM's memory
        /// date against its top-bar date (settles the memory day's base); (b) only with config HubHistoryMonthlyRead: a
        /// list read at the in-game month turn (date still for 10 s, at most every 10 minutes, not in the first minute
        /// after a save change), and (c) once per list read without an exact date, a read once FM's date is known.
        public static void MainTick(float now, DateTime? today, bool fromFm)
        {
            try
            {
                if (now < _nextTick) return;
                _nextTick = now + 5f;
                if (_sessionPending) { _sessionPending = false; _sessionAt = now; }
                var h = MemReader.Hist;
                if (h == null) return;
                int ver = MemReader.IndexVersion;
                DateTime? exact = null;
                long addr = MemReader.GameDateAddr();
                if (addr != 0)
                {
                    if (MemReader.ReadGameDateAt(addr, out int y, out int d)) exact = ToDate(y, d);
                    if (fromFm && today.HasValue && exact.HasValue && _cmpVer != ver)
                    {
                        _cmpVer = ver;
                        int diff = (int)(exact.Value - today.Value.Date).TotalDays;
                        Say(diff == 0
                            ? $"history: FM's memory date {exact.Value:yyyy-MM-dd} = top-bar date {today.Value:yyyy-MM-dd}"
                            : $"history: FM's memory date {exact.Value:yyyy-MM-dd} differs from its top-bar date {today.Value:yyyy-MM-dd} by {diff} day{(Math.Abs(diff) == 1 ? "" : "s")}");
                    }
                }
                else if (fromFm && today.HasValue) exact = today.Value.Date;
                if (exact != _lastExact) { _lastExact = exact; _stillSince = now; }
                if (!MonthlyRead || !Enabled || h.State == HistState.Off) return;
                if (!exact.HasValue || now - _stillSince < 10f || now - _sessionAt < 60f || now - _lastTrigger < 600f) return;
                string why;
                bool catchUp = !h.ListDate.HasValue;
                if (catchUp)
                {
                    if (_catchupVer == ver) return;
                    why = "CA history: FM's date is known now";
                }
                else
                {
                    var l = h.ListDate.Value;
                    if (l.Year == exact.Value.Year && l.Month == exact.Value.Month) return;
                    why = $"new in-game month ({MonthText(exact.Value)}): CA history";
                }
                if (MemReader.ForceReread(why, out _))
                {
                    _lastTrigger = now;
                    if (catchUp) _catchupVer = ver;
                }
                // refused (under 2 minutes old, being read): the next tick tries again
            }
            catch (Exception e) { if (_tickErrs++ < 3) Say("history: tick failed - " + Scrub(e)); }
        }

        /// GameRefs.NoteSession, next to MemReader.NewSession (main thread): another save, MainTick starts over.
        public static void ResetSession()
        {
            _sessionPending = true;
            _lastExact = null;
            _stillSince = -1;
            _lastTrigger = -1000f;
            _cmpVer = _catchupVer = -1;
        }

        /// The UI's "Read again" button (main thread, from a click): reads the player list again now. False with why it
        /// didn't ("the list was read under 2 minutes ago (again in 75 s)", "the list is being read already", "no player
        /// list yet"). Never throws.
        public static bool ReadAgain(out string why)
        {
            why = null;
            try
            {
                if (MemReader.ForceReread("Read again (NFHub)", out string refused)) return true;
                why = refused ?? "the list can't be read again now";
                return false;
            }
            catch (Exception e)
            {
                why = "the list can't be read again now";
                try { Say("history: Read again failed - " + Scrub(e)); } catch { }
                return false;
            }
        }
    }
}
