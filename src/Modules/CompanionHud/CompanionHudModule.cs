/*
    Copyright (C) 2026 alexhcx

    This program is free software: you can redistribute it and/or modify
    it under the terms of the GNU General Public License as published by
    the Free Software Foundation, either version 3 of the License, or
    (at your option) any later version.

    This program is distributed in the hope that it will be useful,
    but WITHOUT ANY WARRANTY; without even the implied warranty of
    MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
    GNU General Public License for more details.

    You should have received a copy of the GNU General Public License
    along with this program.  If not, see <https://www.gnu.org/licenses/>.

    Contact: ale.df.hc@gmail.com
*/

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
        [DataMember(Order = 3)] public bool ShowCompanionStance { get; set; }
        [DataMember(Order = 4)] public bool ShowCompanionAction { get; set; }
        [DataMember(Order = 5)] public bool ShowCompanionTarget { get; set; }
        [DataMember(Order = 6)] public bool ShowWaitingCompanion { get; set; }

        public CompanionHudConfig() { SetDefaults(); }

        [OnDeserializing]
        private void OnDeserializing(StreamingContext context) { SetDefaults(); }

        private void SetDefaults()
        {
            Scale = 0.75f;
            Gap = 8;
            ShowCompanionStance = ShowCompanionAction = ShowCompanionTarget = ShowWaitingCompanion = true;
        }
    }

    public sealed class CompanionHudModule : IUnderrailModule
    {
        public string Id { get { return "CompanionHud"; } }
        public string Name { get { return "Companion HUD"; } }
        public string Version { get { return "1.1.0"; } }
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
            context.SaveConfig(config);
            _context = context;
            _hud = new NativeHud(context.GameApi.GameAssembly, config);
            Type hooks = typeof(CompanionHudModule);
            context.Harmony.Patch(_hud.DrawPanel, transpiler: new HarmonyMethod(hooks, "PositionIndicators"),
                postfix: new HarmonyMethod(hooks, "DrawStatus"));
            try { _hud.EnableStatus(context.GameApi.GameAssembly); }
            catch (Exception ex) { context.Logger.Warn("Companion status text unavailable: " + ex.GetBaseException()); }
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

        private static void DrawStatus(object __instance, object __1)
        {
            if (_hud == null || _panel == null || !_panel.IsAlive) return;
            try { _hud.DrawStatus(__instance, __1, _context.GameApi); }
            catch (Exception ex)
            {
                _hud.DisableStatus();
                _context.Logger.Warn("Disabled companion text; keeping the portrait: " + ex.GetBaseException());
            }
        }

        private static int IndicatorY(int localY, object panel)
        {
            return IsCompanionPanel(panel) ? localY + _hud.RowOffset : localY;
        }

        // The native combat and focus offsets already include the player panel's top-left
        // margin. Both rows share X; translate only the face's local Y, never the texture coordinates.
        private static IEnumerable<CodeInstruction> PositionIndicators(IEnumerable<CodeInstruction> instructions)
        {
            MethodInfo indicatorY = AccessTools.Method(typeof(CompanionHudModule), "IndicatorY");
            bool localPosition = false;
            foreach (CodeInstruction instruction in instructions)
            {
                yield return instruction;
                if (localPosition && instruction.LoadsField(_hud.PointY))
                {
                    yield return new CodeInstruction(OpCodes.Ldarg_0);
                    yield return new CodeInstruction(OpCodes.Call, indicatorY);
                }
                localPosition = instruction.Calls(_hud.LocalPosition);
            }
        }
    }
}
