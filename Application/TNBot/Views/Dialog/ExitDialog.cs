using System;
using TNBot.Core;
using TNBot.Core.Components;
using SDUI.Controls;

namespace TNBot.Views;

public partial class ExitDialog : UIWindowBase
{
    public ExitDialog()
    {
        InitializeComponent();
        Icon = ProductStyle.Icon();
    }

    private void checkDontAskAgain_CheckedChanged(object sender, EventArgs e)
    {
        GlobalConfig.Set("TNBot.showExitDialog", !checkDontAskAgain.Checked);
    }

    private void ExitDialog_Load(object sender, EventArgs e)
    {
        LanguageManager.Translate(this, Kernel.Language);
    }
}
