using System;
using System.Collections.Generic;
using System.Linq;
using SI.Bindable;
using SI.Core;
using UnityEngine;

namespace FM27CAPA
{
    /// NFHub's VALUE sort (0.10.7; the user: "i cant sort those fix"). FM's transfer value isn't in memory: the VALUE
    /// column asks FM (TransferValueRange - the range FM's scouts and agents give, as FM's own screens show it) for the
    /// rows on screen only. Sorting by it needs a value for every player in the list, so a VALUE sort asks FM for
    /// them, ValueInFlight at a time, the HubBoard way: callbacks only record the answer, the requests are released
    /// from the tick, a slow answer times out and is asked again. Answers are kept per player for the in-game date
    /// (the rows' own answers too). A list longer than ValueSortMax asks about its ValueSortMax highest-PA players
    /// (the valuable ones are among them); the others follow them by CA. The list is sorted again once every value
    /// asked for is in. No value from FM ("No information from agent", or no answer) sorts last either way.
    static partial class Hub
    {
        sealed class ValueAsk
        {
            public int Index, Session;
            public float At;
            public Bindings.Key Key;
            public bool Answered;
            public double V = -1, Rec = -1;   // Rec: 1.0.1 (M8), the record's own number
            public string Text = "";
        }

        const int ValueInFlight = 100, ValueSortMax = 2000, ValueTries = 2;
        const float ValueTimeout = 3f, ValueRetryAfter = 2f;

        static readonly Dictionary<int, (double v, double rec, string text)> _valueOf = new();   // player index -> FM's value (v < 0: none), the same by its record's numbers (1.0.1 (M8)) and the text shown
        static bool _valueByRecord;   // 1.0.1 (M8): a text FM gave can't be read for certain (ValueRead): sort by the record's numbers
        static readonly Dictionary<int, ValueAsk> _valueAsks = new();                 // in flight
        static readonly Dictionary<int, (int tries, float next)> _valueRetry = new(); // asked without an answer: try again later
        static readonly List<int> _valueTargets = new();                              // the players the shown VALUE sort needs a value for
        static int _valueSession, _valueAsked, _valueKnownBefore;
        static float _valueLastTick, _valueStartAfter, _valueWaitSince = -1f;
        static bool _valueBig, _valueRefsLogged;                                       // _valueBig: the list is longer than ValueSortMax
        static int _valueListCount;
        static System.DateTime? _valuesDate;

        /// The VALUE sort is the one shown (players and CLUB modes: staff have no transfer value).
        static bool ValueSortOn => !_staffMode && _sort == SortKey.Value;

        /// The number the VALUE sort goes by: FM's value, -1 = none known.
        static double ValueKey(PlayerInfo p) => _valueOf.TryGetValue(p.Index, out var x) ? ValueNum(x) : -1;

        /// 1.0.1 (M8): the text's middle (FM in English: as always), or the record's for every player once one text couldn't be
        /// read for certain. The two are on different scales (the shown currency, FM's own), so never both in one list.
        static double ValueNum((double v, double rec, string text) x) => _valueByRecord ? x.rec : x.v;

        /// The text FM gave for this player's value (null: not asked yet).
        static string CachedValueText(PlayerInfo p) => _valueOf.TryGetValue(p.Index, out var x) ? x.text : null;

        /// Remember FM's answer (also from inside FM's callbacks: nothing else happens here, no throws).
        /// Right after ValueRead: its record number (_readRec) goes with it, once. No text (FM gave nothing): no number.
        static void NoteValue(int index, double v, string text)
        {
            double rec = string.IsNullOrEmpty(text) ? -1 : _readRec;
            _readRec = -1;
            NoteValue(index, v, text, rec);
        }

        static void NoteValue(int index, double v, string text, double rec)
        {
            try { _valueOf[index] = (v, rec, text ?? ""); } catch { }
        }

