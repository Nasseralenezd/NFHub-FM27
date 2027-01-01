using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using SI.Bindable;

namespace FM27CAPA
{
    /// 0.10.22 newgen check: NFHub's N tag comes from memory (person +0x18 bit 0x08, PlayerInfo.Newgen, found with an
    /// earlier version of this check on 11 Dec 2026). Here FM itself is asked ("Regenerated", the property its
    /// portraits bind) about a sample of players, once per save and again when a month list has new people made in
    /// this session, and its answers are compared with the bit: a tally per group and every disagreement by name. Only
    /// when they disagree, the sample goes with each player's person bytes into diag/newgen_check_*.tsv.
    ///
    /// The sample: flagged players FM made when the game started (person +0x95 = 1) and in youth intakes (+0x95 = 2),
    /// database players with a unique id among the newgens' or born late, older players as a control, and people made
    /// in this session (0 at +0x10: does the bit come at once?). Read-only like everything else: FM is asked the HubValues way - the callbacks only record,
    /// the requests are released from the tick, a slow answer is asked once more, and nothing is asked while a VALUE
    /// sort or the board check is asking (FM's reference cache holds 2,000). Runs only while NFHub is open; closing it
    /// pauses the run, the next open goes on.
    static partial class Hub
    {
        sealed class NewgenAsk
        {
            public PlayerInfo P;
            public string Group, Expect;
            public bool Made;                  // 0 at +0x10 when the list was read
            public bool Mem;                   // memory's newgen bit (PlayerInfo.Newgen) when sampled
            public int Kind = -1;              // person +0x95 when sampled (1 / 2 seen for newgens), -1 unread
            public int Session, Tries;
            public float At, NotBefore;
            public string Regen, FmName;       // FM's answers (null: none yet); written by FM's callbacks only
            public bool RegenNull, NameNull;
            public Bindings.Key KRegen, KName;
            public byte[] Bytes;               // the person object around P (null: unreadable), read when sampled
            public int BytesFrom;              // where Bytes starts, relative to P
            public int Uid2Now;                // +0x10 when sampled
        }

        const int NgStart = 60, NgIntake = 30, NgOtherKind = 20, NgHighId = 20, NgYoung = 60, NgControl = 20, NgMade = 40;
        const int NgInFlight = 40, NgRunsPerSave = 3, NgTries = 2, NgKindReads = 600;
        static readonly string[] NgGroups = { "game-start", "intake", "other-newgen", "high-id", "db-young", "control", "made-now" };
        const float NgTimeout = 4f, NgRetryAfter = 2f;
        const int NgDumpBefore = 0x200, NgDumpLen = 0x400, NgDumpBeforeShort = 0x140, NgDumpLenShort = 0x340;

        static readonly Dictionary<int, NewgenAsk> _ngAsks = new();   // in flight, by person index
        static readonly List<NewgenAsk> _ngQueue = new();             // this run's sample still to ask
        static readonly List<NewgenAsk> _ngDone = new();              // asked (answered or given up)
        static readonly HashSet<int> _ngAskedUids = new();            // this save: asked in an earlier run
        static readonly HashSet<string> _ngRawSeen = new();           // FM's distinct "Regenerated" texts, logged once
        static int _ngSession, _ngVersion, _ngRuns, _ngLastMade = -1;
        static float _ngLastTick, _ngStartAfter, _ngRunStart;
        static bool _ngRefsLogged;

        /// From Hub.Tick (main thread, outside FM's callbacks). Never throws.
        static void NewgenTick(float now)
        {
            try { NewgenStep(now); }
            catch (Exception e) { Log.ErrOnce("newgen check", e); }
        }

