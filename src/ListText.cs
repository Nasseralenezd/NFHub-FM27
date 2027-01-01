using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace FM27CAPA
{
    // 1.0.1, the user's own player list (the LIST tab: players to scout or buy; "+  Add to list" on NFHub's player page). This
    // file is the text side only, as SavedText.cs: list.txt's format and which save a list belongs to. No Unity, FM or BepInEx
    // code in here on purpose (the offline harness savedtest compiles this very file). SavedStore.cs does the disk, HubList.cs
    // the game side.
    //
    // list.txt: "NFHUB LIST 1", written-by=, then one block per save:
    //   [list]
    //   career=642f0f0c          (History's career id, 0 = the saves NFHub can't tell apart, which share one list)
    //   last=2026-12-28          (UTC date the list was last changed)
    //   player=uid|hash|year|day|newgen|staff|index   (SavedText.FormatPerson: no name ever, T15)
    //   [end]
    // Only the user takes a player off his list: one that isn't in the player list read now (retired, a read that ended
    // early, another save's in the shared list) stays in the file. A line this NFHub can't read is kept as it is (T5).

    /// One save's list.
    sealed class PlayerList
    {
        public uint Career;
        public readonly List<PersonRef> Players = new List<PersonRef>();
        public DateTime Last = DateTime.MinValue;
        /// Lines and blocks this NFHub doesn't know or can't read, written back unchanged.
        public readonly List<SavedEntry> Extra = new List<SavedEntry>();
        public readonly List<SavedBlock> ExtraBlocks = new List<SavedBlock>();

        public bool Empty => Players.Count == 0 && Extra.Count == 0 && ExtraBlocks.Count == 0;

        internal static PlayerList Read(SavedBlock b, List<string> notes)
        {
            if (!SavedText.ParseCareer(b.Get("career"), out uint career))
            {
                notes?.Add($"a list with career '{SavedText.Clean(b.Get("career"), 20)}' can't be read - kept as it is");
                return null;
            }
            var l = new PlayerList { Career = career };
            int bad = 0;
            foreach (var e in b.Keys)
            {
                if (e.Key == "career" || e.Key == "last") continue;
                if (e.Key != "player") { l.Extra.Add(e); continue; }
                var p = SavedText.ParsePerson(e.Raw.Trim());
                if (p == null || p.Uid <= 0 || p.Staff) { l.Extra.Add(e); bad++; continue; }   // (a staff member: a newer NFHub's)
                if (!l.Players.Any(q => ListText.Same(q, p))) l.Players.Add(p);
            }
            if (bad > 0) notes?.Add($"{SavedText.CareerLabel(career)}: {bad} line{(bad == 1 ? "" : "s")} of its list can't be read - kept as {(bad == 1 ? "it is" : "they are")}");
            l.ExtraBlocks.AddRange(b.Children);
            if (DateTime.TryParseExact((b.Get("last") ?? "").Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture,
                                       DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var last))
                l.Last = DateTime.SpecifyKind(last.Date, DateTimeKind.Utc);
            return l;
        }

        internal SavedBlock ToBlock()
        {
            var b = new SavedBlock("list");
            b.AddRaw("career", SavedText.CareerText(Career));
            b.AddRaw("last", Last == DateTime.MinValue ? "0000-00-00" : SavedText.DateText(Last));
            // a block with more than MaxKeys lines is refused whole on the next read: players first, never a line too many
            foreach (var p in Players)
                if (b.Keys.Count < SavedText.MaxKeys) b.AddRaw("player", SavedText.FormatPerson(p));
            foreach (var e in Extra)
                if (b.Keys.Count < SavedText.MaxKeys) b.Keys.Add(e);
            foreach (var x in ExtraBlocks) b.Children.Add(x);
            return b;
        }
    }

    /// All of list.txt: every save's list, plus what this NFHub doesn't know (kept). The source of truth in memory: every
    /// change goes in here at once and the whole file is written from it.
    sealed class PlayerListFile
    {
        public readonly List<PlayerList> Lists = new List<PlayerList>();
        public readonly List<SavedEntry> HeaderExtra = new List<SavedEntry>();
        public readonly List<SavedBlock> OtherBlocks = new List<SavedBlock>();

        public PlayerList Get(uint career)
        {
            foreach (var l in Lists) if (l.Career == career) return l;
            return null;
        }

        /// The lists of a read file (doc null: none). A second list of one career goes into the first (no player is lost).
        public static PlayerListFile Read(SavedDoc doc, List<string> notes)
        {
            var f = new PlayerListFile();
            if (doc == null) return f;
            foreach (var e in doc.Keys) if (e.Key != "written-by") f.HeaderExtra.Add(e);
            foreach (var b in doc.Blocks)
            {
                var l = b.Kind == "list" ? PlayerList.Read(b, notes) : null;
                if (l == null) { f.OtherBlocks.Add(b); continue; }
                var twin = f.Get(l.Career);
                if (twin == null) { f.Lists.Add(l); continue; }
                notes?.Add($"{SavedText.CareerLabel(l.Career)} has two lists in the file - put together");
                ListText.AddMissing(twin.Players, l.Players);
                twin.Extra.AddRange(l.Extra);
                twin.ExtraBlocks.AddRange(l.ExtraBlocks);
                if (l.Last > twin.Last) twin.Last = l.Last;
            }
            return f;
        }

        /// This career's players are these now (an empty list leaves the file), stamped as used today; then the save cap: the
        /// list used longest ago goes, never this one and never the shared one. What went is said in log.
        public void Put(uint career, IEnumerable<PersonRef> players, DateTime utcNow, List<string> log)
        {
            var l = Get(career);
            if (l == null) Lists.Add(l = new PlayerList { Career = career });
            var now = players.Select(p => p.Copy()).ToList();
            l.Players.Clear();
            l.Players.AddRange(now);
            l.Last = utcNow.Date;
            if (l.Empty) Lists.Remove(l);
            while (Lists.Count(x => x.Career != 0) > ListText.MaxSaves)
            {
                PlayerList oldest = null;
                foreach (var x in Lists)
                    if (x.Career != 0 && x.Career != career && (oldest == null || x.Last < oldest.Last)) oldest = x;
                if (oldest == null) break;
                Lists.Remove(oldest);
                log?.Add($"lists of more than {ListText.MaxSaves} saves: the one used longest ago ({SavedText.DateText(oldest.Last)}, {ListText.Count(oldest.Players.Count)}) dropped");
            }
        }

        public SavedDoc ToDoc()
        {
            var d = new SavedDoc(SavedText.ListHeader);
            d.Keys.AddRange(HeaderExtra);
            foreach (var l in Lists) d.Blocks.Add(l.ToBlock());
            d.Blocks.AddRange(OtherBlocks);
            return d;
        }
    }

    static class ListText
    {
        /// Players in the game one save's list takes (the button says it is full then).
        public const int Max = 200;
        /// With the ones who aren't in the game now, or two lists put together (players added before NFHub knew the save):
        /// never more than this, under SavedText.MaxKeys lines a block.
        public const int HardMax = 250;
        /// Saves with a list kept in the file, as the tabs (HubTabsSaved.cs).
        public const int MaxSaves = 40;

        public static string Count(int n) => n == 1 ? "1 player" : n.ToString("N0", CultureInfo.InvariantCulture) + " players";

        /// The same person in two references: unique id and fingerprint (a newgen's id is another person in another save, and
        /// the shared list can hold both); without a fingerprint the birth date.
        public static bool Same(PersonRef a, PersonRef b) =>
            a != null && b != null && a.Uid == b.Uid && a.Staff == b.Staff
            && (a.Hash.HasValue && b.Hash.HasValue ? a.Hash.Value == b.Hash.Value : a.DobYear == b.DobYear && a.DobDay == b.DobDay);

        /// Adds the ones of more that aren't in to yet, up to HardMax. Returns how many.
        public static int AddMissing(List<PersonRef> to, IEnumerable<PersonRef> more)
        {
            int n = 0;
            foreach (var p in more)
            {
                if (to.Count >= HardMax) break;
                if (p == null || to.Any(q => Same(q, p))) continue;
                to.Add(p.Copy());
                n++;
            }
            return n;
        }

        /// Whose list is shown once a player list was read. Pure.
        ///   owner: the career the shown list belongs to in this save (null: this save's first list, or NFHub doesn't know which
        ///     save it is yet; a save switch makes it null again and empties shown);
        ///   career: the save's id now (0 = it can't be told apart: the shared list), null = not known (its id comes a moment
        ///     later, or a history file is in use, or FM is still making the game);
        ///   shown: the players on the shown list now - with owner null the ones added meanwhile.
        /// Returns the list to show, its owner, and whether the file must be written.
        ///   - not known: as it is, in memory only (nothing of an unknown save is written);
        ///   - the same career, or 0 after a known X (history went off): as it is, still X's;
        ///   - the first time it is known, or 0 -> X (a new career got its id): that career's saved list with the shown players
        ///     after it. 0 -> X can bring players of the shared list along (the caller gives the ones in this game): nobody the
        ///     user sees goes missing;
        ///   - X -> Y, both known (another save, its switch not noticed): Y's saved list alone, X's is in the file.
        public static List<PersonRef> Take(PlayerListFile file, uint? owner, uint? career, List<PersonRef> shown, out uint? newOwner, out bool write)
        {
            write = false;
            newOwner = owner;
            if (!career.HasValue || owner == career || (career.Value == 0 && owner.HasValue)) return shown;
            newOwner = career;
            var res = new List<PersonRef>();
            var saved = file?.Get(career.Value);
            if (saved != null) res.AddRange(saved.Players.Select(p => p.Copy()));
            if (owner.HasValue && owner.Value != 0) return res;
            write = AddMissing(res, shown) > 0;
            return res;
        }
    }
}
