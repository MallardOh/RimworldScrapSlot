using RimWorld;
using Verse;

namespace ScrapSlot
{
    [DefOf]
    public static class ScrapSlotDefOf
    {
        public static ThingDef ScrapSlot_Machine;
        public static SoundDef ScrapSlot_ReelTick;
        public static SoundDef ScrapSlot_ReelStop;
        public static SoundDef ScrapSlot_ReelTension;
        public static SoundDef ScrapSlot_SupplyWin;
        public static SoundDef ScrapSlot_RareWin;
        public static SoundDef ScrapSlot_Jackpot;

        static ScrapSlotDefOf()
        {
            DefOfHelper.EnsureInitializedInCtor(typeof(ScrapSlotDefOf));
        }
    }
}
