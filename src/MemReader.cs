using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace FM27CAPA
{
    /// One player's record as stored by FM27's native game database.
    public class PlayerRecord
    {
        public int CA, PA, PerceivedPA;
        public byte[] Attrs;      // 54 raw values, 1-100 (displayed = (raw + 2) / 5)
        public byte[] Positions;  // 15 position ratings, 1-20 (order: MemReader.PosNames)
        public int DobDay, DobYear; // day-of-year (1-based) and year of birth
        /// FM's own caches (0.9.9): best role fit in and out of possession (P-0x15, P-0x14) and the natural role's bit (P-0xF).
        public byte BestIp, BestOop, NaturalRole;
        /// 0.10.22: FM made him during the save, a newgen (person +0x18 bit 0x08, MemReader.OffNewgen).
        public bool Newgen;
    }

    /// Reads true CA / PA / attributes straight from the game's player records.
    ///
    /// Layout around a player's person object P (FM27, verified live on two players, two sessions):
    ///   P-0x138  15 x byte position ratings (1-20)
    ///   P-0x129  54 x byte attributes       (1-100, FM database order)
    ///   P-0x024  int16  Current Ability
    ///   P-0x022  int16  Potential Ability
    ///   P-0x013  byte   perceived PA (matches the game's PerceivedPotentialAbility)
    ///   P+0x000  type pointer (same for every player)
    ///   P+0x008  int32  internal index      (= the game's person "Index", slot in the person table)
    ///   P+0x00C  int32  unique ID           (= the game's "UniqueId", repeated at +0x010)
    ///   P+0x040  ptr -> len-prefixed UTF-8 full name (optional)
    ///   P+0x050  ptr -> ptr -> len-prefixed UTF-8 first name
    ///   P+0x058  ptr -> ptr -> len-prefixed UTF-8 last name
    ///   P+0x060  ptr -> ptr -> len-prefixed UTF-8 common name (optional)
    ///   P+0x088  int16 day-of-year, int16 year: date of birth
    ///
    /// The person table (array of object pointers, roughly in internal-index order) lives on the
    /// heap, so its address is found once per session by a background scan. Slot != index in
    /// general: FM closes gaps when people are removed (later entries shift by 1, 2...) and moves
    /// a few entries out of order, so every player is mapped by its stored index and unique id to
    /// its object (objects don't move) by one pass over the whole table region. All reads use
    /// ReadProcessMemory on our own process: a bad address fails the read instead of crashing FM.
    static partial class MemReader
    {
        // header, relative to P
        const int HdrType = 0x00, HdrIndex = 0x08, HdrUid = 0x0C, AttrsBeforeP = 0x129;
        // record buffer = bytes [P-Pre, P+0x90)
        const int Pre = 0x140;
        const int OffType = Pre + 0x00, OffIndex = Pre + 0x08, OffUid = Pre + 0x0C, OffUid2 = Pre + 0x10;
        const int OffPositions = Pre - 0x138, OffAttrs = Pre - AttrsBeforeP, OffCA = Pre - 0x24, OffPA = Pre - 0x22, OffPerceived = Pre - 0x13;
        const int OffDob = Pre + 0x88;
        const int RecLen = Pre + 0x90;

        public static readonly string[] PosNames = { "GK", "SW", "DL", "DC", "DR", "DM", "ML", "MC", "MR", "AML", "AMC", "AMR", "ST", "WBL", "WBR" };

        /// 0.10.14: FM writes a person's unique id twice (+0x0C and +0x10), but the people it makes during a game (youth
        /// intakes, 14,246 of them in the user's save in Apr 2027, born 2010-2011) have 0 at +0x10. Both count.
        /// 0.10.25: some people FM made itself carry a number of 2,100,000,000 or more at +0x10 instead
        /// (6,349 newgens in a friend's Dec 2027 save, Max Dowman among them; never seen on a database player).
        /// Those count too. FM's own UniqueId is the +0x0C one (Mateo Mora: 2002044989, his +0x10 2100053689).
        internal const int MadeIdFloor = 2_100_000_000;
        internal static bool SecondUidOk(int uid, int uid2) => uid2 == uid || (uid > 0 && (uid2 == 0 || uid2 >= MadeIdFloor));

        static bool ReadRec(long p, byte[] rec) => Read(p - Pre, rec, RecLen);
        public const int AttrCount = 54;

        public static readonly string[] AttrOrder =
        {
            "Crossing", "Dribbling", "Finishing", "Heading", "LongShots", "Marking", "Movement", "Passing",
            "PenaltyTaking", "Tackling", "Vision", "Handling", "AerialReach", "CommandOfArea", "Communication",
            "Kicking", "Throwing", "Anticipation", "Decisions", "OneOnOnes", "Positioning", "Reflexes", "FirstTouch",
            "Technique", "LeftFoot", "RightFoot", "Flair", "Corners", "Teamwork", "WorkRate", "LongThrows",
            "Eccentricity", "RushingOut", "TendencyToPunch", "Acceleration", "FreeKicks", "Strength", "Stamina",
            "Pace", "JumpingReach", "Leadership", "Dirtiness", "Balance", "Bravery", "Consistency", "Aggression",
            "Agility", "ImportantMatches", "InjuryProneness", "Versatility", "NaturalFitness", "Determination",
            "Composure", "Concentration",
        };
        public static readonly Dictionary<string, int> AttrIndex = BuildIndex();
        static Dictionary<string, int> BuildIndex()
        {
            var d = new Dictionary<string, int>();
            for (int i = 0; i < AttrOrder.Length; i++) d[AttrOrder[i]] = i;
            return d;
        }

        public enum Status { Idle, Searching, Ready, Failed }
        static volatile Status _status = Status.Idle;
        public static Status State => _status;

        static long _base, _typePtr;
        static long _scanLo;          // start of the memory region holding the table (all of it is scanned)
        static readonly ConcurrentQueue<string> _log = new();
        static int _lookups, _failedLookups;

        // ------------------------------------------------------------ win32

        [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool ReadProcessMemory(IntPtr h, IntPtr addr, byte[] buf, IntPtr size, out IntPtr read);
        [DllImport("kernel32.dll")] static extern IntPtr VirtualQueryEx(IntPtr h, IntPtr addr, out MBI mbi, IntPtr len);
        static IntPtr VirtualQuery(IntPtr addr, out MBI mbi, IntPtr len) => VirtualQueryEx(Self, addr, out mbi, len);
        [StructLayout(LayoutKind.Sequential)]
        struct MBI { public IntPtr BaseAddress, AllocationBase; public uint AllocationProtect; public ushort PartitionId; public IntPtr RegionSize; public uint State, Protect, Type; }

        /// Process to read (our own; the test harness points it at a running FM).
        public static IntPtr Self = GetCurrentProcess();

        static bool Read(long addr, byte[] buf, int len)
        {
            if (addr <= 0x10000) return false;
            return ReadProcessMemory(Self, (IntPtr)addr, buf, (IntPtr)len, out var r) && (long)r == len;
        }

        static long ReadI64(long addr)
        {
            var b = new byte[8];
            return Read(addr, b, 8) ? BitConverter.ToInt64(b, 0) : 0;
        }

        static IEnumerable<(long b, long size)> HeapRegions()
        {
            long a = 0x10000;
            while (a < 0x7FFFFFFFFFFF)
            {
                if (VirtualQuery((IntPtr)a, out var m, (IntPtr)Marshal.SizeOf<MBI>()) == IntPtr.Zero) yield break;
                long b = (long)m.BaseAddress, s = (long)m.RegionSize;
                if (s <= 0) yield break;
                bool rw = m.State == 0x1000 && m.Type == 0x20000 && (m.Protect & 0x100) == 0 &&
                          (m.Protect & (0x04 | 0x08 | 0x40 | 0x80)) != 0;
                if (rw) yield return (b, s);
                a = b + s;
            }
        }

        // ------------------------------------------------------------ record validation

        static PlayerRecord Parse(byte[] r, int wantIndex, int wantUid)
        {
            if (wantIndex >= 0 && BitConverter.ToInt32(r, OffIndex) != wantIndex) return null;
            if (wantUid > 0 && (BitConverter.ToInt32(r, OffUid) != wantUid || !SecondUidOk(wantUid, BitConverter.ToInt32(r, OffUid2)))) return null;
            if (_typePtr != 0 && KnownShift(BitConverter.ToInt64(r, OffType)) < 0) return null;   // 0.10.25: or a player of another class, read into this layout (MemClasses.cs)
            for (int i = 0; i < 15; i++) { byte p = r[OffPositions + i]; if (p < 1 || p > 20) return null; }
            for (int i = 0; i < AttrCount; i++) { byte v = r[OffAttrs + i]; if (v < 1 || v > 100) return null; }
            int ca = BitConverter.ToInt16(r, OffCA), pa = BitConverter.ToInt16(r, OffPA);
            if (ca < 1 || ca > 200 || pa < -200 || pa > 200) return null;
            var rec = new PlayerRecord
            {
                CA = ca, PA = pa, PerceivedPA = r[OffPerceived],
                BestIp = r[Pre - 0x15], BestOop = r[Pre - 0x14], NaturalRole = r[Pre - 0xF],
                DobDay = BitConverter.ToInt16(r, OffDob), DobYear = BitConverter.ToInt16(r, OffDob + 2),
                Newgen = (r[Pre + OffNewgen] & NewgenBit) != 0,   // 0.10.22
                Attrs = new byte[AttrCount], Positions = new byte[15],
            };
            Array.Copy(r, OffAttrs, rec.Attrs, 0, AttrCount);
            Array.Copy(r, OffPositions, rec.Positions, 0, 15);
            return rec;
        }

        // ------------------------------------------------------------ one-time discovery (background)

        public static void Begin(int uid, int index, int[] attrs24)
        {
            if (_status != Status.Idle || uid <= 0) return;
            _status = Status.Searching;
            _attempts++;
            int ep = _epoch;
            var t = new Thread(() => Discover(uid, index, attrs24, ep)) { IsBackground = true, Name = "FM27CAPA-scan", Priority = ThreadPriority.BelowNormal };
            t.Start();
        }

        /// A log line from any thread (Log.W has no lock): written by Pump on the main thread. 0.10.28: internal (History).
        internal static void Q(string s) => _log.Enqueue(s);

        // A discovery publishes its result (or its failure) under this lock, and only if no other
        // save was loaded since it started (NewSession bumps _epoch under the same lock).
        static readonly object _pubLock = new();
        static int _epoch;

        static void Discover(int uid, int index, int[] attrs24, int ep)
        {
            var t0 = DateTime.UtcNow;
            try
            {
                Q($"mem: searching for player object (uid {uid}, index {index})");
                const int CH = 16 << 20;
                var buf = new byte[CH + 32];   // largest read: CH + 24 (attribute sequence)
                var h = GCHandle.Alloc(buf, GCHandleType.Pinned);
                long bufLo = (long)h.AddrOfPinnedObject(), bufHi = bufLo + buf.Length;
                try
                {
                    // 1) the object: [uid] at +0x0C (and uid or 0 at +0x10: 0.10.14, youth players FM made during the game),
                    // object 8-aligned, validated as a player record
                    var pat = BitConverter.GetBytes(uid);
                    var objects = new List<long>();
                    var rec = new byte[RecLen];
                    foreach (var (rb, rs) in HeapRegions())
                    {
                        if (rb < bufHi && rb + rs > bufLo) continue; // skip our own scan buffer
                        for (long off = 0; off < rs; off += CH)
                        {
                            int len = (int)Math.Min(Math.Min((long)CH + 8, rs - off), buf.Length);
                            if (!ReadProcessMemory(Self, (IntPtr)(rb + off), buf, (IntPtr)len, out var got)) continue;
                            var span = new ReadOnlySpan<byte>(buf, 0, (int)got);
                            int pos = 0;
                            while (pos < span.Length)
                            {
                                int i = span.Slice(pos).IndexOf(pat);
                                if (i < 0) break;
                                long addr = rb + off + pos + i;
                                long obj = addr - HdrUid;
                                if ((obj & 7) == 0 && ReadRec(obj, rec) && Parse(rec, -1, uid) != null)
                                {
                                    objects.Add(obj);
                                    Q($"mem: candidate object {obj:X} index {BitConverter.ToInt32(rec, OffIndex)} type {BitConverter.ToInt64(rec, OffType):X}");
                                }
                                pos += i + 4;
                            }
                        }
                    }
                    bool uidVerified = objects.Count > 0;
                    if (objects.Count == 0 && attrs24 != null)
                    {
                        Q("mem: unique id not found at +0x0C; trying attribute sequence");
                        foreach (var o in FindByAttributes(attrs24, buf, bufLo, bufHi))
                        {
                            if (!ReadRec(o, rec)) continue;
                            Q($"mem: attribute match object {o:X}: stored index {BitConverter.ToInt32(rec, OffIndex)} uid {BitConverter.ToInt32(rec, OffUid)} (game said index {index} uid {uid})");
                            objects.Add(o);
                        }
                    }
                    if (objects.Count == 0) { Fail("no player object with that unique id", ep); return; }

                    // 2) the table: a pointer to the object at table + index*8, validated by sampling
                    long bestBase = 0, bestType = 0, bestAt = 0; int bestScore = 0, bestIdx = -1;
                    foreach (var obj in objects)
                    {
                        if (!ReadRec(obj, rec)) continue;
                        int idx = BitConverter.ToInt32(rec, OffIndex);
                        long type = BitConverter.ToInt64(rec, OffType);
                        var ppat = BitConverter.GetBytes(obj);
                        foreach (var (rb, rs) in HeapRegions())
                        {
                            if (rb < bufHi && rb + rs > bufLo) continue;
                            for (long off = 0; off < rs; off += CH)
                            {
                                int len = (int)Math.Min(Math.Min((long)CH + 8, rs - off), buf.Length);
                                if (!ReadProcessMemory(Self, (IntPtr)(rb + off), buf, (IntPtr)len, out var got)) continue;
                                var span = new ReadOnlySpan<byte>(buf, 0, (int)got);
                                int pos = 0;
                                while (pos < span.Length)
                                {
                                    int i = span.Slice(pos).IndexOf(ppat);
                                    if (i < 0) break;
                                    long at = rb + off + pos + i;
                                    if ((at & 7) == 0)
                                    {
                                        long tb = at - (long)idx * 8;
                                        int score = ScoreTable(tb, idx);
                                        Q($"mem: table candidate base {tb:X} (entry {at:X}) score {score}/40");
                                        if (score > bestScore) { bestScore = score; bestBase = tb; bestType = type; bestIdx = idx; bestAt = at; }
                                    }
                                    pos += i + 8;
                                }
                            }
                        }
                    }
                    if (bestScore < 20) { Fail($"no person table found (best score {bestScore}/40)", ep); return; }

                    var (regLo, regHi) = RegionOf(bestAt);
                    if (regLo == 0) { Fail("person table region not readable", ep); return; }
                    lock (_pubLock)
                    {
                        if (ep != _epoch)
                        {
                            _bootstrapping = false;
                            _status = Status.Idle;
                            Q("mem: table found for the previous save - discarded");
                            return;
                        }
                        _typePtr = bestType;
                        _base = bestBase;
                        _scanLo = regLo;
                        _uidVerified = uidVerified;
                        _indexOffsetKnown = index >= 0;
                        _indexOffset = index >= 0 ? bestIdx - index : 0;
                        Interlocked.Increment(ref _generation);
                        // 0: found by attributes, so this uid can't locate the table on its own (early start)
                        LastUid = uidVerified ? uid : 0; LastIndex = uidVerified ? bestIdx : -1;
                        _bootstrapping = false;
                        _status = Status.Ready;
                    }
                    Q($"mem: READY table {bestBase:X} (region {regLo:X}, {(regHi - regLo) / 8} slots) type {bestType:X} score {bestScore}/40 in {(DateTime.UtcNow - t0).TotalSeconds:0.0}s");
                    Q($"mem: keys - unique id {(uidVerified ? "matches the game's UniqueId" : "DOES NOT match the game's UniqueId (using index)")}, " +
                      $"index offset {(_indexOffsetKnown ? _indexOffset.ToString() : "unknown")} (stored {bestIdx} vs game {index})");
                }
                finally { h.Free(); }
            }
            catch (Exception e) { Fail(e.ToString(), ep); }
        }

        static IEnumerable<long> FindByAttributes(int[] v, byte[] buf, long bufLo, long bufHi)
        {
            const int CH = 16 << 20;
            int n = v.Length;
            var found = new List<long>();
            var rec = new byte[RecLen];
            foreach (var (rb, rs) in HeapRegions())
            {
                if (rb < bufHi && rb + rs > bufLo) continue;
                for (long off = 0; off < rs; off += CH)
                {
                    int len = (int)Math.Min(Math.Min((long)CH + n, rs - off), buf.Length);
                    if (!ReadProcessMemory(Self, (IntPtr)(rb + off), buf, (IntPtr)len, out var got)) continue;
                    int g = (int)got;
                    for (int i = 0; i + n <= g && i < CH; i++)   // starts at CH+ belong to the next chunk
                    {
                        int k = 0;
                        while (k < n) { int d = buf[i + k] - 5 * v[k]; if (d < -2 || d > 2) break; k++; }
                        if (k < n) continue;
                        long obj = rb + off + i + AttrsBeforeP;
                        if ((obj & 7) == 0 && ReadRec(obj, rec) && Parse(rec, -1, -1) != null) found.Add(obj);
                    }
                }
            }
            return found;
        }

        /// How many of 40 sampled slots near idx point to an object whose stored index equals the slot.
        static int ScoreTable(long tb, int idx)
        {
            int score = 0;
            var hdr = new byte[16];
            for (int d = 1; d <= 40; d++)
            {
                int k = idx + (d % 2 == 0 ? d * 37 : -d * 29);
                if (k < 0) k = idx + d;
                long p = ReadI64(tb + (long)k * 8);
                if (p == 0) continue;
                if (Read(p, hdr, 16) && BitConverter.ToInt32(hdr, HdrIndex) == k) score++;
            }
            return score;
        }

        /// The run of committed, readable memory around an address within its allocation, capped
        /// at 4 million slots (32 MB). VirtualQuery only reports from the queried page onwards, so
        /// the allocation is walked from its start. Asked again on every index build: the table's
        /// memory grows when FM adds people.
        static (long lo, long hi) RegionOf(long addr)
        {
            int sz = Marshal.SizeOf<MBI>();
            if (addr <= 0x10000 || VirtualQuery((IntPtr)addr, out var m, (IntPtr)sz) == IntPtr.Zero || m.State != 0x1000) return (0, 0);
            long ab = (long)m.AllocationBase, cur = ab, runLo = -1, lo = 0, hi = 0;
            for (int guard = 0; guard < 4096; guard++)
            {
                if (VirtualQuery((IntPtr)cur, out var r, (IntPtr)sz) == IntPtr.Zero || (long)r.AllocationBase != ab) break;
                long rb = (long)r.BaseAddress, re = rb + (long)r.RegionSize;
                if (re <= rb) break;
                bool ok = r.State == 0x1000 && (r.Protect & 0x100) == 0 && (r.Protect & (0x02 | 0x04 | 0x08 | 0x20 | 0x40 | 0x80)) != 0;
                if (ok) { if (runLo < 0) runLo = rb; }
                else runLo = -1;
                if (ok && addr >= runLo && addr < re) { lo = runLo; hi = re; }
                else if (lo != 0) break;   // the run holding addr has ended
                cur = re;
            }
            if (lo == 0) return (0, 0);
            if (hi - lo > 4_000_000L * 8) lo = Math.Max(lo, (addr & ~7L) - 2_000_000L * 8);
            return (lo, Math.Min(hi, lo + 4_000_000L * 8));
        }

        static void Fail(string why, int ep)
        {
            lock (_pubLock)
            {
                if (ep != _epoch)
                {
                    // the search was for the previous save: not this save's failure
                    _bootstrapping = false;
                    _status = Status.Idle;
                    Q("mem: search for the previous save ended - discarded (" + why + ")");
                    return;
                }
                if (_bootstrapping)
                {
                    _bootstrapping = false;
                    _status = Status.Idle;
                    Q("mem: remembered player not found yet (" + why + ")");
                    return;
                }
                _status = Status.Failed;
                Q("mem: FAILED - " + why);
            }
        }

        // ------------------------------------------------------------ lookups (main thread)

        static readonly byte[] _rec = new byte[RecLen];

        static bool _uidVerified, _indexOffsetKnown;
        static int _indexOffset, _attempts;
        static int _generation;
        /// Bumped on every successful discovery and on every invalidation; background work and
        /// published data carry the generation they belong to.
        public static int Generation => Volatile.Read(ref _generation);
        public static int Attempts => _attempts;
        static volatile bool _disabled;
        /// Why the self-check switched the reader off (0.10.13: shown in NFHub's status line).
        public static string DisabledWhy { get; private set; }

        /// The layout self-check failed: stop for this session (no retries, no index).
        public static void LayoutWrong(string why)
        {
            _disabled = true;
            DisabledWhy = why;
            _status = Status.Failed;
            _attempts = 99;
            Interlocked.Increment(ref _generation);
            DropIndex();
            Log.W("mem: DISABLED - " + why);
        }

        /// After a failed discovery: allow another attempt (with a different player).
        public static void Retry()
        {
            if (_status == Status.Failed) _status = Status.Idle;
        }

        /// The table moved or was freed (new players, another save loaded): find it again.
        public static void Invalidate(string why)
        {
            if (_status != Status.Ready) return;
            Log.W("mem: re-discovering - " + why);
            _status = Status.Idle;
            _attempts = 0;
            Interlocked.Increment(ref _generation);   // a running index build sees this and stops
            DropIndex();
            _base = 0;
            _scanLo = 0;
        }

        /// Another save was loaded: whatever was found belongs to the old one. Unlike Invalidate
        /// this also revives a reader that gave up (its candidates were the old save's players).
        public static void NewSession()
        {
            if (_disabled) return;
            Status st;
            lock (_pubLock)
            {
                _epoch++;        // a search still running for the old save can no longer publish or fail
                st = _status;
            }
            _attempts = 0;       // the new save gets its own attempts (main thread only)
            DropSpareUids();     // 0.10.13: the old save's players must not locate the new table (its memory may linger)
            if (st == Status.Ready) Invalidate("another save loaded");
            else if (st == Status.Failed) _status = Status.Idle;
            // Searching: the running search turns Idle when it ends
        }

        /// Whether a lookup miss means the person really isn't a player in this table. Not before
        /// this table's index (index/uid -> object maps) exists: a miss may only mean "not at the slot
        /// its index suggests". Not against an index over a minute old either: people FM added since
        /// (youth intake, newgens) aren't in it, so the table is re-read first (about 1 s, background).
        /// Main thread only.
        public static bool MissIsFinal
        {
            get
            {
                var s = CurrentSnap();
                if (s == null) return false;
                if (RereadMinutes <= 0) return true;   // the list is read only when a save is loaded: no newer one comes
                if ((DateTime.UtcNow - s.BuiltAt).TotalSeconds < 60) return true;
                RefreshIndexIfOlderThan(60);   // no-op while a build is running
                return false;
            }
        }

        /// quietMiss (1.0.1, S29): a miss is expected (FM's manager has no player object) - not logged, not one of the 15.
        public static PlayerRecord Lookup(int index, int uid, bool quietMiss = false)
        {
            if (_status != Status.Ready) return null;
            PlayerRecord r = null;
            // the stored index to expect; without a verified unique id the index must be known to line up
            int want = index >= 0 && (_uidVerified || _indexOffsetKnown) ? index + (_indexOffsetKnown ? _indexOffset : 0) : -1;
            int wantUid = _uidVerified ? uid : -1;
            if (want >= 0 || wantUid > 0)
            {
                // fast path: the slot its index suggests (right wherever no one before it was removed)
                if (want >= 0) r = AtSlot(_base + (long)want * 8, want, wantUid);
                // otherwise the full index knows where the object is
                if (r == null)
                {
                    var s = CurrentSnap();
                    PlayerInfo pi = null;
                    if (s != null && wantUid > 0) s.ByUid.TryGetValue(wantUid, out pi);
                    if (s != null && pi == null && want >= 0) s.ByIndex.TryGetValue(want, out pi);
                    if (pi != null) r = AtObj(pi.Ptr, want, wantUid);
                }
            }
            if (r == null && quietMiss) return null;   // 1.0.1 (S29)
            _lookups++;
            if (r == null) _failedLookups++;
            if (_lookups <= 15 || (r == null && _failedLookups <= 15))
                Log.W($"mem lookup index {index} uid {uid}: {(r == null ? "not found" : $"CA {r.CA} PA {r.PA} (perceived {r.PerceivedPA})")}");
            return r;
        }

        /// 0.10.28, the player page's live numbers (HubDetail): his record read now from his object (the list's Ptr), checked
        /// against the list's stored index and unique id, shift-aware like IndexStillReadable; null when the object no
        /// longer reads as him or there is no ready table. Main thread only: AtObj reads into the shared _rec. Parse copies
        /// what it keeps into a new record with arrays of its own, so the caller may keep it (no counters, no log: not a
        /// Lookup).
        internal static PlayerRecord ReadNow(PlayerInfo p)
        {
            if (p == null || p.Ptr == 0 || _disabled || _status != Status.Ready) return null;
            return AtObj(p.Ptr, p.Index, p.Uid);
        }

        static PlayerRecord AtSlot(long slotAddr, int wantIndex, int wantUid)
        {
            if (_scanLo == 0 || slotAddr < _scanLo) return null;
            long p = ReadI64(slotAddr);
            return p == 0 ? null : AtObj(p, wantIndex, wantUid);
        }

        /// The record of the object at P, if it is the player we expect (index and/or unique id).
        static PlayerRecord AtObj(long p, int wantIndex, int wantUid)
        {
            if (p == 0 || !ReadPlayerRec(p, _rec, out _)) return null;   // 0.10.25: "player + staff" people too
            if (!SecondUidOk(BitConverter.ToInt32(_rec, OffUid), BitConverter.ToInt32(_rec, OffUid2))) return null;
            return Parse(_rec, wantIndex, wantUid);
        }

        /// Called from the main thread every frame: forwards background log lines.
        public static void Pump()
        {
            TakeListed();   // 1.0.1 (M4): the contract end dates the listings pass read (MemIndex.cs)
            while (_log.TryDequeue(out var s)) Log.W(s);
        }

        public static int Display(byte raw) => Math.Max(1, (raw + 2) / 5);

        // test-harness access
        public static long TableBase => _base;
        public static bool ReadMem(long addr, byte[] buf, int len) => Read(addr, buf, len);
    }
}
