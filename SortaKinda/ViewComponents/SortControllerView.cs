using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Utility;
using FFXIVClientStructs.FFXIV.Client.Game;
using KamiLib.Classes;
using KamiLib.Window;
using SortaKinda.Classes;
using SortaKinda.Controllers;
using SortaKinda.Modules;
using SortaKinda.Windows;

namespace SortaKinda.ViewComponents;

public class SortControllerView(SortController sortingController) {
    private readonly SortingRuleListView listView = new(sortingController, sortingController.Rules);

    public void Draw() {
        DrawHeader();
        DrawRules();
    }

    private void DrawHeader() {
        var importExportButtonSize = ImGuiHelpers.ScaledVector2(23.0f, 23.0f);
        var sortButtonSize = ImGuiHelpers.ScaledVector2(100.0f, 23.0f);

        ImGui.SetCursorPosY(ImGui.GetCursorPosY() + 3.0f * ImGuiHelpers.GlobalScale);
        ImGui.TextUnformatted("排序規則");

        ImGui.SameLine(ImGui.GetContentRegionAvail().X - importExportButtonSize.X * 3.0f - sortButtonSize.X - ImGui.GetStyle().ItemSpacing.X * 3.0f);

        if (ImGuiTweaks.IconButtonWithSize(Service.PluginInterface.UiBuilder.IconFontFixedWidthHandle, FontAwesomeIcon.Question, "HelpButton", importExportButtonSize, "開啟說明視窗")) {
            System.WindowManager.AddWindow(new TutorialWindow(), WindowFlags.OpenImmediately);
        }

        ImGui.SameLine();
        if (ImGuiTweaks.IconButtonWithSize(Service.PluginInterface.UiBuilder.IconFontFixedWidthHandle, FontAwesomeIcon.Clipboard, "ImportButton", importExportButtonSize, "從剪貼簿匯入規則")) {
            ImportRules();
        }
        
        ImGui.SameLine();
        if (ImGuiTweaks.IconButtonWithSize(Service.PluginInterface.UiBuilder.IconFontFixedWidthHandle, FontAwesomeIcon.ExternalLinkAlt, "ExportButton", importExportButtonSize, "將規則匯出至剪貼簿")) {
            ExportRules();
        }

        ImGui.SameLine();
        if (ImGui.Button("全部排序", sortButtonSize)) {
            sortingController.SortAllInventories();
        }

        ImGui.Separator();
    }

    private record ClipboardRules(SortingRule[] Rules, MainInventoryConfig MainInventory, ArmoryConfig Armory);
    
    private void ImportRules() {
        try {
            var decodedString = Convert.FromBase64String(ImGui.GetClipboardText());
            var uncompressed = DecompressLimited(decodedString);

            if (uncompressed is null) {
                Service.ChatGui.PrintError("匯入的代碼解開後太大，不像是規則代碼，已取消匯入。");
                return;
            }

            if (uncompressed.IsNullOrEmpty()) {
                Service.ChatGui.PrintError("匯入排序規則時未取得內容，請重新複製代碼後再試。");
                return;
            }

            if (JsonSerializer.Deserialize<ClipboardRules>(uncompressed, SerializerOptions) is { } clipboardData) {
                if (clipboardData.Rules is not { Length: not 0 }) {
                    Service.ChatGui.PrintError("匯入排序規則時未取得內容，請重新複製代碼後再試。");
                    return;
                }

                // 先驗後動：任何一處形狀不對就整筆不匯入，規則檔與兩個格子設定檔都不碰。
                if (FindImportProblem(clipboardData) is { } problem) {
                    Service.ChatGui.PrintError($"匯入的代碼格式不正確（{problem}），已取消匯入，現有設定沒有變動。");
                    Service.Log.Warning($"Rejected rule import: {problem}");
                    return;
                }

                var addedCount = 0;
                foreach (var rule in clipboardData.Rules) {
                    if (sortingController.Rules.All(existingRule => existingRule.Id != rule.Id)) {
                        rule.Index = sortingController.Rules.Count;
                        sortingController.Rules.Add(rule);
                        addedCount++;
                    }
                }

                Service.ChatGui.Print($"已從剪貼簿讀取 {clipboardData.Rules.Length} 條排序規則。", "匯入");
                Service.ChatGui.Print($"已新增 {addedCount} 條排序規則。", "匯入");
                sortingController.SaveConfig();

                // 代碼裡沒有某一邊的格子設定時保留現有的那一邊（舊做法會存成 null、該頁從此載不起來）。
                if (clipboardData.MainInventory is { } mainInventory) {
                    var mainInventoryModule = System.ModuleController.GetModule<MainInventoryModule>();
                    mainInventoryModule.Config = mainInventory;
                    mainInventoryModule.Save();
                    mainInventoryModule.LoadModule();
                }
                else {
                    Service.ChatGui.Print("代碼裡沒有物品欄的格子設定，保留目前的設定。", "匯入");
                }

                if (clipboardData.Armory is { } armory) {
                    var armoryInventoryModule = System.ModuleController.GetModule<ArmoryInventoryModule>();
                    armoryInventoryModule.Config = armory;
                    armoryInventoryModule.Save();
                    armoryInventoryModule.LoadModule();
                }
                else {
                    Service.ChatGui.Print("代碼裡沒有兵裝庫的格子設定，保留目前的設定。", "匯入");
                }
            }
        }
        catch (Exception e) {
            Service.ChatGui.PrintError("匯入規則時發生錯誤，請確認複製的代碼是否正確。");
            Service.Log.Error(e, "Handled exception while importing rules.");
        }
    }

