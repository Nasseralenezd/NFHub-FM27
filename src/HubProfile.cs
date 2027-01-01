using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;

namespace FM27CAPA
{
    /// NFHub's role numbers on FM's own player profile (0.9.10), where FM rates no roles and leaves the space under the
    /// pitch empty (it needs about 71% scouting knowledge, see HubRoles): the same blue list as in the player detail, for
    /// the position selected on FM's pitch.
    ///
    /// FM's card: VisualElement "main-frame" > the pitch "position-selector-pitch" (FMPitchIndicator elements named after
    /// the position; the selected one holds a "position--filled--selected"), the position's name, and an SIVisible with
    /// "roles-and-players-list-tables-frame" (tabs, role table, comparison list). Ours is added as the last child of
    /// main-frame and only shown while FM's part shows no text at all; nothing of FM's is changed.
    static partial class Hub
    {
        static readonly Dictionary<string, int> _pitchPos = new()
        {
            ["GK"] = 0, ["DL"] = 2, ["DC"] = 3, ["DCL"] = 3, ["DCR"] = 3, ["DR"] = 4, ["DMC"] = 5, ["DML"] = 5, ["DMR"] = 5,
            ["ML"] = 6, ["MC"] = 7, ["MCL"] = 7, ["MCR"] = 7, ["MR"] = 8, ["AML"] = 9, ["AMC"] = 10, ["AMCL"] = 10, ["AMCR"] = 10,
            ["AMR"] = 11, ["ST"] = 12, ["STL"] = 12, ["STR"] = 12, ["WBL"] = 13, ["WBR"] = 14,
        };

        static VisualElement _pp;                 // our panel
        static float _ppNext, _ppEmptySince;
        static string _ppKey = "";                // what it shows (player, position, phase, index version)
        static bool _ppIp = true;
        static int _ppLogs, _ppPlayer = -1;
        static IntPtr _ppMain;                    // the card it was last looked at in
        static Il2CppSystem.Action _ppIpAct, _ppOopAct;   // kept referenced for the process lifetime
        static Color ComputedFm => Th.Fm("#79C0FF");      // NFHub's blue numbers on FM's card: FM's blue on light paper

        /// From Plugin.Update: a few times per second (main thread, outside FM's callbacks).
        public static void ProfileTick()
        {
            if (!Plugin.RoleNumbersInProfile.Value) return;
            float now = Time.realtimeSinceStartup;
            if (now < _ppNext) return;
            _ppNext = now + 0.25f;
            try { ProfileStep(now); }
            catch (Exception e) { Log.ErrOnce("profile roles", e); }
        }

