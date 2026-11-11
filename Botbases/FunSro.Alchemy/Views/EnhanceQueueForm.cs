using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using FunSro.Alchemy.Bundle.Enhance;
using FunSro.Core;
using FunSro.Core.Objects;
using SDUI.Controls;
using Action = System.Action;
using Button = System.Windows.Forms.Button;
using ComboBox = System.Windows.Forms.ComboBox;
using ListView = System.Windows.Forms.ListView;

namespace FunSro.Alchemy.Views;

/// <summary>
///     Editor for the enhancement queue. The queue runs every listed item through the enhancer
///     until it reaches the configured target level.
/// </summary>
internal sealed class EnhanceQueueForm : UIWindowBase
{
    private readonly ListView _listQueue;
    private readonly ComboBox _comboItems;
    private readonly NumericUpDown _numTarget;
    private readonly Button _buttonAdd;
    private readonly Button _buttonRemove;
    private readonly Button _buttonUp;
    private readonly Button _buttonDown;
    private readonly Button _buttonApplyTarget;
    private readonly Button _buttonClear;
    private readonly Button _buttonStart;
    private readonly Button _buttonClose;

    public EnhanceQueueForm()
    {
        Text = L("Queue.Title", "Enhancement queue");
        ClientSize = new Size(740, 430);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;

        _comboItems = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Location = new Point(12, 12),
            Size = new Size(420, 23),
        };

        _numTarget = new NumericUpDown
        {
            Minimum = 1,
            Maximum = 255,
            Value = Globals.Botbase?.EnhanceBundleConfig?.MaxOptLevel ?? 5,
            Location = new Point(438, 12),
            Size = new Size(66, 23),
        };

        _buttonAdd = CreateButton(L("Queue.Add", "Add"), 510, 11);
        _buttonAdd.Click += (_, _) => AddSelectedItem();

        _listQueue = new ListView
        {
            Location = new Point(12, 44),
            Size = new Size(566, 340),
            View = View.Details,
            FullRowSelect = true,
            MultiSelect = false,
            HideSelection = false,
        };
        _listQueue.Columns.Add("#", 34);
        _listQueue.Columns.Add(L("Queue.Column.Item", "Item"), 240);
        _listQueue.Columns.Add(L("Queue.Column.Current", "Current"), 62);
        _listQueue.Columns.Add(L("Queue.Column.Target", "Target"), 62);
        _listQueue.Columns.Add(L("Queue.Column.Status", "Status"), 80);
        _listQueue.Columns.Add(L("Queue.Column.Detail", "Detail"), 180);
        _listQueue.SelectedIndexChanged += (_, _) => UpdateButtons();

        _buttonRemove = CreateButton(L("Queue.Remove", "Remove"), 586, 44);
        _buttonRemove.Click += (_, _) => RemoveSelected();

        _buttonUp = CreateButton(L("Queue.Up", "Up"), 586, 76);
        _buttonUp.Click += (_, _) => MoveSelected(-1);

        _buttonDown = CreateButton(L("Queue.Down", "Down"), 586, 108);
        _buttonDown.Click += (_, _) => MoveSelected(1);

        _buttonApplyTarget = CreateButton(L("Queue.ApplyTarget", "Apply target"), 586, 140, 142);
        _buttonApplyTarget.Click += (_, _) => ApplyTarget();

        _buttonClear = CreateButton(L("Queue.Clear", "Clear"), 586, 172);

        _buttonStart = CreateButton(L("Queue.Start", "Start"), 586, 224);
        _buttonStart.Click += (_, _) => StartQueue();

        _buttonClose = CreateButton(L("Queue.Close", "Close"), 586, 356);
        _buttonClose.Click += (_, _) => Close();

        _buttonStart.Text = L("Queue.Start", "Start");
        _buttonClear.Click += (_, _) => Globals.Botbase.EnhanceQueue.Clear();

        Controls.AddRange(
            new Control[]
            {
                _comboItems,
                _numTarget,
                _buttonAdd,
                _listQueue,
                _buttonRemove,
                _buttonUp,
                _buttonDown,
                _buttonApplyTarget,
                _buttonClear,
                _buttonStart,
                _buttonClose,
            }
        );

        AcceptButton = _buttonClose;

        PopulateInventoryItems();
        RefreshList();

        if (Globals.Botbase?.EnhanceQueue != null)
            Globals.Botbase.EnhanceQueue.Changed += OnQueueChanged;

