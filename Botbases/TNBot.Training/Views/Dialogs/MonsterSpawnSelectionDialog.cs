using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace TNBot.Training.Views.Dialogs;

/// <summary>
///     Lets the user pick a training area by monster name from the spawn catalog.
/// </summary>
internal sealed class MonsterSpawnSelectionDialog : Form
{
    private readonly TextBox _search = new();
    private readonly ListBox _results = new();
    private readonly List<MonsterSpawnEntry> _entries;

    public MonsterSpawnSelectionDialog()
    {
        _entries = MonsterSpawnCatalog.Load();

        Text = "Chọn bãi theo tên quái";
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        ClientSize = new Size(560, 390);
        Font = new Font("Segoe UI", 9f);

        var description = new Label
        {
            AutoSize = false,
            Text = "Tìm theo tên hiển thị hoặc CodeName; mỗi dòng là một cụm spawn.",
            Location = new Point(12, 12),
            Size = new Size(536, 22),
        };

        _search.Location = new Point(12, 38);
        _search.Size = new Size(536, 23);
        _search.PlaceholderText = "Nhập tên quái...";
        _search.TextChanged += (_, _) => RefreshResults();

        _results.Location = new Point(12, 69);
        _results.Size = new Size(536, 270);
        _results.DoubleClick += (_, _) => AcceptSelection();

        var selectButton = new Button
        {
            Text = "Chọn bãi",
            Location = new Point(373, 351),
            Size = new Size(84, 27),
        };
        selectButton.Click += (_, _) => AcceptSelection();

        var cancelButton = new Button
        {
            Text = "Hủy",
            DialogResult = DialogResult.Cancel,
            Location = new Point(464, 351),
            Size = new Size(84, 27),
        };

        Controls.AddRange(new Control[] { description, _search, _results, selectButton, cancelButton });
        AcceptButton = selectButton;
        CancelButton = cancelButton;

        RefreshResults();
    }

    public MonsterSpawnEntry SelectedSpawn => _results.SelectedItem as MonsterSpawnEntry;

    private void RefreshResults()
    {
        var filter = _search.Text.Trim();

        var matching = string.IsNullOrEmpty(filter)
            ? _entries
            : _entries
                .Where(entry =>
                    entry.DisplayName.Contains(filter, StringComparison.OrdinalIgnoreCase)
                    || entry.CodeName.Contains(filter, StringComparison.OrdinalIgnoreCase)
                )
                .ToList();

        _results.BeginUpdate();
        _results.Items.Clear();
        _results.Items.AddRange(matching.Cast<object>().ToArray());
        _results.EndUpdate();

        if (_results.Items.Count > 0)
            _results.SelectedIndex = 0;
    }

    private void AcceptSelection()
    {
        if (SelectedSpawn == null)
        {
            MessageBox.Show(
                this,
                _entries.Count == 0
                    ? "Chưa có dữ liệu spawn. Hãy xuất file monster-spawns.tsv từ DB game."
                    : "Hãy chọn một cụm spawn.",
                "Auto route",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information
            );
            return;
        }

        DialogResult = DialogResult.OK;
    }
}
