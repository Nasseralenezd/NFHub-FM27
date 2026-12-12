using System;
using System.Collections.Generic;
using System.Text;
using Il2CppInterop.Runtime;
using SI.Bindable;
using SI.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace FM27CAPA
{
    /// 0.10.23 FM's own face. When the face pack has no photo of a person, the NFHub player / staff page shows the picture
    /// FM itself shows on the person's profile: for a newgen the face FM renders from his looks (FM.UI.NewGenPortraitManager
    /// draws it from the person's NewgenAppearanceDescription and caches the texture), for others whatever FM shows.
    ///
    /// NFHub doesn't build that picture. It clones FM's own PersonPicture template (the VisualTreeAsset of any
    /// TemplateContainer #PersonPicture on FM's screens, found once per launch; 0.10.24: or, when the FM screen behind NFHub
    /// shows no person picture, the loaded UI file of that name) under an SI.Bindable.BindingRoot. The root's
    /// scope node holds "Person" = the person's reference (Game.MakeValueScope), the way a parent's BindingVariables holds it
    /// on FM's screens: the template's nodes look the name up from themselves upwards. FM's binding setter
    /// (#newgen-portrait-source), its image element (#PersonImage, SI.UI.Image) and its portrait cache do the rest, and the
    /// image is released by FM when the clone unbinds. Read-only: the scope's value is set with set flags 0.
    ///
    /// The clone itself stays see-through (opacity 0): it only makes FM load the picture. First run (12 Dec): FM's switch
    /// elements in a clone keep ALL their cases (a manager-portrait case, the newgen case, a disabled-image case, each with
    /// its own #PersonImage) where FM's own screens hold only the chosen one, so the first #PersonImage found was an unused
    /// one. So every SI.UI.Image in the clone is watched, and the first that FM fills (its image, its render texture, or a
    /// sprite) is shown in NFHub's own image element (Shot) over the initials; the clone's other cases are hidden and the
    /// path to that image fills the frame, so FM draws it at the frame's size. The picture shows only once the page's own
    /// name check has confirmed that the reference is this person (_dNameOk / _sNameOk); references turned off (a name
    /// mismatch) drop it. An NFHub cover over the clone takes the clicks. Unbinding and releasing happen in the tick
    /// (FaceDropsTick), never inside one of FM's callbacks; a page that hides for 1.5 s lets go of its picture. NFHub's Shot
    /// lets go of FM's texture at once whenever the picture goes (FM releases it when the clone unbinds).
    static partial class Hub
    {
        sealed class FmFace
        {
            public string Tag;                    // "player" / "staff" (logs)
            public VisualElement Box;             // the photo frame
            public Label Initials, Note;
            public int Index = -1, Uid;
            public string Name, NoteText;         // NoteText: the face pack's word under the initials, put back when FM's picture goes
            public Func<bool> NameOk;             // the page's name check passed (the reference is this person)
            public bool Want;                     // the page wants FM's picture of Index (the face pack had none)
            public BindingRoot Root;
            public Bindings.Key Scope;
            public Image Shot;                    // NFHub's own image element showing FM's picture (in the photo frame)
            public SI.UI.Image Src;               // FM's image element in the clone whose picture is shown (null until one has one)
            public IntPtr ShotPtr;                // the texture / sprite now in Shot (FM swaps it when it redraws at a new size)
            public float WantSince, HiddenSince = -1f, NextTry, BoundAt, NextScan;
            public bool Shown, ReportedMiss, ReportedNoRef, LoggedShown, Diag4;
            public int DiagNo;                    // the how-many-th picture this launch (diagnostics for the first three)
        }

        static readonly FmFace _faceP = new FmFace { Tag = "player", NameOk = () => _dNameOk },
                               _faceS = new FmFace { Tag = "staff", NameOk = () => _sNameOk };
        static readonly List<(BindingRoot root, Bindings.Key scope)> _faceDrops = new();
        static VisualTreeAsset _faceTpl;
        static float _faceTplNextScan;
        static int _faceTplScans, _faceLogs, _faceRoutineLogs, _faceBuilt;
        const float FaceGiveUp = 30f, FaceMissLog = 12f, FaceHideDrop = 1.5f;

        static void FaceLog(string s) { if (_faceLogs++ < 40) Log.W("FM face: " + s); }
        static void FaceRoutineLog(string s) { if (_faceRoutineLogs++ < 8) Log.W("FM face: " + s); }   // bound / shown: the first few only

        /// The page shows a person the face pack has no photo of: ask for FM's picture of him (built in the tick).
        static void WantFmFace(FmFace f, VisualElement box, Label initials, Label note, int index, int uid, string name)
        {
            if (f is null) return;
            // no references (not ready, or turned off after a name mismatch): no picture; the page is drawn again when
            // they turn on (DetailTick / StaffDetailTick) and asks again then
            if (!Plugin.FmFaces.Value || box is null || index < 0 || !Game.CanMakeReferences) { DropFmFace(f); return; }
            f.NoteText = note?.text ?? "";
            if (f.Want && f.Index == index && Ui.Same(f.Box, box))
            {
                ApplyFaceShown(f);   // the same person's page drawn again: keep FM's picture (and the initials hidden)
                return;
            }
            DropFmFace(f);
            f.Box = box; f.Initials = initials; f.Note = note;
            f.Index = index; f.Uid = uid; f.Name = name;
            f.Want = true; f.WantSince = Time.realtimeSinceStartup; f.NextTry = 0f;
            f.Shown = f.ReportedMiss = f.ReportedNoRef = f.LoggedShown = false;
            f.HiddenSince = -1f;
        }

        /// Let go of FM's picture on this frame (another person, a pack photo, the page closed). The clone is hidden now
        /// and unbound in the next tick.
        static void DropFmFace(FmFace f)
        {
            if (f is null) return;
            if (!(f.Root is null))
            {
                try { f.Root.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None); } catch { }
                _faceDrops.Add((f.Root, f.Scope));
            }
            else if (f.Scope.m_key != 0) _faceDrops.Add((null, f.Scope));
            ClearShot(f, true);   // NFHub's element lets go of FM's texture now and leaves the frame (FM releases it when the clone unbinds)
            f.Root = null; f.Scope = default; f.Src = null;
            f.Want = false; f.Index = -1; f.Shown = false; f.HiddenSince = -1f;
        }

        /// Every frame, open or not: unbind and remove the clones let go of, release their scopes.
        static void FaceDropsTick()
        {
            if (_faceDrops.Count == 0) return;
            foreach (var (root, scope) in _faceDrops)
            {
                if (!(root is null))
                {
                    try { root.Unbind(false); } catch (Exception e) { Log.ErrOnce("FmFace unbind", e); }
                    try { root.RemoveFromHierarchy(); } catch { }
                }
                if (scope.m_key != 0) Game.Release(scope);
            }
            _faceDrops.Clear();
        }

        static void FaceTick(float now)
        {
            FaceTick(_faceP, now);
            FaceTick(_faceS, now);
        }

        static void FaceTick(FmFace f, float now)
        {
            if (!f.Want) return;
            if (!Game.CanMakeReferences)
            {
                // turned off since (a name mismatch on this or another page): the reference can't be trusted
                bool wasShown = f.Shown;
                f.Shown = false;
                ApplyFaceShown(f);   // initials and note back
                DropFmFace(f);
                if (wasShown) FaceLog($"{f.Tag} page: {f.Name}: person references turned off - FM's picture taken down");
                return;
            }
            if (!FaceBoxShown(f.Box))
            {
                // another tab, back to the list, the other kind of page: FM's picture goes after a moment
                if (f.HiddenSince < 0f) f.HiddenSince = now;
                else if (now - f.HiddenSince > FaceHideDrop)
                {
                    f.Shown = false;
                    ApplyFaceShown(f);   // initials and note back in the frame, in case it shows again without a redraw
                    DropFmFace(f);
                }
                return;
            }
            f.HiddenSince = -1f;

            if (f.Root is null)
            {
                if (now < f.NextTry) return;
                f.NextTry = now + 2f;
                if (now - f.WantSince > FaceGiveUp)
                {
                    FaceLog($"{f.Tag} page: {f.Name} (index {f.Index}): no picture of FM's to show after {FaceGiveUp:0} s " +
                            (_faceTpl == null ? $"(FM's picture template not found in {_faceTplScans} looks)" : "(no person reference)") +
                            " - initials stay");
                    f.Want = false;
                    return;
                }
                if (!FindFaceTemplate(now)) return;
                var pv = Game.MakePersonValue(f.Index);
                if (pv is null)
                {
                    if (!f.ReportedNoRef) { f.ReportedNoRef = true; FaceLog($"{f.Tag} page: {f.Name} (index {f.Index}): no person reference yet - asked again"); }
                    return;
                }
                BuildFace(f, pv, now);
                return;
            }

            // which of the clone's image elements has FM's picture (each case of FM's switches has its own)
            if (f.Src is null && now >= f.NextScan)
            {
                f.NextScan = now + 0.25f;
                var src = PickFilledImage(f.Root);
                if (!(src is null)) { f.Src = src; FitFaceCase(f); }
            }
            Texture tex = null; Sprite spr = null;
            // and FM confirmed the reference is this person; once shown it stays while the page is redrawn for the
            // same person (the name check starts over then; a mismatch turns references off, handled above)
            bool has = PictureOf(f.Src, out tex, out spr) && (f.Shown || SafeOk(f));
            if (has)
            {
                SetShot(f, tex, spr);   // also when FM swaps the texture (redrawn at the frame's size)
                if (!f.Shown)
                {
                    f.Shown = true;
                    ApplyFaceShown(f);
                    if (!f.LoggedShown)
                    {
                        f.LoggedShown = true;
                        FaceRoutineLog($"{f.Tag} page: {f.Name} (index {f.Index}, unique id {f.Uid}): FM's picture shown after {now - f.WantSince:0.0} s " +
                                       $"(from {DescribeImage(f.Src, f.Root)}; NFHub's frame shows it at {ShotSize(f)})");
                    }
                }
            }
            else if (f.Shown)
            {
                f.Shown = false;   // FM cleared it (a new date's regeneration...): initials back until it returns
                ClearShot(f);
                ApplyFaceShown(f);
            }
            if (f.DiagNo <= 3 && !f.Diag4 && now - f.BoundAt > 4f)
            {
                f.Diag4 = true;
                LogFmOwnFace();
                FaceLog($"{f.Tag} page: {f.Name} (picture {f.DiagNo}) 4 s after binding - {(f.Shown ? "shown" : "not shown")}; page name check {(SafeOk(f) ? "passed" : "not passed yet")}; " +
                        $"images: {DescribeImages(f.Root)}; switches: {DescribeSwitches(f.Root)}");
            }
            if (!f.Shown && !f.ReportedMiss && now - f.WantSince > FaceMissLog)
            {
                f.ReportedMiss = true;
                FaceLog($"{f.Tag} page: {f.Name} (index {f.Index}): FM's picture not in after {FaceMissLog:0} s " +
                        $"(page name check {(SafeOk(f) ? "passed" : "not passed yet")}); images: {DescribeImages(f.Root)}; " +
                        $"bindings under the scope: {FaceScopeOutline(f.Scope)}");
            }
        }

        static bool SafeOk(FmFace f) { try { return f.NameOk?.Invoke() ?? false; } catch { return false; } }

        /// Initials and the "not in your facepack" note give way to FM's picture once it is in; back when it isn't.
        static void ApplyFaceShown(FmFace f)
        {
            try
            {
                if (!(f.Shot is null)) f.Shot.style.display = new StyleEnum<DisplayStyle>(f.Shown ? DisplayStyle.Flex : DisplayStyle.None);
                if (!(f.Initials is null)) f.Initials.text = f.Shown ? "" : Initials(f.Name);
                if (!(f.Note is null)) f.Note.text = f.Shown ? "" : (f.NoteText ?? "");
            }
            catch (Exception e) { Log.ErrOnce("FmFace show", e); }
        }

        static void BuildFace(FmFace f, TypedValue person, float now)
        {
            var scope = Game.MakeValueScope("NFHubFace-", "Person", person);
            if (scope.m_key == 0) { FaceLog($"{f.Tag} page: {f.Name}: no binding scope - picture skipped"); f.Want = false; return; }
            BindingRoot root = null;
            try
            {
                root = new BindingRoot();
                root.name = "nfhub-fm-face";
                root.pickingMode = PickingMode.Ignore;
                Ui.Absolute(root, 0f, 0f, 0f, 0f);
                root.style.opacity = new StyleFloat(0f);   // always see-through: FM's picture is shown in NFHub's Shot
                var clone = _faceTpl.Instantiate();
                Ui.Absolute(clone, 0f, 0f, 0f, 0f);
                root.Add(clone);
                IgnorePicking(clone, 0);   // no FM clicks or menus from the page's photo...
                var cover = new VisualElement { name = "nfhub-fm-face-cover" };   // ...also from parts FM clones in later:
                Ui.Absolute(cover, 0f, 0f, 0f, 0f);                               // NFHub's cover on top takes the pointer
                root.Add(cover);
                int at = Math.Min(1, f.Box.childCount);   // over the initials, under NFHub's pack photo and the note
                f.Box.Insert(at, root);
                ClearShot(f, true);
                var shot = new Image { name = "nfhub-fm-face-shot", scaleMode = ScaleMode.ScaleToFit, pickingMode = PickingMode.Ignore };
                Ui.Absolute(shot, 0f, 0f, 0f, 0f);
                shot.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
                f.Box.Insert(Math.Min(at + 1, f.Box.childCount), shot);
                f.Shot = shot; f.ShotPtr = IntPtr.Zero;
                root.Bind(ref scope);
                f.Root = root; f.Scope = scope; f.Src = null; f.NextScan = 0f;
                f.BoundAt = now; f.Diag4 = false; f.DiagNo = ++_faceBuilt;
                FaceRoutineLog($"{f.Tag} page: {f.Name} (index {f.Index}, unique id {f.Uid}): FM's picture template bound " +
                        $"{now - f.WantSince:0.0} s after the page asked (children ready {SafeReady(root)})");
            }
            catch (Exception e)
            {
                Log.ErrOnce("FmFace build", e);
                ClearShot(f, true);
                try { root?.Unbind(false); } catch { }   // the tick: not inside one of FM's callbacks
                try { root?.RemoveFromHierarchy(); } catch { }
                Game.Release(scope);
                f.Want = false;
            }
        }

        static string SafeReady(BindingRoot r) { try { return r.ChildrenReady ? "yes" : "no"; } catch { return "?"; } }

        static void IgnorePicking(VisualElement e, int depth)
        {
            if (e is null || depth > 40) return;
            try { e.pickingMode = PickingMode.Ignore; } catch { }
            int n = 0;
            try { n = e.hierarchy.childCount; } catch { }
            for (int i = 0; i < n; i++)
            {
                VisualElement c = null;
                try { c = e.hierarchy.ElementAt(i); } catch { }
                IgnorePicking(c, depth + 1);
            }
        }

        /// The case FM filled gets the whole frame: every other case on the way up is hidden, and the containers above its
        /// #PersonRatioFitter fill the frame (the fitter and the image keep FM's own layout), so FM redraws the picture at
        /// the frame's size (SI.UI.Image resamples on a layout change); NFHub's Shot follows the new texture.
        static void FitFaceCase(FmFace f)
        {
            try
            {
                VisualElement child = f.Src;
                for (var e = child?.parent; !(e is null) && !Ui.Same(e, f.Root); child = e, e = e.parent)
                {
                    int n = e.hierarchy.childCount;
                    for (int i = 0; i < n; i++)
                    {
                        var c = e.hierarchy.ElementAt(i);
                        if (!Ui.Same(c, child)) c.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
                    }
                    if (!Ui.Same(e, f.Src.parent))   // above the fitter
                    {
                        e.style.width = new StyleLength(new Length(100f, LengthUnit.Percent));
                        e.style.height = new StyleLength(new Length(100f, LengthUnit.Percent));
                        e.style.flexGrow = new StyleFloat(1f);
                    }
                }
            }
            catch (Exception e) { Log.ErrOnce("FmFace fit", e); }
        }

        /// NFHub's Shot shows FM's texture (or sprite); set again only when FM swapped it.
        static void SetShot(FmFace f, Texture tex, Sprite spr)
        {
            if (f.Shot is null) return;
            try
            {
                IntPtr p = !(tex is null) ? tex.Pointer : (!(spr is null) ? spr.Pointer : IntPtr.Zero);
                if (p == f.ShotPtr) return;
                f.ShotPtr = p;
                if (!(tex is null)) { f.Shot.sprite = null; f.Shot.image = tex; }
                else { f.Shot.image = null; f.Shot.sprite = spr; }
            }
            catch (Exception e) { Log.ErrOnce("FmFace shot", e); }
        }

        /// Shot lets go of FM's texture (hidden; removed from the frame when the picture goes for good).
        static void ClearShot(FmFace f, bool remove = false)
        {
            if (f?.Shot is null) return;
            try
            {
                f.Shot.image = null;
                f.Shot.sprite = null;
                f.Shot.style.display = new StyleEnum<DisplayStyle>(DisplayStyle.None);
                if (remove) f.Shot.RemoveFromHierarchy();
            }
            catch { }
            if (remove) f.Shot = null;
            f.ShotPtr = IntPtr.Zero;
        }

        static bool _faceRefLogged;

        /// Once per launch, for the log: one of FM's own filled newgen pictures on its screens (outside NFHub), to compare
        /// with the clone's (which field holds the picture, its id, its size).
        static void LogFmOwnFace()
        {
            if (_faceRefLogged) return;
            _faceRefLogged = true;
            var main = Ui.MainRoot();
            if (main is null) return;
            var q = new Queue<VisualElement>();
            q.Enqueue(main);
            int seen = 0, images = 0;
            SI.UI.Image hit = null, firstNewgen = null;
            while (q.Count > 0 && seen++ < 60000)
            {
                var e = q.Dequeue();
                if (e is null) continue;
                try
                {
                    if (!(_root is null) && Ui.Same(e, _root)) continue;
                    if (e.name == "PersonImage")
                    {
                        var img = e.TryCast<SI.UI.Image>();
                        if (!(img is null) && HasAncestor(img, null, "newgen-portrait-source"))
                        {
                            images++;
                            if (firstNewgen is null) firstNewgen = img;
                            if (PictureOf(img, out _, out _)) { hit = img; break; }
                        }
                    }
                    int n = e.hierarchy.childCount;
                    for (int i = 0; i < n; i++) q.Enqueue(e.hierarchy.ElementAt(i));
                }
                catch { }
            }
            FaceLog(hit is null
                ? $"FM's own screens: {images} newgen picture element(s), none filled ({(firstNewgen is null ? "none to show" : DescribeImage(firstNewgen, null))})"
                : $"FM's own screens: a filled newgen picture for comparison: {DescribeImage(hit, null)}");
        }

        static bool FaceBoxShown(VisualElement box)
        {
            if (box is null) return false;
            try
            {
                if (box.panel is null) return false;
                for (var e = box; !(e is null); e = e.parent)
                    if (e.resolvedStyle.display == DisplayStyle.None) return false;
                return true;
            }
            catch { return false; }
        }

        /// Every FM image element in the clone (BFS, at most 16).
        static List<SI.UI.Image> FaceImages(VisualElement root)
        {
            var list = new List<SI.UI.Image>();
            if (root is null) return list;
            var q = new Queue<VisualElement>();
            q.Enqueue(root);
            int seen = 0;
            while (q.Count > 0 && seen++ < 600 && list.Count < 16)
            {
                var e = q.Dequeue();
                if (e is null) continue;
                try
                {
                    var img = e.TryCast<SI.UI.Image>();
                    if (!(img is null)) list.Add(img);
                    int n = e.hierarchy.childCount;
                    for (int i = 0; i < n; i++) q.Enqueue(e.hierarchy.ElementAt(i));
                }
                catch { }
            }
            return list;
        }

        /// The clone's image element FM filled; one in the newgen case (#newgen-portrait-source) first.
        static SI.UI.Image PickFilledImage(VisualElement root)
        {
            SI.UI.Image any = null;
            foreach (var img in FaceImages(root))
            {
                if (!PictureOf(img, out _, out _)) continue;
                if (HasAncestor(img, root, "newgen-portrait-source")) return img;
                if (any is null) any = img;
            }
            return any;
        }

        static bool HasAncestor(VisualElement e, VisualElement stop, string name)
        {
            try
            {
                int guard = 0;
                for (var a = e?.parent; !(a is null) && guard++ < 80 && (stop is null || !Ui.Same(a, stop)); a = a.parent)
                    if (a.name == name) return true;
            }
            catch { }
            return false;
        }

        /// FM's picture in one of its image elements: the image it draws (a texture, also a loaded render texture) or a
        /// sprite. Unity's own null test (a destroyed texture counts as none). (SI.UI.Image.RenderTexture is the addressable
        /// reference FM loads a render texture from, not the texture.)
        static bool PictureOf(SI.UI.Image img, out Texture tex, out Sprite spr)
        {
            tex = null; spr = null;
            if (img is null) return false;
            try { var t = img.image; if (t != null) tex = t; } catch { }
            if (tex is null) try { var s = img.sprite; if (s != null) spr = s; } catch { }
            return !(tex is null) || !(spr is null);
        }

        static string ShotSize(FmFace f)
        {
            try { var r = f.Shot.layout; return $"{r.width:0}x{r.height:0}"; } catch { return "?"; }
        }

        static string TexText(Texture t)
        {
            try { return t != null ? $"{t.GetIl2CppType().Name} {t.width}x{t.height}" : "-"; } catch { return "?"; }
        }

        /// One image element for the log: where it sits (names up to the clone), its size, display, FM's image id and
        /// what it holds.
        static string DescribeImage(SI.UI.Image img, VisualElement root)
        {
            if (img is null) return "(none)";
            var sb = new StringBuilder();
            try
            {
                var path = new List<string>();
                for (var a = img.parent; !(a is null) && (root is null || !Ui.Same(a, root)) && path.Count < 6; a = a.parent)
                {
                    string n = "";
                    try { n = a.name; } catch { }
                    if (string.IsNullOrEmpty(n)) try { n = a.GetIl2CppType().Name; } catch { n = "?"; }
                    path.Add(n);
                }
                path.Reverse();
                sb.Append(string.Join(">", path)).Append(">#").Append(img.name);
                try { var r = img.layout; sb.Append($" {r.width:0}x{r.height:0}"); } catch { }
                try { if (img.resolvedStyle.display == DisplayStyle.None) sb.Append(" hidden"); } catch { }
                string id = "";
                try { id = img.m_imageAddressableID ?? ""; } catch { id = "?"; }
                sb.Append(" id='").Append(id).Append('\'');
                try { sb.Append(" image=").Append(TexText(img.image)); } catch { }
                try { var r = img.m_renderTexture; sb.Append(" rtref=").Append(r == null ? "-" : (r.AssetGUID ?? "?")); } catch { }
                try { sb.Append(" created=").Append(TexText(img.m_createdTexture)); } catch { }
                try { sb.Append(" retained=").Append(TexText(img.m_retainedTexture)); } catch { }
                try { var r = img.m_staticImage; sb.Append(" staticref=").Append(r == null ? "-" : (r.AssetGUID ?? "?")); } catch { }
                try { sb.Append(" loading=").Append(img.m_imageLoadingHandle.IsValid ? "yes" : "no"); } catch { }
                try { var s = img.sprite; sb.Append(" sprite=").Append(s != null ? s.name : "-"); } catch { }
                try { var si = img.TryCast<SIImage>(); if (!(si is null)) sb.Append(" kind=").Append(si.ImageKind.ToString()); } catch { }
            }
            catch (Exception e) { sb.Append(" (" + e.GetType().Name + ")"); }
            return sb.ToString();
        }

        static string DescribeImages(VisualElement root)
        {
            var imgs = FaceImages(root);
            if (imgs.Count == 0) return "(no image elements)";
            var sb = new StringBuilder();
            for (int i = 0; i < imgs.Count && i < 6; i++) sb.Append(i == 0 ? "" : " | ").Append(DescribeImage(imgs[i], root));
            return sb.ToString();
        }

        /// FM's switch / visible elements in the clone: children now in it vs its cases, cloned count, visible mask.
        static string DescribeSwitches(VisualElement root)
        {
            var sb = new StringBuilder();
            var q = new Queue<VisualElement>();
            q.Enqueue(root);
            int seen = 0, n = 0;
            while (q.Count > 0 && seen++ < 600 && n < 8)
            {
                var e = q.Dequeue();
                if (e is null) continue;
                try
                {
                    var c = e.TryCast<ConditionalVisualElement>();
                    if (!(c is null))
                    {
                        n++;
                        string nm = "";
                        try { nm = e.name; } catch { }
                        if (string.IsNullOrEmpty(nm)) try { nm = e.GetIl2CppType().Name; } catch { }
                        sb.Append(n == 1 ? "" : " | ").Append(nm);
                        try { sb.Append(" children=").Append(e.hierarchy.childCount); } catch { }
                        try { sb.Append(" cases=").Append(c.TotalChildCount); } catch { }
                        try { sb.Append(" cloned=").Append(c.m_numCloned); } catch { }
                        try { sb.Append(" always=").Append(c.AlwaysInstantiate); } catch { }
                        try { var sw = e.TryCast<SI.UI.SwitchElement>(); if (!(sw is null)) sb.Append(" mask=").Append(sw.VisibilityMask.ToString()).Append(" type=").Append(sw.VisibilityType.ToString()); } catch { }
                    }
                    int k = e.hierarchy.childCount;
                    for (int i = 0; i < k; i++) q.Enqueue(e.hierarchy.ElementAt(i));
                }
                catch { }
            }
            return n == 0 ? "(none)" : sb.ToString();
        }

        /// FM's PersonPicture template (once per launch; looked for every 3 s while a page waits): the first on the FM screen
        /// behind NFHub, else FM's loaded UI file of that name (0.10.24: the first face no longer needs a person picture on
        /// that screen).
        static bool FindFaceTemplate(float now)
        {
            if (_faceTpl != null) return true;
            if (now < _faceTplNextScan) return false;
            _faceTplNextScan = now + 3f;
            _faceTplScans++;
            var main = Ui.MainRoot();
            if (main is null) return false;
            var q = new Queue<VisualElement>();
            q.Enqueue(main);
            int seen = 0;
            TemplateContainer hit = null;
            while (q.Count > 0 && seen < 60000)
            {
                var e = q.Dequeue();
                seen++;
                if (e is null) continue;
                try
                {
                    if (!(_root is null) && Ui.Same(e, _root)) continue;   // NFHub's own tree (it holds the clones)
                    if (e.name == "PersonPicture")
                    {
                        var tc = e.TryCast<TemplateContainer>();
                        if (!(tc is null) && tc.templateSource != null) { hit = tc; break; }
                    }
                    int n = e.hierarchy.childCount;
                    for (int i = 0; i < n; i++) q.Enqueue(e.hierarchy.ElementAt(i));
                }
                catch { }
            }
            if (hit is null)
            {
                var mem = FaceTemplateInMemory(out string memWhy);
                if (!(mem is null))
                {
                    _faceTpl = mem;
                    FaceLog($"FM's picture template '{SafeName(mem)}' taken from FM's loaded UI files (look {_faceTplScans}; " +
                            $"the FM screen behind NFHub shows no person picture, {seen} elements; {memWhy})");
                    return true;
                }
                if (_faceTplScans <= 2 || _faceTplScans % 10 == 0)
                    FaceLog($"FM's picture template not found yet (look {_faceTplScans}: not on the FM screen behind NFHub, {seen} elements; " +
                            $"FM's loaded UI files: {memWhy})");
                return false;
            }
            _faceTpl = hit.templateSource;
            string cls = "";
            try { foreach (var c in new[] { "person_picture_120px", "person_picture_80px", "news-inner-item-size_120px" }) if (hit.ClassListContains(c)) cls += (cls.Length > 0 ? " " : "") + c; } catch { }
            FaceLog($"FM's picture template '{SafeName(_faceTpl)}' found (look {_faceTplScans}, {seen} elements; its screen gave it '{cls}')");
            // check, once per launch: the loaded-files search (used when the screen has no picture) finds this same template
            try
            {
                var mem = FaceTemplateInMemory(out string memWhy);
                FaceLog("check: FM's loaded UI files give " +
                        (mem is null ? "no template" : mem.Pointer == _faceTpl.Pointer ? "the same template" : "a different template") + $" ({memWhy})");
            }
            catch { }
            return true;
        }

        /// FM's PersonPicture template among FM's loaded UI files (Unity keeps a UI file loaded once a screen has used it;
        /// FM's first screens after a save loads all show person pictures). The first of that name; the log says how many.
        static VisualTreeAsset FaceTemplateInMemory(out string why)
        {
            VisualTreeAsset pick = null;
            int total = 0, named = 0;
            try
            {
                var all = Resources.FindObjectsOfTypeAll(Il2CppType.Of<VisualTreeAsset>());
                total = all?.Length ?? 0;
                for (int i = 0; i < total; i++)
                {
                    VisualTreeAsset v = null;
                    try { v = all[i]?.TryCast<VisualTreeAsset>(); } catch { }
                    if (v is null || SafeName(v) != "PersonPicture") continue;
                    named++;
                    if (pick is null) pick = v;
                }
                why = $"{total} loaded, {named} named PersonPicture";
            }
            catch (Exception e)
            {
                why = "search failed: " + e.GetType().Name;
                Log.ErrOnce("FmFace template search", e);
                pick = null;
            }
            return pick;
        }

        static string SafeName(UnityEngine.Object o) { try { return o?.name ?? ""; } catch { return "?"; } }

        /// The binding nodes FM made under a face's scope, names and short values (for a log line when the picture stays out).
        static string FaceScopeOutline(Bindings.Key scope)
        {
            var sb = new StringBuilder();
            int budget = 60;
            void Walk(IReadOnlyNode n, int depth)
            {
                if (n is null || budget <= 0 || depth > 7) return;
                IReadOnlyNode c = null;
                try { c = n.FirstChild; } catch { }
                int guard = 0;
                while (!(c is null) && budget > 0 && guard++ < 40)
                {
                    budget--;
                    string name = "", val = "";
                    try { name = c.Name; } catch { }
                    try
                    {
                        var v = c.Value;
                        if (!(v is null) && !v.IsNull)
                        {
                            try { val = v.AsString(); } catch { val = "(value)"; }
                            if (val.Length > 40) val = val.Substring(0, 40) + "...";
                        }
                    }
                    catch { }
                    sb.Append(' ', 0).Append(depth == 0 ? "" : "/").Append(name);
                    if (val.Length > 0) sb.Append('=').Append(val);
                    sb.Append(depth == 0 ? "; " : " ");
                    Walk(c, depth + 1);
                    try { c = c.NextSibling; } catch { break; }
                }
            }
            try { Walk(Game.NodeFor(scope), 0); } catch (Exception e) { sb.Append("(" + e.GetType().Name + ")"); }
            return sb.Length == 0 ? "(none)" : sb.ToString();
        }
    }
}
