using System;
using FunSro.Core;
using FunSro.Core.Components;
using SDUI.Controls;

namespace FunSro.Views;

public partial class ExitDialog : UIWindowBase
{
    public ExitDialog()
    {
        InitializeComponent();
        Icon = ProductStyle.Icon();
    }

    private void checkDontAskAgain_CheckedChanged(object sender, EventArgs e)
    {
        GlobalConfig.Set("FunSro.showExitDialog", !checkDontAskAgain.Checked);
    }

    private void ExitDialog_Load(object sender, EventArgs e)
    {
        LanguageManager.Translate(this, Kernel.Language);
    }
}
