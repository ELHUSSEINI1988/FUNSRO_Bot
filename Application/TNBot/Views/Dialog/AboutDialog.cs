using System;
using SDUI.Controls;

namespace TNBot.Views;

internal partial class AboutDialog : UIWindowBase
{
    public AboutDialog()
    {
        InitializeComponent();
        labelName.Text = Program.AssemblyTitle;
        labelDescription.Text = "FunSRO Bot - local TNBot fork. Based on TNBot / RSBot. AGPL-3.0; source and notices included.";
        labelVersion.Text = Program.AssemblyVersion;
    }

    private void buttonOk_Click(object sender, EventArgs e)
    {
        Close();
    }
}
