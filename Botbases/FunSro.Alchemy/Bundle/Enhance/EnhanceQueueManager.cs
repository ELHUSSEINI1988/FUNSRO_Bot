using System;
using System.Collections.Generic;
using System.Linq;
using FunSro.Alchemy.Helper;
using FunSro.Alchemy.Views;
using FunSro.Core;
using FunSro.Core.Objects;
using Action = System.Action;

namespace FunSro.Alchemy.Bundle.Enhance;

/// <summary>
///     Runs a list of items through the enhancement bundle one after another.
/// </summary>
internal sealed class EnhanceQueueManager
{
    private readonly List<EnhanceQueueEntry> _entries = new();

    private EnhanceBundleConfig _template;
    private int _currentIndex = -1;

    /// <summary>
    ///     Raised whenever the queue contents or state change.
    /// </summary>
    public event Action Changed;

    public IReadOnlyList<EnhanceQueueEntry> Entries => _entries;

    public bool IsRunning { get; private set; }

    public int CurrentIndex => _currentIndex;

    public bool Add(InventoryItem item, byte targetLevel)
    {
        if (item == null || IsRunning || item.Slot < 13)
            return false;

        if (_entries.Any(entry => entry.Item == item))
            return false;

        _entries.Add(
            new EnhanceQueueEntry
            {
                Item = item,
                InventorySlot = item.Slot,
                ItemId = item.ItemId,
                TargetLevel = targetLevel,
            }
        );

        NotifyChanged();
        return true;
    }

    public bool RemoveAt(int index)
    {
        if (IsRunning || index < 0 || index >= _entries.Count)
            return false;

        _entries.RemoveAt(index);
        NotifyChanged();
        return true;
    }

    public bool Move(int index, int offset)
    {
        var target = index + offset;

        if (IsRunning || index < 0 || index >= _entries.Count || target < 0 || target >= _entries.Count)
            return false;

        var entry = _entries[index];
        _entries.RemoveAt(index);
        _entries.Insert(target, entry);

        NotifyChanged();
        return true;
    }

    public bool ChangeTarget(int index, byte targetLevel)
    {
        if (IsRunning || index < 0 || index >= _entries.Count)
            return false;

        _entries[index].TargetLevel = targetLevel;
        _entries[index].Status = EnhanceQueueStatus.Pending;
        _entries[index].Detail = string.Empty;

        NotifyChanged();
        return true;
    }

    public void Clear()
    {
        if (IsRunning)
            return;

        _entries.Clear();
        _currentIndex = -1;

        NotifyChanged();
    }

    public bool Start(EnhanceBundleConfig template)
    {
        if (template == null || _entries.Count == 0)
            return false;

        _template = template;
        _currentIndex = -1;
        IsRunning = true;

        foreach (var entry in _entries)
        {
            entry.Status = EnhanceQueueStatus.Pending;
            entry.Detail = string.Empty;
        }

        return ActivateNext();
    }

    public bool CompleteCurrent(InventoryItem item)
    {
        if (!IsRunning || _currentIndex < 0 || _currentIndex >= _entries.Count)
            return false;

        var entry = _entries[_currentIndex];
        entry.Item = item;
        entry.Status = EnhanceQueueStatus.Completed;
        entry.Detail = string.Format(Main.Localize("Queue.Status.CompletedAt", "Completed at +{0}"), item.OptLevel);

        Globals.View.AddLog(
            item.Record.GetRealName(false),
            string.Format(
                Main.Localize("Queue.Log.ItemCompleted", "Completed item {0}/{1} at +{2}."),
                _currentIndex + 1,
                _entries.Count,
                item.OptLevel
            )
        );

        return ActivateNext();
    }

    public void UpdateItem(InventoryItem oldItem, InventoryItem newItem)
    {
        if (newItem == null)
            return;

        var entry = _entries.FirstOrDefault(candidate => candidate.Item == oldItem);
        if (entry != null)
        {
            entry.Item = newItem;
            entry.InventorySlot = newItem.Slot;
            entry.ItemId = newItem.ItemId;
        }

        if (IsRunning && _currentIndex >= 0 && _currentIndex < _entries.Count)
        {
            _entries[_currentIndex].Item = newItem;

            if (Globals.Botbase.EnhanceBundleConfig != null)
                Globals.Botbase.EnhanceBundleConfig.Item = newItem;
        }

        NotifyChanged();
    }

    public void FailCurrent(string detail)
    {
        if (!IsRunning)
            return;

        if (_currentIndex >= 0 && _currentIndex < _entries.Count)
        {
            _entries[_currentIndex].Status = EnhanceQueueStatus.Error;
            _entries[_currentIndex].Detail = detail ?? string.Empty;
        }

        IsRunning = false;
        NotifyChanged();
    }

