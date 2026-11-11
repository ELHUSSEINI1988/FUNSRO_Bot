using System;
using SDUI.Controls;

namespace FunSro.Views;

internal partial class AboutDialog : UIWindowBase
{
    public AboutDialog()
    {
        InitializeComponent();
        Icon = ProductStyle.Icon();
        Text = "FunSRO Bot";
        pictureBox1.Image = ProductStyle.Image("logo.png");
        pictureBox1.SizeMode = System.Windows.Forms.PictureBoxSizeMode.Zoom;
        pictureBox1.Size = new System.Drawing.Size(550, 100);
        pictureBox1.Location = new System.Drawing.Point(16, 12);
        labelName.Location = new System.Drawing.Point(16, 118);
        labelVersion.Location = new System.Drawing.Point(200, 122);
        labelDescription.Location = new System.Drawing.Point(16, 153);
        labelDescription.AutoSize = false;
        labelDescription.Size = new System.Drawing.Size(550, 46);
        richTextBox.Location = new System.Drawing.Point(16, 205);
        richTextBox.Size = new System.Drawing.Size(550, 210);
        ClientSize = new System.Drawing.Size(588, 465);
        labelName.Text = Program.AssemblyTitle;
        labelDescription.Text = FunSro.Core.Components.LanguageManager.GetLangBySpecificKey("FunSro", "AboutDescription", "FunSRO Bot - local FunSro fork. Based on FunSro / RSBot. AGPL-3.0; source and notices included.");
        labelVersion.Text = Program.AssemblyVersion;
        var layout = new System.Windows.Forms.TableLayoutPanel { Dock = System.Windows.Forms.DockStyle.Fill, Padding = new System.Windows.Forms.Padding(16), ColumnCount = 1, RowCount = 5 };
        foreach (var height in new[] { 105F, 32F, 48F }) layout.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Absolute, height));
        layout.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 100));
        layout.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Absolute, 40));
        var heading = new System.Windows.Forms.FlowLayoutPanel { Dock = System.Windows.Forms.DockStyle.Fill, WrapContents = false };
        heading.Controls.Add(labelName); heading.Controls.Add(labelVersion);
        pictureBox1.Dock = System.Windows.Forms.DockStyle.Fill;
        labelDescription.Dock = System.Windows.Forms.DockStyle.Fill;
        richTextBox.Dock = System.Windows.Forms.DockStyle.Fill;
        buttonOk.Anchor = System.Windows.Forms.AnchorStyles.Right;
        layout.Controls.Add(pictureBox1, 0, 0); layout.Controls.Add(heading, 0, 1);
        layout.Controls.Add(labelDescription, 0, 2); layout.Controls.Add(richTextBox, 0, 3); layout.Controls.Add(buttonOk, 0, 4);
        Controls.Add(layout); layout.BringToFront();
    }

    private void buttonOk_Click(object sender, EventArgs e)
    {
        Close();
    }
}
