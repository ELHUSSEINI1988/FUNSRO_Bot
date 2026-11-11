using System;
using System.Collections.Generic;
using System.Drawing;
using System.ComponentModel;
using System.Text;
using FunSro.Core.Client;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using FunSro.Core;
using FunSro.Core.Components;

namespace InstanceProbe;

internal static class LocalizationUiProbe
{
    private static IEnumerable<Control> Walk(Control parent)
    {
        foreach (Control c in parent.Controls) { yield return c; foreach (var child in Walk(c)) yield return child; }
    }

    public static int Run(string[] args)
    {
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        var release = Path.GetFullPath(args[0]);
        var output = Path.GetFullPath(args[1]);
        Directory.CreateDirectory(output);
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Kernel.OfflineMode = true;
        Kernel.UserPath = Path.Combine(output, "IsolatedUser");
        Directory.CreateDirectory(Kernel.UserPath);
        ProfileManager.Add("LocalizationReview"); ProfileManager.SetSelectedProfile("LocalizationReview"); GlobalConfig.Load();
        Kernel.Bot = new Bot();
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        GlobalConfig.Set("FunSro.SilkroadDirectory", Path.GetFullPath(args[2]));
        GlobalConfig.Set("FunSro.Game.ClientType", GameClientType.Rigid);
        Game.ClientType = GameClientType.Rigid;
        Game.ReferenceManager = new ReferenceManager();
        if (!Game.InitializeArchiveFiles()) throw new Exception("Read-only reference archives unavailable");
        // Localization needs archive icons only; no entity/session fixture or full Item Mall catalog.

        var languages = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Data", "Languages");
        foreach (var file in Directory.GetFiles(Path.Combine(release, "Data", "Languages"), "*", SearchOption.AllDirectories))
        {
            var dest = Path.Combine(languages, Path.GetRelativePath(Path.Combine(release, "Data", "Languages"), file));
            Directory.CreateDirectory(Path.GetDirectoryName(dest)); File.Copy(file, dest, true);
        }
        var findings = new List<object>();
        var failures = new List<string>();
        var englishColumns = new Dictionary<string, string>();
        var views = new List<(string group, Type type)>();
        foreach (var folder in new[] { "Plugins", "Bots" })
        foreach (var file in Directory.GetFiles(Path.Combine(release, "Data", folder), "FunSro.*.dll"))
        {
            var assembly = Assembly.LoadFrom(file);
            var view = assembly.GetType(assembly.GetName().Name + ".Views.Main");
            if (view != null && typeof(Control).IsAssignableFrom(view)) views.Add((assembly.GetName().Name, view));
            if (assembly.GetName().Name == "FunSro.Statistics")
                assembly.GetType("FunSro.Statistics.Stats.CalculatorRegistry").GetMethod("Initialize").Invoke(null, null);
        }
        CommandManager.Initialize(); // Discover commands after loading plugin assemblies.
        int shown = 0, checkCount = 0;
        foreach (var definition in views.Where(v => args.Length < 4 || v.group == args[3]))
        {
            Console.WriteLine("VIEW " + definition.group);
            Kernel.Language = "en_US";
            using var view = (Control)Activator.CreateInstance(definition.type);
            using var host = new Form { Text = "FunSRO Offline Localization - " + definition.group, ClientSize = new Size(1100, 820) };
            view.Dock = DockStyle.Fill; host.Controls.Add(view);
            LanguageManager.Translate(view, "en_US");
            Console.WriteLine("SHOW " + definition.group);
            if (definition.group == "FunSro.Statistics" || definition.group == "FunSro.Training") { host.Show(); host.Update(); }
            else view.CreateControl();
            Console.WriteLine("READY " + definition.group); // Load executes: dynamic Statistics checkboxes must exist.
            if (definition.group == "FunSro.General")
            {
                // Synthetic populated selectors expose runtime placeholder translation after initialization.
                var account = (ComboBox)view.Controls.Find("comboAccounts", true).Single();
                var character = (ComboBox)view.Controls.Find("comboCharacter", true).Single();
                account.Items.Add("Not Selected"); account.Items.Add("SyntheticAccountFixture"); account.SelectedIndex = 1;
                character.Items.Clear(); character.Items.Add("Not Selected"); character.Items.Add("SyntheticCharacterFixture"); character.SelectedIndex = 1;
            }
            var checks = Walk(view).OfType<System.Windows.Forms.CheckBox>().ToArray();
            var initialChecks = checks.Select(c => c.Checked).ToArray();
            var englishCaptions = new Dictionary<Control, string>();
            foreach (var language in new[] { "en_US", "ar_AR", "en_US" })
            {
                Console.WriteLine("LANG " + language);
                Kernel.Language = language;
                LanguageManager.Translate(view, language);
                view.GetType().GetMethod("RefreshLocalization")?.Invoke(view, null);
                if (definition.group == "FunSro.General")
                {
                    foreach (var selectorName in new[] { "comboAccounts", "comboCharacter" })
                    {
                        var selector = (ComboBox)view.Controls.Find(selectorName, true).Single();
                        if (selector.Items.Count != 2 || selector.SelectedIndex != 1 ||
                            !selector.Items[1].ToString().StartsWith("Synthetic") ||
                            selector.Items[0].ToString() != (language == "ar_AR" ? "لم يتم الاختيار" : "Not Selected"))
                            failures.Add("General selector localization changed selection or retained stale language: " + selectorName);
                    }
                }
                if (definition.group == "FunSro.Training")
                {
                    var panels = new[] { "groupBoxArea", "groupBoxWalkback", "groupBoxBerserk", "groupBoxAdvanced" }
                        .Select(n => view.Controls.Find(n, true).Single()).ToArray();
                    for (int first = 0; first < panels.Length; first++)
                        for (int second = first + 1; second < panels.Length; second++)
                            if (panels[first].Bounds.IntersectsWith(panels[second].Bounds))
                                failures.Add("Training DPI group overlap: " + panels[first].Name + "/" + panels[second].Name);
                    Console.WriteLine("TRAINING_NATIVE_WINDOW_DPI=" + host.DeviceDpi + "; view=" + view.DeviceDpi);
                }
                if (host.Visible) host.Update();
                foreach (var c in Walk(view))
                {
                    if (c is ListView inventory)
                    {
                        for (int column = 0; column < inventory.Columns.Count; column++)
                        {
                            var key = definition.group + ".Columns." + inventory.Name + "." + column;
                            var text = inventory.Columns[column].Text;
                            findings.Add(new { group = definition.group, language, key, control = inventory.Name + ".Column" + column, text, visible = c.Visible, width = inventory.Columns[column].Width, height = 0 });
                            if (language == "en_US") englishColumns[key] = text;
                            else if (englishColumns.TryGetValue(key, out var old) && old == text && Regex.IsMatch(text, "[A-Za-z]{3}") && !Regex.IsMatch(text, "^(STR|INT|EXP|HP|MP|ID|SP|NPC|X|Y|PK)$")) failures.Add("Untranslated column " + key);
                        }
                    }
                    if (c is ListView groupList)
                        foreach (ListViewGroup group in groupList.Groups)
                        {
                            var key = definition.group + ".Groups." + group.Name;
                            findings.Add(new { group = definition.group, language, key, control = group.Name, text = group.Header, visible = c.Visible, width = c.Width, height = 0 });
                            if (language == "en_US") englishColumns[key] = group.Header;
                            else if (englishColumns.TryGetValue(key, out var old) && old == group.Header && Regex.IsMatch(old, "[A-Za-z]{3}")) failures.Add("Untranslated group header " + key);
                        }
                    if (c is TextBoxBase || c is NumericUpDown || c is ComboBox || c is ListView) continue;
                    if (c is Label || c is ButtonBase || c is GroupBox || c is TabPage)
                    {
                        var ancestors = new List<string>();
                        for (var parent = c.Parent; parent != null && parent != host; parent = parent.Parent) ancestors.Insert(0, parent.GetType().Name);
                        findings.Add(new { group = definition.group, language, key = definition.group + "." + string.Join(".", ancestors) + "." + c.Name, control = c.Name, text = c.Text, visible = c.Visible, width = c.Width, height = c.Height });
                        if (Regex.IsMatch(c.Text, "[\u1ea0-\u1ef9\u0103\u0111\u01a1\u01b0]")) failures.Add(definition.group + ": Vietnamese text " + c.Name);
                        if (language == "en_US") englishCaptions[c] = c.Text;
                        else if (englishCaptions.TryGetValue(c, out var english) && c.Text == english && Regex.IsMatch(english, "[A-Za-z]{3}") && !Regex.IsMatch(english, "^(EXP|STR|INT|HP|MP|SP|NPC|ID|IP|FunSRO Bot|NavMesh|Zoom|FunSro|RSBot)[ :0-9%/]*$"))
                            failures.Add(definition.group + ": untranslated Arabic caption " + c.Name + " = " + english);
                    }
                    if (c is System.Windows.Forms.CheckBox cb)
                    {
                        checkCount++;
                        if (string.IsNullOrWhiteSpace(cb.Text)) failures.Add(definition.group + ": blank checkbox " + cb.Name);
                    }
                }
                if (!checks.Select(c => c.Checked).SequenceEqual(initialChecks)) failures.Add(definition.group + ": translation changed settings");
                if (definition.group == "FunSro.Map")
                {
                    var filter = (ComboBox)view.Controls.Find("comboViewType", true).Single();
                    foreach (string option in filter.Items)
                    {
                        var displayed = filter.GetItemText(option);
                        if (language == "ar_AR" && option != "COS" && displayed == option) failures.Add("Untranslated Map option " + option);
                    }
                }
                if (definition.group == "FunSro.Statistics")
                {
                    var list = Walk(view).OfType<ListView>().Single();
                    var rows = list.Items.Cast<ListViewItem>().Select(i => i.Text).ToArray();
                    if (checks.Length != 20 || rows.Length != 20) failures.Add("Statistics missing dynamic calculators: " + checks.Length + "/" + rows.Length);
                    if (rows.Any(string.IsNullOrWhiteSpace)) failures.Add("Statistics blank row");
                    if (!rows.Contains(language == "ar_AR" ? "الأهداف المهزومة" : "Targets defeated") ||
                        !rows.Contains(language == "ar_AR" ? "القتلات المنسوبة للشخصية" : "Player-credited kills")) failures.Add("Statistics counter labels lost");
                    float previousScale = 1F;
                    foreach (float scale in new[] { 1F })
                    {
                        Console.WriteLine("SCALE " + scale);
                        host.Scale(new SizeF(scale / previousScale, scale / previousScale));
                        previousScale = scale;
                        if (host.Visible) host.Update();
                        view.GetType().GetMethod("RefreshLocalization")?.Invoke(view, null);
                        using var image = new Bitmap(view.Width, view.Height);
                        view.DrawToBitmap(image, view.ClientRectangle);
                        image.Save(Path.Combine(output, $"Statistics-{language}-{scale:0.00}-runtime.png"));
                    }
                    host.Scale(new SizeF(1F / previousScale, 1F / previousScale));
                }
            }
            host.Close(); shown++;
        }
        // A missing/empty selected translation must resolve to English and report only its key.
        var fixture = Path.Combine(languages, "LocalizationFixture"); Directory.CreateDirectory(fixture);
        File.WriteAllText(Path.Combine(fixture, "en_US.rsl"), "Empty=\"English fallback\"\nOnlyEnglish=\"English only\"\n");
        File.WriteAllText(Path.Combine(fixture, "ar_AR.rsl"), "Empty=\"\"\n"); Kernel.Language = "ar_AR";
        if (LanguageManager.GetLangBySpecificKey("LocalizationFixture", "Empty") != "English fallback" ||
            LanguageManager.GetLangBySpecificKey("LocalizationFixture", "OnlyEnglish") != "English only" ||
            LanguageManager.GetLangBySpecificKey("LocalizationFixture", "Unknown") != "[Unknown]") failures.Add("English fallback failed");
        if (LanguageManager.GetLangOrDefault("MissingWithExplicitFallback", "Explicit English fallback") != "Explicit English fallback") failures.Add("Explicit fallback lost to missing-key marker");
        File.WriteAllText(Path.Combine(output, "runtime-localization.json"), JsonSerializer.Serialize(new { shown, checkCount, findings, failures, missingKeys = LanguageManager.MissingKeys }, new JsonSerializerOptions { WriteIndented = true }));
        foreach (var failure in failures) Console.WriteLine("FAIL " + failure);
        Console.WriteLine($"LOCALIZATION_RUNTIME views={shown}; checkbox-observations={checkCount}; failures={failures.Count}; physical-DPI=NOT_TESTED");
        Game.MediaPk2?.Dispose(); Game.DataPk2?.Dispose();
        return failures.Count == 0 ? 0 : 1;
    }
}
