# Wings of the Valkyrie — Valheim 1.0.7 migration instructions

> **Verified 2026-09-11 on Valheim 1.0.12 (build 25253764 client / 25253791 server, network
> version 40) - Wings of the Valkyrie 2.1.6, NO CHANGE.** The 2.1.6 DLL built on 2026-09-09
> (md5 `7c468ff1a0ee1eb7a4ea590a26e46f3e`, identical in `bin/Release/net48/`, both `HexiumDist/`
> copies and the `final-WingsoftheValkyrie` test profile) was checked against the full
> 1.0.7 -> 1.0.12 delta of `assembly_valheim` (37 types, 55 body changes, 5 methods added, 1 removed,
> 6 fields added, 1 removed, `Version.c_networkVersion` 39 -> 40; `assembly_utils`,
> `assembly_guiutils`, `gui_framework`, `assembly_postprocessing` and `Splatform` are IL-identical).
> Nothing was bumped, rebuilt or repackaged: version stays 2.1.6, `SyncFloor` stays 2.1.4.
>
> **Ground truth used.** `MigrationStation/diffs/{server,client}_assembly_valheim_1.0.7_to_1.0.12.md`
> (+ `.ildiff.txt`), the decompile diffs
> `libs-Tools/GAME-SNAPSHOT-1.0.7-build25185596/DECOMPILED/` vs `libs-Tools/1.0/DECOMPILED/`
> (863 lines, read in full), and the 1.0.12 client decompile
> `libs-Tools/1.0/DECOMPILED/assembly_valheim.decompiled.cs` (line numbers below are that file).
>
> **Touchpoints, every one (source lines are this repo; `:NNNNN` is the 1.0.12 client decompile).**
>
> *Harmony targets - all 19 of the mod's own + 12 from the compiled-in `libs-Tools/ServerSync.cs`
> resolve; refcheck: 31 targets, 0 dynamic, OK on both Managed sets.*
> - `CapeVisualPatch.cs:27` `VisEquipment.AttachArmor` prefix (`itemHash`, `__result`) and `:43`
>   `SetShoulderEquipped` postfix (`hash`) - **unaffected.** `VisEquipment` is not among the 37
>   changed types; `:21402 private List<GameObject> AttachArmor(int itemHash, int variant = -1, int quality = 0)`,
>   `:21166 private bool SetShoulderEquipped(int hash, int variant, int quality)`, still one overload each,
>   parameter names intact. The 2026-09-09 rule stands: do NOT pin argument types.
> - `FlightLogPatches.cs:15/25/35`, `FlyingSkillMirror.cs:38/76`, `FlyingSkillRestore.cs:194` -
>   `Player.Load(ZPackage)` `:14176`, `Player.Save(ZPackage)` `:14093`, `Player.OnSpawned(bool)` `:11905`
>   (single overloads) - **unaffected.** `Player`'s only changed bodies are `HaveRequirementItems` and
>   `TryPlacePiece`, neither patched here.
> - `FlightController.cs:21/242` - `Player.Update` `:10241` / `Player.FixedUpdate` `:10196` postfixes -
>   **unaffected** (bodies unchanged).
> - `FlyingSkill.cs:120/133`, `FlyingSkillCommands.cs:57/86` - `Skills.IsSkillValid` `:18565`
>   (private static), `Skills.Awake`, `Skills.CheatRaiseSkill(string,float,bool)` `:18607`,
>   `Skills.CheatResetSkill(string)` `:18652` - **unaffected** (`Skills` unchanged).
>   `FlyingSkill.VerifyPersistencePatch` logged nothing on the 1.0.12 boot = quiet success.
> - `FlyingSkill.cs:103` - `Localization.SetupLanguage` postfix - **unaffected** (`assembly_guiutils`
>   IL-identical).
> - `FlyingSkillCommands.cs:103` - `Terminal.InitTerminal` **postfix** - **unaffected.** The target's body
>   DID change (10453 -> 10544 IL tokens: one new vanilla `ConsoleCommand` plus compiler-local
>   renumbering, decompile diff @@ -43307..-43845), but the patch is a postfix, not a transpiler, and
>   what it touches is intact: `:43241 protected static Dictionary<string, ConsoleCommand> commands`,
>   `:43088 private ConsoleOptionsFetcher m_tabOptionsFetcher`, and the two commands it extends,
>   `:43682 "raiseskill"` / `:43698 "resetskill"`, are still registered `isCheat: true, ...,
>   hideBehindDevCommands: false` with a tab fetcher to wrap.
> - `WingsFactory.cs:554/567/576` - `ObjectDB.Awake`, `ObjectDB.CopyOtherDB(ObjectDB)`, `ZNetScene.Awake`
>   postfixes - **unaffected** (both types unchanged).
> - `libs-Tools/ServerSync.cs` (csproj `<Compile Include="..\libs-Tools\ServerSync.cs" />`):
>   `ZRpc.HandlePackage` `:236`, `ZNet.Awake` `:245`, `ZNet.OnNewConnection` `:307`/`:1330`,
>   `ZNet.RPC_PeerInfo` `:753` (prefix+postfix, buffering socket) and `:1305` (VersionCheck prefix),
>   `ZNet.Shutdown` `:558`, `ZNet.Disconnect` `:1366`, `FejdStartup.ShowConnectError` `:1379`,
>   `ConfigEntryBase.Get/SetSerializedValue` - **unaffected.** `RPC_PeerInfo`'s body changed ONLY by the
>   three inlined `ldc.i4.s 39 -> 40` literals (ildiff `:794-816`); no transpiler anywhere in the mod.
>
> *Reflection by string - all present.*
> - `CapeVisualPatch.cs:24` `VisEquipment.m_shoulderItemInstances` `:20241`; `WingsItem.cs:82`
>   `Humanoid.m_shoulderItem` `:6878`; `WingsItem.cs:84` `VisEquipment.m_currentShoulderItemHash` `:20267`
>   (all via `ReflectionUtil.TryFieldRef`; no `Could not bind` line in the 1.0.12 log) - **unaffected.**
> - `FlightController.cs:166` `Traverse` `Character.m_maxAirAltitude` `:602`; `:304` `m_moveDir` `:478` -
>   **unaffected** (no `Character` field changed).
> - `FlyingSkill.cs:40/46/187` `Localization.AddWord(string,string)`, `Localization.m_instance`,
>   `Skills.GetSkill(SkillType)` `:18755`; `FlyingSkillCommands.cs:39/41` `Terminal.commands`,
>   `ConsoleCommand.m_tabOptionsFetcher`; `WingsFactory.cs:49/55` `ObjectDB.UpdateRegisters()`,
>   `ZNetScene.m_namedPrefabs` - **unaffected.**
>
> *Behaviour dependencies on changed bodies.*
> - **`Character.UpdateGroundContact` (89 %, +39 tokens) vs `FlightController.cs:166`** - **unaffected.**
>   The mod pins `m_maxAirAltitude` to the current y every gliding frame so `num = max(0, m_maxAirAltitude - y)`
>   is ~0 on a glide landing. 1.0.12 only re-nested the `num > 0.8f` block (`m_onLand` call unchanged,
>   `:2951-2961`) and added a Deep North deep-snow walk effect inside it (`:2962-2965`, ildiff `:74-126`:
>   every `+` line is the `m_lastBiome == DeepNorth` block); the `num > 4f` fall-damage branch `:2967` is
>   untouched. A wings landing still triggers none of the three, exactly as on 1.0.7.
>   `FlightLog.cs:210-212` counts landings from `IsSwimming/InWater/GetStandingOnShip` `:3000` - unchanged.
> - **`Player.HaveRequirementItems(recipe, discover, ...)` (98 %) vs `WingsFactory.cs:225-307`** -
>   **behaviour-changed (vanilla fix, nothing to adapt).** With `discover == true` the upgrader-station
>   mismatch no longer skips a requirement (diff @@ -12160 `(!discover && currentCraftingStation != null && ...)`).
>   The wing recipes use `Piece.Requirement` with `m_upgraderResource` at its default `false`
>   (`WingsFactory.cs:456-462`) and bind to `piece_workbench` / `forge` / `piece_magetable`, none of
>   which is an upgrader, so at their own bench nothing changes; standing at an upgrader station the
>   wing recipes are now discovered only when the materials are really present, instead of leaking
>   into the known-recipe list. Correct behaviour; no change wanted.
> - **`ItemDrop.SaveToZDO(itemData, zdo, index)` (97 %) + `ZDOMan.ConvertContainers/ConvertInventories/GetConvertHash`
>   vs the wings as items** - **behaviour-changed (vanilla fix, nothing to adapt).** The wings are
>   `ItemType.Shoulder` with `m_useDurability = true`, `m_maxQuality` up to 4 (`WingsFactory.cs:353-368`),
>   so they can hang on an armour stand and go through the indexed (`index > -1`) save. 1.0.12 flips
>   the guard (`:70768 if (index > -1)`, was `if (index < 0)`) so the stand slot now records
>   `s_quality`/`s_variant` beside the `"{index}_itemData"` package, and world load converts slots
>   `-1..13` under `"{index}_{name}"` hashes. Effect: upgraded wings left on a stand keep their level and
>   durability through the 1.0.12 world conversion. The mod never calls `SaveToZDO`/`LoadFromZDO`,
>   writes no item `m_customData`, and its ZDO keys (`FlightController.cs:12-19` `wotv_gliding`,
>   `wotv_flapcount`, `wotv_wings`, owner-published on the PLAYER ZDO) carry none of the converted
>   hashes (`s_stack`, `{i}_stack`, `s_items`), so the conversion never touches them.
> - **Console gating (`ConsoleCommand.IsValid/ShowCommand`, `Chat.isAllowedCommand`) vs
>   `FlightLogCommand.cs:27`** - **unaffected.** `wov` is registered
>   `isCheat: false, isNetwork: false, onlyServer: false, isSecret: false, allowInDevBuild: false,
>   optionsFetcher: ...` with `hideBehindDevCommands` left at its default `false` (ctor `:43112`,
>   13 parameters, unchanged). The rewrite only changes commands with `IsCheat` or
>   `HideBehindDevCommands` set: `wov` was listed-and-executable without devcommands before and is
>   after. No collision with the new vanilla `yesiuseddevcommandsbutiwantmyachievementsanyway`.
>   `raiseskill`/`resetskill` (`FlyingSkillCommands.cs:57/86`) stay `isCheat: true`, so the CHANGELOG
>   line "still need cheats enabled, and admin on a server" remains true.
> - **`ZNet.ListContainsId` (96 %, `flag |=`) vs ServerSync `:264/:349/:886`** - **behaviour-changed
>   (vanilla fix, nothing to adapt).** ServerSync calls it reflectively (signature intact,
>   `:80351 private bool ListContainsId(SyncedList list, string idString)`) to decide `lockexempt`.
>   An admin listed in the old `Steam_...` form is now matched as well as the `V_...` form, so admins
>   can only gain, never lose, the right to edit locked synced config. No change wanted.
> - `ValkyrieInput.cs:36-54` mirrors `Player.TakeInput()` `:12083` - not in the changed list - **unaffected.**
> - `FlightLog.cs:236/274/278` `EnvMan.IsNight`, `ZoneSystem.GetGroundHeight`, `Player.GetCurrentBiome`;
>   `FlightReport.cs` / `FlyingSkillRestore.cs` `ZRoutedRpc.Register/InvokeRoutedRPC`,
>   `ZNet.GetServerPeer`, `ZNetPeer.m_uid`; `Player.m_customData` `:9982` (`FlightLog.cs:98/128`,
>   `FlyingSkillMirror.cs:51/85`, `FlyingSkillRestore.cs:304/318`; profile data, not a ZDO) -
>   **unaffected.** `ZoneSystem`'s only change is the network literal in `TestSpawnLocation`.
>
> *Version / network.* The mod never reads `Version.CurrentVersion`, `c_networkVersion` or
> `GetVersionString` (grep: empty). The only version logic is ServerSync's MOD-version handshake
> (`WingsoftheValkyriePlugin.cs:26 SyncFloor = "2.1.4"`, `ModConfig.cs:46 CurrentVersion = PluginVersion`),
> which runs after vanilla's own network-version check has already refused a 1.0.7 <-> 1.0.12 pairing.
> Same DLL therefore runs on either build; no version-dependent branch exists. **Unaffected.**
>
> *Not referenced anywhere in the source (greps empty): `PlayerProfile.s_bypassCheatChecks` (field ->
> property), `m_cheated`/`Achievements`, `CookingStation`/`Smelter`/`Fermenter`/`Container`,
> `TerrainComp`/`Heightmap.FindHeightmap`, `Attack`/`DoMeleeAttack`, `Destructible`, `DropOnDestroyed`,
> `MineRock`, `ItemSets`, `GrapplingPoint`, `RuneStone`, `AchievementUnlockPopup`, `PresentManager`,
> `FejdStartup`/`ServerListGui`/`MasterClient`/matchmaking, `ZNet.m_adminList` (only via ServerSync above).*
>
> *The three break classes the 1.0.7 reports missed.* Interfaces: the mod implements only
> `BaseUnityPlugin` (`WingsoftheValkyriePlugin.cs:7`) and `MonoBehaviour` (`VFX/RuneWingVFX.cs:6`);
> none of the 37 changed types is an interface and the decompile diffs contain no `interface` line.
> New non-defaulted parameters: none - the 5 added methods are private
> (`ZDOMan.ConvertContainers/ConvertInventories/GetConvertHash`, `AchievementUnlockPopup.TryPlaySfx`,
> `PlayerProfile.get_s_bypassCheatChecks`). Constructor reshapes: none - the changed `.ctor`/`.cctor`
> bodies (`CookingStation`, `PlayerProfile`, `Version`, `PresentManager`) are types the mod never
> constructs; `new Terminal.ConsoleCommand(...)` `:43112`, `new Skills.SkillDef`, `new Piece.Requirement`,
> `new HitData.DamageModPair`, `ScriptableObject.CreateInstance<Recipe>()` are all unchanged.
> No transpiler exists in the mod or in ServerSync, so no IL pattern had to be re-matched.
>
> **Evidence.**
> - refcheck on the staged 2.1.6 DLL against the 1.0.12 CLIENT Managed:
>   `scratchpad/refcheck-1012/final-WingsoftheValkyrie-WingsoftheValkyrie-client.txt` -
>   `checked 3463 references, 31 Harmony targets (0 dynamic) RESULT: OK`; against the 1.0.12 SERVER
>   Managed: `...-server.txt`, same line, exit 0 both.
> - Boot on the real 1.0.12 Linux dedicated server, BepInEx 5.4.2350:
>   `scratchpad/boot-1012/final-WingsoftheValkyrie.txt` - **BOOTED after 25 s**,
>   `Valheim version: l-1.0.12 (network version 40)`, `Loading [Wings of the Valkyrie 2.1.6]`, no
>   Harmony / Missing* / TypeLoad / Exception line (the only "Could not find" lines are the headless
>   video-decode shader passes, present on every profile). Full log
>   `~/valheim-testbed/profiles/final-WingsoftheValkyrie/BepInEx/LogOutput.log`; compared with the same
>   profile's 1.0.7 run `~/valheim-testbed/profiles/final-WingsoftheValkyrie/logs-1.0.7-run/LogOutput.log`
>   (`l-1.0.7 (network version 39)`): the mod's own lines are IDENTICAL -
>   `Wings of the Valkyrie initializing...`, `Valkyrie Flight registered as skill 1609764736.`,
>   `Wings of the Valkyrie has loaded!`, `Forged WingsOf_Crude from CapeDeerHide.` (+ Troll / Lox / Dragon),
>   `WingsOf_Crude bound to station 'piece_workbench' at level 2.`, `WingsOf_Troll ... 'piece_workbench' at level 2.`,
>   `WingsOf_Lox ... 'forge' at level 3.`, `WingsOf_Dragon ... 'piece_magetable' at level 1.`
>   (`scratchpad` = `/tmp/claude-1000/-home-rohan-WubarrkCODING/7e501e8a-0a25-46f2-aaca-99a485eceb49/scratchpad`.)
>
> **Still open (unchanged from 2026-09-09).** The client-side runtime check - equip the wings on a
> 1.0.12 CLIENT and confirm the cape renderers stay hidden (`AttachArmor` prefix fires) and the
> shoulder hash postfix runs on re-equip - needs a client and a screen; the dedicated-server boot
> proves the patches APPLY, not that they fire. Nothing in the 1.0.12 delta touches that path.


