using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using FunSro.Core;
using FunSro.Core.Components;

namespace InstanceProbe;

internal static class ProductUiProbe
{
    public static int Run(string[] args)
    {
        string release = Path.GetFullPath(args[0]), output = Path.GetFullPath(args[1]);
        Directory.CreateDirectory(output);
        Kernel.OfflineMode = true;
        Kernel.UserPath = Path.Combine(output, "IsolatedUser");
        Directory.CreateDirectory(Kernel.UserPath);
        ProfileManager.Add("ProductReview"); ProfileManager.SetSelectedProfile("ProductReview"); GlobalConfig.Load();
        Kernel.Bot = new Bot();
        var languages = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Data", "Languages");
        var branding = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Data", "Branding");
        Directory.CreateDirectory(branding);
        foreach (var file in Directory.GetFiles(Path.Combine(release, "Data", "Branding"))) File.Copy(file, Path.Combine(branding, Path.GetFileName(file)), true);
        foreach (var file in Directory.GetFiles(Path.Combine(release, "Data", "Languages"), "*", SearchOption.AllDirectories))
        {
            var destination = Path.Combine(languages, Path.GetRelativePath(Path.Combine(release, "Data", "Languages"), file));
            Directory.CreateDirectory(Path.GetDirectoryName(destination)); File.Copy(file, destination, true);
        }
        int count = 0;
        foreach (var definition in new[] { (folder: "Plugins", type: typeof(FunSro.Core.Plugins.IPlugin), expected: 13), (folder: "Bots", type: typeof(FunSro.Core.Plugins.IBotbase), expected: 4) })
        {
            var found = Directory.GetFiles(Path.Combine(release, "Data", definition.folder), "*.dll")
                .SelectMany(p => Assembly.LoadFrom(p).GetTypes()).Where(t => t.IsClass && !t.IsAbstract && definition.type.IsAssignableFrom(t)).Distinct().ToArray();
            if (found.Length != definition.expected) throw new Exception("Unexpected discovery count: " + definition.folder + "=" + found.Length);
            Console.WriteLine("DISCOVERY " + definition.folder + "=" + found.Length);
        }
        var application = Assembly.LoadFrom(Path.Combine(release, "FunSro.dll"));
        using (var main = (Form)Activator.CreateInstance(application.GetType("FunSro.Views.Main", true)))
        using (var splash = (Form)Activator.CreateInstance(application.GetType("FunSro.Views.SplashScreen", true), main))
        using (var about = (Form)Activator.CreateInstance(application.GetType("FunSro.Views.AboutDialog", true), true))
        {
            var splashImage = (PictureBox)splash.Controls.Find("pictureBox", true).Single();
            var logo = (PictureBox)about.Controls.Find("pictureBox1", true).Single();
            if (splashImage.Image.Width != 1600 || logo.Image.Width != 740 || about.Text != "FunSRO Bot") throw new Exception("Brand kit image binding failed");
            Console.WriteLine("BRANDING Splash1600 / About740 actual image binding PASS");
        }
        foreach (string language in new[] { "en_US", "ar_AR" })
        foreach (float scale in new[] { 1F, 1.25F, 1.5F })
        {
            Kernel.Language = language;
            using var main = (Form)Activator.CreateInstance(application.GetType("FunSro.Views.Main", true));
            LanguageManager.Translate(main, language);
            var stopMethod = main.GetType().GetMethod("OnStopBot", BindingFlags.Instance | BindingFlags.NonPublic);
            stopMethod.Invoke(main, null);
            main.Scale(new SizeF(scale, scale)); main.CreateControl(); main.PerformLayout();
            var button = main.Controls.Find("btnStartStop", true).Single();
            if (button.Text != (language == "ar_AR" ? "بدء التدريب" : "START BOT")) throw new Exception("Start label language mismatch");
            if (button.Right > button.Parent.ClientSize.Width || button.Bottom > button.Parent.ClientSize.Height) throw new Exception("Start/Stop clipped");
            // Same control instance switches direction/text back at runtime.
            LanguageManager.Translate(main, language == "ar_AR" ? "en_US" : "ar_AR");
            if (main.RightToLeft == (language == "ar_AR" ? RightToLeft.Yes : RightToLeft.No)) throw new Exception("Direction did not switch");
            count++;
        }
        foreach (var name in new[] { "Training", "Skills", "Statistics", "Protection" })
        {
            var folder = name == "Training" ? "Bots" : "Plugins";
            var assembly = Assembly.LoadFrom(Path.Combine(release, "Data", folder, "FunSro." + name + ".dll"));
            if (name == "Statistics") assembly.GetType("FunSro.Statistics.Stats.CalculatorRegistry", true).GetMethod("Initialize").Invoke(null, null);
            foreach (string language in new[] { "en_US", "ar_AR" })
            foreach (float scale in new[] { 1F, 1.25F, 1.5F })
            {
                using var view = (Control)Activator.CreateInstance(assembly.GetType("FunSro." + name + ".Views.Main", true));
                if (name == "Training")
                {
                    using var host = (Form)Activator.CreateInstance(application.GetType("FunSro.Views.Main", true));
                    var protectedLabel = view.Controls.Find("label2", true).First();
                    protectedLabel.Text = "Plugin-owned value";
                    host.Controls.Add(view);
                    LanguageManager.Translate(host, "ar_AR");
                    if (protectedLabel.Text != "Plugin-owned value") throw new Exception("Host crossed plugin localization boundary");
                    host.Controls.Remove(view);
                }
                view.Size = new Size(840, 490); LanguageManager.Translate(view, language); view.CreateControl();
                view.Scale(new SizeF(scale, scale)); view.PerformLayout();
                using var bitmap = new Bitmap(view.Width, view.Height); view.DrawToBitmap(bitmap, view.ClientRectangle);
                bitmap.Save(Path.Combine(output, $"{name}-{language}-{scale:0.00}.png"));
                count++;
            }
        }
        foreach (var language in new[] { "en_US", "ar_AR", "unsupported_locale" })
        {
            Kernel.Language = language;
            using var dialog = (Form)Activator.CreateInstance(application.GetType("FunSro.Views.Dialog.DonationReminderDialog", true));
            dialog.GetType().GetMethod("ApplyTranslations", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(dialog, null); // Same callback used by Load; no donation action is invoked.
            var message = dialog.Controls.Find("lblMessage", true).Single().Text;
            if (string.IsNullOrWhiteSpace(message) || System.Text.RegularExpressions.Regex.IsMatch(message, "[\u1ea0-\u1ef9\u0103\u0111\u01a1\u01b0]")) throw new Exception("Modal language fallback failed");
            if (language == "ar_AR" && !message.Contains("مبني")) throw new Exception("Arabic modal attribution missing");
            count++;
        }
        Kernel.Language = "en_US";
        var statistics = Assembly.LoadFrom(Path.Combine(release, "Data", "Plugins", "FunSro.Statistics.dll"));
        var registry = statistics.GetType("FunSro.Statistics.Stats.CalculatorRegistry", true);
        registry.GetField("_active", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, true);
        var kills = Activator.CreateInstance(statistics.GetType("FunSro.Statistics.Stats.Calculators.Static.Kills", true), true);
        var rate = Activator.CreateInstance(statistics.GetType("FunSro.Statistics.Stats.Calculators.Live.KillsPerHour", true), true);
        foreach (var calculator in new[] { kills, rate }) calculator.GetType().GetMethod("Initialize").Invoke(calculator, null);
        FunSro.Core.Event.EventManager.FireEvent("OnTargetDefeated", (uint)7);
        if ((int)kills.GetType().GetMethod("GetValue").Invoke(kills, null) != 0) throw new Exception("Disconnected counter must not display live data");
        if ((int)kills.GetType().GetField("_lastTickValue", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(kills) != 1 ||
            (int)rate.GetType().GetField("_killCount", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(rate) != 1) throw new Exception("Counters disagree");
        rate.GetType().GetMethod("Reset").Invoke(rate, null);
        if ((int)rate.GetType().GetField("_currentTickIndex", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(rate) != -1) throw new Exception("Rate reset failed");
        Console.WriteLine($"PRODUCT_UI_PASS checks={count}; main-layout-checks=6; plugin-renders=24; modal-language-checks=3; logical-scale=100/125/150; physical-monitor-DPI=not-changed; runtime-switch=PASS; statistics-consistency=PASS");
        return 0;
    }
}
