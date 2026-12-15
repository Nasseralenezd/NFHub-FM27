using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SI.Bindable;
using SI.Bindable.Reference.Core;
using SI.Core;
using SI.Interop;
using UnityEngine;
using UnityEngine.UIElements;
using System.Text.RegularExpressions;
using DateTime = System.DateTime;

namespace FM27CAPA
{
    static partial class Game
    {
        // ------------------------------------------------------------ person references for any player
        //
        // FM identifies a person as {UIRecordID=28, <session id>, DatabaseReferenceField = 0x01000000 + Index}.
        // NFHub copies a reference the UI already uses and swaps the index, so it can ask the game for
        // any player's club, nationality or value. Only enabled after the rule held for a real person,
        // and name-checked once per session by NFHub.

        const int DrfBase = 0x01000000;
        const uint SessionPairId = 1198877028;   // the per-session pair ("Guid") in every reference
        static int _drfOk, _drfBad, _refSession;
        static PersonData _template;

        static int SessionOf(InteropReference r)
        {
            if (r is null) return 0;
            try
            {
                var l = r.m_id;
                for (int i = 0; i < l.Count; i++) if (l[i].m_id == SessionPairId) return l[i].m_value;
            }
            catch { }
            return 0;
        }

        // Sessions left behind (another save was loaded since). Never switched back to, so a leftover
        // node from the old save can't flip the session again.
        static readonly HashSet<int> _retiredSessions = new();

        /// People from an earlier FM session (another save) belong to nothing on screen any more.
        internal static bool InCurrentSession(PersonData pd)
            => pd == null || pd.Session == 0 || _refSession == 0 || pd.Session == _refSession;

        /// A new session id means another save was loaded (or FM restarted its game session):
        /// references, the template, the memory table, the old save's people and the date
        /// estimate are no longer valid. Main thread, outside binding callbacks.
        static void NoteSession(InteropReference r)
        {
            int s = SessionOf(r);
            if (s == 0 || s == _refSession || _retiredSessions.Contains(s)) return;
            bool first = _refSession == 0;
            if (!first) _retiredSessions.Add(_refSession);
            _refSession = s;
            if (first) return;
            Log.W("new FM session detected (another save loaded) - resetting references, memory table and date");
            _template = null;
            _madeRefs.Clear();
            _templateScans = 0;
            _nextTemplateScan = 0;
            DropOtherSessions();
            _tried.Clear();
            _discovery = _lastCandidate = null;
            _distinctFailsInRow = 0;
            MemReader.NewSession();      // the old save's table and index must not be shown or self-tested
            History.ResetSession();      // 0.10.28: the CA history's month watch starts over for the new save
            // the early start works for the new save too (unique ids are the same in every save of a
            // database); give the old save's memory a few seconds to go first
            if (MemReader.LastUid >= 0) { _bootUid = MemReader.LastUid; _bootIndex = MemReader.LastIndex; }   // 0 = unusable: no early start
            _bootTries = 0;
            _nextBoot = _bootGraceUntil = Time.realtimeSinceStartup + 10f;   // the old save's memory must not be found: nothing may start earlier
            Hub.ResetSession();
            GameDate.ResetSession();
        }

        /// Forget the previous save's people: remove their binding nodes, so their late answers
        /// (ages, ids) can't feed this session, and they can't be picked to locate the new table.
        static void DropOtherSessions()
        {
            var b = B;
            int n = 0;
            foreach (var pd in _people.Values.Where(p => !InCurrentSession(p)).ToList())
            {
                if (!(b is null))
                    foreach (var k in pd.Keys) { try { var kk = k; b.Remove(ref kk); } catch { } }
                pd.Keys.Clear();
                _people.Remove(pd.Id);
                n++;
            }
            if (n > 0) Log.W($"dropped {n} people from the previous save");
        }

        static void CheckDrf(PersonData pd)
        {
            if (pd.Ref is null || pd.Index < 0) return;
            if (!PropIds.TryGetValue("DatabaseReferenceField", out var drfId)) return;
            try
            {
                var l = pd.Ref.m_id;
                for (int i = 0; i < l.Count; i++)
                {
                    var p = l[i];
                    if (p.m_id != drfId) continue;
                    if (p.m_value - DrfBase == pd.Index)
                    {
                        _drfOk++;
                        // late answers from a previous session must not become the template
                        if (_template == null && SessionOf(pd.Ref) == _refSession) _template = pd;
                        if (_drfOk == 1) Log.W("person reference rule confirmed (DatabaseReferenceField = 0x01000000 + Index)");
                    }
                    else if (++_drfBad <= 5) Log.W($"person reference rule broken for {pd.Id}: index {pd.Index}");
                }
            }
            catch (Exception e) { Log.ErrOnce("CheckDrf", e); }
        }

        static float _nextTemplateScan;
        static int _templateScans;

