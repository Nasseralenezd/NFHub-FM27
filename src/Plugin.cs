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
        public const string VERSION = "0.10.23";

        public static ConfigEntry<bool> CheckForUpdates, ShowProfileBadge, ShowInTables, UseAbilityColumns, SortByTrueValues, ShowHub, OpenProfileFromHub, HideBoardInStaffSearch, HubRoleRatings, RoleNumbersInProfile, PositionNumbersInProfile, StaffAttributeNumbers, FmFaces, LogChannels;
        public static ConfigEntry<string> FacepackFolder, HubLook, CaPaColours, SkinPalette, HubGender, RoleModelAcceptedBuild, DateOrder;
        public static ConfigEntry<int> HubRowsPerPage, RereadListMinutes;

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
            RoleNumbersInProfile = Config.Bind("General", "RoleNumbersInProfile", true,
                "Show FM's number (20 = 5 stars) next to the stars of FM's own role table on a player's profile, and NFHub's own (blue) where FM shows no roles (needs ShowProfileBadge).");
            // 0.10.23 (the user, on a staff profile: "numbers, not words")
            StaffAttributeNumbers = Config.Bind("General", "StaffAttributeNumbers", true,
                "On FM's staff profile, its hover card, FM's staff tables (Club > Staff) and the coach panel of Training > Coach Assignments, where FM shows a staff attribute as a word (Good, Competent, Reasonable...), show its true 1-20 value from memory instead, in NFHub's attribute colours (only where most of FM's words fit the values). On Coach Assignments also FM's stars for each training category as a number from 1 to 5, right of the stars.");
            PositionNumbersInProfile = Config.Bind("General", "PositionNumbersInProfile", true,
                "Write the player's position numbers (1-20, as on NFHub's pitch) on the dots of FM's own pitch on a player's profile (needs ShowProfileBadge), and on a small pitch over the mini pitch of FM's player card.");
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

        void Update()
        {
            try
            {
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
                bool focused = (esc && !_esc) || (enter && !_enter) ? GameFocused() : false;
                Hub.Tick(esc && !_esc && focused, enter && !_enter && focused);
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