> **Applied 2026-09-09 - Wings of the Valkyrie 2.1.6.** As the report says: no code change was
> required. Done: the PATCH bump (csproj `<Version>`, `PluginVersion`, `HexiumDist/manifest.json`;
> `SyncFloor` stays 2.1.4 - nothing on the wire moved), the trinket decision recorded as a comment in
> `WingsItem.cs` beside the hash fields (wings are NOT trinket-compatible; `CapeVisualPatch`'s
> shoulder-instance hiding does not consider trinket instances), and a 2.1.6 entry in
> `HexiumDist/CHANGELOG.md`. Section 1 re-verified against the decompile: `AttachArmor(int itemHash,
> int variant = -1, int quality = 0)` (`:21395`) and `SetShoulderEquipped(int hash, int variant, int
> quality)` (`:21159`), one overload each, parameter names `itemHash` / `hash` intact - the by-name
> patches bind, and refcheck (which checks patch parameter names against the target) agrees.
>
> **Not done - the optional `TryFieldRef` suggestion for `Localization.m_instance` and
> `Terminal.ConsoleCommand.m_tabOptionsFetcher`.** Both are STATIC or read through a `FieldInfo`
> (`AccessTools.Field`), and `ReflectionUtil.TryFieldRef` wraps the instance `FieldRefAccess<T, F>`;
> a static-field variant would be a new helper and a change of shape at two call sites, not the
> trivial local edit the lane allowed. Both fields were verified present on 1.0.7 (`private static
> Localization m_instance`, guiutils `:613`; `private ConsoleOptionsFetcher m_tabOptionsFetcher`,
> `:43068`), so the risk the suggestion guards against is not live on this build. Left as a note.
>
> **Evidence.**
> - Build: `dotnet build WingsoftheValkyrie.csproj -c Release --no-incremental` - 0 warnings, 0 errors;
>   the `DeployLocal` post-build staged `HexiumDist/WingsoftheValkyrie/plugins/WingsoftheValkyrie.dll`
>   and `HexiumDist/gale-package/...` on Linux without help (no Gale deploy: `DeployToGale` is off).
> - refcheck (Mono.Cecil): CLIENT `checked 3463 references, 31 Harmony targets (0 dynamic) RESULT: OK`;
>   SERVER `checked 3463 references, 31 Harmony targets (0 dynamic) RESULT: OK`.
> - Off-game: `tests/run-tests.sh` (ConfigMigrationTests + FlightLogTests) - `ALL HARNESSES PASSED`,
>   before and after the edits (the FlightLog harness pins the plugin version in two places -
>   `tests/FlightLogTests/Stubs.cs:101` and `Program.cs:192` - and both moved to 2.1.6 with the bump;
>   they are part of the version's lockstep set from now on).
> - Boot: `~/valheim-testbed/boot-check.sh wings 2641` on the real 1.0.7 Linux dedicated server,
>   BepInEx 5.4.2350 - **BOOTED after 25 s**, no Error / Exception / Missing* / TypeLoad line, no
>   `Could not bind` warning from `TryFieldRef`. Logs: `~/valheim-testbed/profiles/wings/BepInEx/LogOutput.log`
>   and `.../server-console.log`. Key lines: `Loading [Wings of the Valkyrie 2.1.6]`,
>   `Wings of the Valkyrie initializing...`, `Valkyrie Flight registered as skill 1609764736.`,
>   `Wings of the Valkyrie has loaded!`, `Forged WingsOf_Crude from CapeDeerHide.` (and Troll / Lox /
>   Dragon), `WingsOf_Crude bound to station 'piece_workbench' at level 2.` (and the other three),
>   `Registered 'wubarrk.wingsofthevalkyrie ConfigSync' RPC - waiting for incoming connections`.
>
> **Left open.** The report's section 4 runtime check (equip the wings on a 1.0.7 CLIENT: the cape
> renderers hidden by the `AttachArmor` prefix, the shoulder hash postfix on re-equip) needs a client
> and a screen; the dedicated-server boot proves the patches APPLY on 1.0.7, not that they fire.
> `FlyingSkill.VerifyPersistencePatch` logged nothing, which is its quiet-success path.


