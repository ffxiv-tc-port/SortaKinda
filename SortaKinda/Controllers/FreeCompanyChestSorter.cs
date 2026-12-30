using System;
using System.Collections.Generic;
using System.Drawing;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using SortaKinda.Classes;

namespace SortaKinda.Controllers;

// 本檔假設與契約：搬移走遊戲自己的拖放路徑 AgentFreeCompanyChest::MoveItemInChest（拖放處理常式只要來源或目的是儲物櫃頁就呼叫它，
//   不走 MoveItemSlot）；它是非同步請求，本機格子要等伺服器回覆才變，所以以「兩格內容變成預期」判成功。
// - 一次只有一筆在途；每步動手前重讀兩格，和計畫不同（別的成員動過）就重算計畫；連續重算過多就停。
// - 只排使用者手動開始的那一頁、只在儲物櫃視窗開著且顯示同一頁時跑；執行旗標不存檔，載入／登入不會自己開始。
// - 不跨幀保存原生指標：容器、agent、視窗每幀重取；跨幀只存頁別、格號與內容快照。
public sealed unsafe class FreeCompanyChestSorter : IDisposable {
    private const string MoveItemInChestSignature = "40 53 55 56 57 41 57 48 83 EC ?? 45 33 FF";
    private const string ChestAddonName = "FreeCompanyChest";
    private const long ResponseTimeoutMs = 12_000;
    private const long MismatchGraceMs = 1_500;
    private const int MaxConsecutiveReplans = 3;
    public const int MinStepDelayMs = 1_000;
    public const int MaxStepDelayMs = 10_000;

    private enum Phase { Ready, Waiting, Settling }

    internal readonly record struct Snapshot(uint ItemId, int Quantity, byte Flags) {
        public bool SameKind(Snapshot other) => ItemId == other.ItemId && Flags == other.Flags;
    }

    internal readonly record struct Step(int Source, int Target, Snapshot SourceItem, Snapshot TargetItem);

    private bool resolveAttempted;
    private nint moveItemInChest;
    private string resolveFailure = string.Empty;

    private bool running;
    private InventoryGrid? grid;
    private InventoryType page;
    private Phase phase;
    private readonly List<Step> plan = [];
    private int stepIndex;
    private Step? lastDone;
    private long sentAt;
    private long firstMismatchAt;
    private long nextAt;
    private int moves;
    private int consecutiveReplans;
    private string status = string.Empty;

    public bool IsRunning => running;

    public void Dispose() {
        running = false;
        grid = null;
        plan.Clear();
    }

    public void Start(InventoryGrid targetGrid) {
        if (running) return;

        if (!TryResolveMoveFunction()) {
            Service.ChatGui.PrintError($"[SortaKinda] 無法開始整理公會儲物櫃：找不到儲物櫃的搬移函式（{resolveFailure}）");
            return;
        }

        if (!CanStart(targetGrid.Type, out var reason)) {
            Service.ChatGui.PrintError($"[SortaKinda] 無法開始整理公會儲物櫃：{reason}");
            return;
        }

        grid = targetGrid;
        page = targetGrid.Type;
        moves = 0;
        consecutiveReplans = 0;
        lastDone = null;

        if (!BuildPlan(out reason)) {
            grid = null;
            Service.ChatGui.PrintError($"[SortaKinda] 無法開始整理公會儲物櫃：{reason}");
            return;
        }

        if (plan.Count == 0) {
            grid = null;
            Service.ChatGui.Print($"[SortaKinda] 公會儲物櫃{PageLabel(page)}已經照規則排好，不需要移動。");
            return;
        }

        running = true;
        phase = Phase.Ready;
        status = $"整理中：預計 {plan.Count} 步";
        Service.Log.Information($"[FreeCompanyChest] 開始整理 {page}：計畫 {plan.Count} 步，每步間隔 {StepDelayMs} ms。");
        Service.ChatGui.Print($"[SortaKinda] 開始整理公會儲物櫃{PageLabel(page)}（預計 {plan.Count} 步，每步都等伺服器回應，請勿關閉儲物櫃視窗）。");
    }

