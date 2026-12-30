using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Inventory.InventoryEventArgTypes;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using KamiLib.CommandManager;
using KamiLib.Configuration;
using KamiLib.Window;
using KamiToolKit;
using SortaKinda.Addons;
using SortaKinda.Classes;
using SortaKinda.Controllers;
using SortaKinda.Windows;

namespace SortaKinda;

public sealed class SortaKindaPlugin : IDalamudPlugin {
    private uint lastJob = uint.MaxValue;
    private DateTime lastSortCommand = DateTime.MinValue;
    private readonly CancellationTokenSource serializerWarmupCancel = new();
    
    public SortaKindaPlugin(IDalamudPluginInterface pluginInterface) {
        pluginInterface.Create<Service>();

        System.NativeController = new NativeController(Service.PluginInterface);
        System.SystemConfig = new SystemConfig();
        System.SortingThreadController = new SortingThreadController();
        System.FreeCompanyChestSorter = new FreeCompanyChestSorter();
        System.SortController = new SortController();
        System.ModuleController = new ModuleController();
        System.CommandManager = new CommandManager(Service.PluginInterface, "sortakinda", "sorta");
        System.WindowManager = new WindowManager(Service.PluginInterface);

        System.CommandManager.RegisterCommand(new CommandHandler {
            Delegate = SortCommand,
            ActivationPath = "/sort",
        });
        
        System.WindowManager.AddWindow(new ConfigurationWindow(), WindowFlags.IsConfigWindow);

        var loggedInAtLoad = Service.ClientState is { IsLoggedIn: true };

        // 已登入時緊接著就在框架執行緒上做登入處理，暖身來不及先跑完，只會跟它搶 JIT 與 CPU。
        if (!loggedInAtLoad) {
            var warmupToken = serializerWarmupCancel.Token;
            Task.Run(() => SerializerWarmup.Run(warmupToken), warmupToken);
        }

        System.AddonControllers = new AddonControllers();
        
        Service.ClientState.Login += OnLogin;
        Service.ClientState.Logout += OnLogout;
        Service.Framework.Update += OnUpdate;
        Service.ClientState.TerritoryChanged += OnZoneChange;
        Service.GameInventory.InventoryChanged += OnInventoryChanged;

        // 放最後：登入處理不和建構子後半同時跑。
        if (loggedInAtLoad) {
            Service.Framework.RunOnFrameworkThread(OnLogin);
        }
    }

    public void Dispose() {
        serializerWarmupCancel.Cancel();

        Service.ClientState.Login -= OnLogin;
        Service.ClientState.Logout -= OnLogout;
        Service.Framework.Update -= OnUpdate;
        Service.ClientState.TerritoryChanged -= OnZoneChange;
        Service.GameInventory.InventoryChanged -= OnInventoryChanged;

        System.WindowManager.Dispose();
        System.ModuleController.Dispose();
        System.FreeCompanyChestSorter.Dispose();
        System.SortingThreadController.Dispose();
        System.CommandManager.Dispose();
        System.AddonControllers.Dispose();
        System.NativeController.Dispose();
    }
    
    private void OnLogin() {
        System.SortingThreadController.ClearPending();

        System.SystemConfig = LoadConfig();
        System.SystemConfig.UpdateCharacterData();
        SaveConfig();

        System.SortController.Load();
        System.ModuleController.Load();

        if (System.SystemConfig.SortOnLogin) {
            System.ModuleController.Sort();
            System.SortingThreadController.DeferPendingToLoginQueue();
        }
    }

    private void OnLogout(int type, int code) {
        System.FreeCompanyChestSorter.Stop("已登出", false);
        System.ModuleController.Unload();
        System.SortingThreadController.ClearPending();
        lastJob = uint.MaxValue;
    }

