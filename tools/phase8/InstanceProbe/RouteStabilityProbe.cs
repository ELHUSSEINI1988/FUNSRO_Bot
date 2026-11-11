using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using FunSro.Core;
using FunSro.Core.Client;
using FunSro.Core.Components;
using FunSro.Core.Objects;

namespace InstanceProbe;
internal static class RouteStabilityProbe
{
    public static int ProfileView(string[] args)
    {
        Kernel.OfflineMode = true; Kernel.UserPath = Path.GetFullPath(args[1]); Directory.CreateDirectory(Kernel.UserPath);
        ProfileManager.Add("SyntheticAreaView"); ProfileManager.SetSelectedProfile("SyntheticAreaView"); GlobalConfig.Load();
        Game.ReferenceManager = new ReferenceManager(); Kernel.Bot = new Bot();
        var type = Assembly.LoadFrom(Path.Combine(args[0], "FunSro.Training.dll")).GetType("FunSro.Training.Views.Main", true);
        using var view = (Control)Activator.CreateInstance(type);
        var walkback=view.Controls.Find("groupBoxWalkback",true).Single();
        var options=view.Controls.Find("returnOptions",true).Single();
        var autoRoute=view.Controls.Find("checkAutoRoute",true).Single();
        if(walkback.Height!=178||options.Height!=64||options.Controls.Find("checkAllowNpcTeleports",true).Length!=0||autoRoute.ContextMenuStrip?.Items.Count!=3)
            throw new Exception("Original walkback layout or advanced navigation setting access regressed");
        Console.WriteLine("PASS Original walkback layout restored; advanced settings retained off main panel");
        var load = type.GetMethod("OnLoadCharacter", BindingFlags.Instance | BindingFlags.NonPublic);
        int checks = 0;
        void Check(bool ok, string why) { if (!ok) throw new Exception(why); checks++; Console.WriteLine("PASS " + why); }
        string Text(string name) => view.Controls.Find(name, true).Single().Text;
        foreach (var item in new[] { ("A", 6434.4f, 890.6f, 15), ("B", 6473.1f, 750.7f, 30) })
        {
            PlayerConfig.Load("SyntheticArea" + item.Item1);
            var pos = new Position(item.Item2, item.Item3);
            PlayerConfig.Set("FunSro.Area.Region", (ushort)pos.Region.Id); PlayerConfig.Set("FunSro.Area.X", pos.XOffset);
            PlayerConfig.Set("FunSro.Area.Y", pos.YOffset); PlayerConfig.Set("FunSro.Area.Z", pos.ZOffset); PlayerConfig.Set("FunSro.Area.Radius", item.Item4);
            load.Invoke(view, null);
            Check(Text("txtXCoord") == item.Item2.ToString("0.0") && Text("txtYCoord") == item.Item3.ToString("0.0"), "Profile " + item.Item1 + " displays its own coordinates without previous engine area");
            Check(Text("txtRadius") == item.Item4.ToString() && PlayerConfig.Get<int>("FunSro.Area.Radius") == item.Item4, "Profile " + item.Item1 + " load cannot overwrite its radius through TextChanged");
            Check(Text("txtRegion") == pos.Region.Id.ToString(), "Profile " + item.Item1 + " displays its own region");
            PlayerConfig.Save();
        }
        PlayerConfig.Load("SyntheticAreaA"); load.Invoke(view, null);
        Check(Text("txtRadius") == "15", "Reload A restores A independently of B");
        PlayerConfig.Set("FunSro.Area.Radius", 27);
        type.GetMethod("OnSetTrainingArea", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(view, null);
        Check(Text("txtRadius") == "27" && PlayerConfig.Get<int>("FunSro.Area.Radius") == 27, "Apply area display is independent of event subscriber order");
        Console.WriteLine("PROFILE_AREA_PASS checks=" + checks); return 0;
    }

    public static int Recovery()
    {
        Kernel.OfflineMode = true; Game.ReferenceManager = new ReferenceManager(); Kernel.Bot = new Bot();
        var old = new Player(0) { InAction = true }; var pos = new Position(1000, 1000);
        old.Movement.Source = pos;
        typeof(Game).GetProperty("Player").SetValue(null, old); typeof(Game).GetProperty("Ready").SetValue(null, true);
        ScriptManager.Initialize();
        var move = ScriptManager.CommandHandlers.First(x => x.GetType().FullName == "FunSro.Core.Components.Scripting.Commands.MoveScriptCommand");
        ScriptManager.CommandHandlers.Clear(); ScriptManager.CommandHandlers.Add(move);
        var target = new Position(1020, 1000);
        var line = $"move {target.XOffset} {target.YOffset} 0 {target.Region.X} {target.Region.Y}";
        ScriptManager.Load(new[] { line, line }); Kernel.Bot.Running = true;
        var worker = Task.Run(() => ScriptManager.RunScript(false, false, true));
        int checks = 0;
        void Check(bool ok, string why) { if (!ok) throw new Exception(why); checks++; Console.WriteLine("PASS " + why); }
        Check(SpinWait.SpinUntil(() => move.IsBusy, 3000), "Actual move handler enters bounded preparation");
        typeof(Game).GetProperty("Ready").SetValue(null, false);
        Check(worker.Wait(3000), "Disconnect ends the actual movement worker without waiting indefinitely");
        Check(!move.IsBusy && !ScriptManager.Running && !ScriptManager.LastRunSucceeded, "Disconnect releases busy and does not report route success");
        Check(ScriptManager.Commands == null && ScriptManager.Cancellation.IsCancellationRequested, "Old script and cancellation context are discarded");
        var replacement = new Player(0); replacement.Movement.Source = new Position(2000, 1000);
        typeof(Game).GetProperty("Player").SetValue(null, replacement); typeof(Game).GetProperty("Ready").SetValue(null, true);
        ScriptManager.RunScript(false, false, true);
        Check(!ScriptManager.Running && ScriptManager.Commands == null, "Ready on replacement session never restarts old route");
        Check(!old.MoveTo(target, false), "Old player cannot submit movement to replacement session");
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        move.GetType().GetField("_walkingPlayer", flags).SetValue(move, old);
        move.GetType().GetField("_walkingProxy", flags).SetValue(move, Kernel.Proxy);
        move.GetType().GetField("_movementSubmitted", flags).SetValue(move, 1);
        move.Stop();
        Check((int)move.GetType().GetField("_movementSubmitted", flags).GetValue(move) == 0
            && move.GetType().GetField("_walkingPlayer", flags).GetValue(move) == null, "Synthetic accepted-old-waypoint Stop clears ownership without touching replacement player");
        ScriptManager.Load(new[] { line }); ScriptManager.RunScript(false, false, true);
        Check(!ScriptManager.LastRunSucceeded && !move.IsBusy && !ScriptManager.Running, "Reconnected location requires fresh preflight; old distant route refused");
        Console.WriteLine("ROUTE_RECOVERY_PASS checks=" + checks + "; Offline disconnect/preparation and synthetic accepted-waypoint ownership; no live disconnect"); return 0;
    }
}
