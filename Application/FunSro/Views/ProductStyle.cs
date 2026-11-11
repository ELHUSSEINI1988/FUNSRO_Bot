using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace FunSro.Views;

internal static class ProductStyle
{
    internal static Image Image(string name)
    {
        string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Data", "Branding", name);
        if (!File.Exists(path)) return (Image)Properties.Resources.app.Clone();
        using var source = System.Drawing.Image.FromFile(path);
        return new Bitmap(source);
    }
    internal static Icon Icon() => System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath);
    internal static void Apply(Form form)
    {
        form.Icon = Icon();
        form.Font = new Font("Segoe UI", 9F);
        form.MinimumSize = new Size(1040, 660);
    }
}
