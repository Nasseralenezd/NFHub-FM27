using System;
using System.Collections.Generic;
using SI.Bindable;
using SI.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace FM27CAPA
{
    /// When a player table is sorted by FM's Ability or Potential column (which show the true CA / PA),
    /// re-orders the rows by the true values, in FM's chosen direction. FM sorts on its own scouted
    /// estimate; its list view maps display rows to its source rows through an index list
    /// (StreamedListView.Indices), so the mod rewrites that list and refreshes the view, and writes it
    /// again whenever FM re-sorts. Only the rows FM has listed are sorted ("first 10000 shown").
    static class TableSort
    {
        class State
        {
            public IntPtr Src;
            public int Count, IdxVer;
            public bool Ca, Asc;
            public int[] Order;      // null: not sortable (rows aren't readable players)
            public int[] Ids;        // person index of each source row the order was built from (-1: none)
            public int Writes;
            public float LastWrite = -100f;
            public readonly Queue<float> WriteTimes = new();
            public bool GaveUp;      // FM kept putting its own order back: leave this sort to FM
        }

        static readonly Dictionary<IntPtr, State> _state = new();
        static string _ascCls, _descCls;
        static int _logs;

        // How the view is redrawn after the row order is written. Refresh() makes FM sort again
        // (seen in game, 0.4.4: its order was back within 30-100 ms), so the rows on screen are re-bound:
        //   0: re-bind the bound rows, with FM's keep-selection steps around the write (works, 0.4.5 log)
        //   1: FM's "items changed" flag (SetDirty Items), a fallback that also keeps the selection
        // When FM restores its own order (same rows) within 1.5 s of a write, the fallback is used for the launch.
        static int _strategy;
        static readonly string[] StrategyNames = { "rebind rows + keep selection", "mark items dirty" };

        static bool Classes()
        {
            if (_ascCls != null) return true;
            try
            {
                _ascCls = StreamedTable.Header.SortIconClassFor(true, 0);
                _descCls = StreamedTable.Header.SortIconClassFor(false, 0);
                Log.W($"table sort icon classes: ascending '{_ascCls}', descending '{_descCls}'");
            }
            catch (Exception e) { Log.ErrOnce("sort icon classes", e); _ascCls = _descCls = ""; }
            return !string.IsNullOrEmpty(_ascCls);
        }

        /// Is this header column the table's primary sort? (and in which direction)
        static bool IsPrimarySort(VisualElement headerCol, out bool ascending)
        {
            ascending = false;
            if (headerCol is null || !Classes()) return false;
            var icon = Ui.Q(headerCol, "SortIcon", null);
            if (icon is null) return false;
            if (icon.ClassListContains(_descCls)) return true;
            if (icon.ClassListContains(_ascCls)) { ascending = true; return true; }
            return false;
        }

        public static void Forget(IntPtr table) => _state.Remove(table);

        /// Once per tick for each table showing CA / PA in its Ability / Potential columns.
        /// Returns true when it re-ordered the rows (the caller repaints them right away).
        public static bool Tick(StreamedTable table, VisualElement abCol, VisualElement poCol)
        {
            if (!Plugin.SortByTrueValues.Value) return false;
            var tp = table.Pointer;
            // rows are matched to players through the person reference rule: only while it is trusted
            if (!Game.RefRuleTrusted) { _state.Remove(tp); return false; }
            bool asc, ca;
            if (IsPrimarySort(abCol, out asc)) ca = true;
            else if (IsPrimarySort(poCol, out asc)) ca = false;
            else { _state.Remove(tp); return false; }

            if (table.IsSorting) return false;               // FM is still sorting: wait
            int ver = MemReader.IndexVersion;
            if (ver == 0) return false;                       // no player index yet
            var src = table.SourceData;
            var idx = table.Indices;
            if (src is null || idx is null) return false;
            var coll = src.TryCast<Il2CppSystem.Collections.ICollection>();
            if (coll is null) return false;
            int n = coll.Count;
            if (n < 2 || idx.Count != n) return false;

            _state.TryGetValue(tp, out var s);
            bool newSort = s == null || s.Src != src.Pointer || s.Count != n || s.Ca != ca || s.Asc != asc;
            if (newSort || s.IdxVer != ver)
            {
                // sort keys as fresh as the numbers in the cells: Compute reads them live (1.0.1, S4). The list itself is read
                // again here only with RereadListMinutes set (0, the default and the user's wish: only on a save load, in a
                // new in-game month or with Read again); its new version then re-sorts once more
                if (newSort) MemReader.RefreshIndexIfOlderThan(60);
                s = Compute(src, idx, n, ca, asc, ver);
                _state[tp] = s;
            }
            if (s.Order == null || s.GaveUp || Matches(idx, s.Order)) return false;
            // the rows must still be the ones the order was built from (FM can refill the same list, or a
            // new search can land at the old list's address with the same count) - checked first, so
            // new rows aren't mistaken for FM putting its order back
            if (!SameRows(src, s.Ids, n))
            {
                s = Compute(src, idx, n, ca, asc, ver);
                _state[tp] = s;
                if (s.Order == null || Matches(idx, s.Order)) return false;
            }
            float now = Time.realtimeSinceStartup;
            if (s.Writes > 0 && now - s.LastWrite < 1.5f && _strategy < StrategyNames.Length - 1)
            {
                // same rows, FM's order back right after our write: redraw differently from now on
                Log.W($"table sort: FM restored its order {(now - s.LastWrite) * 1000:0} ms after '{StrategyNames[_strategy]}' - trying '{StrategyNames[_strategy + 1]}'");
                _strategy++;
            }
            // FM re-sorting after every write would make the list redraw endlessly: stop after 6 in 15 s
            while (s.WriteTimes.Count > 0 && now - s.WriteTimes.Peek() > 15f) s.WriteTimes.Dequeue();
            if (s.WriteTimes.Count >= 6)
            {
                s.GaveUp = true;
                Log.W($"table sort by true {(ca ? "CA" : "PA")}: FM keeps restoring its own order - left to FM for this sort");
                return false;
            }
            s.WriteTimes.Enqueue(now);
            int strategy = _strategy;
            // FM's own re-sort steps keep the selected player selected at its new row
            if (strategy == 0) { try { table.CacheSelectionForReSort(); } catch (Exception e) { Log.ErrOnce("sort selection cache", e); } }
            for (int k = 0; k < n; k++) idx[k] = s.Order[k];
            int rebound = Redraw(table, strategy);
            if (strategy == 0) { try { table.TryRestoreCachedSelection(); } catch (Exception e) { Log.ErrOnce("sort selection restore", e); } }
            s.LastWrite = Time.realtimeSinceStartup;
            if (++s.Writes <= 3 || s.Writes % 50 == 0)
                Log.W($"table sorted by true {(ca ? "CA" : "PA")} ({(asc ? "ascending" : "descending")}, {n} rows, write #{s.Writes}, " +
                      $"redraw '{StrategyNames[strategy]}'{(rebound >= 0 ? $", {rebound} rows re-bound" : "")})");
            return true;
        }

        /// Show the new order without asking FM to sort again. Returns the number of rows re-bound (-1: flag set).
        static int Redraw(StreamedTable table, int strategy)
        {
            if (strategy == 0)
            {
                try
                {
                    var rows = new List<(VisualElement el, int view)>();
                    var bound = table.m_boundElements;
                    if (!(bound is null))
                        foreach (var kv in bound) rows.Add((kv.Key, kv.Value));   // copy: re-binding may touch the dictionary
                    foreach (var (el, view) in rows) table.OnRebindItem(el, view);
                    if (rows.Count > 0) return rows.Count;
                }
                catch (Exception e) { Log.ErrOnce("sort rebind", e); }
            }
            try { table.SetDirty(StreamedListView.DirtyFlags.Items); }
            catch (Exception e) { Log.ErrOnce("sort mark dirty", e); }
            return -1;
        }

        /// The person index of a source row (-1 if it isn't a person reference).
        static int RowIndex(Il2CppSystem.Collections.IList src, int i)
        {
            var o = src[i];
            return o is null ? -1 : Game.IndexOfRef(Game.AsRef(o.TryCast<TypedValue>()));
        }

        /// A 17-row sample of the source list still holds the people the order was built from.
        static bool SameRows(Il2CppSystem.Collections.IList src, int[] ids, int n)
        {
            if (ids == null) return true;
            for (int j = 0; j <= 16; j++)
            {
                int i = (int)((long)(n - 1) * j / 16);
                int cur = -1;
                try { cur = RowIndex(src, i); } catch { }
                if (cur != ids[i]) return false;
            }
            return true;
        }

        static State Compute(Il2CppSystem.Collections.IList src, Il2CppSystem.Collections.Generic.List<int> idx, int n, bool ca, bool asc, int ver)
        {
            var s = new State { Src = src.Pointer, Count = n, Ca = ca, Asc = asc, IdxVer = ver };
            var key = new int[n];
            var key2 = new int[n];
            var pos = new int[n];           // FM's current place of each source row: keeps its order among equal values
            for (int k = 0; k < n; k++)
            {
                int i = idx[k];
                if (i < 0 || i >= n) return s;   // not a permutation of the rows: leave it alone
                pos[i] = k;
            }
            int resolved = 0;
            // 1.0.1 (S4): the numbers as they are now, as in the cells; the list can be weeks old in the game. One read per
            // row, once per sort (10,000 rows: about 5 ms in a test outside FM; the log line below says what it took), no more
            // after 20 ms: then the list's own numbers, as for a player who can't be read now
            int live = 0;
            long liveTicks = 0, liveMax = System.Diagnostics.Stopwatch.Frequency / 50;
            string itemType = null;
            var ids = new int[n];
            s.Ids = ids;
            for (int i = 0; i < n; i++)
            {
                key[i] = key2[i] = int.MinValue;
                ids[i] = -1;
                try
                {
                    var o = src[i];
                    if (o is null) continue;
                    if (itemType == null) { try { itemType = o.GetIl2CppType().Name; } catch { itemType = "?"; } }
                    var tv = o.TryCast<TypedValue>();
                    int index = Game.IndexOfRef(Game.AsRef(tv));
                    ids[i] = index;
                    var pi = index >= 0 ? MemReader.ByIndex(index) : null;
                    if (pi == null) continue;
                    var rec = pi.Rec;
                    if (liveTicks < liveMax)
                    {
                        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                        var r = MemReader.ReadNow(pi);
                        liveTicks += System.Diagnostics.Stopwatch.GetTimestamp() - t0;
                        if (r != null) { rec = r; live++; }
                    }
                    key[i] = ca ? rec.CA : rec.PA;
                    key2[i] = ca ? rec.PA : rec.CA;
                    resolved++;
                }
                catch (Exception e) { Log.ErrOnce("table sort row", e); }
            }
            if (_logs++ < 6)
                Log.W($"table sort by true {(ca ? "CA" : "PA")}: {resolved}/{n} rows are known players (row type {itemType ?? "none"}), {live} read live in {liveTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency:0.0} ms");
            if (resolved < n * 0.9) return s;   // not a list of players the index knows: FM's order stays

            var order = new int[n];
            for (int i = 0; i < n; i++) order[i] = i;
            int dir = asc ? 1 : -1;
            Array.Sort(order, (a, b) =>
            {
                bool ua = key[a] == int.MinValue, ub = key[b] == int.MinValue;
                if (ua != ub) return ua ? 1 : -1;                      // unknown rows last
                int c = dir * key[a].CompareTo(key[b]);
                if (c == 0) c = dir * key2[a].CompareTo(key2[b]);
                return c != 0 ? c : pos[a].CompareTo(pos[b]);
            });
            s.Order = order;
            return s;
        }

        /// Cheap check that the view still uses our order: the first 60 rows and a spread sample.
        static bool Matches(Il2CppSystem.Collections.Generic.List<int> idx, int[] order)
        {
            int n = order.Length;
            for (int k = 0; k < Math.Min(60, n); k++) if (idx[k] != order[k]) return false;
            for (int k = 60; k < n; k += 97) if (idx[k] != order[k]) return false;
            return idx[n - 1] == order[n - 1];
        }
    }
}