**Status: NO REQUIRED CODE CHANGES. Rebuild and test.**
This mod is the best-defended in the roster against exactly the change 1.0 made to `VisEquipment`.
Audited 2026-09-09 against `libs-Tools/1.0/DECOMPILED/` (client 1.0.7, build 25185596, network 39).

All 13 Harmony targets resolve. Every reflective lookup still finds its member. The mod touches none
of the sector API, `ZDOExtraData`, the save-path API or the `Version` class.

There is **one factual correction** to the workspace's notes that you should know about, and **one new
1.0 feature** worth a deliberate decision — neither is a break.

---

## 1. Correction: `AttachArmor` and `SetShoulderEquipped` DID change arity

`libs-Tools/VALHEIM-1.0-MIGRATION-FACTS.md` lists these under *"Unchanged and safe to keep using by
name"*:

> `VisEquipment.m_shoulderItemInstances`, `m_currentShoulderItemHash`, `AttachArmor(int itemHash, int variant)`,
> `SetShoulderEquipped(int hash, int variant)`

**Two of those four gained a `quality` parameter.** Measured directly:

| Member | pre-1.0 (21981559) | 1.0.7 |
|---|---|---|
| `VisEquipment.AttachArmor` | `private List<GameObject> AttachArmor(int itemHash, int variant = -1)` | `private List<GameObject> AttachArmor(int itemHash, int variant = -1, **int quality = 0**)` |
| `VisEquipment.SetShoulderEquipped` | `private bool SetShoulderEquipped(int hash, int variant)` | `private bool SetShoulderEquipped(int hash, int variant, **int quality**)` |
| `VisEquipment.m_shoulderItemInstances` | `private List<GameObject>` | unchanged |
| `VisEquipment.m_currentShoulderItemHash` | `private int` | unchanged |

