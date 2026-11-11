using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows.Forms;
using FunSro.Core;
using FunSro.Core.Components;
using FunSro.Core.Update;

namespace InstanceProbe;

internal static class StableReleaseProbe
{
    private static int _checks;
    private static void Check(bool value, string label) { if (!value) throw new Exception(label); _checks++; Console.WriteLine("PASS " + label); }
    private static void Reject(Action action, string label)
    {
        bool rejected = false;
        try { action(); } catch (Exception e) when (e is InvalidDataException || e is CryptographicException || e is IOException || e is InvalidOperationException || e is ArgumentException) { rejected = true; }
        Check(rejected, label);
    }
    [DllImport("user32.dll")] private static extern uint GetGuiResources(IntPtr process, uint flags);

    public static int Run(string[] args)
    {
        Kernel.OfflineMode = true;
        var release = Path.GetFullPath(args[0]); var output = Path.GetFullPath(args[1]);
        Directory.CreateDirectory(output);
        Kernel.UserPath = Path.Combine(output, "SyntheticUsers"); Directory.CreateDirectory(Kernel.UserPath);
        ProfileManager.Add("AccountFixture"); ProfileManager.SetSelectedProfile("AccountFixture"); GlobalConfig.Load(); Kernel.Bot = new Bot();
        Kernel.Language = "en_US";
        MultiCharacter();
        Updates(output);
        Map(release, output);
        CheckBoxRendering();
        LabelRendering();
        Check(UpdateChannel.DefaultFeedUrl == "" && new UpdateSettings().CheckOnStartup == false, "Upstream network defaults disabled");
        Console.WriteLine("STABLE_RELEASE_OFFLINE_PASS checks=" + _checks + "; synthetic accounts only; no login/combat; physical-DPI=NOT_TESTED");
        return 0;
    }

    private static void MultiCharacter()
    {
        // Synthetic configuration fixtures, not learned skill or account evidence.
        var names = new[] { "FixtureA_ChineseBow", "FixtureB_EuropeanWizard", "FixtureC_Different" };
        var keys = new[] { "FunSro.Area.Radius", "FunSro.Skills.Imbue", "FunSro.Protection.HealthPercentage", "FunSro.Inventory.Rule", "FunSro.Loot.Rule", "FunSro.Movement.Rule", "FunSro.Party.Rule", "FunSro.Statistics.Kills" };
        for (int i = 0; i < names.Length; i++)
        {
            PlayerConfig.Load(names[i]);
            foreach (var key in keys) PlayerConfig.Set(key, 100 + i);
            PlayerConfig.SetArray("FunSro.Skills.Attacks_0", new[] { 10001 + i });
            PlayerConfig.SetArray("FunSro.Skills.Buffs", new[] { 20001 + i });
            PlayerConfig.Save();
            Check(PlayerConfig.CreateConfiguration("Alternate"), "Create separate alternate configuration " + i);
        }
        for (int i = 0; i < names.Length; i++)
        {
            PlayerConfig.Load(names[i]);
            Check(keys.All(k => PlayerConfig.Get<int>(k) == 100 + i) && PlayerConfig.GetArray<int>("FunSro.Skills.Attacks_0").Single() == 10001 + i &&
                  PlayerConfig.GetArray<int>("FunSro.Skills.Buffs").Single() == 20001 + i, "Character settings isolation and reload " + i);
            Check(PlayerConfig.SelectConfiguration("Alternate"), "Select alternate configuration " + i);
        }
        ProfileManager.Add("OtherAccountFixture"); ProfileManager.SetSelectedProfile("OtherAccountFixture");
        PlayerConfig.Load(names[0]); Check(PlayerConfig.Get("FunSro.Area.Radius", 77) == 77, "Same character name in another account profile is isolated");
        PlayerConfig.Set("FunSro.Area.Radius", 999); PlayerConfig.Save();
        ProfileManager.SetSelectedProfile("AccountFixture"); PlayerConfig.Load(names[0]);
        Check(PlayerConfig.Get<int>("FunSro.Area.Radius") == 100, "Switching account profile restores original character data");
        Check(!PlayerConfig.SelectConfiguration("Missing"), "Missing configuration not silently selected");
        Reject(() => PlayerConfig.Load("../escape"), "Unsafe character configuration identifier rejected");
        var corrupt = Path.Combine(Kernel.UserPath, "CorruptFixture.rs"); File.WriteAllText(corrupt, "broken\nThreshold{not-a-number}\nSkills{1,oops,3}\n");
        var config = new Config(corrupt);
        Check(config.Get("Threshold", 75) == 75 && config.GetArray<uint>("Skills").Length == 0, "Corrupted typed/skill-array data fails closed");
    }