        static void NewgenStep(float now)
        {
            // a long frame (autosave, alt-tab) must not time out asks FM hasn't had a chance to answer
            float gap = now - _ngLastTick;
            _ngLastTick = now;
            if (gap > 1f) foreach (var a in _ngAsks.Values) a.At += gap;

            // finish answered / timed-out asks: their requests are released here, never inside a callback
            if (_ngAsks.Count > 0)
            {
                List<NewgenAsk> done = null;
                foreach (var a in _ngAsks.Values)
                    if (a.Session != _ngSession || (a.Regen != null && a.FmName != null) || now - a.At > NgTimeout) (done ??= new List<NewgenAsk>()).Add(a);
                if (done != null)
                    foreach (var a in done)
                    {
                        _ngAsks.Remove(a.P.Index);
                        Game.Release(a.KRegen);
                        Game.Release(a.KName);
                        a.KRegen = a.KName = default;
                        if (a.Session != _ngSession) continue;
                        bool answered = a.Regen != null && a.FmName != null;
                        if (!answered && ++a.Tries < NgTries)
                        {
                            // asked again from scratch: half an answer must not pair with the next one
                            a.Regen = a.FmName = null;
                            a.RegenNull = a.NameNull = false;
                            a.NotBefore = now + NgRetryAfter;
                            _ngQueue.Add(a);
                            continue;
                        }
                        _ngDone.Add(a);
                    }
            }

            if (Game.ReferencesDisabled)
            {
                // FM's person references were found wrong: nothing can be asked
                if (_ngAsks.Count > 0) ReleaseNewgenAsks();
                if (_ngQueue.Count > 0 || _ngDone.Count > 0)
                {
                    _ngQueue.Clear();
                    _ngDone.Clear();
                    if (!_ngRefsLogged) { _ngRefsLogged = true; Log.W("NFHub newgen check: person references are off - FM can't be asked"); }
                }
                return;
            }

            if (_ngQueue.Count == 0 && _ngAsks.Count == 0)
            {
                if (_ngDone.Count > 0) { FinishNewgenRun(now); return; }
                TryStartNewgenRun(now);
                return;
            }

            // not beside the VALUE sort or the board check: they ask FM for up to 2,000 people themselves
            if (_valueAsks.Count > 0 || _valueWaitSince >= 0f || _boardAsks.Count > 0) return;
            if (now < _ngStartAfter) return;
            for (int i = 0; i < _ngQueue.Count && _ngAsks.Count < NgInFlight;)
            {
                var a = _ngQueue[i];
                if (ReferenceRefused(a.P.Index)) { _ngQueue.RemoveAt(i); continue; }   // 1.0.1 (S16): can't be asked about: not waited for
                if (now < a.NotBefore || _ngAsks.ContainsKey(a.P.Index)) { i++; continue; }
                if (!StartNewgenAsk(a, now)) { _ngStartAfter = now + 2f; break; }   // references can't be made right now: back off
                _ngQueue.RemoveAt(i);
            }
        }

