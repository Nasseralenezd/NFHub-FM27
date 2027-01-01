using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using FM.GamePlugin;
using Il2CppInterop.Runtime.InteropTypes;
using SI.Bindable;
using SI.Bindable.Reference.Core;
using SI.Core;
using SI.Interop;
using UnityEngine;

namespace FM27CAPA
{
    /// One person (player) the mod is showing.
    public class PersonData
    {
        public string Id;
        public string Label;            // name once known, for logs
        public TypedValue Src;          // private copy of the PersonReference value
        public InteropReference Ref;    // the person reference (ids)
        public int Uid = -1, Index = -1, Age = -1;
        public float UidAt = -1;
        public PlayerRecord Rec;        // true values from the game database (memory)
        public int CA = -1, PA = -1;    // -1 = loading, -2 = not available
        public int Version;             // bumps whenever anything changes
        public float LastUse, MemReadAt = -100;
        public int MemFails, MemGen = -1, MemIdx = -1;
        public int Session;             // FM session (save) the reference belongs to
        public bool MissCounted;        // already counted toward "12 players in a row not found"
        public bool NotPlayer;          // 0.10.19: the data tree's first person (FM's human manager): never used to find the player table
        public readonly Dictionary<string, string> Vals = new();
        public readonly HashSet<string> Requested = new();
        public readonly List<Bindings.Key> Keys = new();
        public readonly List<object> Callbacks = new();
        public bool LoggedCandidates;
    }

    /// Finds people in the UI's data tree, asks the game for their ids through its
    /// binding system, and reads their true CA / PA / attributes from game memory.
    static partial class Game
    {
        // ------------------------------------------------------------ subsystems

        static BindingSubsystem _b;
        public static BindingSubsystem B
        {
            get
            {
                if (_b is null) _b = FindSub<BindingSubsystem>();
                return _b;
            }
        }

        internal static T Sub<T>() where T : Il2CppObjectBase => FindSub<T>();

        static T FindSub<T>() where T : Il2CppObjectBase
        {
            try
            {
                var list = GameSubsystems.s_subsystems;
                if (list is null) return null;
                for (int i = 0; i < list.Count; i++)
                {
                    var s = list[i];
                    if (s is null) continue;
                    var c = s.TryCast<T>();
                    if (!(c is null)) return c;
                }
            }
            catch (Exception e) { Log.Err("FindSub " + typeof(T).Name, e); }
            return null;
        }

        static Il2CppSystem.Object _owner;
        public static Il2CppSystem.Object Owner => _owner ??= new Il2CppSystem.Object();

        // ------------------------------------------------------------ identifier names

        public static readonly Dictionary<uint, string> PropNames = new();
        public static readonly Dictionary<string, uint> PropIds = new();
        public static readonly Dictionary<uint, string> RefNames = new();
        static bool _namesLoaded;

        public static void LoadNames()
        {
            if (_namesLoaded) return;
            try
            {
                var ps = PropertyIdentifierSet.Instance;
                var rs = ReferenceIdentifierSet.Instance;
                if (ps is null || rs is null) return;
                foreach (var kv in ps.m_idToInfo)
                {
                    var n = kv.Value?.Name;
                    if (n == null) continue;
                    PropNames[kv.Key] = n;
                    PropIds[n] = kv.Key;
                }
                foreach (var kv in rs.m_idToInfo)
                    if (kv.Value?.Name != null) RefNames[kv.Key] = kv.Value.Name;
                _namesLoaded = PropNames.Count > 0;
                Log.W($"names loaded: {PropNames.Count} properties, {RefNames.Count} reference types");
            }
            catch (Exception e) { Log.Err("LoadNames", e); }
        }

        public static string PN(uint id) { LoadNames(); return PropNames.TryGetValue(id, out var n) ? n : "#" + id; }
        public static string RN(uint id) { LoadNames(); return RefNames.TryGetValue(id, out var n) ? n : "#" + id; }

        // ------------------------------------------------------------ references

        public static InteropReference AsRef(TypedValue tv)
        {
            if (tv is null) return null;
            try
            {
                if (tv.IsNull) return null;
                var o = tv.Get();
                if (o is null) return null;
                return o.TryCast<InteropReference>();
            }
            catch { return null; }
        }