    public void StopManually()
    {
        if (!IsRunning)
            return;

        if (
            _currentIndex >= 0
            && _currentIndex < _entries.Count
            && _entries[_currentIndex].Status == EnhanceQueueStatus.Running
        )
        {
            _entries[_currentIndex].Status = EnhanceQueueStatus.Stopped;
            _entries[_currentIndex].Detail = Main.Localize("Queue.Status.Stopped", "Stopped");
        }

        IsRunning = false;
        NotifyChanged();
    }

    private bool ActivateNext()
    {
        while (true)
        {
            _currentIndex++;

            if (_currentIndex >= _entries.Count)
            {
                IsRunning = false;
                Globals.View.AddLog(
                    string.Empty,
                    Main.Localize("Queue.Log.AllCompleted", "The enhancement queue has completed.")
                );
                NotifyChanged();
                return false;
            }

            var entry = _entries[_currentIndex];
            var item = ResolveInventoryItem(entry);

            if (item == null)
            {
                entry.Status = EnhanceQueueStatus.Error;
                entry.Detail = Main.Localize("Queue.Status.Missing", "Item is no longer in the inventory");

                Log.Warn(
                    $"[Alchemy] Queue item {_currentIndex + 1}/{_entries.Count} is no longer in inventory "
                        + $"(slot={entry.InventorySlot}, itemId={entry.ItemId})."
                );

                IsRunning = false;
                NotifyChanged();
                return false;
            }

            entry.Item = item;
            entry.InventorySlot = item.Slot;
            entry.ItemId = item.ItemId;

            if (item.OptLevel >= entry.TargetLevel)
            {
                entry.Status = EnhanceQueueStatus.Completed;
                entry.Detail = string.Format(
                    Main.Localize("Queue.Status.AlreadyReached", "Already at +{0}"),
                    item.OptLevel
                );
                continue;
            }

            var preferredElixirId = _template.Elixirs?.FirstOrDefault()?.ItemId;
            var elixirs = GetElixirs(item, preferredElixirId);

            if (elixirs == null || !elixirs.Any() || elixirs.Sum(elixir => elixir.Amount) == 0)
            {
                entry.Status = EnhanceQueueStatus.Error;
                entry.Detail = Main.Localize("Queue.Status.NoElixir", "No matching elixir");

                IsRunning = false;
                NotifyChanged();
                return false;
            }

            Globals.Botbase.EnhanceBundleConfig = new EnhanceBundleConfig
            {
                Item = entry.Item,
                MaxOptLevel = entry.TargetLevel,
                StopIfLuckyPowderEmpty = _template.StopIfLuckyPowderEmpty,
                UseLuckyStones = _template.UseLuckyStones,
                UseImmortalStones = _template.UseImmortalStones,
                UseAstralStones = _template.UseAstralStones,
                UseSteadyStones = _template.UseSteadyStones,
                LuckyStoneFrom = _template.LuckyStoneFrom,
                ImmortalStoneFrom = _template.ImmortalStoneFrom,
                AstralStoneFrom = _template.AstralStoneFrom,
                SteadyStoneFrom = _template.SteadyStoneFrom,
                Elixirs = elixirs,
            };

            entry.Status = EnhanceQueueStatus.Running;
            entry.Detail = Main.Localize("Queue.Status.Running", "Enhancing");

            Globals.View.SelectQueueItem(entry.Item, entry.TargetLevel);
            Globals.View.AddLog(
                entry.Item.Record.GetRealName(false),
                string.Format(
                    Main.Localize("Queue.Log.StartingItem", "Enhancing item {0}/{1} to +{2}."),
                    _currentIndex + 1,
                    _entries.Count,
                    entry.TargetLevel
                )
            );

            NotifyChanged();
            return true;
        }
    }

    private static InventoryItem ResolveInventoryItem(EnhanceQueueEntry entry)
    {
        if (entry.Item != null && Game.Player.Inventory.Contains(entry.Item))
            return entry.Item;

        var itemAtSlot = Game.Player.Inventory.GetItemAt(entry.InventorySlot);

        return itemAtSlot != null && itemAtSlot.ItemId == entry.ItemId ? itemAtSlot : null;
    }

    private static IEnumerable<InventoryItem> GetElixirs(InventoryItem item, uint? preferredItemId)
    {
        var groups = AlchemyItemHelper
            .GetElixirItems(item.Record.Degree, AlchemyItemHelper.GetElixirType(item))
            .GroupBy(elixir => elixir.ItemId)
            .ToList();

        if (groups.Count == 0)
            return null;

        return groups.FirstOrDefault(group => preferredItemId.HasValue && group.Key == preferredItemId.Value)
            ?? groups.First();
    }

    private void NotifyChanged()
    {
        Changed?.Invoke();
    }
}