    /// <summary>停止並（需要時）在聊天欄說明原因一次；沒在跑時什麼都不做。</summary>
    public void Stop(string reason, bool notify, bool error = false) {
        if (!running) return;

        running = false;
        grid = null;
        plan.Clear();
        status = $"已停止：{reason}（已移動 {moves} 次）";
        Service.Log.Information($"[FreeCompanyChest] 停止整理 {page}：{reason}；已移動 {moves} 次。");
        if (!notify) return;

        var message = $"[SortaKinda] 公會儲物櫃整理已停止：{reason}（已移動 {moves} 次）";
        if (error) Service.ChatGui.PrintError(message);
        else Service.ChatGui.Print(message);
    }

    public void Update() {
        if (!running || grid is null) return;

        if (!Service.ClientState.IsLoggedIn) {
            Stop("已登出", false);
            return;
        }

        if (!TryReadChestView(out var shownPage, out var crystalShown)) {
            Stop("公會儲物櫃視窗已關閉", true);
            return;
        }

        if (crystalShown || (shownPage >= 0 && shownPage != PageIndex(page))) {
            Stop("儲物櫃切換到其他頁", true);
            return;
        }

        if (!InventoryController.IsContainerReady(page)) {
            Stop("讀不到這一頁的內容", true, true);
            return;
        }

        var now = Environment.TickCount64;
        switch (phase) {
            case Phase.Waiting:
                UpdateWaiting(now);
                break;

            case Phase.Settling when now >= nextAt:
                UpdateSettling(now);
                break;

            case Phase.Ready:
                SendNextStep(now);
                break;
        }
    }

    private void UpdateWaiting(long now) {
        var step = plan[stepIndex];
        var source = Read(step.Source);
        var target = Read(step.Target);

        if (source == step.TargetItem && target == step.SourceItem) {
            Service.Log.Information($"[FreeCompanyChest] {page}#{step.Source}→#{step.Target}（itemId={step.SourceItem.ItemId}）生效，等了 {now - sentAt} ms。");
            moves++;
            consecutiveReplans = 0;
            lastDone = step;
            stepIndex++;
            phase = Phase.Settling;
            nextAt = now + StepDelayMs;
            status = $"整理中：{stepIndex}／{plan.Count} 步（已移動 {moves} 次）";
            return;
        }

        if (source == step.SourceItem && target == step.TargetItem) {
            if (now - sentAt < ResponseTimeoutMs) return;

            Service.Log.Information($"[FreeCompanyChest] 移動 {page}#{step.Source}→#{step.Target} 送出 {ResponseTimeoutMs} ms 後內容沒變。");
            Stop("移動沒有生效，可能沒有這一頁的權限、儲物櫃正被其他成員使用，或被伺服器拒絕", true, true);
            return;
        }

        if (firstMismatchAt == 0) firstMismatchAt = now;
        if (now - firstMismatchAt >= MismatchGraceMs) Replan(now, "移動後的內容和預期不同");
    }

    private void UpdateSettling(long now) {
        if (lastDone is { } done) {
            var source = Read(done.Source);
            var target = Read(done.Target);
            if (source == done.SourceItem && target == done.TargetItem) {
                Stop("上一步的移動被伺服器退回", true, true);
                return;
            }
        }

        phase = Phase.Ready;
        SendNextStep(now);
    }

    private void SendNextStep(long now) {
        if (stepIndex >= plan.Count) {
            var finished = moves;
            running = false;
            grid = null;
            plan.Clear();
            status = $"已完成：移動 {finished} 次";
            Service.Log.Information($"[FreeCompanyChest] 整理完成 {page}：移動 {finished} 次。");
            Service.ChatGui.Print($"[SortaKinda] 公會儲物櫃{PageLabel(page)}整理完成（移動 {finished} 次）。");
            return;
        }

        var step = plan[stepIndex];
        if (Read(step.Source) != step.SourceItem || Read(step.Target) != step.TargetItem) {
            Replan(now, "格子內容和計畫不同（可能有其他成員動過）");
            return;
        }

        var agent = GetChestAgent();
        if (agent == null || moveItemInChest == 0) {
            Stop("公會儲物櫃視窗未就緒", true, true);
            return;
        }

        ((delegate* unmanaged<nint, uint, uint, uint, uint, void>) moveItemInChest)((nint) agent, (uint) page, (uint) step.Source, (uint) page, (uint) step.Target);
        sentAt = now;
        firstMismatchAt = 0;
        phase = Phase.Waiting;
    }