        /// From Requery, after the players query: the players a VALUE sort needs a value for. None missing: the order
        /// just made is the final one.
        static void ValueQueried(List<PlayerInfo> res)
        {
            // 1.0.1 (S1): the in-game date may have moved while NFHub was closed: Open queries before ValueTick's look at
            // the date, and the old date's values counted as known - the list stayed in their order
            ExpireValues();
            _valueTargets.Clear();
            _valueBig = false;
            _valueListCount = res.Count;
            if (!ValueSortOn) { _valueWaitSince = -1f; return; }
            IEnumerable<PlayerInfo> want = res;
            if (res.Count > ValueSortMax)
            {
                _valueBig = true;
                want = res.OrderByDescending(p => p.Rec.PA).ThenByDescending(p => p.Rec.CA).ThenBy(p => p.Index).Take(ValueSortMax);
            }
            int known = 0;
            foreach (var p in want)
            {
                _valueTargets.Add(p.Index);
                if (_valueOf.ContainsKey(p.Index)) known++;
            }
            int missing = _valueTargets.Count - known;
            if (missing == 0) { _valueWaitSince = -1f; return; }
            if (_valueWaitSince >= 0f) return;   // already asking (another filter while waiting): the same wait goes on
            _valueWaitSince = Time.realtimeSinceStartup;
            _valueAsked = missing;
            _valueKnownBefore = known;
            Log.W($"NFHub value sort: asking FM for {missing:N0} values ({known:N0} known already)" +
                  (_valueBig ? $"; the list has {res.Count:N0} players, the {ValueSortMax:N0} with the highest PA are asked" : ""));
        }

        /// From Hub.Tick (main thread, outside FM's callbacks).
        static void ValueTick(float now)
        {
            // a long frame (autosave, alt-tab) must not time out the asks FM hasn't had a chance to answer
            float gap = now - _valueLastTick;
            _valueLastTick = now;
            if (gap > 1f) foreach (var a in _valueAsks.Values) a.At += gap;

            ExpireValues();

            // finish answered / timed-out asks: release their requests here, never inside a callback
            if (_valueAsks.Count > 0)
            {
                List<ValueAsk> done = null;
                foreach (var a in _valueAsks.Values)
                    if (a.Answered || a.Session != _valueSession || now - a.At > ValueTimeout) (done ??= new List<ValueAsk>()).Add(a);
                if (done != null)
                    foreach (var a in done)
                    {
                        _valueAsks.Remove(a.Index);
                        Game.Release(a.Key);
                        if (a.Session != _valueSession) continue;
                        if (a.Answered) { NoteValue(a.Index, a.V, a.Text, a.Rec); _valueRetry.Remove(a.Index); continue; }
                        int t = _valueRetry.TryGetValue(a.Index, out var r) ? r.tries + 1 : 1;
                        if (t < ValueTries) { _valueRetry[a.Index] = (t, now + ValueRetryAfter); continue; }
                        _valueRetry.Remove(a.Index);
                        if (!_valueOf.ContainsKey(a.Index)) NoteValue(a.Index, -1, "", -1);   // never answered: sorts with the unknown ones
                    }
            }

            if (!ValueSortOn || !IsOpen)
            {
                if (_valueAsks.Count > 0) ReleaseValueAsks();   // another sort, or closed: the answers so far stay
                return;
            }
            if (_valueWaitSince < 0f) return;
            if (Game.ReferencesDisabled)
            {
                // FM's person references were found wrong: nothing can be asked - keep the order made from what is known
                ReleaseValueAsks();
                _valueWaitSince = -1f;
                if (!_valueRefsLogged) { _valueRefsLogged = true; Log.W("NFHub value sort: person references are off - FM can't be asked for values"); }
                return;
            }

            // ask about the players still missing
            int missing = 0;
            foreach (var idx in _valueTargets)
            {
                if (_valueOf.ContainsKey(idx)) continue;
                missing++;
                if (_valueAsks.Count >= ValueInFlight || now < _valueStartAfter || _valueAsks.ContainsKey(idx)) continue;
                if (_valueRetry.TryGetValue(idx, out var r) && now < r.next) continue;
                if (!StartValueAsk(idx, now)) _valueStartAfter = now + 2f;   // references can't be made right now: back off
            }
            if (missing > 0) return;

            // every value asked for is in: sort again, from page 1 (the order is new)
            int known = 0;
            foreach (var idx in _valueTargets) if (_valueOf.TryGetValue(idx, out var x) && ValueNum(x) >= 0) known++;
            float secs = now - _valueWaitSince;
            _valueWaitSince = -1f;
            Log.W($"NFHub value sort: {_valueTargets.Count:N0} players, {known:N0} with a value from FM, {_valueTargets.Count - known:N0} without " +
                  $"(no information from agent, or no answer); {_valueAsked:N0} asked in {secs:0.0} s" +
                  (_valueBig ? $" (the {ValueSortMax:N0} highest PA of {_valueListCount:N0})" : ""));
            Requery(keepPage: false);
        }

