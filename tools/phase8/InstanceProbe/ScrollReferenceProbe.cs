using System;
using System.IO;
using System.Text;
using System.ComponentModel;
using FunSro.Core;
using FunSro.Core.Client;
using FunSro.Core.Components;
namespace InstanceProbe;
internal static class ScrollReferenceProbe
{
    public static int Run(string[] args)
    {
        Kernel.OfflineMode = true; Kernel.UserPath = Path.GetFullPath(args[1]); Directory.CreateDirectory(Kernel.UserPath);
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        ProfileManager.Add("ScrollReference"); ProfileManager.SetSelectedProfile("ScrollReference"); GlobalConfig.Load();
        GlobalConfig.Set("FunSro.SilkroadDirectory", Path.GetFullPath(args[0])); Game.ClientType = GameClientType.Rigid;
        Game.ReferenceManager = new ReferenceManager();
        if (!Game.InitializeArchiveFiles()) throw new Exception("Cannot open owned archive read-only");
        using var worker = new BackgroundWorker { WorkerReportsProgress = true }; Game.ReferenceManager.Load(9, worker);
        foreach (uint id in new uint[] { 24640, 41132, 24288, 24290 })
        {
            var item = Game.ReferenceManager.ItemData[id];
            Console.WriteLine($"id={id}; code={item.CodeName}; type={item.TypeID1}/{item.TypeID2}/{item.TypeID3}/{item.TypeID4}; requirements={item.ReqLevelType1}:{item.ReqLevel1},{item.ReqLevelType2}:{item.ReqLevel2},{item.ReqLevelType3}:{item.ReqLevel3},{item.ReqLevelType4}:{item.ReqLevel4}");
        }
        foreach (var item in Game.ReferenceManager.ItemData.Values)
        if (item.CodeName == "ITEM_ETC_E051123_AGILITY_SCROLL" || item.CodeName == "ITEM_ETC_E051123_HIT_SCROLL")
        { var skill=Game.ReferenceManager.GetRefSkill(item.Desc1); Console.WriteLine($"scroll={item.CodeName}; id={item.ID}; desc={item.Desc1}; skill={skill?.ID}; preparing={skill?.Action_PreparingTime}; casting={skill?.Action_CastingTime}; duration={skill?.Action_ActionDuration}; reuse={skill?.Action_ReuseDelay}"); }
        Console.WriteLine("READ_ONLY_NO_ITEM_USE"); return 0;
    }
}