    private void Replan(long now, string reason) {
        consecutiveReplans++;
        if (consecutiveReplans > MaxConsecutiveReplans) {
            Stop("儲物櫃內容一直在變動，為避免和其他成員互相干擾而停止", true, true);
            return;
        }

        Service.Log.Information($"[FreeCompanyChest] 重新計算 {page} 的計畫（第 {consecutiveReplans} 次）：{reason}");
        if (!BuildPlan(out var failure)) {
            Stop(failure, true, true);
            return;
        }

        lastDone = null;
        phase = Phase.Settling;
        nextAt = now + StepDelayMs;
        status = $"整理中：重新計算後預計 {plan.Count} 步（已移動 {moves} 次）";
    }

    // 先在模擬對照表上跑和物品欄相同的排序演算法得到目標順序，再依「內容」逐格模擬互換產生步驟：
    // 第 i 格已是同一種道具（同 ID、同 HQ 等旗標）就不動，免得同款互換變成遊戲的合併堆疊。
    private bool BuildPlan(out string failure) {
        plan.Clear();
        stepIndex = 0;
        failure = string.Empty;
        if (grid?.VirtualOrder is not { } order) {
            failure = "這一頁的格子設定沒有載入";
            return false;
        }

        var size = InventoryController.GetContainerSize(page);
        if (size != order.Length || size != grid.Inventory.Count) {
            failure = $"這一頁的格數（{size}）和設定（{order.Length}）不同";
            return false;
        }

        var original = new Snapshot[size];
        for (var index = 0; index < size; index++) original[index] = Read(index);

        var targetOrder = new int[size];
        try {
            InventorySorter.SortVirtual(page, grid);
            Array.Copy(order, targetOrder, size);
        }
        finally {
            grid.ResetVirtualOrder();
        }

        if (BuildSteps(original, targetOrder, plan)) return true;

        failure = "計畫無法對上目前的內容";
        plan.Clear();
        return false;
    }

    /// <summary>targetOrder[i]＝最後該放到第 i 格的道具目前所在的格；產生依序執行的互換步驟。targetOrder 不是排列時回 false。</summary>
    internal static bool BuildSteps(Snapshot[] original, int[] targetOrder, List<Step> steps) {
        var current = (Snapshot[]) original.Clone();
        for (var index = 0; index < current.Length; index++) {
            if ((uint) targetOrder[index] >= (uint) original.Length) return false;

            var wanted = original[targetOrder[index]];
            if (current[index].SameKind(wanted)) continue;

            var source = FindSource(current, index, wanted);
            if (source < 0) return false;

            steps.Add(new Step(source, index, current[source], current[index]));
            (current[index], current[source]) = (current[source], current[index]);
        }

        return true;
    }

    private static int FindSource(Snapshot[] current, int start, Snapshot wanted) {
        var sameKind = -1;
        for (var index = start + 1; index < current.Length; index++) {
            if (current[index] == wanted) return index;
            if (sameKind < 0 && current[index].SameKind(wanted)) sameKind = index;
        }

        return sameKind;
    }

    private Snapshot Read(int slot) {
        var item = InventoryController.GetContainerSlot(page, slot);
        if (item == null || item->ItemId == 0) return default;

        return new Snapshot(item->ItemId, item->Quantity, (byte) item->Flags);
    }

    private bool CanStart(InventoryType type, out string reason) {
        reason = string.Empty;
        if (!Service.ClientState.IsLoggedIn) {
            reason = "尚未登入";
            return false;
        }

        if (resolveAttempted && moveItemInChest == 0) {
            reason = $"找不到儲物櫃的搬移函式（{resolveFailure}）";
            return false;
        }

        if (!TryReadChestView(out var shownPage, out var crystalShown) || GetChestAgent() == null) {
            reason = "請先打開公會儲物櫃";
            return false;
        }

        if (crystalShown || (shownPage >= 0 && shownPage != PageIndex(type))) {
            reason = crystalShown ? $"儲物櫃目前在水晶頁，請切到{PageLabel(type)}再開始" : $"儲物櫃目前顯示第 {shownPage + 1} 頁，請切到{PageLabel(type)}再開始";
            return false;
        }

        if (!InventoryController.IsContainerReady(type)) {
            reason = $"{PageLabel(type)}的內容還沒載入，請在儲物櫃點開這一頁";
            return false;
        }

        return true;
    }

