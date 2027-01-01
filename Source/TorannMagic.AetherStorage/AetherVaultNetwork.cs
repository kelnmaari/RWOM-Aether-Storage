using System;
using System.Collections.Generic;
using RimWorld;
using TorannMagic.AetherFlow;
using UnityEngine;
using Verse;

namespace TorannMagic.AetherStorage
{
    public sealed class AetherNetworkItemEntry
    {
        public ThingDef Def;
        public ThingDef Stuff;
        public int TotalCount;
        public int SourceVaultCount;
        public Thing SampleThing;
        public float MinDistance;
        public float PullOneFee;
        public float PullStackFee;
    }

    public enum AetherTransferResult
    {
        Success,
        InvalidRequest,
        Depressurized,
        NoNetwork,
        InsufficientAether,
        DestinationFull,
        ItemNotFound
    }

    /// <summary>
    /// Coordinates pressurized cross-vault item access and paid Aether teleportation
    /// across buildings connected by RWoM's existing AetherPipeNetwork.
    /// Zero separate pipe grids, zero free teleports, and stasis-safe atomic fee deduction.
    /// </summary>
    public static class AetherVaultNetwork
    {
        public const float BaseTransferFee = 0.25f;
        public const float PerItemFee = 0.01f;
        public const float MaxItemFeeComponent = 4.0f;
        public const float PerCellDistanceFee = 0.005f;
        public const float MaxTotalTransferFee = 6.0f;
        public const int VanillaBenchLinkRadius = 8;

        public static float ComputeTransferFee(int itemCount, float distanceCells)
        {
            if (itemCount <= 0) return 0f;
            float clampedDist = Mathf.Max(0f, distanceCells);
            float itemFee = Mathf.Min(itemCount * PerItemFee, MaxItemFeeComponent);
            return Mathf.Clamp(BaseTransferFee + itemFee + clampedDist * PerCellDistanceFee, BaseTransferFee, MaxTotalTransferFee);
        }

        public static bool CanPayCombinedFee(CompAetherStorage dest, CompAetherStorage src, float fee)
        {
            if (fee <= 0.0001f) return true;
            if (dest == null || !dest.IsOperatingNow) return false;
            float destSpare = dest.AvailableTransferAether;
            if (destSpare + 0.0001f >= fee) return true;
            if (src != null && src != dest && src.IsOperatingNow)
                return destSpare + src.AvailableTransferAether + 0.0001f >= fee;
            return false;
        }

        public static bool TryPayCombinedFee(CompAetherStorage dest, CompAetherStorage src, float fee)
        {
            if (fee <= 0.0001f) return true;
            if (!CanPayCombinedFee(dest, src, fee)) return false;

            float destSpare = dest.AvailableTransferAether;
            float fromDest = Mathf.Min(destSpare, fee);
            if (fromDest > 0.0001f && !dest.TryConsumeTransferFee(fromDest))
                return false;

            float remaining = fee - fromDest;
            if (remaining > 0.0001f)
            {
                if (src == null || src == dest || !src.TryConsumeTransferFee(remaining))
                {
                    // Refund destination atomically on unexpected failure
                    dest.AcceptFluidFromPipe(dest.ActiveImpuritySlot, fromDest);
                    return false;
                }
            }
            return true;
        }

        public static AetherPipeNetwork GetPipeNetwork(Building b)
        {
            if (b?.Map == null || !b.Spawned) return null;
            return MapComponent_AetherFlow.For(b.Map)?.GetPipeNetworkFor(b);
        }

