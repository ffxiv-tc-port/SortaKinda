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
    // 每條規則都要的暫存清單，跨排序重用（只在框架執行緒排序、不重入）；每次用前 Clear。
    // 依 grids、格子順序加入，條件照寫的順序短路求值（slot.Rule 取值會補正設定，順序要固定）。
    private static readonly List<SortingRule> RulesForInventory = [];
    private static readonly List<SortingRule> HigherPriorityRules = [];
    private static readonly List<InventorySlot> SourceSlots = [];
    private static readonly List<InventorySlot> TargetSlots = [];

    private static void SwapItems(IReadOnlyList<InventorySlot> targetSlots, IReadOnlyList<InventorySlot> sourceSlots) {
        var count = Math.Min(targetSlots.Count, sourceSlots.Count);
        for (var index = 0; index < count; index++) {
            SwapItem(targetSlots[index], sourceSlots[index]);
        }
    }

    private static void SwapItem(InventorySlot target, InventorySlot source) {
        if (target.TrySwapVirtual(source)) return;

        var slotData = target.ItemOrderEntry;
        var itemData = source.ItemOrderEntry;
        if (slotData is null || itemData is null) return;

        (*slotData, *itemData) = (*itemData, *slotData);
    }

    // 前後快照的緩衝跨排序重用（只在框架執行緒排序、不重入），只比前 count 筆。
    private static ItemOrderModuleSorterItemEntry[] beforeEntries = [];
    private static ItemOrderModuleSorterItemEntry[] afterEntries = [];

    /// <summary>排序並回報條目表在排序前後有沒有不同（中途擲例外也照比，已換過的照算）。</summary>
    public static bool SortInventory(InventoryType type, params InventoryGrid[] grids) {
        var beforeCount = TrySnapshotEntries(grids, ref beforeEntries);
        SortInventoryCore(type, grids);
        var afterCount = TrySnapshotEntries(grids, ref afterEntries);

        // 抄不到就當成有變更，照舊標記。
        if (beforeCount < 0 || afterCount < 0) return true;

        return !MemoryMarshal.AsBytes(beforeEntries.AsSpan(0, beforeCount)).SequenceEqual(MemoryMarshal.AsBytes(afterEntries.AsSpan(0, afterCount)));
    }

    /// <summary>只在模擬對照表上跑排序（公會儲物櫃），不碰 ItemOrderModule；結果留在 grid.VirtualOrder。</summary>
    public static void SortVirtual(InventoryType type, InventoryGrid grid) => SortInventoryCore(type, [grid]);

    // 整個條目逐位元組比（含未命名欄位）；同一幀內前後各抄一次，不保存指標。
    // 回傳抄了幾筆；失敗回 -1 不擲：例外由排序本體的 ExecuteSafe 記錄。
    private static int TrySnapshotEntries(InventoryGrid[] grids, ref ItemOrderModuleSorterItemEntry[] entries) {
        try {
            var count = 0;
            foreach (var grid in grids) count += grid.Inventory.Count;

            if (entries.Length < count) entries = new ItemOrderModuleSorterItemEntry[count];
            var index = 0;
            foreach (var grid in grids) {
                foreach (var slot in grid.Inventory) {
                    var entry = slot.ItemOrderEntry;
                    entries[index++] = entry is null ? default : *entry;
                }
            }

            return count;
        }
        catch (Exception) {
            return -1;
        }
    }

    private static void SortInventoryCore(InventoryType type, InventoryGrid[] grids) => HookSafety.ExecuteSafe(() => {
        var stopwatch = Stopwatch.StartNew();
        Service.Log.Debug($"Sorting Inventory: {type}");

        // Get all rules for this inventory for priority determinations
        var rulesForInventory = RulesForInventory;
        rulesForInventory.Clear();
        foreach (var grid in grids) {
            foreach (var slot in grid.Inventory) {
                var slotRule = slot.Rule;
                if (!rulesForInventory.Contains(slotRule)) rulesForInventory.Add(slotRule);
            }
        }

        // Step 1: Put all items that belong into a category into a category
        MoveItemsIntoCategories(grids, rulesForInventory);

        // Step 2: Remove items that don't belong in categories
        RemoveItemsFromCategories(grids);

        // Step 3: Sort remaining items in categories
        SortCategories(grids);

        Service.Log.Debug($"Sorted {type} in {stopwatch.Elapsed.TotalMilliseconds}ms");
    }, Service.Log, $"Exception Caught During Sorting '{type}'");

    private static void MoveItemsIntoCategories(InventoryGrid[] grids, List<SortingRule> rulesForInventory) {
        var higherPriorityRules = HigherPriorityRules;
        var candidates = SourceSlots;
        var targetSlotsForRule = TargetSlots;

        foreach (var rule in System.SortController.Rules) {
            if (rule.Id is SortController.DefaultId) continue;

            higherPriorityRules.Clear();
            foreach (var otherRule in rulesForInventory) {
                if (otherRule.Index > rule.Index) higherPriorityRules.Add(otherRule);
            }

            // Get all items this rule applies to, and aren't already in any of the slots for that rule
            candidates.Clear();
            foreach (var grid in grids) {
                foreach (var slot in grid.Inventory) {
                    if (!slot.HasItem) continue;
                    if (slot.Rule.Equals(rule)) continue;
                    if (!rule.IsItemSlotAllowed(slot)) continue;
                    if (IsAllowedByAny(higherPriorityRules, slot)) continue;

                    candidates.Add(slot);
                }
            }

            // 刻意保留 LINQ Order：比較器不保證前後一致，換排序演算法會改變搬移結果。
            var itemSlotsForRule = candidates.Count == 0 ? [] : candidates.Order(rule).ToArray();

            // Get all target slots this rule applies to, that doesn't have an item that's supposed to be there
            targetSlotsForRule.Clear();
            foreach (var grid in grids) {
                foreach (var slot in grid.Inventory) {
                    if (slot.Rule.Equals(rule) && !rule.IsItemSlotAllowed(slot)) targetSlotsForRule.Add(slot);
                }
            }

            SwapItems(targetSlotsForRule, itemSlotsForRule);
        }
    }

    private static bool IsAllowedByAny(List<SortingRule> rules, InventorySlot slot) {
        foreach (var otherRule in rules) {
            if (otherRule.IsItemSlotAllowed(slot)) return true;
        }

        return false;
    }

    private static void RemoveItemsFromCategories(InventoryGrid[] grids) {
        var emptyInventorySlots = TargetSlots;
        var inventorySlotsForRule = SourceSlots;

        foreach (var rule in System.SortController.Rules) {
            if (rule.Id is SortController.DefaultId) continue;

            // 兩份清單都在搬移前抄好：先空格、後要搬走的。
            emptyInventorySlots.Clear();
            foreach (var grid in grids) {
                foreach (var slot in grid.Inventory) {
                    if (slot.Rule.Id is SortController.DefaultId && !slot.HasItem) emptyInventorySlots.Add(slot);
                }
            }

            // Get all IInventorySlot's for this rule, where the item doesn't match the filter
            inventorySlotsForRule.Clear();
            foreach (var grid in grids) {
                foreach (var slot in grid.Inventory) {
                    if (slot.Rule.Equals(rule) && slot.HasItem && !rule.IsItemSlotAllowed(slot)) inventorySlotsForRule.Add(slot);
                }
            }

            // Perform the Sort
            SwapItems(emptyInventorySlots, inventorySlotsForRule);
        }
    }

    private static void SortCategories(InventoryGrid[] grids) {
        var targetSlotsForRule = TargetSlots;

        foreach (var rule in System.SortController.Rules) {
            if (rule.Id is SortController.DefaultId && !System.SystemConfig.ReorderUnsortedItems) continue;

            // Get all target slots this rule applies to
            targetSlotsForRule.Clear();
            foreach (var grid in grids) {
                foreach (var slot in grid.Inventory) {
                    if (slot.Rule.Equals(rule)) targetSlotsForRule.Add(slot);
                }
            }

            // Yup, that's a bubble sort. And not even the efficient kind of bubble sort.
            var count = targetSlotsForRule.Count;
            for (var pass = 0; pass < count; pass++) {
                for (var index = 0; index < count - 1; index++) {
                    if (rule.CompareSlots(targetSlotsForRule[index], targetSlotsForRule[index + 1])) {
                        SwapItem(targetSlotsForRule[index], targetSlotsForRule[index + 1]);
                    }
                }
            }
        }
    }
}
