using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using System.Windows.Forms;
using FunSro.Core;
using FunSro.Core.Components;
using FunSro.Core.Client.ReferenceObjects;
using FunSro.Core.Event;
namespace InstanceProbe;
internal static class ShoppingProfilesProbe
{
 public static int Run(string[] args)
 {
  ShopReferenceProbe.Run(args);
  ShoppingManager.ShoppingList=new Dictionary<RefShopGood,int>();ShoppingManager.SellFilter=new List<string>();ShoppingManager.StoreFilter=new List<string>();
  var assembly=Assembly.LoadFrom(Path.Combine(Path.GetFullPath(args[2]),"FunSro.Items.dll"));
  using var view=(Control)Activator.CreateInstance(assembly.GetType("FunSro.Items.Views.Main",true));
  using var host=new Form{Text="Synthetic shopping profile validation",Width=1000,Height=650};host.Controls.Add(view);view.Dock=DockStyle.Fill;Console.WriteLine("TRACE before host Show");host.Show();Console.WriteLine("TRACE before pump");Console.WriteLine("TRACE after host Show");int checks=0;
  void Check(bool ok,string text){if(!ok)throw new Exception(text);checks++;Console.WriteLine("PASS "+text);}
  void Load(string character,bool populated)
  {Console.WriteLine("TRACE load "+character);PlayerConfig.Load(character);Console.WriteLine("TRACE config loaded");PlayerConfig.SetArray("FunSro.Shopping.groupPotion",populated?new[]{"PACKAGE_ITEM_ETC_MP_POTION_05|928"}:Array.Empty<string>());
   PlayerConfig.SetArray("FunSro.Shopping.Sell",populated?new[]{"ONLY_A"}:Array.Empty<string>());PlayerConfig.SetArray("FunSro.Shopping.Store",populated?new[]{"STORE_A"}:Array.Empty<string>());PlayerConfig.SetArray("FunSro.Shopping.Pickup",populated?new[]{"PICK_A|True"}:Array.Empty<string>());PlayerConfig.Set("FunSro.Shopping.RepairGear",false);PlayerConfig.Save();Console.WriteLine("TRACE saved; firing character event");EventManager.FireEvent("OnLoadCharacter");}
  Load("SyntheticA",true);
  Check(ShoppingManager.ShoppingList.Count==1&&ShoppingManager.ShoppingList.Single().Value==928,"Character event loads actual shopping plan without OnEnterGame");
  Check(ShoppingManager.SellFilter.SequenceEqual(new[]{"ONLY_A"})&&ShoppingManager.StoreFilter.SequenceEqual(new[]{"STORE_A"}),"Character A filters exact");
  EventManager.FireEvent("OnLoadCharacter");
  Check(ShoppingManager.ShoppingList.Count==1&&ShoppingManager.SellFilter.Count==1&&ShoppingManager.StoreFilter.Count==1&&PickupManager.PickupFilter.Count==1,"Repeated load cannot duplicate filters or purchase entries");
  Load("SyntheticB",false);
  Check(ShoppingManager.ShoppingList.Count==0,"Empty B plan clears A purchases");
  Check(ShoppingManager.SellFilter.Count==0&&ShoppingManager.StoreFilter.Count==0&&PickupManager.PickupFilter.Count==0,"B never inherits A sell/store/pickup permissions");
  Load("SyntheticA",true);Check(ShoppingManager.ShoppingList.Single().Value==928,"A restored independently");
  Check(!ShoppingManager.RepairGear,"Repair preference loaded without enabling spending");host.Hide();
  Console.WriteLine("SHOPPING_PROFILES_PASS checks="+checks+"; real Offline Items control, synthetic profiles, owned GameData read-only, no packets");return 0;
 }
}


