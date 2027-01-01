using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace TorannMagic.AetherStorage
{
    /// <summary>
    /// Wall-mounted Aether Access Terminal.
    /// Acts as a compact hand-off point on any wall linked to an Aether pipe network:
    /// - Items hauled into the terminal are automatically routed to the closest linked pressurized
    ///   vault that already contains a matching item with room, or otherwise the closest free vault
    ///   that accepts the item (paying the standard surplus-only Aether transfer fee).
    /// - Items pulled through the terminal's Aether Net tab (or workbench bills within 8 tiles)
    ///   remain parked at the terminal for pawns to pick up instead of being routed back.
    /// </summary>
    public class Building_AetherStorageTerminal : Building_Storage
    {
        private bool autoDeposit = true;
        private HashSet<int> heldPulledThingIds = new HashSet<int>();
        private int lastRouteTick;
        private string lastRouteSummary;

        public bool AutoDeposit
        {
            get => autoDeposit;
            set => autoDeposit = value;
        }

        public string LastRouteSummary => lastRouteSummary;

        public override int MaxItemsInCell => 1;

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref autoDeposit, "autoDeposit", true);
            Scribe_Collections.Look(ref heldPulledThingIds, "heldPulledThingIds", LookMode.Value);
            Scribe_Values.Look(ref lastRouteTick, "lastRouteTick", 0);
            Scribe_Values.Look(ref lastRouteSummary, "lastRouteSummary", null);
            heldPulledThingIds ??= new HashSet<int>();
        }

        public void MarkItemAsPulled(Thing t)
        {
            if (t == null || t.Destroyed) return;
            heldPulledThingIds ??= new HashSet<int>();
            heldPulledThingIds.Add(t.thingIDNumber);
        }

        public bool IsHeldPulledItem(Thing t)
        {
            return t != null && heldPulledThingIds != null && heldPulledThingIds.Contains(t.thingIDNumber);
        }

        public int GetStoredStackCount()
        {
            if (!Spawned || Map == null) return 0;
            int stacks = 0;
            List<Thing> things = Map.thingGrid.ThingsListAtFast(Position);
            for (int i = 0; i < things.Count; i++)
            {
                Thing t = things[i];
                if (t != null && !t.Destroyed && t.def.category == ThingCategory.Item)
                    stacks++;
            }
            return stacks;
        }

        protected override void Tick()
        {
            base.Tick();
            if (!Spawned || Map == null) return;
            if (!this.IsHashIntervalTick(10)) return;

            PruneHeldItems();

            if (!autoDeposit) return;

            List<Thing> cellThings = Map.thingGrid.ThingsListAtFast(Position);
            if (cellThings.Count <= 1) return;

            // Snapshot items since routing mutates thingGrid
            List<Thing> candidates = null;
            for (int i = 0; i < cellThings.Count; i++)
            {
                Thing t = cellThings[i];
                if (t == null || t.Destroyed || !t.Spawned || t.def.category != ThingCategory.Item)
                    continue;
                if (IsHeldPulledItem(t))
                    continue;
                candidates ??= new List<Thing>(4);
                candidates.Add(t);
            }
            if (candidates == null) return;

            for (int i = 0; i < candidates.Count; i++)
            {
                Thing item = candidates[i];
                if (item == null || item.Destroyed || !item.Spawned || item.Position != Position)
                    continue;

                AetherTransferResult res = AetherVaultNetwork.TryDepositToNetwork(
                    this,
                    item,
                    out Building_AetherStorage destVault,
                    out int moved,
                    out float fee);

                if (res == AetherTransferResult.Success && moved > 0)
                {
                    lastRouteTick = Find.TickManager?.TicksGame ?? 0;
                    lastRouteSummary = "TM_AS_Term_Routed".Translate(moved, item.def.LabelCap, destVault.LabelShortCap, fee.ToString("F2"));
                }
            }
        }

        private void PruneHeldItems()
        {
            if (heldPulledThingIds == null || heldPulledThingIds.Count == 0) return;
            var stillHere = new HashSet<int>();
            List<Thing> things = Map.thingGrid.ThingsListAtFast(Position);
            for (int i = 0; i < things.Count; i++)
            {
                Thing t = things[i];
                if (t != null && !t.Destroyed && t.def.category == ThingCategory.Item && heldPulledThingIds.Contains(t.thingIDNumber))
                    stillHere.Add(t.thingIDNumber);
            }
            heldPulledThingIds = stillHere;
        }

        public override IEnumerable<Gizmo> GetGizmos()
        {
            foreach (Gizmo g in base.GetGizmos())
                yield return g;

            yield return new Command_Toggle
            {
                defaultLabel = "TM_AS_Term_AutoDeposit".Translate(),
                defaultDesc = "TM_AS_Term_AutoDepositDesc".Translate(),
                icon = TexCommand.DesirePower,
                isActive = () => autoDeposit,
                toggleAction = () => autoDeposit = !autoDeposit
            };
        }

        public override string GetInspectString()
        {
            string baseStr = base.GetInspectString();
            List<Building_AetherStorage> linked = Spawned && Map != null
                ? AetherVaultNetwork.GetLinkedPressurizedVaults(this)
                : new List<Building_AetherStorage>();

            string linkLine = linked.Count > 0
                ? "TM_AS_Term_InspectLinked".Translate(linked.Count)
                : "TM_AS_Term_InspectNoLink".Translate();
            string modeLine = autoDeposit
                ? "TM_AS_Term_InspectAutoOn".Translate()
                : "TM_AS_Term_InspectAutoOff".Translate();

            string combined = string.IsNullOrEmpty(baseStr)
                ? $"{linkLine}\n{modeLine}"
                : $"{baseStr}\n{linkLine}\n{modeLine}";

            if (heldPulledThingIds != null && heldPulledThingIds.Count > 0)
                combined += "\n" + "TM_AS_Term_InspectHeld".Translate(heldPulledThingIds.Count);

            if (!string.IsNullOrEmpty(lastRouteSummary))
                combined += "\n" + lastRouteSummary;

            return combined;
        }
    }
}
