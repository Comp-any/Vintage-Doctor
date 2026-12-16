# Work notes: extra bag slots left by a removed mod (branch work/bag-slots)

Delete this file before merging to main.

## Plan
- Check (server, per online player + test inventories in ObjectCache "vintagedoctor-backpacks"): bagSlots.Length > CountForNetworkPacket.
- Fix doctor:fix-bag-slots: take bags >= Count and their contents (vwowBackpack/vwowKeyring sacks not given back),
  empty slots without MarkDirty, trim bagSlots, bagInv.ReloadBagInventory, then give back (TryGiveItemstack, counted), drop the rest.
- No auto-fix setting exists in the doctor (DoctorConfig has none) -> button only.
- Known problem "Client received server InventoryUpdate for" (literal in VintagestoryLib InventoryNetworkUtil, ci-decompile-paperdoll).
- Decompiled InventoryPlayerBackpacks: ci-decompile-paperdoll; BagInventory: ci-decompile-bughunt2.
- Sick case: new test mod tests/mods/DoctorBags builds a real InventoryPlayerBackpacks from a 6-slot tree at RunGame.

## Status
- [x] code (first push)  - [ ] CI on work/bag-slots  - [ ] merge + release
