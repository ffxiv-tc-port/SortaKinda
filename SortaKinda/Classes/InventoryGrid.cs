using System.Collections.Generic;
using System.Linq;
using FFXIVClientStructs.FFXIV.Client.Game;
using SortaKinda.Controllers;
using SortaKinda.Modules;

namespace SortaKinda.Classes;

public class InventoryGrid {
    public InventoryGrid(InventoryType type, InventoryConfig config) {
        Type = type;
        Config = config;
        Inventory = [];

        var configuredCount = config.SlotConfigs.Count;
        var pageSize = InventoryController.GetInventoryPageSize(Type);
        foreach (var index in Enumerable.Range(0, pageSize)) {
            if (config.SlotConfigs.Count <= index) {
                config.SlotConfigs.Add(new SlotConfig {
                    RuleId = SortController.DefaultId,
                });
            }
            
            Inventory.Add(new InventorySlot(Type, config.SlotConfigs[index], index));
        }

        // 補上的格子由 LoadModule 結尾存檔；全新預設是空清單，不算格數變多。
        if (configuredCount != 0 && configuredCount < pageSize) {
            Service.Log.Info($"Detected inventory size larger than current config for {type} ({configuredCount} -> {pageSize}), updating.");
        }
    }

    public InventoryConfig Config { get; init; }
    
    public InventoryType Type { get; }
    
    public List<InventorySlot> Inventory { get; set; }
}