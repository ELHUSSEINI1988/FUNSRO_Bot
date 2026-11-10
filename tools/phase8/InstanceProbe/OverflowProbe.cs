using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Drawing;
using System.Windows.Forms;
namespace InstanceProbe;
internal static class OverflowProbe
{
 public static int Run(string[] args)
 {
  var lib=Assembly.LoadFrom(Path.Combine(Path.GetFullPath(args[0]),"SDUI.dll"));
  var type=lib.GetType("SDUI.Controls.ProgressBar",true);
  int failures=0;
  foreach(var scenario in new[]{(name:"valid-high-health",value:5014999L,max:5014999L),(name:"valid-long-experience",value:long.MaxValue/2,max:long.MaxValue),(name:"experience-before-level-maximum",value:long.MaxValue,max:1L),(name:"invalid-negative",value:-10L,max:100L),(name:"zero-maximum",value:long.MaxValue,max:0L),(name:"over-maximum",value:1000000000L,max:100L)})
  {
   using var host=new Form();using var control=(Control)Activator.CreateInstance(type);host.Controls.Add(control);control.Size=new Size(400,25);
   type.GetProperty("Gradient").SetValue(control,new[]{Color.Green,Color.DarkGreen});
   type.GetProperty("Maximum").SetValue(control,scenario.max);type.GetProperty("Value").SetValue(control,scenario.value);
   using var bitmap=new Bitmap(400,25);using var graphics=Graphics.FromImage(bitmap);
   try{type.GetMethod("OnPaint",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(control,new object[]{new PaintEventArgs(graphics,control.ClientRectangle)});if((long)type.GetProperty("Value").GetValue(control)!=scenario.value) throw new Exception("Raw value modified");Console.WriteLine("PASS "+scenario.name+"; raw data unchanged");}
   catch(TargetInvocationException e){var error=e.InnerException;Console.WriteLine("REPRO "+scenario.name+" "+error.GetType().FullName+" "+error.Message+" HResult="+error.HResult);Console.WriteLine(error.StackTrace);failures++;}
  }
  return failures==0?0:1;
 }
}