    private static void Updates(string output)
    {
        var root = Path.Combine(output, "SignedUpdateStore"); var data = Path.Combine(output, "UpdateUsers"); Directory.CreateDirectory(data);
        for (int i = 0; i < 3; i++) File.WriteAllText(Path.Combine(data, "Fixture" + i + ".rs"), "SyntheticSetting{" + i + "}");
        using var signer = RSA.Create(2048);
        var store = new FunSroUpdateStore(root, signer.ExportSubjectPublicKeyInfoPem());
        Check(!store.NetworkEnabled && store.FeedUrl == "", "Update architecture has no network source");
        var zip = Path.Combine(output, "synthetic-package.zip");
        var contents = new Dictionary<string, string> { ["FunSRO Bot.exe"] = "SYNTHETIC NOT EXECUTABLE", ["FunSro.Core.dll"] = "SYNTHETIC CORE", ["Data/Bots/FunSro.Training.dll"] = "SYNTHETIC PLUGIN" };
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
            foreach (var row in contents) { var entry = archive.CreateEntry(row.Key); using var stream = new StreamWriter(entry.Open()); stream.Write(row.Value); }
        var manifest = new FunSroUpdateManifest { Version = "2.11.1", PackageBytes = new FileInfo(zip).Length,
            PackageSha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(zip))), RequiredFiles = contents.Keys.ToArray(),
            Files = contents.ToDictionary(r => r.Key, r => Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(r.Value)))) };
        byte[] Serialize() => JsonSerializer.SerializeToUtf8Bytes(manifest);
        FunSroUpdatePointer Apply(Action<string, int, int> migration = null)
        { var bytes = Serialize(); return store.ApplyLocal(bytes, signer.SignData(bytes, HashAlgorithmName.SHA256, RSASignaturePadding.Pss), zip, data, "2.11.0", migration); }
        var bytes = Serialize();
        Reject(() => store.ApplyLocal(bytes, new byte[256], zip, data, "2.11.0"), "Untrusted signature rejected");
        Reject(() => new FunSroUpdateStore(root, "").ApplyLocal(bytes, Array.Empty<byte>(), zip, data, "2.11.0"), "Missing signing authority rejected");
        var originalHash = manifest.PackageSha256; manifest.PackageSha256 = new string('0', 64); Reject(() => Apply(), "Wrong package SHA256 rejected"); manifest.PackageSha256 = originalHash;
        manifest.RequiredFiles = new[] { "Missing.dll" }; Reject(() => Apply(), "Missing dependency rejected"); manifest.RequiredFiles = contents.Keys.ToArray();
        manifest.CoreApi = "99"; Reject(() => Apply(), "Core API incompatibility rejected"); manifest.CoreApi = "2.11";
        manifest.Channel = "Beta"; Reject(() => Apply(), "Unexpected release channel rejected"); manifest.Channel = "Stable";
        Reject(() => Apply((_, _, _) => throw new InvalidDataException("Synthetic migration failure")), "Migration failure does not activate update");
        Check(store.Current() == null && File.ReadAllText(Path.Combine(data, "Fixture1.rs")) == "SyntheticSetting{1}", "Failed migration preserves original data and installation");
        using (var active = new FileStream(Path.Combine(data, ".instance.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
            Reject(() => Apply(), "Open instance lock rejects update");
        Reject(() => store.ApplyLocal(bytes, signer.SignData(bytes, HashAlgorithmName.SHA256, RSASignaturePadding.Pss), zip + ".missing", data, "2.11.0"), "Unavailable/download-failed package cannot activate");
        using (var running = new FileStream(Path.Combine(data, ".sessions.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite))
            Reject(() => Apply(), "Application-wide session lease blocks maintenance");
        typeof(Game).GetProperty("Ready").SetValue(null, true);
        try { Reject(() => Apply(), "Connected world blocks update before staging"); }
        finally { typeof(Game).GetProperty("Ready").SetValue(null, false); }
        var first = Apply((path, from, to) => File.WriteAllText(Path.Combine(path, "schema.json"), to.ToString()));
        Check(first.Version == "2.11.1" && Enumerable.Range(0, 3).All(i => File.ReadAllText(Path.Combine(first.UserDataPath, "Fixture" + i + ".rs")) == "SyntheticSetting{" + i + "}"), "Older-to-newer local activation preserves three character profiles");
        manifest.Version = "2.11.2";
        var second = Apply();
        Check(store.Current().Version == "2.11.2" && Directory.Exists(first.ApplicationPath), "New version activated while prior version retained");
        store.Rollback();
        Check(store.Current().Version == "2.11.1" && File.Exists(Path.Combine(first.ApplicationPath, "FunSRO Bot.exe")), "Rollback restores prior application/data pointer");
        Check(File.ReadAllText(Path.Combine(data, "Fixture0.rs")) == "SyntheticSetting{0}", "Original user directory never overwritten");
    }

    private static void Map(string release, string output)
    {
        var assembly = Assembly.LoadFrom(Path.Combine(release, "Data", "Plugins", "FunSro.Map.dll"));
        var type = assembly.GetType("FunSro.Map.Views.Main", true);
        Check(!type.GetFields(BindingFlags.Instance | BindingFlags.NonPublic).Any(f => f.FieldType == typeof(BufferedGraphics) || f.FieldType == typeof(Graphics)), "Minimap retains no window Graphics/HDC buffer");
        uint before = 0, after = 0;
        for (int i = 0; i < 16; i++)
        {
            using (var view = (Control)Activator.CreateInstance(type))
            {
                view.Size = new Size(760 + i * 3, 500 + i * 2); view.CreateControl();
                var canvas = view.Controls.Find("mapCanvas", true).Single(); canvas.CreateControl();
                type.GetMethod("SetZoom", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(view, new object[] { 0.75f + i % 3 * 0.5f });
                typeof(Control).GetMethod("RecreateHandle", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(canvas, null);
                typeof(Control).GetMethod("OnDpiChangedAfterParent", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(canvas, new object[] { EventArgs.Empty });
                foreach (var tab in All(view).OfType<TabControl>()) { if (tab.TabPages.Count > 1) { tab.SelectedIndex = 1; tab.SelectedIndex = 0; } }
                using var image = new Bitmap(Math.Max(1, canvas.Width), Math.Max(1, canvas.Height));
                using var graphics = Graphics.FromImage(image);
                type.GetMethod("tabMinimap_Paint", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(view, new object[] { canvas, new PaintEventArgs(graphics, new Rectangle(Point.Empty, image.Size)) });
                if (i == 0) image.Save(Path.Combine(output, "Map-offline-paint.png"));
                Check(true, "Offline minimap resize/zoom/tab/handle/DPI-notification paint " + i);
            }
            GC.Collect(); GC.WaitForPendingFinalizers();
            if (i == 1) before = GetGuiResources(Process.GetCurrentProcess().Handle, 0);
            after = GetGuiResources(Process.GetCurrentProcess().Handle, 0);
        }
        Check(after <= before + 20, "Repeated Map disposal bounded GDI objects (warm=" + before + ", final=" + after + ")");
    }
    private static void CheckBoxRendering()
    {
        uint warm = 0, end = 0;
        foreach (var text in new[] { "Enter berserk mode when full", "If being attacked by a monster type that should be avoided", "القتلات المنسوبة للشخصية" })
        {
            var type = Assembly.LoadFrom(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "SDUI.dll")).GetType("SDUI.Controls.CheckBox", true);
            using var check = (Control)Activator.CreateInstance(type);
            check.AutoSize = true; check.Text = text;
            type.GetProperty("Ripple").SetValue(check, true);
            check.Size = check.GetPreferredSize(Size.Empty);
            using var image = new Bitmap(check.Width, check.Height);
            using var graphics = Graphics.FromImage(image);
            var required = graphics.MeasureString(text, check.Font).Width;
            Check(check.Width - (check.Height / 2 - 7) - 16 >= required, "Checkbox preferred width covers its actual GDI+ text");
            for (int i = 0; i < 40; i++) check.DrawToBitmap(image, check.ClientRectangle);
            if (warm == 0) warm = GetGuiResources(Process.GetCurrentProcess().Handle, 0);
            end = GetGuiResources(Process.GetCurrentProcess().Handle, 0);
        }
        Check(end <= warm + 12, "Repeated checkbox repaint does not leak checkmark bitmaps");
    }

    private static void LabelRendering()
    {
        var type = Assembly.LoadFrom(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "SDUI.dll")).GetType("SDUI.Controls.Label", true);
        foreach (var text in new[] { "X:", "نصف القطر:", "مسار العودة:" })
        {
            using var label = (System.Windows.Forms.Label)Activator.CreateInstance(type);
            label.AutoSize = true; label.AutoEllipsis = true; label.RightToLeft = RightToLeft.Yes; label.Text = text;
            label.Size = label.GetPreferredSize(Size.Empty); label.AutoSize = false;
            using var image = new Bitmap(label.Width, label.Height);
            using var blank = new Bitmap(label.Width, label.Height);
            using (var g = Graphics.FromImage(image)) Check(label.Height >= Math.Ceiling(g.MeasureString(text, label.Font).Height), "RTL label rectangle contains GDI+ font line");
            label.DrawToBitmap(image, label.ClientRectangle);
            label.Text = ""; label.DrawToBitmap(blank, label.ClientRectangle);
            int ink = 0;
            for (int y = 0; y < image.Height; y++) for (int x = 0; x < image.Width; x++) if (image.GetPixel(x, y) != blank.GetPixel(x, y)) ink++;
            Check(ink > 4, "RTL/ellipsis label produces visible text pixels rather than an empty caption");
        }
    }

    private static IEnumerable<Control> All(Control control)
    { foreach (Control c in control.Controls) { yield return c; foreach (var child in All(c)) yield return child; } }
}