    private void OnUpdate(IFramework framework) {
        if (Service.ClientState is { IsLoggedIn: false }) return;
        if (Service.ObjectTable is not { LocalPlayer.ClassJob.RowId: var classJobId }) return;

        System.FreeCompanyChestSorter.Update();
        
        // Don't update modules if the Retainer transfer window is open
        if (Service.GameGui.GetAddonByName("RetainerItemTransferProgress") != nint.Zero) return;
        
        System.ModuleController.Update();

        // Prevent sorting on load, we have a different option for that
        if (lastJob is uint.MaxValue) lastJob = classJobId;

        if (System.SystemConfig.SortOnJobChange && lastJob != classJobId) {
            System.ModuleController.Sort();
            lastJob = classJobId;
        }
        
        System.SortingThreadController.Update();
    }

    private void OnZoneChange(ushort e) {
        System.FreeCompanyChestSorter.Stop("切換地區", true);
        if (Service.ClientState is { IsLoggedIn: false }) return;

        if (System.SystemConfig.SortOnZoneChange) System.ModuleController.Sort();
    }

    private void OnInventoryChanged(IReadOnlyCollection<InventoryEventArgs> events) 
        => System.ModuleController.InventoryChanged(events);

    private void SortCommand(params string[] args) {
        if (!Service.ClientState.IsLoggedIn) {
            Service.ChatGui.PrintError("請先登入角色後再執行排序。");
            return;
        }

        var timeSinceLastSort = DateTime.UtcNow - lastSortCommand;
        
        if (timeSinceLastSort.TotalSeconds > 10) {
            System.ModuleController.Sort();
            if (!System.SortingThreadController.HasPendingRequests) {
                Service.ChatGui.PrintError("沒有可執行的排序。請用 /sortakinda 開啟設定，將排序規則套用到格子，或勾選「重新排列未排序物品」。若已完成設定，請等待物品欄載入後再試。");
                return;
            }

            lastSortCommand = DateTime.UtcNow;
            Service.ChatGui.Print("[SortaKinda] 已排入排序佇列。");
        }
        else {
            Service.ChatGui.PrintError($"距離上次排序時間太短，請在 {Math.Ceiling(10 - timeSinceLastSort.TotalSeconds)} 秒後再試。");
        }
    }
    
    public static void DrawConfig() {
        var settingsChanged = ImGui.Checkbox("新增物品時排序", ref System.SystemConfig.SortOnItemAdded);
        settingsChanged |= ImGui.Checkbox("移除物品時排序", ref System.SystemConfig.SortOnItemRemoved);
        settingsChanged |= ImGui.Checkbox("物品變更時排序", ref System.SystemConfig.SortOnItemChanged);
        settingsChanged |= ImGui.Checkbox("移動物品時排序", ref System.SystemConfig.SortOnItemMoved);
        settingsChanged |= ImGui.Checkbox("合併物品時排序", ref System.SystemConfig.SortOnItemMerged);
        settingsChanged |= ImGui.Checkbox("拆分物品時排序", ref System.SystemConfig.SortOnItemSplit);
        settingsChanged |= ImGui.Checkbox("切換地區時排序", ref System.SystemConfig.SortOnZoneChange);
        settingsChanged |= ImGui.Checkbox("切換職業時排序", ref System.SystemConfig.SortOnJobChange);
        settingsChanged |= ImGui.Checkbox("登入時排序", ref System.SystemConfig.SortOnLogin);
        settingsChanged |= ImGui.Checkbox("重新排列未排序物品", ref System.SystemConfig.ReorderUnsortedItems);
        settingsChanged |= ImGui.Checkbox("排序陸行鳥鞍囊", ref System.SystemConfig.SortSaddlebag);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("在「陸行鳥鞍囊」分頁設定格子規則；鞍囊要在這次登入後打開過才會排序。");

        if (settingsChanged) {
            SaveConfig();
        }
    }

    private static SystemConfig LoadConfig() 
        => Service.PluginInterface.LoadCharacterFile<SystemConfig>(Service.PlayerState.ContentId, "System.config.json", () => new SystemConfig());

    internal static void SaveConfig()
        => Service.PluginInterface.SaveCharacterFile(Service.PlayerState.ContentId, "System.config.json", System.SystemConfig);
}
