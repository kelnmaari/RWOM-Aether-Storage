using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace TorannMagic.AetherStorage
{
    /// <summary>
    /// Aether-powered high-capacity storage building holding 32, 64, 128, 256, or 512 stacks.
    /// Uses native Building_Storage + MaxItemsInCell for zero extra hauling-AI overhead,
    /// full compatibility with Adaptive Storage Framework, LWM's Deep Storage, Rimfined Storage,
    /// OgreStack, Stack XXL, and overflow-safe 64-bit item counts.
    /// </summary>
    [StaticConstructorOnStartup]
    public class Building_AetherStorage : Building_Storage
    {
        private static readonly Material BarFilledMat = SolidColorMaterials.SimpleSolidColorMaterial(new Color(0.28f, 0.78f, 1.00f));
        private static readonly Material BarLowMat = SolidColorMaterials.SimpleSolidColorMaterial(new Color(0.95f, 0.62f, 0.22f));
        private static readonly Material BarUnfilledMat = SolidColorMaterials.SimpleSolidColorMaterial(new Color(0.10f, 0.14f, 0.19f, 0.85f));
        private static readonly Material AetherFilledMat = SolidColorMaterials.SimpleSolidColorMaterial(new Color(0.42f, 0.94f, 0.88f));

        private CompAetherStorage cachedAetherComp;

        public CompAetherStorage AetherComp => cachedAetherComp ??= GetComp<CompAetherStorage>();

        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            base.SpawnSetup(map, respawningAfterLoad);
            cachedAetherComp = GetComp<CompAetherStorage>();
        }

        public override int MaxItemsInCell
        {
            get
            {
                CompAetherStorage comp = AetherComp;
                if (comp != null)
                    return comp.EffectiveMaxStacks;
                return base.MaxItemsInCell;
            }
        }

        /// <summary>
        /// Counts distinct item stacks currently stored on this vault's cells.
        /// </summary>
        public int GetStoredStackCount()
        {
            if (!Spawned || Map == null) return 0;
            int stacks = 0;
            CellRect rect = this.OccupiedRect();
            foreach (IntVec3 c in rect)
            {
                List<Thing> things = Map.thingGrid.ThingsListAtFast(c);
                for (int i = 0; i < things.Count; i++)
                {
                    Thing t = things[i];
                    if (t != null && t.def.category == ThingCategory.Item)
                        stacks++;
                }
            }
            return stacks;
        }

        /// <summary>
        /// Overflow-safe 64-bit total item count across all stacks (safe with OgreStack / Stack XXL multipliers).
        /// </summary>
        public long GetTotalStoredItemCount()
        {
            if (!Spawned || Map == null) return 0L;
            long total = 0L;
            CellRect rect = this.OccupiedRect();
            foreach (IntVec3 c in rect)
            {
                List<Thing> things = Map.thingGrid.ThingsListAtFast(c);
                for (int i = 0; i < things.Count; i++)
                {
                    Thing t = things[i];
                    if (t != null && t.def.category == ThingCategory.Item)
                        total += t.stackCount;
                }
            }
            return total;
        }

        public bool CanAcceptDeposit(Thing t)
        {
            // Check StorageSettings directly instead of base.Accepts(t): Harmony patches
            // Building_Storage.Accepts(Thing), so calling base.Accepts(t) here causes infinite recursion.
            if (t == null || settings == null || !settings.AllowedToAccept(t)) return false;
            return CanAcceptAdditionalDeposit(t);
        }

        internal bool CanAcceptAdditionalDeposit(Thing t)
        {
            if (t == null) return false;
            CompAetherStorage comp = AetherComp;
            if (comp == null || comp.IsOperatingNow)
                return true;

            // While depressurized: allow merging into an already-present compatible stack up to stackLimit,
            // or hauling new stacks only if below the unpowered shelf cap. Existing items remain intact.
            int stacks = GetStoredStackCount();
            if (stacks < comp.Props.unpoweredMaxStacks)
                return true;
            if (Spawned && Map != null)
            {
                List<Thing> things = Map.thingGrid.ThingsListAtFast(Position);
                for (int i = 0; i < things.Count; i++)
                {
                    if (things[i] != null && things[i].def == t.def && things[i].CanStackWith(t) && things[i].stackCount < things[i].def.stackLimit)
                        return true;
                }
            }
            return false;
        }

        public override IEnumerable<Gizmo> GetGizmos()
        {
            foreach (Gizmo g in base.GetGizmos())
                yield return g;

            CompAetherStorage comp = AetherComp;
            if (comp != null)
            {
                yield return new Command_Toggle
                {
                    defaultLabel = "TM_AS_ToggleHideItems".Translate(),
                    defaultDesc = "TM_AS_ToggleHideItemsDesc".Translate(),
                    icon = TexCommand.DesirePower,
                    isActive = () => comp.HideStoredItems,
                    toggleAction = comp.ToggleHideStoredItems
                };

                yield return new Command_Toggle_FreeSlots(this, comp);
            }
        }

        public static void SetAllFreeSlotsOverlayOnMap(Map map, bool show)
        {
            if (map?.listerBuildings?.allBuildingsColonist == null) return;
            var buildings = map.listerBuildings.allBuildingsColonist;
            for (int i = 0; i < buildings.Count; i++)
            {
                if (buildings[i] is Building_AetherStorage v && v.AetherComp != null)
                    v.AetherComp.ShowFreeSlotsOverlay = show;
            }
        }

        private sealed class Command_Toggle_FreeSlots : Command_Toggle
        {
            private readonly Building_AetherStorage vault;

            public Command_Toggle_FreeSlots(Building_AetherStorage vault, CompAetherStorage comp)
            {
                this.vault = vault;
                defaultLabel = "TM_AS_ToggleFreeSlots".Translate();
                defaultDesc = "TM_AS_ToggleFreeSlotsDesc".Translate();
                icon = TexCommand.GatherSpotActive;
                isActive = () => comp.ShowFreeSlotsOverlay;
                toggleAction = () => comp.ShowFreeSlotsOverlay = !comp.ShowFreeSlotsOverlay;
            }

            public override IEnumerable<FloatMenuOption> RightClickFloatMenuOptions
            {
                get
                {
                    if (vault?.Map == null) yield break;
                    Map map = vault.Map;
                    yield return new FloatMenuOption("TM_AS_FreeSlots_ShowAll".Translate(), () => SetAllFreeSlotsOverlayOnMap(map, true));
                    yield return new FloatMenuOption("TM_AS_FreeSlots_HideAll".Translate(), () => SetAllFreeSlotsOverlayOnMap(map, false));
                }
            }
        }

        public override void DrawGUIOverlay()
        {
            base.DrawGUIOverlay();
            if (!Spawned || Map == null) return;
            if (Find.CameraDriver != null && Find.CameraDriver.CurrentZoom > CameraZoomRange.Middle)
                return;

            CompAetherStorage comp = AetherComp;
            if (comp == null || !comp.ShowFreeSlotsOverlay) return;

            int maxStacks = Mathf.Max(1, comp.EffectiveMaxStacks);
            int usedStacks = GetStoredStackCount();
            int freeStacks = Mathf.Max(0, maxStacks - usedStacks);

            Vector2 screenPos = GenMapUI.LabelDrawPosFor(this, 0.62f);
            string label = freeStacks.ToString();

            GameFont prevFont = Text.Font;
            TextAnchor prevAnchor = Text.Anchor;
            Color prevColor = GUI.color;

            Text.Font = GameFont.Tiny;
            Vector2 textSize = Text.CalcSize(label);
            float padX = 5f;
            float w = Mathf.Max(22f, textSize.x + padX * 2f);
            float h = 16f;
            Rect pill = new Rect(screenPos.x - w * 0.5f, screenPos.y - h * 0.5f, w, h);

            Color accent;
            if (freeStacks == 0)
                accent = new Color(0.98f, 0.36f, 0.34f, 0.95f);
            else if (comp.IsOperatingNow)
                accent = new Color(0.36f, 0.94f, 1.00f, 0.95f);
            else
                accent = new Color(0.96f, 0.64f, 0.24f, 0.92f);

            // Soft aetheric outer glow
            Rect glow = pill.ExpandedBy(1.5f);
            Widgets.DrawBoxSolid(glow, new Color(accent.r, accent.g, accent.b, 0.18f));
            // Dark slate inner backing
            Widgets.DrawBoxSolid(pill, new Color(0.05f, 0.10f, 0.16f, 0.80f));
            // Crisp glowing border
            GUI.color = new Color(accent.r, accent.g, accent.b, 0.72f);
            Widgets.DrawBox(pill, 1);

            // Floating free-slot digit
            GUI.color = accent;
            Text.Anchor = TextAnchor.MiddleCenter;
            Widgets.Label(pill, label);

            GUI.color = prevColor;
            Text.Anchor = prevAnchor;
            Text.Font = prevFont;
        }

        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            base.DrawAt(drawLoc, flip);

            CompAetherStorage comp = AetherComp;
            if (comp == null || !Spawned || Map == null) return;

            int stacks = GetStoredStackCount();
            float cap = Mathf.Max(1f, comp.EffectiveMaxStacks);
            if (stacks > 0)
            {
                float fill = Mathf.Clamp01(stacks / cap);
                GenDraw.FillableBarRequest bar = default;
                bar.center = drawLoc + new Vector3(0f, 0.05f, -0.34f);
                bar.size = new Vector2(0.66f, 0.09f);
                bar.fillPercent = fill;
                bar.filledMat = comp.IsOperatingNow ? BarFilledMat : BarLowMat;
                bar.unfilledMat = BarUnfilledMat;
                bar.margin = 0.02f;
                bar.rotation = Rot4.North;
                GenDraw.DrawFillableBar(bar);
            }

            if (comp.BufferedUnits > 0.2f || comp.IsOperatingNow)
            {
                float aetherFill = comp.Props.maxBufferUnits > 0.01f
                    ? Mathf.Clamp01(comp.BufferedUnits / comp.Props.maxBufferUnits)
                    : 0f;
                GenDraw.FillableBarRequest aetherBar = default;
                aetherBar.center = drawLoc + new Vector3(0f, 0.05f, -0.44f);
                aetherBar.size = new Vector2(0.66f, 0.05f);
                aetherBar.fillPercent = aetherFill;
                aetherBar.filledMat = AetherFilledMat;
                aetherBar.unfilledMat = BarUnfilledMat;
                aetherBar.margin = 0.01f;
                aetherBar.rotation = Rot4.North;
                GenDraw.DrawFillableBar(aetherBar);
            }
        }
    }
}