    // 自己匯出的代碼解開約數十 KB；上限只用來擋解開後異常大的內容。
    private const int MaxImportJsonBytes = 4 * 1024 * 1024;

    private static string? DecompressLimited(byte[] compressed) {
        using var input = new MemoryStream(compressed);
        using var gzip = new GZipStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();

        var buffer = new byte[81920];
        int read;
        while ((read = gzip.Read(buffer, 0, buffer.Length)) > 0) {
            if (output.Length + read > MaxImportJsonBytes) return null;
            output.Write(buffer, 0, read);
        }

        return Encoding.UTF8.GetString(output.GetBuffer(), 0, (int) output.Length);
    }

    private static readonly InventoryType[] MainInventoryTypes = [
        InventoryType.Inventory1, InventoryType.Inventory2, InventoryType.Inventory3, InventoryType.Inventory4,
    ];

    private static readonly InventoryType[] ArmoryTypes = [
        InventoryType.ArmoryMainHand, InventoryType.ArmoryOffHand, InventoryType.ArmoryHead, InventoryType.ArmoryBody,
        InventoryType.ArmoryHands, InventoryType.ArmoryLegs, InventoryType.ArmoryFeets, InventoryType.ArmoryEar,
        InventoryType.ArmoryNeck, InventoryType.ArmoryWrist, InventoryType.ArmoryRings, InventoryType.ArmorySoulCrystal,
    ];

    // 回傳第一個問題的簡述；null＝可以匯入。格數不必等於目前每頁格數（InventoryGrid 會補）。
    private static string? FindImportProblem(ClipboardRules data) {
        foreach (var rule in data.Rules) {
            if (rule is null || string.IsNullOrEmpty(rule.Id) || rule.Name is null) return "規則缺少名稱或 ID";

            if (rule.AllowedNameRegexes is null || rule.AllowedItemTypes is null || rule.AllowedItemRarities is null ||
                rule.LevelFilter is null || rule.ItemLevelFilter is null || rule.VendorPriceFilter is null ||
                rule.UntradableFilter is null || rule.UniqueFilter is null || rule.CollectableFilter is null ||
                rule.DyeableFilter is null || rule.RepairableFilter is null) {
                return $"規則「{rule.Name}」缺少篩選設定";
            }
        }

        if (data.MainInventory is { } main) {
            var configs = main.InventoryConfigs;
            if (configs is null || configs.Count != MainInventoryTypes.Length) return "物品欄格子設定的頁數不對";

            for (var index = 0; index < configs.Count; index++) {
                if (configs[index] is not { } config || config.Type != MainInventoryTypes[index]) return "物品欄格子設定的頁別不對";
                if (!IsSlotListValid(config)) return "物品欄格子設定缺少格子";
            }
        }

        if (data.Armory is { } armory) {
            var configs = armory.InventoryConfigs;
            if (configs is null || configs.Count != ArmoryTypes.Length) return "兵裝庫格子設定的類別數不對";

            var seen = new HashSet<InventoryType>();
            foreach (var config in configs) {
                if (config is null || !ArmoryTypes.Contains(config.Type) || !seen.Add(config.Type)) return "兵裝庫格子設定的類別不對";
                if (!IsSlotListValid(config)) return "兵裝庫格子設定缺少格子";
            }
        }

        return null;
    }

    private static bool IsSlotListValid(InventoryConfig config)
        => config.SlotConfigs is { } slots && !slots.Contains(null!);

    private static readonly JsonSerializerOptions SerializerOptions = new() {
        IncludeFields = true,
    };
    
    private void ExportRules() {
        var data = new ClipboardRules(
            sortingController.Rules.ToArray()[1..],
            (MainInventoryConfig) System.ModuleController.GetModule<MainInventoryModule>().Config,
            (ArmoryConfig) System.ModuleController.GetModule<ArmoryInventoryModule>().Config);
        
        var jsonString = JsonSerializer.Serialize(data, SerializerOptions);
        
        var compressed = Util.CompressString(jsonString);
        ImGui.SetClipboardText(Convert.ToBase64String(compressed));

        Service.ChatGui.Print($"已將 {data.Rules.Length} 條規則匯出至剪貼簿。", "匯出");
    }

    private void DrawRules() 
        => listView.Draw();
}