        /// Looks through FM's live data tree (manager, news, staff...) for person references.
        /// Without a template: takes a person of this session and asks for its ids like any other
        /// person (CheckDrf then makes it the template). Backs off to one scan every 30 s but never
        /// gives up (the main menu has no people; a save loaded later does).
        /// With a template: a scan every 30 s (and on every NFHub open) only watches for another
        /// save - people of a session not seen before, even if no profile or table was shown yet.
        /// A switch needs those people to outnumber the current session's people in the same scan,
        /// because it can't be undone (the old session is retired for the launch).
        static void FindTemplate(float now, bool force = false)
        {
            bool probe = _template != null;
            if (!force && now < _nextTemplateScan) return;
            if (probe) _nextTemplateScan = now + 30f;
            else
            {
                _templateScans++;
                _nextTemplateScan = now + Math.Min(30f, 2f * _templateScans);
            }
            var b = B;
            if (b is null) return;
            try
            {
                var q = new Queue<(IReadOnlyNode node, int depth)>();
                var root = b.RootNode;
                if (root is null) return;
                q.Enqueue((root, 0));
                int visited = 0, cur = 0, other = 0, otherS = 0;
                TypedValue curV = null, otherV = null;
                InteropReference curR = null, otherR = null;
                while (q.Count > 0 && visited++ < 4000)
                {
                    var (n, d) = q.Dequeue();
                    TypedValue v = null;
                    try { v = n.Value; } catch { }
                    var r = AsRef(v);
                    if (IsPerson(r))
                    {
                        int s = SessionOf(r);
                        if (_refSession == 0 || s == _refSession)
                        {
                            cur++;
                            if (curR is null) { curV = v; curR = r; }
                        }
                        else if (s != 0 && !_retiredSessions.Contains(s) && (otherS == 0 || s == otherS))
                        {
                            other++;
                            if (otherR is null) { otherV = v; otherR = r; otherS = s; }
                        }
                    }
                    if (d >= 7) continue;
                    IReadOnlyNode c = null;
                    try { c = n.FirstChild; } catch { }
                    int k = 0;
                    while (!(c is null) && k++ < 200) { q.Enqueue((c, d + 1)); try { c = c.NextSibling; } catch { break; } }
                }

                TypedValue pick = null; InteropReference pickR = null;
                if (!(otherR is null) && other > cur)
                {
                    Log.W($"data tree: {other} people of a new session vs {cur} of the current one");
                    NoteSession(otherR);   // another save is loaded: its first person can be the template
                    pick = otherV; pickR = otherR;
                }
                else
                {
                    if (!(otherR is null) && _otherSeenLogs++ < 3)
                        Log.W($"data tree: {other} people of an unknown session, outnumbered by {cur} of the current one - ignored");
                    if (!probe && !(curR is null)) { pick = curV; pickR = curR; }
                }
                if (pickR is null) return;
                var pd = Person(pick, pickR);
                // 0.10.19: the data tree's first person is FM's human manager (every log so far): no player object
                // exists for him, so a search with him always failed and held up the early start. He is still asked for
                // his ids (CheckDrf makes him the template: references, roles, CLUB, VALUE need that).
                bool fresh = !pd.NotPlayer;
                pd.NotPlayer = true;
                EnsureCAPA(pd, false);
                Log.W($"template person found in the data tree ({visited} nodes): {pd.Id}");
                _nextTemplateScan = now + 30f; // wait for its ids to arrive (CheckDrf sets _template)
                if (fresh && MemReader.State != MemReader.Status.Ready && _bootUid > 0)
                {
                    // a person in the data tree means a save is loaded and its players are in memory: try the
                    // remembered player now (tries made in the main menu don't count), not after the save-switch wait
                    _bootTries = 0;
                    _nextBoot = Math.Min(_nextBoot, Math.Max(now, _bootGraceUntil));
                    Log.W($"mem: save loaded - the data tree's person (index {IndexOfRef(pickR)}, FM's manager) isn't used to find the player table; trying the remembered player (uid {_bootUid}) {(_nextBoot > now ? $"in {_nextBoot - now:0.0} s" : "now")}");
                }
            }
            catch (Exception e) { Log.ErrOnce("FindTemplate", e); }
        }

        static int _otherSeenLogs;

        /// The game's person Index in a person reference (DatabaseReferenceField - 0x01000000), or -1.
        public static int IndexOfRef(InteropReference r)
        {
            if (r is null || !PropIds.TryGetValue("DatabaseReferenceField", out var drfId)) return -1;
            try
            {
                var l = r.m_id;
                for (int i = 0; i < l.Count; i++)
                {
                    var p = l[i];
                    if (p.m_id == drfId) { int v = p.m_value - DrfBase; return v >= 0 ? v : -1; }
                }
            }
            catch { }
            return -1;
        }

        /// NFHub opening: notice a newly loaded save before the first page asks for club/nation/value.
        public static void CheckSessionNow() => FindTemplate(Time.realtimeSinceStartup, true);

        public static bool CanMakeReferences => _drfOk >= 1 && _drfBad == 0 && _template != null;

        /// The DatabaseReferenceField rule held for a real person, was never contradicted, and the
        /// NFHub name self-test hasn't turned it off (table sorting maps rows to players with it).
        public static bool RefRuleTrusted => _drfOk >= 1 && _drfBad == 0;

        /// References are off for the rest of this launch (the rule broke for a real person, or a
        /// name check failed) - as opposed to "not ready yet" (no save loaded / no template yet).
        public static bool ReferencesDisabled => _drfBad > 0;

        static readonly Dictionary<int, TypedValue> _madeRefs = new();

        /// A PersonReference value for any database index (null if not possible).
        public static TypedValue MakePersonValue(int index)
        {
            if (!CanMakeReferences) return null;
            if (_madeRefs.TryGetValue(index, out var cached)) return cached;
            try
            {
                uint drfId = PropIds["DatabaseReferenceField"];
                var src = _template.Ref.m_id;
                var list = new Il2CppSystem.Collections.Generic.List<InteropReference.Pair>();
                for (int i = 0; i < src.Count; i++)
                {
                    var p = src[i];
                    list.Add(p.m_id == drfId ? new InteropReference.Pair(drfId, DrfBase + index) : p);
                }
                if (!InteropUtils.TryCreateReference(list, out IDataReference dr) || dr is null) return null;
                var tv = TypedValue.CreateCopyFrom(_template.Src);
                tv.SetValue(new Il2CppSystem.Object(dr.Pointer));
                if (_madeRefs.Count > 2000) _madeRefs.Clear();
                _madeRefs[index] = tv;
                return tv;
            }
            catch (Exception e) { Log.ErrOnce("MakePersonValue", e); return null; }
        }