        /// A new list (save load, or a month re-read with new people made in this session): pick this run's sample.
        static void TryStartNewgenRun(float now)
        {
            if (_ngRuns >= NgRunsPerSave || !_selfTestOk || !Game.CanMakeReferences) return;
            var all = MemReader.All;
            int ver = MemReader.IndexVersion;
            if (all == null || all.Length == 0 || ver == 0 || ver == _ngVersion) return;
            var today = GameDate.Today;
            if (!today.HasValue) return;   // the young and control groups need ages
            _ngVersion = ver;
            int made = 0;
            foreach (var p in all) if (p != null && p.MadeThisSession) made++;
            if (_ngRuns > 0 && made <= _ngLastMade) return;   // a month re-read with nobody new: nothing more to learn
            _ngLastMade = made;
            _ngRuns++;

            var chosen = new HashSet<int>();
            var sample = new List<NewgenAsk>();
            int Take(IEnumerable<PlayerInfo> src, int max, string group)
            {
                int n = 0;
                foreach (var p in src)
                {
                    if (n >= max) break;
                    if (p?.Rec == null || p.Uid <= 0 || p.Ptr == 0 || _ngAskedUids.Contains(p.Uid) || !chosen.Add(p.Index)) continue;
                    sample.Add(NewNewgenAsk(p, group));
                    n++;
                }
                return n;
            }
            // spread evenly over a list (a fixed pick, so a second run doesn't look at the same corner)
            IEnumerable<PlayerInfo> Spread(List<PlayerInfo> l, int max)
            {
                if (l.Count <= max) return l;
                double step = (double)l.Count / max;
                return Enumerable.Range(0, max).Select(i => l[(int)(i * step)]);
            }

            var madeList = all.Where(p => p?.Rec != null && p.MadeThisSession).OrderBy(p => p.Index).ToList();
            var counts = new Dictionary<string, int>();
            counts["made-now"] = Take(Spread(madeList, NgMade), NgMade, "made-now");
            int newgens = 0;
            if (_ngRuns == 1)
            {
                // flagged players: by person +0x95, read for a spread of them only (a byte each)
                var ngList = all.Where(p => p?.Rec != null && p.Newgen).OrderBy(p => p.Index).ToList();
                newgens = ngList.Count;
                var byKind = new Dictionary<string, List<PlayerInfo>> { ["game-start"] = new(), ["intake"] = new(), ["other-newgen"] = new() };
                var kb = new byte[1];
                foreach (var p in Spread(ngList, NgKindReads))
                {
                    if (p.Ptr == 0 || !MemReader.ReadMem(p.Ptr + 0x95, kb, 1)) continue;
                    byKind[kb[0] == 1 ? "game-start" : kb[0] == 2 ? "intake" : "other-newgen"].Add(p);
                }
                counts["game-start"] = Take(Spread(byKind["game-start"], NgStart), NgStart, "game-start");
                counts["intake"] = Take(Spread(byKind["intake"], NgIntake), NgIntake, "intake");
                counts["other-newgen"] = Take(Spread(byKind["other-newgen"], NgOtherKind), NgOtherKind, "other-newgen");
                // database players (no bit) with a unique id at or above the lowest newgen's (Azevedo, 2,002,040,995)
                uint low = ngList.Count > 0 ? ngList.Min(p => (uint)p.Uid) : uint.MaxValue;
                counts["high-id"] = Take(all.Where(p => p?.Rec != null && !p.Newgen && (uint)p.Uid >= low).OrderBy(p => (uint)p.Uid), NgHighId, "high-id");
                counts["db-young"] = Take(all.Where(p => p?.Rec != null && !p.Newgen).OrderByDescending(p => p.Rec.DobYear).ThenByDescending(p => p.Rec.DobDay).ThenBy(p => p.Index), NgYoung, "db-young");
                var older = all.Where(p => p?.Rec != null && !p.Newgen && (GameDate.AgeOf(p.Rec) ?? 0) >= 24).OrderBy(p => p.Index).ToList();
                counts["control"] = Take(Spread(older, NgControl), NgControl, "control");
            }
            if (sample.Count == 0) return;
            foreach (var a in sample) if (a.Kind < 0 && a.Bytes != null && -a.BytesFrom + 0x95 < a.Bytes.Length) a.Kind = a.Bytes[-a.BytesFrom + 0x95];

            _ngQueue.Clear();
            _ngQueue.AddRange(sample);
            _ngDone.Clear();
            _ngRunStart = now;
            Log.W($"NFHub newgen check (run {_ngRuns}): asking FM \"Regenerated\" about {sample.Count} players - " +
                  string.Join(", ", NgGroups.Where(counts.ContainsKey).Select(g => $"{counts[g]} {g}")) +
                  $"; {(_ngRuns == 1 ? $"{newgens:N0} newgens in memory, " : "")}{made:N0} made in this session; in-game date {today:d MMM yyyy}, list {all.Length:N0} players");
        }

