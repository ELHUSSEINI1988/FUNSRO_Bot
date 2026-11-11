using System;
using System.ComponentModel;
using System.Drawing;
using FunSro.Core.Components;
using System.Linq;
using System.Timers;
using System.Windows.Forms;
using FunSro.Core;
using FunSro.Statistics.Stats;
using FunSro.Statistics.Stats.Calculators;
using SDUI.Controls;
using CheckBox = SDUI.Controls.CheckBox;

namespace FunSro.Statistics.Views;

[ToolboxItem(false)]
public partial class Main : DoubleBufferedControl
{
    /// <summary>
    ///     The initial reset
    /// </summary>
    private bool _initialReset = true;

    /// <summary>
    ///     Initializes a new instance of the <see cref="Main" /> class.
    /// </summary>
    public Main()
    {
        InitializeComponent();
        lvStatistics.SizeChanged += (_, _) => ResizeColumns();
    }

    // Refresh dynamic text without replacing controls, changing checks or resetting counters.
    public void RefreshLocalization()
    {
        foreach (var calculator in CalculatorRegistry.Calculators)
        {
            var check = panelLiveFilters.Controls[calculator.Name] ?? panelStaticFilters.Controls[calculator.Name];
            if (check == null) continue;
            check.Text = calculator.Label;
            check.AccessibleName = calculator.Label;
            check.RightToLeft = RightToLeft; // SDUI keeps geometry stable; text follows selected language.
        }
        panelLiveFilters.Text = LanguageManager.GetLangBySpecificKey("FunSro.Statistics", "Tracking.Rates", "Rates");
        panelStaticFilters.Text = LanguageManager.GetLangBySpecificKey("FunSro.Statistics", "Tracking.Totals", "Tracking");
        splitContainer1.Panel1.AutoScroll = true;
        int line = Math.Max(30, (int)Math.Ceiling(Font.Height * 1.8));
        foreach (var check in panelLiveFilters.Controls.OfType<CheckBox>().Concat(panelStaticFilters.Controls.OfType<CheckBox>()))
            check.Height = line;
        panelLiveFilters.Height = panelLiveFilters.Controls.Count * line + 36;
        panelStaticFilters.Height = panelStaticFilters.Controls.Count * line + 36;
        foreach (ListViewItem item in lvStatistics.Items)
            if (item.Tag is IStatisticCalculator calculator) item.Text = calculator.Label;
        if (lvStatistics.Columns.Count == 2)
        {
            lvStatistics.Columns[0].Text = LanguageManager.GetLangBySpecificKey("FunSro.Statistics", "Columns.Name", "Name");
            lvStatistics.Columns[1].Text = LanguageManager.GetLangBySpecificKey("FunSro.Statistics", "Columns.Value", "Value");
            ResizeColumns();
        }
        foreach (ListViewGroup group in lvStatistics.Groups)
            group.Header = LanguageManager.GetLangBySpecificKey("FunSro.Statistics", "Groups." + group.Name, group.Name);
        resetToolStripMenuItem.Text = LanguageManager.GetLangBySpecificKey("FunSro.Statistics", "Reset", "Reset");
    }

    private void ResizeColumns()
    {
        if (lvStatistics.Columns.Count < 2) return;
        int longest = CalculatorRegistry.Calculators?.Max(c => TextRenderer.MeasureText(c.Label, lvStatistics.Font).Width) ?? 200;
        int nameWidth = Math.Max(longest + 24, Math.Max(230, lvStatistics.ClientSize.Width - 145));
        if (lvStatistics.Columns[0].Width != nameWidth) lvStatistics.Columns[0].Width = nameWidth;
        if (lvStatistics.Columns[1].Width != 125) lvStatistics.Columns[1].Width = 125;
    }

    /// <summary>
    ///     Loads the settings.
    /// </summary>
    private void LoadSettings()
    {
        foreach (var check in panelLiveFilters.Controls.OfType<CheckBox>())
            check.Checked = PlayerConfig.Get($"FunSro.Statistics.{check.Name}", true);
        foreach (var check in panelStaticFilters.Controls.OfType<CheckBox>())
            check.Checked = PlayerConfig.Get($"FunSro.Statistics.{check.Name}", true);
    }

    /// <summary>
    ///     Saves the settings.
    /// </summary>
    private void SaveSettings()
    {
        if (_initialReset)
            return;

        foreach (CheckBox check in panelLiveFilters.Controls)
            PlayerConfig.Set($"FunSro.Statistics.{check.Name}", check.Checked);
        foreach (CheckBox check in panelStaticFilters.Controls)
            PlayerConfig.Set($"FunSro.Statistics.{check.Name}", check.Checked);
    }