        FormClosed += (_, _) =>
        {
            if (Globals.Botbase?.EnhanceQueue != null)
                Globals.Botbase.EnhanceQueue.Changed -= OnQueueChanged;
        };
    }

    private static string L(string key, string fallback)
    {
        return Main.Localize(key, fallback);
    }

    private static Button CreateButton(string text, int x, int y, int width = 142)
    {
        return new Button
        {
            Text = text,
            Location = new Point(x, y),
            Size = new Size(width, 26),
        };
    }

    private void PopulateInventoryItems()
    {
        _comboItems.Items.Clear();

        if (Game.Player?.Inventory == null)
            return;

        foreach (var item in Game.Player.Inventory.GetNormalPartItems().OrderBy(item => item.Slot))
        {
            if (item?.Record == null || item.Slot < 13)
                continue;

            _comboItems.Items.Add(
                new ItemChoice(
                    item,
                    $"[{item.Slot}] {item.Record.GetRealName(false)} (+{item.OptLevel}) x{item.Amount}"
                )
            );
        }

        if (_comboItems.Items.Count > 0)
            _comboItems.SelectedIndex = 0;
    }

    private void AddSelectedItem()
    {
        if (_comboItems.SelectedItem is not ItemChoice choice)
            return;

        Globals.Botbase.EnhanceQueue.Add(choice.Item, (byte)_numTarget.Value);
    }

    private void RemoveSelected()
    {
        var index = SelectedIndex();
        if (index >= 0)
            Globals.Botbase.EnhanceQueue.RemoveAt(index);
    }

    private void MoveSelected(int offset)
    {
        var index = SelectedIndex();
        if (index >= 0)
            Globals.Botbase.EnhanceQueue.Move(index, offset);
    }

    private void ApplyTarget()
    {
        var index = SelectedIndex();
        if (index >= 0)
            Globals.Botbase.EnhanceQueue.ChangeTarget(index, (byte)_numTarget.Value);
    }

    private void StartQueue()
    {
        var queue = Globals.Botbase.EnhanceQueue;
        if (queue.IsRunning)
        {
            queue.StopManually();
            return;
        }

        var template = Globals.Botbase.EnhanceBundleConfig ?? new EnhanceBundleConfig
        {
            MaxOptLevel = (byte)_numTarget.Value,
        };

        if (!queue.Start(template))
            Log.Warn(L("Queue.Log.CannotStart", "[Alchemy] The enhancement queue could not be started."));
    }

    private int SelectedIndex()
    {
        return _listQueue.SelectedIndices.Count > 0 ? _listQueue.SelectedIndices[0] : -1;
    }

    private void OnQueueChanged()
    {
        if (InvokeRequired)
        {
            BeginInvoke(new Action(RefreshList));
            return;
        }

        RefreshList();
    }

    private void RefreshList()
    {
        var queue = Globals.Botbase?.EnhanceQueue;
        if (queue == null)
            return;

        _listQueue.BeginUpdate();
        _listQueue.Items.Clear();

        for (var i = 0; i < queue.Entries.Count; i++)
        {
            var entry = queue.Entries[i];
            var row = new ListViewItem((i + 1).ToString());
            row.SubItems.Add(entry.Item?.Record?.GetRealName(false) ?? "<missing>");
            row.SubItems.Add(entry.Item == null ? "-" : $"+{entry.Item.OptLevel}");
            row.SubItems.Add($"+{entry.TargetLevel}");
            row.SubItems.Add(entry.Status.ToString());
            row.SubItems.Add(entry.Detail);
            row.Tag = entry;

            if (entry.Status == EnhanceQueueStatus.Error)
                row.ForeColor = Color.Firebrick;
            else if (entry.Status == EnhanceQueueStatus.Completed)
                row.ForeColor = Color.ForestGreen;
            else if (entry.Status == EnhanceQueueStatus.Running)
                row.ForeColor = Color.SteelBlue;

            _listQueue.Items.Add(row);
        }

        _listQueue.EndUpdate();
        _buttonStart.Text = queue.IsRunning ? L("Queue.Stop", "Stop") : L("Queue.Start", "Start");

        UpdateButtons();
    }

    private void UpdateButtons()
    {
        var queue = Globals.Botbase?.EnhanceQueue;
        if (queue == null)
            return;

        var busy = queue.IsRunning || Kernel.Bot.Running;
        var hasSelection = _listQueue.SelectedIndices.Count > 0;

        _comboItems.Enabled = !busy;
        _numTarget.Enabled = !busy;
        _buttonAdd.Enabled = !busy && _comboItems.Items.Count > 0;
        _buttonRemove.Enabled = !busy && hasSelection;
        _buttonUp.Enabled = !busy && hasSelection;
        _buttonDown.Enabled = !busy && hasSelection;
        _buttonApplyTarget.Enabled = !busy && hasSelection;
        _buttonClear.Enabled = !busy && queue.Entries.Count > 0;
        _buttonStart.Enabled = queue.IsRunning || queue.Entries.Count > 0;
    }

    private sealed record ItemChoice(InventoryItem Item, string Display)
    {
        public override string ToString()
        {
            return Display;
        }
    }
}
