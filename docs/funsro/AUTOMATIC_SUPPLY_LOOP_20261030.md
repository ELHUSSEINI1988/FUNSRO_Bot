# ExpBase automatic supply loop — 2026-10-30

Status: automatic low-supply return, one purchase, Reverse and Training resume **LIVE PASS**. Current-camp combat and general Stable acceptance remain unproven. Product remains 0.1.0-beta.3, engine 2.11.1.2.

## Actual live evidence

Independent private profile: ExpBase_LoopValidation. MP threshold 927 with actual stock 927 deliberately exercises the native return predicate without exhausting supplies. Desired stock 928; Ref15 / PACKAGE_ITEM_ETC_MP_POTION_05 / NPC_CH_POTION tab0 slot9 / maximum stack2000. Sale, storage transfer, repair and pet transfer disabled. No manual Return or Reverse issued in the accepted cycle.

- 18:44:19 automatic low-MP return detected. Warning emitted twice, but inventory proves only one scroll consumed.
- 18:44:35 town script loaded; 18:44:41 storage queried without item transfer; existing vendor sequence traversed.
- 18:46:02 purchase item update; MP total927 →928.
- 18:46:25 automatic Reverse; 18:46:28 teleport completed and Training resumed.
- 18:50:49 explicit UI Stop; Ready retained. Native UI subsequently shows START BOT, ExpBase lv50, HP5984/5984, MP1911/1911.

Authoritative inventory snapshots compared by ItemID totals, not slot alone: Ref15 +1, Ref24640 Return44→43, Ref41132 Reverse2→1. All other recorded inventory totals unchanged; 43 occupied slots before/after. MP stack moved from slot25 to29 during merge. Gold2,027,280→2,026,200: actual debit1080. Reference price table says900; reason for difference is NOT established. Do not infer a tax or a second purchase.

Evidence: artifacts/AutomaticLoop/{cycle-events.txt,inventory-snapshots.txt,inventory-delta.json,automatic-cycle-stopped.jpg}. Private raw account settings are not distribution inputs.

Earlier cycle18:08:42→18:09:57 returned/resumed but did not purchase. It is retained as a failed replenishment test, not an accepted result; Stop18:12:14.

## Proven defects and focused correction

Items loaded settings only on OnEnterGame, while native profile switching raises OnLoadCharacter. Runtime ShoppingList could remain empty or retain prior-profile entries despite a correct saved plan. Items now handles that event and replaces the shopping list; sell/store/pickup filters are cleared before loading current settings. This prevents cross-profile carryover.

ShoppingManager previously decremented planned purchases without checking inventory progress and could retry failed merges indefinitely. ShoppingSupply uses actual post-response quantities, bounded operations and explicit failure outcomes. Existing InventoryStackSort handles merges with the existing timed MoveItem path. BuyScriptCommand requires LastRunSucceeded; finally releases busy state even on failure. Public three-argument MoveItem ABI, Automated Login, packet opcodes and combat algorithms are preserved.

Files: Library/FunSro.Core/Components/{ShoppingSupply.cs,ShoppingManager.cs,PickupManager.cs,Scripting/Commands/BuyScriptCommand.cs}; Library/FunSro.Core/Objects/CharacterInventory.cs; Plugins/FunSro.Items/Views/Main.cs. Focused probe sources in tools/phase8/InstanceProbe.

## Offline verification

MSBuild x86 Core/Items/probe passed. Shopping16/16, affected Inventory Sort19/19, actual Offline Items profile switching7/7 passed. Rejected/unconfirmed purchase, delayed progress, unexpected inventory delta, cancellation, limits, merge failure, quantity preservation and failed-shop busy cleanup covered. Synthetic profile A/B tests prove no purchase/sell/store/pickup carryover. These do not prove live Stop mid-purchase or disconnect mid-loop.

## Combat route and remaining blocker

Current native position Grassland6374.9,636.7 has no observed eligible monsters. Historical verified three-kill camp is6473.1,750.7 (FINAL_ACCEPTANCE_20261028.md); historical kills do not prove current target presence. Existing owned NavMesh generated a two-step route with each step <=85.1m and endpoint verified; artifacts/AutomaticLoop/recorded-camp-route.rbs. No movement was executed.

Native ScriptRecorder opens as an owned window, but the current Windows automation inventory does not expose its own target Window. Its screenshot is available while reported edit focus belongs to the main form. Recording was stopped, no script text or Run command sent, and recorder closed. Do not type against an ambiguous target or substitute a guessed movement. Next live step is safely load/run the verified route through a correctly targetable native script editor, then inspect actual server monster state and perform bounded combat. No new observer, OCR or combat engine is needed.

Live Stop during return, live interruption within the loop, paid repair/storage/sale, sustained combat and multiple full cycles remain unverified. Successful Client Recovery tests were not repeated.

## Preservation / update

Own active bot1512/client10276; separate bot8284/client28620 received no input or process action. Original FirstTraining SHA256 F7B61CFB13491B5826395E256C197B17A981A2BE5C4D1333374350BD54398D1B unchanged. Private test profile changes only. Old candidates/releases retained; active binaries must not be replaced.

Deployed Core SHA256 A426E16C4E6D5F8828DB8A1BC589275A3D54CF4786D46B5609E5C705FDF5F3EE; Items SHA256 FAF8618B6F556A682ED49C3D6DC39651F3784F88AA651A78B09BADA27E669EA9. Local update staging must include refreshed corresponding source and manifest; no Stable/version increment merely for validation.

User reminder retained: later identify and remove the added LOGIN/DISCONNECT TEST-only mechanism and private launch fixtures when validation is finished. Do not remove original Automated Login or functional reconnect/process-ownership protections. No deletion now.

Staged local update: artifacts/AutomaticLoop/UpdateCandidate, same beta.3. Refreshed CorrespondingSource.zip and per-file SHA256 manifest; no account/profile directories copied. Previous PersistentRecovery candidate and AutomaticLoop/Rollback preserved. Online updates remain disabled; staged update is NOT installed over the active session.