        /// <summary>
        /// Returns all spawned, pressurized Building_AetherStorage vaults sharing the same AetherPipeNetwork
        /// as <paramref name="origin"/>. Optionally excludes <paramref name="excludeVault"/>.
        /// </summary>
        public static List<Building_AetherStorage> GetLinkedPressurizedVaults(Building origin, Building_AetherStorage excludeVault = null)
        {
            var result = new List<Building_AetherStorage>();
            AetherPipeNetwork net = GetPipeNetwork(origin);
            if (net == null || !net.HasAnyConnection(origin))
                return result;

            var consumers = net.ExternalConsumers;
            for (int i = 0; i < consumers.Count; i++)
            {
                if (consumers[i] is not CompAetherStorage comp) continue;
                if (comp.parent is not Building_AetherStorage vault) continue;
                if (!vault.Spawned || vault.Destroyed || vault.Map != origin.Map) continue;
                if (!comp.IsOperatingNow) continue;
                if (excludeVault != null && vault == excludeVault) continue;
                if (!result.Contains(vault))
                    result.Add(vault);
            }
            return result;
        }

        /// <summary>
        /// Aggregates all items stored in OTHER pressurized vaults on the same Aether pipe network.
        /// </summary>
        public static List<AetherNetworkItemEntry> GetRemoteItemSummary(Building_AetherStorage localVault, out int linkedVaultCount)
        {
            linkedVaultCount = 0;
            var entries = new List<AetherNetworkItemEntry>();
            if (localVault == null || !localVault.Spawned || localVault.Map == null)
                return entries;

            List<Building_AetherStorage> remotes = GetLinkedPressurizedVaults(localVault, excludeVault: localVault);
            linkedVaultCount = remotes.Count;
            if (remotes.Count == 0)
                return entries;

            var map = new Dictionary<(ThingDef, ThingDef), (AetherNetworkItemEntry entry, HashSet<Building_AetherStorage> sources)>();
            for (int v = 0; v < remotes.Count; v++)
            {
                Building_AetherStorage rv = remotes[v];
                float dist = localVault.Position.DistanceTo(rv.Position);
                List<Thing> things = rv.Map.thingGrid.ThingsListAtFast(rv.Position);
                for (int i = 0; i < things.Count; i++)
                {
                    Thing t = things[i];
                    if (t == null || t.Destroyed || !t.Spawned || t.def.category != ThingCategory.Item)
                        continue;

                    var key = (t.def, t.Stuff);
                    if (!map.TryGetValue(key, out var rec))
                    {
                        var entry = new AetherNetworkItemEntry
                        {
                            Def = t.def,
                            Stuff = t.Stuff,
                            SampleThing = t,
                            MinDistance = dist
                        };
                        rec = (entry, new HashSet<Building_AetherStorage>());
                        map[key] = rec;
                        entries.Add(entry);
                    }
                    rec.entry.TotalCount += t.stackCount;
                    if (dist < rec.entry.MinDistance)
                    {
                        rec.entry.MinDistance = dist;
                        rec.entry.SampleThing = t;
                    }
                    rec.sources.Add(rv);
                }
            }

            foreach (var kv in map)
            {
                var entry = kv.Value.entry;
                entry.SourceVaultCount = kv.Value.sources.Count;
                int stackSize = Mathf.Clamp(entry.TotalCount, 1, Mathf.Max(1, entry.Def.stackLimit));
                entry.PullOneFee = ComputeTransferFee(1, entry.MinDistance);
                entry.PullStackFee = ComputeTransferFee(stackSize, entry.MinDistance);
            }

            entries.Sort((a, b) => string.Compare(a.Def.label ?? a.Def.defName, b.Def.label ?? b.Def.defName, StringComparison.CurrentCultureIgnoreCase));
            return entries;
        }