### Why this mod survives it anyway

Both patches are still correct, for two independent reasons:

1. **`[HarmonyPatch(typeof(VisEquipment), "AttachArmor")]` and `"SetShoulderEquipped"` pass no argument
   types**, and each name still has exactly **one** overload on 1.0.7 — so resolution is unambiguous.
   (Contrast `Inventory.Load`, which gained a *second* overload in 1.0 and is now genuinely ambiguous
   for any patch that omits argument types. `VisEquipment` did not do that.)
2. **Harmony injects patch parameters by name and does not require you to declare all of them.**
   `CapeVisualPatch.cs:29` declares `AttachArmorPrefix(int itemHash, ref List<GameObject> __result)` and
   `CapeVisualPatch.cs:46` declares `SetShoulderEquippedPostfix(VisEquipment __instance, int hash)`.
   The names `itemHash` and `hash` **still match** vanilla's parameter names on 1.0.7, so both bind. The
   new `quality` parameter is simply not requested.

**Do not "fix" these by adding argument types.** Pinning `new[]{ typeof(int), typeof(int) }` would break
them, because the real signature is now `(int, int, int)`. Leaving them by-name is what makes them
survive, and it is the right call.

If you ever *do* need the quality value, add `int quality` to the patch signature — Harmony will supply
it on 1.0.7 and the patch will simply fail to bind on older builds, which is the honest trade.

