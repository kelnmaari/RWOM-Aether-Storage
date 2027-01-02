using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using TorannMagic.AetherFlow;
using Verse;

namespace TorannMagic.AetherStorage
{
    public sealed class AetherStorageMod : Mod
    {
        public AetherStorageMod(ModContentPack content) : base(content)
        {
        }
    }

    [StaticConstructorOnStartup]
    public static class AetherStorageStartup
    {
        public static readonly string[] RegisteredDefNames =
        {
            "TM_AS_Vault_32",
            "TM_AS_Vault_64",
            "TM_AS_Vault_128",
            "TM_AS_Vault_256",
            "TM_AS_Vault_512",
            "TM_AS_WallTerminal"
        };

        private static bool initialized;

        static AetherStorageStartup()
        {
            EnsureInitialized();
        }

        public static void EnsureInitialized()
        {
            if (initialized) return;
            initialized = true;

            for (int i = 0; i < RegisteredDefNames.Length; i++)
                AetherFlowToggleUtility.RegisterExternalAetherDef(RegisteredDefNames[i]);

            var harmony = new Harmony("huginn.rwom.aetherstorage");
            harmony.PatchAll(typeof(AetherStorageStartup).Assembly);

            try
            {
                AetherStorageCompat_HaulersDream.TryPatch(harmony);
            }
            catch (Exception ex)
            {
                Log.Warning($"[RWoM Aether Storage] Optional Hauler's Dream compatibility patch failed: {ex.Message}");
            }
        }

        // Tracks which pressurized Aether Vault an unspawned (carried / inventory / split) item came from
        // so terminal anti-loop checks remain effective during CarryHauledThingToCell re-routing,
        // Hauler's Dream BulkHaul/UnloadInventory, and PlaceHauledThingInCell fallbacks.
        private static readonly ConditionalWeakTable<Thing, Building_AetherStorage> VaultOrigins =
            new ConditionalWeakTable<Thing, Building_AetherStorage>();

        public static void RecordVaultOrigin(Thing t, Building_AetherStorage vault)
        {
            if (t == null || vault == null) return;
            VaultOrigins.Remove(t);
            VaultOrigins.Add(t, vault);
        }

        public static void ClearVaultOrigin(Thing t)
        {
            if (t == null) return;
            VaultOrigins.Remove(t);
        }

        public static Building_AetherStorage GetSourcePressurizedVault(Thing t)
        {
            if (t == null) return null;
            if (t.Spawned && t.Map != null)
            {
                if (t.Position.GetEdifice(t.Map) is Building_AetherStorage v && v.AetherComp?.IsOperatingNow == true)
                    return v;
                return null;
            }
            if (VaultOrigins.TryGetValue(t, out Building_AetherStorage origin)
                && origin != null
                && !origin.Destroyed
                && origin.Spawned
                && origin.AetherComp?.IsOperatingNow == true)
            {
                return origin;
            }
            return null;
        }

        public static bool ShouldRejectTerminalDeposit(Building_AetherStorageTerminal term, Thing t)
        {
            if (term == null || !term.AutoDeposit || t == null) return false;
            Building_AetherStorage srcVault = GetSourcePressurizedVault(t);
            if (srcVault == null || srcVault.Map != term.Map) return false;
            return AetherVaultNetwork.GetLinkedPressurizedVaults(term).Contains(srcVault);
        }

        public static bool HasWallTerminalAt(IntVec3 cell, Map map)
        {
            if (map == null || !cell.InBounds(map)) return false;
            List<Thing> things = map.thingGrid.ThingsListAtFast(cell);
            for (int i = 0; i < things.Count; i++)
            {
                if (things[i] is Building_AetherStorageTerminal)
                    return true;
            }
            return false;
        }

        public static bool IsPressurizedAetherVaultAt(IntVec3 cell, Map map)
        {
            if (map == null || !cell.InBounds(map)) return false;
            Building edifice = cell.GetEdifice(map);
            return edifice is Building_AetherStorage vault && vault.AetherComp?.IsOperatingNow == true;
        }

        public static bool IsInPressurizedAetherVault(Thing t)
        {
            if (t == null || !t.Spawned || t.Map == null) return false;
            return IsPressurizedAetherVaultAt(t.Position, t.Map);
        }

