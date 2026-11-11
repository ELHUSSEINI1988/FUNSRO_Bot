using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using FunSro.Core;
namespace InstanceProbe;
internal static class SplashPreviewProbe
{
    public static int StartupSelection(string[] args)
    {
        Kernel.OfflineMode=true;
        var type=Assembly.LoadFrom(Path.Combine(Path.GetFullPath(args[0]),"FunSro.dll")).GetType("FunSro.Views.SplashScreen",true);
        var method=type.GetMethod("TrySelectClient",BindingFlags.NonPublic|BindingFlags.Static);int n=0;
        foreach(var result in new[]{DialogResult.Cancel,DialogResult.Abort,DialogResult.None,DialogResult.OK})
        foreach(var selection in new object[]{null,"Rigid","NotAProtocol","255"})
        {
            object[] values={result,selection,default(FunSro.Core.GameClientType)};
            bool accepted=(bool)method.Invoke(null,values);bool expected=result==DialogResult.OK&&Equals(selection,"Rigid");
            if(accepted!=expected)throw new Exception("Client selection cancellation/validation failed");n++;
        }
        Console.WriteLine($"STARTUP_SELECTION {n}/{n}; no UI/client/login");return 0;
    }

    public static int Run(string[] args)
    {
        Kernel.OfflineMode = true;
        var build = Path.GetFullPath(args[0]); var output = Path.GetFullPath(args[1]); Directory.CreateDirectory(output);
        Assembly.LoadFrom(Path.Combine(build, "SDUI.dll"));
        var app = Assembly.LoadFrom(Path.Combine(build, "FunSro.dll"));
        var type = app.GetType("FunSro.Views.SplashScreen", true);
        int checks = 0;
        foreach (float scale in new[] { 1f, 1.25f, 1.5f })
        {
            using var splash = (Form)Activator.CreateInstance(type, new object[] { null, true });
            splash.Show(); Application.DoEvents();
            splash.Scale(new SizeF(scale, scale)); splash.PerformLayout(); Application.DoEvents();
            var image = (PictureBox)splash.Controls.Find("pictureBox", true).Single();
            var labels = new[] { "labelVersion", "lblLoading", "progressLoading" }.Select(n => splash.Controls.Find(n, true).Single()).ToArray();
            if (image.Image.Width != 1600 || image.Image.Height != 900 || image.SizeMode != PictureBoxSizeMode.Zoom) throw new Exception("Approved full artwork not bound"); checks++;
            foreach (var c in labels) { if (!c.Visible || c.Top < image.Bottom || c.Bottom > c.Parent.ClientSize.Height) throw new Exception("Footer clipped/overlapping: " + c.Name); checks++; }
            if (labels[0].Text != "v0.1.0-beta.3" || splash.Controls.Cast<Control>().Any(c => c.Visible && (c.Text.Contains("FunSro") || c.Text.Contains("RSBot")))) throw new Exception("Version/unwanted splash attribution"); checks++;
            using var bitmap = new Bitmap(splash.ClientSize.Width, splash.ClientSize.Height); splash.DrawToBitmap(bitmap, splash.ClientRectangle);
            bitmap.Save(Path.Combine(output, "splash-layout-" + scale.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + ".png"));
            Console.WriteLine("PASS layout simulation " + scale + "; actual DeviceDpi=" + splash.DeviceDpi);
        }
        Console.WriteLine("TOTAL " + checks + "; physical DPI/text scaling NOT simulated as live evidence");
        using var preview = (Form)Activator.CreateInstance(type, new object[] { null, true }); preview.Show();
        var deadline = Environment.TickCount64 + 180000;
        while (!preview.IsDisposed && Environment.TickCount64 < deadline) { Application.DoEvents(); Thread.Sleep(30); }
        return 0;
    }
}
