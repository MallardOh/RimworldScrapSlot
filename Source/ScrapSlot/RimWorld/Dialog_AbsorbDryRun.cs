using System.Collections.Generic;
using ScrapSlot.Core;
using UnityEngine;
using Verse;

namespace ScrapSlot
{
    /// <summary>
    /// Layer 1 Safety: Dry-Run preview confirmation dialog shown before any bulk absorption.
    /// Canceling leaves all world items and machine gauges completely untouched.
    /// Uses viewport-based virtualized list rendering to remain smooth on 10,000+ item scans.
    /// </summary>
    public sealed class Dialog_AbsorbDryRun : Window
    {
        private const float RowHeight = 24f;

        private readonly Building_ScrapSlot _machine;
        private readonly AbsorptionDryRunReport _report;
        private readonly Dictionary<string, Thing> _idToThing;
        private readonly string _rejectBreakdownLine;
        private Vector2 _scrollPos;

        public override Vector2 InitialSize => new Vector2(560f, 480f);

        public Dialog_AbsorbDryRun(
            Building_ScrapSlot machine,
            AbsorptionDryRunReport report,
            Dictionary<string, Thing> idToThing)
        {
            _machine = machine;
            _report = report;
            _idToThing = idToThing;
            _rejectBreakdownLine = BuildRejectBreakdownLine(report);
            doCloseX = true;
            forcePause = true;
            absorbInputAroundWindow = true;
        }

        private static string BuildRejectBreakdownLine(AbsorptionDryRunReport report)
        {
            if (report == null || report.RejectedItems.Count == 0)
                return string.Empty;

            var s = report.BuildRejectSummary();
            var parts = new List<string>(7);
            if (s.ResourceOrProtectedCount > 0)
                parts.Add("ScrapSlot_DryRun_Reason_Resource".Translate(s.ResourceOrProtectedCount).ToString());
            if (s.StorageProtectedCount > 0)
                parts.Add("ScrapSlot_DryRun_Reason_Storage".Translate(s.StorageProtectedCount).ToString());
            if (s.DefaultFilterCount > 0)
                parts.Add("ScrapSlot_DryRun_Reason_Filter".Translate(s.DefaultFilterCount).ToString());
            if (s.ForbiddenCount > 0)
                parts.Add("ScrapSlot_DryRun_Reason_Forbidden".Translate(s.ForbiddenCount).ToString());
            if (s.QuestBondedUniqueCount > 0)
                parts.Add("ScrapSlot_DryRun_Reason_QuestBonded".Translate(s.QuestBondedUniqueCount).ToString());
            if (s.UnknownCustomCompCount > 0)
                parts.Add("ScrapSlot_DryRun_Reason_CustomComp".Translate(s.UnknownCustomCompCount).ToString());
            if (s.OtherCount > 0)
                parts.Add("ScrapSlot_DryRun_Reason_Other".Translate(s.OtherCount).ToString());

            return string.Join(" / ", parts);
        }