        public static void EnsureFrameStorageSettings(Frame frame)
        {
            if (frame == null || frame.storageSettings != null) return;
            if (frame.def?.entityDefToBuild is ThingDef buildDef
                && buildDef.thingClass != null
                && (typeof(Building_AetherStorage).IsAssignableFrom(buildDef.thingClass)
                    || typeof(Building_AetherStorageTerminal).IsAssignableFrom(buildDef.thingClass)))
            {
                var settings = new StorageSettings();
                if (buildDef.building?.defaultStorageSettings != null)
                    settings.CopyFrom(buildDef.building.defaultStorageSettings);
                frame.storageSettings = settings;
            }
        }

        private static readonly string[] VaultTierPrefixes =
        {
            "TM_AS_Vault_512",
            "TM_AS_Vault_256",
            "TM_AS_Vault_128",
            "TM_AS_Vault_64",
            "TM_AS_Vault_32"
        };

        /// <summary>
        /// Parses ThingIDs for TM_AS_Vault_32/64/128/256/512 safely.
        /// Vault defNames end in digits, so vanilla ThingID concatenation (defName + thingIDNumber)
        /// causes RimWorld's trailing-digit regex to prepend the tier digits on every load/save cycle,
        /// eventually overflowing Int32 and breaking CrossRefHandler load IDs (e.g. /storageGroup).
        /// </summary>
        public static bool TryParseVaultThingID(string thingID, out int idNumber)
        {
            idNumber = 0;
            if (string.IsNullOrEmpty(thingID) || !thingID.StartsWith("TM_AS_Vault_", StringComparison.Ordinal))
                return false;

            for (int i = 0; i < VaultTierPrefixes.Length; i++)
            {
                string prefix = VaultTierPrefixes[i];
                if (!thingID.StartsWith(prefix, StringComparison.Ordinal))
                    continue;

                if (thingID.Length == prefix.Length)
                {
                    idNumber = 0;
                    return true;
                }

                string rest = thingID.Substring(prefix.Length);
                if (rest[0] == '_')
                {
                    if (int.TryParse(rest.Substring(1), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int sepId))
                    {
                        idNumber = sepId;
                        return true;
                    }
                    return false;
                }

                string tierDigits = prefix.Substring("TM_AS_Vault_".Length);
                // Strip the defName's own tier digits once, and keep stripping repeated tier prefixes
                // if a legacy save already overflowed Int32 (e.g. TM_AS_Vault_5125125120 -> 5120).
                while (rest.Length > 0)
                {
                    if (int.TryParse(rest, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int parsed))
                    {
                        idNumber = parsed;
                        return true;
                    }
                    if (rest.Length > tierDigits.Length && rest.StartsWith(tierDigits, StringComparison.Ordinal))
                    {
                        rest = rest.Substring(tierDigits.Length);
                        continue;
                    }
                    break;
                }
                return false;
            }
            return false;
        }
    }

    /// <summary>
    /// Separates the numeric defName suffix from thingIDNumber for Aether Vaults
    /// (e.g. "TM_AS_Vault_512_585439") so RimWorld's trailing-digit ThingID parser
    /// is idempotent across save/load cycles and never overflows Int32.
    /// </summary>
    [HarmonyPatch(typeof(Thing), nameof(Thing.ThingID), MethodType.Getter)]
    public static class Patch_Thing_GetThingID_AetherVault
    {
        public static bool Prefix(Thing __instance, ref string __result)
        {
            if (__instance is Building_AetherStorage && __instance.def != null && __instance.def.HasThingIDNumber)
            {
                __result = __instance.def.defName + "_" + __instance.thingIDNumber;
                return false;
            }
            return true;
        }
    }

    [HarmonyPatch(typeof(Thing), nameof(Thing.IDNumberFromThingID))]
    public static class Patch_Thing_IDNumberFromThingID_AetherVault
    {
        public static bool Prefix(string thingID, ref int __result)
        {
            if (AetherStorageStartup.TryParseVaultThingID(thingID, out int idNumber))
            {
                __result = idNumber;
                return false;
            }
            return true;
        }
    }

    /// <summary>
    /// Legacy-save migration guard: frames created before TM_AS_WallTerminal had
    /// blueprintClass=Blueprint_Storage have frame.storageSettings == null, which crashes
    /// Frame.CompleteConstruction (CopyFrom(null)) and Frame.Destroy auto-rebuild with NRE.
    /// </summary>
    [HarmonyPatch(typeof(Frame), nameof(Frame.CompleteConstruction))]
    public static class Patch_Frame_CompleteConstruction_EnsureStorageSettings
    {
        public static void Prefix(Frame __instance)
        {
            AetherStorageStartup.EnsureFrameStorageSettings(__instance);
        }
    }

