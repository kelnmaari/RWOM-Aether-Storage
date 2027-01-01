using TorannMagic.AetherFlow;
using UnityEngine;

namespace TorannMagic.AetherStorage
{
    public readonly struct AetherStorageImpurityEffect
    {
        public readonly int Slot;
        public readonly float CapacityMult;
        public readonly float DrainMult;
        public readonly float RotRateMult;
        public readonly Color GlowColor;
        public readonly float AmbientEmissionPerPulse;
        public readonly float SparkChancePerPulse;
        public readonly string DescriptionKey;

        public AetherStorageImpurityEffect(
            int slot,
            float capacityMult,
            float drainMult,
            float rotRateMult,
            Color glowColor,
            float ambientEmissionPerPulse,
            float sparkChancePerPulse,
            string descriptionKey)
        {
            Slot = slot;
            CapacityMult = capacityMult;
            DrainMult = drainMult;
            RotRateMult = rotRateMult;
            GlowColor = glowColor;
            AmbientEmissionPerPulse = ambientEmissionPerPulse;
            SparkChancePerPulse = sparkChancePerPulse;
            DescriptionKey = descriptionKey;
        }
    }

    public static class AetherStorageImpurityProfile
    {
        // All pressurized Aether Vaults maintain full stasis (0x rot for food & corpses, paused egg hatching,
        // roof-equivalent deterioration immunity). Impurities modify capacity, drain, glow, and ambient emissions.
        private static readonly AetherStorageImpurityEffect Pure = new(
            slot: -1,
            capacityMult: 1.00f,
            drainMult: 1.00f,
            rotRateMult: 0f,
            glowColor: new Color(0.37f, 0.78f, 1.00f),
            ambientEmissionPerPulse: 0f,
            sparkChancePerPulse: 0f,
            descriptionKey: "TM_AS_Imp_Pure");

        private static readonly AetherStorageImpurityEffect Necrotic = new(
            slot: TMAetherImpurityRegistry.SlotNecrotic,
            capacityMult: 1.00f,
            drainMult: 1.10f,
            rotRateMult: 0f,
            glowColor: new Color(0.27f, 0.86f, 0.52f),
            ambientEmissionPerPulse: 0.030f,
            sparkChancePerPulse: 0f,
            descriptionKey: "TM_AS_Imp_Necrotic");

        private static readonly AetherStorageImpurityEffect Wild = new(
            slot: TMAetherImpurityRegistry.SlotWildSurge,
            capacityMult: 1.00f,
            drainMult: 1.25f,
            rotRateMult: 0f,
            glowColor: new Color(0.83f, 0.44f, 1.00f),
            ambientEmissionPerPulse: 0.020f,
            sparkChancePerPulse: 0.06f,
            descriptionKey: "TM_AS_Imp_Wild");

        private static readonly AetherStorageImpurityEffect Anima = new(
            slot: TMAetherImpurityRegistry.SlotAnimaGrace,
            capacityMult: 1.00f,
            drainMult: 0.80f,
            rotRateMult: 0f,
            glowColor: new Color(0.38f, 0.96f, 0.88f),
            ambientEmissionPerPulse: 0.015f,
            sparkChancePerPulse: 0f,
            descriptionKey: "TM_AS_Imp_Anima");

        private static readonly AetherStorageImpurityEffect Void = new(
            slot: TMAetherImpurityRegistry.SlotVoidHaze,
            capacityMult: 1.15f,
            drainMult: 1.25f,
            rotRateMult: 0f,
            glowColor: new Color(0.88f, 0.24f, 0.38f),
            ambientEmissionPerPulse: 0.030f,
            sparkChancePerPulse: 0f,
            descriptionKey: "TM_AS_Imp_Void");

        private static readonly AetherStorageImpurityEffect Fire = new(
            slot: -1,
            capacityMult: 1.00f,
            drainMult: 1.05f,
            rotRateMult: 0f,
            glowColor: new Color(1.00f, 0.56f, 0.22f),
            ambientEmissionPerPulse: 0.012f,
            sparkChancePerPulse: 0f,
            descriptionKey: "TM_AS_Imp_Fire");

        private static readonly AetherStorageImpurityEffect Frost = new(
            slot: -1,
            capacityMult: 1.00f,
            drainMult: 0.85f,
            rotRateMult: 0f,
            glowColor: new Color(0.58f, 0.88f, 1.00f),
            ambientEmissionPerPulse: 0.010f,
            sparkChancePerPulse: 0f,
            descriptionKey: "TM_AS_Imp_Frost");

        private static readonly AetherStorageImpurityEffect Lightning = new(
            slot: -1,
            capacityMult: 1.05f,
            drainMult: 1.15f,
            rotRateMult: 0f,
            glowColor: new Color(0.62f, 0.95f, 1.00f),
            ambientEmissionPerPulse: 0.015f,
            sparkChancePerPulse: 0.03f,
            descriptionKey: "TM_AS_Imp_Lightning");

        private static readonly AetherStorageImpurityEffect Gale = new(
            slot: -1,
            capacityMult: 1.00f,
            drainMult: 0.75f,
            rotRateMult: 0f,
            glowColor: new Color(0.74f, 0.96f, 0.86f),
            ambientEmissionPerPulse: 0.008f,
            sparkChancePerPulse: 0f,
            descriptionKey: "TM_AS_Imp_Gale");

        private static AetherStorageImpurityEffect WithSlot(AetherStorageImpurityEffect template, int slot) =>
            new(slot, template.CapacityMult, template.DrainMult, template.RotRateMult, template.GlowColor, template.AmbientEmissionPerPulse, template.SparkChancePerPulse, template.DescriptionKey);

        public static AetherStorageImpurityEffect Get(int impuritySlot)
        {
            if (impuritySlot < 0) return Pure;
            switch (impuritySlot)
            {
                case 0: return Necrotic;
                case 1: return Wild;
                case 2: return Anima;
                case 3: return Void;
            }
            if (impuritySlot == TMAetherImpurityRegistry.GetSlotIndex("TM_EA_Impurity_Fire"))
                return WithSlot(Fire, impuritySlot);
            if (impuritySlot == TMAetherImpurityRegistry.GetSlotIndex("TM_EA_Impurity_Frost"))
                return WithSlot(Frost, impuritySlot);
            if (impuritySlot == TMAetherImpurityRegistry.GetSlotIndex("TM_EA_Impurity_Lightning"))
                return WithSlot(Lightning, impuritySlot);
            if (impuritySlot == TMAetherImpurityRegistry.GetSlotIndex("TM_EA_Impurity_Gale"))
                return WithSlot(Gale, impuritySlot);
            return Pure;
        }
    }
}