        static bool StartValueAsk(int index, float now)
        {
            var tv = Game.MakePersonValue(index);
            if (tv is null) return false;
            var a = new ValueAsk { Index = index, Session = _valueSession, At = now };
            // record only: the release and the sort happen in ValueTick
            a.Key = Game.RequestRaw(tv, "TransferValueRange",
                v => { a.Text = ValueRead(v, out double num); a.V = num; a.Rec = _readRec; a.Answered = true; },
                () => { a.Text = ""; a.V = a.Rec = -1; a.Answered = true; });
            if (a.Key.m_key == 0) return false;   // FM took no request
            _valueAsks[index] = a;
            return true;
        }

        /// Close, another sort: drop the requests in flight (answers already in are kept).
        static void ReleaseValueAsks()
        {
            foreach (var a in _valueAsks.Values)
            {
                if (a.Answered && a.Session == _valueSession) NoteValue(a.Index, a.V, a.Text, a.Rec);
                Game.Release(a.Key);
            }
            _valueAsks.Clear();
        }

        /// Another save: the values belong to the old one.
        static void ResetValues()
        {
            _valueSession++;
            ReleaseValueAsks();
            _valueOf.Clear();
            _valueByRecord = false;   // 1.0.1 (M8): seen again with the first text that needs it
            _valueRetry.Clear();
            _valueTargets.Clear();
            _valueWaitSince = -1f;
            _valueStartAfter = 0f;
            _valuesDate = null;   // the next date seen belongs to this save
        }

        /// Values move as days pass (FM values players again, scouts learn more): once the in-game date has moved,
        /// the values learned are dropped and asked again (Tick's date check queries the list again).
        static void ExpireValues()
        {
            var today = GameDate.Today;
            if (!today.HasValue || _valuesDate == today) return;
            bool had = _valueOf.Count > 0 && _valuesDate.HasValue;   // values learned before the date was known belong to it
            _valuesDate = today;
            if (!had) return;
            _valueSession++;   // answers still on their way are for the old date
            ReleaseValueAsks();
            _valueOf.Clear();
            _valueByRecord = false;   // 1.0.1 (M8)
            _valueRetry.Clear();
            Log.W($"NFHub values: in-game date is {today:d MMM yyyy} - values learned earlier will be asked again");
        }

        /// The status line's VALUE note: how far FM's answers are, and which players were asked on a long list.
        static string ValueStatus()
        {
            if (!ValueSortOn) return "";
            if (Game.ReferencesDisabled) return "   ·   values can't be asked from FM now";
            if (_valueWaitSince >= 0f)
            {
                int have = 0;
                foreach (var idx in _valueTargets) if (_valueOf.ContainsKey(idx)) have++;
                return $"   ·   asking FM for values {have:N0} / {_valueTargets.Count:N0}";
            }
            return _valueBig ? $"   ·   by value: the {ValueSortMax:N0} highest PA first" : "";
        }
    }
}
