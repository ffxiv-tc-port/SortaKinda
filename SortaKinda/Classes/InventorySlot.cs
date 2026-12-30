using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using Lumina.Excel.Sheets;
using SortaKinda.Controllers;

namespace SortaKinda.Classes;

public class SlotConfig {
    [JsonIgnore] public bool Dirty;

    public string RuleId { get; set; } = SortController.DefaultId;
}

// virtualOrder（只有公會儲物櫃頁有）：顯示格 → 實際欄位的模擬對照表，等同 ItemOrderModule 排序器；
// 排序演算法在上面換條目、算出計畫後由呼叫端還原成恆等，平常就是實際欄位。
public unsafe class InventorySlot(InventoryType type, SlotConfig config, int index, int[]? virtualOrder = null) {

    private InventoryType Type { get; } = type;

    private readonly int[]? order = virtualOrder;

    public SlotConfig Config { get; init; } = config;

    [MemberNotNullWhen(true, "ExdItem")] 
    public bool HasItem {
        get {
            var item = InventoryItem;
            return item != null && item->ItemId is not 0;
        }
    }
    
    // 取不到道具指標或表裡沒有這個 ID 時回第 0 列（空道具），呼叫端可以在判 HasItem 前先取。
    public Item ExdItem {
        get {
            var item = InventoryItem;
            var sheet = Service.DataManager.GetExcelSheet<Item>();
            if (item == null) return sheet.GetRow(0);

            return sheet.GetRowOrDefault(item->ItemId) ?? sheet.GetRow(0);
        }
    }
    
    public InventoryItem* InventoryItem => order is null
        ? InventoryController.GetItemForSlot(Type, Slot)
        : InventoryController.GetContainerSlot(Type, order[Slot]);

    /// <summary>兩格共用同一份模擬對照表時互換條目並回 true；不是模擬格回 false。</summary>
    public bool TrySwapVirtual(InventorySlot other) {
        if (order is null) return false;
        if (!ReferenceEquals(order, other.order)) return true;

        (order[Slot], order[other.Slot]) = (order[other.Slot], order[Slot]);
        return true;
    }
    
    public ItemOrderModuleSorterItemEntry* ItemOrderEntry => InventoryController.GetItemOrderData(Type, Slot);

    public SortingRule Rule {
        get {
            var sortControllerRule = System.SortController.GetRule(Config.RuleId);

            if (sortControllerRule.Id != Config.RuleId) {
                TryApplyRule(sortControllerRule.Id);
            }
            return sortControllerRule;
        }
    }

    public int Slot { get; init; } = index;

    public void OnLeftClick() => TryApplyRule(System.SortController.SelectedRule.Id);

    public void OnRightClick() => TryApplyRule(SortController.DefaultId);

    public void OnDragCollision() => TryApplyRule(System.SortController.SelectedRule.Id);

    public void OnHover() => Rule.ShowTooltip();

    private void TryApplyRule(string id) {
        if (Config.RuleId != id) {
            Config.RuleId = id;
            Config.Dirty = true;
        }
    }
}
