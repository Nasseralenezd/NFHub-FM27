using System;

namespace FM27CAPA
{
    /// NFHub opened straight on one person, from the NFHUB button on FM's player / staff profile (0.9.19).
    static partial class Hub
    {
        /// From a UI click (main thread, not inside FM's binding callbacks).
        public static void OpenOnPlayer(PlayerInfo p, string nameIfMissing)
        {
            try
            {
                if (!IsOpen) Open();
                if (!IsOpen) return;
                CloseFilterPanel();
                if (_staffMode) SetMode(0);   // before the detail: SetMode closes it
                if (p != null) { ShowDetail(p); return; }
                SearchName(nameIfMissing, "player");
            }
            catch (Exception e) { Log.Err("open player in NFHub", e); }
        }

        public static void OpenOnStaff(StaffInfo s, string nameIfMissing)
        {
            try
            {
                if (!IsOpen) Open();
                if (!IsOpen) return;
                CloseFilterPanel();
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
