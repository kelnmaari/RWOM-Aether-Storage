using RimWorld;
using TorannMagic.AetherFlow;
using UnityEngine;
using Verse;

namespace TorannMagic.AetherStorage
{
    public class CompProperties_AetherStorage : CompProperties
    {
        public int baseMaxStacks = 32;
        public int unpoweredMaxStacks = 3;
        public float maxBufferUnits = 40f;
        public float baseDrainPerSecond = 0.04f;
        public float standbyDrainFraction = 0.25f;
        public float minOperatingUnits = 0.20f;
        public float initialBufferUnits = 0f;
        public int impurityPulseIntervalTicks = 600;
        public bool emitImpurityWhenPressurized = true;
        public bool hideStoredItems = true;
        public bool updateGlowerTint = true;
        public bool allowAmbientTrickle = false;
        public float ambientTrickleMinDensity = 0.50f;
        public float ambientTricklePerSecond = 0.03f;

        public CompProperties_AetherStorage()
        {
            compClass = typeof(CompAetherStorage);
        }
    }

    /// <summary>
    /// Pressurized Aether pipe consumer backing RWoM Aether Storage vaults.
    /// Completely independent of CompPowerTrader (Solar-Flare and EMP immune).
    /// Safe depressurization: existing stored stacks remain intact and withdrawable when Aether drops.
    /// </summary>
    public sealed class CompAetherStorage : ThingComp, IAetherPipeConsumer, IThingGlower
    {
        private const float SwitchTransitionRatio = 0.35f;

        private float bufferedUnits;
        private int activeImpuritySlot = -1;
        private int pulseAccumTicks;
        private bool wasOperating;
        private int lastGlowerSlot = -99;
        private CompGlower cachedGlower;
        private bool hideStoredItemsRuntime;
        private bool hidePreferenceInitialized;
        private bool showFreeSlotsOverlay = true;

        public CompProperties_AetherStorage Props => (CompProperties_AetherStorage)props;
        public float BufferedUnits => bufferedUnits;
        public int ActiveImpuritySlot => activeImpuritySlot;
        public bool HideStoredItems => hidePreferenceInitialized ? hideStoredItemsRuntime : Props.hideStoredItems;
        public bool ShowFreeSlotsOverlay
        {
            get => showFreeSlotsOverlay;
            set => showFreeSlotsOverlay = value;
        }
        public AetherStorageImpurityEffect CurrentEffect => AetherStorageImpurityProfile.Get(activeImpuritySlot);

        public bool IsSwitchedOn =>
            parent != null
            && !parent.IsBrokenDown()
            && FlickUtility.WantsToBeOn(parent);

        public bool HasSufficientAether => bufferedUnits >= Props.minOperatingUnits;

        public bool IsOperatingNow =>
            AetherFlowToggleUtility.IsEnabled
            && parent != null
            && parent.Spawned
            && IsSwitchedOn
            && HasSufficientAether;

        public bool CanAcceptFromPipe =>
            AetherFlowToggleUtility.IsEnabled
            && parent != null
            && parent.Spawned
            && !parent.IsBrokenDown()
            && bufferedUnits < Props.maxBufferUnits - 0.05f;

        public int EffectiveMaxStacks
        {
            get
            {
                if (!IsOperatingNow)
                    return Mathf.Max(1, Props.unpoweredMaxStacks);
                float mult = CurrentEffect.CapacityMult;
                if (Mathf.Approximately(mult, 1f))
                    return Mathf.Max(1, Props.baseMaxStacks);
                return Mathf.Max(Props.baseMaxStacks, Mathf.RoundToInt(Props.baseMaxStacks * mult));
            }
        }

        public float EffectiveRotRateMultiplier => IsOperatingNow ? 0f : 1f;
        public bool BlocksHatching => IsOperatingNow;
        public bool ProtectsFromDeterioration => IsOperatingNow;
        public bool ProtectsFromTemperatureRuin => IsOperatingNow;

        /// <summary>
        /// Surplus Aether available to pay for cross-vault transfers without dropping below minOperatingUnits
        /// (so transfers can never accidentally depressurize a vault and break stasis).
        /// </summary>
        public float AvailableTransferAether =>
            IsOperatingNow ? Mathf.Max(0f, bufferedUnits - Props.minOperatingUnits) : 0f;

        /// <summary>
        /// Atomically deducts up to <paramref name="amount"/> surplus Aether above minOperatingUnits.
        /// Returns false without modifying the buffer if insufficient surplus Aether is present.
        /// </summary>
        public bool TryConsumeTransferFee(float amount)
        {
            if (amount <= 0.0001f) return IsOperatingNow;
            if (!IsOperatingNow) return false;
            float spare = bufferedUnits - Props.minOperatingUnits;
            if (spare + 0.0001f < amount) return false;
            bufferedUnits = Mathf.Max(Props.minOperatingUnits, bufferedUnits - amount);
            SyncGlower(force: false);
            return true;
        }

