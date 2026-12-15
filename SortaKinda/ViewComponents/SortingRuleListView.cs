using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using KamiLib.Classes;
using SortaKinda.Classes;
using SortaKinda.Controllers;
using SortaKinda.Windows;

namespace SortaKinda.ViewComponents;

public class SortingRuleListView(SortController sortController, List<SortingRule> rules) {
    private int? deletionRuleId;

    public void Draw() {
        var region = ImGui.GetContentRegionAvail();
        var negativeOffset = new Vector2(0.0f, UiScale.Px(23.0f) + ImGui.GetStyle().ItemSpacing.Y + 1.0f);
        deletionRuleId = null;

        using (var ruleList = ImRaii.Child("RuleListChild", region - negativeOffset)) {
            if (ruleList) {
                foreach (var index in Enumerable.Range(0, rules.Count)) {
                    var rule = rules[index];
                    if (rule.Index != index) {
                        rule.Index = index;
                        sortController.SaveConfig();
                    }

                    DrawRule(rule, index);
                }
            }
        }
        
        AddNewRuleButton();

        if (deletionRuleId is { } ruleToDelete) {
            if (ruleToDelete == rules.Count) {
                System.SortController.SelectedRuleIndex = rules.Count - 1;
            }
            rules.RemoveAt(ruleToDelete);
            sortController.SaveConfig();
        }
    }

    private void AddNewRuleButton() {
        if (ImGuiTweaks.IconButtonWithSize(Service.PluginInterface.UiBuilder.IconFontFixedWidthHandle, FontAwesomeIcon.Plus, "AddNewRuleButton", ImGui.GetContentRegionAvail() with { Y = UiScale.Px(23.0f) })) {
            var newRule = new SortingRule {
                Color = GetRandomColor(),
                Id = Guid.NewGuid().ToString("N"),
                Name = "新規則",
                Index = rules.Count
            };

            rules.Add(newRule);
            sortController.SaveConfig();

            System.WindowManager.AddWindow(new RuleConfigWindow(newRule, rules));
        }
    }

    private void DrawRule(SortingRule rule, int index) {
        DrawArrows(index);
        DrawRadioButton(index);
        DrawRuleEntry(rule, index);
    }

    private void DrawArrows(int index) {
        var rule = rules[index];

        // 「未排序」列兩顆箭頭恆停用：透明占位讓圓鈕對齊。限第 0 列，透明的按鈕一定也是停用的。
        using var unsortedPlaceholder = ImRaii.PushStyle(ImGuiStyleVar.Alpha, 0.0f, index is 0 && rule.Id is SortController.DefaultId);

        using (var _ = ImRaii.Disabled(index is 0 || index == rules.Count - 1)) {
            if (ImGuiComponents.IconButton($"##DownButton{rule.Id}", FontAwesomeIcon.ArrowDown)) {
                if (rules.Count > 1) {
                    rules.Remove(rule);
                    rules.Insert(index + 1, rule);
                    sortController.SaveConfig();
                }
            }
        }

        ImGui.SameLine();
        
        using (var _ = ImRaii.Disabled(index is 1 or 0)) {
            if (ImGuiComponents.IconButton($"##UpButton{rule.Id}", FontAwesomeIcon.ArrowUp)) {
                if (rules.Count > 1) {
                    rules.Remove(rule);
                    rules.Insert(index - 1, rule);
                    sortController.SaveConfig();
                }
            }
        }
    }

    private static void DrawRadioButton(int index) {
        ImGui.SameLine();
        ImGui.RadioButton($"##Selected{index}", ref System.SortController.SelectedRuleIndex, index);
    }

    private void DrawRuleEntry(SortingRule rule, int index) {
        ImGui.SameLine();

        var ruleColor = rule.Color;
        ImGui.ColorEdit4($"##{rule.Id}ColorEdit", ref ruleColor, ImGuiColorEditFlags.NoPicker | ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.NoTooltip);

        ImGui.SameLine();
        ImGui.TextUnformatted(rule.Id is SortController.DefaultId ? "未排序" : rule.Name);

        // 「未排序」不能刪除也不能設定，不畫按不下去的按鈕。
        if (rule.Id is SortController.DefaultId) return;

        DrawDeleteButton(index);
        DrawConfigButton(rule);
    }

    private void DrawDeleteButton(int index) {
        var buttonSize = UiScale.Px(23.0f, 23.0f);

        ImGui.SameLine(ImGui.GetContentRegionAvail().X - buttonSize.X * 2.0f - ImGui.GetStyle().ItemSpacing.X);

        using (var _ = ImRaii.Disabled(!(ImGui.GetIO().KeyShift && ImGui.GetIO().KeyCtrl))) {
            if (ImGuiTweaks.IconButtonWithSize(Service.PluginInterface.UiBuilder.IconFontFixedWidthHandle, FontAwesomeIcon.Trash, index.ToString(), buttonSize)) {
                deletionRuleId = index;
            }
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) {
            // 說明框固定全亮：呼叫端若在停用區段內呼叫，不推回 1 會跟著變淡。
            using var tooltipAlpha = ImRaii.PushStyle(ImGuiStyleVar.Alpha, 1.0f);
            ImGui.SetTooltip("按住 Shift + Ctrl 並點擊，即可刪除此規則");
        }
    }

    private void DrawConfigButton(SortingRule rule) {
        var buttonSize = UiScale.Px(23.0f, 23.0f);
        ImGui.SameLine(ImGui.GetContentRegionAvail().X - buttonSize.X);

        if (ImGuiTweaks.IconButtonWithSize(Service.PluginInterface.UiBuilder.IconFontFixedWidthHandle, FontAwesomeIcon.Cog, rule.Id, buttonSize)) {
            System.WindowManager.AddWindow(new RuleConfigWindow(rule, rules));
        }
    }

    private static Vector4 GetRandomColor() {
        var random = new Random();

        return new Vector4(
            random.Next(0, 255) / 255.0f,
            random.Next(0, 255) / 255.0f,
            random.Next(0, 255) / 255.0f,
            1.0f);
    }
}