---

## 2. New in 1.0: a trinket slot

`VisEquipment` gained a slot this mod does not know about:

```csharp
private string m_trinketItem = "";                  // NOTE: string, not an int hash
private List<GameObject> m_trinketItemInstances;
public void SetTrinketItem(string name);            // takes a NAME, unlike every other setter
```

This is a genuine oddity worth recording: 1.0 converted the other **eleven** `m_*Item` fields from
`string` to `int` hashes, and every other `Set*Item` now takes a hash — but the *new* trinket slot went
the other way and is string-keyed.

Nothing breaks. But `WingsItem.cs` reasons carefully about which slot the wings occupy and how vanity
systems interact with it, so decide explicitly whether wings should ever be trinket-compatible, and
whether `CapeVisualPatch`'s shoulder-instance hiding needs to consider trinket instances. If the answer
is "no", say so in a comment — the next reader will ask.

---

## 3. Verified safe — checked member-by-member

**`VisEquipment` (the members this mod actually uses):**
- `m_shoulderItemInstances` (`private List<GameObject>`) — unchanged. `CapeVisualPatch.cs:24-25`
  resolves it via `ReflectionUtil.TryFieldRef`, which returns `null` rather than throwing if it ever
  moves. Correct pattern; leave it.
- `m_currentShoulderItemHash` (`private int`) — unchanged. `WingsItem.cs:76-77` — same pattern.
- The mod reads **only the hash field and the instance list**, never the eleven `m_*Item` fields that
  changed from `string` to `int`. That is precisely why it is unaffected by the headline `VisEquipment`
  breakage that hits AzuExtendedPlayerInventory, Infinity Hammer and Jotunn's `ExtEquipment`.
  The comments at `WingsItem.cs:66` and `FlightController.cs:16` explaining that "VisEquipment only ever
  exposes the *hash* of the equipped shoulder item" are **still accurate on 1.0.7**.

