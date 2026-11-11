using System;
using System.Linq;
using System.Windows.Forms;
using FunSro.Core;
using FunSro.Core.Objects;
using SDUI.Controls;

namespace FunSro.Training.Views.Dialogs;

public partial class TrainingAreasDialog : UIWindowBase
{
    private const string DIALOG_AREA_NAME = "Enter area name";
    private const string DIALOG_AREA_DESC = "Example: For my custom party at jangan";

    public TrainingAreasDialog()
    {
        InitializeComponent();
    }

    private void buttonAccept_Click(object sender, EventArgs e)
    {
        if (listView.SelectedIndices.Count <= 0)
        {
            MessageBox.Show("Please select a training area!", "Warning", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            DialogResult = DialogResult.Retry;
            return;
        }

        var selectedItem = listView.SelectedItems[0];
        PlayerConfig.Set("FunSro.Training.Index", selectedItem.Index);

        if (selectedItem.Tag is not Area trainingArea)
        {
            DialogResult = DialogResult.Retry;
            return;
        }

        PlayerConfig.Set("FunSro.Area.Region", trainingArea.Position.Region);
        PlayerConfig.Set("FunSro.Area.X", trainingArea.Position.XOffset);
        PlayerConfig.Set("FunSro.Area.Y", trainingArea.Position.YOffset);
        PlayerConfig.Set("FunSro.Area.Z", trainingArea.Position.ZOffset);
        PlayerConfig.Set("FunSro.Area.Radius", trainingArea.Radius);
    }

    private void TrainingAreas_Load(object sender, EventArgs e)
    {
        var selectedIndex = PlayerConfig.Get("FunSro.Training.Index", 0);

        listView.BeginUpdate();
        listView.Items.Clear();

        var areas = PlayerConfig.GetArray<string>("FunSro.Training.Areas");
        foreach (var area in areas)
        {
            var split = area.Split("|", StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (split.Length <= 0)
                continue;

            if (!Area.TryParse(split, out var trainingArea))
                continue;

            var regionName = Game.ReferenceManager.GetTranslation(trainingArea.Position.Region.ToString());

            var listViewItem = listView.Items.Add(new ListViewItem { Tag = trainingArea });
            listViewItem.Text = (listViewItem.Index + 1).ToString();

            listViewItem.SubItems.AddRange(
                new[]
                {
                    trainingArea.Name,
                    regionName,
                    trainingArea.Position.X.ToString("0.0"),
                    trainingArea.Position.Y.ToString("0.0"),
                    trainingArea.Radius.ToString(),
                    listViewItem.Index == selectedIndex ? "Yes" : "No",
                }
            );

            if (listViewItem.Index == selectedIndex)
                listView.SetItemState(listViewItem.Index, 2, 2);
        }

        listView.EndUpdate();
    }

    private void TrainingAreas_FormClosing(object sender, FormClosingEventArgs e)
    {
        if (DialogResult == DialogResult.Retry)
            e.Cancel = true;
    }

    private void createToolStripMenuItem_Click(object sender, EventArgs e)
    {
        var dialog = new CreateTrainingAreaDialog();

        if (dialog.ShowDialog() == DialogResult.OK)
        {
            var position = Game.Player.Position;

            var trainingArea = new Area
            {
                Name = dialog.TrainingName.Text,
                Position = position,
                Radius = (int)dialog.Radius.Value,
            };

            var regionName = Game.ReferenceManager.GetTranslation(trainingArea.Position.Region.ToString());

            var listViewItem = listView.Items.Add(new ListViewItem { Tag = trainingArea });
            listViewItem.Text = (listViewItem.Index + 1).ToString();
            listViewItem.SubItems.AddRange(
                new[]
                {
                    trainingArea.Name,
                    regionName,
                    trainingArea.Position.X.ToString("0.0"),
                    trainingArea.Position.Y.ToString("0.0"),
                    trainingArea.Radius.ToString(),
                    "No",
                }
            );

            var areas = PlayerConfig.GetArray<string>("FunSro.Training.Areas").ToList();
            areas.Add(
                $"{trainingArea.Name}|{trainingArea.Position.Region:0.0}|{trainingArea.Position.XOffset:0.0}|{trainingArea.Position.YOffset:0.0}|{trainingArea.Position.ZOffset:0.0}|{trainingArea.Radius}"
            );
            PlayerConfig.SetArray("FunSro.Training.Areas", areas);
        }
    }

    private void removeSelectedAreaToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (listView.SelectedItems.Count <= 0)
            return;

        var selectedIndex = listView.SelectedIndices[0];
        var areas = PlayerConfig.GetArray<string>("FunSro.Training.Areas").ToList();
        areas.RemoveAt(selectedIndex);

        listView.Items.RemoveAt(selectedIndex);

        PlayerConfig.SetArray("FunSro.Training.Areas", areas.ToArray());
    }
}
