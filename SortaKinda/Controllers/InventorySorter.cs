using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using KamiLib.Classes;
using SortaKinda.Classes;

namespace SortaKinda.Controllers;

public static unsafe class InventorySorter {
    private static void SwapItems(IReadOnlyList<InventorySlot> targetSlots, IReadOnlyList<InventorySlot> sourceSlots) {
        foreach (var index in Enumerable.Range(0, Math.Min(targetSlots.Count, sourceSlots.Count))) {
            SwapItem(targetSlots[index], sourceSlots[index]);
        }
    }

    private static void SwapItem(InventorySlot target, InventorySlot source) {
        var slotData = target.ItemOrderEntry;
        var itemData = source.ItemOrderEntry;
        if (slotData is null || itemData is null) return;

        (*slotData, *itemData) = (*itemData, *slotData);
    }

    /// <summary>排序並回報條目表在排序前後有沒有不同（中途擲例外也照比，已換過的照算）。</summary>
    public static bool SortInventory(InventoryType type, params InventoryGrid[] grids) {
        var before = TrySnapshotEntries(grids);
        SortInventoryCore(type, grids);
        var after = TrySnapshotEntries(grids);

        // 抄不到就當成有變更，照舊標記。
        if (before is null || after is null) return true;

        return !MemoryMarshal.AsBytes(before.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(after.AsSpan()));
    }

    // 整個條目逐位元組比（含未命名欄位）；同一幀內前後各抄一次，不保存指標。
    // 失敗回 null 不擲：例外由排序本體的 ExecuteSafe 記錄。
    private static ItemOrderModuleSorterItemEntry[]? TrySnapshotEntries(InventoryGrid[] grids) {
        try {
            var count = 0;
            foreach (var grid in grids) count += grid.Inventory.Count;

            var entries = new ItemOrderModuleSorterItemEntry[count];
            var index = 0;
            foreach (var grid in grids) {
                foreach (var slot in grid.Inventory) {
                    var entry = slot.ItemOrderEntry;
                    entries[index++] = entry is null ? default : *entry;
                }
            }

            return entries;
        }
        catch (Exception) {
            return null;
        }
    }

    private static void SortInventoryCore(InventoryType type, InventoryGrid[] grids) => HookSafety.ExecuteSafe(() => {
        var stopwatch = Stopwatch.StartNew();
        Service.Log.Debug($"Sorting Inventory: {type}");

        // Get all rules for this inventory for priority determinations
        var rulesForInventory = grids
            .SelectMany(grid => grid.Inventory)
            .Select(slots => slots.Rule)
            .Distinct()
            .ToArray();

        // Step 1: Put all items that belong into a category into a category
        MoveItemsIntoCategories(grids, rulesForInventory);

        // Step 2: Remove items that don't belong in categories
        RemoveItemsFromCategories(grids);

        // Step 3: Sort remaining items in categories
        SortCategories(grids);

        Service.Log.Debug($"Sorted {type} in {stopwatch.Elapsed.TotalMilliseconds}ms");
    }, Service.Log, $"Exception Caught During Sorting '{type}'");

    private static void MoveItemsIntoCategories(InventoryGrid[] grids, IReadOnlyCollection<SortingRule> rulesForInventory) {
        foreach (var rule in System.SortController.Rules) {
            if (rule.Id is SortController.DefaultId) continue;

            var higherPriorityRules = rulesForInventory.Where(otherRules => otherRules.Index > rule.Index).ToList();

            // Get all items this rule applies to, and aren't already in any of the slots for that rule
            var itemSlotsForRule = grids
                .SelectMany(grid => grid.Inventory)
                .Where(slot => slot.HasItem)
                .Where(slot => !slot.Rule.Equals(rule))
                .Where(slot => rule.IsItemSlotAllowed(slot))
                .Where(slot => !higherPriorityRules.Any(otherRules => otherRules.IsItemSlotAllowed(slot)))
                .Order(rule)
                .ToArray();

            // Get all target slots this rule applies to, that doesn't have an item that's supposed to be there
            var targetSlotsForRule = grids
                .SelectMany(grid => grid.Inventory)
                .Where(slot => slot.Rule.Equals(rule))
                .Where(slot => !rule.IsItemSlotAllowed(slot))
                .ToArray();

            SwapItems(targetSlotsForRule, itemSlotsForRule);
        }
    }

    private static void RemoveItemsFromCategories(InventoryGrid[] grids) {
        foreach (var rule in System.SortController.Rules) {
            if (rule.Id is SortController.DefaultId) continue;

            // Get all IInventorySlot's for this rule, where the item doesn't match the filter
            var inventorySlotsForRule = grids
                .SelectMany(grid => grid.Inventory)
                .Where(slot => slot.Rule.Equals(rule) && slot.HasItem)
                .Where(slot => !rule.IsItemSlotAllowed(slot));

            // Get all empty unsorted InventorySlots
            var emptyInventorySlots = grids
                .SelectMany(grid => grid.Inventory)
                .Where(slot => slot.Rule.Id is SortController.DefaultId && !slot.HasItem);

            // Perform the Sort
            SwapItems(emptyInventorySlots.ToList(), inventorySlotsForRule.ToList());
        }
    }

    private static void SortCategories(InventoryGrid[] grids) {
        foreach (var rule in System.SortController.Rules) {
            if (rule.Id is SortController.DefaultId && !System.SystemConfig.ReorderUnsortedItems) continue;

            // Get all target slots this rule applies to
            var targetSlotsForRule = grids
                .SelectMany(grid => grid.Inventory)
                .Where(slot => slot.Rule.Equals(rule))
                .ToList();

            // Yup, that's a bubble sort. And not even the efficient kind of bubble sort.
            foreach (var _ in targetSlotsForRule) {
                foreach (var index in Enumerable.Range(0, targetSlotsForRule.Count - 1)) {
                    if (rule.CompareSlots(targetSlotsForRule[index], targetSlotsForRule[index + 1])) {
                        SwapItem(targetSlotsForRule[index], targetSlotsForRule[index + 1]);
                    }
                }
            }
        }
    }
}