        /// Turn the reference feature off (e.g. a self-test name mismatch). Stays off for this launch.
        public static void DisableReferences(string why)
        {
            if (_drfBad >= 99) return;
            _drfBad = 99;
            Log.W("person references disabled - " + why);
        }

        // Delegates handed to FM's binding system, kept alive exactly as long as their binding node.
        static readonly Dictionary<ulong, object> _reqCallbacks = new();

        static Bindings.Key Track(Bindings.Key key, object cb)
        {
            if (key.m_key != 0) _reqCallbacks[key.m_key] = cb;
            return key;
        }

        /// Ask the game for one value of a reference; onValue gets the text (main thread), onNull
        /// (optional) is told when the game answers "no value". The caller must Release the returned key when done.
        public static Bindings.Key RequestValue(TypedValue src, string path, Action<string> onValue, Action onNull = null)
        {
            var b = B;
            if (b is null || src is null) return default;
            try
            {
                Action<Bindings.Key, TypedValue> a = (k, v) =>
                {
                    try
                    {
                        if (v is null || v.IsNull) { onNull?.Invoke(); return; }
                        onValue(v.AsString());
                    }
                    catch (Exception e) { Log.ErrOnce("RequestValue cb " + path, e); }
                };
                Bindings.ValueChangedCallback cb = a;
                return Track(BindingUtils.Request(b, src, path, Owner, cb), cb);
            }
            catch (Exception e) { Log.ErrOnce("RequestValue " + path, e); return default; }
        }

        /// Like RequestValue, but hands over the raw value (records, numbers...). onNull (optional): the game answered
        /// "no value".
        public static Bindings.Key RequestRaw(TypedValue src, string path, Action<TypedValue> onValue, Action onNull = null)
        {
            var b = B;
            if (b is null || src is null) return default;
            try
            {
                Action<Bindings.Key, TypedValue> a = (k, v) =>
                {
                    try
                    {
                        if (v is null || v.IsNull) { onNull?.Invoke(); return; }
                        onValue(v);
                    }
                    catch (Exception e) { Log.ErrOnce("RequestRaw cb " + path, e); }
                };
                Bindings.ValueChangedCallback cb = a;
                return Track(BindingUtils.Request(b, src, path, Owner, cb), cb);
            }
            catch (Exception e) { Log.ErrOnce("RequestRaw " + path, e); return default; }
        }

        // ---- requests with context values (0.9.7)
        //
        // Some properties need values from the screen around them: the property's reference class lists them
        // (PersonReference.GetContextsInternal, disassembled: PositionalAbilitiesRoleTable = human, PositionMask,
        // InPossession, team; JobString, MoraleString and SquadNumber need team, which is why they never answer
        // without it). FM looks a context up by node name, from the request's parent up to the root of its tree.
        // The contexts sit on an empty scope node ABOVE the person, as on FM's own panel. Not under the person
        // (RequestBuilder.AddContext): names ignore case, so "team" there IS the person's property Team; FM fills
        // it with the player's own club a frame later and asks again with that (0.9.7: every role of another
        // club's player turned into "No Rating"; own players hid it). "human" is found at the root.

        static readonly Dictionary<string, Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<char>> _spanChars = new();

        /// The text as the span FM's binding calls take. The characters stay referenced here: the span itself holds
        /// only a pointer to them.
        static Il2CppSystem.ReadOnlySpan<char> Span(string s)
        {
            if (!_spanChars.TryGetValue(s, out var a))
                _spanChars[s] = a = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<char>(s.ToCharArray());
            return new Il2CppSystem.ReadOnlySpan<char>(a);
        }

        /// Like RequestRaw, with context values. onValue runs inside FM's callback (no exceptions, no releases there);
        /// the caller must Release the returned key.
        public static Bindings.Key RequestWithContext(TypedValue src, string path, (string name, TypedValue value)[] contexts, Action<TypedValue> onValue)
        {
            var b = B;
            if (b is null || src is null) return default;
            Bindings.Key scope = default;
            try
            {
                Action<Bindings.Key, TypedValue> a = (k, v) =>
                {
                    try { if (!(v is null) && !v.IsNull) onValue(v); }
                    catch (Exception e) { Log.ErrOnce("RequestWithContext cb " + path, e); }
                };
                Bindings.ValueChangedCallback cb = a;
                // no value on the scope, so FM opens nothing under it; set flags 0: nothing is written back to FM
                scope = BindingUtils.CreateUniqueChild(b, Bindings.RootKey, Span("NFHubScope-"), Bindings.NodeFlags.None);
                if (scope.m_key == 0) return default;
                foreach (var (name, value) in contexts)
                {
                    var n = Span(name);
                    b.Set(ref scope, ref n, value, Bindings.NodeFlags.None, (Bindings.SetFlags)0);
                }
                BindingUtils.BuildRequest(b, scope, src).Bind(Span(path), Owner, cb);
                return Track(scope, cb);   // the scope: removing it removes the request below it
            }
            catch (Exception e)
            {
                Log.ErrOnce("RequestWithContext " + path, e);
                Release(scope);
                return default;
            }
        }

        /// 0.10.23: an empty scope node holding one named value (no request under it), for FM's own templates bound by a
        /// BindingRoot (HubFace.cs): FM looks a template's binding name ("Person") up from the template's nodes upwards,
        /// as on its own screens, where a parent's BindingVariables holds it. Set flags 0: nothing is written back to FM.
        /// The caller releases the scope with Release (never from inside one of FM's callbacks).
        public static Bindings.Key MakeValueScope(string prefix, string name, TypedValue value)
        {
            var b = B;
            if (b is null || value is null) return default;
            Bindings.Key scope = default;
            try
            {
                scope = BindingUtils.CreateUniqueChild(b, Bindings.RootKey, Span(prefix), Bindings.NodeFlags.None);
                if (scope.m_key == 0) return default;
                var n = Span(name);
                b.Set(ref scope, ref n, value, Bindings.NodeFlags.None, (Bindings.SetFlags)0);
                return scope;
            }
            catch (Exception e)
            {
                Log.ErrOnce("MakeValueScope " + name, e);
                Release(scope);
                return default;
            }
        }

