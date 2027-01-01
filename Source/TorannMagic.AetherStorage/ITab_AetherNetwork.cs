using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace TorannMagic.AetherStorage
{
    /// <summary>
    /// Unified Aether Network tab displayed on Aether Vaults.
    /// Lists items stored in other pressurized vaults on the same Aether pipe network
    /// and allows pulling 1 item or a full stack into this vault for an Aether fee.
    /// </summary>
    public sealed class ITab_AetherNetwork : ITab
    {
        private Vector2 scrollPos;
        private string searchText = string.Empty;

        public ITab_AetherNetwork()
        {
            size = new Vector2(460f, 480f);
            labelKey = "TM_AS_Tab_Network";
        }

        private Building_AetherStorage SelectedVault => SelThing as Building_AetherStorage;
        private Building_AetherStorageTerminal SelectedTerminal => SelThing as Building_AetherStorageTerminal;
        private Building SelectedNode => SelectedVault as Building ?? SelectedTerminal;

        public override bool IsVisible => SelectedVault?.AetherComp != null || SelectedTerminal != null;

        protected override void FillTab()
        {
            Building node = SelectedNode;
            if (node == null) return;

            Building_AetherStorage vault = SelectedVault;
            Building_AetherStorageTerminal terminal = SelectedTerminal;
            CompAetherStorage comp = vault?.AetherComp;
            Rect outer = new Rect(0f, 0f, size.x, size.y).ContractedBy(10f);

            List<AetherNetworkItemEntry> items = AetherVaultNetwork.GetRemoteItemSummary(node, out int linkedCount);

            // Header
            Text.Font = GameFont.Medium;
            Widgets.Label(new Rect(outer.x, outer.y, outer.width, 28f), "TM_AS_Net_Header".Translate(linkedCount));
            Text.Font = GameFont.Small;

            float y = outer.y + 30f;
            bool canOperate;
            string statusLine;
            if (vault != null && comp != null)
            {
                canOperate = comp.IsOperatingNow;
                string spareStr = comp.AvailableTransferAether.ToString("F1");
                statusLine = canOperate
                    ? "TM_AS_Net_Summary".Translate(vault.GetStoredStackCount(), comp.EffectiveMaxStacks, spareStr)
                    : "TM_AS_Net_Depressurized".Translate();
            }
            else
            {
                canOperate = linkedCount > 0;
                float netSpare = 0f;
                List<Building_AetherStorage> linked = AetherVaultNetwork.GetLinkedPressurizedVaults(terminal);
                for (int i = 0; i < linked.Count; i++)
                    netSpare += linked[i].AetherComp?.AvailableTransferAether ?? 0f;
                statusLine = canOperate
                    ? "TM_AS_Net_Summary".Translate(terminal.GetStoredStackCount(), terminal.MaxItemsInCell, netSpare.ToString("F1"))
                    : "TM_AS_Net_NoLinks".Translate();
            }
            GUI.color = canOperate ? new Color(0.65f, 0.90f, 1.00f) : ColorLibrary.RedReadable;
            Widgets.Label(new Rect(outer.x, y, outer.width, 22f), statusLine);
            GUI.color = Color.white;
            y += 26f;

            // Search bar
            Rect searchRect = new Rect(outer.x, y, outer.width, 26f);
            searchText = Widgets.TextField(searchRect, searchText ?? string.Empty);
            y += 32f;

            // Filtered scrollable list
            string filter = (searchText ?? string.Empty).Trim().ToLowerInvariant();
            var filtered = new List<AetherNetworkItemEntry>(items.Count);
            for (int i = 0; i < items.Count; i++)
            {
                AetherNetworkItemEntry e = items[i];
                string label = (e.SampleThing?.LabelNoCount ?? e.Def.label ?? e.Def.defName).ToLowerInvariant();
                if (string.IsNullOrEmpty(filter) || label.Contains(filter) || e.Def.defName.ToLowerInvariant().Contains(filter))
                    filtered.Add(e);
            }

            Rect listOuter = new Rect(outer.x, y, outer.width, outer.yMax - y);
            if (linkedCount == 0)
            {
                Widgets.Label(listOuter, "TM_AS_Net_NoLinks".Translate());
                return;
            }
            if (filtered.Count == 0)
            {
                Widgets.Label(listOuter, "TM_AS_Net_Empty".Translate());
                return;
            }

            const float rowH = 38f;
            Rect viewRect = new Rect(0f, 0f, listOuter.width - 18f, filtered.Count * rowH);
            Widgets.BeginScrollView(listOuter, ref scrollPos, viewRect);

            float ry = 0f;
            for (int i = 0; i < filtered.Count; i++)
            {
                AetherNetworkItemEntry entry = filtered[i];
                Rect row = new Rect(0f, ry, viewRect.width, rowH - 2f);
                if (i % 2 == 1)
                    Widgets.DrawAltRect(row);

                // Icon
                Widgets.ThingIcon(new Rect(row.x + 2f, row.y + 4f, 28f, 28f), entry.Def, entry.Stuff);

                // Label + count
                string itemLabel = entry.SampleThing?.LabelNoCount ?? entry.Def.LabelCap;
                Rect labelRect = new Rect(row.x + 36f, row.y + 2f, row.width - 196f, 32f);
                Widgets.Label(labelRect, $"{itemLabel}  x{entry.TotalCount:N0}\n" +
                    "TM_AS_Net_VaultCount".Translate(entry.SourceVaultCount));

                // Pull 1 button
                int stackAmt = Mathf.Clamp(entry.TotalCount, 1, Mathf.Max(1, entry.Def.stackLimit));
                Rect btn1 = new Rect(row.xMax - 152f, row.y + 5f, 66f, 26f);
                Rect btnStack = new Rect(row.xMax - 82f, row.y + 5f, 78f, 26f);

                string pull1Label = "TM_AS_Net_PullOne".Translate(entry.PullOneFee.ToString("F2"));
                string pullStackLabel = "TM_AS_Net_PullStack".Translate(stackAmt, entry.PullStackFee.ToString("F2"));

                GUI.enabled = canOperate;
                if (Widgets.ButtonText(btn1, pull1Label))
                    ExecutePull(node, entry, 1);
                if (Widgets.ButtonText(btnStack, pullStackLabel))
                    ExecutePull(node, entry, stackAmt);
                GUI.enabled = true;

                TooltipHandler.TipRegion(btn1, "TM_AS_Net_PullTip".Translate(1, entry.PullOneFee.ToString("F2")));
                TooltipHandler.TipRegion(btnStack, "TM_AS_Net_PullTip".Translate(stackAmt, entry.PullStackFee.ToString("F2")));

                ry += rowH;
            }

            Widgets.EndScrollView();
        }

        private static void ExecutePull(Building node, AetherNetworkItemEntry entry, int count)
        {
            AetherTransferResult res;
            int moved;
            float paid;
            if (node is Building_AetherStorage vault)
            {
                res = AetherVaultNetwork.TryPullItemsToVault(
                    vault,
                    entry.Def,
                    entry.Stuff,
                    count,
                    out moved,
                    out paid);
            }
            else if (node is Building_AetherStorageTerminal term)
            {
                res = AetherVaultNetwork.TryPullItemsToTerminal(
                    term,
                    entry.Def,
                    entry.Stuff,
                    count,
                    out moved,
                    out paid);
            }
            else
            {
                return;
            }

            switch (res)
            {
                case AetherTransferResult.Success:
                    Messages.Message("TM_AS_Net_PulledMsg".Translate(moved, entry.Def.LabelCap, paid.ToString("F2")), node, MessageTypeDefOf.PositiveEvent, historical: false);
                    break;
                case AetherTransferResult.InsufficientAether:
                    Messages.Message("TM_AS_Net_Err_Aether".Translate(), node, MessageTypeDefOf.RejectInput, historical: false);
                    break;
                case AetherTransferResult.DestinationFull:
                    Messages.Message("TM_AS_Net_Err_Full".Translate(), node, MessageTypeDefOf.RejectInput, historical: false);
                    break;
                case AetherTransferResult.Depressurized:
                    Messages.Message("TM_AS_Net_Depressurized".Translate(), node, MessageTypeDefOf.RejectInput, historical: false);
                    break;
                default:
                    Messages.Message("TM_AS_Net_Err_Generic".Translate(), node, MessageTypeDefOf.RejectInput, historical: false);
                    break;
            }
        }
    }
}
