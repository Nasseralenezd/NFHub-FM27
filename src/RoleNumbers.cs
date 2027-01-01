using System;
using FM.UI;
using UnityEngine;
using UnityEngine.UIElements;

namespace FM27CAPA
{
    /// FM's number (20 = 5 stars, see HubRoles) at the right end of each row of FM's own role table, the panel under the
    /// pitch on a player's profile (the StreamedTable named "RoleTable").
    ///
    /// The number is read from the row's star widget, FMStarRatingTemp: m_unmappedMinValue / m_unmappedMaxValue are
    /// CurrentAbilityStars as FM sent them (TryDisplayWidget, disassembled: below 0 = not rated, above 10 = gold, else
    /// the youth scale). Rows are recycled while scrolling and on a tab or position change, so the visible ones are
    /// re-read a few times per second; nothing but our own label is changed.
    static class RoleNumbers
    {
        const string NumName = "capa-rolenum";
        static float _next;
        static int _logs;

        public static void Tick()
        {
            if (!Plugin.RoleNumbersInProfile.Value) return;
            float now = Time.realtimeSinceStartup;
            if (now < _next) return;
            _next = now + 0.25f;
            try
            {
                var root = Ui.MainRoot();
                if (root is null) return;
                var tables = TableColumns.FmQuery(root, "RoleTable", null);   // 1.0.1 (S31): without NFHub's own tree
                for (int i = 0; i < tables.Count; i++)
                {
                    var rows = UQueryExtensions.Query(tables[i], null, "streamed-table__row").ToList();
                    for (int k = 0; k < rows.Count; k++) Paint(rows[k]);
                }
            }
            catch (Exception e) { Log.ErrOnce("role numbers", e); }
        }

        static void Paint(VisualElement row)
        {
            var stars = Ui.Q(row, null, "fm-star-rating-container")?.parent?.TryCast<FMStarRatingTemp>();
            if (stars is null) return;
            var cells = UQueryExtensions.Query(row, null, "streamed-table__cell").ToList();
            if (cells.Count == 0) return;
            var cell = cells[cells.Count - 1];   // the role's name: its right end is free
            if (!(Ui.Q(cell, null, "fm-star-rating-container") is null)) return;   // another layout: leave it alone

            int min = stars.m_unmappedMinValue, max = stars.m_unmappedMaxValue;
            bool show = stars.m_minValueReady && stars.m_maxValueReady && min >= 0 && max >= 0 && max <= 20;
            var l = Ui.Q(cell, NumName, null)?.TryCast<Label>();
            if (l is null)
            {
                if (!show) return;
                l = Ui.Text("", 14f, Th.Fm("#FFFFFF"), true);
                l.name = NumName;
                Ui.Absolute(l, right: 10f, top: 0f, bottom: 0f);
                l.style.unityTextAlign = new StyleEnum<TextAnchor>(TextAnchor.MiddleRight);
                cell.Add(l);
                if (_logs++ < 5) Log.W($"role number added to FM's role table: {min}-{max}");
            }
            string text = !show ? "" : min == max ? max.ToString() : $"{Math.Min(min, max)}-{Math.Max(min, max)}";
            if (l.text != text)
            {
                l.text = text;
                l.style.color = new StyleColor(Th.Fm(min <= 10 && max <= 10 ? "#C9D1DA" : "#F5C542"));
            }
        }
    }
}