    [HarmonyPatch(typeof(Frame), nameof(Frame.Destroy))]
    public static class Patch_Frame_Destroy_EnsureStorageSettings
    {
        public static void Prefix(Frame __instance)
        {
            AetherStorageStartup.EnsureFrameStorageSettings(__instance);
        }
    }

    /// <summary>
    /// Prevents rendering 32–512 stacked items directly on top of the Aether Vault tile
    /// when hideStoredItems is enabled (keeps FPS smooth and vault art readable).
    /// </summary>
    [HarmonyPatch(typeof(Thing), nameof(Thing.DynamicDrawPhaseAt))]
    public static class Patch_Thing_HideInAetherVault
    {
        public static bool Prefix(Thing __instance)
        {
            if (__instance == null || __instance.def.category != ThingCategory.Item || !__instance.Spawned || __instance.Map == null)
                return true;

            Building edifice = __instance.Position.GetEdifice(__instance.Map);
            if (edifice is Building_AetherStorage vault && vault.AetherComp?.HideStoredItems == true)
                return false;

            return true;
        }
    }

    /// <summary>
    /// Also skips printing stored items into the static map mesh layer when hideStoredItems is enabled.
    /// </summary>
    [HarmonyPatch(typeof(Thing), nameof(Thing.Print))]
    public static class Patch_Thing_PrintHideInAetherVault
    {
        public static bool Prefix(Thing __instance)
        {
            if (__instance == null || __instance.def.category != ThingCategory.Item || !__instance.Spawned || __instance.Map == null)
                return true;

            Building edifice = __instance.Position.GetEdifice(__instance.Map);
            if (edifice is Building_AetherStorage vault && vault.AetherComp?.HideStoredItems == true)
                return false;

            return true;
        }
    }

    /// <summary>
    /// Hides floating stack-count number labels over stored items when hideStoredItems is enabled.
    /// </summary>
    [HarmonyPatch(typeof(Thing), nameof(Thing.DrawGUIOverlay))]
    public static class Patch_Thing_DrawGUIOverlayHideInAetherVault
    {
        public static bool Prefix(Thing __instance)
        {
            if (__instance == null || __instance.def.category != ThingCategory.Item || !__instance.Spawned || __instance.Map == null)
                return true;

            Building edifice = __instance.Position.GetEdifice(__instance.Map);
            if (edifice is Building_AetherStorage vault && vault.AetherComp?.HideStoredItems == true)
                return false;

            return true;
        }
    }

    /// <summary>
    /// Tracks pressurized Aether Vault origins across DeSpawn, SplitOff, and SpawnSetup
    /// so carried/inventory items retain anti-loop metadata until placed on a non-vault tile.
    /// </summary>
    [HarmonyPatch(typeof(Thing), nameof(Thing.DeSpawn))]
    public static class Patch_Thing_DeSpawn_RecordVaultOrigin
    {
        public static void Prefix(Thing __instance)
        {
            if (__instance == null || __instance.def.category != ThingCategory.Item || !__instance.Spawned || __instance.Map == null)
                return;
            if (__instance.Position.GetEdifice(__instance.Map) is Building_AetherStorage vault && vault.AetherComp?.IsOperatingNow == true)
                AetherStorageStartup.RecordVaultOrigin(__instance, vault);
        }
    }

    [HarmonyPatch(typeof(Thing), nameof(Thing.SplitOff))]
    public static class Patch_Thing_SplitOff_PropagateVaultOrigin
    {
        public static void Postfix(Thing __instance, Thing __result)
        {
            if (__instance == null || __result == null || __result == __instance || __instance.def.category != ThingCategory.Item)
                return;
            Building_AetherStorage srcVault = AetherStorageStartup.GetSourcePressurizedVault(__instance);
            if (srcVault != null)
                AetherStorageStartup.RecordVaultOrigin(__result, srcVault);
        }
    }

    [HarmonyPatch(typeof(Thing), nameof(Thing.SpawnSetup))]
    public static class Patch_Thing_SpawnSetup_ClearVaultOrigin
    {
        public static void Postfix(Thing __instance, Map map)
        {
            if (__instance == null || __instance.def.category != ThingCategory.Item || map == null || !__instance.Spawned)
                return;
            if (!(__instance.Position.GetEdifice(map) is Building_AetherStorage))
                AetherStorageStartup.ClearVaultOrigin(__instance);
        }
    }

