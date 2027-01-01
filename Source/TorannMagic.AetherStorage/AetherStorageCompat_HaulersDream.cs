using System;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace TorannMagic.AetherStorage
{
    /// <summary>
    /// Soft-optional compatibility patches for Hauler's Dream (giwaffed.HaulersDream).
    /// Mirrors Hauler's Dream's own RimIOT network-terminal guards so:
    /// - "Top up existing stacks" (haulToStack) never redirects unrelated hauls into a Wall Access Terminal
    ///   (which holds pulled or pending items) and never redirects intentional terminal deposits elsewhere.
    /// - Automatic BulkHaul sweeps do not touch Wall Access Terminal hand-off cells so they cannot race
    ///   the terminal's 10-tick network router or trigger Hauler's Dream net-zero loop warnings.
    /// </summary>
    internal static class AetherStorageCompat_HaulersDream
    {
        private static bool patched;

        internal static void TryPatch(Harmony harmony)
        {
            if (patched || harmony == null) return;

            Type haulToStackType = AccessTools.TypeByName("HaulersDream.HaulToStack");
            Type bulkHaulType = AccessTools.TypeByName("HaulersDream.BulkHaul");
            if (haulToStackType == null && bulkHaulType == null)
                return;

            patched = true;
            int count = 0;

            if (haulToStackType != null)
            {
                MethodInfo cellHasPartial = AccessTools.Method(
                    haulToStackType,
                    "CellHasPartialStackOf",
                    new[] { typeof(IntVec3), typeof(Map), typeof(Thing) });
                if (cellHasPartial != null)
                {
                    harmony.Patch(
                        cellHasPartial,
                        prefix: new HarmonyMethod(typeof(AetherStorageCompat_HaulersDream), nameof(Prefix_CellHasPartialStackOf)));
                    count++;
                }

                MethodInfo findStackCellUncached = AccessTools.Method(
                    haulToStackType,
                    "FindStackCellUncached",
                    new[] { typeof(Thing), typeof(Pawn), typeof(Map), typeof(Faction), typeof(IntVec3) });
                if (findStackCellUncached != null)
                {
                    harmony.Patch(
                        findStackCellUncached,
                        prefix: new HarmonyMethod(typeof(AetherStorageCompat_HaulersDream), nameof(Prefix_FindStackCellUncached)));
                    count++;
                }
            }

            if (bulkHaulType != null)
            {
                MethodInfo tryBuildBulk = AccessTools.Method(bulkHaulType, "TryBuildBulkJob");
                if (tryBuildBulk != null)
                {
                    harmony.Patch(
                        tryBuildBulk,
                        prefix: new HarmonyMethod(typeof(AetherStorageCompat_HaulersDream), nameof(Prefix_TryBuildBulkJob)));
                    count++;
                }
            }

            if (count > 0)
            {
                Log.Message($"[RWoM Aether Storage] Applied {count} Hauler's Dream compatibility guard(s) for Wall Access Terminals.");
            }
        }

        private static bool Prefix_CellHasPartialStackOf(IntVec3 cell, Map map, ref bool __result)
        {
            if (AetherStorageStartup.HasWallTerminalAt(cell, map))
            {
                __result = false;
                return false;
            }
            return true;
        }

        private static bool Prefix_FindStackCellUncached(Map map, IntVec3 vanillaCell, ref IntVec3 __result)
        {
            if (AetherStorageStartup.HasWallTerminalAt(vanillaCell, map))
            {
                __result = IntVec3.Invalid;
                return false;
            }
            return true;
        }

        private static bool Prefix_TryBuildBulkJob(Thing primary, Job vanillaJob, bool forced, ref Job __result)
        {
            if (forced || primary == null || !primary.Spawned || primary.Map == null)
                return true;

            Map map = primary.Map;
            if (AetherStorageStartup.HasWallTerminalAt(primary.Position, map))
            {
                __result = null;
                return false;
            }

            if (vanillaJob != null && vanillaJob.targetB.IsValid && vanillaJob.targetB.Cell.InBounds(map))
            {
                SlotGroup sg = map.haulDestinationManager?.SlotGroupAt(vanillaJob.targetB.Cell);
                if (sg?.parent is Building_AetherStorageTerminal)
                {
                    __result = null;
                    return false;
                }
            }
            return true;
        }
    }
}