        static NewgenAsk NewNewgenAsk(PlayerInfo p, string group)
        {
            var a = new NewgenAsk { P = p, Group = group, Made = p.MadeThisSession, Mem = p.Newgen, Expect = ExpectedName(p), Session = _ngSession, Uid2Now = -1 };
            try
            {
                // 0.10.25: a "player + staff" person's player part is p.Shift further down: the dump starts that much lower
                var b = new byte[NgDumpLen + p.Shift];
                if (MemReader.ReadMem(p.Ptr - p.Shift - NgDumpBefore, b, b.Length)) { a.Bytes = b; a.BytesFrom = -(NgDumpBefore + p.Shift); }
                else
                {
                    b = new byte[NgDumpLenShort + p.Shift];
                    if (MemReader.ReadMem(p.Ptr - p.Shift - NgDumpBeforeShort, b, b.Length)) { a.Bytes = b; a.BytesFrom = -(NgDumpBeforeShort + p.Shift); }
                }
                if (a.Bytes != null) a.Uid2Now = BitConverter.ToInt32(a.Bytes, -a.BytesFrom + 0x10);
            }
            catch { a.Bytes = null; }
            return a;
        }

        static bool StartNewgenAsk(NewgenAsk a, float now)
        {
            var tv = Game.MakePersonValue(a.P.Index);
            if (tv is null) return false;
            a.Session = _ngSession;
            a.At = now;
            var x = a;   // the callbacks only record: the release and the judging happen in NewgenStep
            x.KRegen = Game.RequestValue(tv, "Regenerated", s => { x.Regen = s ?? ""; }, () => { x.RegenNull = true; });
            x.KName = Game.RequestValue(tv, "Name", s => { x.FmName = s ?? ""; }, () => { x.NameNull = true; });
            if (x.KRegen.m_key == 0 && x.KName.m_key == 0) return false;   // FM took no request
            _ngAsks[a.P.Index] = x;
            return true;
        }

        /// Every ask of the run is in: log the counts and write the TSV.
        static void FinishNewgenRun(float now)
        {
            var list = _ngDone.ToList();
            _ngDone.Clear();
            int asked = list.Count;
            foreach (var a in list) _ngAskedUids.Add(a.P.Uid);

            foreach (var a in list)
            {
                string raw = (a.Regen ?? "").Trim();
                if (a.Regen != null && _ngRawSeen.Count < 8 && _ngRawSeen.Add(raw))
                    Log.W($"NFHub newgen check: FM's \"Regenerated\" answer '{raw}' (first: {a.P.Name})");
            }

            bool NameOk(NewgenAsk a)
            {
                if (a.FmName == null || a.Expect.Length == 0) return false;
                string got = Fold(Clean(a.FmName));
                return got.Length > 0 && (got.Contains(a.Expect) || (a.P.Search ?? "").Contains(got));
            }
            bool? Fm(NewgenAsk a) => a.Regen == null ? null : FmBool(a.Regen.Trim());

            var judged = list.Where(a => NameOk(a) && Fm(a).HasValue).ToList();
            foreach (var g in NgGroups)
            {
                var gl = list.Where(a => a.Group == g).ToList();
                if (gl.Count == 0) continue;
                var gj = gl.Where(a => NameOk(a) && Fm(a).HasValue).ToList();
                int t = gj.Count(a => Fm(a) == true), mem = gj.Count(a => a.Mem), agree = gj.Count(a => Fm(a) == a.Mem);
                int noAns = gl.Count(a => a.Regen == null || !Fm(a).HasValue), mism = gl.Count(a => a.FmName != null && !NameOk(a));
                Log.W($"NFHub newgen check (run {_ngRuns}) {g}: FM newgen {t} of {gj.Count}, memory newgen {mem}, {agree} agree; {noAns} no answer, {mism} name mismatches");
            }
            var wrong = judged.Where(a => Fm(a) != a.Mem).ToList();
            int madeYes = judged.Count(a => a.Made && Fm(a) == true), madeBit = judged.Count(a => a.Made && a.Mem);
            Log.W($"NFHub newgen check (run {_ngRuns}): {judged.Count - wrong.Count} of {judged.Count} agree with FM's \"Regenerated\" ({asked} asked in {now - _ngRunStart:0.0} s; " +
                  $"FM newgen {judged.Count(a => Fm(a) == true)}, memory newgen {judged.Count(a => a.Mem)}; made in this session: FM newgen {madeYes}, with the bit {madeBit})");
            foreach (var a in wrong.Take(15))
                Log.W($"NFHub newgen check: {a.P.Name}: FM Regenerated '{(a.Regen ?? "").Trim()}', memory {(a.Mem ? "newgen" : "not newgen")} " +
                      $"({a.Group}, unique id {(uint)a.P.Uid:N0}, born {a.P.Rec.DobYear}, person +0x95 = {a.Kind}{(a.Made ? ", made in this session" : "")})");

            if (wrong.Count > 0) WriteNewgenTsv(list, NameOk, Fm);   // the bytes only matter when memory and FM disagree
        }

