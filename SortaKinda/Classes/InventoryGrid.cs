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

        // 補上的格子由模組在 LoadModule 結尾一起存檔，這裡不寫檔。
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

        // 全新的預設設定是空清單、在這裡第一次補滿，不算「格數變多」。
        if (configuredCount != 0 && configuredCount < pageSize) {
            Service.Log.Info($"Detected inventory size larger than current config for {type} ({configuredCount} -> {pageSize}), updating.");
        }
    }

    public InventoryConfig Config { get; init; }
    
    public InventoryType Type { get; }
    
    public List<InventorySlot> Inventory { get; set; }
}