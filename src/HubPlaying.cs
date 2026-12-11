using System;
using System.Collections.Generic;
using System.Linq;
using SI.Bindable;
using SI.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace FM27CAPA
{
    /// PLAYING TIME column (0.10.23; the user, on the CLUB list: "add playing time from the contract here"): the
    /// playing time agreed in the player's contract (FM's AgreedPlayingTime: Star Player, Regular Starter, Squad
    /// Player ...), asked from FM for the rows on screen, as CLUB and VALUE are. The property is looked up once on
    /// FM's contract reference (capa.log "NFHub playing time"). Not sortable yet: FM's answers are compared with the
    /// contract's bytes in memory (capa.log "NFHub playing time memory") to find where FM keeps it, so a later version
    /// can sort and filter by it for every player.
    /// FM's answer for FullContract.AgreedPlayingTime is a record (DynamicReference) { DisplayValue "Important Player",
    /// SortValue 23 } (read through the MCPFM bridge, 11 Dec; the first build showed the record's type name
    /// "SI.Bindable.DynamicReference" in every row). A player FM's scouts don't know answers "Scouting Required": shown
    /// dim, and kept out of the memory comparison.
    static partial class Hub
    {
        static string[] _ptPaths;                                              // FullContract.<property>, best first
        static readonly Dictionary<int, string> _ptOf = new();                 // player index -> FM's text (this in-game date)
        static readonly List<(int index, string text)> _ptPending = new();     // FM's answers for the memory comparison
        static readonly Dictionary<int, (string text, byte[] bytes)> _ptSamples = new();
        static int _ptAnswerLogs, _ptNullLogs, _ptCalibLogs, _ptCalibAt = 30;
        static float _ptTick;
        static System.DateTime? _ptDate;
        const int PtWindow = 0xB0, PtMaxSamples = 600;

        /// Names FM may give the contract's playing time, best first (AgreedPlayingTime is in FM's metadata).
        static readonly string[] PtWanted = { "AgreedPlayingTimeText", "AgreedPlayingTimeString", "AgreedPlayingTimeName", "AgreedPlayingTime", "PlayingTime" };

        /// The paths the column asks (at most two: a second answers when the first gives no text). Looked up once on
        /// FM's contract reference; AgreedPlayingTime when it lists none of PtWanted.
        static string[] PlayingPaths()
        {
            if (_ptPaths != null) return _ptPaths;
            var found = new List<string>();
            try
            {
                Game.LoadNames();
                var list = new Il2CppSystem.Collections.Generic.List<SI.Bindable.Reference.Core.PropertyID>();
                FM.UI.ContractReference.GetPropertiesInternal(list);
                var names = new HashSet<string>();
                var about = new List<string>();
                for (int i = 0; i < list.Count; i++)
                {
                    string n = Game.PN(list[i].ID);
                    names.Add(n);
                    if (n.IndexOf("Playing", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("Squad", StringComparison.OrdinalIgnoreCase) >= 0
                        || n.IndexOf("Status", StringComparison.OrdinalIgnoreCase) >= 0)
                        about.Add(n);
                }
                foreach (var w in PtWanted) if (names.Contains(w)) found.Add(w);
                Log.W($"NFHub playing time: FM's contract reference has {list.Count} properties; about playing time / squad / status: {(about.Count == 0 ? "none" : string.Join(", ", about))}");
            }
            catch (Exception e) { Log.ErrOnce("NFHub playing time properties", e); }
            if (found.Count == 0) found.Add("AgreedPlayingTime");
            _ptPaths = found.Take(1).Select(n => "FullContract." + n).ToArray();   // the description is a long sentence
            Log.W($"NFHub playing time: the column asks FM for {string.Join(" (then ", _ptPaths)}{(_ptPaths.Length > 1 ? ")" : "")}");
            return _ptPaths;
        }

        /// A playing time to show: a short text with letters (not a number, not a reference's dump).
        static bool PlayingUsable(string t) => t.Length > 0 && t.Length <= 32 && t.Any(char.IsLetter) && t.IndexOf('{') < 0 && t.IndexOf('=') < 0
            && !t.StartsWith("SI.", StringComparison.Ordinal) && t.IndexOf("Reference", StringComparison.Ordinal) < 0;

        /// FM's text when its scouts don't know the player (no playing time shown): dim, not compared with memory.
        static bool PlayingHidden(string t) => t.IndexOf("Scouting", StringComparison.OrdinalIgnoreCase) >= 0;

        /// FM's text for a playing time answer: the record's DisplayValue (FM27), else the plain text.
        static string PlayingText(TypedValue v, out string sort)
        {
            sort = "";
            string text = null;
            try
            {
                var dv = Game.RecordValue(v, "DisplayValue");
                if (!(dv is null)) text = dv.AsString();
                var sv = Game.RecordValue(v, "SortValue");
                if (!(sv is null)) sort = sv.AsString() ?? "";
            }
            catch { }
            if (text is null) { try { text = v.AsString(); } catch { } }
            return text ?? "";
        }

        /// The cell's text before FM answers: "–" without a contract (free agent), FM's earlier answer, or nothing.
        static void PaintPlaying(RowUi row, PlayerInfo p)
        {
            if (row.Playing is null) return;
            PlayingDateCheck();   // a page painted on opening NFHub on a later date mustn't show the old date's answers
            bool none = p.EndYear == 0;
            string t = none ? "–" : _ptOf.TryGetValue(p.Index, out var known) ? known : "";
            row.Playing.text = t;
            row.Playing.style.color = new StyleColor(none || PlayingHidden(t) ? Dim : Txt);
        }

        /// From FetchExtras (a row on screen): FM's playing time for the player. Free agents aren't asked.
        static void FetchPlaying(RowUi row, PlayerInfo p, int gen, TypedValue tv)
        {
            if (row.Playing is null || p.EndYear == 0) return;
            var paths = PlayingPaths();
            int shown = int.MaxValue;   // the rank of the path whose answer the cell shows
            var missed = new HashSet<int>();   // paths that answered nothing to show
            // every path answered without a text (contract ended since memory was read...): an earlier answer goes
            void Missed(int rank)
            {
                missed.Add(rank);
                if (missed.Count < paths.Length || shown != int.MaxValue || gen != _fetchGen) return;
                _ptOf.Remove(p.Index);
                if (IsOpen) row.Playing.text = "";
            }
            for (int k = 0; k < paths.Length; k++)
            {
                int rank = k;
                string path = paths[k];
                var key = Game.RequestRaw(tv, path, v =>
                {
                    // inside FM's callback: fields and the cell only
                    string type = "";
                    try { type = v.DataType?.Name ?? ""; } catch { }
                    string raw = PlayingText(v, out var sort);
                    string text = Clean(raw).Trim();
                    bool ok = PlayingUsable(text);
                    if (_ptAnswerLogs < 12)
                    {
                        _ptAnswerLogs++;
                        Log.W($"NFHub playing time: {p.Name} {path}: {type} '{raw}'{(sort.Length > 0 ? " (sort " + sort + ")" : "")}{(ok ? "" : " - not shown")}");
                    }
                    if (!ok) { Missed(rank); return; }
                    if (rank > shown || gen != _fetchGen) return;
                    shown = rank;
                    bool hidden = PlayingHidden(text);
                    _ptOf[p.Index] = text;
                    if (!hidden) _ptPending.Add((p.Index, text));
                    if (IsOpen) { row.Playing.text = text; row.Playing.style.color = new StyleColor(hidden ? Dim : Txt); }
                }, () =>
                {
                    if (_ptNullLogs < 6) { _ptNullLogs++; Log.W($"NFHub playing time: {p.Name} {path}: no value"); }
                    Missed(rank);
                });
                if (key.m_key != 0) _rowKeys.Add(key);
            }
        }

        /// A new save: its players' answers and contracts aren't this one's.
        static void ResetPlaying()
        {
            ForgetPlayingAnswers();
            _ptDate = null;
            _ptCalibLogs = _ptAnswerLogs = _ptNullLogs = 0;   // the next save's logs
        }

        /// FM's answers dropped (a new save, or the reference self-test found FM answering for someone else). Plain
        /// fields only: also called inside FM's callback.
        static void ForgetPlayingAnswers()
        {
            _ptOf.Clear();
            _ptPending.Clear();
            _ptSamples.Clear();
            _ptCalibAt = 30;
        }

        /// Answers belong to the in-game date they were given on (contracts change): a new date drops them.
        static void PlayingDateCheck()
        {
            var today = GameDate.Today;
            if (!today.HasValue || _ptDate == today) return;
            if (_ptDate.HasValue) _ptOf.Clear();
            _ptDate = today;
        }

        /// Once a second: answers learned before the in-game date moved are dropped (contracts change), and FM's new
        /// answers are put next to the contract's bytes in memory, for the comparison.
        static void PlayingTick(float now)
        {
            if (now - _ptTick < 1f) return;
            _ptTick = now;
            PlayingDateCheck();
            if (_ptPending.Count == 0) return;
            var batch = _ptPending.ToArray();
            _ptPending.Clear();
            try
            {
                var pb = new byte[8];
                var buf = new byte[PtWindow];
                foreach (var (index, text) in batch)
                {
                    if (_ptSamples.Count >= PtMaxSamples && !_ptSamples.ContainsKey(index)) continue;
                    var p = MemReader.ByIndex(index);
                    if (p == null || p.Ptr == 0 || !MemReader.ReadMem(p.Ptr + 0xA8, pb, 8)) continue;
                    long c = BitConverter.ToInt64(pb, 0);
                    if (c < 0x10000000 || (c & 7) != 0 || !MemReader.ReadMem(c, buf, PtWindow)) continue;
                    if (BitConverter.ToInt64(buf, 8) != p.Ptr) continue;   // not his contract
                    _ptSamples[index] = (text, (byte[])buf.Clone());
                }
            }
            catch (Exception e) { Log.ErrOnce("NFHub playing time samples", e); }
            if (_ptSamples.Count >= _ptCalibAt && _ptCalibLogs < 5)
            {
                _ptCalibLogs++;
                _ptCalibAt = _ptSamples.Count * 2;
                CalibratePlaying();
            }
        }

        /// Which contract byte (or half byte) holds the playing time: one value per FM text, different texts on
        /// different values, for at least 90% of the players compared. Logged with the text -> value table.
        static void CalibratePlaying()
        {
            try
            {
                var samples = _ptSamples.Values.ToList();
                int n = samples.Count;
                int texts = samples.Select(s => s.text).Distinct().Count();
                if (texts < 3)
                {
                    Log.W($"NFHub playing time memory: {n} players compared, only {texts} different playing time(s) so far - not enough to tell the byte");
                    return;
                }
                var res = new List<(double score, string line)>();
                for (int o = 0x18; o < PtWindow; o++)
                    for (int mode = 0; mode < 3; mode++)   // the byte, its low 4 bits, its high 4 bits
                    {
                        int at = o, m = mode;
                        int Val(byte[] b) => m == 0 ? b[at] : m == 1 ? b[at] & 15 : b[at] >> 4;
                        var byText = samples.GroupBy(s => s.text)
                            .ToDictionary(g => g.Key, g => g.GroupBy(s => Val(s.bytes)).OrderByDescending(x => x.Count()).First());
                        if (byText.Values.Select(g => g.Key).Distinct().Count() < byText.Count) continue;   // two texts on one value
                        int agree = byText.Values.Sum(g => g.Count());
                        if (agree < 0.9 * n) continue;
                        string map = string.Join(", ", byText.OrderBy(kv => kv.Value.Key).Select(kv => $"{kv.Key}={kv.Value.Key}"));
                        res.Add((agree / (double)n, $"+0x{o:X2}{(m == 1 ? " low 4 bits" : m == 2 ? " high 4 bits" : "")}: {agree} of {n} agree ({map})"));
                    }
                Log.W($"NFHub playing time memory: {n} players compared, {texts} different playing times; contract bytes matching FM's answers: "
                      + (res.Count == 0 ? "none" : string.Join(" | ", res.OrderByDescending(r => r.score).Take(6).Select(r => r.line))));
            }
            catch (Exception e) { Log.ErrOnce("NFHub playing time memory", e); }
        }
    }
}
