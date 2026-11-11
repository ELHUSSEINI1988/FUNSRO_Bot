using System;
using System.Drawing;
using System.Windows.Forms;
using FunSro.Core;
using FunSro.Core.Components;
using FunSro.General.Components;

namespace FunSro.General.Views;

internal partial class Main
{
    private Button _recoveryButton;
    private static string RecoveryText(string key) => LanguageManager.GetLangBySpecificKey("FunSro.General", "Recovery." + key, key);

    private void InitializeRecoveryButton()
    {
        _recoveryButton = new Button { Name = "btnLoginRecovery", Text = RecoveryText("Title"), Dock = DockStyle.Bottom, Height = 32, Visible = Kernel.Debug };
        _recoveryButton.Click += (_, _) => ShowRecoverySettings();
        Controls.Add(_recoveryButton); _recoveryButton.BringToFront();
    }

    private void ShowRecoverySettings()
    {
        var profile = ProfileManager.SelectedProfile;
        var options = LoginRecovery.ReadOptions().Validated();
        using var dialog = new Form { Text = "FunSRO Bot — " + RecoveryText("Title"), ClientSize = new Size(560, 580), AutoScaleMode = AutoScaleMode.Dpi, StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false };
        dialog.RightToLeft = Kernel.Language == "ar_AR" ? RightToLeft.Yes : RightToLeft.No;
        dialog.RightToLeftLayout = dialog.RightToLeft == RightToLeft.Yes;
        var layout = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(14) };
        dialog.Controls.Add(layout);
        CheckBox Flag(string key, bool value)
        { var control = new CheckBox { Text = RecoveryText(key), AutoSize = true, Checked = value }; layout.Controls.Add(control); return control; }
        NumericUpDown Number(string key, int value, int minimum, int maximum)
        {
            layout.Controls.Add(new Label { Text = RecoveryText(key), AutoSize = true });
            var control = new NumericUpDown { Minimum = minimum, Maximum = maximum, Value = value, Width = 160 };
            layout.Controls.Add(control); return control;
        }
        var enable = Flag("Enabled", GlobalConfig.Get("FunSRO.Login.AutoReconnect", false));
        var persistent = Flag("KeepReconnecting", GlobalConfig.Get("FunSRO.Login.KeepReconnecting", false));
        var timeout = Number("Timeout", options.TimeoutSeconds, 15, 600);
        var delay = Number("Delay", options.RetryDelaySeconds, 10, 600);
        var attempts = Number("Attempts", options.MaximumAttempts, 1, 10);
        var restart = Flag("Restart", options.RestartClient);
        var force = Flag("Force", options.ForceClose);
        force.Enabled = restart.Checked;
        restart.CheckedChanged += (_, _) => force.Enabled = restart.Checked;
        layout.Controls.Add(new Label { Text = RecoveryText("Notice"), AutoSize = true, MaximumSize = new Size(510, 0), Margin = new Padding(3, 12, 3, 12) });
        var status = new Label { AutoSize = true, MaximumSize = new Size(510, 0) }; layout.Controls.Add(status);
        var stop = new Button { Text = RecoveryText("Stop"), AutoSize = true }; layout.Controls.Add(stop);
        stop.Click += (_, _) => LoginRecovery.Stop();
        var save = new Button { Text = RecoveryText("Save"), AutoSize = true }; layout.Controls.Add(save);
        save.Click += (_, _) =>
        {
            if (profile != ProfileManager.SelectedProfile) { dialog.Close(); return; }
            if (force.Checked && restart.Checked && !GlobalConfig.Get("FunSRO.Login.AllowForceClose", false)
                && MessageBox.Show(dialog, RecoveryText("ForceConfirm"), "FunSRO Bot", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            GlobalConfig.Set("FunSRO.Login.AutoReconnect", enable.Checked);
            GlobalConfig.Set("FunSRO.Login.KeepReconnecting", persistent.Checked);
            GlobalConfig.Set("FunSRO.Login.PhaseTimeoutSeconds", (int)timeout.Value);
            GlobalConfig.Set("FunSRO.Login.RetryDelaySeconds", (int)delay.Value);
            GlobalConfig.Set("FunSRO.Login.MaximumAttempts", (int)attempts.Value);
            GlobalConfig.Set("FunSRO.Login.RestartOwnedClient", restart.Checked);
            GlobalConfig.Set("FunSRO.Login.AllowForceClose", restart.Checked && force.Checked);
            GlobalConfig.Save(); dialog.Close(); // Saved policy is applied on the next explicit session start.
        };
        using var timer = new System.Windows.Forms.Timer { Interval = 500 };
        timer.Tick += (_, _) => { status.Text = LoginRecovery.DisplayStatus + (Game.Ready ? "" : " / " + RecoveryText("TotalAttempts") + ": " + LoginRecovery.Policy.TotalAttempts); stop.Enabled = LoginRecovery.Policy.Active&&!Game.Ready; };
        timer.Start(); dialog.ShowDialog(this);
    }
}
