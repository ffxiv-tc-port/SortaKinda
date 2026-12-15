using System;
using System.Collections.Generic;
using System.Diagnostics;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using SortaKinda.Classes;

namespace SortaKinda.Controllers;

public unsafe class SortingThreadController : IDisposable {
    private readonly List<SortingRequest> pendingRequests = [];

    // 登入排序：每幀只跑最前面一筆（13 個排序器擠在登入那一幀會卡）；只存受管理的格子物件，條目指標每次重取。
    private readonly List<SortingRequest> loginRequests = [];
    private bool loginActive;
    private int loginRan;
    private int loginFrames;
    private int loginSuperseded;
    private double loginMaxFrameMs;
    private long loginStartTimestamp;

    private bool disposed;

    public bool HasPendingRequests => pendingRequests.Count != 0;

    public void Dispose() {
        disposed = true;
        pendingRequests.Clear();
        loginRequests.Clear();
    }

    // 換角色時丟掉上一個角色排入、還沒執行的請求（格子物件屬於上一個角色）；登入排序沒跑完的也一起丟。
    public void ClearPending() {
        pendingRequests.Clear();

        if (loginActive) {
            Service.Log.Information($"登入排序未跑完就清除：已跑 {loginRan} 個、剩 {loginRequests.Count} 個排序器。");
            loginRequests.Clear();
            loginActive = false;
        }
    }

    public void AddSortingTask(InventoryType type, params InventoryGrid[] grids) {
        if (disposed) return;

        // InventoryChanged may fire several times for one operation. Only the latest
        // request for a sorter is needed before the next framework update.
        pendingRequests.RemoveAll(request => request.Type == type);
        pendingRequests.Add(new SortingRequest(type, grids));

        // 較新的請求取代還沒輪到的登入排序，同一個排序器不跑兩次。
        loginSuperseded += loginRequests.RemoveAll(request => request.Type == type);
    }

    /// <summary>把剛排入的請求改成登入排序，之後每次 <see cref="Update"/> 跑一筆，順序不變。</summary>
    public void DeferPendingToLoginQueue() {
        if (disposed || pendingRequests.Count == 0) return;

        loginRequests.Clear();
        loginRequests.AddRange(pendingRequests);
        pendingRequests.Clear();

        loginActive = true;
        loginRan = 0;
        loginFrames = 0;
        loginSuperseded = 0;
        loginMaxFrameMs = 0;
        loginStartTimestamp = Stopwatch.GetTimestamp();
    }

    public void Update() {
        if (disposed) return;

        var anyChanged = RunPendingRequests();
        anyChanged |= RunNextLoginRequest();

        // 條目表沒變就不要讓遊戲把 ITEMODR 排進存檔。
        if (!anyChanged) return;

        Service.Framework.RunOnTick(() => {
            var itemOrderModule = ItemOrderModule.Instance();
            if (disposed || itemOrderModule == null) return;

            Service.Log.Debug("Marked ItemODR as changed.");
            itemOrderModule->UserFileEvent.HasChanges = true;
        }, delayTicks: 5);
    }

    private bool RunPendingRequests() {
        if (pendingRequests.Count == 0) return false;

        var requests = pendingRequests.ToArray();
        pendingRequests.Clear();
        Service.Log.Verbose($"Running {requests.Length} pending sorting requests on the framework thread.");

        // Native inventory state is owned by the game/framework thread. Running sorts
        // concurrently can race both the game and other armoury sorting requests.
        var anyChanged = false;
        foreach (var request in requests) {
            anyChanged |= InventorySorter.SortInventory(request.Type, request.Grids);
        }

        if (!anyChanged) Service.Log.Verbose("Sorting changed nothing, ItemODR not marked.");
        return anyChanged;
    }

    // 佇列也可能被 AddSortingTask 取代到空，所以完成與否看 loginActive，不看有沒有跑到最後一筆。
    private bool RunNextLoginRequest() {
        if (!loginActive) return false;

        loginFrames++;
        var changed = false;
        if (loginRequests.Count != 0) {
            var request = loginRequests[0];
            loginRequests.RemoveAt(0);

            var frameStart = Stopwatch.GetTimestamp();
            changed = InventorySorter.SortInventory(request.Type, request.Grids);
            loginMaxFrameMs = Math.Max(loginMaxFrameMs, Stopwatch.GetElapsedTime(frameStart).TotalMilliseconds);
            loginRan++;
        }

        if (loginRequests.Count == 0) {
            loginActive = false;
            var superseded = loginSuperseded == 0 ? string.Empty : $"（另 {loginSuperseded} 個被較新的排序請求取代）";
            Service.Log.Information($"登入排序完成：{loginRan} 個排序器、跨 {loginFrames} 幀{superseded}，單個排序器最久 {loginMaxFrameMs:F1} ms，自登入起 {Stopwatch.GetElapsedTime(loginStartTimestamp).TotalMilliseconds:F0} ms。");
        }

        return changed;
    }

    private sealed record SortingRequest(InventoryType Type, InventoryGrid[] Grids);
}
