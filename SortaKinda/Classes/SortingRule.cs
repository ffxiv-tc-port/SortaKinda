using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Numerics;
using System.Text.Json.Serialization;
using FFXIVClientStructs.FFXIV.Client.Game;
using KamiLib.Classes;
using Lumina.Excel.Sheets;
using SortaKinda.Controllers;
using SortaKinda.ViewComponents;

namespace SortaKinda.Classes;

public unsafe class SortingRule : IComparer<InventorySlot>{
    private readonly SortingRuleTooltipView view;
    private readonly List<SortingFilter> filterRules;

    public SortingRule() {
        view = new SortingRuleTooltipView(this);
        filterRules = new List<SortingFilter> {
            new() {
                Active = () => AllowedNameRegexes.Count != 0,
                IsSlotAllowed = slot => {
                    if (slot is not { ExdItem: { RowId: not 0 } item }) return false;

                    var itemName = GetItemName(item);
                    foreach (var allowedRegex in AllowedNameRegexes) {
                        if (allowedRegex.Match(itemName)) return true;
                    }

                    return false;
                },
            },
            new() {
                Active = () => AllowedItemTypes.Count != 0,
                IsSlotAllowed = slot => AllowedItemTypes.Contains(slot.ExdItem.ItemUICategory.RowId),
            },
            new() {
                Active = () => AllowedItemRarities.Count != 0,
                IsSlotAllowed = slot => {
                    var rarity = slot.ExdItem.Rarity;
                    foreach (var allowed in AllowedItemRarities) {
                        if (rarity == (byte) allowed) return true;
                    }

                    return false;
                },
            },
            new() {
                Active = () => LevelFilter.Enable,
                IsSlotAllowed = slot => LevelFilter.IsItemSlotAllowed(slot.ExdItem.LevelEquip),
            },
            new() {
                Active = () => ItemLevelFilter.Enable,
                IsSlotAllowed = slot => ItemLevelFilter.IsItemSlotAllowed(slot.ExdItem.LevelItem.RowId),
            },
            new() {
                Active = () => VendorPriceFilter.Enable,
                IsSlotAllowed = slot => VendorPriceFilter.IsItemSlotAllowed(slot.ExdItem.PriceLow),
            },
            new() {
                Active = () => UntradableFilter.State is not ToggleFilterState.Ignored,
                IsSlotAllowed = slot => UntradableFilter.IsItemSlotAllowed(slot),
            },
            new() {
                Active = () => UniqueFilter.State is not ToggleFilterState.Ignored,
                IsSlotAllowed = slot => UniqueFilter.IsItemSlotAllowed(slot),
            },
            new() {
                Active = () => CollectableFilter.State is not ToggleFilterState.Ignored,
                IsSlotAllowed = slot => CollectableFilter.IsItemSlotAllowed(slot),
            },
            new() {
                Active = () => DyeableFilter.State is not ToggleFilterState.Ignored,
                IsSlotAllowed = slot => DyeableFilter.IsItemSlotAllowed(slot),
            },
            new() {
                Active = () => RepairableFilter.State is not ToggleFilterState.Ignored,
                IsSlotAllowed = slot => RepairableFilter.IsItemSlotAllowed(slot),
            }
        };
    }

    public Vector4 Color { get; set; }
    public string Id { get; set; } = SortController.DefaultId;
    public string Name { get; set; } = "新規則";
    public int Index { get; set; }
    [JsonConverter(typeof(NameRegexSetConverter))]
    public HashSet<UserRegex> AllowedNameRegexes { get; set; } = [];
    public HashSet<uint> AllowedItemTypes { get; set; } = [];
    public HashSet<ItemRarity> AllowedItemRarities { get; set; } = [];
    public RangeFilter LevelFilter { get; set; } = new("Level Filter", 0, 200);
    public RangeFilter ItemLevelFilter { get; set; } = new("Item Level Filter", 0, 1000);
    public RangeFilter VendorPriceFilter { get; set; } = new("Vendor Price Filter", 0, 1_000_000);
    public ToggleFilter UntradableFilter { get; set; } = new(PropertyFilter.Untradable);
    public ToggleFilter UniqueFilter { get; set; } = new(PropertyFilter.Unique);
    public ToggleFilter CollectableFilter { get; set; } = new(PropertyFilter.Collectable);
    public ToggleFilter DyeableFilter { get; set; } = new(PropertyFilter.Dyeable);
    public ToggleFilter RepairableFilter { get; set; } = new(PropertyFilter.Repairable);
    public SortOrderDirection Direction { get; set; } = SortOrderDirection.Ascending;
    public FillMode FillMode { get; set; } = FillMode.Top;
    public SortOrderMode SortMode { get; set; } = SortOrderMode.Alphabetically;

    // 舊設定檔沒有這個鍵＝空清單＝排序與加入此功能前相同。
    // 讀檔時 null 清單與 null 項目在這裡丟掉，比較器與介面因此不判 null。
    public List<AdditionalSortRule> AdditionalSortRules {
        get => additionalSortRules;
        set => additionalSortRules = value is null ? [] : value.FindAll(static tier => tier is not null);
    }
    private List<AdditionalSortRule> additionalSortRules = [];

