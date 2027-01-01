using System;

namespace FM27CAPA
{
    /// NFHub opened straight on one person, from the NFHUB button on FM's player / staff profile (0.9.19). Since 0.10.20 in
    /// a tab of its own (HubTabs.JumpTab): the tab already showing him, else a new one, so the list in the shown tab stays.
    static partial class Hub
    {
        /// From a UI click (main thread, not inside FM's binding callbacks).
        public static void OpenOnPlayer(PlayerInfo p, string nameIfMissing)
        {
            try
            {
                if (!IsOpen) Open(showTabPage: false);   // 0.10.20: the tab is picked first (JumpTab)
                if (!IsOpen) return;
                CloseFilterPanel();
                CloseCompare("NFHUB button");   // 0.10.28: his page, not Compare over it
                if (JumpTab(p?.Index ?? -1, p?.Uid ?? 0, staff: false)) return;   // a tab already on him; else a new tab (or this one)
                // before the detail: SetMode closes it. 0.10.19: also CLUB / NATION when he isn't in that list (or isn't in
                // NFHub's index: the name search then runs over every player)
                // (while the club / nation isn't known yet - the first jump after a load - CLUB stays: it fills in once known;
                // known to be none (no job): CLUB lists nobody, so it is left)
                if (_staffMode || (_clubMode && (p == null || ((_myClub >= 0 || _myNation >= 0 || _noJob) && !InMyList(p)))) || (_listMode && !OnList(p))) SetMode(0);   // 1.0.1: LIST too
                if (p != null) { ShowDetail(p); return; }
                SearchName(nameIfMissing, "player");
            }
            catch (Exception e) { Log.Err("open player in NFHub", e); }
        }

        public static void OpenOnStaff(StaffInfo s, string nameIfMissing)
        {
            try
            {
                if (!IsOpen) Open(showTabPage: false);
                if (!IsOpen) return;
                CloseFilterPanel();
                CloseCompare("NFHUB button");   // 0.10.28
                if (JumpTab(s?.Index ?? -1, s?.Uid ?? 0, staff: true)) return;
                if (!_staffMode) SetMode(1);
                if (s != null) { ShowStaffDetail(s); return; }
                SearchName(nameIfMissing, "staff member");
            }
            catch (Exception e) { Log.Err("open staff in NFHub", e); }
        }

        /// The person isn't in NFHub's index (a newer regen, or the index is still being read): his name in the name box.
        static void SearchName(string name, string what)
        {
            Log.W($"NFHub button: {what} '{name}' isn't in NFHub's index - searching by name");
            if (string.IsNullOrWhiteSpace(name)) return;
            F.Name = name.Trim();
            RefreshAll();
            _dirty = _autoDirty = false;
            Requery();
        }
    }
}
