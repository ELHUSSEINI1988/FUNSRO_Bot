using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace FunSro.Core.Components;

using LangDict = Dictionary<string, string>;

public class LanguageManager
{
    private static string LanguagePath => Path.Combine(Kernel.BasePath, "Data", "Languages");

    // Every shipped assembly that owns translations has a pack directory. A package that drops
    // one of them still starts, but loses all text for that plugin; treat it as a release defect.
    private static readonly string[] RequiredLanguageGroups =
    {
        "FunSro", "FunSro.Alchemy", "FunSro.Chat", "FunSro.CommandCenter", "FunSro.Default",
        "FunSro.General", "FunSro.Inventory", "FunSro.Items", "FunSro.Log", "FunSro.Lure",
        "FunSro.Map", "FunSro.Party", "FunSro.Protection", "FunSro.Quest", "FunSro.ServerInfo",
        "FunSro.Skills", "FunSro.Statistics", "FunSro.Trade", "FunSro.Training",
    };

    /// <summary>
    ///     Parsed language values
    /// </summary>
    private static readonly ConcurrentDictionary<string, LangDict> _values = new();
    private static readonly ConcurrentDictionary<(string Group, string Language), LangDict> _packs = new();
    private static readonly ConcurrentDictionary<string, string> _literalKeys = new(StringComparer.Ordinal);
    private sealed record RenderedText(string Key, string English, object[] Arguments);
    private static readonly ConcurrentDictionary<string, RenderedText> _rendered = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, string> _literalDefaults = new(StringComparer.Ordinal);
    private static readonly HashSet<string> _missing = new(StringComparer.Ordinal);

    // Keys only: never include user values, paths, credentials or formatted arguments.
    public static string[] MissingKeys { get { lock (_missing) return _missing.ToArray(); } }
    private static void ReportMissing(string group, string key)
    {
        var id = group + ":" + key;
        lock (_missing)
            if (_missing.Add(id)) Log.Warn("[Localization] Missing translation key: " + id + "; fallback=en_US");
    }

    private static LangDict LoadValues(string group, string language)
    {
        var english = Path.Combine(LanguagePath, group, "en_US.rsl");
        var values = File.Exists(english) ? ParseLanguageFile(english) : new LangDict();
        var selected = Path.Combine(LanguagePath, group, language + ".rsl");
        if (!File.Exists(selected)) { ReportMissing(group, "LanguagePack." + language); return values; }
        var selectedValues = ParseLanguageFile(selected);
        if (!string.Equals(language, "en_US", StringComparison.OrdinalIgnoreCase))
            foreach (var key in values.Keys)
                if (!selectedValues.TryGetValue(key, out var translated) || string.IsNullOrWhiteSpace(translated)) ReportMissing(group, key);
        foreach (var pair in selectedValues)
            if (!string.IsNullOrWhiteSpace(pair.Value)) values[pair.Key] = pair.Value;
            else ReportMissing(group, pair.Key);
        return values;
    }

    /// <summary>
    ///     Get all menu items
    /// </summary>
    /// <param name="menuItem">The toolstrip menu item</param>
    /// <returns></returns>
    private static List<ToolStripMenuItem> GetAllMenuItems(ToolStripMenuItem menuItem)
    {
        var collection = new List<ToolStripMenuItem> { menuItem };
        foreach (ToolStripMenuItem item in menuItem.DropDownItems)
            collection.AddRange(GetAllMenuItems(item));

        return collection;
    }

    /// <summary>
    ///     Parse the language file
    /// </summary>
    /// <param name="file">The language file</param>
    /// <returns>Parsed language strings</returns>
    public static LangDict ParseLanguageFile(string file)
    {
        var languages = new LangDict();
        var lines = File.ReadAllLines(file);

        foreach (var line in lines)
        {
            var trimmedLine = line.Trim();
            if (string.IsNullOrEmpty(trimmedLine) || !trimmedLine.Contains("="))
                continue;

            var parts = trimmedLine.Split(new[] { '=' }, 2);
            if (parts.Length < 2)
                continue;

            var key = parts[0].Trim();
            var value = parts[1].Trim().Trim('"');

            value = value
                .Replace("\\r\\n", "\r\n") // CRLF
                .Replace("\\n", "\n") // LF
                .Replace("\\r", "\r"); // CR

            if (!languages.ContainsKey(key))
            {
                languages[key] = value;
            }
        }

        return languages;
    }

