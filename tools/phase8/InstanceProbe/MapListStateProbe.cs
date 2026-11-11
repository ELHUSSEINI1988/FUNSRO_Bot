using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using FunSro.Core;
using FunSro.Core.Components;
namespace InstanceProbe;
internal static class MapListStateProbe
{
    public static int Run(string[] args)
    {
        Kernel.OfflineMode = true;
        Kernel.UserPath = Path.GetFullPath(args[1]); Directory.CreateDirectory(Kernel.UserPath);
        ProfileManager.Add("MapFixture"); ProfileManager.SetSelectedProfile("MapFixture"); GlobalConfig.Load();
        PlayerConfig.Load("SyntheticMap"); Kernel.Bot = new Bot();
        Assembly.LoadFrom(Path.Combine(AppContext.BaseDirectory, "SDUI.dll"));
        var type = Assembly.LoadFrom(Path.Combine(Path.GetFullPath(args[0]), "Data", "Plugins", "FunSro.Map.dll")).GetType("FunSro.Map.Views.Main", true);
        using var view = (Control)Activator.CreateInstance(type);
        var list = (ListView)view.Controls.Find("lvMonster", true).Single();
        var restore = type.GetMethod("RestoreMonsterListView", BindingFlags.Instance | BindingFlags.NonPublic);
        list.Items.Add("Synthetic monster"); list.Items.Add("Synthetic monster 2");
        foreach (var top in new[] { -1, 0, 999 })
        { restore.Invoke(view, new object[] { top, -1 }); Console.WriteLine("PASS native map list restore top=" + top); }
        list.Items.Clear(); restore.Invoke(view, new object[] { -1, 0 });
        Console.WriteLine("PASS emptied spawn list restore"); Console.WriteLine("TOTAL 4; Offline only, no game connection"); return 0;
    }
}
