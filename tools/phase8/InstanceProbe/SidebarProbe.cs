using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using FunSro.Core;
using FunSro.Core.Components;
namespace InstanceProbe;
internal static class SidebarProbe
{
    public static int Run(string[] args)
    {
        var release = Path.GetFullPath(args[0]); var output = Path.GetFullPath(args[1]);
        Directory.CreateDirectory(output); Kernel.OfflineMode = true;
        Kernel.UserPath = Path.Combine(output, "SyntheticUser"); Directory.CreateDirectory(Kernel.UserPath);
        Kernel.Bot = new Bot();
        foreach (var folder in new[] { "Languages", "Branding" })
        foreach (var file in Directory.GetFiles(Path.Combine(release, "Data", folder), "*", SearchOption.AllDirectories))
        { var dest = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Data", folder, Path.GetRelativePath(Path.Combine(release, "Data", folder), file)); Directory.CreateDirectory(Path.GetDirectoryName(dest)); File.Copy(file, dest, true); }
        var app = Assembly.LoadFrom(Path.Combine(release, "FunSro.dll"));
        var map = Assembly.LoadFrom(Path.Combine(release, "Data", "Plugins", "FunSro.Map.dll"));
        int checks = 0;
        void Check(bool ok, string label) { if (!ok) throw new Exception(label); checks++; Console.WriteLine("PASS " + label); }
        foreach (var profile in new[] { "SyntheticHidden", "SyntheticVisible" })
        foreach (var scale in new[] { 1f, 1.25f, 1.5f })
        {
            ProfileManager.Add(profile); ProfileManager.SetSelectedProfile(profile); GlobalConfig.Load();
            bool visible = profile == "SyntheticVisible"; GlobalConfig.Set("FunSro.ShowSidebar", visible); GlobalConfig.Save(); GlobalConfig.Load();
            Check(GlobalConfig.Get("FunSro.ShowSidebar", !visible) == visible, profile + " saved preference reload");
            using var main = (Form)Activator.CreateInstance(app.GetType("FunSro.Views.Main", true));
            var flags = BindingFlags.NonPublic | BindingFlags.Instance;
            var menu = (ToolStripMenuItem)main.GetType().GetField("menuSidebar", flags).GetValue(main);
            menu.Checked = GlobalConfig.Get("FunSro.ShowSidebar", true);
            main.GetType().GetMethod("ConfigureSidebar", flags).Invoke(main, null);
            using var mini = (Control)Activator.CreateInstance(map.GetType("FunSro.Map.Views.SidebarMiniMap", true), true);
            main.GetType().GetMethod("OnAddSidebarElement", flags).Invoke(main, new object[] { mini });
            // Show an Offline host only: no plugin connection/start or game operations.
            main.Show(); Application.DoEvents();
            var side = main.Controls.Find("pSidebar", true).Single();
            Check(side.Visible == visible, profile + " actual visibility follows saved preference");
            Console.WriteLine("HOST_DPI=" + main.DeviceDpi + "; scale=" + scale);
            if (!visible) { using var before = new Bitmap(main.Width, main.Height); main.DrawToBitmap(before, new Rectangle(Point.Empty, main.Size)); before.Save(Path.Combine(output, "Offline-hidden-before-" + scale + ".png")); }
            if (!visible) { menu.PerformClick(); Application.DoEvents(); }
            Check(side.Visible && mini.Visible, "View Sidebar restores target and minimap without reconnect");
            Check(side.Controls.Find("entity1", true).Length == 1, "Target information control constructed");
            main.Scale(new SizeF(scale, scale));
            foreach (var size in new[] { new Size(1120, 700), new Size(1400, 850) })
            {
                main.Size = size; main.PerformLayout(); Application.DoEvents();
                var page = main.Controls.Find("windowPageControl", true).Single();
                Check(side.Visible && side.Width > 150 && side.Right <= main.ClientSize.Width, "Resize retains bounded right dock " + scale);
                Check(page.Right <= side.Left, "Content does not overlap sidebar " + scale);
                Check(mini.Width == mini.Height && mini.Width >= 160, "Minimap square " + scale);
                using var image = new Bitmap(main.Width, main.Height); main.DrawToBitmap(image, new Rectangle(Point.Empty, main.Size));
                image.Save(Path.Combine(output, profile + "-" + scale + "-" + size.Width + ".png"));
            }
            main.WindowState = FormWindowState.Minimized; Application.DoEvents(); main.WindowState = FormWindowState.Normal; Application.DoEvents();
            Check(side.Visible && mini.Visible, "Minimize/restore preserves sidebar");
            main.Hide(); // Dispose without closing any game or changing a real profile.
        }
        Console.WriteLine("SIDEBAR_PASS checks=" + checks + "; Offline Windows forms; simulated scaling only; no live DPI change"); return 0;
    }
}
