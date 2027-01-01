using System;
using System.IO;
using System.Runtime.InteropServices;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using UnityEngine;

namespace FM27CAPA
{
    [BepInPlugin(GUID, "FM27 CA/PA", VERSION)]
    public class Plugin : BasePlugin
    {
        public const string GUID = "local.fm27.capa";
        public const string VERSION = "1.0.1";

        public static ConfigEntry<bool> CheckForUpdates, ShowProfileBadge, ShowInTables, UseAbilityColumns, SortByTrueValues, ShowHub, OpenProfileFromHub, HideBoardInStaffSearch, HubRoleRatings, HubSimilarCompare, RoleNumbersInProfile, PositionNumbersInProfile, StaffAttributeNumbers, FmFaces, LogChannels, HubHistory, HubHistoryMonthlyRead, HubKeepTabs, FasterContinue;
        public static ConfigEntry<string> FacepackFolder, HubLook, CaPaColours, SkinPalette, HubGender, RoleModelAcceptedBuild, DateOrder, PaTileClick;
        public static ConfigEntry<int> HubRowsPerPage, RereadListMinutes, HubSimilarTop, HubChangeMonths;

        public override void Load()
        {
            var dir = Path.GetDirectoryName(typeof(Plugin).Assembly.Location);
            FM27CAPA.Log.Init(Path.Combine(dir, "diag"), base.Log);
            FM27CAPA.Log.W($"FM27 CA/PA {VERSION} loading");

            ShowProfileBadge = Config.Bind("General", "ShowProfileBadge", true,
                "Show Current/Potential Ability tiles in the player profile header, and the true staff CA/PA tiles in the staff profile header.");
            ShowInTables = Config.Bind("General", "ShowInTables", true,
                "Show CA/PA next to the Position column in player tables (scouting, shortlists, squad...), and NFHub's numbers for FM's words in FM's staff tables (Club > Staff, job applicants...).");
            UseAbilityColumns = Config.Bind("General", "UseAbilityColumns", true,
                "In tables with FM's Ability and Potential columns (e.g. the Player Database), show the true CA and PA there " +
                "(a table with only an Ability column, e.g. the National Shortlist, shows CA / PA together in it) " +
                "in place of the star estimate. Off: CA/PA next to the Position column instead.");
            SortByTrueValues = Config.Bind("General", "SortByTrueValues", true,
                "When such a table is sorted by its Ability or Potential column, order the rows by the true CA / PA " +
                "(only the rows FM lists, e.g. its first 10000).");
            ShowHub = Config.Bind("General", "ShowHub", true,
                "Show the NFHUB tab (player search) in the top navigation bar.");
            OpenProfileFromHub = Config.Bind("General", "OpenProfileFromHub", true,
                "Clicking a player's or staff member's name in the NFHub detail opens the FM profile (the name is always copied too). " +
                "Off: clicking the name only copies it.");
            HideBoardInStaffSearch = Config.Bind("General", "HideBoardInStaffSearch", true,
                "NFHub staff search leaves out board members (president, owner, chairperson, director...): they can't be signed. " +
                "Their jobs are asked from FM for the pages you look at, so they drop out a moment after they first show up.");
            FmFaces = Config.Bind("General", "FmFaces", true,
                "When your face pack has no photo of a person, the NFHub player or staff page shows the picture FM itself shows on its profile: for newgens the face FM draws for them. NFHub uses FM's own picture for it, so it looks the same as in FM.");
            FacepackFolder = Config.Bind("General", "FacepackFolder", "",
                "Folder(s) with player photos named <unique id>.png, separated by ';'. Empty: the facepacks in " +
                "FM's graphics folder (Documents\\Sports Interactive\\Football Manager 27\\graphics, the user folder of your last save, and Documents\\Football Manager 27\\graphics). " +
                "Packs are found anywhere below the graphics folder (DF11, Cut-Out and other packs whose config.xml maps person pictures, PNG or JPG). Used for the photo in the NFHub player detail.");
            RereadListMinutes = Config.Bind("General", "RereadListMinutes", 0,
                "0: the player list (CA, PA, attributes, contracts, clubs) is read from FM's memory once, when a save is loaded. " +
                "A number: it is also read again in the background when it is that many minutes old (new youth players, " +
                "attribute changes during the save).");
            MemReader.RereadMinutes = RereadListMinutes.Value;
            RereadListMinutes.SettingChanged += (_, _) => MemReader.RereadMinutes = RereadListMinutes.Value;
            HubRowsPerPage = Config.Bind("General", "HubRowsPerPage", 100,
                "Rows per page in NFHub: 20, 50, 100 or 200 (also chosen with ROWS in NFHub's top bar). The list scrolls; " +
                "club and value are asked from FM only for the rows on screen.");
            // 0.10.8 (the user: "search only male or female not both in same"): MEN / WOMEN / ALL in NFHub's top bar
            HubGender = Config.Bind("General", "HubGender", "Men",
                new ConfigDescription("Who NFHub's player and staff search shows: Men, Women or All. Also set with MEN / WOMEN / ALL " +
                    "in NFHub's top bar (remembered here). The league and club tree follows it (women's clubs and leagues " +
                    "only with Women).",
                    new AcceptableValueList<string>("Men", "Women", "All")));
            HubRoleRatings = Config.Bind("General", "HubRoleRatings", true,
                "Show FM's role ratings (in and out of possession, best first) in the NFHub player detail. Off: nothing is asked.");
            // 0.10.28: Similar players (a new tab of the most alike players) and Compare (up to 3 players side by side)
            HubSimilarCompare = Config.Bind("General", "HubSimilarCompare", true,
                "Similar players and Compare buttons in NFHub");
            HubSimilarTop = Config.Bind("General", "HubSimilarTop", 200,
                "Similar players keeps this many of the most alike players (0 = all that pass the filters)");
            // 0.10.28: Risers and fallers - one CA reading per in-game month of each save (History.cs)
            HubHistory = Config.Bind("General", "HubHistory", true,
                "Risers and fallers: NFHub keeps about one reading of every player's CA per in-game month of each save (in the " +
                "'history' folder next to the mod, about 0.4 MB a reading for a normal save; the newest 36 months of up to 20 " +
                "saves are kept, and all of a save's months while NFHub doesn't know your FM version yet) and shows how much each player's CA went up or down since an earlier reading of the same save. " +
                "It also keeps one reading of every player's attributes per save (about 0.6 MB for a small save, up to about " +
                "7 MB for a very big one) for the Changes button on NFHub's player page. The first time a save is loaded there " +
                "is only one reading, so changes show from a later one. The same readings feed the intake radar (the 'N new youth " +
                "since ...' line in NFHub's top bar and the New youth filter). Off: nothing is read, written or shown.");
            HubChangeMonths = Config.Bind("General", "HubChangeMonths", 0,
                new ConfigDescription("Risers and fallers compare with NFHub's reading of about this many in-game months back " +
                    "(1, 3 or 12). 0: since NFHub's first reading of the save (since first seen). Without a reading that old, " +
                    "the oldest one is used. Takes effect the next time the player list is read.",
                    new AcceptableValueList<int>(0, 1, 3, 12)));
            HubHistoryMonthlyRead = Config.Bind("General", "HubHistoryMonthlyRead", false,
                "Off: NFHub takes a CA reading whenever it reads the player list anyway - when a save is loaded, when NFHub is " +
                "opened in a new in-game month, or with Read again. On: NFHub also reads the list by itself (about a second, in " +
                "the background) when a new in-game month starts, and once FM's exact date is known after a read without it.");
            History.Init(dir);
            History.Enabled = HubHistory.Value;
            History.WindowMonths = HubChangeMonths.Value;
            History.MonthlyRead = HubHistoryMonthlyRead.Value;
            HubHistory.SettingChanged += (_, _) => History.Enabled = HubHistory.Value;
            HubChangeMonths.SettingChanged += (_, _) => History.WindowMonths = HubChangeMonths.Value;
            HubHistoryMonthlyRead.SettingChanged += (_, _) => History.MonthlyRead = HubHistoryMonthlyRead.Value;
            // 0.10.28: own presets and tabs that come back after an FM restart (SavedText.cs, SavedStore.cs, HubSaved.cs), in
            // <plugin>\nfhub (updates keep it). Presets are kept whatever this says
            HubKeepTabs = Config.Bind("General", "HubKeepTabs", true,
                "NFHub's tabs come back after FM is restarted: each save opens with the tabs you left in it (a new save starts with " +
                "one plain tab), on the same page and place, with the player or staff page that was open. They are kept in the " +
                "'nfhub' folder next to the mod (tabs.txt; people are kept by their unique ids, never by name; your search text is kept " +
                "as typed, and a Similar players tab's list name can name its player). Off: every FM start begins with " +
                "one plain tab, and the tab file is not read or written. Your own presets are kept either way. Read when FM starts.");
            try
            {
                SavedText.WrittenBy = VERSION;
                SavedText.VocabSource = Hub.SavedWords;   // FM's names for the value checks, asked on the first read (Hub is built then)
                SavedStore.Init(dir, FM27CAPA.Log.W);
                SavedStore.Load(SavedStore.Presets);
                SavedStore.Load(SavedStore.Lists);   // 1.0.1: the LIST tab's players (HubList.cs)
                SavedStore.Load(SavedStore.Notes);   // 1.0.1: the NOTE tab's text (HubNote.cs)
                if (HubKeepTabs.Value) SavedStore.Load(SavedStore.Tabs);   // off: never read, so never written (WritesOn)
            }
            catch (Exception e) { FM27CAPA.Log.Err("NFHub saved files", e); }
            // 1.0.1: Faster Continue (ContinueBoost.cs), also switched with FAST CONTINUE in NFHub's top bar
            FasterContinue = Config.Bind("General", "FasterContinue", true,
                "While FM processes after Continue (its Processing card), lift FM's frame-rate cap (vsync and frame limit), and put it " +
                "back as FM had it when processing ends. FM does part of its work once per frame, so more frames can mean less waiting. " +
                "The log (diag) says how many seconds each in-game day took, with it on and off. Also set with the FAST button in " +
                "NFHub's top bar (remembered here).");
            ContinueBoost.Enabled = FasterContinue.Value;
            FasterContinue.SettingChanged += (_, _) => ContinueBoost.SetEnabled(FasterContinue.Value);
            RoleNumbersInProfile = Config.Bind("General", "RoleNumbersInProfile", true,
                "Show FM's number (20 = 5 stars) next to the stars of FM's own role table on a player's profile, and NFHub's own (blue) where FM shows no roles (needs ShowProfileBadge).");
            // 0.10.23 (the user, on a staff profile: "numbers, not words")
            StaffAttributeNumbers = Config.Bind("General", "StaffAttributeNumbers", true,
                "On FM's staff profile, its hover card, FM's staff tables (Club > Staff) and the coach panel of Training > Coach Assignments, where FM shows a staff attribute as a word (Good, Competent, Reasonable...), show its true 1-20 value from memory instead, in NFHub's attribute colours (only where most of FM's words fit the values). On Coach Assignments also FM's stars for each training category as a number from 1 to 5, right of the stars.");
            PositionNumbersInProfile = Config.Bind("General", "PositionNumbersInProfile", true,
                "Write the player's position numbers (1-20, as on NFHub's pitch) on the dots of FM's own pitch on a player's profile (needs ShowProfileBadge), and on a small pitch over the mini pitch of FM's player card.");
            // 0.10.28 (the user, 14 Dec 2026): the projected attributes inside FM's own attribute panel, after a click on the PA tile
            PaTileClick = Config.Bind("General", "PaTileClick", "Panel",
                new ConfigDescription("What a click on the POTENTIAL ABILITY tile on a player's profile does (needs ShowProfileBadge). " +
                    "Panel: shows or hides NFHub's projected numbers inside FM's own attribute panel (a small '›17' after FM's number: " +
                    "where the attribute could be when the player reaches their PA). It stays on while you step through players, " +
                    "until you click again or load another save; the tile says when nothing can show (age 28+, PA not above CA, " +
                    "window too narrow...). The pages without that panel (Personal, Contract, Transfer) open the pop-up. Popup: always opens NFHub's projection pop-up, as before 1.0.0. Ctrl+F6 does the same as the click.",
                    new AcceptableValueList<string>("Panel", "Popup")));
            // 0.10.0: NFHub fits the skin (Jonukas Skin Enhanced, Dark Paper); "Classic" is the look of 0.9.22
            HubLook = Config.Bind("Look", "HubLook", "Skin",
                new ConfigDescription("NFHub look. Skin: paper sheets, cream ink, blue accents and the skin's own fonts, made to fit " +
                    "Jonukas Skin Enhanced (Dark Paper). Classic: the dark look of 0.9.22 and before. Read when FM starts " +
                    "(the Look button in NFHub's top bar sets it for the next start).",
                    new AcceptableValueList<string>("Skin", "Classic")));
            // 0.10.1: CA / PA in NFHub's tier colours by default (0.10.0's attribute colours read badly on the paper). The
            // 0.10.0 key HubAbilityColours only ever held that old default, so it leaves the config file.
            CaPaColours = Config.Bind("Look", "CaPaColours", "Tiers",
                new ConfigDescription("Skin look only: colours of the CA / PA numbers in NFHub. Tiers: NFHub's colours, the same " +
                    "as the CA / PA badge on FM's player profile (gold 170+, green 150+, light green 130+, yellow 110+, orange 90+, " +
                    "red under 90). Attributes: your FM attribute colours (CA / PA divided by 10, from the colour profile of " +
                    "Jonukas Skin Enhanced: 160+ like a 16 attribute), made lighter where too dark to read on the paper.",
                    new AcceptableValueList<string>("Tiers", "Attributes")));
            try
            {
                var old = Config.Bind("Look", "HubAbilityColours", "", "0.10.0 setting, replaced by CaPaColours");
                Config.Remove(old.Definition);
                Config.Save();
            }
            catch (Exception e) { FM27CAPA.Log.W("Old setting HubAbilityColours not removed: " + e.Message); }
            // 0.10.3: Jonukas' light looks paint NFHub's sheets light; NFHub's ink follows (Th.Decide). 0.10.4: the add-ons
            // on FM's own screens follow too (Th.Fm), in every NFHub look
            SkinPalette = Config.Bind("Look", "SkinPalette", "Auto",
                new ConfigDescription("Light or dark paper, for NFHub's Skin look and for the mod's add-ons on FM's own screens " +
                    "(CA / PA badge, NFHUB buttons, role numbers, table columns, pitch numbers, projected attributes). " +
                    "Auto: follows the skin, decided once FM's screen is up (FM's own text dark = light paper: dark ink and " +
                    "darker colours; light text = dark paper, the colours as before). Dark / Light: always that one. Read when FM starts.",
                    new AcceptableValueList<string>("Auto", "Dark", "Light")));
            Th.Init();   // the look is decided once: NFHub builds its screen once per game start
            try { Facepack.Start(); } catch (Exception e) { FM27CAPA.Log.Err("facepack search", e); }   // 0.10.8: in the background, done before NFHub opens

            // 0.10.9: updates from GitHub (Updater.cs)
            CheckForUpdates = Config.Bind("Update", "CheckForUpdates", true,
                "When FM starts, look on GitHub (github.com/" + Updater.Repo + ") for a newer NFHub. A newer one is downloaded and put " +
                "in place for the next start, and a note says so (top right, and in NFHub). NFHub's refresh button checks at any time.");
            try { Updater.Start(CheckForUpdates.Value); } catch (Exception e) { FM27CAPA.Log.Err("update", e); }

            LogChannels = Config.Bind("Diagnostics", "LogChannels", false,
                "Write every data request the UI makes to diag\\opens.tsv (slow; troubleshooting only).");
            RoleModelAcceptedBuild = Config.Bind("Diagnostics", "RoleModelAcceptedBuild", "",
                "Written by NFHub: the FM build (game_plugin.dll size) on which NFHub's own role numbers agreed with FM's, so they show from the start next time. Cleared by NFHub when they stop agreeing. Leave empty to check again.");
            DateOrder = Config.Bind("Diagnostics", "DateOrder", "",
                "Written by NFHub: how FM writes its top-bar date - DayFirst (24/9/2026) or MonthFirst (9/24/2026), learned from a day after the 12th or from FM's weekday. After the next start NFHub reads dates like 5/10/2026 with it as an estimate (shown with ≈) until FM confirms the order again. Leave empty to learn again.");

            try { AddComponent<Runner>(); }
            catch (Exception e) { FM27CAPA.Log.Err("AddComponent", e); }

            var h = new Harmony(GUID);
            try { h.PatchAll(typeof(TypingHooks)); FM27CAPA.Log.W("typing guard on: FM shortcuts pause while an NFHub text box has the focus"); }
            catch (Exception e) { FM27CAPA.Log.Err("typing guard (FM shortcuts may fire while typing in NFHub)", e); }
            try { h.PatchAll(typeof(ContinueHooks)); FM27CAPA.Log.W($"fast continue: hooked ({(ContinueBoost.Enabled ? "on" : "off")})"); }
            catch (Exception e) { FM27CAPA.Log.Err("fast continue hook (Continue runs at FM's normal speed)", e); }
            if (LogChannels.Value)
            {
                try { Diag.EnableChannelLog(); h.PatchAll(typeof(DiagHooks)); FM27CAPA.Log.W("channel logging on"); }
                catch (Exception e) { FM27CAPA.Log.Err("diag hooks", e); }
            }
        }
    }