    /// <summary>
    ///     Compare between controls ang languages strings if there have any missing complete and write to language file
    /// </summary>
    /// <param name="file">The language file path</param>
    /// <param name="controls">The controls</param>
    /// <param name="languages">the parsed languages list</param>
    private static void CheckMissings(string file, string header, Control main, LangDict languages)
    {
        var contents = new List<string>();

        foreach (Control control in main.Controls)
        {
            var headerEx = $"{header}.{control.Parent.GetType().Name}";
            if (control is ToolStrip toolStrip)
            {
                var menuItems = new List<ToolStripItem>();
                foreach (var menuItem in toolStrip.Items.OfType<ToolStripMenuItem>())
                    menuItems.AddRange(GetAllMenuItems(menuItem));

                foreach (var item in menuItems)
                {
                    if (string.IsNullOrEmpty(item.Name) || string.IsNullOrEmpty(item.Text))
                        continue;

                    var menuItemCheckName = $"{headerEx}.{item.Name}";
                    if (!languages.ContainsKey(menuItemCheckName))
                    {
                        contents.Add($"{menuItemCheckName}=\"{item.Text}\"");

                        languages[item.Name] = item.Text;
                    }
                }
            }

            if (control is ToolStrip)
                continue;

            CheckMissings(file, headerEx, control, languages);

            if (
                !(control is Label)
                && !(control is GroupBox)
                && !(control is ButtonBase)
                && !(control is TabControl)
                && !(control is TabPage)
                && !(control is ToolStrip)
            )
                continue;

            if (string.IsNullOrEmpty(control.Name) || string.IsNullOrEmpty(control.Text))
                continue;

            var checkName = $"{headerEx}.{control.Name}";
            if (!languages.ContainsKey(checkName))
            {
                contents.Add($"{checkName}=\"{control.Text}\"");

                languages[control.Name] = control.Text;
            }
        }

        if (contents.Count > 0)
            File.AppendAllLines(file, contents);
    }

    /// <summary>
    ///     Resolves the language pack group (folder name and key prefix) for an assembly.
    ///     The group is the assembly name itself, for example <c>FunSro.Core</c> or <c>FunSro.Alchemy</c>.
    /// </summary>
    /// <param name="assemblyName">The assembly name</param>
    private static string GetLanguageGroup(string assemblyName)
    {
        return assemblyName;
    }

    /// <summary>
    ///     Get language value
    /// </summary>
    /// <param name="key">The key</param>
    public static string GetLang(string key)
    {
        var trace = new StackTrace();

        var parent = string.Empty;
        for (var i = 0; i < trace.FrameCount; i++)
        {
            parent = Path.GetFileNameWithoutExtension(trace.GetFrame(i).GetMethod().Module.Name);
            if (parent != "FunSro.Core")
                break;
        }

        parent = GetLanguageGroup(parent);

        return GetLangBySpecificKey(parent, key);
    }

    /// <summary>
    ///     Get language value
    /// </summary>
    /// <param name="key">The key</param>
    public static string GetLang(string key, params object[] args)
    {
        return string.Format(GetLang(key), args);
    }

    /// <summary>
    ///     Get language value and fall back to <paramref name="fallback" /> when the key cannot be
    ///     resolved (missing language pack, missing key or empty translation).
    /// </summary>
    /// <param name="key">The key</param>
    /// <param name="fallback">The value to return when the translation is empty</param>
    public static string GetLangOrDefault(string key, string fallback)
    {
        var value = GetLang(key);

        return string.IsNullOrWhiteSpace(value) || value == "[" + key + "]" ? fallback : value;
    }