    /// <summary>
    ///     Populates the filter list.
    /// </summary>
    private void PopulateFilterList()
    {
        var calculators = CalculatorRegistry.Calculators.ToList();
        calculators.Reverse();

        Invoke(() =>
        {
            foreach (var calculator in calculators)
            {
                var checkBox = new CheckBox
                {
                    Dock = DockStyle.Top,
                    AutoSize = false,
                    Height = 30,
                    TextAlign = ContentAlignment.MiddleLeft,
                    Text = calculator.Label,
                    Name = calculator.Name,
                };

                checkBox.CheckedChanged += Filter_CheckedChanged;

                if (calculator.UpdateType == UpdateType.Live)
                    panelLiveFilters.Controls.Add(checkBox);
                else
                    panelStaticFilters.Controls.Add(checkBox);
            }
        });
    }

    /// <summary>
    ///     Populates the statistics list.
    /// </summary>
    private void PopulateStatisticsList()
    {
        lvStatistics.BeginUpdate();
        lvStatistics.Items.Clear();

        foreach (var calculator in CalculatorRegistry.Calculators)
        {
            if (!StatatisticActive(calculator.Name))
                continue;

            var lvItem = new ListViewItem(calculator.Label) { Tag = calculator };
            lvItem.SubItems.Add("0");

            switch (calculator.Group)
            {
                case StatisticsGroup.Player:
                    lvItem.Group = lvStatistics.Groups["grpPlayer"];
                    break;

                case StatisticsGroup.Loot:
                    lvItem.Group = lvStatistics.Groups["grpLoot"];
                    break;

                case StatisticsGroup.Enemy:
                    lvItem.Group = lvStatistics.Groups["grpEnemy"];
                    break;
                case StatisticsGroup.Bot:
                    lvItem.Group = lvStatistics.Groups["grpBot"];
                    break;
            }

            lvStatistics.Items.Add(lvItem);
        }

        lvStatistics.EndUpdate();
    }

    /// <summary>
    ///     Updates the statistics.
    /// </summary>
    private void UpdateStatistics()
    {
        foreach (ListViewItem item in lvStatistics.Items)
        {
            var calculator = (IStatisticCalculator)item?.Tag;

            if (calculator != null)
            {
                var value = CalculatorRegistry.GetCachedValue(calculator) ?? 0;
                item.SubItems[1].Text = string.Format(calculator.ValueFormat, value);
            }
        }
    }

    /// <summary>
    ///     Returns a value indicating if a specified statistic is active.
    /// </summary>
    /// <param name="name">The name.</param>
    /// <returns></returns>
    private bool StatatisticActive(string name)
    {
        return panelLiveFilters.Controls.ContainsKey(name)
            ? ((CheckBox)panelLiveFilters.Controls[name]).Checked
            : ((CheckBox)panelStaticFilters.Controls[name]).Checked;
    }

    /// <summary>
    ///     Handles the CheckedChanged event of the Filter control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="System.EventArgs" /> instance containing the event data.</param>
    /// <exception cref="System.NotImplementedException"></exception>
    private void Filter_CheckedChanged(object sender, EventArgs e)
    {
        SaveSettings();
        PopulateStatisticsList();
        UpdateStatistics();
    }

    /// <summary>
    ///     Handles the Elapsed event of the RefreshTimer control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="ElapsedEventArgs" /> instance containing the event data.</param>
    /// <exception cref="System.NotImplementedException"></exception>
    private void RefreshTimer_Elapsed(object sender, EventArgs e)
    {
        try
        {
            btnReset.Enabled = !Kernel.Bot.Running;
            UpdateStatistics();
        }
        catch { }
    }

    /// <summary>
    ///     Handles the Click event of the btnReset control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void btnReset_Click(object sender, EventArgs e)
    {
        if (Kernel.Bot.Running)
        {
            Game.ShowNotification(LanguageManager.GetLangBySpecificKey("FunSro.Statistics", "StopBeforeReset", "Stop Training before resetting statistics."));
            return;
        }

        CalculatorRegistry.ResetSession();
        CalculatorRegistry.RefreshCachedValues();
        UpdateStatistics();
    }

    private void resetToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (Kernel.Bot.Running)
        {
            Game.ShowNotification(LanguageManager.GetLangBySpecificKey("FunSro.Statistics", "StopBeforeReset", "Stop Training before resetting statistics."));
            return;
        }

        foreach (ListViewItem lvItem in lvStatistics.SelectedItems)
            if (lvItem.Tag is IStatisticCalculator calculator)
                CalculatorRegistry.ResetCalculator(calculator);

        UpdateStatistics();
    }

    /// <summary>
    ///     Occurs before Main form is displayed.
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void Main_Load(object sender, EventArgs e)
    {
        //Don't reset after teleportation or something equal
        if (!_initialReset)
            return;

        PopulateFilterList();

        LoadSettings();

        PopulateStatisticsList();
        UpdateStatistics();
        btnReset.Enabled = !Kernel.Bot.Running;
        _initialReset = false;
        RefreshLocalization();
    }
}
