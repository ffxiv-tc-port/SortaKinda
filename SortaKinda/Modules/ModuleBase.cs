using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Linq;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using FFXIVClientStructs.FFXIV.Client.Game;
using KamiLib.Configuration;
using SortaKinda.Classes;
using SortaKinda.Controllers;

namespace SortaKinda.Modules;

public class InventoryConfig {
    // 不讀遊戲每頁格數（可能不在框架執行緒）；InventoryGrid 載入時補滿。
    public InventoryConfig(InventoryType type) {
        Type = type;
        SlotConfigs = [];
    }

    public List<SlotConfig> SlotConfigs { get; set; }
    
    public InventoryType Type { get; set; }
}

public interface IModule : IDisposable {
    ModuleName ModuleName { get; }
    
    IEnumerable<InventoryType> InventoryTypes { get; }

    void LoadModule();
    
    void UnloadModule();
    
    void UpdateModule();
    
    void SortModule();
    
    void Draw();
    
    void InventoryChanged(params InventoryType[] changedInventories);

    IModuleConfig Config { get; set; }
    
    void Save();
}

public interface IModuleConfig {
    List<InventoryConfig> InventoryConfigs { get; set; }
}

public abstract class ModuleBase<T> : IModule where T : IModuleConfig, new() {
    // 不變式：IsLoaded 只在 LoadModule／LoadViews 全部成功後為真；載一半時 Update／Sort／Draw 都不碰它。
    private bool IsLoaded { get; set; }

    private bool loadFailed;
    
    private float lastScale;
    
    protected abstract List<InventoryGrid> Inventories { get; set; }
    
    public IEnumerable<InventoryType> InventoryTypes 
        => Inventories.Select(inventory => inventory.Type);

    public abstract T ModuleConfig { get; set; }

    public IModuleConfig Config {
        get => ModuleConfig;
        set => ModuleConfig = (T) value;
    }

    public void Save()
        => SaveConfig();

    public abstract ModuleName ModuleName { get; }

    public void Draw() {
        if (IsLoaded) {
            DrawLoaded();
            return;
        }

        if (loadFailed) {
            ImGui.TextColored(KnownColor.Orange.Vector(), "這一頁的格子設定載入失敗，詳情見 Dalamud 記錄（/xllog）。");
            ImGui.TextColored(KnownColor.Orange.Vector(), "請重新匯入正確的規則代碼，或重新登入後再試。");
        }
    }

    protected abstract void DrawLoaded();

    protected abstract void LoadViews();

    public virtual void Dispose() { }

    public void LoadModule() {
        Service.Log.Debug($"[{ModuleName}] Loading Module");

        IsLoaded = false;
        loadFailed = true;

        ModuleConfig = LoadConfig();
        ThrowIfMalformed(ModuleConfig);
        Load();
        LoadViews();
        lastScale = ImGuiHelpers.GlobalScale;

        IsLoaded = true;
        loadFailed = false;

        SaveConfig();
    }

    public void UnloadModule() {
        IsLoaded = false;
        loadFailed = false;
    }

    // UpdateModule 每幀逐格讀 SlotConfigs：null 清單或 null 元素要在載入時擋下，不能留到每幀才擲。
    private static void ThrowIfMalformed(T config) {
        if (config?.InventoryConfigs is not { } inventoryConfigs) {
            throw new InvalidDataException("InventoryConfigs is missing.");
        }

        foreach (var inventory in inventoryConfigs) {
            if (inventory?.SlotConfigs is not { } slots || slots.Contains(null!)) {
                throw new InvalidDataException("An inventory config or its SlotConfigs is missing.");
            }
        }
    }

    public void UpdateModule() {
        if (!IsLoaded) return;

        var needsSaving = false;
        foreach (var inventory in ModuleConfig.InventoryConfigs) {
            foreach (var slot in inventory.SlotConfigs) {
                if (slot.Dirty) {
                    needsSaving = true;
                    slot.Dirty = false;
                }
            }
        }

        if (needsSaving) SaveConfig();

        var scale = ImGuiHelpers.GlobalScale;
        if (!scale.Equals(lastScale)) {
            // 先記下縮放、先標未載入：重建失敗只擲這一次，模組停用到下次 LoadModule，不每幀重試。
            lastScale = scale;
            IsLoaded = false;
            loadFailed = true;

            LoadViews();

            IsLoaded = true;
            loadFailed = false;
        }
    }

    public void SortModule() {
        if (!IsLoaded) return;

        Sort(InventoryTypes.ToArray());
    }

    protected virtual void Load() { }

    // 換角色時 IsLoggedIn 比 Login 事件早為真：沒載入就不排，免得用上一個角色的格子設定。
    public void InventoryChanged(params InventoryType[] changedInventories) {
        if (!IsLoaded) return;

        Sort(changedInventories);
    }


    protected abstract void Sort(params InventoryType[] inventories);

    private T LoadConfig()
        => Service.PluginInterface.LoadCharacterFile<T>(Service.PlayerState.ContentId, $"{ModuleName}.config.json", () => new T());

    private void SaveConfig() 
        => Service.PluginInterface.SaveCharacterFile(Service.PlayerState.ContentId, $"{ModuleName}.config.json", ModuleConfig);
}

public enum ModuleName {
    [Description("MainInventory")] 
    MainInventory,

    [Description("ArmoryInventory")] 
    ArmoryInventory,

    [Description("Saddlebag")] 
    Saddlebag,

    [Description("FreeCompanyChest")] 
    FreeCompanyChest,
}