        public static bool IsPerson(InteropReference r)
        {
            if (r is null) return false;
            try { return RN(r.ID.id) == "person"; } catch { return false; }
        }

        public static string DescribeRef(InteropReference r)
        {
            if (r is null) return "null";
            var sb = new StringBuilder();
            try { sb.Append(RN(r.ID.id)); } catch { sb.Append('?'); }
            try
            {
                var l = r.m_id;
                if (!(l is null))
                {
                    sb.Append('{');
                    for (int i = 0; i < l.Count; i++)
                    {
                        var pr = l[i];
                        if (i > 0) sb.Append(',');
                        uint id = pr.m_id;
                        if (PropNames.TryGetValue(id, out var b)) sb.Append(b);
                        else if (RefNames.TryGetValue(id, out var a)) sb.Append(a);
                        else sb.Append(id);
                        sb.Append('=').Append(pr.m_value);
                    }
                    sb.Append('}');
                }
            }
            catch { }
            return sb.ToString();
        }

        /// The value at a binding node, or under one of its children
        /// (e.g. "Player", "Person", "binding"), that is a person reference.
        public static TypedValue FindPersonValue(IReadOnlyNode node, int depth, out InteropReference r, out IReadOnlyNode at)
        {
            r = null; at = null;
            if (node is null) return null;
            TypedValue v = null;
            try { v = node.Value; } catch { }
            var ir = AsRef(v);
            if (IsPerson(ir)) { r = ir; at = node; return v; }
            if (depth <= 0) return null;

            IReadOnlyNode child = null;
            try { child = node.FirstChild; } catch { }
            var others = new List<IReadOnlyNode>();
            int guard = 0;
            while (!(child is null) && guard++ < 64)
            {
                string n = null;
                try { n = child.Name; } catch { }
                if (n == "Player" || n == "Person" || n == "binding")
                {
                    var hit = FindPersonValue(child, 0, out r, out at);
                    if (!(hit is null)) return hit;
                }
                else others.Add(child);
                try { child = child.NextSibling; } catch { break; }
            }
            if (depth >= 2)
                foreach (var c in others)
                {
                    var hit = FindPersonValue(c, depth - 1, out r, out at);
                    if (!(hit is null)) return hit;
                }
            return null;
        }

        /// 1.0.1 (N4): the person in a binding node's child named "Player", or null.
        public static TypedValue PlayerUnder(IReadOnlyNode node, out InteropReference r, out IReadOnlyNode at)
        {
            r = null; at = null;
            IReadOnlyNode c = null;
            try { c = node?.FirstChild; } catch { }
            for (int guard = 0; !(c is null) && guard < 64; guard++)
            {
                string n = null;
                try { n = c.Name; } catch { }
                if (n == "Player") return FindPersonValue(c, 0, out r, out at);
                try { c = c.NextSibling; } catch { break; }
            }
            return null;
        }

        public static IReadOnlyNode NodeFor(Bindings.Key key)
        {
            var b = B;
            if (b is null || key.m_key == 0) return null;
            try { return b.GetNode(ref key); } catch { return null; }
        }

        // ------------------------------------------------------------ person cache

        static readonly Dictionary<string, PersonData> _people = new();
        static int _verboseLogged;

        public static PersonData Person(TypedValue personValue, InteropReference r)
        {
            string id = DescribeRef(r);
            if (!_people.TryGetValue(id, out var pd))
            {
                NoteSession(r);   // a new session id = another save: reset session-bound state first
                TypedValue copy;
                try { copy = TypedValue.CreateCopyFrom(personValue); }
                catch { copy = personValue; }
                // 1.0.1 (S30): LastUse at once - Evict throws out the longest unused, and 0 made the new person the first of them
                pd = new PersonData { Id = id, Label = id, Src = copy, Ref = r, Session = SessionOf(r), LastUse = Time.realtimeSinceStartup };
                _people[id] = pd;
                if (_people.Count > 400) Evict();
            }
            pd.LastUse = Time.realtimeSinceStartup;
            return pd;
        }

        // ------------------------------------------------------------ asking the game (bindings)