        public static bool HasRoomForStack(Building_AetherStorage dest, Thing sample)
        {
            if (dest == null || !dest.Spawned || dest.Map == null || sample == null) return false;
            CompAetherStorage comp = dest.AetherComp;
            if (comp == null || !comp.IsOperatingNow) return false;
            if (dest.GetStoredStackCount() < comp.EffectiveMaxStacks)
                return true;

            List<Thing> here = dest.Map.thingGrid.ThingsListAtFast(dest.Position);
            for (int i = 0; i < here.Count; i++)
            {
                Thing t = here[i];
                if (t != null && !t.Destroyed && t.def == sample.def && t.CanStackWith(sample) && t.stackCount < t.def.stackLimit)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Pulls up to <paramref name="desiredCount"/> items matching <paramref name="def"/> / <paramref name="stuff"/>
        /// from remote pressurized vaults in the same Aether pipe network into <paramref name="destVault"/>,
        /// charging the exact Aether fee atomically only after transfer succeeds.
        /// </summary>
        public static AetherTransferResult TryPullItemsToVault(
            Building_AetherStorage destVault,
            ThingDef def,
            ThingDef stuff,
            int desiredCount,
            out int movedCount,
            out float paidFee,
            Predicate<Thing> extraValidator = null)
        {
            movedCount = 0;
            paidFee = 0f;
            if (destVault == null || !destVault.Spawned || destVault.Map == null || def == null || desiredCount <= 0)
                return AetherTransferResult.InvalidRequest;

            CompAetherStorage destComp = destVault.AetherComp;
            if (destComp == null || !destComp.IsOperatingNow)
                return AetherTransferResult.Depressurized;

            List<Building_AetherStorage> remotes = GetLinkedPressurizedVaults(destVault, excludeVault: destVault);
            if (remotes.Count == 0)
                return AetherTransferResult.NoNetwork;

            // Sort nearest first so fees stay minimal
            remotes.Sort((a, b) => destVault.Position.DistanceToSquared(a.Position).CompareTo(destVault.Position.DistanceToSquared(b.Position)));

            int remaining = desiredCount;
            bool sawMatchingItem = false;
            bool sawRoomIssue = false;
            bool sawFeeIssue = false;

            for (int r = 0; r < remotes.Count && remaining > 0; r++)
            {
                Building_AetherStorage srcVault = remotes[r];
                CompAetherStorage srcComp = srcVault.AetherComp;
                if (srcComp == null || !srcComp.IsOperatingNow) continue;

                // Snapshot items in source cell since moving mutates thingGrid
                var candidates = new List<Thing>(srcVault.Map.thingGrid.ThingsListAtFast(srcVault.Position));
                float dist = destVault.Position.DistanceTo(srcVault.Position);

                for (int i = 0; i < candidates.Count && remaining > 0; i++)
                {
                    Thing t = candidates[i];
                    if (t == null || t.Destroyed || !t.Spawned || t.def != def || t.Stuff != stuff)
                        continue;
                    if (extraValidator != null && !extraValidator(t))
                        continue;

                    sawMatchingItem = true;
                    if (!HasRoomForStack(destVault, t))
                    {
                        sawRoomIssue = true;
                        continue;
                    }

                    int takeCount = Mathf.Min(remaining, t.stackCount);
                    float fee = ComputeTransferFee(takeCount, dist);
                    if (!CanPayCombinedFee(destComp, srcComp, fee))
                    {
                        sawFeeIssue = true;
                        continue;
                    }

                    if (!TryPayCombinedFee(destComp, srcComp, fee))
                    {
                        sawFeeIssue = true;
                        continue;
                    }

                    int actualMoved = MoveItemIntoVault(t, takeCount, destVault);
                    if (actualMoved <= 0)
                    {
                        // Refund fee if placement unexpectedly failed
                        destComp.AcceptFluidFromPipe(destComp.ActiveImpuritySlot, fee);
                        sawRoomIssue = true;
                        continue;
                    }

                    movedCount += actualMoved;
                    paidFee += fee;
                    remaining -= actualMoved;

                    FleckMaker.ThrowMicroSparks(srcVault.DrawPos, srcVault.Map);
                    FleckMaker.ThrowMicroSparks(destVault.DrawPos, destVault.Map);
                }
            }

            if (movedCount > 0)
                return AetherTransferResult.Success;
            if (!sawMatchingItem)
                return AetherTransferResult.ItemNotFound;
            if (sawFeeIssue)
                return AetherTransferResult.InsufficientAether;
            if (sawRoomIssue)
                return AetherTransferResult.DestinationFull;
            return AetherTransferResult.ItemNotFound;
        }

        private static int MoveItemIntoVault(Thing source, int count, Building_AetherStorage destVault)
        {
            if (source == null || source.Destroyed || !source.Spawned || count <= 0) return 0;

            // 1. Try absorbing into an existing compatible stack inside the destination vault first
            int moved = 0;
            int left = count;
            var existing = new List<Thing>(destVault.Map.thingGrid.ThingsListAtFast(destVault.Position));
            for (int i = 0; i < existing.Count && left > 0; i++)
            {
                Thing dst = existing[i];
                if (dst == null || dst.Destroyed || dst.def != source.def || !dst.CanStackWith(source)) continue;
                int space = dst.def.stackLimit - dst.stackCount;
                if (space <= 0) continue;
                int chunk = Mathf.Min(space, left);
                Thing split = chunk >= source.stackCount ? source : source.SplitOff(chunk);
                if (dst.TryAbsorbStack(split, respectStackLimit: true))
                {
                    moved += chunk;
                    left -= chunk;
                }
                else if (split != source)
                {
                    source.TryAbsorbStack(split, respectStackLimit: false);
                }
                if (source.Destroyed)
                    return moved;
            }

            // 2. Place remaining count as a new stack inside the destination vault cell
            if (left > 0 && !source.Destroyed && destVault.GetStoredStackCount() < (destVault.AetherComp?.EffectiveMaxStacks ?? 3))
            {
                bool whole = left >= source.stackCount;
                Thing toMove = whole ? source : source.SplitOff(left);
                if (toMove.Spawned)
                    toMove.DeSpawn(DestroyMode.Vanish);

                if (GenPlace.TryPlaceThing(toMove, destVault.Position, destVault.Map, ThingPlaceMode.Direct))
                {
                    moved += left;
                }
                else if (!toMove.Destroyed)
                {
                    // Return to original spot safely
                    GenPlace.TryPlaceThing(toMove, source.Position, destVault.Map, ThingPlaceMode.Direct);
                }
            }
            return moved;
        }

        /// <summary>
        /// Finds the best local pressurized Aether Vault serving a workbench:
        /// first checks vaults directly on the workbench's own AetherPipeNetwork,
        /// then falls back to the closest pressurized vault within <see cref="VanillaBenchLinkRadius"/> cells.
        /// </summary>
        public static Building_AetherStorage FindServingVaultForWorkbench(Thing billGiver)
        {
            if (billGiver == null || !billGiver.Spawned || billGiver.Map == null)
                return null;

            if (billGiver is Building b)
            {
                List<Building_AetherStorage> netVaults = GetLinkedPressurizedVaults(b);
                if (netVaults.Count > 0)
                {
                    Building_AetherStorage best = null;
                    int bestDist = int.MaxValue;
                    for (int i = 0; i < netVaults.Count; i++)
                    {
                        int d = billGiver.Position.DistanceToSquared(netVaults[i].Position);
                        if (d < bestDist)
                        {
                            bestDist = d;
                            best = netVaults[i];
                        }
                    }
                    return best;
                }
            }

            // Fallback: vanilla/unpiped workbench standing near a pressurized Aether Vault
            List<Building> buildings = billGiver.Map.listerBuildings.allBuildingsColonist;
            Building_AetherStorage nearest = null;
            int maxDistSq = VanillaBenchLinkRadius * VanillaBenchLinkRadius;
            int nearestDistSq = int.MaxValue;
            for (int i = 0; i < buildings.Count; i++)
            {
                if (buildings[i] is not Building_AetherStorage vault) continue;
                if (vault.AetherComp?.IsOperatingNow != true) continue;
                int d = billGiver.Position.DistanceToSquared(vault.Position);
                if (d <= maxDistSq && d < nearestDistSq)
                {
                    nearestDistSq = d;
                    nearest = vault;
                }
            }
            return nearest;
        }

        /// <summary>
        /// Attempts to satisfy a bill's missing ingredients by pulling matching items from remote pressurized
        /// Aether Vaults on the serving vault's AetherPipeNetwork for the standard Aether transfer fee.
        /// Returns true if at least one ingredient item was pulled into the local vault.
        /// </summary>
        public static bool TryPullBillIngredients(Bill bill, Pawn pawn, Thing billGiver)
        {
            if (bill?.recipe?.ingredients == null || billGiver == null || !billGiver.Spawned || billGiver.Map == null)
                return false;

            Building_AetherStorage localVault = FindServingVaultForWorkbench(billGiver);
            if (localVault == null || localVault.AetherComp?.IsOperatingNow != true)
                return false;

            List<Building_AetherStorage> remotes = GetLinkedPressurizedVaults(localVault, excludeVault: localVault);
            if (remotes.Count == 0)
                return false;

            // Only attempt pull if the local vault is within the bill's allowed ingredient search radius
            if (localVault.Position.DistanceTo(billGiver.Position) > bill.ingredientSearchRadius)
                return false;

            int totalPulled = 0;
            for (int i = 0; i < bill.recipe.ingredients.Count; i++)
            {
                IngredientCount ing = bill.recipe.ingredients[i];
                if (ing == null || ing.GetBaseCount() <= 0f) continue;

                // Find a matching remote item and pull enough for the recipe
                bool foundRemote = false;
                for (int r = 0; r < remotes.Count && !foundRemote; r++)
                {
                    Building_AetherStorage rv = remotes[r];
                    if (rv.AetherComp?.IsOperatingNow != true) continue;
                    List<Thing> things = rv.Map.thingGrid.ThingsListAtFast(rv.Position);
                    for (int ti = 0; ti < things.Count; ti++)
                    {
                        Thing t = things[ti];
                        if (t == null || t.Destroyed || !t.Spawned || t.def.category != ThingCategory.Item) continue;
                        if (pawn != null && t.IsForbidden(pawn)) continue;
                        if (!ing.filter.Allows(t)) continue;
                        if (!bill.ingredientFilter.Allows(t)) continue;
                        if (!bill.IsFixedOrAllowedIngredient(t)) continue;

                        int needed = Mathf.CeilToInt(ing.CountRequiredOfFor(t.def, bill.recipe, bill));
                        if (needed <= 0) continue;

                        // Check if local vault already has enough of this def
                        int localHas = CountMatchingInVault(localVault, t.def, t.Stuff, ing, bill, pawn);
                        if (localHas >= needed)
                        {
                            foundRemote = true;
                            break;
                        }

                        int missing = needed - localHas;
                        var res = TryPullItemsToVault(
                            localVault,
                            t.def,
                            t.Stuff,
                            missing,
                            out int moved,
                            out _,
                            extraValidator: cand =>
                                (pawn == null || !cand.IsForbidden(pawn))
                                && ing.filter.Allows(cand)
                                && bill.ingredientFilter.Allows(cand)
                                && bill.IsFixedOrAllowedIngredient(cand));
                        if (res == AetherTransferResult.Success && moved > 0)
                        {
                            totalPulled += moved;
                            foundRemote = true;
                            break;
                        }
                    }
                }
            }

            return totalPulled > 0;
        }

        private static int CountMatchingInVault(Building_AetherStorage vault, ThingDef def, ThingDef stuff, IngredientCount ing, Bill bill, Pawn pawn)
        {
            int count = 0;
            List<Thing> things = vault.Map.thingGrid.ThingsListAtFast(vault.Position);
            for (int i = 0; i < things.Count; i++)
            {
                Thing t = things[i];
                if (t == null || t.Destroyed || t.def != def || t.Stuff != stuff) continue;
                if (pawn != null && t.IsForbidden(pawn)) continue;
                if (!ing.filter.Allows(t) || !bill.ingredientFilter.Allows(t) || !bill.IsFixedOrAllowedIngredient(t)) continue;
                count += t.stackCount;
            }
            return count;
        }
    }
}
