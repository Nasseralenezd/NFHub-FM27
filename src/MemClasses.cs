using System;
using System.Collections.Generic;
using System.Text;

namespace FM27CAPA
{
    /// 0.10.25: players of another FM class ("player + staff" people).
    ///
    /// FM keeps an older player who also has a staff side (a coaching career being planned) as an object of another
    /// class: ACTUAL_PLAYER_AND_NON_PLAYER instead of ACTUAL_PLAYER. Found 13 Dec 2026, read-only, on FM27 27.2.0, in a
    /// friend's Dec 2027 save. It held 10,184 of them, mostly born 1988-1997 (Eric Dier, Messi, Xhaka, Laporte,
    /// Stones, Son, De Gea...). NFHub knew one player type only, so they were in no list.
    ///
    /// Their person part (P+0x08 index .. P+0xA8 contract) is the player's. Their player part (positions,
    /// attributes, CA/PA, team, form record) is the same data, 0xF8 further below P: positions at P-0x230, team at
    /// P-0x250, form record at P-0x278. This held for 10,182 of the 10,184 objects; contracts point back to P (7,491
    /// of 7,491). The staff side sits where a staff member's does (P-0x100..P).
    ///
    /// The distance comes from FM's C++ run-time type information, not a constant:
    /// - The type pointer at P+0 is a vtable. Its entry -1 points to a "complete object locator":
    ///   signature 1 at +0, where the person part sits in the whole object at +4, and at +0x0C / +0x10 / +0x14
    ///   the class's type descriptor, class hierarchy and the locator itself (offsets from the module start).
    /// - ACTUAL_PLAYER keeps its person part at +0x288. ACTUAL_PLAYER_AND_NON_PLAYER has ACTUAL_PLAYER at +0 and its
    ///   person part at +0x380, 0xF8 further on.
    /// - Any class built on the player type this way counts. VIRTUAL_PLAYER (placeholders born 1900) and
    ///   RETIRED_PERSON_* are not built on it, so they don't.
    static partial class MemReader
    {
        const int MaxPlayerShift = 0x400;
        static readonly object _shiftLock = new();
        /// Type pointer -> how far below P the player part sits, against the player type (_shiftsFor). 0 = the player
        /// type, -1 = not a player. Computed once per type (type pointers live as long as FM does).
        static readonly Dictionary<long, int> _shifts = new();
        static long _shiftsFor;
        static string _playerClass;
        static int _playerClassOffset;

        /// How far below P an object of this type keeps the player part, against the player type: 0 for the player type
        /// (and a class built on it without extra data), e.g. 0xF8 for "player + staff" people, -1 when it isn't a player
        /// (or before the player type is known).
        /// Reads FM's type information the first time a type is seen; any thread.
        internal static int PlayerShift(long type)
        {
            long pt = _typePtr;
            if (type == 0 || pt == 0) return -1;
            if (type == pt) return 0;
            lock (_shiftLock)
            {
                if (_shiftsFor != pt) { _shifts.Clear(); _shiftsFor = pt; _playerClass = ClassOf(pt, out _playerClassOffset); }
                if (_shifts.TryGetValue(type, out int s)) return s;
                s = -1;
                int offset = 0;
                string name = _playerClass == null ? null : ClassOf(type, out offset);
                if (name != null)
                {
                    int at = BaseAt(type, _playerClass);
                    int d = offset - at - _playerClassOffset;
                    if (at >= 0 && d >= 0 && d <= MaxPlayerShift && (d & 7) == 0) s = d;
                    if (s >= 0) Q($"mem: {Pretty(name)} people are players too: player data 0x{s:X} further down (type {type:X}, {Pretty(_playerClass)} at 0x{_playerClassOffset:X}, this class at 0x{offset:X})");
                }
                if (s >= 0 || _shifts.Count < 4096) _shifts[type] = s;   // player classes always; "not a player" up to a cap
                return s;
            }
        }

        /// The shift of a type already looked at (no memory reads): -1 when unknown or not a player.
        internal static int KnownShift(long type)
        {
            long pt = _typePtr;
            if (type == 0 || pt == 0) return -1;
            if (type == pt) return 0;
            lock (_shiftLock) return _shiftsFor == pt && _shifts.TryGetValue(type, out int s) ? s : -1;
        }

