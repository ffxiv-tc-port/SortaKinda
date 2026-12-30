using System;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;

namespace SortaKinda.Controllers;

// 公會儲物櫃沒有 ItemOrderModule 排序器：格號就是實際欄位，每頁固定 50 格。
// 回傳的指標只在這一幀有效；容器的 Items 是 null 時 GetInventorySlot 會回「null＋偏移」的假指標，所以先判。
public static unsafe class InventoryController {
    public const int FreeCompanyPageSize = 50;

    public static bool IsFreeCompanyPage(InventoryType type)
        => type is >= InventoryType.FreeCompanyPage1 and <= InventoryType.FreeCompanyPage5;

    public static int GetInventoryPageSize(InventoryType type) {
        if (IsFreeCompanyPage(type)) return FreeCompanyPageSize;

        var sorter = GetInventorySorter(type);
        return sorter != null ? sorter->ItemsPerPage : 0;
    }

    public static InventoryItem* GetItemForSlot(InventoryType type, int slot) {
        if (IsFreeCompanyPage(type)) return GetContainerSlot(type, slot);

        var itemOrderData = GetItemOrderData(type, slot);
        if (itemOrderData is null) return null;

        return GetContainerSlot(GetAdjustedInventoryType(type) + itemOrderData->Page, itemOrderData->Slot);
    }

    public static InventoryItem* GetContainerSlot(InventoryType type, int slot) {
        var inventoryManager = InventoryManager.Instance();
        if (inventoryManager is null) return null;

        var container = inventoryManager->GetInventoryContainer(type);
        if (container is null || container->Items == null || slot < 0 || slot >= container->Size) return null;

        return container->GetInventorySlot(slot);
    }

    /// <summary>容器已由伺服器載入內容（鞍囊、公會儲物櫃要先打開過才會載入）。</summary>
    public static bool IsContainerReady(InventoryType type) {
        var inventoryManager = InventoryManager.Instance();
        if (inventoryManager is null) return false;

        var container = inventoryManager->GetInventoryContainer(type);
        return container is not null && container->IsLoaded && container->Items != null && container->Size > 0;
    }

    public static int GetContainerSize(InventoryType type) {
        var inventoryManager = InventoryManager.Instance();
        if (inventoryManager is null) return 0;

        var container = inventoryManager->GetInventoryContainer(type);
        return container is null ? 0 : container->Size;
    }

    public static bool HasSorter(InventoryType type)
        => !IsFreeCompanyPage(type) && GetInventorySorter(type) != null;

    public static ItemOrderModuleSorterItemEntry* GetItemOrderData(InventoryType type, int slot) {
        var sorter = GetInventorySorter(type);
        if (sorter == null || sorter->Items.First == null || slot < 0 || slot >= sorter->ItemsPerPage) return null;

        var adjustedSlot = slot + GetInventoryStartIndex(type);
        return adjustedSlot < sorter->Items.Count ? sorter->Items[adjustedSlot] : null;
    }
    
    private static ItemOrderModuleSorter* GetInventorySorter(InventoryType type) {
        var itemOrderModule = ItemOrderModule.Instance();
        if (itemOrderModule == null) return null;

        return type switch {
            InventoryType.Inventory1 => itemOrderModule->InventorySorter,
            InventoryType.Inventory2 => itemOrderModule->InventorySorter,
            InventoryType.Inventory3 => itemOrderModule->InventorySorter,
            InventoryType.Inventory4 => itemOrderModule->InventorySorter,
            InventoryType.ArmoryMainHand => itemOrderModule->ArmouryMainHandSorter,
            InventoryType.ArmoryOffHand => itemOrderModule->ArmouryOffHandSorter,
            InventoryType.ArmoryHead => itemOrderModule->ArmouryHeadSorter,
            InventoryType.ArmoryBody => itemOrderModule->ArmouryBodySorter,
            InventoryType.ArmoryHands => itemOrderModule->ArmouryHandsSorter,
            InventoryType.ArmoryLegs => itemOrderModule->ArmouryLegsSorter,
            InventoryType.ArmoryFeets => itemOrderModule->ArmouryFeetSorter,
            InventoryType.ArmoryEar => itemOrderModule->ArmouryEarsSorter,
            InventoryType.ArmoryNeck => itemOrderModule->ArmouryNeckSorter,
            InventoryType.ArmoryWrist => itemOrderModule->ArmouryWristsSorter,
            InventoryType.ArmoryRings => itemOrderModule->ArmouryRingsSorter,
            InventoryType.ArmorySoulCrystal => itemOrderModule->ArmourySoulCrystalSorter,
            InventoryType.SaddleBag1 => itemOrderModule->SaddleBagSorter,
            InventoryType.SaddleBag2 => itemOrderModule->SaddleBagSorter,
            InventoryType.PremiumSaddleBag1 => itemOrderModule->PremiumSaddleBagSorter,
            InventoryType.PremiumSaddleBag2 => itemOrderModule->PremiumSaddleBagSorter,
            _ when IsFreeCompanyPage(type) => null,
            _ => throw new Exception($"Type Not Implemented: {type}"),
        };
    }

    private static InventoryType GetAdjustedInventoryType(InventoryType type) => type switch {
        InventoryType.Inventory1 => InventoryType.Inventory1,
        InventoryType.Inventory2 => InventoryType.Inventory1,
        InventoryType.Inventory3 => InventoryType.Inventory1,
        InventoryType.Inventory4 => InventoryType.Inventory1,
        InventoryType.SaddleBag2 => InventoryType.SaddleBag1,
        InventoryType.PremiumSaddleBag2 => InventoryType.PremiumSaddleBag1,
        _ => type,
    };

    private static int GetInventoryStartIndex(InventoryType type) => type switch {
        InventoryType.Inventory2 => GetInventoryPageSize(type),
        InventoryType.Inventory3 => GetInventoryPageSize(type) * 2,
        InventoryType.Inventory4 => GetInventoryPageSize(type) * 3,
        InventoryType.SaddleBag2 => GetInventoryPageSize(type),
        InventoryType.PremiumSaddleBag2 => GetInventoryPageSize(type),
        _ => 0,
    };
}