        public static void Ensure(PersonData pd, string prop)
        {
            if (pd == null || !pd.Requested.Add(prop)) return;
            var b = B;
            if (b is null) { pd.Requested.Remove(prop); return; }
            try
            {
                Action<Bindings.Key, TypedValue> a = (k, v) => OnValue(pd, prop, v);
                Bindings.ValueChangedCallback cb = a;
                pd.Callbacks.Add(cb);
                var key = BindingUtils.Request(b, pd.Src, prop, Owner, cb);
                pd.Keys.Add(key);
            }
            catch (Exception e) { Log.ErrOnce("Request " + prop, e); }
        }

        /// Everything needed to show CA/PA: the person's ids (memory lookup key).
        public static void EnsureCAPA(PersonData pd, bool verbose)
        {
            Ensure(pd, "UniqueId");
            Ensure(pd, "Index");
            Ensure(pd, "Age");
            if (verbose && !pd.LoggedCandidates && _verboseLogged < 6)
            {
                pd.LoggedCandidates = true;
                _verboseLogged++;
                Ensure(pd, "Name");
                Ensure(pd, "Age");
                Ensure(pd, "PerceivedPotentialAbility");
            }
        }

        /// Exact attribute values from the UI (used only to locate the database the first time,
        /// in case the unique id isn't stored where expected).
        public static void EnsureDiscoveryAttrs(PersonData pd)
        {
            for (int i = 0; i < 24; i++) Ensure(pd, "Attribute" + MemReader.AttrOrder[i] + ".PropertyValue");
        }

        static int[] DiscoveryAttrs(PersonData pd)
        {
            var v = new int[24];
            for (int i = 0; i < 24; i++)
            {
                if (!pd.Vals.TryGetValue("Attribute" + MemReader.AttrOrder[i] + ".PropertyValue", out var s)) return null;
                int x = ParseInt(s, -1);
                if (x < 1 || x > 20) return null;
                v[i] = x;
            }
            return v;
        }

        static void OnValue(PersonData pd, string prop, TypedValue v)
        {
            try
            {
                if (v is null || v.IsNull) return;
                string s = v.AsString();
                if (s == null) return;
                pd.Vals[prop] = s;
                switch (prop)
                {
                    case "UniqueId":
                        pd.Uid = ParseInt(s, -1);
                        if (pd.UidAt < 0) pd.UidAt = Time.realtimeSinceStartup;
                        pd.MemReadAt = -100; // look up now
                        break;
                    case "Index":
                        pd.Index = ParseInt(s, -1);
                        pd.MemReadAt = -100;
                        CheckDrf(pd);
                        break;
                    case "Age":
                        pd.Age = ParseInt(s, -1);
                        GameDate.Observe(pd);
                        break;
                    case "Name":
                        pd.Label = CleanName(s);
                        break;
                }
                pd.Version++;
                if (pd.LoggedCandidates && !prop.EndsWith(".PropertyValue"))
                    Log.W($"value {pd.Label} {prop} = {(prop == "Name" ? CleanName(s) : s)}");
            }
            catch (Exception e) { Log.ErrOnce("OnValue " + prop, e); }
        }

        /// Clickable names come with FM's link data in front of them: a base64 blob holding the
        /// target reference and its tooltip ("Click to view ..."). Strip it to get the text.
        public static string CleanName(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            // FM frames link data with control characters: \x01 <base64> \x02 <text> \x01
            if (s.IndexOf('\u0002') >= 0 || s.IndexOf('\u0001') >= 0)
            {
                var framed = Regex.Replace(s, "\u0001[A-Za-z0-9+/=]*\u0002", "").Replace("\u0001", "").Replace("\u0002", "");
                if (framed.Length > 0) return framed;
            }
            var t = StripLinkData(s);
            if (t != null) return t;
            int eq = s.LastIndexOf("==", StringComparison.Ordinal);
            if (eq >= 0 && eq + 2 < s.Length) return s.Substring(eq + 2);
            return s;
        }

