using System;
using System.Collections.Generic;
using System.Text;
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
    /// TemplateContainer #PersonPicture on FM's screens, found once per launch) under an SI.Bindable.BindingRoot. The root's
    /// scope node holds "Person" = the person's reference (Game.MakeValueScope), the way a parent's BindingVariables holds it
    /// on FM's screens: the template's nodes look the name up from themselves upwards. FM's binding setter
    /// (#newgen-portrait-source), its image element (#PersonImage, SI.UI.Image) and its portrait cache do the rest, and the
    /// image is released by FM when the clone unbinds. Read-only: the scope's value is set with set flags 0.
    ///
    /// The clone stays see-through (opacity 0) until FM's image element has a texture AND the page's own name check has
    /// confirmed that the reference is this person (_dNameOk / _sNameOk), so FM's "no picture" look never covers NFHub's
    /// initials and another person's face never shows. References turned off (a name mismatch) drop the picture. An
    /// NFHub cover over the clone takes the clicks: FM's click and right-click handlers in the template stay out of reach.
    /// Unbinding and releasing happen in the tick (FaceDropsTick), never inside one of FM's callbacks; a page that hides
    /// for 1.5 s lets go of its picture.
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
            public SI.UI.Image Img;               // FM's #PersonImage inside the clone (null until found)
            public float WantSince, HiddenSince = -1f, NextTry;
            public bool Shown, Filled, ReportedMiss, ReportedNoRef, LoggedShown;
        }

        static readonly FmFace _faceP = new FmFace { Tag = "player", NameOk = () => _dNameOk },
                               _faceS = new FmFace { Tag = "staff", NameOk = () => _sNameOk };
        static readonly List<(BindingRoot root, Bindings.Key scope)> _faceDrops = new();
        static VisualTreeAsset _faceTpl;
        static float _faceTplNextScan;
        static int _faceTplScans, _faceLogs, _faceRoutineLogs;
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
            f.Shown = f.Filled = f.ReportedMiss = f.ReportedNoRef = f.LoggedShown = false;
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
            f.Root = null; f.Scope = default; f.Img = null;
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
                            (_faceTpl == null ? $"(FM's picture template not found in {_faceTplScans} looks at FM's screens)" : "(no person reference)") +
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

            if (f.Img is null)
            {
                f.Img = FindPersonImage(f.Root);
                if (!(f.Img is null) && !f.Filled) { FillFaceChain(f); f.Filled = true; }
            }
            // and FM confirmed the reference is this person; once shown it stays while the page is redrawn for the
            // same person (the name check starts over then; a mismatch turns references off, handled above)
            bool has = HasFaceImage(f.Img) && (f.Shown || SafeOk(f));
            if (has && !f.Shown)
            {
                f.Shown = true;
                ApplyFaceShown(f);
                if (!f.LoggedShown) { f.LoggedShown = true; FaceRoutineLog($"{f.Tag} page: {f.Name} (index {f.Index}, unique id {f.Uid}): FM's picture shown after {now - f.WantSince:0.0} s " +
                        $"(image '{FaceImageId(f.Img)}', {FaceImageSize(f.Img)})"); }
            }
            else if (!has && f.Shown)
            {
                f.Shown = false;   // FM cleared it (a new date's regeneration...): initials back until it returns
                ApplyFaceShown(f);
            }
            else if (!has && !f.ReportedMiss && now - f.WantSince > FaceMissLog)
            {
                f.ReportedMiss = true;
                FaceLog($"{f.Tag} page: {f.Name} (index {f.Index}): FM's picture not in after {FaceMissLog:0} s " +
                        $"(image element {(f.Img is null ? "not found" : "'" + FaceImageId(f.Img) + "', " + FaceImageSize(f.Img))}; page name check {(SafeOk(f) ? "passed" : "not passed yet")}); " +
                        $"bindings under the scope: {FaceScopeOutline(f.Scope)}");
            }
        }

        static bool SafeOk(FmFace f) { try { return f.NameOk?.Invoke() ?? false; } catch { return false; } }

        /// Initials and the "not in your facepack" note give way to FM's picture once it is in; back when it isn't.
        static void ApplyFaceShown(FmFace f)
        {
            try
            {
                if (!(f.Root is null)) f.Root.style.opacity = new StyleFloat(f.Shown ? 1f : 0f);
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
                root.style.opacity = new StyleFloat(0f);   // see-through until FM's image is in
                var clone = _faceTpl.Instantiate();
                Ui.Absolute(clone, 0f, 0f, 0f, 0f);
                root.Add(clone);
                IgnorePicking(clone, 0);   // no FM clicks or menus from the page's photo...
                var cover = new VisualElement { name = "nfhub-fm-face-cover" };   // ...also from parts FM clones in later:
                Ui.Absolute(cover, 0f, 0f, 0f, 0f);                               // NFHub's cover on top takes the pointer
                root.Add(cover);
                int at = Math.Min(1, f.Box.childCount);   // over the initials, under NFHub's pack photo and the note
                f.Box.Insert(at, root);
                root.Bind(ref scope);
                f.Root = root; f.Scope = scope; f.Img = null; f.Filled = false;
                FaceRoutineLog($"{f.Tag} page: {f.Name} (index {f.Index}, unique id {f.Uid}): FM's picture template bound " +
                        $"{now - f.WantSince:0.0} s after the page asked (children ready {SafeReady(root)})");
            }
            catch (Exception e)
            {
                Log.ErrOnce("FmFace build", e);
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

        /// FM sizes its picture from classes its screens put on the template's container. In the page's frame the
        /// containers above #PersonRatioFitter fill the frame instead; the fitter and the image keep FM's own layout
        /// (the image is drawn a little larger than the fitter, zoomed on the face, and the frame clips it).
        static void FillFaceChain(FmFace f)
        {
            try
            {
                VisualElement fitter = f.Img?.parent;
                for (var e = fitter?.parent; !(e is null) && !Ui.Same(e, f.Root); e = e.parent)
                {
                    e.style.width = new StyleLength(new Length(100f, LengthUnit.Percent));
                    e.style.height = new StyleLength(new Length(100f, LengthUnit.Percent));
                    e.style.flexGrow = new StyleFloat(1f);
                }
            }
            catch (Exception e) { Log.ErrOnce("FmFace fill", e); }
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

        static SI.UI.Image FindPersonImage(VisualElement root)
        {
            var q = new Queue<VisualElement>();
            q.Enqueue(root);
            int seen = 0;
            while (q.Count > 0 && seen++ < 400)
            {
                var e = q.Dequeue();
                if (e is null) continue;
                try
                {
                    if (e.name == "PersonImage")
                    {
                        var img = e.TryCast<SI.UI.Image>();
                        if (!(img is null)) return img;
                    }
                    int n = e.hierarchy.childCount;
                    for (int i = 0; i < n; i++) q.Enqueue(e.hierarchy.ElementAt(i));
                }
                catch { }
            }
            return null;
        }

        static bool HasFaceImage(SI.UI.Image img)
        {
            if (img is null) return false;
            try
            {
                if (!(img.image is null)) return true;
                if (!(img.sprite is null)) return true;
            }
            catch { }
            return false;
        }

        static string FaceImageId(SI.UI.Image img)
        {
            try { return img?.m_imageAddressableID ?? ""; } catch { return "?"; }
        }

        static string FaceImageSize(SI.UI.Image img)
        {
            try
            {
                var t = img?.image;
                if (!(t is null)) return $"{t.width}x{t.height} texture";
                var s = img?.sprite;
                if (!(s is null)) return "sprite " + s.name;
            }
            catch { }
            return "no texture";
        }

        /// The first FM PersonPicture template on FM's screens (once per launch; looked for every 3 s while a page waits).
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
                if (_faceTplScans <= 2 || _faceTplScans % 10 == 0)
                    FaceLog($"FM's picture template not on FM's screens yet (look {_faceTplScans}, {seen} elements) - it is taken from the first FM screen that shows a person's picture");
                return false;
            }
            _faceTpl = hit.templateSource;
            string cls = "";
            try { cls = string.Join(" ", hit.GetClasses()); } catch { }
            FaceLog($"FM's picture template '{SafeName(_faceTpl)}' found (look {_faceTplScans}, {seen} elements; its screen gave it '{cls}')");
            return true;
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