        const uint HumanPairId = 0x50625059;   // the "human" context id in a reference FM made from the manager's side (contract, report)

        /// The human manager's person index from such a reference value (ContractReference...), or -1.
        public static int HumanIndexOf(TypedValue v)
        {
            try
            {
                var r = v?.Get()?.TryCast<InteropReference>();
                if (r is null) return -1;
                var l = r.m_id;
                for (int i = 0; i < l.Count; i++)
                {
                    var p = l[i];
                    if (p.m_id == HumanPairId) { int x = p.m_value - DrfBase; return x >= 0 ? x : -1; }
                }
            }
            catch (Exception e) { Log.ErrOnce("HumanIndexOf", e); }
            return -1;
        }

        /// The team id of a team reference (DatabaseReferenceField = 0x18000000 + id, the team object's +0x08), or -1.
        public static int TeamIdOf(TypedValue v)
        {
            var r = AsRef(v);
            if (r is null || !PropIds.TryGetValue("DatabaseReferenceField", out var drfId)) return -1;
            try
            {
                var l = r.m_id;
                for (int i = 0; i < l.Count; i++)
                {
                    var p = l[i];
                    if (p.m_id == drfId) return p.m_value >> 24 == 0x18 ? p.m_value & 0xFFFFFF : -1;
                }
            }
            catch (Exception e) { Log.ErrOnce("TeamIdOf", e); }
            return -1;
        }

        /// The nation id of a nation reference (DatabaseReferenceField = 0x0A000000 + NationInfo.Id), or -1 (0.10.19).
        public static int NationIdOf(TypedValue v)
        {
            var r = AsRef(v);
            if (r is null || !PropIds.TryGetValue("DatabaseReferenceField", out var drfId)) return -1;
            try
            {
                var l = r.m_id;
                for (int i = 0; i < l.Count; i++)
                {
                    var p = l[i];
                    if (p.m_id == drfId) return p.m_value >> 24 == 0x0A ? p.m_value & 0xFFFFFF : -1;
                }
            }
            catch (Exception e) { Log.ErrOnce("NationIdOf", e); }
            return -1;
        }

        /// Copies of a list value's elements (FM's own values are pooled: a callback must not keep them).
        public static List<TypedValue> ListItems(TypedValue v)
        {
            var res = new List<TypedValue>();
            var l = v?.Get()?.TryCast<Il2CppSystem.Collections.Generic.List<TypedValue>>();
            if (l is null) return res;
            for (int i = 0; i < l.Count; i++)
            {
                var e = l[i];
                if (!(e is null) && !e.IsNull) res.Add(TypedValue.CreateCopyFrom(e));
            }
            return res;
        }

        /// Entries of a record value (FM's DynamicReference = dictionary of property -> value) as (name, text).
        public static List<(string name, string text)> RecordEntries(TypedValue v)
        {
            var res = new List<(string, string)>();
            try
            {
                var dict = v?.Get()?.TryCast<Il2CppSystem.Collections.Generic.Dictionary<uint, TypedValue>>();
                if (dict is null) return res;
                foreach (var kv in dict)
                {
                    string t = null;
                    try { t = kv.Value is null || kv.Value.IsNull ? null : kv.Value.AsString(); } catch { }
                    res.Add((PN(kv.Key), t));
                }
            }
            catch (Exception e) { Log.ErrOnce("RecordEntries", e); }
            return res;
        }

        /// One entry of a record value by property name (null: not a record, no such entry, or no value).
        public static TypedValue RecordValue(TypedValue v, string name)
        {
            try
            {
                var dict = v?.Get()?.TryCast<Il2CppSystem.Collections.Generic.Dictionary<uint, TypedValue>>();
                if (dict is null) return null;
                foreach (var kv in dict)
                    if (PN(kv.Key) == name) return kv.Value is null || kv.Value.IsNull ? null : kv.Value;
            }
            catch (Exception e) { Log.ErrOnce("RecordValue", e); }
            return null;
        }

        /// Remove a binding node made by RequestValue/RequestRaw (main thread, outside callbacks).
        public static void Release(Bindings.Key key)
        {
            if (key.m_key == 0) return;
            var b = B;
            if (!(b is null)) { try { b.Remove(ref key); } catch { } }
            _reqCallbacks.Remove(key.m_key);
        }

        // ------------------------------------------------------------ early start

        static string BootFile => Path.Combine(Path.GetDirectoryName(Log.Dir) ?? ".", "bootstrap.txt");
        static int _bootUid = -2, _bootIndex = -1, _bootTries, _savedGen = -1;
        static float _nextBoot, _bootGraceUntil;