    public class Runner : MonoBehaviour
    {
        public Runner(IntPtr p) : base(p) { }

        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);

        const int VK_CONTROL = 0x11, VK_ESCAPE = 0x1B, VK_RETURN = 0x0D, VK_F6 = 0x75, VK_F7 = 0x76, VK_F8 = 0x77;
        bool _f6, _f7, _f8, _esc, _enter, _ready;
        float _nextStats;
        static readonly uint MyPid = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;

        static bool Down(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

        static bool GameFocused()
        {
            GetWindowThreadProcessId(GetForegroundWindow(), out uint pid);
            return pid == MyPid;
        }

        int _escAwayLogs;

        void Update()
        {
            try
            {
                try { ContinueBoost.Tick(); } catch (Exception e) { Log.ErrOnce("fast continue", e); }
                if (!_ready)
                {
                    if (Game.B is null) return;
                    Game.LoadNames();
                    if (Game.PropIds.Count == 0) return;
                    _ready = true;
                    Log.W("ready: bindings found, " + (Game.PropIds.ContainsKey("UniqueId") ? "UniqueId property present" : "UniqueId property MISSING"));
                }

                // first, in its own try: an exception further down must not leave FM's shortcuts paused
                try { Hub.UpdateTyping(); } catch (Exception e) { Log.ErrOnce("NFHub typing", e); }
                Facepack.FlushLog();
                Updater.Tick();
                Game.Tick();
                ProfileBadge.Tick();
                StaffProfile.Tick();
                RoleNumbers.Tick();
                Hub.ProfileTick();
                Hub.PitchTick();
                Hub.TipPitchTick();
                Hub.SuitabilityTick();
                TableColumns.Tick();
                HubTab.Tick();
                bool esc = Down(VK_ESCAPE);
                bool enter = Down(VK_RETURN);   // 0.10.18: backup for ending a number typed into an NFHub box
                bool escNew = esc && !_esc, enterNew = enter && !_enter;
                bool focused = escNew || enterNew ? GameFocused() : false;
                // 0.10.28: an Esc pressed while another window is in front isn't NFHub's. Say so, the first few times:
                // two Esc presses that seemed to miss in a test (15 Dec) were most likely sent before FM was in front.
                if (escNew && !focused && Hub.IsOpen && _escAwayLogs++ < 4)
                    Log.W("key: Esc ignored - FM isn't the window in front");
                Hub.Tick(escNew && focused, enterNew && focused);
                // 0.10.28: NFHub's saved files (presets, tabs) written when due - in its own try: a disk problem never stops the rest
                try { SavedStore.Tick(Time.realtimeSinceStartup); } catch (Exception e) { Log.ErrOnce("NFHub saved files", e); }
                _enter = enter;
                _esc = esc;

                bool ctrl = Down(VK_CONTROL);
                bool f6 = ctrl && Down(VK_F6), f7 = ctrl && Down(VK_F7), f8 = ctrl && Down(VK_F8);
                if (f6 && !_f6 && GameFocused()) ProfileBadge.ToggleProjection();
                if (f7 && !_f7 && GameFocused()) Diag.Probe();
                if (f8 && !_f8 && GameFocused()) Diag.DumpUI();
                _f6 = f6; _f7 = f7; _f8 = f8;

                if (Time.realtimeSinceStartup >= _nextStats)
                {
                    _nextStats = Time.realtimeSinceStartup + 10f;
                    Log.W($"stats: memory={MemReader.State} | rows={TableColumns.StatRows} tables={TableColumns.TableCount} headerX=[{TableColumns.HeaderSummary()}] persons={TableColumns.StatPersons} boxes={TableColumns.StatBoxes}");
                }
            }
            catch (Exception e) { Log.ErrOnce("Update", e); }
        }
    }
}
