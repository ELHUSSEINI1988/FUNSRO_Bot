using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FunSro.Core;
using FunSro.Core.Update;
using FunSro.Core.Components;
namespace InstanceProbe;
internal static class ProductBaselineProbe
{
 public static int Run(string[] args)
 {
  var release=Path.GetFullPath(args[0]);var output=Path.GetFullPath(args[1]);Directory.CreateDirectory(output);
  Kernel.OfflineMode=true;Kernel.UserPath=Path.Combine(output,"Synthetic");Directory.CreateDirectory(Kernel.UserPath);
  int checks=0;
  void Check(bool good,string label){if(!good)throw new Exception(label);checks++;Console.WriteLine("PASS "+label);}
  var order=new[]{"0.1.0-beta.1","0.1.0-beta.2","0.1.0-beta.10","0.1.0","0.1.1","0.2.0"};
  for(int i=1;i<order.Length;i++)Check(new ProductReleaseVersion(order[i]).CompareTo(new(order[i-1]))>0,"SemVer "+order[i]);
  try{new ProductReleaseVersion("0.1.0-beta.01");throw new Exception("accepted invalid");}catch(ArgumentException){Check(true,"Invalid prerelease rejected");}
  var data=Path.Combine(output,"UserData");Directory.CreateDirectory(data);
  File.WriteAllText(Path.Combine(data,"ChineseBow.rs"),"Training{15}\nSkills{952}\nLanguage{ar_AR}\n");
  File.WriteAllText(Path.Combine(data,"EuropeanWizard.rs"),"Training{30}\nSkills{10001}\nLanguage{en_US}\n");
  using var key=RSA.Create(2048);var store=new FunSroUpdateStore(Path.Combine(output,"Store"),key.ExportSubjectPublicKeyInfoPem(),"Beta");
  var zip=Path.Combine(output,"fixture.zip");
  var files=new Dictionary<string,string>{{"FunSRO Bot.exe","SYNTHETIC NONEXECUTABLE"},{"FunSro.Core.dll","SYNTHETIC CORE"}};
  using(var z=ZipFile.Open(zip,ZipArchiveMode.Create))foreach(var file in files){using var writer=new StreamWriter(z.CreateEntry(file.Key).Open());writer.Write(file.Value);}
  var manifest=new FunSroUpdateManifest{Version="0.1.0-beta.1",Channel="Beta",PackageBytes=new FileInfo(zip).Length,PackageSha256=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(zip))),Files=files.ToDictionary(f=>f.Key,f=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(f.Value)))),RequiredFiles=files.Keys.ToArray()};
  FunSroUpdatePointer Apply(Action<string,int,int> migration=null){var bytes=JsonSerializer.SerializeToUtf8Bytes(manifest);return store.ApplyLocal(bytes,key.SignData(bytes,HashAlgorithmName.SHA256,RSASignaturePadding.Pss),zip,data,"0.1.0-beta.0",migration);}
  var first=Apply();Check(store.VerifiedCurrent().Version=="0.1.0-beta.1","Signed baseline verified");
  manifest.Version="0.1.0-beta.2";
  try{Apply((_,_,_)=>throw new IOException("Synthetic failure"));throw new Exception("accepted migration");}catch(IOException){Check(store.VerifiedCurrent().Version==first.Version,"Failed update retains active baseline");}
  var next=Apply();Check(store.VerifiedCurrent().Version==manifest.Version,"Next beta activated");
  foreach(var file in new[]{"ChineseBow.rs","EuropeanWizard.rs"})Check(File.ReadAllBytes(Path.Combine(data,file)).SequenceEqual(File.ReadAllBytes(Path.Combine(next.UserDataPath,file))),"Settings unchanged "+file);
  var originalCore=File.ReadAllText(Path.Combine(first.ApplicationPath,"FunSro.Core.dll"));
  File.AppendAllText(Path.Combine(first.ApplicationPath,"FunSro.Core.dll"),"broken rollback");
  try{store.Rollback();throw new Exception("accepted broken rollback");}catch(CryptographicException){Check(store.Current().Version==next.Version,"Damaged rollback target rejected before pointer commit");}
  File.WriteAllText(Path.Combine(first.ApplicationPath,"FunSro.Core.dll"),originalCore);
  store.Rollback();Check(store.VerifiedCurrent().Version==first.Version,"Rollback app and config");
  File.WriteAllText(Path.Combine(first.ApplicationPath,"Extra.dll"),"unlisted");
  try{store.VerifiedCurrent();throw new Exception("accepted unlisted");}catch(InvalidDataException){Check(true,"Extra installed DLL rejected");}
  File.Move(Path.Combine(first.ApplicationPath,"Extra.dll"),Path.Combine(output,"rejected-extra.fixture"));
  File.AppendAllText(Path.Combine(first.ApplicationPath,"FunSro.Core.dll"),"tamper");
  try{store.VerifiedCurrent();throw new Exception("accepted tamper");}catch(CryptographicException){Check(true,"Tampered installed file rejected");}
  var languages=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Data","Languages","FunSro");Directory.CreateDirectory(languages);
  foreach(var lang in new[]{"en_US","ar_AR"}) File.Copy(Path.Combine(release,"Data","Languages","FunSro",lang+".rsl"),Path.Combine(languages,lang+".rsl"),true);
  var app=Assembly.LoadFrom(Path.Combine(release,"FunSro.dll"));
  using var releaseMetadata=System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(release,"release.json")));
  Check(app.GetCustomAttribute<AssemblyInformationalVersionAttribute>().InformationalVersion==releaseMetadata.RootElement.GetProperty("version").GetString(),"Built product informational version matches release metadata");
  using var view=(System.Windows.Forms.Form)Activator.CreateInstance(app.GetType("FunSro.Views.Main",true));
  var icon=(System.Windows.Forms.NotifyIcon)view.GetType().GetField("notifyIcon",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(view);
  foreach(var lang in new[]{"en_US","ar_AR"})
  {
   Kernel.Language=lang;view.GetType().GetMethod("RefreshTrayIdentity").Invoke(view,null);
   Check(icon.Text=="FunSRO Bot" && icon.BalloonTipTitle=="FunSRO Bot","Tray title/tooltip "+lang);
   Check(icon.BalloonTipText==(lang=="ar_AR"?"يعمل FunSRO Bot في منطقة الإعلام.":"FunSRO Bot is running in the system tray."),"NotifyIcon body "+lang);
  }
  Check(!store.NetworkEnabled,"Network disabled");
  Console.WriteLine("PRODUCT_BASELINE_PASS checks="+checks+"; synthetic signed updates; notification appearance NOT claimed");return 0;
 }
}