        /// Called every frame: start the memory reader from a remembered player as soon as
        /// a save is loaded, keep the full index fresh, remember the key for next time.
        static void BootTick(float now)
        {
            FindTemplate(now);
            if (_bootUid == -2)
            {
                _bootUid = -1;
                try
                {
                    if (File.Exists(BootFile))
                    {
                        var parts = File.ReadAllText(BootFile).Split(' ');
                        _bootUid = int.Parse(parts[0]);
                        _bootIndex = parts.Length > 1 ? int.Parse(parts[1]) : -1;
                        Log.W($"remembered player for early start: uid {_bootUid}");
                    }
                }
                catch { _bootUid = -1; }
            }

            var st = MemReader.State;
            if (st == MemReader.Status.Ready)
            {
                MemReader.EnsureIndex();
                MemReader.RefreshIndexIfOlderThan(600);   // only with RereadListMinutes > 0: new players (youth intakes...) join over time
                if (_savedGen != MemReader.Generation)
                {
                    _savedGen = MemReader.Generation;
                    if (MemReader.LastUid > 0)
                    {
                        try { File.WriteAllText(BootFile, $"{MemReader.LastUid} {MemReader.LastIndex}"); } catch { }
                    }
                    else if (MemReader.LastUid == 0)
                    {
                        // located by attributes: unique ids aren't where the early start looks for them
                        _bootUid = 0;
                        try { File.Delete(BootFile); } catch { }
                    }
                }
                return;
            }

            // nobody on screen to locate the table with (or only people already tried, e.g. the
            // manager): try the remembered player every 15 s (up to ~10 minutes per save)
            if (st == MemReader.Status.Idle && _bootUid > 0 && _bootTries < 40 && now >= _nextBoot)
            {
                _nextBoot = now + 15f;
                if (!_people.Values.Any(p => p.Uid > 0 && !p.NotPlayer && !_tried.Contains(p.Id) && InCurrentSession(p)))
                {
                    _bootTries++;
                    MemReader.BeginBootstrap(_bootUid, _bootIndex);
                }
            }
        }

        static int _kickLogs;

        /// 0.10.19: NFHub opened with no player list - search again now instead of waiting for the 10 s / 15 s timers.
        /// Main thread, from a click (Hub.Toggle, HubJump), never inside an FM binding callback.
        public static void KickDiscovery()
        {
            try
            {
                if (MemReader.All != null || MemReader.Disabled || MemReader.State == MemReader.Status.Ready) return;   // Ready: the index is being built
                float now = Time.realtimeSinceStartup;
                var st = MemReader.State;
                bool retried = false;
                if (st == MemReader.Status.Failed && MemReader.Attempts < 5)
                {
                    // the same steps as Tick's retry after a failed search, without its 10 s wait
                    if (_lastCandidate != null) _tried.Add(_lastCandidate.Id);
                    _failedAt = -1;
                    MemReader.Retry();
                    retried = true;
                }
                if (_bootUid > 0 && st != MemReader.Status.Ready)
                {
                    _bootTries = Math.Min(_bootTries, 39);
                    _nextBoot = Math.Min(_nextBoot, Math.Max(now, _bootGraceUntil));
                }
                if (_kickLogs++ < 10)
                {
                    // what actually happens next (Tick: a player on screen first, else BootTick's early start)
                    var after = MemReader.State;
                    bool someone = _people.Values.Any(p => p.Uid > 0 && !p.NotPlayer && !_tried.Contains(p.Id) && InCurrentSession(p));
                    string what = after == MemReader.Status.Searching ? "a search is already running"
                        : after == MemReader.Status.Failed ? "5 searches failed - the next round starts 2 minutes after the last one, while a player is on screen"
                        : someone ? "searching with a player on screen"
                        : _bootUid > 0 ? (_nextBoot > now ? $"early start in {_nextBoot - now:0.0} s (another save was just loaded)" : "early start now")
                        : "waiting for a player on screen (no remembered player)";
                    Log.W($"NFHub opened without a player list (memory {st}{(retried ? ", failed search retried" : "")}) - {what}");
                }
            }
            catch (Exception e) { Log.ErrOnce("KickDiscovery", e); }
        }
    }

    /// Today's in-game date: FM's own top-bar date when readable, otherwise an estimate from
    /// players whose age the game reports and whose date of birth is in memory
    /// (age N means: N-th birthday passed, (N+1)-th not yet).
    static class GameDate
    {
        static readonly List<(DateTime lo, DateTime hi)> _obs = new();
        static DateTime? _today, _uiDate;
        // an ambiguous top-bar date that can only be estimated (≈, FromFm false): read with the order kept from an earlier
        // start (FM's language or date format may have changed since), or as the reading on or after _lastExact
        static DateTime? _guess;
        // the first date text in the top bar when _uiDate was read: once FM shows another one that can't be read exactly,
        // _uiDate is old
        static string _uiRaw;
        // the latest exact date of this save: FM's date doesn't go back within a save, so it is a floor for estimates
        static DateTime? _lastExact;

        /// _lastExact, unless the ages FM showed since put today before it (an older save of the same game reloaded
        /// without a new FM session): then there is no floor.
        static DateTime? Floor => _lastExact.HasValue && _obs.Count > 0 && _obs.Min(o => o.hi) < _lastExact.Value ? null : _lastExact;

        // day/month order of FM's dates: learned from an unambiguous top-bar date or FM's weekday, kept in the config
        // (DateOrder) for the next start; _orderNow: learned in this launch (a kept one may be from another FM language)
        static bool? _dayFirst;
        static bool _orderNow, _orderLoaded;
        static float _nextUi, _nextWide;
        static int _missPolls, _diagLogs, _guessLogs, _staleLogs, _ignoredLogs;
        // 0.10.23: FM's own date element (#Month in the top bar) showed a date in this launch: from then on only it counts.
        // Screens without it (a match, its team selection) show other dates - the next fixture's: '6/18/2027' and
        // '6/30/2027' were taken as FM's date on 11 Dec (36 minutes the first time) while FM was on 3/27 and 6/11.
        static bool _ownSeen;
        static readonly HashSet<string> _ignoredSeen = new();   // the ignored date texts logged so far (first 10)
        static bool _ambLogged, _missLogged;
        static readonly Regex DateRx = new Regex(@"(\d{1,2})[/.\-](\d{1,2})[/.\-](\d{4})");
        // 0.10.19: also 2026-09-24, and English month names (24 Sep 2026, Sep 24, 2026) in FM's own date element
        static readonly Regex YmdRx = new Regex(@"(?<!\d)(\d{4})[/.\-](\d{1,2})[/.\-](\d{1,2})(?!\d)");
        static readonly Regex DayNameRx = new Regex(@"(?<!\d)(\d{1,2})\.?\s+([A-Za-z]{3,9})\.?,?\s+(\d{4})(?!\d)");
        static readonly Regex NameDayRx = new Regex(@"(?<![A-Za-z])([A-Za-z]{3,9})\.?\s+(\d{1,2}),?\s+(\d{4})(?!\d)");
        static readonly string[] MonthNames = { "JAN", "FEB", "MAR", "APR", "MAY", "JUN", "JUL", "AUG", "SEP", "OCT", "NOV", "DEC" };
        static readonly string[] DayNames = { "SUN", "MON", "TUE", "WED", "THU", "FRI", "SAT" };   // DayOfWeek order

