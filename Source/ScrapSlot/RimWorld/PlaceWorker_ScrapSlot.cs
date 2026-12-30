using UnityEngine;
using Verse;

namespace ScrapSlot
{
    public sealed class PlaceWorker_ScrapSlot : PlaceWorker
    {
        public override void DrawGhost(ThingDef def, IntVec3 center, Rot4 rot, Color ghostCol, Thing thing = null)
        {
            base.DrawGhost(def, center, rot, ghostCol, thing);
            var settings = ScrapSlotMod.Settings;
            if (settings != null && !settings.DesignatedZoneOnly)
            {
                GenDraw.DrawRadiusRing(center, settings.AbsorptionRadius, Color.cyan);
            }
        }
    }
}
