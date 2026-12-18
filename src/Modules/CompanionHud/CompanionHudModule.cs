using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.Serialization;
using HarmonyLib;
using UnderrailModFramework;

namespace CompanionHud
{
    [DataContract]
    public sealed class CompanionHudConfig
    {
        [DataMember(Order = 1)] public float Scale { get; set; }
        [DataMember(Order = 2)] public int Gap { get; set; }

        public CompanionHudConfig() { SetDefaults(); }

        [OnDeserializing]
        private void OnDeserializing(StreamingContext context) { SetDefaults(); }

        private void SetDefaults()
        {
            Scale = 0.75f;
            Gap = 8;
        }
    }

    public sealed class CompanionHudModule : IUnderrailModule
    {
        public string Id { get { return "CompanionHud"; } }
        public string Name { get { return "Companion HUD"; } }
        public string Version { get { return "1.0.0"; } }
        public string Author { get { return "CustomMod"; } }
        public string Description { get { return "Shows the active companion's portrait, bars and effects below the player HUD."; } }

        private static ModContext _context;
        private static NativeHud _hud;
        // The UI owns the panel. Do not keep an old playfield alive after returning to the menu.
        private static WeakReference _panel;

        public void Initialize(ModContext context)
        {
            if (context.GameApi == null || !context.GameApi.IsInitialized ||
                context.GameApi.Companion == null || !context.GameApi.Companion.IsInitialized)
            {
                context.Logger.Warn("Companion API unavailable; skipping the companion HUD.");
                return;
            }
            var config = context.LoadConfig(() => new CompanionHudConfig());
            config.Scale = Math.Max(0.6f, Math.Min(0.9f, config.Scale));
            config.Gap = Math.Max(0, Math.Min(60, config.Gap));
            _context = context;
            _hud = new NativeHud(context.GameApi.GameAssembly, config);
            Type hooks = typeof(CompanionHudModule);
            context.Harmony.Patch(_hud.DrawPanel, transpiler: new HarmonyMethod(hooks, "PositionIndicators"));
            context.Harmony.Patch(_hud.HitTestPanel, postfix: new HarmonyMethod(hooks, "IgnoreHiddenControls"));
            context.Harmony.Patch(_hud.UpdateRoot, prefix: new HarmonyMethod(hooks, "SyncPanel"));
            context.Harmony.Patch(_hud.ToggleHud, postfix: new HarmonyMethod(hooks, "SyncPanel"));
            context.Harmony.Patch(_hud.BuildRoot, postfix: new HarmonyMethod(hooks, "AttachPanel"));
        }

        public void Unload()
        {
            if (_context == null) return;
            _context.Harmony.UnpatchAll(_context.Harmony.Id);
            object panel = _panel == null ? null : _panel.Target;
            if (panel != null) _hud.Remove(panel);
            _panel = null;
            _hud = null;
            _context = null;
        }

        private static void AttachPanel(object __instance)
        {
            try
            {
                // Attach alongside the two built-in panels, before inventory and dialogue windows open.
                _panel = new WeakReference(_hud.CreatePanel(__instance));
            }
            catch (Exception ex)
            {
                _panel = null;
                _context.Logger.Error("Could not create the companion HUD.", ex);
            }
        }

        private static void SyncPanel(object __instance)
        {
            object panel = _panel == null ? null : _panel.Target;
            if (panel == null) return;
            try
            {
                _hud.Sync(__instance, panel, _context.GameApi);
            }
            catch (Exception ex)
            {
                _panel = null;
                _context.Logger.Error("Disabling the companion panel until the HUD is rebuilt.", ex);
                _hud.Hide(panel);
            }
        }

        private static bool IsCompanionPanel(object panel)
        {
            return _panel != null && ReferenceEquals(panel, _panel.Target);
        }

        private static void IgnoreHiddenControls(object __instance, object __0, ref bool __result)
        {
            if (__result && IsCompanionPanel(__instance))
                __result = _hud.HitsVisibleControl(__instance, __0);
        }

        // dl5 draws combat and focus icons using the face's local position, assuming the
        // top-left player panel. Use screen coordinates only for our second row.
        private static IEnumerable<CodeInstruction> PositionIndicators(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
        {
            MethodInfo isCompanion = AccessTools.Method(typeof(CompanionHudModule), "IsCompanionPanel");
            foreach (CodeInstruction instruction in instructions)
            {
                if (!instruction.Calls(_hud.LocalPosition))
                {
                    yield return instruction;
                    continue;
                }
                Label original = generator.DefineLabel();
                Label done = generator.DefineLabel();
                yield return new CodeInstruction(OpCodes.Ldarg_0);
                yield return new CodeInstruction(OpCodes.Call, isCompanion);
                yield return new CodeInstruction(OpCodes.Brfalse, original);
                yield return new CodeInstruction(OpCodes.Callvirt, _hud.ScreenPosition);
                yield return new CodeInstruction(OpCodes.Br, done);
                instruction.labels.Add(original);
                yield return instruction;
                var end = new CodeInstruction(OpCodes.Nop);
                end.labels.Add(done);
                yield return end;
            }
        }
    }
}