        public override void DoWindowContents(Rect inRect)
        {
            Text.Font = GameFont.Medium;
            Widgets.Label(new Rect(inRect.x, inRect.y, inRect.width, 32f), "ScrapSlot_DryRun_Title".Translate());
            Text.Font = GameFont.Small;

            float y = inRect.y + 38f;
            Widgets.Label(
                new Rect(inRect.x, y, inRect.width, 24f),
                "ScrapSlot_DryRun_Summary".Translate(
                    _report.EligibleItems.Count,
                    Mathf.RoundToInt(_report.TotalMarketValue),
                    (_report.SpinChargeDelta * 100f).ToString("F0") + "%"));
            y += 24f;

            Widgets.Label(
                new Rect(inRect.x, y, inRect.width, 24f),
                "ScrapSlot_DryRun_Categories".Translate(
                    _report.WeaponCount,
                    _report.ApparelCount,
                    _report.MechTechCount,
                    _report.OtherCount));
            y += 24f;

            GUI.color = new Color(0.75f, 0.92f, 0.75f);
            Widgets.Label(
                new Rect(inRect.x, y, inRect.width, 24f),
                "ScrapSlot_DryRun_ProtectedNote".Translate(_report.RejectedItems.Count));
            y += 22f;

            if (!string.IsNullOrEmpty(_rejectBreakdownLine))
            {
                GameFont prevFont = Text.Font;
                Text.Font = GameFont.Tiny;
                GUI.color = new Color(0.78f, 0.82f, 0.78f);
                Widgets.Label(new Rect(inRect.x + 8f, y, inRect.width - 8f, 20f), _rejectBreakdownLine);
                Text.Font = prevFont;
                y += 22f;
            }
            else
            {
                y += 6f;
            }
            GUI.color = Color.white;

            // Virtualized scrollable preview of eligible items (only draws visible rows in viewport)
            Rect listOuter = new Rect(inRect.x, y, inRect.width, inRect.height - (y - inRect.y) - 48f);
            Widgets.DrawBoxSolid(listOuter, new Color(0.12f, 0.12f, 0.14f, 0.85f));

            Rect scrollOut = listOuter.ContractedBy(4f);
            int totalCount = _report.EligibleItems.Count;
            Rect viewRect = new Rect(0f, 0f, scrollOut.width - 16f, Mathf.Max(scrollOut.height, totalCount * RowHeight + 8f));

            Widgets.BeginScrollView(scrollOut, ref _scrollPos, viewRect);

            if (totalCount > 0)
            {
                int firstVisible = Mathf.Clamp(Mathf.FloorToInt(_scrollPos.y / RowHeight) - 1, 0, totalCount - 1);
                int lastVisible = Mathf.Clamp(Mathf.CeilToInt((_scrollPos.y + scrollOut.height) / RowHeight) + 1, 0, totalCount - 1);

                for (int i = firstVisible; i <= lastVisible; i++)
                {
                    var item = _report.EligibleItems[i];
                    float rowY = i * RowHeight;
                    string baseLine = "ScrapSlot_DryRun_ItemLine".Translate(
                        item.Label,
                        item.StackCount,
                        Mathf.RoundToInt(item.TotalMarketValue),
                        LocalizeTagCategory(item.TagCategory)).ToString();
                    string line = item.IsEnemyBiocoded
                        ? $"{baseLine} {"ScrapSlot_DryRun_EnemyBiocodedTag".Translate()}"
                        : baseLine;
                    Widgets.Label(new Rect(4f, rowY, viewRect.width - 8f, 22f), line);
                }
            }

            Widgets.EndScrollView();

            // Action buttons
            float btnY = inRect.yMax - 38f;
            float btnW = (inRect.width - 12f) * 0.5f;

            if (Widgets.ButtonText(new Rect(inRect.x, btnY, btnW, 34f), "ScrapSlot_DryRun_Cancel".Translate()))
            {
                Close();
            }

            GUI.color = new Color(0.95f, 0.82f, 0.45f);
            if (Widgets.ButtonText(new Rect(inRect.x + btnW + 12f, btnY, btnW, 34f), "ScrapSlot_DryRun_Confirm".Translate(_report.EligibleItems.Count)))
            {
                _machine.ExecuteConfirmedAbsorption(_report, _idToThing);
                Close();
            }
            GUI.color = Color.white;
        }

        private static string LocalizeTagCategory(ScrapTagCategory category)
        {
            return category switch
            {
                ScrapTagCategory.Weapon => "ScrapSlot_Tag_Weapon".Translate().ToString(),
                ScrapTagCategory.Apparel => "ScrapSlot_Tag_Apparel".Translate().ToString(),
                ScrapTagCategory.MechTech => "ScrapSlot_Tag_MechTech".Translate().ToString(),
                _ => "ScrapSlot_Tag_Other".Translate().ToString()
            };
        }
    }
}
