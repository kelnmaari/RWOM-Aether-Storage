# RWoM: Aether Storage

Pressurized Aether-powered storage vaults holding **32, 64, 128, 256, or 512** item stacks on a single `1x1` tile.

- **Package ID:** `huginn.rwom.aetherstorage`
- **Dependencies:** Harmony, A RimWorld of Magic: Aetheric (`TorannMagic.Core` `IAetherPipeConsumer`)
- **Architect location:** `RWoM` tab → `aether vaults` dropdown (1 slot for all 5 tiers)
- **Tiers:**
  - `TM_AS_Vault_32` — Aether Vault I (32 stacks)
  - `TM_AS_Vault_64` — Aether Vault II (64 stacks)
  - `TM_AS_Vault_128` — Aether Vault III (128 stacks)
  - `TM_AS_Vault_256` — Aether Vault IV (256 stacks)
  - `TM_AS_Vault_512` — Aether Vault V (512 stacks)
- **Safe depressurization:** when Aether pressure drops or the vault is switched off, stored items remain safely inside and stay withdrawable; new deposits above 3 stacks are paused until pressurized.
- **Integrations:** handled via `TorannMagic.Integrations` (`StorageFrameworkAdapter.cs` + `v1.7/Patches/StorageCompat_Patches.xml`).