        static void ProfileStep(float now)
        {
            var main = IsOpen ? null : RoleCard();
            var info = main is null ? null : ProfilePlayer();
            if (info == null) { HideProfileRoles(); _ppPlayer = -1; return; }
            // another player or a new card: give FM's own list a moment to appear, and ask for the manager's team again
            // (the manager may have changed jobs)
            if (_ppPlayer != info.Index || _ppMain != main.Pointer)
            {
                _ppPlayer = info.Index;
                _ppMain = main.Pointer;
                _ppEmptySince = now;
                ForgetTeam();
            }
            if (FmShowsRoles(main)) { HideProfileRoles(); _ppEmptySince = now; return; }
            TeamTick(now, info);
            if (_teamStep != 3)
            {
                HideProfileRoles();
                // a few frames: the answers come one after the other. 1.0.1 (S32): every frame only while FM can be asked, and
                // for 5 s at most (TeamTick can return before its own time-out: step 9 then never comes)
                if (_teamStep != 9 && Game.CanMakeReferences && now - _ppEmptySince < 5f) _ppNext = now;
                return;
            }
            if (now - _ppEmptySince < 0.7f) { HideProfileRoles(); return; }

            int pos = SelectedPosition(main);
            if (pos < 0) pos = BestPosition(info.Rec);
            string key = $"{info.Index}/{pos}/{_ppIp}/{MemReader.IndexVersion}/{Game.TeamIdOf(_teamTv)}/{OwnVersion}/{GameDate.FromFm}";   // FromFm: another build waits for FM's date   // OwnVersion: the check against FM's own numbers changed (0.10.19)
            bool attached = Ui.Attached(_pp) && Ui.Same(_pp.parent, main);
            if (attached && key == _ppKey)
            {
                if (_pp.childCount > 0) _pp.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.Flex);
                return;
            }
            if (!RoleModelOk()) { HideProfileRoles(); return; }
            var rates = RateBoth(info, pos, out _, out string why);
            if (rates == null && _ppLogs++ < 10) Log.W("profile roles: no numbers - " + why);
            if (!attached)
            {
                try { _pp?.RemoveFromHierarchy(); } catch { }
                _pp = new VisualElement { name = "capa-profile-roles" };
                Ui.Column(_pp);
                Ui.Margin(_pp, 0f, 10f, 0f, 0f);
                _pp.style.flexShrink = new StyleFloat(0f);
                main.Add(_pp);
            }
            _ppKey = key;
            _pp.Clear();
            if (rates == null || (rates[0].Count == 0 && rates[1].Count == 0)) { HideProfileRoles(); return; }
            if (!ShowOwnNumbers) { HideProfileRoles(); if (_ppLogs++ < 10) Log.W($"profile roles: FM shows none for {info.Name} - NFHub's own numbers not shown yet ({OwnWaitText()})"); return; }   // 0.10.19
            _pp.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.Flex);
            FillProfileRoles(rates);
            if (_ppLogs++ < 10)
                Log.W($"profile roles: FM shows none for {info.Name} - {MemReader.PosNames[pos]}: in {string.Join(" ", rates[0].Select(x => x.Number))}, out {string.Join(" ", rates[1].Select(x => x.Number))}");
        }

        static void HideProfileRoles()
        {
            if (Ui.Attached(_pp)) _pp.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
        }

        /// FM's position card (main-frame) on the visible profile, or null.
        static VisualElement RoleCard()
        {
            var root = Ui.MainRoot();
            var panel = root is null ? null : ProfileBadge.FindPanel(root);
            var e = panel is null ? null : Ui.Q(panel, "position-selector-pitch", null);
            for (int i = 0; i < 8 && !(e is null); i++)
            {
                e = e.hierarchy.parent;
                if (!(e is null) && e.name == "main-frame") return e;
            }
            return null;
        }

        /// The player on FM's profile as NFHub's index knows him.
        static PlayerInfo ProfilePlayer()
        {
            var pd = ProfileBadge.Current;
            if (pd == null || pd.Index < 0 || pd.Uid <= 0) return null;
            var p = MemReader.ByIndex(pd.Index);
            return p != null && p.Uid == pd.Uid ? p : null;
        }

        /// FM's part in its large, standard and small card.
        static readonly string[] RoleFrames = { "roles-and-players-list-tables-frame", "roles-and-player-list-tables-frame", "roles-list-tables-frame" };

        /// FM's own part under the pitch shows something (roles, a hint, the comparison list).
        static bool FmShowsRoles(VisualElement main)
        {
            VisualElement frame = null;
            foreach (var name in RoleFrames) frame ??= Ui.Q(main, name, null);
            if (frame is null) return false;   // the large card builds it only when FM has roles to show
            var all = UQueryExtensions.Query(frame).ToList();
            for (int i = 0; i < all.Count; i++)
            {
                var te = all[i].TryCast<TextElement>();
                if (te is null || string.IsNullOrWhiteSpace(te.text) || !te.visible) continue;
                var b = te.worldBound;
                if (b.width > 1f && b.height > 1f) return true;
            }
            return false;
        }

        /// The position selected on FM's pitch (MemReader.PosNames index), or -1.
        static int SelectedPosition(VisualElement main)
        {
            var e = Ui.Q(main, null, "position--filled--selected");
            for (int i = 0; i < 6 && !(e is null); i++)
            {
                if (!string.IsNullOrEmpty(e.name) && _pitchPos.TryGetValue(e.name, out int pos)) return pos;
                e = e.hierarchy.parent;
            }
            return -1;
        }

        static void FillProfileRoles(List<RoleModel.Rating>[] rates)
        {
            var tabs = new VisualElement();
            Ui.Row(tabs);
            tabs.style.justifyContent = new StyleEnum<Justify>(Justify.Center);
            _ppIpAct ??= (Action)(() => PickPhase(true));
            _ppOopAct ??= (Action)(() => PickPhase(false));
            tabs.Add(PhaseTab("IN POSSESSION", _ppIp, _ppIpAct));
            tabs.Add(PhaseTab("OUT OF POSSESSION", !_ppIp, _ppOopAct));
            _pp.Add(tabs);
            var note = Ui.Text("NFHub's numbers (FM shows none: it needs about 71% knowledge)", 11f, ComputedFm);
            note.style.unityTextAlign = new StyleEnum<TextAnchor>(TextAnchor.MiddleCenter);
            Ui.Margin(note, 0f, 6f, 0f, 6f);
            _pp.Add(note);
            foreach (var r in rates[_ppIp ? 0 : 1])
            {
                var line = new VisualElement();
                Ui.Row(line);
                line.style.height = new StyleLength(27f);
                for (int i = 0; i < 5; i++) line.Add(Star(r.Number - 10 - i * 2, r.Number - 10 - i * 2, ComputedFm, Th.Fm("#FFFFFF", 0.10f)));
                var name = Ui.Text(RoleName(_ppIp, r), 14f, Th.Fm("#E6EDF3"));   // FM's screen: 0.9.22 colours, darker on light paper (not NFHub's look)
                name.style.flexGrow = new StyleFloat(1f);
                Ui.Margin(name, 10f, 0f, 0f, 0f);
                line.Add(name);
                var num = Ui.Text(r.Number.ToString(), 14f, ComputedFm, true);
                Ui.Margin(num, 8f, 0f, 14f, 0f);
                line.Add(num);
                _pp.Add(line);
            }
        }

        static Button PhaseTab(string text, bool on, Il2CppSystem.Action act)
        {
            var b = new Button { text = text };
            b.add_clicked(act);
            Ui.Box(b, on ? Th.Fm("#79C0FF", 0.22f) : Color.clear, 3f);
            b.style.color = new StyleColor(on ? Th.Fm("#E6EDF3") : Th.Fm("#8B949E"));
            b.style.fontSize = new StyleLength(12f);
            Ui.Pad(b, 8f, 3f);
            Ui.Margin(b, 0f, 0f, 6f, 0f);
            return b;
        }

        /// A click on one of our tabs (a UI event: outside FM's callbacks).
        static void PickPhase(bool ip)
        {
            _ppIp = ip;
            _ppNext = 0f;   // redrawn on the next frame, not inside the click
        }
    }
}