        /// The player type's FM class name (e.g. "ACTUAL_PLAYER"), or null when FM's type information isn't readable.
        internal static string PlayerClassName { get { lock (_shiftLock) return _shiftsFor == _typePtr && _playerClass != null ? Pretty(_playerClass) : null; } }

        /// A player's record in the player type's layout: [P-Pre, P+0x90). For "player + staff" people the player part
        /// ([P-Pre, P)) is read from 'shift' further down; the person part is where it always is. shift: 0 for the
        /// player type (and for anything else: the type check in Parse decides), the distance for another player class.
        static bool ReadPlayerRec(long p, byte[] rec, out int shift)
        {
            shift = 0;
            if (!ReadRec(p, rec)) return false;
            int s = PlayerShift(BitConverter.ToInt64(rec, OffType));
            if (s <= 0) return true;
            shift = s;
            return Read(p - s - Pre, rec, Pre);
        }

        /// How far below P this person's player part sits (reads the type at P): 0 for the player type or anything unknown.
        internal static int ShiftAt(long p)
        {
            int s = PlayerShift(ReadI64(p));
            return s > 0 ? s : 0;
        }

        /// The RTTI class name behind a type pointer (".?AVACTUAL_PLAYER@db@@") and where the object's part with that
        /// pointer sits in the whole object; null when unreadable.
        static string ClassOf(long vtable, out int offset)
        {
            offset = 0;
            if (vtable < 0x10000 || (vtable & 7) != 0) return null;
            long col = ReadI64(vtable - 8);
            var b = new byte[24];
            if (col < 0x10000 || (col & 3) != 0 || !Read(col, b, 24) || BitConverter.ToInt32(b, 0) != 1) return null;
            long image = col - BitConverter.ToUInt32(b, 20);
            offset = BitConverter.ToInt32(b, 4);
            var name = CString(image + BitConverter.ToUInt32(b, 12) + 0x10);
            return name != null && name.StartsWith(".?A", StringComparison.Ordinal) ? name : null;
        }

        /// Where the base class 'baseName' sits in an object of this type (its displacement, non-virtual bases only), or -1.
        static int BaseAt(long vtable, string baseName)
        {
            long col = ReadI64(vtable - 8);
            var b = new byte[24];
            if (col < 0x10000 || !Read(col, b, 24) || BitConverter.ToInt32(b, 0) != 1) return -1;
            long image = col - BitConverter.ToUInt32(b, 20);
            long hier = image + BitConverter.ToUInt32(b, 16);
            var h = new byte[16];
            if (!Read(hier, h, 16)) return -1;
            int n = BitConverter.ToInt32(h, 8);
            long arr = image + BitConverter.ToUInt32(h, 12);
            if (n < 1 || n > 64) return -1;
            var e = new byte[4];
            var d = new byte[20];
            for (int i = 1; i < n; i++)   // entry 0 is the class itself
            {
                if (!Read(arr + 4L * i, e, 4)) return -1;
                long desc = image + BitConverter.ToUInt32(e, 0);
                if (!Read(desc, d, 20)) return -1;
                if (CString(image + BitConverter.ToUInt32(d, 0) + 0x10) != baseName) continue;
                int mdisp = BitConverter.ToInt32(d, 8), pdisp = BitConverter.ToInt32(d, 12);
                return pdisp == -1 && mdisp >= 0 ? mdisp : -1;
            }
            return -1;
        }

        static string CString(long a)
        {
            var b = new byte[128];
            if (!Read(a, b, b.Length)) return null;
            int n = Array.IndexOf(b, (byte)0);
            return n <= 0 ? null : Encoding.ASCII.GetString(b, 0, n);
        }

        /// ".?AVACTUAL_PLAYER_AND_NON_PLAYER@db@@" -> "ACTUAL_PLAYER_AND_NON_PLAYER"
        static string Pretty(string rtti)
        {
            if (rtti == null) return "?";
            string s = rtti.StartsWith(".?AV", StringComparison.Ordinal) || rtti.StartsWith(".?AU", StringComparison.Ordinal) ? rtti.Substring(4) : rtti;
            int at = s.IndexOf('@');
            return at > 0 ? s.Substring(0, at) : s;
        }
    }
}