    public bool InclusiveAnd = false;

    /// <summary>讀檔後呼叫一次：是 null 的欄位換成新規則的預設值，其餘不動。</summary>
    public void FillMissing() {
        var defaults = new SortingRule();

        Id ??= Guid.NewGuid().ToString("N");
        Name ??= defaults.Name;
        AllowedNameRegexes ??= defaults.AllowedNameRegexes;
        AllowedItemTypes ??= defaults.AllowedItemTypes;
        AllowedItemRarities ??= defaults.AllowedItemRarities;
        LevelFilter ??= defaults.LevelFilter;
        ItemLevelFilter ??= defaults.ItemLevelFilter;
        VendorPriceFilter ??= defaults.VendorPriceFilter;
        UntradableFilter ??= defaults.UntradableFilter;
        UniqueFilter ??= defaults.UniqueFilter;
        CollectableFilter ??= defaults.CollectableFilter;
        DyeableFilter ??= defaults.DyeableFilter;
        RepairableFilter ??= defaults.RepairableFilter;
    }

    public void ShowTooltip() {
        view.Draw();
    }

    public int Compare(InventorySlot? x, InventorySlot? y) {
        if (x is null) return 0;
        if (y is null) return 0;
        if (x.ExdItem.RowId is 0) return 0;
        if (y.ExdItem.RowId is 0) return 0;
        if (IsSortModeChainMatch(x.ExdItem, y.ExdItem)) return 0;
        if (CompareSlots(x, y)) return 1;
        return -1;
    }

    // 排序時每條規則×每格都呼叫：用迴圈而不是捕獲 slot 的 LINQ，免得每次配置閉包。
    public bool IsItemSlotAllowed(InventorySlot slot) {
        if (InclusiveAnd) {
            foreach (var rule in filterRules) {
                if (rule.Active() && rule.IsSlotAllowed(slot)) return true;
            }

            return false;
        }

        foreach (var rule in filterRules) {
            if (rule.Active() && !rule.IsSlotAllowed(slot)) return false;
        }

        return true;
    }

    public bool CompareSlots(InventorySlot a, InventorySlot b) {
        var firstItem = a.ExdItem;
        var secondItem = b.ExdItem;

        switch (a.HasItem, b.HasItem) {
            // If both items are null, don't swap
            case (false, false): return false;

            // first slot empty, second slot full, if Ascending we want to leave justify, move the items left, if Descending right justify, leave the empty slot on the left.
            case (false, true): return FillMode is FillMode.Top;

            // first slot full, second slot empty, if Ascending we want to leave justify, and we have that already, if Descending right justify, move the item right
            case (true, false): return FillMode is FillMode.Bottom;

            case (true, true) when firstItem.RowId is not 0 && secondItem.RowId is not 0:
                
                var shouldSwap = false;
                
                // They are the same item
                if (firstItem.RowId == secondItem.RowId) {
                    var firstSlotItem = a.InventoryItem;
                    var secondSlotItem = b.InventoryItem;
                    if (firstSlotItem == null || secondSlotItem == null) return false;

                    // if left is not HQ, and right is HQ, swap
                    if (!firstSlotItem->Flags.HasFlag(InventoryItem.ItemFlags.HighQuality) && secondSlotItem->Flags.HasFlag(InventoryItem.ItemFlags.HighQuality)) {
                        shouldSwap = true;
                    }
                    // else if left has lower quantity then right, swap
                    else if (firstSlotItem->Quantity < secondSlotItem->Quantity) {
                        shouldSwap = true;
                    }
                }
                // else they are not the same item: each sort tier applies its own direction
                else {
                    return ShouldSwapBySortChain(firstItem, secondItem);
                }
                
                return Direction is SortOrderDirection.Descending ? !shouldSwap : shouldSwap;

            // Something went horribly wrong... best not touch it and walk away.
            default: return false;
        }
    }
    
    // 第一層是 SortMode／Direction，之後依序是 AdditionalSortRules；全部相同時照舊依名稱、方向跟第一層。
    private bool ShouldSwapBySortChain(Item firstItem, Item secondItem) {
        if (!IsSortMatch(firstItem, secondItem, SortMode)) {
            return ApplyDirection(ShouldSwap(firstItem, secondItem, SortMode), Direction);
        }

        foreach (var sortRule in AdditionalSortRules) {
            if (IsSortMatch(firstItem, secondItem, sortRule.Mode)) continue;

            return ApplyDirection(ShouldSwap(firstItem, secondItem, sortRule.Mode), sortRule.Direction);
        }

        return ApplyDirection(ShouldSwap(firstItem, secondItem, SortOrderMode.Alphabetically), Direction);
    }

