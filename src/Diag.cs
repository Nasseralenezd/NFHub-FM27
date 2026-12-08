using System;
using System.IO;
using System.Text;
using Il2CppInterop.Runtime;
using SI.Bindable;
using SI.Bindable.Reference.Core;
using SI.Interop;
using UnityEngine;
using UnityEngine.UIElements;
using DateTime = System.DateTime;

namespace FM27CAPA
{
    /// Troubleshooting tools. Output goes to BepInEx\plugins\FM27CAPA\diag\.
    ///   Ctrl+F7  log every CA/PA-related value for the player on the open profile
    ///   Ctrl+F8  dump the live UI tree (element types, names, classes, text, binding paths)
    static class Diag
    {
        static StreamWriter _opens;
        static int _openCount;
        static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);

        public static void EnableChannelLog()
        {
            _opens = new StreamWriter(Path.Combine(Log.Dir, "opens.tsv"), false, Utf8);
            _opens.WriteLine("frame\tproperty\treference\tkey\tbindingPath");
        }

        public static void OnOpen(InteropReference r, PropertyID p, Bindings.Key k)
        {
            if (_opens == null || ++_openCount > 300000) return;
            string path = "";
            try { var b = Game.B; if (!(b is null)) path = b.GetPathDebug(ref k); } catch { }
            _opens.WriteLine($"{Time.frameCount}\t{Game.PN(p.id)}\t{Game.DescribeRef(r)}\t{k.m_key}\t{path}");
            if (_openCount % 500 == 0) _opens.Flush();
        }

        static readonly string[] ProbeProps =
        {
            "Name", "Age", "UniqueId", "Index", "PerceivedPotentialAbility",
            "DebugCalculatedPerceivedPotential", "DebugStoredPerceivedPotential", "DebugPerceivedPotentialDisguised",
            "CurrentAbilityStarRange", "PotentialAbilityStarRange", "CoachCurrentAbilityStarRange",
            "CoachPotentialAbilityStarRange", "ScoutCurrentAbilityStarRange", "ScoutPotentialAbilityStarRange",
            "BestPositionShortString", "NaturalPositionShortString", "AttributeReflexes", "AttributePace",
        };

        public static void Probe()
        {
            try { _opens?.Flush(); } catch { }
            var pd = ProfileBadge.Current;
            if (pd == null) { Log.W("PROBE: no player profile open"); return; }
            pd.LoggedCandidates = true;
            Log.W($"PROBE {pd.Id}: requesting {ProbeProps.Length} properties (values follow as 'value ...' lines)");
            foreach (var kv in pd.Vals) Log.W($"  known {kv.Key} = {kv.Value}");
            foreach (var p in ProbeProps) Game.Ensure(pd, p);
        }

        public static void DumpUI()
        {
            var file = Path.Combine(Log.Dir, $"ui_{DateTime.Now:HHmmss}.txt");
            int total = 0;
            using (var sw = new StreamWriter(file, false, Utf8))
            {
                var arr = Resources.FindObjectsOfTypeAll(Il2CppType.Of<UIDocument>());
                for (int i = 0; i < arr.Length; i++)
                {
                    var d = arr[i]?.TryCast<UIDocument>();
                    if (d is null) continue;
                    VisualElement root = null;
                    try { root = d.rootVisualElement; } catch { }
                    sw.WriteLine($"##### UIDocument '{d.name}' enabled={d.isActiveAndEnabled}");
                    if (!(root is null)) total += Walk(sw, root, 0, "");
                }
            }
            Log.W($"UI dump: {total} elements -> {file}");
        }

        static int Walk(StreamWriter sw, VisualElement ve, int depth, string parentPath)
        {
            int n = 1;
            var sb = new StringBuilder();
            sb.Append(' ', depth * 2);
            try { sb.Append(ve.GetIl2CppType().Name); } catch { sb.Append('?'); }
            try { var nm = ve.name; if (!string.IsNullOrEmpty(nm)) sb.Append(" #").Append(nm); } catch { }
            try
            {
                var cl = ve.classList;
                if (!(cl is null) && cl.Count > 0)
                {
                    sb.Append(" .");
                    for (int i = 0; i < cl.Count; i++) { if (i > 0) sb.Append('.'); sb.Append(cl[i]); }
                }
            }
            catch { }
            try
            {
                var te = ve.TryCast<TextElement>();
                var t = te?.text;
                if (!string.IsNullOrEmpty(t)) sb.Append(" '").Append(t.Length > 80 ? t.Substring(0, 80) : t).Append('\'');
            }
            catch { }
            string myPath = parentPath;
            try
            {
                var b = Game.B;
                var k = BindingUtils.GetViewKey(ve);
                if (!(b is null) && k.m_key != 0)
                {
                    var p = b.GetPathDebug(ref k);
                    if (p != parentPath) { sb.Append(" @").Append(p); myPath = p; }
                }
            }
            catch { }
            try { if (!ve.visible) sb.Append(" [invisible]"); } catch { }
            try { var wb = ve.worldBound; sb.Append($" ({wb.x:0},{wb.y:0} {wb.width:0}x{wb.height:0})"); } catch { }
            sw.WriteLine(sb.ToString());

            int cc = 0;
            try { cc = ve.hierarchy.childCount; } catch { }
            for (int i = 0; i < cc; i++)
            {
                VisualElement ch = null;
                try { ch = ve.hierarchy.ElementAt(i); } catch { }
                if (!(ch is null)) n += Walk(sw, ch, depth + 1, myPath);
            }
            return n;
        }
    }
}