        public override void PostSpawnSetup(bool respawningAfterLoad)
        {
            base.PostSpawnSetup(respawningAfterLoad);
            cachedGlower = parent.GetComp<CompGlower>();
            if (!hidePreferenceInitialized)
            {
                hideStoredItemsRuntime = Props.hideStoredItems;
                hidePreferenceInitialized = true;
            }
            if (!respawningAfterLoad && Props.initialBufferUnits > 0f && bufferedUnits <= 0.001f)
            {
                bufferedUnits = Mathf.Min(Props.maxBufferUnits, Props.initialBufferUnits);
            }
            SyncGlower(force: true);
        }

        public float AcceptFluidFromPipe(int impuritySlot, float offeredPipeUnits)
        {
            if (!CanAcceptFromPipe || offeredPipeUnits <= 0.0001f) return 0f;
            if (bufferedUnits > 0.5f && activeImpuritySlot != impuritySlot)
            {
                if (bufferedUnits > Props.maxBufferUnits * SwitchTransitionRatio)
                    return 0f;
            }
            activeImpuritySlot = impuritySlot;
            float space = Mathf.Max(0f, Props.maxBufferUnits - bufferedUnits);
            float take = Mathf.Min(offeredPipeUnits, space);
            bufferedUnits += take;
            SyncGlower(force: false);
            return take;
        }

        public void SetBufferForTesting(float units, int impuritySlot = -1)
        {
            bufferedUnits = Mathf.Clamp(units, 0f, Props.maxBufferUnits);
            activeImpuritySlot = impuritySlot;
            SyncGlower(force: true);
        }

        public bool ShouldBeLitNow() => IsOperatingNow;

        public override void CompTick()
        {
            base.CompTick();
            if (parent == null || !parent.Spawned || parent.Map == null) return;
            if (parent.IsHashIntervalTick(60))
                StepConsumption(60);
        }

        public override void CompTickRare()
        {
            base.CompTickRare();
            if (parent == null || !parent.Spawned || parent.Map == null) return;
            if (parent.def.tickerType == TickerType.Rare)
                StepConsumption(GenTicks.TickRareInterval);
        }

        /// <summary>
        /// Advances pressurized Aether drain proportional to stored-stack load and handles impurity pulses.
        /// Safe to call directly from headless regression tests.
        /// </summary>
        public bool StepConsumption(int ticks, MapComponent_AetherFlow aetherCompOverride = null)
        {
            if (ticks <= 0) return IsOperatingNow;
            if (!AetherFlowToggleUtility.IsEnabled || parent == null || !IsSwitchedOn)
            {
                SyncGlower(force: false);
                return false;
            }

            float seconds = ticks / 60f;
            MapComponent_AetherFlow flowComp = aetherCompOverride ?? (parent.Map != null ? MapComponent_AetherFlow.For(parent.Map) : null);

            if (Props.allowAmbientTrickle && flowComp != null && bufferedUnits < Props.maxBufferUnits * 0.5f && flowComp.GetPipeNetworkFor(parent) == null)
            {
                if (flowComp.TrySampleLocalCellDensityFast(parent.Position, out float localDensity) && localDensity >= Props.ambientTrickleMinDensity)
                {
                    float want = Mathf.Min(Props.ambientTricklePerSecond * seconds, Props.maxBufferUnits - bufferedUnits);
                    float drawn = flowComp.TryConsumeAetherAt(parent.Position, want);
                    if (drawn > 0.0001f)
                    {
                        if (bufferedUnits < 0.1f) activeImpuritySlot = -1;
                        bufferedUnits = Mathf.Min(Props.maxBufferUnits, bufferedUnits + drawn);
                    }
                }
            }

            bool operating = bufferedUnits >= Props.minOperatingUnits;
            if (operating)
            {
                int storedStacks = (parent as Building_AetherStorage)?.GetStoredStackCount() ?? 0;
                float loadRatio = Props.baseMaxStacks > 0
                    ? Mathf.Clamp01(storedStacks / (float)Props.baseMaxStacks)
                    : 0f;
                float drainFrac = Mathf.Lerp(Props.standbyDrainFraction, 1f, loadRatio);
                AetherStorageImpurityEffect eff = CurrentEffect;
                float drain = Props.baseDrainPerSecond * drainFrac * eff.DrainMult * seconds;
                bufferedUnits = Mathf.Max(0f, bufferedUnits - drain);
                if (bufferedUnits <= 0.001f)
                    bufferedUnits = 0f;

                if (storedStacks > 0 && Props.emitImpurityWhenPressurized && eff.Slot >= 0)
                {
                    pulseAccumTicks += ticks;
                    int interval = Mathf.Max(60, Props.impurityPulseIntervalTicks);
                    if (pulseAccumTicks >= interval)
                    {
                        pulseAccumTicks -= interval;
                        TriggerImpurityPulse(eff, flowComp);
                    }
                }
            }

            SyncGlower(force: false);
            return bufferedUnits >= Props.minOperatingUnits || operating;
        }