    private bool TryResolveMoveFunction() {
        if (resolveAttempted) return moveItemInChest != 0;

        resolveAttempted = true;
        try {
            var hits = Service.SigScanner.ScanAllText(MoveItemInChestSignature);
            if (hits.Length == 1) {
                moveItemInChest = hits[0];
                Service.Log.Information($"[FreeCompanyChest] 儲物櫃搬移函式 RVA 0x{(long) (hits[0] - Service.SigScanner.Module.BaseAddress):X}");
            }
            else {
                resolveFailure = $"特徵碼命中 {hits.Length} 次，需要剛好 1 次";
                Service.Log.Warning($"[FreeCompanyChest] {resolveFailure}，公會儲物櫃整理停用。");
            }
        }
        catch (Exception e) {
            resolveFailure = "特徵碼掃描失敗";
            Service.Log.Warning(e, "[FreeCompanyChest] 特徵碼掃描失敗，公會儲物櫃整理停用。");
        }

        return moveItemInChest != 0;
    }

    private static AgentInterface* GetChestAgent() {
        var agentModule = AgentModule.Instance();
        if (agentModule == null) return null;

        var agent = agentModule->GetAgentByInternalId(AgentId.FreeCompanyChest);
        return agent == null || !agent->IsAgentActive() ? null : agent;
    }

    // 視窗的 AtkValues[1]≠0＝水晶頁、[2]＝目前道具頁索引（同 TCToolbox 轉移模組的讀法）；讀不到頁索引回 -1＝不知道。
    private static bool TryReadChestView(out int shownPage, out bool crystalShown) {
        shownPage = -1;
        crystalShown = false;

        var addon = Service.GameGui.GetAddonByName(ChestAddonName);
        if (!addon.IsVisible) return false;

        var unit = (AtkUnitBase*) addon.Address;
        if (!unit->IsReady) return false;

        if (unit->AtkValues != null && unit->AtkValuesCount > 2) {
            crystalShown = unit->AtkValues[1].UInt != 0;
            var index = (int) unit->AtkValues[2].UInt;
            if (index is >= 0 and < 5) shownPage = index;
        }

        return true;
    }

    private static int StepDelayMs => Math.Clamp(System.SystemConfig.FreeCompanyChestStepDelayMs, MinStepDelayMs, MaxStepDelayMs);

    private static int PageIndex(InventoryType type) => (int) (type - InventoryType.FreeCompanyPage1);

    private static string PageLabel(InventoryType type) => $"第 {PageIndex(type) + 1} 頁";

    public void DrawControls(InventoryGrid selectedGrid) {
        ImGui.TextColored(KnownColor.Gray.Vector(), "會影響其他成員，每步都等伺服器回應後才做下一步，所以會慢慢排。");

        var delay = Math.Clamp(System.SystemConfig.FreeCompanyChestStepDelayMs, MinStepDelayMs, MaxStepDelayMs);
        ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X * 0.6f);
        if (ImGui.SliderInt("每步間隔（毫秒）", ref delay, MinStepDelayMs, MaxStepDelayMs)) {
            System.SystemConfig.FreeCompanyChestStepDelayMs = delay;
            SortaKindaPlugin.SaveConfig();
        }

        if (running) {
            if (ImGui.Button("停止整理")) Stop("使用者手動停止", true);
            ImGui.SameLine();
            ImGui.TextUnformatted($"{PageLabel(page)}　{status}");
            return;
        }

        var ready = CanStart(selectedGrid.Type, out var reason);
        using (ImRaii.Disabled(!ready)) {
            if (ImGui.Button($"開始整理{PageLabel(selectedGrid.Type)}")) Start(selectedGrid);
        }

        if (!ready) {
            ImGui.SameLine();
            ImGui.TextColored(KnownColor.Orange.Vector(), reason);
        }

        if (status.Length != 0) ImGui.TextColored(KnownColor.Gray.Vector(), status);
    }
}
