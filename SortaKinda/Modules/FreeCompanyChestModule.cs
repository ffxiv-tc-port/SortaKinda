using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using FFXIVClientStructs.FFXIV.Client.Game;
using SortaKinda.Classes;
using SortaKinda.ViewComponents;

namespace SortaKinda.Modules;

public class FreeCompanyChestConfig : IModuleConfig {
    public List<InventoryConfig> InventoryConfigs { get; set; } = [
        new(InventoryType.FreeCompanyPage1),
        new(InventoryType.FreeCompanyPage2),
        new(InventoryType.FreeCompanyPage3),
        new(InventoryType.FreeCompanyPage4),
        new(InventoryType.FreeCompanyPage5),
    ];
}

// 公會儲物櫃只在設定頁手動按「開始」時整理（FreeCompanyChestSorter）；背包事件、換區、登入等觸發一律不排。
public class FreeCompanyChestModule : ModuleBase<FreeCompanyChestConfig> {
    private const int ItemsPerRow = 10;

    private readonly List<InventoryGridView> views = [];
    private bool viewsOutdated;
    private Vector2 viewOrigin;
    private int selectedPage;

    public override ModuleName ModuleName => ModuleName.FreeCompanyChest;

    protected override List<InventoryGrid> Inventories { get; set; } = [];

    public override FreeCompanyChestConfig ModuleConfig { get; set; } = new();

    protected override void LoadViews() {
        Inventories = [];
        foreach (var config in ModuleConfig.InventoryConfigs) {
            Inventories.Add(new InventoryGrid(config.Type, config));
        }

        views.Clear();
        viewsOutdated = true;
        if (selectedPage >= Inventories.Count) selectedPage = 0;
    }

    protected override void DrawLoaded() {
        if (Inventories.Count == 0) return;

        for (var index = 0; index < Inventories.Count; index++) {
            if (index > 0) ImGui.SameLine();
            if (ImGui.RadioButton($"第 {index + 1} 頁", selectedPage == index)) selectedPage = index;
        }

        // 格子位置在建構時固定，所以等量到頁籤列下方的起點才建。
        var origin = ImGui.GetCursorPos();
        if (viewsOutdated || Vector2.DistanceSquared(origin, viewOrigin) > 1.0f) {
            viewsOutdated = false;
            viewOrigin = origin;
            views.Clear();
            foreach (var grid in Inventories) views.Add(new InventoryGridView(grid, origin, ItemsPerRow));
        }

        var view = views[selectedPage];
        view.Draw();

        ImGui.SetCursorPos(origin + new Vector2(0.0f, view.GetGridSize().Y + ImGuiHelpers.ScaledVector2(0.0f, 8.0f).Y));
        System.FreeCompanyChestSorter.DrawControls(Inventories[selectedPage]);
    }

    protected override void Sort(params InventoryType[] inventoryTypes) { }
}
