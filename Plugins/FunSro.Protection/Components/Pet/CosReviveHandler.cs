using System;
using FunSro.Core.Event;
namespace FunSro.Protection.Components.Pet;
public class CosReviveHandler
{
 public static void Initialize()
 {
  // Re-evaluate asynchronously through the shared single-flight coordinator.
  // The old five-second blocking delay could outlive Stop or the owning session.
  EventManager.SubscribeEvent("OnUpdateInventoryItem",new Action<byte>(_=>AutoSummonAttackPet.Evaluate()));
 }
}