        /// FM's exact date, else an estimate: the top-bar date read as well as it can be, else the later of the last exact
        /// date of this save and the earliest date the ages FM showed allow (both are lower bounds).
        public static DateTime? Today => _uiDate ?? _guess ?? Later(Floor, _today);

        static DateTime? Later(DateTime? a, DateTime? b) => !a.HasValue ? b : !b.HasValue ? a : a.Value >= b.Value ? a : b;

        /// Today is FM's own top-bar date (exact). False: an estimate (ages, a date read with a kept order or after the
        /// last exact one), or not known yet.
        public static bool FromFm => _uiDate.HasValue;

        // 0.10.28, CA history on an FM build whose memory date NFHub doesn't know: the top-bar date is a list read's date
        // only while FM isn't moving through days. _uiTicks: _uiDate for any thread (ticks of the date, 0 = none);
        // _uiChangedAt: when a poll first saw it (realtime, main thread)
        static long _uiTicks;
        static float _uiChangedAt = -1000f;

        /// 0.10.28: FM's exact top-bar date as the last poll read it, for the index thread (ticks of the date; 0 = none).
        public static long TopBarTicks => System.Threading.Interlocked.Read(ref _uiTicks);

        /// 0.10.28: FromFm, and the same date for 10 s or more (two polls in a row saw it): FM isn't processing days. Main thread.
        public static bool FromFmSteady => _uiDate.HasValue && Time.realtimeSinceStartup - _uiChangedAt >= 10f;

        /// 0.10.28: after every poll, publish _uiDate for the index thread and note when it changed.
        static void NoteUi(float now)
        {
            long t = _uiDate.HasValue ? _uiDate.Value.Date.Ticks : 0L;
            if (t == System.Threading.Interlocked.Read(ref _uiTicks)) return;
            System.Threading.Interlocked.Exchange(ref _uiTicks, t);
            _uiChangedAt = now;
        }

        /// Another save was loaded: its date and players are different.
        public static void ResetSession()
        {
            _obs.Clear();
            _today = null;
            _uiDate = null;
            _uiRaw = null;
            _guess = null;
            _lastExact = null;
            _missPolls = 0;
            _ambLogged = _missLogged = false;
            System.Threading.Interlocked.Exchange(ref _uiTicks, 0L);   // 0.10.28
        }

        /// Every few seconds: read the date text in FM's top bar (#WeekDay 'SAT' + #Month '7/25/2026'). FM's own date
        /// element is tried first, then any text in the top bar; without a top bar (another skin) the whole screen, every
        /// 30 s, trusted only inside the age-based window.
        public static void TickUi(float now)
        {
            if (now < _nextUi) return;
            _nextUi = now + 5f;
            try
            {
                LoadOrder();
                var root = Ui.MainRoot();
                if (root is null) return;
                var scope = Ui.Q(root, "MainNav", null);
                bool wide = scope is null;
                if (wide) { if (now < _nextWide) return; _nextWide = now + 30f; scope = root; }
                string weekDay = wide ? null : TextOf(Ui.Q(scope, "WeekDay", null));
                var own = wide ? null : Ui.Q(scope, "Month", null);
                var list = UQueryExtensions.Query(scope).ToList();
                if (!(own is null)) list.Insert(0, own);
                string seen = null, guessRaw = null, guessHow = null;
                DateTime? guess = null;
                for (int i = 0; i < list.Count; i++)
                {
                    string text = TextOf(list[i]);
                    if (string.IsNullOrEmpty(text)) continue;
                    bool isOwn = i == 0 && !(own is null);
                    // the query lists #Month too (it is inside MainNav): read once, as FM's own element at 0
                    if (i > 0 && !(own is null) && list[i].Pointer == own.Pointer) continue;
                    if (!isOwn && _ownSeen)
                    {
                        // another text once FM's own element is known: never FM's date (nothing changes; logged once per text)
                        if (_ignoredLogs < 10)
                        {
                            // the date text only: Parse would learn the day/month order from it (Choose -> Learn)
                            var om = DateRx.Match(text);
                            if (!om.Success) om = YmdRx.Match(text);
                            string other = om.Success ? om.Value : null;
                            if (other != null && _ignoredSeen.Add(other))
                            {
                                _ignoredLogs++;
                                Log.W($"in-game date: '{other}' on screen ignored - FM's own date element shows no date now ({(wide ? "no top bar" : "top bar without it")}); the date stays {(Today.HasValue ? Today.Value.ToString("yyyy-MM-dd") : "unknown")}");
                            }
                        }
                        continue;
                    }
                    var d = Parse(text, wide, weekDay, isOwn, out string raw, out string how);
                    if (raw == null) continue;
                    if (isOwn) _ownSeen = true;
                    seen ??= raw;
                    if (d == null) continue;
                    // only an estimate (how says why); an exact date further on wins
                    if (how != null) { if (guess == null) { guess = d; guessRaw = raw; guessHow = how; } continue; }
                    if (_uiDate != d) Log.W($"in-game date from FM's top bar: {d:yyyy-MM-dd} ('{raw}'{(string.IsNullOrEmpty(weekDay) ? "" : $", {weekDay}")})");
                    _uiDate = d;
                    _uiRaw = seen;   // the first date text: what to compare later polls with, wherever d was read
                    _lastExact = d;
                    _guess = null;
                    _missPolls = 0;
                    return;
                }
                if (wide) return;
                if (seen != null)   // a poll without any date text changes nothing
                {
                    // FM moved on to a date that can't be read exactly (day and month both 12 or less): the exact date
                    // read before is old now - Today becomes an estimate (≈), at least that date (_lastExact)
                    if (_uiDate.HasValue && seen != _uiRaw)
                    {
                        if (_staleLogs++ < 6)
                            Log.W($"in-game date: FM's top bar now shows '{seen}', which can't be read exactly - {_uiDate:yyyy-MM-dd} ('{_uiRaw}') was FM's date before; an estimate from now on until it can");
                        _uiDate = null;
                        _uiRaw = null;
                    }
                    var g = _uiDate.HasValue ? null : guess;   // the exact date of the same text stays in use
                    if (_guess != g)
                    {
                        if (g != null && _guessLogs++ < 6)
                            Log.W($"in-game date ≈ {g:yyyy-MM-dd} from FM's top bar ('{guessRaw}'{(string.IsNullOrEmpty(weekDay) ? "" : $", {weekDay}")}): {guessHow} - an estimate until day and month can be told apart");
                        _guess = g;
                    }
                }
                if (_uiDate.HasValue || _guess != null) return;
                // what FM shows when no date could be read (once per save): tells a new date format or language apart
                if (seen != null)
                {
                    if (!_ambLogged && _diagLogs++ < 6)
                        Log.W($"in-game date: FM's top bar shows '{seen}'{(string.IsNullOrEmpty(weekDay) ? "" : $" ({weekDay})")} - day and month can't be told apart yet (ages wait for a day after the 12th, an English weekday, or players FM shows)");
                    _ambLogged = true;
                }
                else if (++_missPolls == 3 && !_missLogged && _diagLogs++ < 6)
                {
                    _missLogged = true;
                    Log.W($"in-game date: no date found in FM's top bar (date element: '{TextOf(own) ?? "none"}', weekday: '{weekDay ?? "none"}')");
                }
            }
            catch (Exception e) { Log.ErrOnce("GameDate ui", e); }
            finally { NoteUi(now); }   // 0.10.28: every poll, whichever way it ended
        }