    private bool IsSortModeChainMatch(Item firstItem, Item secondItem) {
        if (!IsSortMatch(firstItem, secondItem, SortMode)) return false;

        foreach (var sortRule in AdditionalSortRules) {
            if (!IsSortMatch(firstItem, secondItem, sortRule.Mode)) return false;
        }

        return true;
    }

    // 排序時每格×每條名稱規則、每次名稱比較都要名稱，ExtractText 每次都配置新字串，所以依 RowId 快取。
    // 值不會變：Item 表在遊戲行程內不變，GetExcelSheet<Item>() 不帶語言＝固定用用戶端語言；插件重載就重建。
    // 只在框架執行緒呼叫（排序只在 Framework.Update 跑），所以不加鎖。
    private static Dictionary<uint, string>? itemNames;

    private static string GetItemName(Item item) {
        var names = itemNames ??= new Dictionary<uint, string>();
        var rowId = item.RowId;
        if (!names.TryGetValue(rowId, out var name)) {
            names[rowId] = name = item.Name.ExtractText();
        }

        return name;
    }

    private static bool ApplyDirection(bool shouldSwap, SortOrderDirection direction)
        => direction is SortOrderDirection.Descending ? !shouldSwap : shouldSwap;

    private static bool IsSortMatch(Item firstItem, Item secondItem, SortOrderMode sortMode) => sortMode switch {
        SortOrderMode.ItemId => firstItem.RowId == secondItem.RowId,
        SortOrderMode.ItemLevel => firstItem.LevelItem.RowId == secondItem.LevelItem.RowId,
        SortOrderMode.Alphabetically => string.Equals(GetItemName(firstItem), GetItemName(secondItem), StringComparison.OrdinalIgnoreCase),
        SortOrderMode.SellPrice => firstItem.PriceLow == secondItem.PriceLow,
        SortOrderMode.Rarity => firstItem.Rarity == secondItem.Rarity,
        SortOrderMode.ItemType => firstItem.ItemUICategory.RowId == secondItem.ItemUICategory.RowId,
        SortOrderMode.Level => firstItem.LevelEquip == secondItem.LevelEquip,
        _ => false,
    };

    private static bool ShouldSwap(Item firstItem, Item secondItem, SortOrderMode sortMode) => sortMode switch {
        SortOrderMode.ItemId => firstItem.RowId > secondItem.RowId,
        SortOrderMode.ItemLevel => firstItem.LevelItem.RowId > secondItem.LevelItem.RowId,
        SortOrderMode.Alphabetically => string.Compare(GetItemName(firstItem), GetItemName(secondItem), StringComparison.OrdinalIgnoreCase) > 0,
        SortOrderMode.SellPrice => firstItem.PriceLow > secondItem.PriceLow,
        SortOrderMode.Rarity => firstItem.Rarity > secondItem.Rarity,
        SortOrderMode.ItemType => ShouldSwapItemUiCategory(firstItem, secondItem),
        SortOrderMode.Level => firstItem.LevelEquip > secondItem.LevelEquip,
        _ => false,
    };

    private static bool ShouldSwapItemUiCategory(Item firstItem, Item secondItem) {
        // If same category, don't swap, other system handles fallback to alphabetical in this case
        if (firstItem.ItemUICategory.RowId == secondItem.ItemUICategory.RowId) return false;

        if (firstItem is { RowId: not 0, ItemUICategory.Value: var first } && secondItem is { RowId: not 0, ItemUICategory.Value: var second }) {
            if (first.OrderMajor == second.OrderMajor) {
                return first.OrderMinor > second.OrderMinor;
            }

            return first.OrderMajor > second.OrderMajor;
        }

        return false;
    }
}

public enum FillMode {
    [Description("頂端")]
    Top,

    [Description("底端")]
    Bottom,
}

public enum ItemRarity {
    [Description("白色")]
    White = 1,

    [Description("綠色")]
    Green = 2,

    [Description("藍色")]
    Blue = 3,

    [Description("紫色")]
    Purple = 4,

    [Description("粉紅色")]
    Pink = 7,
}

public enum SortOrderDirection {
    [Description("遞增")]
    Ascending,

    [Description("遞減")]
    Descending,
}

public enum SortOrderMode {
    [Description("名稱")]
    Alphabetically,
    
    [Description("品級")]
    ItemLevel,

    [Description("稀有度")]
    Rarity,

    [Description("出售價格")]
    SellPrice,

    [Description("物品 ID")]
    ItemId,
    
    [Description("物品類型")]
    ItemType,
    
    [Description("裝備等級")]
    Level,
}

public class SortingFilter {
    public required Func<bool> Active { get; init; }
    
    public required Func<InventorySlot, bool> IsSlotAllowed { get; init; }
}

// 欄位名與上游 MidoriKami/SortaKinda 2.2.x 相同，匯入上游匯出的規則代碼時才讀得到。
public class AdditionalSortRule {
    public SortOrderMode Mode { get; set; } = SortOrderMode.ItemId;
    public SortOrderDirection Direction { get; set; } = SortOrderDirection.Ascending;
}
