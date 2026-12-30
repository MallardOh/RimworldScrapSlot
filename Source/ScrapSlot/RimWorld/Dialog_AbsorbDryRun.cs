using System.Collections.Generic;
using ScrapSlot.Core;
using UnityEngine;
using Verse;

namespace ScrapSlot
{
    /// <summary>
    /// Layer 1 Safety: Dry-Run preview confirmation dialog shown before any bulk absorption.
    /// Canceling leaves all world items and machine gauges completely untouched.
    /// </summary>
    public sealed class Dialog_AbsorbDryRun : Window
    {
        private readonly Building_ScrapSlot _machine;
        private readonly AbsorptionDryRunReport _report;
        private readonly Dictionary<string, Thing> _idToThing;
        private Vector2 _scrollPos;

        public override Vector2 InitialSize => new Vector2(560f, 460f);

        public Dialog_AbsorbDryRun(
            Building_ScrapSlot machine,
            AbsorptionDryRunReport report,
            Dictionary<string, Thing> idToThing)
        {
            _machine = machine;
            _report = report;
            _idToThing = idToThing;
            doCloseX = true;
            forcePause = true;
            absorbInputAroundWindow = true;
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
            GUI.color = Color.white;
            y += 28f;

            // Scrollable preview of eligible items
            Rect listOuter = new Rect(inRect.x, y, inRect.width, inRect.height - (y - inRect.y) - 48f);
            Widgets.DrawBoxSolid(listOuter, new Color(0.12f, 0.12f, 0.14f, 0.85f));
            Rect viewRect = new Rect(0f, 0f, listOuter.width - 20f, Mathf.Max(listOuter.height, _report.EligibleItems.Count * 24f + 8f));
            Widgets.BeginScrollView(listOuter.ContractedBy(4f), ref _scrollPos, viewRect);

            float rowY = 0f;
            for (int i = 0; i < _report.EligibleItems.Count; i++)
            {
                var item = _report.EligibleItems[i];
                string line = $"- {item.Label} (x{item.StackCount}, {Mathf.RoundToInt(item.TotalMarketValue)} silver, {item.TagCategory})";
                Widgets.Label(new Rect(4f, rowY, viewRect.width - 8f, 22f), line);
                rowY += 24f;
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
    }
}
