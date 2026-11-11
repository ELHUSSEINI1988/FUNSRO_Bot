using System;
using System.IO;
using System.Text;
using System.Linq;
using System.ComponentModel;
using FunSro.Core;
using FunSro.Core.Client;
using FunSro.Core.Components;
namespace InstanceProbe;
internal static class ShopReferenceProbe
{
 public static int Run(string[] args)
 {
  Kernel.OfflineMode=true;Kernel.UserPath=Path.GetFullPath(args[1]);Directory.CreateDirectory(Kernel.UserPath);
  Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);ProfileManager.Add("ShopReference");ProfileManager.SetSelectedProfile("ShopReference");GlobalConfig.Load();
  GlobalConfig.Set("FunSro.SilkroadDirectory",Path.GetFullPath(args[0]));Game.ClientType=GameClientType.Rigid;Game.ReferenceManager=new ReferenceManager();
  if(!Game.InitializeArchiveFiles())throw new Exception("Owned archive unavailable");
  using var worker=new BackgroundWorker{WorkerReportsProgress=true};Game.ReferenceManager.Load(9,worker);
  var item=Game.ReferenceManager.ItemData[15];Console.WriteLine($"ITEM id=15;name={item.GetRealName()};code={item.CodeName};max={item.MaxStack};type={item.TypeID1}/{item.TypeID2}/{item.TypeID3}/{item.TypeID4}");
  var group=Game.ReferenceManager.GetRefShopGroup("NPC_CH_POTION");var goods=Game.ReferenceManager.GetRefShopGoods(group);
  foreach(var good in goods.Where(g=>Game.ReferenceManager.GetRefPackageItem(g.RefPackageItemCodeName)?.RefItemCodeName==item.CodeName))
  {Console.WriteLine($"GOOD package={good.RefPackageItemCodeName};tab={Game.ReferenceManager.GetRefShopGoodTabIndex("NPC_CH_POTION",good)};slot={good.SlotIndex}");
   if(Game.MediaPk2.TryGetFile(@"server_dep\silkroad\textdata\refpricepolicyofitem.txt",out var file))
    foreach(var line in file.ReadAllText().Split('\n')) { var value=line.Trim(); if(value.Contains(good.RefPackageItemCodeName))Console.WriteLine("PRICE_TABLE "+value); if(value.EndsWith(".txt",StringComparison.OrdinalIgnoreCase)&&!value.Contains("..")&&Game.MediaPk2.TryGetFile(@"server_dep\silkroad\textdata\"+value,out var table)) foreach(var row in table.ReadAllText().Split('\n').Where(r=>r.Contains(good.RefPackageItemCodeName)))Console.WriteLine("PRICE_TABLE "+row.Trim()); }
  }
  Console.WriteLine("REFERENCE_ONLY_NO_PURCHASE");return 0;
 }
}