    /// <summary>
    ///     Get language value
    /// </summary>
    /// <param name="key">The key</param>
    /// <param name="default">The default value that will be returned if the translation could not be found</param>
    public static string GetLangBySpecificKey(string parent, string key, string @default = "")
    {
        parent = GetLanguageGroup(parent);
        var language = Kernel.Language ?? "en_US";
        var values = _packs.GetOrAdd((parent, language), p => LoadValues(p.Group, p.Language));
        _values[parent] = values;
        if (values.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value)) return value;
        ReportMissing(parent, key);
        return string.IsNullOrWhiteSpace(@default) ? "[" + key + "]" : @default;
    }

    /// <summary>
    ///     Translate the control
    /// </summary>
    /// <param name="view">The control view</param>
    /// <param name="language">The language code, for example <c>en_US</c></param>
    public static void Translate(Control view, string language = "en_US")
    {
        var type = view.GetType();

        var assembly = type.Assembly.GetName().Name;
        var languageGroup = GetLanguageGroup(assembly);

        var values = LoadValues(languageGroup, language);

        _values[assembly] = values;
        _packs[(assembly, language)] = values;

        view.RightToLeft = language.StartsWith("ar", StringComparison.OrdinalIgnoreCase) ? RightToLeft.Yes : RightToLeft.No;
        ApplyDirection(view);
        TranslateControls(values, view, languageGroup, languageGroup);
    }

    private static void ApplyDirection(Control parent)
    {
        foreach (Control control in parent.Controls)
        {
            // Preserve LTR for values/paths/IDs, without mirroring absolute plugin geometry.
            if (control is TextBoxBase || control is NumericUpDown || control is ListView)
                control.RightToLeft = RightToLeft.No;
            if (control is Label label) label.AutoEllipsis = true;
            ApplyDirection(control);
        }
    }

    public static bool TryResolveControlText(Dictionary<string, string> values, string key, out string text)
    {
        if (values.TryGetValue(key, out text) && !string.IsNullOrWhiteSpace(text)) return true;
        // Older packs describe a previous container hierarchy. Only use an unambiguous same-form suffix.
        var parts = key.Split('.');
        if (System.Text.RegularExpressions.Regex.IsMatch(parts[parts.Length - 1], "^(label|groupBox|panel|button|tabPage)[0-9]+$"))
        { text = null; return false; }
        var suffix = "." + parts[parts.Length - 1];
        int mainIndex = Array.IndexOf(parts, "Main");
        var formPrefix = string.Join(".", parts.Take(mainIndex >= 0 ? mainIndex + 1 : Math.Min(3, parts.Length - 1))) + ".";
        var matches = values.Where(p => p.Key.StartsWith(formPrefix, StringComparison.Ordinal) && p.Key.EndsWith(suffix, StringComparison.Ordinal)).ToArray();
        if (matches.Length == 1) { text = matches[0].Value; return true; }
        text = null;
        return false;
    }

    private static void TranslateControls(LangDict values, Control view, string header, string assemblyGroup)
    {
        foreach (Control control in view.Controls)
        {
            var owner = control.GetType().Assembly.GetName().Name;
            // A host contains plugin UserControls; each plugin owns its own dictionary and translation pass.
            if (control is UserControl && owner.StartsWith("FunSro", StringComparison.Ordinal) && owner != assemblyGroup)
                continue;
            var headerEx = $"{header}.{control.Parent.GetType().Name}";

            string translatedText;

            if (control is ToolStrip strip)
            {
                foreach (var toolStripItem in strip.Items.OfType<ToolStripMenuItem>())
                {
                    var subItems = GetAllMenuItems(toolStripItem);
                    foreach (var subMenuItem in subItems)
                        if (TryResolveControlText(values, $"{headerEx}.{subMenuItem.Name}", out translatedText))
                            if (!string.IsNullOrWhiteSpace(translatedText))
                                subMenuItem.Text = translatedText;
                }

                continue;
            }

            if (TryResolveControlText(values, $"{headerEx}.{control.Name}", out translatedText))
            {
                if (!string.IsNullOrWhiteSpace(translatedText)) control.Text = translatedText;
            }
            else if (control is Label || control is ButtonBase || control is GroupBox || control is TabPage)
                control.Text = TranslateRenderedText(control.Text);

            if (control is ListView list)
            {
                for (int i = 0; i < list.Columns.Count; i++)
                {
                    var column = list.Columns[i];
                    if (TryResolveControlText(values, $"{assemblyGroup}.Columns.{column.Name}", out var caption) ||
                        TryResolveControlText(values, $"{assemblyGroup}.Columns.{list.Name}.{i}", out caption))
                    {
                        column.Text = caption;
                        if (column.Width > 0) column.Width = Math.Max(column.Width, TextRenderer.MeasureText(caption, list.Font).Width + 20);
                    }
                }
                foreach (ListViewGroup group in list.Groups)
                    if (TryResolveControlText(values, $"{assemblyGroup}.Groups.{group.Name}", out var caption)) group.Header = caption;
            }
            TranslateControls(values, control, headerEx, assemblyGroup);
        }
    }

    public static void TranslateMenu(ToolStrip menu, string group)
    {
        if (!_values.TryGetValue(group, out var values)) return;
        foreach (var root in menu.Items.OfType<ToolStripMenuItem>())
            foreach (var item in GetAllMenuItems(root))
                if (values.TryGetValue(group + ".Main." + item.Name, out var text) && !string.IsNullOrWhiteSpace(text)) item.Text = text;
    }

    // Shared presentation strings; internal configuration names/IDs are never translated.
    public static string Text(string key, string english, params object[] arguments)
    {
        var template = GetLangBySpecificKey("FunSro.Default", key, english);
        if (arguments.Length == 0)
        {
            _literalDefaults[key] = english;
            _literalKeys[english] = key;
            _literalKeys[template] = key;
            return template;
        }
        var rendered = string.Format(template, arguments);
        if (_rendered.Count > 512) _rendered.Clear(); // Bounded presentation cache; never written to diagnostics.
        _rendered[rendered] = new RenderedText(key, english, (object[])arguments.Clone());
        return rendered;
    }

    public static string TranslateRenderedText(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        if (_rendered.TryGetValue(text, out var formatted)) return Text(formatted.Key, formatted.English, formatted.Arguments);
        if (_literalKeys.TryGetValue(text, out var key)) return Text(key, _literalDefaults.TryGetValue(key, out var original) ? original : text);
        // A stored status can be a translated prefix plus a separately translated error.
        var prefix = _literalKeys.Keys.Where(k => k.Length > 8 && k.Length < text.Length && char.IsWhiteSpace(k[k.Length - 1]) && text.StartsWith(k, StringComparison.Ordinal)).OrderByDescending(k => k.Length).FirstOrDefault();
        return prefix == null ? text : Text(_literalKeys[prefix], _literalDefaults[_literalKeys[prefix]]) + TranslateRenderedText(text.Substring(prefix.Length));
    }

    /// <summary>
    ///     Validates the complete language resource layout below <paramref name="basePath" />.
    ///     Returns an empty list when the installation is complete. Used by startup and by the
    ///     release gate, so a package can never be considered valid while a pack is missing.
    /// </summary>
    public static IReadOnlyList<string> ValidateResourceLayout(string basePath)
    {
        var problems = new List<string>();
        var root = Path.Combine(basePath, "Data", "Languages");
        var languages = ParseLanguageList(Path.Combine(root, "langs.rsl"), problems);
        ValidateLanguagePacks(root, languages.Keys, problems);
        return problems;
    }

    private static LangDict ParseLanguageList(string filePath, List<string> problems)
    {
        var languages = new LangDict(StringComparer.Ordinal);
        if (!File.Exists(filePath))
        {
            problems.Add("Missing language list file: " + filePath);
            return languages;
        }

        string[] lines;
        try
        {
            lines = File.ReadAllLines(filePath);
        }
        catch (Exception ex)
        {
            problems.Add("Cannot read language list " + filePath + ": " + ex.Message);
            return languages;
        }

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal) || line.StartsWith(";", StringComparison.Ordinal))
                continue;

            var separator = line.IndexOf(':');
            if (separator <= 0 || separator == line.Length - 1)
            {
                problems.Add($"{filePath}:{i + 1}: expected 'language:DisplayName'");
                continue;
            }

            var code = line.Substring(0, separator).Trim();
            var name = line.Substring(separator + 1).Trim();
            if (!System.Text.RegularExpressions.Regex.IsMatch(code, "^[A-Za-z]{2,3}_[A-Za-z]{2,4}$"))
            {
                problems.Add($"{filePath}:{i + 1}: invalid language code '{code}'");
                continue;
            }

            if (!languages.TryAdd(code, name))
                problems.Add($"{filePath}:{i + 1}: duplicate language code '{code}'");
        }

        if (languages.Count == 0)
            problems.Add("Language list is empty: " + filePath);
        if (!languages.ContainsKey("en_US"))
            problems.Add("Language list does not declare the en_US fallback: " + filePath);
        return languages;
    }

    private static void ValidateLanguagePacks(string root, IEnumerable<string> languages, List<string> problems)
    {
        if (!Directory.Exists(root))
        {
            problems.Add("Missing language directory: " + root);
            return;
        }

        var declared = new HashSet<string>(languages, StringComparer.Ordinal);
        foreach (var group in RequiredLanguageGroups)
        {
            var directory = Path.Combine(root, group);
            if (!Directory.Exists(directory))
            {
                problems.Add("Missing language pack directory: " + directory);
                continue;
            }

            var fallback = Path.Combine(directory, "en_US.rsl");
            if (!File.Exists(fallback) || new FileInfo(fallback).Length == 0)
            {
                problems.Add("Missing or empty en_US fallback: " + fallback);
                continue;
            }

            foreach (var file in Directory.EnumerateFiles(directory, "*.rsl"))
            {
                var name = Path.GetFileName(file);
                var match = System.Text.RegularExpressions.Regex.Match(name, "^([A-Za-z]{2,3}_[A-Za-z]{2,4})\\.rsl$");
                if (!match.Success)
                {
                    problems.Add("Unexpected language file name: " + file);
                    continue;
                }

                var code = match.Groups[1].Value;
                if (!declared.Contains(code))
                    problems.Add("Language pack is not declared in langs.rsl: " + file);

                try
                {
                    if (!File.ReadAllLines(file).Any(l => l.Contains('=') && l.Trim().Length > 1))
                        problems.Add("Language pack has no key=value entries: " + file);
                }
                catch (Exception ex)
                {
                    problems.Add("Cannot read language pack " + file + ": " + ex.Message);
                }
            }
        }
    }

    public static Dictionary<string, string> GetLanguages()
    {
        var root = LanguagePath;
        var filePath = Path.Combine(root, "langs.rsl");
        var problems = new List<string>();
        var languages = ParseLanguageList(filePath, problems);
        ValidateLanguagePacks(root, languages.Keys, problems);
        if (problems.Count > 0)
            FailStartup(problems);

        return languages;
    }

    private static void FailStartup(List<string> problems)
    {
        try
        {
            File.AppendAllText(
                Path.Combine(Kernel.BasePath, "boot-error.log"),
                DateTime.UtcNow.ToString("O") + " [Localization] Missing required language resources:"
                + Environment.NewLine + string.Join(Environment.NewLine, problems.Select(p => " - " + p))
                + Environment.NewLine);
        }
        catch (Exception ex)
        {
            problems.Add("Could not write boot-error.log: " + ex.Message);
        }

        Log.Warn("[Localization] Resource validation failed: " + string.Join(" | ", problems));
        MessageBox.Show(
            "FunSRO Bot cannot start because its language resources are missing or unreadable."
            + Environment.NewLine + Environment.NewLine
            + string.Join(Environment.NewLine, problems.Select(p => " - " + p))
            + Environment.NewLine + Environment.NewLine
            + "Installation directory:" + Environment.NewLine + Kernel.BasePath,
            "FunSRO Bot - Missing language resources",
            MessageBoxButtons.OK,
            MessageBoxIcon.Error);
        Environment.Exit(1);
    }
}
