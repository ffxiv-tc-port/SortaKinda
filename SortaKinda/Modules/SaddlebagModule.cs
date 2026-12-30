using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using FFXIVClientStructs.FFXIV.Client.Game;
using SortaKinda.Classes;
using SortaKinda.Controllers;
using SortaKinda.ViewComponents;

namespace SortaKinda.Modules;

public class SaddlebagConfig : IModuleConfig {
    public List<InventoryConfig> InventoryConfigs { get; set; } = [
        new(InventoryType.SaddleBag1),
        new(InventoryType.SaddleBag2),
        new(InventoryType.PremiumSaddleBag1),
        new(InventoryType.PremiumSaddleBag2),
    ];
}

// 和物品欄同一套做法：交換 ItemOrderModule 排序器的條目（只改顯示順序、不送封包）。
// 鞍囊與豪華鞍囊各一個排序器；容器要先打開過鞍囊才會載入，沒載入就不排（內容未知）。
public class SaddlebagModule : ModuleBase<SaddlebagConfig> {
    private QuadInventoryView? view;

    public override ModuleName ModuleName => ModuleName.Saddlebag;

    protected override List<InventoryGrid> Inventories { get; set; } = [];

    public override SaddlebagConfig ModuleConfig { get; set; } = new();

    protected override void DrawLoaded() {
        if (PageSizeChanged()) LoadViews();
        view?.Draw();
    }

    protected override void LoadViews() {
        Inventories = [];
        foreach (var config in ModuleConfig.InventoryConfigs) {
            Inventories.Add(new InventoryGrid(config.Type, config));
        }

        view = new QuadInventoryView(Inventories, Vector2.Zero);
    }

    protected override void Sort(params InventoryType[] inventoryTypes) {
        if (!System.SystemConfig.SortSaddlebag) return;
        if (PageSizeChanged()) LoadViews();

        QueueIfReady(inventoryTypes, InventoryType.SaddleBag1, InventoryType.SaddleBag2);
        QueueIfReady(inventoryTypes, InventoryType.PremiumSaddleBag1, InventoryType.PremiumSaddleBag2);
    }

    // 登入時排序器可能還沒有每頁格數（鞍囊沒打開過）：之後讀到不同的格數就重建格子。
    private bool PageSizeChanged() {
        foreach (var grid in Inventories) {
            var pageSize = InventoryController.GetInventoryPageSize(grid.Type);
            if (pageSize > 0 && pageSize != grid.Inventory.Count) return true;
        }

        return false;
    }

    private void QueueIfReady(InventoryType[] requested, InventoryType firstPage, InventoryType secondPage) {
        if (!requested.Contains(firstPage) && !requested.Contains(secondPage)) return;
        if (!InventoryController.HasSorter(firstPage)) return;
        if (!InventoryController.IsContainerReady(firstPage) || !InventoryController.IsContainerReady(secondPage)) return;

        var grids = Inventories.Where(grid => grid.Type == firstPage || grid.Type == secondPage).ToArray();
        if (grids.Length != 2 || grids.Any(grid => grid.Inventory.Count == 0)) return;

        if (grids.SelectMany(grid => grid.Inventory).Any(slot =>
                System.SystemConfig.ReorderUnsortedItems || slot.Rule.Id is not SortController.DefaultId)) {
            System.SortingThreadController.AddSortingTask(firstPage, grids);
        }
    }
}
