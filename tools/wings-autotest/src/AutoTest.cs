// WingsAutoTest: drives the real Valheim client unattended through the checks for Wings of the Valkyrie's tiers.
// Inert unless WINGS_AUTOTEST_OUT is set. Modelled on StabbyMcStabface's tools/stabby-autotest.
// Facts: libs-Tools/VALHEIM-CLIENT-TEST-DRIVER-FACTS.md.
//
// Verdicts: PASS, FAIL or NOT ASSESSED (never a silent pass); INFO lines are measurements, not checks.
// What it changes in the game: ZInput answers "Jump pressed" for one frame when a check presses it, the player's
// controls are zeroed, the character cannot die or be noticed, and a check may set the Valkyrie Flight level.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace WingsAutoTest
{
    [BepInPlugin("wubarrk.wingsautotest", "Wings AutoTest", "0.1.0")]
    [BepInDependency(ModGuid, BepInDependency.DependencyFlags.SoftDependency)]
    public class AutoTest : BaseUnityPlugin
    {
        const string ModGuid = "wubarrk.wingsofthevalkyrie";
        const string WorldName = "WingsAutoTest";
        const string WorldSeed = "WingsTest01";
        const string CharacterFile = "wingsautotest";
        static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        static readonly string[] Tiers = { "Trainer", "Crude", "Troll", "Lox", "Dragon" };

        static string Out;
        static AutoTest Self;
        static readonly List<string> results = new List<string>();
        static int pass, fail, na;
        static string phase = "-";
        static bool finished;
        static DateTime startedUtc;
        const float TimeoutSeconds = 900f;

        void Awake()
        {
            Out = Environment.GetEnvironmentVariable("WINGS_AUTOTEST_OUT");
            if (string.IsNullOrEmpty(Out))
            {
                Logger.LogInfo("WingsAutoTest is inert: WINGS_AUTOTEST_OUT is not set.");
                return;
            }
            Self = this;
            startedUtc = DateTime.UtcNow;
            Directory.CreateDirectory(Path.Combine(Out, "img"));

            // The saves go to a folder of the test's own, or the driver does not run at all.
            string saveDir = Environment.GetEnvironmentVariable("WINGS_AUTOTEST_SAVEDIR");
            if (string.IsNullOrEmpty(saveDir))
            {
                File.WriteAllText(Path.Combine(Out, "done.txt"), "SETUP ERROR - WINGS_AUTOTEST_SAVEDIR not set\n");
                Application.Quit();
                return;
            }
            Directory.CreateDirectory(saveDir);
            Utils.SetSaveDataPath(saveDir);

            Application.logMessageReceived += OnLog;
            var h = new Harmony("wubarrk.wingsautotest");
            Patch(h, AccessTools.Method(typeof(ZInput), nameof(ZInput.GetButtonDown), new[] { typeof(string) }), postfix: nameof(ButtonDownPost));
            Patch(h, AccessTools.Method(typeof(Player), nameof(Player.SetControls)), prefix: nameof(ControlsPre));
            Patch(h, AccessTools.Method(typeof(Player), nameof(Player.RaiseSkill)), prefix: nameof(RaiseSkillPre));
            Patch(h, AccessTools.Method(typeof(Player), nameof(Player.UseStamina)), prefix: nameof(UseStaminaPre));
            Patch(h, AccessTools.Method(typeof(Player), nameof(Player.Message)), postfix: nameof(MessagePost));
            Patch(h, AccessTools.Method(typeof(Terminal), nameof(Terminal.AddString), new[] { typeof(string) }), postfix: nameof(TerminalPost));

            // Last resort if the main thread hangs. Nothing that touches the engine runs in Awake.
            new System.Threading.Thread(() =>
            {
                System.Threading.Thread.Sleep(TimeSpan.FromSeconds(TimeoutSeconds + 120f));
                System.Diagnostics.Process.GetCurrentProcess().Kill();
            }) { IsBackground = true }.Start();

            StartCoroutine(Main());
            StartCoroutine(Watchdog());
        }

        static void Patch(Harmony h, MethodInfo target, string prefix = null, string postfix = null)
        {
            if (target == null) { Result("FAIL", "driver patch", $"a method for {prefix ?? postfix} was not found"); return; }
            h.Patch(target,
                prefix: prefix != null ? new HarmonyMethod(typeof(AutoTest), prefix) : null,
                postfix: postfix != null ? new HarmonyMethod(typeof(AutoTest), postfix) : null);
        }

        // ------------------------------------------------------------------------------------------ observers and inputs

        static int jumpFrame = -1;
        static bool drive;
        static readonly List<(int frame, float value)> flightXp = new List<(int, float)>();
        static readonly List<(int frame, float value)> staminaUsed = new List<(int, float)>();
        static readonly List<string> messages = new List<string>();
        static readonly List<string> terminal = new List<string>();
        static readonly List<string> errorLines = new List<string>();

        static void ButtonDownPost(string name, ref bool __result)
        {
            if (name == "Jump" && Time.frameCount == jumpFrame) __result = true;
        }

        static void ControlsPre(Player __instance, ref Vector3 movedir, ref bool jump, ref bool run, ref bool attack)
        {
            if (!drive || __instance != Player.m_localPlayer) return;
            movedir = Vector3.zero;
            jump = run = attack = false;
        }

        static void RaiseSkillPre(Skills.SkillType skill, float value)
        {
            if (skill == FlightSkill) flightXp.Add((Time.frameCount, value));
        }

        static void UseStaminaPre(float v) { if (v > 0f) staminaUsed.Add((Time.frameCount, v)); }

        static void MessagePost(string msg) { messages.Add(msg ?? ""); }

        static void TerminalPost(string text) { terminal.Add(text ?? ""); }

        static void OnLog(string condition, string stack, LogType type)
        {
            if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert)
                errorLines.Add(condition + " " + (stack ?? ""));
        }

        // ------------------------------------------------------------------------------------------ the mod, by reflection

        static Assembly ModAssembly => Chainloader.PluginInfos[ModGuid].Instance.GetType().Assembly;

        static object ModStatic(string type, string member, params object[] args)
        {
            Type t = ModAssembly.GetType("WingsoftheValkyrie." + type, true);
            PropertyInfo prop = t.GetProperty(member, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (prop != null) return prop.GetValue(null);
            return t.GetMethod(member, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, args);
        }

        static Skills.SkillType FlightSkill =>
            Chainloader.PluginInfos.ContainsKey(ModGuid) ? (Skills.SkillType)ModStatic("FlyingSkill", "SkillType") : Skills.SkillType.None;

        static string Cfg(string section, string key)
        {
            ConfigFile file = Chainloader.PluginInfos[ModGuid].Instance.Config;
            var def = new ConfigDefinition(section, key);
            return file.ContainsKey(def) ? Convert.ToString(file[def].BoxedValue, IC) : "(missing)";
        }

        static string Wings(Player p) => (string)ModStatic("WingsItem", "GetEquippedWingsName", p);

        // ------------------------------------------------------------------------------------------ results

        static void Log(string s)
        {
            try { File.AppendAllText(Path.Combine(Out, "driver.log"), $"[{Time.realtimeSinceStartup.ToString("0.0", IC)}] {s}\n"); } catch { }
        }

        static void Result(string verdict, string name, string detail)
        {
            if (verdict == "PASS") pass++;
            else if (verdict == "FAIL") fail++;
            else if (verdict == "NOT ASSESSED") na++;
            detail = (detail ?? "").Replace("\r", " ").Replace("\n", " | ").Replace("\t", " ");
            string line = $"{verdict}\t{phase}\t{name}\t{detail}";
            results.Add(line);
            Log("RESULT " + line);
            File.WriteAllText(Path.Combine(Out, "results.tsv"), "verdict\tphase\tcheck\tdetail\n" + string.Join("\n", results) + "\n");
        }

        static void Check(bool ok, string name, string detail) => Result(ok ? "PASS" : "FAIL", name, detail);

        static bool Near(float a, float b) => Mathf.Abs(a - b) < 0.02f;

        // ------------------------------------------------------------------------------------------ coroutines

        static bool waitOk;

        static IEnumerator WaitFor(Func<bool> cond, float timeout)
        {
            float start = Time.realtimeSinceStartup;
            while (true)
            {
                bool ok = false;
                try { ok = cond(); } catch { }
                if (ok) { waitOk = true; yield break; }
                if (Time.realtimeSinceStartup - start > timeout) { waitOk = false; yield break; }
                yield return null;
            }
        }

        static IEnumerator Sec(float s) { yield return new WaitForSecondsRealtime(s); }

        /// <summary>Runs nested IEnumerators, so an exception at any depth ends the phase with a FAIL line.</summary>
        static IEnumerator Flat(IEnumerator inner)
        {
            var stack = new Stack<IEnumerator>();
            stack.Push(inner);
            while (stack.Count > 0)
            {
                if (finished) yield break;
                object current = null;
                bool more;
                try
                {
                    more = stack.Peek().MoveNext();
                    if (more) current = stack.Peek().Current;
                }
                catch (Exception e)
                {
                    Result("FAIL", "phase threw", e.ToString());
                    yield break;
                }
                if (!more) { stack.Pop(); continue; }
                if (current is IEnumerator nested) { stack.Push(nested); continue; }
                yield return current;
            }
        }

        IEnumerator Run(string name, Func<IEnumerator> body)
        {
            phase = name;
            Log("==== phase " + name);
            yield return StartCoroutine(Flat(body()));
        }

        IEnumerator Watchdog()
        {
            while (!finished)
            {
                if ((DateTime.UtcNow - startedUtc).TotalSeconds > TimeoutSeconds)
                {
                    Result("FAIL", "overall timeout", $"still running after {TimeoutSeconds:0} s");
                    yield return Quit();
                }
                yield return new WaitForSecondsRealtime(2f);
            }
        }

        IEnumerator Quit()
        {
            if (finished) yield break;
            finished = true;
            File.WriteAllText(Path.Combine(Out, "done.txt"), $"{pass} PASS, {fail} FAIL, {na} NOT ASSESSED of {pass + fail + na} checks\n");
            if (Game.instance != null && ZNet.instance != null)
            {
                try { Game.instance.Logout(true, true); } catch (Exception e) { Log("logout threw: " + e.Message); }
                float t0 = Time.realtimeSinceStartup;
                while (ZNet.instance != null && Time.realtimeSinceStartup - t0 < 60f) yield return new WaitForSecondsRealtime(0.5f);
                yield return new WaitForSecondsRealtime(2f);
            }
            Application.Quit();
            yield return new WaitForSecondsRealtime(30f);
            System.Diagnostics.Process.GetCurrentProcess().Kill();
        }

        static IEnumerator Mute()
        {
            while (true) { AudioListener.volume = 0f; yield return new WaitForSecondsRealtime(0.5f); }
        }

        // ------------------------------------------------------------------------------------------ the run

        IEnumerator Main()
        {
            yield return WaitFor(() => FejdStartup.instance != null, 300f);
            if (!waitOk)
            {
                Result("FAIL", "main menu", "FejdStartup never appeared within 300 s");
                yield return Quit();
                yield break;
            }
            StartCoroutine(Mute());
            yield return Sec(5f);

            yield return Run("boot", Boot);
            yield return Run("config", ConfigAndMigration);
            yield return Run("world", EnterWorld);
            if (Player.m_localPlayer != null)
            {
                yield return Run("items", Items);
                yield return Run("flight", Flight);
                yield return Run("logbook", Logbook);
                yield return Run("relog", Relog);
            }
            else Result("NOT ASSESSED", "in-world checks", "never reached the world");

            phase = "end";
            var mine = errorLines.Where(l => l.IndexOf("wings", StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            Check(mine.Count == 0, "no error or exception naming the mod over the whole run",
                $"{mine.Count} of {errorLines.Count} error line(s): " + string.Join(" || ", mine.Take(3)));
            yield return Quit();
        }

        IEnumerator Boot()
        {
            string want = Environment.GetEnvironmentVariable("WINGS_AUTOTEST_VERSION");
            bool loaded = Chainloader.PluginInfos.ContainsKey(ModGuid);
            Check(loaded, "the mod is loaded", loaded ? "" : "not in the chainloader");
            if (loaded)
            {
                string got = Chainloader.PluginInfos[ModGuid].Metadata.Version.ToString();
                Check(got == want, "the loaded version is the packed one", $"{got}, manifest {want}");
            }
            yield break;
        }

        IEnumerator ConfigAndMigration()
        {
            string path = Chainloader.PluginInfos[ModGuid].Instance.Config.ConfigFilePath;
            Check(File.Exists(path + ".v3.bak"), "a 2.2.x config was backed up before migrating", Path.GetFileName(path) + ".v3.bak");
            Check(Cfg("0. Meta", "ConfigVersion") == "4", "config stamped version 4", Cfg("0. Meta", "ConfigVersion"));

            foreach (var (key, want) in new[] { ("FlightCeiling", "145"), ("FlapForce", "13"), ("FlapStaminaCost", "18"), ("MinSkillToFlap", "8"), ("Armor", "3") })
                Check(Cfg("2. Crude Wings", key) == want, $"stock Crude {key} moved to {want}", Cfg("2. Crude Wings", key));
            Check(Cfg("2. Crude Wings", "GlideSpeed") == "9.5", "an admin's own Crude GlideSpeed 9.5 is kept", Cfg("2. Crude Wings", "GlideSpeed"));

            foreach (var (key, want) in new[] { ("FlightCeiling", "90"), ("GlideSpeed", "6"), ("FlapForce", "9"), ("FlapStaminaCost", "20"), ("MinSkillToFlap", "0") })
                Check(Cfg("1a. Trainer Wings", key) == want, $"Trainer {key} is {want}", Cfg("1a. Trainer Wings", key));

            string[] sections = { "1a. Trainer Wings", "2. Crude Wings", "3. Troll Wings", "4. Lox Wings", "5. Dragon Wings" };
            string got = string.Join(",", sections.Select(s => Cfg(s, "SkillXpMultiplier")));
            Check(got == "2,1,1,1,1", "SkillXpMultiplier is 2 on Trainer, 1 elsewhere", got);
            yield break;
        }

        // ------------------------------------------------------------------------------------------ world

        static bool PlayerReady() =>
            Player.m_localPlayer != null && ZoneSystem.instance != null && ZoneSystem.instance.IsActiveAreaLoaded() && !Player.m_localPlayer.IsTeleporting();

        IEnumerator EnterWorld()
        {
            var profile = new PlayerProfile(CharacterFile, FileHelpers.FileSource.Local);
            if (!profile.Load())
            {
                profile = new PlayerProfile(CharacterFile, FileHelpers.FileSource.Local);
                profile.SetName("Wingtester");
                profile.m_firstSpawn = false;
                profile.Save();
            }
            Game.SetProfile(profile.GetFilename(), profile.m_fileSource);
            SaveSystem.ClearWorldListCache(true);

            global::World world;
            if (SaveSystem.TryGetSaveByName(WorldName, SaveDataType.World, out var save) && !save.IsDeleted)
                world = global::World.LoadWorld(save);
            else
            {
                world = new global::World(WorldName, WorldSeed) { m_fileSource = FileHelpers.FileSource.Local };
                SaveSystem.SetSaveNumber(0u);
                world.SaveWorldFWLData(DateTime.Now);
            }

            FejdStartup.instance.m_world = world;
            ZNet.m_onlineBackend = OnlineBackendType.Steamworks;
            ZNet.SetServer(true, false, false, world.m_name, "", world);
            ZNet.ResetServerHost();
            FejdStartup.instance.LoadMainScene();

            float t0 = Time.realtimeSinceStartup;
            yield return WaitFor(PlayerReady, 600f);
            Check(waitOk, "spawned in a throwaway world", $"{Time.realtimeSinceStartup - t0:0} s");
            if (!waitOk) yield break;
            yield return Sec(8f);

            Player p = Player.m_localPlayer;
            p.SetGodMode(true);
            p.SetGhostMode(true);
            drive = true;
            EnvMan.instance.m_debugTimeOfDay = true;
            EnvMan.instance.m_debugTime = 0.5f;
            EnvMan.instance.m_debugEnv = "Clear";
        }

        // ------------------------------------------------------------------------------------------ items

        static string PrefabName(string tier) => "WingsOf_" + tier;

        IEnumerator Items()
        {
            var armor = new Dictionary<string, float> { { "Trainer", 1 }, { "Crude", 3 }, { "Troll", 4 }, { "Lox", 7 }, { "Dragon", 10 } };
            var bench = new Dictionary<string, string>
            {
                { "Trainer", "piece_workbench 1" }, { "Crude", "piece_workbench 2" }, { "Troll", "piece_workbench 2" },
                { "Lox", "forge 3" }, { "Dragon", "piece_magetable 1" }
            };

            foreach (string tier in Tiers)
            {
                string name = PrefabName(tier);
                GameObject prefab = ObjectDB.instance.GetItemPrefab(name);
                bool spawnable = ZNetScene.instance.GetPrefab(name.GetStableHashCode()) != null;
                Check(prefab != null && spawnable, $"{tier}: registered as an item and as a world object", $"item {prefab != null}, world {spawnable}");
                if (prefab == null) continue;

                var shared = prefab.GetComponent<ItemDrop>().m_itemData.m_shared;
                Sprite icon = shared.m_icons != null && shared.m_icons.Length > 0 ? shared.m_icons[0] : null;
                string wantIcon = $"wotv_icon_wings_{tier.ToLowerInvariant()}.png";
                Check(icon != null && icon.name == wantIcon, $"{tier}: wears its own icon",
                    icon == null ? "none" : $"{icon.name} {icon.texture.width}x{icon.texture.height}");
                Check(Near(shared.m_armor, armor[tier]), $"{tier}: armour {armor[tier]}", shared.m_armor.ToString(IC));

                Recipe recipe = ObjectDB.instance.m_recipes.FirstOrDefault(r => r != null && r.m_item != null && r.m_item.name == name);
                string got = recipe == null || recipe.m_craftingStation == null ? "no recipe or no bench"
                    : $"{Utils.GetPrefabName(recipe.m_craftingStation.gameObject)} {recipe.m_minStationLevel}";
                Check(recipe != null && recipe.m_enabled && got == bench[tier], $"{tier}: craftable at {bench[tier]}", got);

                if (tier == "Trainer" && recipe != null)
                {
                    string mats = string.Join(",", recipe.m_resources.Where(q => q.m_amount > 0)
                        .Select(q => $"{q.m_resItem.name}:{q.m_amount}"));
                    Check(mats == "DeerHide:8,LeatherScraps:10,Feathers:10,Wood:10", "Trainer: Meadows recipe", mats);
                }
            }

            Player p = Player.m_localPlayer;
            foreach (string tier in Tiers) p.GetInventory().AddItem(PrefabName(tier), 1, 1, 0, 0L, "", false);
            InventoryGui.instance.Show(null);
            yield return Sec(2f);
            yield return Shot("inventory");
            InventoryGui.instance.Hide();
            yield return Sec(1f);
        }

        // ------------------------------------------------------------------------------------------ flight

        static ItemDrop.ItemData Carried(string tier) =>
            Player.m_localPlayer.GetInventory().GetAllItems().FirstOrDefault(i => i.m_dropPrefab != null && i.m_dropPrefab.name == PrefabName(tier));

        static void SetFlightLevel(float level)
        {
            Skills.Skill s = Player.m_localPlayer.GetSkills().GetSkill(FlightSkill);
            s.m_level = level;
            s.m_accumulator = 0f;
        }

        static void MoveTo(Vector3 pos)
        {
            Player p = Player.m_localPlayer;
            p.transform.position = pos;
            p.m_body.position = pos;
            p.m_body.linearVelocity = Vector3.zero;
        }

        class FlapResult
        {
            public string Wearing;
            public float Stamina;           // used on the frame of the press
            public List<float> PressXp;     // skill XP on the frame of the press
            public List<float> LaterXp;     // skill XP while gliding afterwards
            public string Message;
            public float AccumulatorGain;
        }

        static FlapResult flap;

        /// <summary>Equip a pair, go 25 m up, press Jump once, watch what it cost and taught, then land.</summary>
        IEnumerator TryFlap(string tier, float level, string shot = null)
        {
            Player p = Player.m_localPlayer;
            ItemDrop.ItemData item = Carried(tier);
            p.EquipItem(item, false);
            yield return Sec(1f);
            SetFlightLevel(level);

            Vector3 ground = p.transform.position;
            ground.y = ZoneSystem.instance.GetGroundHeight(ground);
            p.m_stamina = p.GetMaxStamina();
            MoveTo(ground + Vector3.up * 25f);
            yield return Sec(0.6f);

            flightXp.Clear(); staminaUsed.Clear(); messages.Clear();
            Skills.Skill skill = p.GetSkills().GetSkill(FlightSkill);
            float before = skill.m_accumulator;
            int press = Time.frameCount + 1;
            jumpFrame = press;
            while (Time.frameCount <= press) yield return null;
            float gain = skill.m_accumulator - before;

            yield return Sec(2.2f);
            if (shot != null) yield return Shot(shot);

            flap = new FlapResult
            {
                Wearing = Wings(p),
                Stamina = staminaUsed.Where(s => s.frame == press).Sum(s => s.value),
                PressXp = flightXp.Where(x => x.frame == press).Select(x => x.value).ToList(),
                LaterXp = flightXp.Where(x => x.frame > press).Select(x => x.value).ToList(),
                Message = messages.FirstOrDefault(m => m.Contains("will not beat")),
                AccumulatorGain = gain
            };
            Log($"{tier} at {level}: stamina {flap.Stamina}, press xp [{string.Join(",", flap.PressXp)}], glide xp [{string.Join(",", flap.LaterXp)}], gain {gain}");

            MoveTo(ground + Vector3.up * 0.5f);
            yield return Sec(2.5f);
        }

        IEnumerator Flight()
        {
            yield return TryFlap("Trainer", 0f, "trainer-flight");
            Check(flap.Wearing == PrefabName("Trainer"), "Trainer: the mod sees it worn", flap.Wearing ?? "nothing");
            Check(Near(flap.Stamina, 20f), "Trainer: flaps at skill 0 for 20 stamina", $"used {flap.Stamina}");
            Check(flap.PressXp.Any(v => Near(v, 0.8f)), "Trainer: a flap teaches 0.8 XP (double)", string.Join(",", flap.PressXp));
            Check(flap.LaterXp.Count > 0 && flap.LaterXp.All(v => Near(v, 0.4f)), "Trainer: a second of glide teaches 0.4 XP (double)", string.Join(",", flap.LaterXp));
            float trainerGain = flap.AccumulatorGain;
            Check(trainerGain > 0f, "Trainer: the skill itself moved", trainerGain.ToString(IC));

            yield return TryFlap("Crude", 0f);
            Check(flap.Stamina == 0f && flap.PressXp.Count == 0 && flap.Message != null, "Crude: will not beat at skill 0",
                $"stamina {flap.Stamina}, message '{flap.Message}'");
            Check(flap.LaterXp.Count > 0 && flap.LaterXp.All(v => Near(v, 0.2f)), "Crude: still glides and teaches 0.2 XP a second", string.Join(",", flap.LaterXp));

            // 18 stamina less 55% x (10/100) of it
            yield return TryFlap("Crude", 10f);
            Check(Near(flap.Stamina, 18f * (1f - 0.55f * 0.10f)), "Crude: flaps at skill 10, costing 18 less skill", $"used {flap.Stamina}");
            Check(flap.PressXp.Any(v => Near(v, 0.4f)), "Crude: a flap teaches 0.4 XP (normal)", string.Join(",", flap.PressXp));

            yield return TryFlap("Trainer", 10f);
            float atTen = flap.AccumulatorGain;
            yield return TryFlap("Crude", 10f);
            Check(flap.AccumulatorGain > 0f && Near(atTen / flap.AccumulatorGain, 2f),
                "the skill moves twice as far per flap on Trainer as on Crude", $"{atTen} vs {flap.AccumulatorGain}");

            yield return TryFlap("Troll", 10f);
            Check(flap.Stamina == 0f && flap.Message != null, "Troll: still gated at 15", $"stamina {flap.Stamina}");
        }

        IEnumerator Logbook()
        {
            terminal.Clear();
            global::Console.instance.TryRunCommand("wov oddities", false, true);
            yield return Sec(1f);
            string trainer = terminal.FirstOrDefault(l => l.Contains("Trainer:"));
            string crude = terminal.FirstOrDefault(l => l.Contains("Crude  :"));
            File.WriteAllLines(Path.Combine(Out, "wov-oddities.txt"), terminal);
            Check(trainer != null && crude != null && trainer.Any(c => c >= '1' && c <= '9'),
                "the logbook counts time on Trainer wings", $"{trainer} / {crude}");
        }

        IEnumerator Relog()
        {
            Player p = Player.m_localPlayer;
            p.EquipItem(Carried("Trainer"), false);
            yield return Sec(1f);
            SetFlightLevel(12f);
            drive = false;
            Game.instance.Logout(true, true);
            yield return WaitFor(() => ZNet.instance == null && FejdStartup.instance != null, 180f);
            if (!waitOk) { Check(false, "back to the main menu", "not within 180 s"); yield break; }
            yield return Sec(5f);
            yield return EnterWorld();
            if (Player.m_localPlayer == null) yield break;
            p = Player.m_localPlayer;
            int kept = Tiers.Count(t => Carried(t) != null);
            Check(kept == Tiers.Length, "all five pairs survive a save and load", $"{kept} of {Tiers.Length}");
            Check(Wings(p) == PrefabName("Trainer"), "Trainer wings are still worn after the load", Wings(p) ?? "nothing");
            float level = p.GetSkills().GetSkill(FlightSkill).m_level;
            Check(Near(level, 12f), "Valkyrie Flight level survives the load", level.ToString(IC));
        }

        IEnumerator Shot(string name)
        {
            Type capture = Type.GetType("UnityEngine.ScreenCapture, UnityEngine.ScreenCaptureModule");
            capture?.GetMethod("CaptureScreenshot", new[] { typeof(string) })
                .Invoke(null, new object[] { Path.Combine(Out, "img", name + ".png") });
            yield return Sec(0.5f);
        }
    }
}
