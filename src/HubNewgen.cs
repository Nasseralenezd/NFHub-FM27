using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using SI.Bindable;

namespace FM27CAPA
{
    /// 0.10.22 newgen check: research for a test build, not a feature. People FM makes during a game have 0 at person
    /// +0x10 only until the save is loaded again (9 Dec 2026), so that can't mark newgens for NFHub's N tag. Here FM
    /// itself is asked ("Regenerated", the property its portraits bind) about a sample of players, once per save and
    /// per month list with new people in it, and what it answered goes next to each player's person bytes into
    /// diag/newgen_check_*.tsv, so a lasting mark (a bit, a byte, a unique-id range) can be found offline.
    ///
    /// The sample: players with 0 at +0x10 (surely FM-made), the highest unique ids, the youngest players, and older
    /// players as a control. Read-only like everything else: FM is asked the HubValues way - the callbacks only record,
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
            public int Session, Tries;
            public float At, NotBefore;
            public string Regen, FmName;       // FM's answers (null: none yet); written by FM's callbacks only
            public bool RegenNull, NameNull;
            public Bindings.Key KRegen, KName;
            public byte[] Bytes;               // the person object around P (null: unreadable), read when sampled
            public int BytesFrom;              // where Bytes starts, relative to P
            public int Uid2Now;                // +0x10 when sampled
        }

        const int NgMade = 80, NgTopUid = 90, NgYoung = 90, NgControl = 40, NgInFlight = 40, NgRunsPerSave = 3, NgTries = 2;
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

            var madeList = all.Where(p => p != null && p.MadeThisSession).OrderBy(p => p.Index).ToList();
            int nMade = Take(Spread(madeList, NgMade), NgMade, "made");
            int nTop = Take(all.Where(p => p?.Rec != null).OrderByDescending(p => (uint)p.Uid), NgTopUid, "top-uid");
            int nYoung = Take(all.Where(p => p?.Rec != null).OrderByDescending(p => p.Rec.DobYear).ThenByDescending(p => p.Rec.DobDay).ThenBy(p => p.Index), NgYoung, "young");
            var older = all.Where(p => p?.Rec != null && (GameDate.AgeOf(p.Rec) ?? 0) >= 24).OrderBy(p => p.Index).ToList();
            int nCtl = Take(Spread(older, NgControl), NgControl, "control");

            _ngQueue.Clear();
            _ngQueue.AddRange(sample);
            _ngDone.Clear();
            _ngRunStart = now;
            Log.W($"NFHub newgen check (run {_ngRuns}): asking FM \"Regenerated\" about {sample.Count} players - {nMade} with 0 at +0x10 " +
                  $"(of {made:N0}), {nTop} with the highest unique ids, {nYoung} youngest, {nCtl} aged 24+ (control); in-game date {today:d MMM yyyy}, list {all.Length:N0} players");
        }

        static NewgenAsk NewNewgenAsk(PlayerInfo p, string group)
        {
            var a = new NewgenAsk { P = p, Group = group, Made = p.MadeThisSession, Expect = ExpectedName(p), Session = _ngSession, Uid2Now = -1 };
            try
            {
                var b = new byte[NgDumpLen];
                if (MemReader.ReadMem(p.Ptr - NgDumpBefore, b, NgDumpLen)) { a.Bytes = b; a.BytesFrom = -NgDumpBefore; }
                else
                {
                    b = new byte[NgDumpLenShort];
                    if (MemReader.ReadMem(p.Ptr - NgDumpBeforeShort, b, NgDumpLenShort)) { a.Bytes = b; a.BytesFrom = -NgDumpBeforeShort; }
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
            var yes = judged.Where(a => Fm(a) == true).ToList();
            var no = judged.Where(a => Fm(a) == false).ToList();
            foreach (var g in new[] { "made", "top-uid", "young", "control" })
            {
                var gl = list.Where(a => a.Group == g).ToList();
                if (gl.Count == 0) continue;
                int t = gl.Count(a => NameOk(a) && Fm(a) == true), f = gl.Count(a => NameOk(a) && Fm(a) == false);
                int noAns = gl.Count(a => a.Regen == null || !Fm(a).HasValue), mism = gl.Count(a => a.FmName != null && !NameOk(a));
                Log.W($"NFHub newgen check (run {_ngRuns}) {g}: FM newgen {t} of {gl.Count}, not {f}, {noAns} no answer, {mism} name mismatches");
            }
            if (yes.Count > 0 && no.Count > 0)
            {
                uint yMin = yes.Min(a => (uint)a.P.Uid), yMax = yes.Max(a => (uint)a.P.Uid), nMin = no.Min(a => (uint)a.P.Uid), nMax = no.Max(a => (uint)a.P.Uid);
                int noAbove = no.Count(a => (uint)a.P.Uid >= yMin), yesBelow = yes.Count(a => (uint)a.P.Uid <= nMax);
                Log.W($"NFHub newgen check: unique ids - FM newgens {yMin:N0}..{yMax:N0}, not newgens {nMin:N0}..{nMax:N0}; " +
                      $"{noAbove} not-newgens at or above the lowest newgen id, {yesBelow} newgens at or below the highest not-newgen id");
            }
            int madeYes = judged.Count(a => a.Made && Fm(a) == true), madeNo = judged.Count(a => a.Made && Fm(a) == false);
            int unmadeYes = judged.Count(a => !a.Made && Fm(a) == true);
            Log.W($"NFHub newgen check (run {_ngRuns}): {asked} asked in {now - _ngRunStart:0.0} s, {judged.Count} judged - FM newgen {yes.Count}, not {no.Count}; " +
                  $"0 at +0x10: FM newgen {madeYes} / not {madeNo}; FM newgens with their id at +0x10: {unmadeYes}");
            foreach (var a in list.Where(a => a.Made && NameOk(a) && Fm(a) == false).Take(10))
                Log.W($"NFHub newgen check: 0 at +0x10 but FM says not newgen: {a.P.Name} (unique id {(uint)a.P.Uid:N0}, born {a.P.Rec.DobYear})");

            WriteNewgenTsv(list, NameOk, Fm);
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
                    sw.WriteLine("group\tindex\tuid\tuid2_at_read\tuid2_now\tname\tborn_year\tborn_day\tage\tca\tpa\tclub\tfemale\tfm_regenerated\tfm_regenerated_null\tfm_name\tname_ok\tfm_newgen\tbytes_from\tbytes");
                    var hex = new StringBuilder(NgDumpLen * 2);
                    foreach (var a in list)
                    {
                        var p = a.P;
                        hex.Clear();
                        if (a.Bytes != null) foreach (var b in a.Bytes) hex.Append(b.ToString("x2"));
                        bool? f = fm(a);
                        sw.WriteLine(string.Join("\t",
                            a.Group, p.Index, (uint)p.Uid, a.Made ? 0 : (uint)p.Uid, a.Uid2Now, Tsv(p.Name), p.Rec.DobYear, p.Rec.DobDay,
                            GameDate.AgeOf(p.Rec)?.ToString() ?? "", p.Rec.CA, p.Rec.PA, p.Club, p.Female ? 1 : 0,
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