        static string TextOf(VisualElement e)
        {
            var te = e?.TryCast<TextElement>();
            return te is null ? null : Ui.StripTags(te.text ?? "").Trim();
        }

        /// One text: a date in it (raw: the date text found, null when there is none; the date null when it can't be
        /// decided; how: null when exact, else why it is only an estimate). Month names only in FM's own date element
        /// (other top-bar texts may name a month).
        static DateTime? Parse(string text, bool wide, string weekDay, bool ownElement, out string raw, out string how)
        {
            raw = null;
            how = null;
            var m = DateRx.Match(text);
            if (m.Success)
            {
                raw = m.Value;
                return Choose(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value), wide, weekDay, out how);
            }
            m = YmdRx.Match(text);
            if (m.Success)
            {
                raw = m.Value;
                return Exact(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value), wide);
            }
            if (!ownElement) return null;
            m = DayNameRx.Match(text);
            int mo;
            if (m.Success && (mo = MonthOf(m.Groups[2].Value)) > 0)
            {
                raw = m.Value;
                return Exact(int.Parse(m.Groups[3].Value), mo, int.Parse(m.Groups[1].Value), wide);
            }
            m = NameDayRx.Match(text);
            if (m.Success && (mo = MonthOf(m.Groups[1].Value)) > 0)
            {
                raw = m.Value;
                return Exact(int.Parse(m.Groups[3].Value), mo, int.Parse(m.Groups[2].Value), wide);
            }
            return null;
        }

        static int MonthOf(string name)
        {
            string n = name.ToUpperInvariant();
            if (n.Length < 3) return 0;
            int i = Array.IndexOf(MonthNames, n.Substring(0, 3));
            return i < 0 ? 0 : i + 1;
        }

        static DateTime? Exact(int y, int mo, int d, bool wide)
        {
            if (y < 1900 || y > 2300 || mo < 1 || mo > 12 || d < 1 || d > DateTime.DaysInMonth(y, mo)) return null;
            var x = new DateTime(y, mo, d);
            return wide && !InWindow(x) ? null : x;
        }

        /// The order kept from an earlier start (config DateOrder), once.
        static void LoadOrder()
        {
            if (_orderLoaded) return;
            _orderLoaded = true;
            try
            {
                string v = Plugin.DateOrder?.Value ?? "";
                if (v == "DayFirst") _dayFirst = true;
                else if (v == "MonthFirst") _dayFirst = false;
            }
            catch { }
        }

        static void Learn(bool dayFirst, string why)
        {
            if (_orderNow && _dayFirst == dayFirst) return;
            bool changed = _dayFirst != dayFirst;
            _dayFirst = dayFirst;
            _orderNow = true;
            try
            {
                string v = dayFirst ? "DayFirst" : "MonthFirst";
                if (Plugin.DateOrder != null && Plugin.DateOrder.Value != v) Plugin.DateOrder.Value = v;
            }
            catch { }
            if (changed && _diagLogs++ < 6) Log.W($"in-game date: FM writes the {(dayFirst ? "day" : "month")} first ({why})");
        }

        /// FM's weekday next to the date ('SAT', 'Saturday'; English only: other languages give no answer) picks the one
        /// candidate on that weekday.
        static DateTime? ByWeekDay(List<DateTime> c, string weekDay)
        {
            if (string.IsNullOrEmpty(weekDay)) return null;
            string w = weekDay.Trim().TrimEnd('.').ToUpperInvariant();
            if (w.Length < 3) return null;
            w = w.Substring(0, 3);
            if (Array.IndexOf(DayNames, w) < 0) return null;
            var hits = c.Where(x => DayNames[(int)x.DayOfWeek] == w).ToList();
            return hits.Count == 1 ? hits[0] : null;
        }

        static bool InWindow(DateTime x)
        {
            if (_obs.Count == 0) return false;
            var lo = _obs.Max(o => o.lo).AddDays(-3);
            var hi = _obs.Min(o => o.hi).AddDays(3);
            return x >= lo && x <= hi;
        }

        /// "a/b/y": decide day/month order. Unambiguous dates teach the order; ambiguous ones use FM's English weekday,
        /// then the order learned in this launch, then the age-based window when it holds one of the two readings. Else
        /// only an estimate (how says why, shown with ≈): of the readings the ages FM showed allow and that aren't before
        /// FM's last exact date of this save (its date doesn't go back), the one in the order kept from an earlier start
        /// (FM's language may have changed since), else the one nearest after that last exact date; otherwise no date
        /// (Today falls back to the lower bounds). Text found by the wide fallback scan is only trusted inside the
        /// age-based window.
        static DateTime? Choose(int a, int b, int y, bool wide, string weekDay, out string how)
        {
            how = null;
            if (!wide)
            {
                if (a > 12 && b <= 12) Learn(true, $"'{a}/{b}/{y}'");
                else if (b > 12 && a <= 12) Learn(false, $"'{a}/{b}/{y}'");
            }
            if (y < 1900 || y > 2300) return null;
            var c = new List<DateTime>();
            try { if (a >= 1 && a <= 12 && b >= 1 && b <= DateTime.DaysInMonth(y, a)) c.Add(new DateTime(y, a, b)); } catch { }
            try { if (b >= 1 && b <= 12 && a >= 1 && a <= DateTime.DaysInMonth(y, b)) c.Add(new DateTime(y, b, a)); } catch { }
            c = c.Distinct().ToList();
            if (c.Count == 0) return null;
            DateTime? pick = null;
            if (c.Count == 1) pick = c[0];
            else if ((pick = ByWeekDay(c, weekDay)) != null)
            {
                if (!wide) Learn(pick.Value.Day == a, $"'{a}/{b}/{y}' is a {DayNames[(int)pick.Value.DayOfWeek]}");
            }
            else if (_dayFirst.HasValue && _orderNow)
                pick = _dayFirst.Value ? new DateTime(y, b, a) : new DateTime(y, a, b);
            else
            {
                var inW = c.Where(InWindow).ToList();
                if (inW.Count == 1) pick = inW[0];
                else if (!wide)
                {
                    // both readings are valid dates here (c holds two)
                    var floor = Floor;
                    var s = (_obs.Count == 0 ? c : inW).Where(x => !floor.HasValue || x >= floor.Value).ToList();
                    DateTime? ordered = !_dayFirst.HasValue ? null : _dayFirst.Value ? new DateTime(y, b, a) : new DateTime(y, a, b);
                    if (ordered.HasValue && s.Contains(ordered.Value))
                    {
                        pick = ordered;
                        how = "read with the day/month order kept from an earlier start";
                    }
                    else if (floor.HasValue && s.Count > 0)
                    {
                        pick = s.Min();
                        how = $"the reading nearest after {floor:yyyy-MM-dd}, FM's last exact date";
                    }
                }
            }
            if (pick != null && wide && !InWindow(pick.Value)) return null;
            return pick;
        }

        public static void Observe(PersonData pd)
        {
            if (!Game.InCurrentSession(pd)) return;   // a late answer about the previous save's player
            if (pd.Age < 0 || pd.Rec == null || pd.Rec.DobYear < 1900 || pd.Rec.DobDay < 1) return;
            try
            {
                var dob = new DateTime(pd.Rec.DobYear, 1, 1).AddDays(pd.Rec.DobDay - 1);
                var lo = dob.AddYears(pd.Age);
                var hi = dob.AddYears(pd.Age + 1).AddDays(-1);
                _obs.Add((lo, hi));
                if (_obs.Count > 40) _obs.RemoveAt(0);
                // the game moves on: drop the oldest observations until they agree again
                while (_obs.Count > 1)
                {
                    var l = _obs.Max(o => o.lo);
                    var h = _obs.Min(o => o.hi);
                    if (l <= h) break;
                    _obs.RemoveAt(0);
                }
                var before = _today;
                _today = _obs.Max(o => o.lo);
                // only while it is the date in use: next to FM's exact top-bar date the line read like a second date (0.10.20 check)
                if (before == null && !_uiDate.HasValue) Log.W($"in-game date estimated: {_today:yyyy-MM-dd} or later");
            }
            catch { }
        }

        /// Age in whole years on today's in-game date (null until known).
        public static int? AgeOf(PlayerRecord r) => r == null ? null : AgeOf(r.DobDay, r.DobYear);

        public static int? AgeOf(StaffRecord r) => r == null ? null : AgeOf(r.DobDay, r.DobYear);

        /// Age in whole years for a date of birth stored as day-of-year + year (null until the date is known).
        public static int? AgeOf(int dobDay, int dobYear)
        {
            var today = Today;
            if (today == null || dobYear < 1900 || dobDay < 1) return null;
            var dob = new DateTime(dobYear, 1, 1).AddDays(dobDay - 1);
            var t = today.Value;
            int age = t.Year - dob.Year;
            if (t < dob.AddYears(age)) age--;
            return age;
        }
    }
}