**`Humanoid.m_shoulderItem`** (`protected ItemDrop.ItemData`) — unchanged. `WingsItem.cs:74-75` fine.

**Harmony targets, all resolving on 1.0.7:**
- `VisEquipment.AttachArmor`, `VisEquipment.SetShoulderEquipped` — see §1.
- `Player.Load(ZPackage)` — **single overload**, unchanged. (Worth noting: `Inventory.Load` gained a
  second overload in 1.0 and `ZDO.Load` has a `(ZPackage, Version.World)` form — but `Player.Load` did
  not. This patch is safe without argument types.)
- `Skills.Awake()`, `Skills.CheatRaiseSkill(string, float, bool)`, `Skills.CheatResetSkill(string)`,
  `Skills.IsSkillValid(SkillType)` (private static), `Skills.GetSkill(SkillType)` (private) — all present.
- `Localization.SetupLanguage(string)`, `Localization.AddWord(string, string)` (private),
  `Localization.m_instance` (private static) — all present in `assembly_guiutils`, unchanged from
  build 21981559. `FlyingSkill.cs:40-46` resolves them by name via `AccessTools`; still correct.
- `Terminal.InitTerminal`, `Terminal.commands`, `Terminal.ConsoleCommand.m_tabOptionsFetcher`
  (`private ConsoleOptionsFetcher`) — all present. `FlyingSkillCommands.cs:39-41` fine.
