using System;
using System.Collections.Generic;
using System.Linq;
using SI.Bindable;
using SI.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace FM27CAPA
{
    /// PLAYING TIME column (0.10.23; the user, on the CLUB list: "add playing time from the contract here", then "also i
    /// can sort the playing time column"): the playing time agreed in the player's contract.
    /// - Memory: the contract's byte +0x54 holds FM's code for it (PlayerInfo.PlayTime; 92 of 92 players agreed with FM's
    ///   answers, 11 Dec 2026: 1 Star Player, 2 Important Player, 3 Regular Starter, 4 Squad Player, 7 Fringe Player,
    ///   10 Breakthrough Prospect, 11 Future Prospect, 15 First-Choice Goalkeeper). So every player has it - also those
    ///   FM's scouts don't know, for whom FM itself answers "Scouting Required" - and the column sorts the whole list.
    /// - FM: FullContract.AgreedPlayingTime, asked for the rows on screen as CLUB and VALUE are, answers a record
    ///   (DynamicReference) { DisplayValue "Important Player", SortValue 23 } (MCPFM bridge, 11 Dec). Its text wins on
    ///   screen when FM shows one (memory may be a few minutes old); every answer teaches NFHub the code -> text pair
    ///   and FM's order (SortValue) for that code, read from the same contract in memory. Codes nobody on screen has
    ///   are asked in the background, for a player FM's scouts surely know (the manager's own club first, then the
    ///   highest CA), so all codes get FM's own words.
    /// - Loans: a loaned-out player shows his own club's contract and an L stamp after it (the user, 11 Dec: "what
    ///   about his contract playing time and if he is on loan put L tag next to his playtime same as newgen tag"; asked
    ///   which of his two playing times, the user picked the contract over the loan deal). FM's profile shows Amar Dedić
    ///   (Lyon, on loan from Newcastle) as "Squad Player", his Newcastle contract's. For the manager's own loaned-out
    ///   players FM says "Out On Loan": its word, not a code - all 5 of Chelsea's (21:04 run, 11 Dec) hold ordinary
    ///   codes in memory (Lacroix 4 Squad Player, Sands 13 Youngster, Bernal 11 Future Prospect, Derry and Rabbaj 10
    ///   Breakthrough Prospect; their loan deals, via the bridge: Squad Player, Important Player, Important Player,
    ///   Regular Starter, Squad Player). So "Out On Loan" is treated as "Scouting Required" is: memory's words shown,
    ///   nothing learned, the row sorted by his code.
    /// - A row whose FM answer differs from memory's words (shown: FM's) sorts by FM's answer (`_ptSortOf`), so the
    ///   order always matches the words on screen.
    /// - Learning (reviews of 943f9a7, a9e078d): every player votes once for the words he answered (agreeing or not),
    ///   a code takes the words most players answered (a tie keeps the current ones), the 8 verified codes never take
    ///   other words (a disagreeing answer is only logged); FM's order is kept per words (first answer), so it always
    ///   follows the code's words - one or two odd answers can't rename a code for thousands of players, nor flip its
    ///   order and re-sort the list every second.
    /// - Sort: FM's own order (SortValue: Star Player 24 first ... Out On Loan 2); no contract or an unknown code last.
    static partial class Hub
    {
        static string[] _ptPaths;                                                  // FullContract.<property>
        static readonly Dictionary<int, string> _ptOf = new();                     // player index -> FM's text (this in-game date)
        static readonly List<(int index, string text, int sort)> _ptPending = new();   // FM's answers, put next to memory in PlayingTick
        static int _ptAnswerLogs, _ptNullLogs, _ptChecks, _ptAgree, _ptMismatchLogs, _ptCheckLogAt = 50;
        static float _ptTick;
        static System.DateTime? _ptDate;
        const int PtContractLen = 0x58;

        /// Code (contract +0x54) -> FM's text, from the 92 players compared on 11 Dec (capa.log "NFHub playing time memory").
        static readonly Dictionary<int, string> PtSeed = new()
        {
            { 1, "Star Player" }, { 2, "Important Player" }, { 3, "Regular Starter" }, { 4, "Squad Player" },
            { 7, "Fringe Player" }, { 10, "Breakthrough Prospect" }, { 11, "Future Prospect" }, { 15, "First-Choice Goalkeeper" },
        };

        /// 1.0.1 (N5): the other codes, from FM's own list of names (game_plugin.dll: EMERGENCY_BACKUP 9, YOUNGSTER 13, B_CLUB_REGULAR 14,
        /// ALL_CUPS_KEEPER 16 ... SURPLUS_TO_REQUIREMENT 22; all 22 read on 22 Dec 2026, and they agree with every code FM's
        /// answers had taught). Its order (SortValue) runs 24..3 over the same 22; "Emergency Backup" is two codes, the
        /// goalkeeper's (21) one place lower. Used until FM has answered for the code. FM's four with "_FMT" (6, 8, 12, 19;
        /// probably Football Manager Touch's) were never seen on a player and their words aren't known: left out.
        static readonly Dictionary<int, (string text, int sort)> PtNames = new()
        {
            { 5, ("Impact Sub", 19) }, { 9, ("Emergency Backup", 6) }, { 13, ("Youngster", 7) }, { 14, ("B Team Regular", 4) },
            { 16, ("Cup Goalkeeper", 17) }, { 17, ("Domestic Cup Goalkeeper", 16) }, { 18, ("Continental Cup Goalkeeper", 15) },
            { 20, ("Backup", 11) }, { 21, ("Emergency Backup", 5) }, { 22, ("Surplus to Requirements", 3) },
        };

        /// FM's order (SortValue) for each text: FullContract.PossiblePlayingTimes of the Chelsea squad (MCPFM bridge, 11 Dec);
        /// B Team Regular from FM's answer in the 22 Dec log.
        static readonly Dictionary<string, int> PtSortSeed = new(StringComparer.OrdinalIgnoreCase)
        {
            { "Star Player", 24 }, { "Important Player", 23 }, { "Regular Starter", 22 }, { "First-Choice Goalkeeper", 21 },
            { "Squad Player", 20 }, { "Impact Sub", 19 }, { "Cup Goalkeeper", 17 }, { "Domestic Cup Goalkeeper", 16 },
            { "Continental Cup Goalkeeper", 15 }, { "Fringe Player", 13 }, { "Backup", 11 }, { "Breakthrough Prospect", 10 },
            { "Future Prospect", 9 }, { "Youngster", 7 }, { "Emergency Backup", 6 }, { "B Team Regular", 4 }, { "Surplus to Requirements", 3 },
            { "Out On Loan", 2 },
        };

        // learned from FM's answers (kept across saves: the codes are FM's, not the save's)
        static readonly Dictionary<int, Dictionary<string, int>> _ptLearned = new();   // code -> FM text -> players who answered it
        static readonly Dictionary<int, string> _ptWordsOf = new();                      // code -> its learned words (other words need more votes)
        static readonly Dictionary<string, int> _ptSortByText = new(StringComparer.OrdinalIgnoreCase);   // FM's words -> its SortValue
        static readonly Dictionary<string, int> _ptSortByCode = new(StringComparer.OrdinalIgnoreCase);   // 1.0.1 (N5): "code|words" -> its SortValue (two codes can share their words)
        static int _ptLearnVer;
        static int[] _ptKeys;
        static int _ptKeysVer = -1;
        static readonly HashSet<string> _ptVoters = new();                                // "index|code|words": one vote per player
        static readonly Dictionary<int, int> _ptSortOf = new();                           // player index -> FM's order, where FM's words (shown) differ from memory's
        const string LoanWords = "Out On Loan";                                            // FM's word for the manager's own loaned-out players
        // 1.0.1 (S15): FM's words for "Scouting Required" and "Out On Loan" in the language FM runs in, learned from its
        // record: SortValue 1 is the first (all 7 answers in the logs), 2 the second (PtSortSeed). FM's words, not a
        // person's or a save's: kept. Nothing learned yet (or a record that can't tell): the English words, as before.
        static readonly HashSet<string> _ptScoutWords = new(StringComparer.OrdinalIgnoreCase), _ptLoanWords = new(StringComparer.OrdinalIgnoreCase);
        static int _ptWordLogs;

        /// Names FM may give the contract's playing time, best first (AgreedPlayingTime is in FM's metadata).
        static readonly string[] PtWanted = { "AgreedPlayingTimeText", "AgreedPlayingTimeString", "AgreedPlayingTimeName", "AgreedPlayingTime", "PlayingTime" };

        /// The path the column asks, looked up once on FM's contract reference; AgreedPlayingTime when it lists none.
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
                for (int i = 0; i < list.Count; i++) names.Add(Game.PN(list[i].ID));
                foreach (var w in PtWanted) if (names.Contains(w)) found.Add(w);
                Log.W($"NFHub playing time: FM's contract reference has {list.Count} properties; asking {(found.Count == 0 ? "AgreedPlayingTime (none of the wanted names listed)" : found[0])}");
            }
            catch (Exception e) { Log.ErrOnce("NFHub playing time properties", e); }
            if (found.Count == 0) found.Add("AgreedPlayingTime");
            _ptPaths = new[] { "FullContract." + found[0] };   // the description is a long sentence: not asked
            return _ptPaths;
        }

        /// A playing time to show: a short text with letters (not a number, not a reference's dump or type name).
        static bool PlayingUsable(string t) => t.Length > 0 && t.Length <= 32 && t.Any(char.IsLetter) && t.IndexOf('{') < 0 && t.IndexOf('=') < 0
            && !t.StartsWith("SI.", StringComparison.Ordinal) && t.IndexOf("Reference", StringComparison.Ordinal) < 0;

        /// FM's text that isn't the contract's playing time - "Scouting Required" (FM's scouts don't know the player) and
        /// "Out On Loan" (FM's word for the manager's own loaned-out players, who keep an ordinary code in memory): memory's
        /// words are shown instead, and nothing is learned from it.
        static bool PlayingHidden(string t) => t != null
            && (t.IndexOf("Scouting", StringComparison.OrdinalIgnoreCase) >= 0 || string.Equals(t, LoanWords, StringComparison.OrdinalIgnoreCase)
                || _ptScoutWords.Contains(t) || _ptLoanWords.Contains(t));   // 1.0.1 (S15): the same two in FM's language

        /// 1.0.1 (S15): from FM's playing time callbacks, before PlayingHidden is asked: true when FM's record says this answer
        /// is one of the two (its words are remembered). An English playing time never is, whatever its SortValue.
        static bool NotePlayingWords(string text, int sort)
        {
            if ((sort != 1 && sort != 2) || text.Length > 60 || !PlayingUsable(text.Length > 32 ? text.Substring(0, 32) : text)) return false;
            if (PtSortSeed.TryGetValue(text, out var known) && known != sort) return false;
            if ((sort == 1 ? _ptScoutWords : _ptLoanWords).Add(text) && _ptWordLogs++ < 10)
                Log.W($"NFHub playing time: '{text}' is FM's \"{(sort == 1 ? "Scouting Required" : LoanWords)}\" (sort {sort})");
            return true;
        }

        /// 1.0.1 (S15): from the player page, until FM's "Scouting Required" is known: his playing time record tells it, and the
        /// page's personality and media handling (plain texts, nothing but the words) go by it.
        static void AskScoutWords(TypedValue tv, PlayerInfo p)
        {
            if (_ptScoutWords.Count > 0 || p.EndYear == 0) return;
            var k = Game.RequestRaw(tv, PlayingPaths()[0], v => NotePlayingWords(Clean(PlayingText(v, out int sort)).Trim(), sort));
            if (k.m_key != 0) _detailKeys.Add(k);
        }

        /// FM's text for a playing time answer: the record's DisplayValue (FM27), else the plain text; sort = its SortValue.
        static string PlayingText(TypedValue v, out int sort)
        {
            sort = -1;
            string text = null;
            try
            {
                var dv = Game.RecordValue(v, "DisplayValue");
                if (!(dv is null)) text = dv.AsString();
                var sv = Game.RecordValue(v, "SortValue");
                if (!(sv is null) && int.TryParse(sv.AsString(), out var s)) sort = s;
            }
            catch { }
            if (text is null) { try { text = v.AsString(); } catch { } }
            return text ?? "";
        }

        /// FM's words for a code: what FM answered most for it, else the seed, else FM's name for it (1.0.1, N5); null = not known yet.
        static string PlayingTextOf(int code)
        {
            if (code <= 0) return null;
            if (_ptWordsOf.TryGetValue(code, out var w)) return w;
            return PtSeed.TryGetValue(code, out var t) ? t : PtNames.TryGetValue(code, out var nm) ? nm.text : null;
        }

        /// FM's order for a code with these words: what FM answered for the code, else for the words, else what is known.
        static int PlayingSortOf(int code, string words)
        {
            if (words == null) return -1;
            if (_ptSortByCode.TryGetValue(code + "|" + words, out var s)) return s;
            if (PtNames.TryGetValue(code, out var nm) && string.Equals(nm.text, words, StringComparison.OrdinalIgnoreCase)) return nm.sort;
            return _ptSortByText.TryGetValue(words, out s) ? s : PtSortSeed.TryGetValue(words, out s) ? s : 0;   // 0: known words, no order: after the rest
        }

        /// The PLAYING TIME sort key: FM's order (SortValue, Star Player 24 highest); -1 = nothing to sort by (sorted last).
        static int PlayKey(PlayerInfo p)
        {
            var k = _ptKeys;
            if (p.EndYear == 0 || k == null) return -1;
            if (_ptSortOf.Count > 0 && _ptSortOf.TryGetValue(p.Index, out var fs)) return fs;   // FM's words are shown for him
            return p.PlayTime == 0 ? -1 : k[p.PlayTime];
        }

        /// Loaned out (memory: Club / ContractClub, reserve sides counted as their parent club - Hub.OnLoan); the
        /// quick compare first, OnLoan's club look-ups only for the few thousand who differ.
        static bool PlayingOnLoan(PlayerInfo p) => p.Club != p.ContractClub && OnLoan(p);

        /// Before a PLAYING TIME sort (main thread): the code -> sort key table, built again when FM taught NFHub something.
        static void EnsurePlayKeys()
        {
            PlayingDateCheck();   // a sort on a new in-game date mustn't use the old date's answers (_ptSortOf)
            if (_ptKeys != null && _ptKeysVer == _ptLearnVer) return;
            var k = new int[256];
            for (int c = 0; c < 256; c++) k[c] = PlayingSortOf(c, PlayingTextOf(c));
            _ptKeys = k;
            _ptKeysVer = _ptLearnVer;
        }

        /// The cell: "–" without a contract (free agent); FM's own text when it shows one; else memory's (also for a
        /// player FM's scouts don't know, and for the manager's own loanee, for whom FM says "Out On Loan"); FM's
        /// "Scouting Required" / "Out On Loan" (dim) only when memory's code has no words yet.
        static string PlayingCell(PlayerInfo p, out bool dim)
        {
            dim = false;
            if (p.EndYear == 0) { dim = true; return "–"; }
            _ptOf.TryGetValue(p.Index, out var fm);
            if (fm != null && !PlayingHidden(fm)) return fm;
            var mem = PlayingTextOf(p.PlayTime);
            if (mem != null) return mem;
            if (fm != null) { dim = true; return fm; }
            return "";
        }

        static void PaintPlaying(RowUi row, PlayerInfo p)
        {
            if (row.Playing is null) return;
            PlayingDateCheck();   // a page painted on opening NFHub on a later date mustn't show the old date's answers
            // memory's loan for the L stamp, worked out here (OnLoan's club look-ups stay out of FM's callbacks); FM's club
            // answer may yet say he's back (LnGone)
            row.LnMem = p.EndYear != 0 && PlayingOnLoan(p);
            row.LnGone = false;
            PaintPlayingCell(row, p);
        }

        /// The cell for its player, without the date check (also inside FM's callback).
        static void PaintPlayingCell(RowUi row, PlayerInfo p)
        {
            row.Playing.text = PlayingCell(p, out bool dim);
            row.Playing.style.color = new StyleColor(dim ? Dim : Txt);
            PaintLoanStamp(row, p);
        }

        /// The L stamp after a loanee's playing time, as NAME's N (the user, 11 Dec), set on and off: memory's loan unless
        /// FM's live club says he's back (CLUB drops its "(loan from …)" then too), or FM's live "Out On Loan" - memory's
        /// clubs are read with the list (a new in-game month), so a loan the manager made since shows only in FM's answer.
        /// Fields and a style only: also inside FM's callbacks.
        static void PaintLoanStamp(RowUi row, PlayerInfo p)
        {
            if (row.Ln is null) return;
            bool fmLoan = _ptOf.TryGetValue(p.Index, out var fm) && fm != null
                && (string.Equals(fm, LoanWords, StringComparison.OrdinalIgnoreCase) || _ptLoanWords.Contains(fm));   // 1.0.1 (S15)
            bool on = p.EndYear != 0 && ((row.LnMem && !row.LnGone) || fmLoan);
            row.Ln.style.display = new StyleEnum<DisplayStyle>(on ? DisplayStyle.Flex : DisplayStyle.None);
        }

        /// From FetchExtras (a row on screen): FM's playing time for the player. Free agents aren't asked.
        static void FetchPlaying(RowUi row, PlayerInfo p, int gen, TypedValue tv)
        {
            if (row.Playing is null || p.EndYear == 0) return;
            string path = PlayingPaths()[0];
            var key = Game.RequestRaw(tv, path, v =>
            {
                // inside FM's callback: fields and the cell only
                string type = "";
                try { type = v.DataType?.Name ?? ""; } catch { }
                string raw = PlayingText(v, out int sort);
                string text = Clean(raw).Trim();
                bool ok = NotePlayingWords(text, sort) || PlayingUsable(text);   // 1.0.1 (S15): the words first, PlayingHidden goes by them
                if (_ptAnswerLogs < 12)
                {
                    _ptAnswerLogs++;
                    Log.W($"NFHub playing time: {p.Name} {path}: {type} '{raw}'{(sort >= 0 ? " (sort " + sort + ")" : "")}, memory code {p.PlayTime} = '{PlayingTextOf(p.PlayTime) ?? "?"}'{(ok ? "" : " - not shown")}");
                }
                if (gen != _fetchGen) return;
                if (!ok) { NoPlaying(row, p); return; }
                _ptOf[p.Index] = text;
                if (PlayingHidden(text)) _ptSortOf.Remove(p.Index);   // shows memory's words now: sorts by his code
                else if (_ptPending.Count < 4000) _ptPending.Add((p.Index, text, sort));
                if (IsOpen) PaintPlayingCell(row, p);
            }, () =>
            {
                if (_ptNullLogs < 6) { _ptNullLogs++; Log.W($"NFHub playing time: {p.Name} {path}: no value"); }
                if (gen == _fetchGen) NoPlaying(row, p);
            });
            if (key.m_key != 0) _rowKeys.Add(key);
        }

        /// FM has no playing time for him (no contract any more since memory was read): the cell empties.
        static void NoPlaying(RowUi row, PlayerInfo p)
        {
            _ptOf.Remove(p.Index);
            _ptSortOf.Remove(p.Index);
            if (IsOpen) row.Playing.text = "";
        }

        /// A new save: its players' answers and contracts aren't this one's (FM's words for the codes are kept).
        static void ResetPlaying()
        {
            _ptOf.Clear();
            _ptSortOf.Clear();
            ReleasePlayingLearn();   // and the answers waiting
            _ptVoters.Clear();       // the save's people
            _ptAskedIdx.Clear();
            Array.Clear(_ptTries, 0, _ptTries.Length);
            _ptLearnAsks = 0;
            _ptLearnGen++;
            _ptCodesLogged = false;
            _ptAllNamed = false;   // the new save's codes are looked at at once
            _ptLearnAt = 0f;
            _ptDate = null;
            _ptAnswerLogs = _ptNullLogs = _ptChecks = _ptAgree = _ptMismatchLogs = 0;
            _ptCheckLogAt = 50;
        }

        /// The reference self-test found FM answering for someone else: every answer so far may be another player's,
        /// and so may the words learned from them. Plain fields only: called inside FM's callback.
        static void ForgetPlayingAnswers()
        {
            _ptOf.Clear();
            _ptSortOf.Clear();
            _ptPending.Clear();
            _ptLearned.Clear();
            _ptWordsOf.Clear();
            _ptSortByText.Clear();
            _ptSortByCode.Clear();
            _ptAllNamed = false;
            _ptVoters.Clear();
            _ptLearnGen++;
            _ptLearnVer++;
        }

        /// Answers belong to the in-game date they were given on (contracts change): a new date drops them.
        static void PlayingDateCheck()
        {
            var today = GameDate.Today;
            if (!today.HasValue || _ptDate == today) return;
            if (_ptDate.HasValue)
            {
                // waiting answers too: contracts may have changed since. Rows that sorted by FM's old answer go back to
                // memory's order: sort again (once - the date is today's from here on)
                if (_ptSortOf.Count > 0 && _sort == SortKey.Playing && !_staffMode) _autoDirty = true;
                _ptOf.Clear(); _ptSortOf.Clear(); _ptPending.Clear();
            }
            _ptDate = today;
        }

        /// Once a second (NFHub open): old answers dropped on a new date, FM's new answers put next to the contract in
        /// memory (the code learned, the check logged), and FM asked about codes nobody on screen has.
        static void PlayingTick(float now)
        {
            if (now - _ptTick < 1f) return;
            _ptTick = now;
            PlayingDateCheck();
            PlayingLearnTick(now);
            // answers wait for the reference self-test: if FM answered for someone else they're dropped with it
            if (_ptPending.Count == 0 || !_selfTestOk) return;
            var batch = _ptPending.ToArray();
            _ptPending.Clear();
            bool learned = false, reorder = false;
            try
            {
                var pb = new byte[8];
                var buf = new byte[PtContractLen];
                foreach (var (index, text, sort) in batch)
                {
                    var p = MemReader.ByIndex(index);
                    if (p == null || p.Ptr == 0) continue;
                    if (!MemReader.ReadMem(p.Ptr + 0xA8, pb, 8)) continue;
                    long c = BitConverter.ToInt64(pb, 0);
                    if (c < 0x10000000 || (c & 7) != 0 || !MemReader.ReadMem(c, buf, PtContractLen)) continue;
                    if (BitConverter.ToInt64(buf, 8) != p.Ptr) continue;   // not his contract
                    int code = buf[MemReader.OffPlayTime];
                    if (code == 0) continue;
                    p.PlayTime = (byte)code;   // the freshest read
                    string before = PlayingTextOf(code);
                    bool agrees = before != null && string.Equals(before, text, StringComparison.OrdinalIgnoreCase);
                    // ("Out On Loan" and "Scouting Required" never get here: PlayingHidden)
                    // the row sorts by what it shows: FM's words when they differ from memory's
                    // (the words' order as the other rows with these words get it: first answer, else FM's own, else the seed)
                    int shownSort = _ptSortByText.TryGetValue(text, out var st) ? st : sort >= 0 ? sort : PtSortSeed.TryGetValue(text, out st) ? st : -1;
                    // each player is checked once (also the one whose answer named a code: his later answers aren't checks)
                    if (_ptVoters.Add(index + "|" + code + "|check") && before != null)
                    {
                        _ptChecks++;   // each player once
                        if (agrees) _ptAgree++;
                        else if (_ptMismatchLogs++ < 10) Log.W($"NFHub playing time check: {p.Name} - FM says '{text}', memory's code {code} = '{before}'");
                    }
                    // the 8 verified codes keep their words; any other code takes the words most players answered
                    // (every player votes once, agreeing or not; PlayingTextOf keeps the current words on a tie)
                    if (!PtSeed.ContainsKey(code) && _ptVoters.Add(index + "|" + code + "|" + text))
                    {
                        if (!_ptLearned.TryGetValue(code, out var d)) _ptLearned[code] = d = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                        d.TryGetValue(text, out int n);
                        d[text] = n + 1;
                        // other words replace the code's words only with more players behind them (a tie keeps them)
                        _ptWordsOf.TryGetValue(code, out var cur);
                        int curVotes = cur != null && d.TryGetValue(cur, out var cv) ? cv : -1;
                        if (cur == null || n + 1 > curVotes) _ptWordsOf[code] = text;
                        string now2 = PlayingTextOf(code);
                        bool other = !string.Equals(now2, before, StringComparison.OrdinalIgnoreCase);
                        learned |= other;
                        if (other || cur == null) Log.W($"NFHub playing time: code {code} = '{now2}'{(other ? "" : ", as NFHub had it")} (FM's order {sort}; from {p.Name})");
                    }
                    // 1.0.1 (N5): and per code: two codes can have the same words
                    if (sort >= 0 && string.Equals(PlayingTextOf(code), text, StringComparison.OrdinalIgnoreCase))
                    {
                        int was = PlayingSortOf(code, text);
                        if (_ptSortByCode.TryAdd(code + "|" + text, sort) && was != sort) learned = true;   // the order may change
                    }
                    // FM's order for these words: the first answer with them (the code's order follows its words)
                    if (sort >= 0 && !_ptSortByText.ContainsKey(text))
                    {
                        _ptSortByText[text] = sort;
                        if (!PtSortSeed.TryGetValue(text, out var ss) || ss != sort) learned = true;   // the order may change
                    }
                    // FM's words shown for him (his row's answer, not a background one) differ from his code's (now, after
                    // any learning): he sorts by FM's
                    bool shown = _ptOf.TryGetValue(index, out var onScreen) && string.Equals(onScreen, text, StringComparison.OrdinalIgnoreCase);
                    bool differs = shown && shownSort >= 0 && !string.Equals(PlayingTextOf(code), text, StringComparison.OrdinalIgnoreCase);
                    if (differs)
                    {
                        if (!_ptSortOf.TryGetValue(index, out var old) || old != shownSort) { _ptSortOf[index] = shownSort; reorder = true; }
                    }
                    else if (_ptSortOf.Remove(index)) reorder = true;
                }
            }
            catch (Exception e) { Log.ErrOnce("NFHub playing time memory", e); }
            if (_ptChecks >= _ptCheckLogAt)
            {
                Log.W($"NFHub playing time check: {_ptAgree} of {_ptChecks} FM answers agree with memory's playing time");
                _ptCheckLogAt *= 4;
            }
            if (learned)
            {
                _ptLearnVer++;
                RepaintPlayingRows();
            }
            if ((learned || reorder) && _sort == SortKey.Playing && !_staffMode) _autoDirty = true;   // the order may have changed
        }

        /// The playing time cells of the page on screen, again (FM taught NFHub words for a code).
        static void RepaintPlayingRows()
        {
            if (!IsOpen || _staffMode) return;   // also under an open detail: its rows show again when it closes
            int start = _page * PageSize;
            for (int i = 0; i < _rows.Count && i < PageSize; i++)
            {
                int k = start + i;
                if (k >= _results.Count) break;
                if (!(_rows[i].Playing is null)) PaintPlayingCell(_rows[i], _results[k]);
            }
        }

        // ------------------------------------------------------------ codes nobody on screen has

        static readonly HashSet<int> _ptAskedIdx = new();
        static readonly int[] _ptTries = new int[256];
        static readonly List<(Bindings.Key key, float at)> _ptLearnKeys = new();
        static int _ptLearnAsks, _ptLearnGen, _ptLearnLogs, _ptLearnDrops;
        static float _ptLearnAt;
        static bool _ptCodesLogged, _ptAllNamed, _ptLearnWait;
        const int PtLearnMax = 150, PtTriesPerCode = 8;

        /// Every 2 s: the codes in memory without FM's words, each asked for the player FM most surely knows. Requests are
        /// released here after 6 s (not in FM's callbacks).
        static void PlayingLearnTick(float now)
        {
            for (int i = _ptLearnKeys.Count - 1; i >= 0; i--)
                if (now - _ptLearnKeys[i].at > 6f) { Game.Release(_ptLearnKeys[i].key); _ptLearnKeys.RemoveAt(i); }
            if (now - _ptLearnAt < (_ptAllNamed ? 30f : _ptLearnWait ? 5f : 2f)) return;   // nothing to ask: a rare look (new codes)
            _ptLearnAt = now;
            var all = MemReader.All;
            if (all == null || _staffMode) return;
            var count = new int[256];
            var loans = new int[256];
            foreach (var p in all)
            {
                if (p.EndYear == 0 || p.PlayTime == 0) continue;
                count[p.PlayTime]++;
                if (PlayingOnLoan(p)) loans[p.PlayTime]++;
            }
            if (!_ptCodesLogged)
            {
                _ptCodesLogged = true;
                var parts = new List<string>();
                for (int c = 1; c < 256; c++) if (count[c] > 0) parts.Add($"{c} {PlayingTextOf(c) ?? "?"} ({count[c]}{(loans[c] > 0 ? ", " + loans[c] + " on loan" : "")})");
                Log.W("NFHub playing time memory codes (code, words, players): " + string.Join(", ", parts));
            }
            // the codes FM hasn't answered for yet (and tries left); none: nothing to scan for
            var need = new bool[256];
            bool any = false;
            for (int c = 1; c < 256; c++) if (count[c] > 0 && _ptTries[c] < PtTriesPerCode && !PtSeed.ContainsKey(c) && !_ptWordsOf.ContainsKey(c)) { need[c] = true; any = true; }   // (a code of PtNames too: FM's own words win)
            // nothing to ask: FM answered for every code, or the save's asks used up -> a look every 30 s; waiting for FM's
            // references or the self-test -> every 5 s
            _ptAllNamed = !any || _ptLearnAsks >= PtLearnMax;
            _ptLearnWait = !Game.CanMakeReferences || !_selfTestOk;
            if (_ptAllNamed || _ptLearnWait) return;
            var best = new PlayerInfo[256];
            foreach (var p in all)
            {
                int c = p.PlayTime;
                if (c == 0 || !need[c] || p.EndYear == 0 || _ptAskedIdx.Contains(p.Index)) continue;
                // the manager's own loanees answer "Out On Loan", not the code's words (other clubs' loanees answer them;
                // with no club known - a national team's manager - no loanee is asked)
                if (PlayingOnLoan(p) && (_myClub < 0 || MemReader.ClubRoot(p.ContractClub) == MemReader.ClubRoot(_myClub))) continue;
                var b = best[c];
                if (b == null || KnownBetter(p, b)) best[c] = p;
            }
            for (int c = 1; c < 256; c++) if (need[c] && best[c] == null) _ptTries[c] = PtTriesPerCode;   // nobody left to ask for it
            int asked = 0, gen = _ptLearnGen;
            string path = PlayingPaths()[0];
            for (int c = 1; c < 256 && asked < 4; c++)
            {
                var p = best[c];
                if (p == null) continue;
                var tv = Game.MakePersonValue(p.Index);
                if (tv is null) continue;
                _ptAskedIdx.Add(p.Index);
                _ptTries[c]++;
                _ptLearnAsks++;
                asked++;
                int idx = p.Index, code = c;
                if (_ptLearnLogs++ < 20) Log.W($"NFHub playing time: asking FM about {p.Name} for code {code} ({count[code]} players have it)");
                var key = Game.RequestRaw(tv, path, v =>
                {
                    // inside FM's callback: fields only
                    if (gen != _ptLearnGen) return;
                    string text = Clean(PlayingText(v, out int sort)).Trim();
                    if (NotePlayingWords(text, sort) || !PlayingUsable(text) || PlayingHidden(text) || _ptPending.Count >= 4000)   // 1.0.1 (S15)
                    {
                        if (_ptLearnDrops++ < 10) Log.W($"NFHub playing time: FM's answer for code {code} says nothing about it: '{text}' (sort {sort})");   // 1.0.1 (N5)
                        return;
                    }
                    _ptPending.Add((idx, text, sort));
                }, () => { if (gen == _ptLearnGen && _ptLearnDrops++ < 10) Log.W($"NFHub playing time: FM has no value for code {code}"); });
                if (key.m_key != 0) _ptLearnKeys.Add((key, now));
            }
        }

        /// Whom FM's scouts more surely know: the manager's own club's player, then the higher CA.
        static bool KnownBetter(PlayerInfo a, PlayerInfo b)
        {
            bool oa = _myClub >= 0 && (a.Club == _myClub || a.ContractClub == _myClub);
            bool ob = _myClub >= 0 && (b.Club == _myClub || b.ContractClub == _myClub);
            if (oa != ob) return oa;
            return a.Rec != null && b.Rec != null && a.Rec.CA > b.Rec.CA;
        }

        /// The background requests (NFHub closing, another save).
        static void ReleasePlayingLearn()
        {
            foreach (var (key, _) in _ptLearnKeys) Game.Release(key);
            _ptLearnKeys.Clear();
            _ptPending.Clear();   // answers waiting are put next to memory only while open (the date may move meanwhile)
        }
    }
}
