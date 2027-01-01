using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace FM27CAPA
{
    /// MEN / WOMEN / ALL (0.10.8; the user: "search only male or female not both in same"). FM27's database holds
    /// women's football too; the person's gender is a bit in memory (MemReader.OffFemale), read with the list. One
    /// choice for the player and staff searches (config HubGender, Men by default), not per mode: the CLUB tab shows
    /// one club, whose people are all of one kind, so it has no switch; nor has LIST (1.0.1: who is on it is the user's
    /// pick, men and women). The league / club tree in the filters follows
    /// it (a club or league counts as women's when most of its players are women).
    static partial class Hub
    {
        static int _gender = -1;   // 0 all, 1 men, 2 women (-1: not read from the config yet)
        static Button _gMen, _gWomen, _gAll;
        static VisualElement _genderBox;

        static int Gender
        {
            get
            {
                if (_gender == NewTabWaits) return 1;   // 0.10.20: a new tab before the list was read (Hub.Tick decides)
                if (_gender < 0) _gender = ParseGender(Plugin.HubGender?.Value);
                return _gender;
            }
        }

        static int ParseGender(string s) =>
            string.Equals(s, "Women", StringComparison.OrdinalIgnoreCase) ? 2
            : string.Equals(s, "All", StringComparison.OrdinalIgnoreCase) ? 0 : 1;

        static string GenderName(int g) => g == 2 ? "Women" : g == 0 ? "All" : "Men";

        /// Does a person (or a club / league) of this gender belong in the shown search?
        static bool GenderOk(bool female) => Gender == 0 || female == (Gender == 2);

        /// The three tabs, for the top bar (after PLAYERS / STAFF / CLUB).
        static VisualElement BuildGenderTabs()
        {
            _genderBox = new VisualElement();
            Ui.Row(_genderBox);
            Ui.Margin(_genderBox, 14f, 0f, 0f, 0f);
            _gMen = Btn("MEN", () => SetGender(1), -1f, 12f);
            _gWomen = Btn("WOMEN", () => SetGender(2), -1f, 12f);
            _gAll = Btn("ALL", () => SetGender(0), -1f, 12f);
            _genderBox.Add(_gMen);
            _genderBox.Add(_gWomen);
            _genderBox.Add(_gAll);
            _refreshers.Add(PaintGender);
            return _genderBox;
        }

        static void PaintGender()
        {
            if (_genderBox is null) return;
            _genderBox.style.display = new StyleEnum<DisplayStyle>(OneClub || _listMode ? DisplayStyle.None : DisplayStyle.Flex);
            void Paint(Button b, bool on) { if (b is null) return; if (Th.Skin) Th.Tab(b, on); else PaintChip(b, on); }
            int g = Gender;
            Paint(_gMen, g == 1);
            Paint(_gWomen, g == 2);
            Paint(_gAll, g == 0);
        }

        static void SetGender(int g)
        {
            if (g == Gender && _gender != NewTabWaits) return;   // (a waiting new tab: the user's MEN click decides it)
            string was = HeadSig();   // 1.0.1 (M3)
            _gender = g;
            try { Plugin.HubGender.Value = GenderName(g); } catch (Exception e) { Log.ErrOnce("NFHub gender setting", e); }
            Log.W($"NFHub gender: {GenderName(g)}" + (MemReader.Clubs == null ? "" : $" (list read from memory: {GenderCounts()})"));
            _page = 0;
            RefreshTree();   // women's leagues and clubs only with WOMEN, men's only with MEN
            _logQuery = "gender " + GenderName(g);
            FiltersChanged("gender");
            HeadChanged(was, "gender");
        }

        static string GenderCounts()
        {
            int wp = 0, mp = 0, ws = 0, ms = 0;
            var all = MemReader.All;
            if (all != null) foreach (var p in all) { if (p.Female) wp++; else mp++; }
            var staff = MemReader.Staff;
            if (staff != null) foreach (var s in staff) { if (s.Female) ws++; else ms++; }
            return $"{wp:N0} women / {mp:N0} men players, {ws:N0} women / {ms:N0} men staff";
        }

        // ------------------------------------------------------------ check against FM

        static readonly HashSet<int> _genderChecked = new();
        static int _genderChecks, _genderAgree, _genderLogs;

        /// FM's IsPersonFemale for the open player / staff member against the bit read from memory: logged once per
        /// person, with a tally. Inside FM's callback: logging only, no exceptions.
        static void NoteGenderCheck(string who, int index, bool mem, string raw)
        {
            try
            {
                string t = (raw ?? "").Trim();
                bool isTrue = t.Equals("True", StringComparison.OrdinalIgnoreCase) || t == "1";
                bool isFalse = t.Equals("False", StringComparison.OrdinalIgnoreCase) || t == "0";
                if (!(isTrue || isFalse) || !_genderChecked.Add(index)) return;
                _genderChecks++;
                if (isTrue == mem) _genderAgree++;
                else if (_genderLogs++ < 20) Log.W($"NFHub gender check: {who}: FM says {(isTrue ? "woman" : "man")}, memory {(mem ? "woman" : "man")}");
                if (_genderChecks <= 3 || _genderChecks % 10 == 0)
                    Log.W($"NFHub gender check: {_genderAgree} of {_genderChecks} agree with FM (last: {who}, {(isTrue ? "woman" : "man")})");
            }
            catch (Exception e) { Log.ErrOnce("NFHub gender check", e); }
        }
    }
}