- `ObjectDB.Awake`, `ObjectDB.CopyOtherDB(ObjectDB)`, `ObjectDB.UpdateRegisters()` (private) — present.
  `WingsFactory.cs:49` fine.
- `ZNetScene.Awake`, `ZNetScene.m_namedPrefabs` (`private readonly Dictionary<int, GameObject>`) —
  present. `WingsFactory.cs:55` fine.
- `[HarmonyPatch(typeof(Player))]` (class-level, no method) — unaffected.

**`StringExtensionMethods.GetStableHashCode(string)`** — unchanged on the release build. The 2-arg
playtest signature was reverted before ship, so this mod needs no bridge and no
`Valheim10Compatibility` preloader. (It would have been in the blast radius otherwise: hashing item
names is how shoulder items are identified.)

**`ReflectionUtil.TryFieldRef`** is the right abstraction and the reason this mod is cheap to verify.
Consider using it for `Localization.m_instance` and `Terminal.ConsoleCommand.m_tabOptionsFetcher` too —
both are currently raw `AccessTools.Field` calls that would return `null` and NRE later rather than
failing loudly at startup.

---

## 4. Rebuild and verify

`HintPath`s resolve to `..\libs-Tools\*.dll`, which **is** the 1.0.7 client set as of 2026-09-09.
`libs-Tools/BepInEx.dll` was also updated to the Valheim 1.0 pack (**5.4.2350**) on the same day — that
is picked up automatically, and `0Harmony.dll` is byte-identical to before, so no Harmony change.

```bash
dotnet build WingsoftheValkyrie.csproj -c Release
```

Expect a clean build with **zero source edits**. The two tests under `tests/` (`ConfigMigrationTests`,
`FlightLogTests`) should be run as-is; neither touches game assemblies.

Runtime check on a 1.0.7 world, aimed squarely at §1 — a by-name Harmony patch that fails to bind is
silent, so prove both fired:

1. Equip the wings and confirm the cape/shoulder renderers are hidden (`AttachArmor` prefix).
2. Unequip and re-equip to confirm the shoulder hash postfix runs (`SetShoulderEquipped`).
3. Check the log for `MissingFieldException` on `m_shoulderItemInstances` /
   `m_currentShoulderItemHash` — `TryFieldRef` returns `null` silently, so a missing field shows up as
   wings that render wrong rather than as an exception.
