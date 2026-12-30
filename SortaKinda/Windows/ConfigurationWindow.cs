using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Style;
using Dalamud.Interface.Utility.Raii;
using KamiLib.Classes;
using KamiLib.CommandManager;
using KamiLib.Configuration;
using KamiLib.Window;
using SortaKinda.Classes;
using SortaKinda.Controllers;
using SortaKinda.Modules;
using SortaKinda.ViewComponents;

namespace SortaKinda.Windows;

public class ConfigurationWindow : Window {
    private readonly AreaPaintController areaPaintController = new();

    private readonly TabBar tabBar = new("SortaKindaConfigTabBar", [
        new MainInventoryTab(),
        new ArmoryInventoryTab(),
        new SaddlebagTab(),
        new FreeCompanyChestTab(),
        new GeneralConfigurationTab(),
    ]);

    public ConfigurationWindow() : base("SortaKinda－設定", new Vector2(840.0f, 636.0f), true) {
        Flags |= ImGuiWindowFlags.NoScrollbar;
        Flags |= ImGuiWindowFlags.NoScrollWithMouse;

        WindowFlags = WindowFlags.IsConfigWindow;
        
        TitleBarButtons.Add(new TitleBarButton {
            Icon = FontAwesomeIcon.Cog,
            ShowTooltip = () => ImGui.SetTooltip("開啟設定管理器"),
            Click = _ => System.WindowManager.AddWindow(new ConfigurationManagerWindow(), WindowFlags.OpenImmediately),
            IconOffset = new Vector2(2.0f, 2.0f),
        });

        System.CommandManager.RegisterCommand(new CommandHandler {
            Delegate = OpenConfigWindow,
            ActivationPath = "/",
        });
    }

    public override bool DrawConditions()
        => Service.ClientState is { IsLoggedIn: true };

    public override void PreDraw() {
        SizeConstraints = UiScale.FixedWindowSize(840.0f, 636.0f);
        base.PreDraw();
        StyleModelV1.DalamudStandard.Push();
    }

    protected override void DrawContents() {
        tabBar.Draw();
        areaPaintController.Draw();
    }

    public override void PostDraw() {
        StyleModelV1.DalamudStandard.Pop();
        base.PostDraw();
    }

    private void OpenConfigWindow(params string[] args) {
        switch (Service.ClientState) {
            case { IsLoggedIn: false }:
                Service.ChatGui.PrintError("請先登入角色後再開啟 SortaKinda 設定。");
                return;

            default:
                UnCollapseOrToggle();
                break;
        }
    }
}

public class MainInventoryTab : IInventoryConfigurationTab {
    public string Name => "物品欄";
    
    public bool Disabled => false;
    
    public void DrawInventory() 
        => System.ModuleController.DrawModule(ModuleName.MainInventory);
}

public class ArmoryInventoryTab : IInventoryConfigurationTab {
    public string Name => "兵裝庫";
    
    public bool Disabled => false;
    
    public void DrawInventory() 
        => System.ModuleController.DrawModule(ModuleName.ArmoryInventory);
}

public class SaddlebagTab : IInventoryConfigurationTab {
    public string Name => "陸行鳥鞍囊";
    
    public bool Disabled => false;
    
    public void DrawInventory() 
        => System.ModuleController.DrawModule(ModuleName.Saddlebag);
}

public class FreeCompanyChestTab : IInventoryConfigurationTab {
    public string Name => "公會儲物櫃";
    
    public bool Disabled => false;
    
    public void DrawInventory() 
        => System.ModuleController.DrawModule(ModuleName.FreeCompanyChest);
}

public class GeneralConfigurationTab : ITabItem {
    public string Name => "一般設定";
    
    public bool Disabled => false;
    
    public void Draw() {
        ImGuiTweaks.Header("一般設定");
        using var indent = ImRaii.PushIndent();
        
        SortaKindaPlugin.DrawConfig();
    }
}
