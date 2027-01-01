using System.Collections.Generic;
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
    /// Enforces safe depressurization deposit rules on Aether Vaults:
    /// existing items stay safely inside, but new stacks beyond unpoweredMaxStacks wait until pressurized.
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
            if (__instance is Building_AetherStorageTerminal term && term.AutoDeposit
                && t != null && t.Spawned && t.Map != null
                && t.Position.GetEdifice(t.Map) is Building_AetherStorage srcVault
                && srcVault.AetherComp?.IsOperatingNow == true
                && AetherVaultNetwork.GetLinkedPressurizedVaults(term).Contains(srcVault))
            {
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