        static void WriteNewgenTsv(List<NewgenAsk> list, Func<NewgenAsk, bool> nameOk, Func<NewgenAsk, bool?> fm)
        {
            string file = null;
            try
            {
                file = Path.Combine(Log.Dir, $"newgen_check_{DateTime.Now:yyyyMMdd_HHmmss}_run{_ngRuns}.tsv");
                using (var sw = new StreamWriter(file, false, new UTF8Encoding(false)))
                {
                    sw.WriteLine($"# NFHub 0.10.22 newgen check, run {_ngRuns}, in-game date {GameDate.Today:yyyy-MM-dd}; bytes = person object from P{(list.FirstOrDefault(a => a.Bytes != null)?.BytesFrom ?? -NgDumpBefore):+0;-0} (hex, see bytes_from)");
                    sw.WriteLine("group\tindex\tuid\tuid2_at_read\tuid2_now\tname\tborn_year\tborn_day\tage\tca\tpa\tclub\tfemale\tmem_newgen\tkind_95\tfm_regenerated\tfm_regenerated_null\tfm_name\tname_ok\tfm_newgen\tbytes_from\tbytes");
                    var hex = new StringBuilder(NgDumpLen * 2);
                    foreach (var a in list)
                    {
                        var p = a.P;
                        hex.Clear();
                        if (a.Bytes != null) foreach (var b in a.Bytes) hex.Append(b.ToString("x2"));
                        bool? f = fm(a);
                        sw.WriteLine(string.Join("\t",
                            a.Group, p.Index, (uint)p.Uid, a.Made ? "0" : p.MadeId ? "2100000000+" : ((uint)p.Uid).ToString(), a.Uid2Now, Tsv(p.Name), p.Rec.DobYear, p.Rec.DobDay,   // 0.10.25: uid2_at_read for MadeId
                            GameDate.AgeOf(p.Rec)?.ToString() ?? "", p.Rec.CA, p.Rec.PA, p.Club, p.Female ? 1 : 0, a.Mem ? 1 : 0, a.Kind,
                            Tsv(a.Regen), a.RegenNull ? 1 : 0, Tsv(Clean(a.FmName)), nameOk(a) ? 1 : 0, f.HasValue ? (f.Value ? "1" : "0") : "",
                            a.Bytes != null ? a.BytesFrom.ToString() : "", hex.ToString()));
                    }
                }
                Log.W($"NFHub newgen check: {list.Count} players written to {file}");
            }
            catch (Exception e) { Log.ErrOnce("newgen check file", e); }
        }

        static string Tsv(string s) => (s ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');

        /// Close: drop the requests in flight; they are asked again on the next open (answers so far are kept).
        static void ReleaseNewgenAsks()
        {
            foreach (var a in _ngAsks.Values)
            {
                Game.Release(a.KRegen);
                Game.Release(a.KName);
                a.KRegen = a.KName = default;
                if (a.Session == _ngSession) { a.NotBefore = 0f; _ngQueue.Insert(0, a); }
            }
            _ngAsks.Clear();
        }

        /// Another save: nothing asked yet.
        static void ResetNewgenCheck()
        {
            _ngSession++;
            ReleaseNewgenAsks();
            _ngQueue.Clear();
            _ngDone.Clear();
            _ngAskedUids.Clear();
            _ngVersion = 0;
            _ngRuns = 0;
            _ngLastMade = -1;
            _ngStartAfter = 0f;
            _ngRefsLogged = false;
        }
    }
}
