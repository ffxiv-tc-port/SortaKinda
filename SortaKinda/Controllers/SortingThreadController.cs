using System;
using System.Collections.Generic;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using SortaKinda.Classes;

namespace SortaKinda.Controllers;

public unsafe class SortingThreadController : IDisposable {
    private readonly List<SortingRequest> pendingRequests = [];
    private bool disposed;

    public bool HasPendingRequests => pendingRequests.Count != 0;

    public void Dispose() {
        disposed = true;
        pendingRequests.Clear();
    }

    // 換角色時丟掉上一個角色排入、還沒執行的請求（格子物件屬於上一個角色）。
    public void ClearPending() => pendingRequests.Clear();

    public void AddSortingTask(InventoryType type, params InventoryGrid[] grids) {
        if (disposed) return;

        // InventoryChanged may fire several times for one operation. Only the latest
        // request for a sorter is needed before the next framework update.
        pendingRequests.RemoveAll(request => request.Type == type);
        pendingRequests.Add(new SortingRequest(type, grids));
    }

    public void Update() {
        if (disposed || pendingRequests.Count == 0) return;

        var requests = pendingRequests.ToArray();
        pendingRequests.Clear();
        Service.Log.Verbose($"Running {requests.Length} pending sorting requests on the framework thread.");

        // Native inventory state is owned by the game/framework thread. Running sorts
        // concurrently can race both the game and other armoury sorting requests.
        var anyChanged = false;
        foreach (var request in requests) {
            anyChanged |= InventorySorter.SortInventory(request.Type, request.Grids);
        }

        // 條目表沒變就不要讓遊戲把 ITEMODR 排進存檔。
        if (!anyChanged) {
            Service.Log.Verbose("Sorting changed nothing, ItemODR not marked.");
            return;
        }

        Service.Framework.RunOnTick(() => {
            var itemOrderModule = ItemOrderModule.Instance();
            if (disposed || itemOrderModule == null) return;

            Service.Log.Debug("Marked ItemODR as changed.");
            itemOrderModule->UserFileEvent.HasChanges = true;
        }, delayTicks: 5);
    }

    private sealed record SortingRequest(InventoryType Type, InventoryGrid[] Grids);
}