    /// <summary>
    /// Enforces safe depressurization deposit rules on Aether Vaults and anti-loop rules on Wall Terminals
    /// in Building_Storage.Accepts.
    /// </summary>
    [HarmonyPatch(typeof(Building_Storage), nameof(Building_Storage.Accepts))]
    public static class Patch_BuildingStorage_AetherVaultAccepts
    {
        public static void Postfix(Building_Storage __instance, Thing t, ref bool __result)
        {
            if (!__result)
                return;

            if (__instance is Building_AetherStorage vault)
            {
                // Original Building_Storage.Accepts already passed; check only vault-specific deposit limits.
                if (!vault.CanAcceptAdditionalDeposit(t))
                    __result = false;
                return;
            }

            // Prevent infinite hauling/Aether-fee loops: never haul an item FROM a pressurized vault
            // straight into an auto-depositing Wall Access Terminal on the same Aether pipe network.
            if (__instance is Building_AetherStorageTerminal term
                && AetherStorageStartup.ShouldRejectTerminalDeposit(term, t))
            {
                __result = false;
            }
        }
    }

    /// <summary>
    /// RimWorld's StoreUtility.TryFindBestBetterStoreCellForWorker only checks SlotGroup.Settings.AllowedToAccept(t)
    /// and IsGoodStoreCell(...), never Building_Storage.Accepts(t). Without this check, pawns repeatedly start
    /// HaulToCell jobs into a terminal (or depressurized vault), immediately fail IsValidStorageFor on pickup,
    /// and retry in an infinite 10-jobs-per-tick loop.
    /// </summary>
    [HarmonyPatch(typeof(StoreUtility), nameof(StoreUtility.IsGoodStoreCell))]
    public static class Patch_StoreUtility_IsGoodStoreCell_AetherStorage
    {
        public static void Postfix(IntVec3 c, Map map, Thing t, ref bool __result)
        {
            if (!__result || map == null || t == null)
                return;

            SlotGroup sg = map.haulDestinationManager?.SlotGroupAt(c);
            if (sg?.parent is Building_AetherStorage vault)
            {
                if (!vault.CanAcceptAdditionalDeposit(t))
                    __result = false;
            }
            else if (sg?.parent is Building_AetherStorageTerminal term)
            {
                if (AetherStorageStartup.ShouldRejectTerminalDeposit(term, t))
                    __result = false;
            }
        }
    }

    // ==================== STASIS PRESERVATION (ROOF / NO ROT / NO HATCHING) ====================

    /// <summary>
    /// Treats cells occupied by a pressurized Aether Vault as sheltered/roofed against outdoor weathering.
    /// </summary>
    [HarmonyPatch(typeof(SteadyEnvironmentEffects), nameof(SteadyEnvironmentEffects.ProtectedByEdifice))]
    public static class Patch_SteadyEnv_ProtectedByAetherVault
    {
        public static void Postfix(IntVec3 c, Map map, ref bool __result)
        {
            if (!__result && AetherStorageStartup.IsPressurizedAetherVaultAt(c, map))
                __result = true;
        }
    }

    /// <summary>
    /// Guarantees zero environmental deterioration (rain, outdoors, unroofed, water) for items in a pressurized Aether Vault.
    /// </summary>
    [HarmonyPatch(typeof(SteadyEnvironmentEffects), nameof(SteadyEnvironmentEffects.FinalDeteriorationRate),
        new[] { typeof(Thing), typeof(List<string>) })]
    public static class Patch_SteadyEnv_FinalDeteriorationRateShort
    {
        public static void Postfix(Thing t, List<string> reasons, ref float __result)
        {
            if (__result > 0f && AetherStorageStartup.IsInPressurizedAetherVault(t))
            {
                __result = 0f;
                reasons?.Clear();
            }
        }
    }

    [HarmonyPatch(typeof(SteadyEnvironmentEffects), nameof(SteadyEnvironmentEffects.FinalDeteriorationRate),
        new[] { typeof(Thing), typeof(bool), typeof(bool), typeof(TerrainDef), typeof(List<string>) })]
    public static class Patch_SteadyEnv_FinalDeteriorationRateFull
    {
        public static void Postfix(Thing t, List<string> reasons, ref float __result)
        {
            if (__result > 0f && AetherStorageStartup.IsInPressurizedAetherVault(t))
            {
                __result = 0f;
                reasons?.Clear();
            }
        }
    }

    /// <summary>
    /// Completely halts rot progression for food, perishables, AND corpses stored inside a pressurized Aether Vault.
    /// </summary>
    [HarmonyPatch(typeof(CompRottable), "TickInterval")]
    public static class Patch_CompRottable_AetherVaultStasisTick
    {
        public static bool Prefix(CompRottable __instance)
        {
            if (AetherStorageStartup.IsInPressurizedAetherVault(__instance?.parent))
                return false;
            return true;
        }
    }

