using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using Dalamud.Interface;
using KamiLib.Configuration;
using SortaKinda.Classes;
using SortaKinda.ViewComponents;

namespace SortaKinda.Controllers;

public class SortingRuleConfig {
    public List<SortingRule> Rules { get; set; } = [
        new() {
            Color = KnownColor.White.Vector(),
            Id = SortController.DefaultId,
            Name = "Unsorted",
        },
    ];
}

public class SortController {
    public const string DefaultId = "Default";
    
    public int SelectedRuleIndex = 0;
    
    public SortingRuleConfig RuleConfig { get; set; } = new();
    
    public SortingRule SelectedRule 
        => SelectedRuleIndex < RuleConfig.Rules.Count ? RuleConfig.Rules[SelectedRuleIndex] : DefaultRule;
    
    public SortControllerView? View { get; set; }

    private static SortingRule DefaultRule => new() {
        Id = DefaultId,
        Name = "Unsorted",
        Index = 0,
        Color = KnownColor.White.Vector()
    };

    public List<SortingRule> Rules 
        => RuleConfig.Rules;

    public void SortAllInventories() 
        => System.ModuleController.Sort();

    public void Load() {
        RuleConfig = LoadConfig();
        FillMissingRuleData();

        View = new SortControllerView(this);
        EnsureDefaultRule();
    }

    public void Draw() => View?.Draw();

    // 每格每次查（設定視窗每幀、排序每條規則×每格）：迴圈不捕獲變數＝不配置；重複 Id 取第一個。
    public SortingRule GetRule(string id) {
        var rules = RuleConfig.Rules;
        for (var index = 0; index < rules.Count; index++) {
            if (rules[index].Id == id) return rules[index];
        }

        return rules[0];
    }

    // 規則檔裡明寫 null 的清單、規則、篩選欄位在這裡一次補好；之後排序與介面讀規則都不判 null。
    private void FillMissingRuleData() {
        RuleConfig.Rules ??= [];
        RuleConfig.Rules.RemoveAll(static rule => rule is null);

        foreach (var rule in RuleConfig.Rules) {
            rule.FillMissing();
        }
    }

    private void EnsureDefaultRule() {
        if (RuleConfig.Rules.Count is 0) {
            RuleConfig.Rules.Add(DefaultRule);
        }

        if (RuleConfig.Rules[0] is not { Id: DefaultId, Name: "Unsorted", Index: 0 }) {
            RuleConfig.Rules[0] = DefaultRule;
        }
    }
    
    private SortingRuleConfig LoadConfig()
        => Service.PluginInterface.LoadCharacterFile<SortingRuleConfig>(Service.PlayerState.ContentId, "SortingRules.config.json", () => new SortingRuleConfig());

    public void SaveConfig() 
        => Service.PluginInterface.SaveCharacterFile(Service.PlayerState.ContentId, "SortingRules.config.json", RuleConfig);
}