        static bool IsB64(char c) => (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '+' || c == '/';

        static string StripLinkData(string s)
        {
            int run = 0;
            while (run < s.Length && IsB64(s[run])) run++;
            if (run < 8) return null;
            int pad = 0;
            while (run + pad < s.Length && pad < 2 && s[run + pad] == '=') pad++;
            string head = pad > 0 && (run + pad) % 4 == 0 ? s.Substring(0, run + pad) : s.Substring(0, run - run % 4);
            byte[] b;
            try { b = Convert.FromBase64String(head); } catch { return null; }
            int len = LinkBlobLength(b);
            if (len <= 0) return null;
            int cut = (len + 2) / 3 * 4;          // base64 characters used by the blob (incl. padding)
            return cut <= s.Length ? s.Substring(cut) : null;
        }

        /// Byte length of a link blob:
        ///   int32 count | " 111" header value | count entries:
        ///   " 011" reference (int32 record type + 2 x (4-byte id, int32 value))  or  key + typed value
        ///   typed value = 0x01, type, payload (0x03 bool / 0x22 byte: 1 byte; 0x1A string: int32 length + bytes)
        static int LinkBlobLength(byte[] b)
        {
            if (b.Length < 8 || b[1] != 0 || b[2] != 0 || b[3] != 0) return -1;
            int count = b[0];
            if (count < 1 || count > 16) return -1;
            int pos = 4;
            bool Typed(ref int p)
            {
                if (p + 2 > b.Length || b[p] != 0x01) return false;
                byte t = b[p + 1];
                p += 2;
                switch (t)
                {
                    case 0x03: case 0x22: p += 1; return p <= b.Length;
                    case 0x1A:
                        if (p + 4 > b.Length) return false;
                        int n = BitConverter.ToInt32(b, p);
                        if (n < 0 || n > 4096) return false;
                        p += 4 + n;
                        return p <= b.Length;
                    default: return false;
                }
            }
            bool Key(int p, char c0, char c1, char c2, char c3) => p + 4 <= b.Length && b[p] == c0 && b[p + 1] == c1 && b[p + 2] == c2 && b[p + 3] == c3;
            if (Key(pos, ' ', '1', '1', '1')) { pos += 4; if (!Typed(ref pos)) return -1; }
            for (int i = 0; i < count; i++)
            {
                if (pos + 4 > b.Length) return -1;
                bool isRef = Key(pos, ' ', '0', '1', '1');
                pos += 4;
                if (isRef) { pos += 4 + 16; if (pos > b.Length) return -1; continue; }
                if (!Typed(ref pos)) return -1;
            }
            return pos;
        }

        public static int ParseInt(string s, int fallback = -1)
        {
            if (string.IsNullOrEmpty(s)) return fallback;
            int i = 0;
            while (i < s.Length && !(char.IsDigit(s[i]) || (s[i] == '-' && i + 1 < s.Length && char.IsDigit(s[i + 1])))) i++;
            if (i >= s.Length) return fallback;
            int j = i + 1;
            while (j < s.Length && char.IsDigit(s[j])) j++;
            return int.TryParse(s.Substring(i, j - i), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : fallback;
        }

        // ------------------------------------------------------------ memory (true values)

        static PersonData _discovery, _lastCandidate;
        static readonly HashSet<string> _tried = new();
        static float _nextResolve, _failedAt = -1;
        static int _distinctFailsInRow;

        /// Profiles the user opens are preferred for locating the game database
        /// (their exact attributes are a fallback way to find it).
        public static void OfferDiscovery(PersonData pd)
        {
            if (pd.NotPlayer || !InCurrentSession(pd)) return;   // a leftover panel from the previous save must not locate the new table; FM's manager is no player
            // also while a search runs: the profile then has its attributes ready for the next attempt
            if (MemReader.State == MemReader.Status.Ready) return;
            if (_tried.Contains(pd.Id)) return;
            if (_discovery != null && !_tried.Contains(_discovery.Id)) return;
            _discovery = pd;
            EnsureDiscoveryAttrs(pd);
        }

        public static void Tick()
        {
            MemReader.Pump();
            float now = Time.realtimeSinceStartup;
            BootTick(now);
            GameDate.TickUi(now);
            History.MainTick(now, GameDate.Today, GameDate.FromFm);   // 0.10.28: CA history (never throws; every 5 s)
            if (MemReader.TakeTableLost()) { Rediscover("person table unreadable (another save loaded?)"); TableGone(now, true); }
            var st = MemReader.State;

            // failed discovery: try again with another player (staff, odd records...), up to 5 times
            if (st == MemReader.Status.Failed)
            {
                if (_failedAt < 0) _failedAt = now;
                if (now - _failedAt > 10f && MemReader.Attempts < 5)
                {
                    if (_lastCandidate != null) _tried.Add(_lastCandidate.Id);
                    _failedAt = -1;
                    MemReader.Retry();
                    st = MemReader.State;
                }
                // 0.10.13: 5 failed searches no longer end it for the session: another round every 2 minutes
                // (only while people are on screen: a save is loaded; in the main menu there is nothing to find)
                else if (now - _failedAt > 120f && MemReader.Attempts >= 5 && !MemReader.Disabled &&
                         _people.Values.Any(p => p.Uid > 0 && !p.NotPlayer && InCurrentSession(p) && now - p.LastUse < 10f))
                {
                    _failedAt = -1;
                    _tried.Clear();
                    MemReader.RearmAttempts();
                    st = MemReader.State;
                    Log.W("mem: searching for the game database again (5 searches failed 2 minutes ago)");
                }
            }
            else _failedAt = -1;

            // 0.10.13: the table moved - look for it with players the list knew, before anyone on screen
            // (1.0.1, N3: not while it isn't clear yet whether another save took its place)
            if (st == MemReader.Status.Idle && !SearchHeld(now) && MemReader.TakeSpareUid(out int spare))
            {
                _lastCandidate = null;
                Log.W($"mem: looking for the game database with a player from the list (uid {spare})");
                MemReader.Begin(spare, -1, null);
                st = MemReader.State;
            }

            // 1.0.1 (S13): not in the 10 s after a save switch either (NoteSession): the old save's table must not be found
            if (st == MemReader.Status.Idle && now >= _bootGraceUntil && !SearchHeld(now))
            {
                // the profile the user is looking at is preferred, but only while it is on screen
                PersonData cand = _discovery != null && !_discovery.NotPlayer && !_tried.Contains(_discovery.Id) && InCurrentSession(_discovery) && now - _discovery.LastUse < 10f ? _discovery
                    : _people.Values.Where(p => p.Uid > 0 && !p.NotPlayer && !_tried.Contains(p.Id) && InCurrentSession(p)).OrderByDescending(p => p.LastUse).FirstOrDefault();
                if (cand != null && cand.Uid > 0)
                {
                    var attrs = DiscoveryAttrs(cand);
                    if (attrs != null || now - cand.UidAt > 3f)
                    {
                        _lastCandidate = cand;
                        MemReader.Begin(cand.Uid, cand.Index, attrs);
                    }
                }
            }

            if (now < _nextResolve) return;
            _nextResolve = now + 0.2f;
            CheckLayout();
            st = MemReader.State;
            int gen = MemReader.Generation, idxVer = MemReader.IndexVersion;
            // 1.0.1 (S7): a refused re-read is asked for again until it is accepted; a list published since settles it
            if (_rereadWhy != null)
            {
                if (idxVer != 0 && idxVer != _rereadVer) _rereadWhy = null;
                else if (now >= _rereadAt)
                {
                    _rereadAt = now + 5f;
                    if (MemReader.ForceReread(_rereadWhy)) _rereadWhy = null;
                }
            }
            foreach (var pd in _people.Values)
            {
                if (pd.Uid <= 0 || !InCurrentSession(pd)) continue;
                if (st == MemReader.Status.Failed && MemReader.Attempts >= 5)
                {
                    if (pd.CA != -2) { pd.CA = pd.PA = -2; pd.Version++; }
                    continue;
                }
                if (st != MemReader.Status.Ready) continue;
                if (pd.MemGen != gen) { pd.MemGen = gen; pd.MemFails = 0; }
                if (pd.Rec == null && pd.MemIdx != idxVer) { pd.MemIdx = idxVer; pd.MemFails = 0; }   // a new index may list them

                bool recent = now - pd.LastUse < 3f;
                bool due = pd.Rec == null ? pd.MemFails < 2 && now - pd.MemReadAt > 3f
                                          : recent && now - pd.MemReadAt > 30f;
                if (!due) continue;
                pd.MemReadAt = now;
                var rec = MemReader.Lookup(pd.Index, pd.Uid, quietMiss: pd.NotPlayer);   // 1.0.1 (S29): FM's manager is no player: his miss isn't logged
                if (rec != null)
                {
                    _distinctFailsInRow = 0;
                    pd.MissCounted = false;
                    bool changed = pd.Rec == null || rec.CA != pd.CA || rec.PA != pd.PA;
                    pd.Rec = rec;
                    pd.CA = rec.CA; pd.PA = rec.PA;
                    if (changed) { pd.Version++; GameDate.Observe(pd); }
                    continue;
                }

                if (!MemReader.MissIsFinal)
                {
                    // no (recent) index for this table yet: a miss at the slot its index suggests proves
                    // nothing. Keep what we have and ask again in 3 s.
                    if (pd.Rec != null) pd.MemReadAt = now - 27f;
                    continue;
                }
                pd.MemFails++;
                if (pd.Rec != null)
                {
                    // someone we could read before is gone: the table moved (new players / other save) - or only
                    // this person went (retired, removed by FM). 0.10.13: the list is kept while it still reads.
                    pd.Rec = null;
                    if (MemReader.IndexStillReadable(out int okR, out int triedR))
                    {
                        if (_keptLogs++ < 10) Log.W($"mem: {pd.Label} could no longer be read, but {okR} of {triedR} players in the list still read fine - list kept (retired or removed by FM?)");
                        continue;
                    }
                    Rediscover($"{pd.Label} could no longer be read (and only {okR} of {triedR} players in the list)");
                    TableGone(now, okR == 0);
                    break;
                }
                // each person counts once until found: people known not to be readable players
                // (staff...) and the batch that already triggered a re-discovery don't count again
                if (pd.MemFails == 1 && pd.CA != -2 && !pd.MissCounted && !pd.NotPlayer)   // 1.0.1 (S29): nor does FM's manager
                {
                    pd.MissCounted = true;
                    if (++_distinctFailsInRow >= 12)
                    {
                        _distinctFailsInRow = 0;
                        // 0.10.13: staff, and players FM made after the list was read (youth intakes), are not in the
                        // list either: the list is read again, and thrown away only if it no longer reads
                        if (MemReader.IndexStillReadable(out int ok12, out int tried12))
                        {
                            string why12 = $"12 people in a row not in the list ({ok12} of {tried12} in the list still read fine)";
                            bool again = MemReader.ForceReread(why12, out string refused);
                            if (!again) WantReread(why12);   // 1.0.1 (S7): they don't count again, so ask again
                            if (!again && _keptLogs++ < 10) Log.W($"mem: 12 people in a row not in the list, {ok12} of {tried12} in the list read fine - list kept for now (staff or people FM just made), to be read again as soon as it can be: {refused}");
                            continue;
                        }
                        Rediscover($"12 players in a row not found (and only {ok12} of {tried12} players in the list)");
                        TableGone(now, ok12 == 0);
                        break;
                    }
                }
                if (pd.MemFails >= 2 && pd.CA != -2) { pd.CA = pd.PA = -2; pd.Version++; } // staff / not a player
            }
        }

        /// Throw away the current table and find it again, with a candidate from what is on screen now.
        static int _keptLogs;

        // 1.0.1 (S7): a re-read ForceReread refused (the list was under 2 minutes old): why, the list it was asked for, the
        // next try. Asked once per 12 people (MissCounted), so people who are never in the list can't make it read forever
        static string _rereadWhy;
        static int _rereadVer;
        static float _rereadAt;

        /// 1.0.1 (N1): a re-read ForceReread refused, asked for again every 5 s until it is accepted or a newer list is there.
        internal static void WantReread(string why)
        {
            _rereadWhy = why;
            _rereadVer = MemReader.IndexVersion;
            _rereadAt = Time.realtimeSinceStartup + 5f;
        }

        static void Rediscover(string why)
        {
            _rereadWhy = null;   // 1.0.1 (S7): a new list comes anyway
            MemReader.KeepSpareUids();   // 0.10.13: before the list goes, its strongest players to find the table again
            MemReader.Invalidate(why);
            _tried.Clear();
            _discovery = null;   // may belong to the previous save
            _distinctFailsInRow = 0;
        }

        static int _layoutChecks;
        // 1.0.1 (S13): the check runs again for every save loaded (NoteSession). Once it passed in this FM run the layout is
        // right, so a later mismatch means another save's table: look for the table again (once a save), never switch off
        static bool _layoutOk, _layoutAgain;

        /// Safety net: the attributes read from memory must equal what the game itself displays
        /// for the profile the user opened. If they don't (wrong offsets, e.g. after a game patch),
        /// switch the memory reader off rather than show another player's numbers.
        static void CheckLayout()
        {
            if (_layoutChecks >= 3 || MemReader.State != MemReader.Status.Ready) return;
            var pd = ProfileBadge.Current ?? _discovery;
            if (pd == null || pd.Rec == null || !InCurrentSession(pd)) return;   // 1.0.1 (S13): not with the old save's profile
            EnsureDiscoveryAttrs(pd); // no-op if already requested
            int compared = 0, wrong = 0;
            var diffs = new List<string>();
            for (int i = 0; i < 24; i++)
            {
                if (!pd.Vals.TryGetValue("Attribute" + MemReader.AttrOrder[i] + ".PropertyValue", out var s)) continue;
                if (string.IsNullOrEmpty(s) || (s.Length > 1 && s.IndexOf('-', 1) > 0)) continue; // empty, or a scouting range
                int shown = ParseInt(s, -1);
                if (shown < 1 || shown > 20) continue;
                int mem = MemReader.Display(pd.Rec.Attrs[i]);
                compared++;
                if (Math.Abs(shown - mem) > 1) { wrong++; diffs.Add($"{MemReader.AttrOrder[i]} shown {shown} memory {mem}"); }
            }
            if (compared < 10) return; // wait for more values
            _layoutChecks = 3;
            if (wrong >= 4 && wrong * 3 >= compared) // a wrong layout gets most values wrong; scouting noise only a few
            {
                // 1.0.1 (S13): it matched for an earlier save, or (no profile checked yet) another save was loaded in this FM run
                if (_layoutOk || (_retiredSessions.Count > 0 && !_layoutAgain))
                {
                    string what = $"memory attributes don't match the screen for {pd.Label} ({wrong}/{compared}: {string.Join("; ", diffs.Take(5))}){(_layoutOk ? ", though they did for an earlier save" : ", and another save was loaded in this FM run")}";
                    if (_layoutAgain) { Log.W("layout check: " + what + " - list kept (the table was already looked for again)"); return; }
                    _layoutAgain = true;
                    _layoutChecks = 0;
                    Log.W("layout check: " + what + " - looking for the table again");
                    // as after a save switch, not Rediscover: this list's own players would find the same table, and the
                    // earlier save's memory gets another 10 s to go
                    MemReader.NewSession();
                    _tried.Clear();
                    _discovery = _lastCandidate = null;
                    _distinctFailsInRow = 0;
                    _rereadWhy = null;
                    _bootTries = 0;
                    _nextBoot = _bootGraceUntil = Time.realtimeSinceStartup + 10f;
                    foreach (var p in _people.Values) { p.Rec = null; p.CA = p.PA = -1; p.MemReadAt = -100; p.Version++; }   // read from the table found next
                    return;
                }
                MemReader.LayoutWrong($"memory attributes don't match the screen for {pd.Label} ({wrong}/{compared}: {string.Join("; ", diffs.Take(5))})");
                foreach (var p in _people.Values) { p.Rec = null; p.CA = p.PA = -2; p.Version++; }
            }
            else
            {
                _layoutOk = true;   // 1.0.1 (S13)
                Log.W($"layout check passed for {pd.Label}: {compared - wrong}/{compared} attributes match the screen");
            }
        }

        static void Evict()
        {
            var b = B;
            foreach (var pd in _people.Values.OrderBy(p => p.LastUse).Take(100).ToList())
            {
                if (ReferenceEquals(pd, _discovery)) continue;
                if (!(b is null))
                    foreach (var k in pd.Keys)
                    {
                        try { var kk = k; b.Remove(ref kk); } catch { }
                    }
                _people.Remove(pd.Id);
            }
        }
    }
}
