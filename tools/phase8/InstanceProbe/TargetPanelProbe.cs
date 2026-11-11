using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Drawing;
using System.Windows.Forms;
using FunSro.Core;
using FunSro.Core.Components;
using FunSro.Core.Objects;
using FunSro.Core.Objects.Spawn;
using FunSro.Core.Client;
using FunSro.Core.Client.ReferenceObjects;

namespace InstanceProbe;
internal static class TargetPanelProbe
{
    public static int Run(string[] args)
    {
        Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
        Kernel.OfflineMode = true; Kernel.UserPath = Path.GetFullPath(args[1]); Directory.CreateDirectory(Kernel.UserPath);
        ProfileManager.Add("SyntheticTarget"); ProfileManager.SetSelectedProfile("SyntheticTarget"); GlobalConfig.Load();
        Game.ReferenceManager = new ReferenceManager();
        var application = Assembly.LoadFrom(Path.Combine(args[0], "FunSro.dll"));
        var type = application.GetType("FunSro.Views.Controls.Entity", true);
        Kernel.Bot = new Bot();
        using var entity = (Control)Activator.CreateInstance(type);
        using var host = new Form { Text = "FunSRO target panel - OFFLINE", Width = 420, Height = 420 };
        host.Controls.Add(entity); entity.Dock = DockStyle.Top; host.Show();
        var name = entity.Controls.Find("lblEntityName", true).Single();
        var hp = entity.Controls.Find("progressHP", true).Single();
        var rarity = entity.Controls.Find("lblType", true).Single(); int checks = 0;
        void Check(bool pass, string text) { if(!pass) throw new Exception(text); checks++; Console.WriteLine("PASS " + text); }
        using (var actual = (Form)Activator.CreateInstance(application.GetType("FunSro.Views.Main",true)))
        {
            var actualTarget=actual.Controls.Find("entity1",true).Single();
            var actualPets=actual.Controls.Find("cosController",true).Single();
            Check(actualTarget.MinimumSize.Height>=actualTarget.LogicalToDeviceUnits(104),"Actual Main constructor restores target minimum after Designer assignments");
            Check(actualPets.Height>=actualPets.LogicalToDeviceUnits(170) && !actualPets.AutoSize,"Actual Main constructor prevents pet panel AutoSize clipping");
            var custom=actual.Controls.Find("pSidebarCustom",true).Single();
            Check(custom.Dock==DockStyle.Fill,"Actual minimap container fills remaining space instead of overlapping at fixed y132");
        }
        foreach(var scale in new[] { 1f, 1.25f, 1.5f })
        {
            entity.Width = (int)(260 * scale); entity.Height = (int)(104 * scale); entity.PerformLayout();
            Check(!name.Bounds.IntersectsWith(hp.Bounds) && !hp.Bounds.IntersectsWith(rarity.Bounds), "Target rows do not overlap at synthetic scale " + scale);
            Check(hp.Right <= entity.ClientSize.Width && rarity.Bottom <= entity.ClientSize.Height, "Target rows fit at synthetic scale " + scale);
        }
        type.GetMethod("OnSelectEntity", BindingFlags.Instance|BindingFlags.NonPublic).Invoke(entity,new object[]{new SpawnedPlayer(0){Name="Synthetic long character name — اسم تجريبي طويل"}});
        Check(name.Text.Contains("Synthetic"), "Target change renders actual player name");
        Game.ReferenceManager.CharacterData[1] = new RefObjChar { MaxHealth = 100, CodeName = "SYNTHETIC" };
        var monster = new SpawnedMonster(1) { UniqueId = 9, Health = 0 };
        typeof(Game).GetProperty("SelectedEntity").SetValue(null,monster);
        type.GetMethod("OnUpdateEntityHp", BindingFlags.Instance|BindingFlags.NonPublic).Invoke(entity,new object[]{monster});
        Check((long)hp.GetType().GetProperty("Value").GetValue(hp)==0,"Dead monster HP remains zero, never 100 percent");
        type.GetMethod("Clear", BindingFlags.Instance|BindingFlags.NonPublic).Invoke(entity,null);
        Check(!string.IsNullOrWhiteSpace(name.Text) && (long)hp.GetType().GetProperty("Value").GetValue(hp)==0,"No target clears name/HP state safely");
        var petType=application.GetType("FunSro.Views.Controls.Cos.CosController",true);
        using var pets=(Control)Activator.CreateInstance(petType);
        var body=pets.Controls.Find("panel",true).Single(); pets.Visible=true; host.Controls.Add(pets); pets.Dock=DockStyle.Top; pets.PerformLayout();
        Check(body.Height>=65,"Pet details have room for name and HP rows");
        var mapAssembly=Assembly.LoadFrom(Path.Combine(args[0],"FunSro.Map.dll"));
        var mapType=mapAssembly.GetType("FunSro.Map.Views.Main",true); using var map=(Control)Activator.CreateInstance(mapType);
        host.Controls.Add(map); map.CreateControl(); var list=(ListView)map.Controls.Find("lvMonster",true).Single();
        var old=list.Items.Add("Attached before paint");
        mapType.GetMethod("AddGridItem",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(map,new object[]{"Replacement","Synthetic",(byte)1,new Position(1000,1000)});
        Check(list.Items.Count==1 && ReferenceEquals(old.ListView,list),"Paint row collection never detaches currently accessible item");
        mapType.GetMethod("QueueMonsterRows",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(map,null);
        Check(ReferenceEquals(old.ListView,list),"Refresh is deferred until paint/input completes");
        Application.DoEvents();
        Check(list.Items.Count==1 && list.Items[0].Text=="Replacement", "Deferred snapshot attaches replacement rows");
        host.Controls.Remove(map); map.Dispose();
        if(args.Length>2 && int.TryParse(args[2],out var hold))
        {var end=Environment.TickCount64+Math.Clamp(hold,0,60)*1000;while(Environment.TickCount64<end){Application.DoEvents();System.Threading.Thread.Sleep(30);}}
        Console.WriteLine("TARGET_PANEL_PASS checks="+checks+"; Offline only; physical DPI not tested; exact beta.2 click race not reproduced"); return 0;
    }
}