    [HarmonyPatch(typeof(CompRottable), "ShouldTakeRotDamage")]
    public static class Patch_CompRottable_AetherVaultNoRotDamage
    {
        public static void Postfix(CompRottable __instance, ref bool __result)
        {
            if (__result && AetherStorageStartup.IsInPressurizedAetherVault(__instance?.parent))
                __result = false;
        }
    }

    [HarmonyPatch(typeof(CompRottable), nameof(CompRottable.TicksUntilRotAtCurrentTemp), MethodType.Getter)]
    public static class Patch_CompRottable_AetherVaultFrozenEstimate
    {
        public static void Postfix(CompRottable __instance, ref int __result)
        {
            if (__result < int.MaxValue && AetherStorageStartup.IsInPressurizedAetherVault(__instance?.parent))
                __result = int.MaxValue;
        }
    }

    /// <summary>
    /// Completely pauses incubation/gestation progress of fertilized eggs inside a pressurized Aether Vault.
    /// </summary>
    [HarmonyPatch(typeof(CompHatcher), nameof(CompHatcher.CompTick))]
    public static class Patch_CompHatcher_AetherVaultStasisTick
    {
        public static bool Prefix(CompHatcher __instance)
        {
            if (AetherStorageStartup.IsInPressurizedAetherVault(__instance?.parent))
                return false;
            return true;
        }
    }

    /// <summary>
    /// Safety guard blocking hatching while a fertilized egg sits inside a pressurized Aether Vault.
    /// </summary>
    [HarmonyPatch(typeof(CompHatcher), nameof(CompHatcher.Hatch))]
    public static class Patch_CompHatcher_AetherVaultBlockHatch
    {
        public static bool Prefix(CompHatcher __instance)
        {
            if (AetherStorageStartup.IsInPressurizedAetherVault(__instance?.parent))
                return false;
            return true;
        }
    }

    /// <summary>
    /// Prevents fertilized eggs and temperature-sensitive items from ruining due to heat/cold inside a pressurized Aether Vault.
    /// </summary>
    [HarmonyPatch(typeof(CompTemperatureRuinable), nameof(CompTemperatureRuinable.CompTick))]
    public static class Patch_CompTempRuinable_AetherVaultTick
    {
        public static bool Prefix(CompTemperatureRuinable __instance)
        {
            if (AetherStorageStartup.IsInPressurizedAetherVault(__instance?.parent))
                return false;
            return true;
        }
    }

    [HarmonyPatch(typeof(CompTemperatureRuinable), nameof(CompTemperatureRuinable.CompTickRare))]
    public static class Patch_CompTempRuinable_AetherVaultTickRare
    {
        public static bool Prefix(CompTemperatureRuinable __instance)
        {
            if (AetherStorageStartup.IsInPressurizedAetherVault(__instance?.parent))
                return false;
            return true;
        }
    }

    // ==================== LINKED AETHER VAULT NETWORK (WORKBENCH BILL ACCESS) ====================

    /// <summary>
    /// When a bill cannot find enough local ingredients, attempts to pull missing items
    /// from remote pressurized Aether Vaults sharing the same AetherPipeNetwork for an Aether fee,
    /// then re-runs vanilla ingredient lookup once so reservations/jobs remain 100% native.
    /// </summary>
    [HarmonyPatch(typeof(WorkGiver_DoBill), "TryFindBestBillIngredients")]
    public static class Patch_WorkGiver_DoBill_AetherVaultPull
    {
        [System.ThreadStatic]
        private static bool inPullRetry;

        public static void Postfix(
            Bill bill,
            Pawn pawn,
            Thing billGiver,
            List<ThingCount> chosen,
            List<IngredientCount> missingIngredients,
            ref bool __result)
        {
            if (__result || inPullRetry) return;
            if (bill == null || billGiver == null || !billGiver.Spawned || billGiver.Map == null) return;

            try
            {
                if (!AetherVaultNetwork.TryPullBillIngredients(bill, pawn, billGiver))
                    return;

                inPullRetry = true;
                chosen?.Clear();
                missingIngredients?.Clear();
                var method = AccessTools.Method(typeof(WorkGiver_DoBill), "TryFindBestBillIngredients");
                if (method != null)
                {
                    object[] args = { bill, pawn, billGiver, chosen, missingIngredients };
                    __result = (bool)method.Invoke(null, args);
                }
            }
            finally
            {
                inPullRetry = false;
            }
        }
    }
}