        private void TriggerImpurityPulse(AetherStorageImpurityEffect eff, MapComponent_AetherFlow flowComp)
        {
            if (parent?.Map == null || !parent.Spawned) return;
            if (eff.AmbientEmissionPerPulse > 0f && eff.Slot >= 0 && flowComp?.Solver != null)
            {
                int idx = flowComp.Solver.CellToIndex(parent.Position.x, parent.Position.z);
                if (idx >= 0)
                    flowComp.Solver.AddImpurityImmediate(idx, eff.Slot, eff.AmbientEmissionPerPulse);
            }
            if (eff.SparkChancePerPulse > 0f && Rand.Chance(eff.SparkChancePerPulse))
            {
                FleckMaker.ThrowMicroSparks(parent.DrawPos, parent.Map);
            }
        }

        private void SyncGlower(bool force)
        {
            if (parent == null || !parent.Spawned || parent.Map == null || cachedGlower == null) return;
            bool operating = IsOperatingNow;
            bool colorChanged = Props.updateGlowerTint && lastGlowerSlot != activeImpuritySlot;
            if (!force && operating == wasOperating && !colorChanged)
                return;

            wasOperating = operating;
            if (Props.updateGlowerTint && colorChanged)
            {
                lastGlowerSlot = activeImpuritySlot;
                Color c = CurrentEffect.GlowColor;
                cachedGlower.GlowColor = new ColorInt(
                    Mathf.RoundToInt(c.r * 255f),
                    Mathf.RoundToInt(c.g * 255f),
                    Mathf.RoundToInt(c.b * 255f),
                    0);
            }
            cachedGlower.UpdateLit(parent.Map);
        }

        public void ToggleHideStoredItems()
        {
            hideStoredItemsRuntime = !HideStoredItems;
            hidePreferenceInitialized = true;
            if (parent?.Map != null)
                parent.Map.mapDrawer.MapMeshDirty(parent.Position, MapMeshFlagDefOf.Things);
        }

        public override void PostDrawExtraSelectionOverlays()
        {
            base.PostDrawExtraSelectionOverlays();
            if (parent?.Map != null)
                MapComponent_AetherFlow.For(parent.Map)?.DrawPipeConduitHighlights();
        }

        public override string CompInspectStringExtra()
        {
            int storedStacks = (parent as Building_AetherStorage)?.GetStoredStackCount() ?? 0;
            long totalItems = (parent as Building_AetherStorage)?.GetTotalStoredItemCount() ?? 0L;
            int maxStacks = EffectiveMaxStacks;
            string fluid = AetherFluidUtility.GetSlotLabel(activeImpuritySlot);
            string statusKey = !AetherFlowToggleUtility.IsEnabled
                ? "TM_AS_Status_Disabled"
                : !IsSwitchedOn
                    ? "TM_AS_Status_Off"
                    : HasSufficientAether
                        ? "TM_AS_Status_Active"
                        : "TM_AS_Status_Unpressurized";

            string stackLine = "TM_AS_Inspect_Stacks".Translate(
                storedStacks,
                maxStacks,
                totalItems.ToString("N0"));
            string aetherLine = "TM_AS_Inspect_Aether".Translate(
                statusKey.TranslateSimple(),
                fluid,
                bufferedUnits.ToString("F1"),
                Props.maxBufferUnits.ToString("F0"),
                CurrentEffect.DescriptionKey.TranslateSimple());

            if (IsOperatingNow)
                return stackLine + "\n" + "TM_AS_Stasis_Active".TranslateSimple() + "\n" + aetherLine;
            if (storedStacks > Props.unpoweredMaxStacks)
                return stackLine + "\n" + "TM_AS_Depressurized_Holding".Translate(Props.unpoweredMaxStacks) + "\n" + aetherLine;
            return stackLine + "\n" + aetherLine;
        }

        public override void PostExposeData()
        {
            base.PostExposeData();
            Scribe_Values.Look(ref bufferedUnits, "TM_as_buffer", 0f);
            Scribe_Values.Look(ref activeImpuritySlot, "TM_as_slot", -1);
            Scribe_Values.Look(ref pulseAccumTicks, "TM_as_pulseAccum", 0);
            Scribe_Values.Look(ref hideStoredItemsRuntime, "TM_as_hideItems", Props.hideStoredItems);
            Scribe_Values.Look(ref hidePreferenceInitialized, "TM_as_hideInit", false);
            Scribe_Values.Look(ref showFreeSlotsOverlay, "TM_as_showFreeSlots", true);
        }
    }
}
