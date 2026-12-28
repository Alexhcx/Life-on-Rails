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
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using HarmonyLib;
using UnderrailModFramework;

namespace UnderrailModLoader
{
    /// <summary>
    /// Entry point with zero references to HarmonyLib or UnderrailModFramework so that
    /// AppDomain.AssemblyResolve is always registered before any external assembly is bound.
    /// </summary>
    internal static class Program
    {
        private static string _gameDir;
        private static string _modsRootDir;
        private static string _libsDir;
        private static string _modulesDir;
        private static string _bepInExContainerDir;
        private static string _bepInExRootDir;
        private static string _bepInExCoreDir;
        private static string _bepInExLauncherExe;
        private static bool _useBepInEx;

        [STAThread]
        private static int Main(string[] args)
        {
            _gameDir = AppDomain.CurrentDomain.BaseDirectory;
            bool dryRun = false;
            bool noBepInEx = false;
            var gameArgs = new List<string>();

            for (int i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], "--game-dir", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                {
                    _gameDir = Path.GetFullPath(args[++i]);
                }
                else if (string.Equals(args[i], "--dry-run", StringComparison.OrdinalIgnoreCase))
                {
                    dryRun = true;
                }
                else if (string.Equals(args[i], "--no-bepinex", StringComparison.OrdinalIgnoreCase))
                {
                    noBepInEx = true;
                }
                else
                {
                    gameArgs.Add(args[i]);
                }
            }

            _modsRootDir = Path.Combine(_gameDir, "UnderrailMods");
            _libsDir = Path.Combine(_modsRootDir, "lib");
            _modulesDir = Path.Combine(_modsRootDir, "Modules");

            bool bepConfigEnabled = ReadEnableBepInExSetting(Path.Combine(_modsRootDir, "modules.json"));
            bool bepFound = TryFindBepInExInstallation(
                _gameDir,
                _modulesDir,
                out _bepInExContainerDir,
                out _bepInExRootDir,
                out _bepInExCoreDir,
                out _bepInExLauncherExe);

            _useBepInEx = !noBepInEx && bepConfigEnabled && bepFound;

            AppDomain.CurrentDomain.AssemblyResolve += OnAssemblyResolve;

            return InvokeBootstrap(
                _gameDir,
                _modsRootDir,
                _modulesDir,
                _bepInExContainerDir,
                _bepInExRootDir,
                _bepInExCoreDir,
                _bepInExLauncherExe,
                _useBepInEx,
                bepFound,
                bepConfigEnabled,
                noBepInEx,
                gameArgs.ToArray(),
                dryRun);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int InvokeBootstrap(
            string gameDir,
            string modsRootDir,
            string modulesDir,
            string bepInExContainerDir,
            string bepInExRootDir,
            string bepInExCoreDir,
            string bepInExLauncherExe,
            bool useBepInEx,
            bool bepFound,
            bool bepConfigEnabled,
            bool noBepInEx,
            string[] gameArgs,
            bool dryRun)
        {
            return BootstrapRunner.Run(
                gameDir,
                modsRootDir,
                modulesDir,
                bepInExContainerDir,
                bepInExRootDir,
                bepInExCoreDir,
                bepInExLauncherExe,
                useBepInEx,
                bepFound,
                bepConfigEnabled,
                noBepInEx,
                gameArgs,
                dryRun);
        }

        private static bool ReadEnableBepInExSetting(string configPath)
        {
            try
            {
                if (!File.Exists(configPath)) return true;
                string raw = File.ReadAllText(configPath, Encoding.UTF8);
                Match match = Regex.Match(
                    raw,
                    "\"EnableBepInEx\"\\s*:\\s*(true|false)",
                    RegexOptions.IgnoreCase);
                if (match.Success)
                {
                    return string.Equals(match.Groups[1].Value, "true", StringComparison.OrdinalIgnoreCase);
                }
            }
            catch
            {
                // Default to enabled if modules.json cannot be pre-read.
            }
            return true;
        }

        private static bool TryFindBepInExInstallation(
            string gameDir,
            string modulesDir,
            out string containerDir,
            out string bepRootDir,
            out string bepCoreDir,
            out string launcherExe)
        {
            // 1. Prefer organized installation under UnderrailMods\Modules\<FolderName>\
            if (Directory.Exists(modulesDir))
            {
                string[] subDirs = Directory.GetDirectories(modulesDir);
                Array.Sort(subDirs, StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < subDirs.Length; i++)
                {
                    if (TryCheckBepInExContainer(subDirs[i], out containerDir, out bepRootDir, out bepCoreDir, out launcherExe))
                    {
                        return true;
                    }
                }

                // 2. Also support placing BepInEx directly under UnderrailMods\Modules\
                if (TryCheckBepInExContainer(modulesDir, out containerDir, out bepRootDir, out bepCoreDir, out launcherExe))
                {
                    return true;
                }
            }

            // 3. Fallback to legacy installation in the game root directory
            if (TryCheckBepInExContainer(gameDir, out containerDir, out bepRootDir, out bepCoreDir, out launcherExe))
            {
                return true;
            }

            containerDir = null;
            bepRootDir = null;
            bepCoreDir = null;
            launcherExe = null;
            return false;
        }

        private static bool TryCheckBepInExContainer(
            string candidateDir,
            out string containerDir,
            out string bepRootDir,
            out string bepCoreDir,
            out string launcherExe)
        {
            if (!string.IsNullOrEmpty(candidateDir) && Directory.Exists(candidateDir))
            {
                string launcher = Path.Combine(candidateDir, "BepInEx.NET.Framework.Launcher.exe");
                string root = Path.Combine(candidateDir, "BepInEx");
                string core = Path.Combine(root, "core");
                if (File.Exists(launcher) && File.Exists(Path.Combine(core, "0Harmony.dll")))
                {
                    containerDir = candidateDir;
                    bepRootDir = root;
                    bepCoreDir = core;
                    launcherExe = launcher;
                    return true;
                }
            }

            containerDir = null;
            bepRootDir = null;
            bepCoreDir = null;
            launcherExe = null;
            return false;
        }

        internal static bool IsBepInExDirectory(string dir)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return false;

            if (File.Exists(Path.Combine(dir, "BepInEx.NET.Framework.Launcher.exe"))) return true;
            if (Directory.Exists(Path.Combine(dir, "BepInEx", "core"))) return true;
            if (File.Exists(Path.Combine(dir, "core", "BepInEx.Core.dll"))) return true;

            return false;
        }

        private static Assembly OnAssemblyResolve(object sender, ResolveEventArgs args)
        {
            try
            {
                string simpleName = new AssemblyName(args.Name).Name;
                if (string.IsNullOrEmpty(simpleName)) return null;

                // Reuse any already-loaded assembly with the same simple name (critical so 0Harmony 2.2.2
                // references bind cleanly to BepInEx's already-loaded HarmonyX 2.10.1 instance).
                foreach (Assembly loaded in AppDomain.CurrentDomain.GetAssemblies())
                {
                    if (string.Equals(loaded.GetName().Name, simpleName, StringComparison.OrdinalIgnoreCase))
                    {
                        return loaded;
                    }
                }

                var candidates = new List<string>();
                if (_useBepInEx)
                {
                    if (!string.IsNullOrEmpty(_bepInExCoreDir))
                    {
                        candidates.Add(Path.Combine(_bepInExCoreDir, simpleName + ".dll"));
                    }
                    if (!string.IsNullOrEmpty(_bepInExContainerDir))
                    {
                        candidates.Add(Path.Combine(_bepInExContainerDir, simpleName + ".dll"));
                        candidates.Add(Path.Combine(_bepInExContainerDir, simpleName + ".exe"));
                    }
                }

                // Never load UnderrailMods\lib\0Harmony.dll when BepInEx's 0Harmony.dll is active
                bool skipModHarmony = _useBepInEx && string.Equals(simpleName, "0Harmony", StringComparison.OrdinalIgnoreCase);
                if (!skipModHarmony)
                {
                    candidates.Add(Path.Combine(_libsDir, simpleName + ".dll"));
                }

                candidates.Add(Path.Combine(_gameDir, simpleName + ".dll"));
                candidates.Add(Path.Combine(_gameDir, simpleName + ".exe"));
                candidates.Add(Path.Combine(_modulesDir, simpleName + ".dll"));

                for (int i = 0; i < candidates.Count; i++)
                {
                    if (File.Exists(candidates[i]))
                    {
                        return Assembly.LoadFrom(candidates[i]);
                    }
                }

                if (Directory.Exists(_modulesDir))
                {
                    foreach (string subDir in Directory.GetDirectories(_modulesDir))
                    {
                        if (IsBepInExDirectory(subDir)) continue;

                        string p = Path.Combine(subDir, simpleName + ".dll");
                        if (File.Exists(p))
                        {
                            return Assembly.LoadFrom(p);
                        }
                    }
                }
            }
            catch
            {
                // Ignore resolver errors and let CLR continue default probing.
            }
            return null;
        }
    }

    internal static class BootstrapRunner
    {
        private static string _gameDir;
        private static string _modsRootDir;
        private static string _modulesDir;
        private static string _bepInExContainerDir;
        private static string _bepInExRootDir;
        private static string _bepInExCoreDir;
        private static string _bepInExLauncherExe;

        // State used during BepInEx coexistence callback
        private static ModLogger _bepLogger;
        private static List<IUnderrailModule> _bepLoadedModules;
        private static bool _bepDryRun;
        private static bool _bepModulesInitialized;
        private static Harmony _bepBridgeHarmony;

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AllocConsole();

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetConsoleWindow();

        internal static int Run(
            string gameDir,
            string modsRootDir,
            string modulesDir,
            string bepInExContainerDir,
            string bepInExRootDir,
            string bepInExCoreDir,
            string bepInExLauncherExe,
            bool useBepInEx,
            bool bepFound,
            bool bepConfigEnabled,
            bool noBepInEx,
            string[] gameArgs,
            bool dryRun)
        {
            _gameDir = gameDir;
            _modsRootDir = modsRootDir;
            _modulesDir = modulesDir;
            _bepInExContainerDir = bepInExContainerDir;
            _bepInExRootDir = bepInExRootDir;
            _bepInExCoreDir = bepInExCoreDir;
            _bepInExLauncherExe = bepInExLauncherExe;

            string logDir = Path.Combine(_modsRootDir, "logs");
            string logPath = Path.Combine(logDir, "modloader.log");
            try
            {
                if (!Directory.Exists(logDir)) Directory.CreateDirectory(logDir);
                if (File.Exists(logPath)) File.Delete(logPath);
            }
            catch { }

            var logger = new ModLogger(logPath, "Loader");
            logger.Info("=== UnderrailModLoader started ===");
            logger.Info("GameDir: " + _gameDir);
            logger.Info("ModsRoot: " + _modsRootDir);
            logger.Info("Harmony assembly: " + typeof(Harmony).Assembly.FullName + " (" + typeof(Harmony).Assembly.Location + ")");

            string underrailExe = Path.Combine(_gameDir, "underrail.exe");
            if (!File.Exists(underrailExe))
            {
                string msg = "underrail.exe not found in: " + _gameDir +
                             "\nCopy the mod files into your Underrail installation folder.";
                logger.Error(msg);
                if (!dryRun)
                {
                    MessageBox.Show(msg, "UnderrailModLoader", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                return 1;
            }

            var loadedModules = new List<IUnderrailModule>();

            try
            {
                Environment.CurrentDirectory = _gameDir;

                if (useBepInEx)
                {
                    return RunWithBepInEx(gameArgs, dryRun, logger, loadedModules);
                }

                if (noBepInEx)
                {
                    logger.Info("Running in standalone mode (BepInEx disabled via --no-bepinex).");
                }
                else if (bepFound && !bepConfigEnabled)
                {
                    logger.Info("Running in standalone mode (BepInEx detected at '" + _bepInExContainerDir + "', disabled via modules.json EnableBepInEx=false).");
                }
                else
                {
                    logger.Info("Running in standalone mode (BepInEx not detected).");
                }

                logger.Info("Loading underrail.exe...");
                Assembly gameAsm = Assembly.LoadFrom(underrailExe);

                InitializeFrameworkAndModules(gameAsm, logger, loadedModules);

                if (dryRun)
                {
                    logger.Info("Dry-run completed successfully (" + loadedModules.Count + " module(s) loaded).");
                    Console.WriteLine("DRY-RUN OK: " + loadedModules.Count + " module(s) initialized.");
                    return 0;
                }

                MethodInfo entryPoint = gameAsm.EntryPoint;
                if (entryPoint == null)
                {
                    throw new InvalidOperationException("underrail.exe does not have a valid EntryPoint.");
                }

                logger.Info("Launching Underrail (" + entryPoint.DeclaringType.FullName + "::" + entryPoint.Name + ")...");
                ParameterInfo[] epParams = entryPoint.GetParameters();
                object[] invokeArgs = epParams.Length == 0 ? null : new object[] { gameArgs };
                entryPoint.Invoke(null, invokeArgs);
                return 0;
            }
            catch (TargetInvocationException tie)
            {
                Exception inner = tie.InnerException ?? tie;
                logger.Error("Exception while running Underrail.", inner);
                if (!dryRun)
                {
                    MessageBox.Show("Error while running Underrail:\n" + inner.Message + "\n\nSee log at:\n" + logPath,
                        "UnderrailModLoader", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                else
                {
                    Console.Error.WriteLine(inner.ToString());
                }
                return 2;
            }
            catch (Exception ex)
            {
                logger.Error("Fatal error in UnderrailModLoader.", ex);
                if (!dryRun)
                {
                    MessageBox.Show("Fatal error in UnderrailModLoader:\n" + ex.Message + "\n\nSee log at:\n" + logPath,
                        "UnderrailModLoader", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                else
                {
                    Console.Error.WriteLine(ex.ToString());
                }
                return 3;
            }
            finally
            {
                if (_bepBridgeHarmony != null)
                {
                    try { _bepBridgeHarmony.UnpatchAll(_bepBridgeHarmony.Id); }
                    catch { }
                    _bepBridgeHarmony = null;
                }

                for (int i = loadedModules.Count - 1; i >= 0; i--)
                {
                    try
                    {
                        loadedModules[i].Unload();
                        logger.Info("Module unloaded: " + loadedModules[i].Id);
                    }
                    catch (Exception ex)
                    {
                        logger.Error("Error unloading module " + loadedModules[i].Id, ex);
                    }
                }
                logger.Info("=== UnderrailModLoader finished ===");
            }
        }

        private static int RunWithBepInEx(
            string[] gameArgs,
            bool dryRun,
            ModLogger logger,
            List<IUnderrailModule> loadedModules)
        {
            logger.Info("BepInEx detected! Starting in BepInEx coexistence mode (compatible with Flippy Switchy and other BepInEx plugins).");
            logger.Info("BepInEx container: " + _bepInExContainerDir);
            logger.Info("BepInEx root: " + _bepInExRootDir);
            logger.Info("BepInEx launcher: " + _bepInExLauncherExe);

            _bepLogger = logger;
            _bepLoadedModules = loadedModules;
            _bepDryRun = dryRun;
            _bepModulesInitialized = false;

            Assembly bepLauncherAsm = Assembly.LoadFrom(_bepInExLauncherExe);
            Assembly bepPreloaderCoreAsm = Assembly.Load("BepInEx.Preloader.Core");
            Assembly bepCoreAsm = Assembly.Load("BepInEx.Core");

            const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;

            // 1. Initialize BepInEx's PlatformUtils & Paths BEFORE any HarmonyX detour touches MonoMod's PlatformHelper.Current
            Type platformUtilsType = bepPreloaderCoreAsm.GetType("BepInEx.Preloader.Core.PlatformUtils", false);
            MethodInfo setPlatform = platformUtilsType != null
                ? platformUtilsType.GetMethod("SetPlatform", Any, null, Type.EmptyTypes, null)
                : null;

            Type pathsType = bepCoreAsm.GetType("BepInEx.Paths", false);
            MethodInfo setExecutablePath = pathsType != null
                ? pathsType.GetMethod("SetExecutablePath", Any, null, new[] { typeof(string), typeof(string), typeof(string), typeof(bool), typeof(string[]) }, null)
                : null;

            Type bepProgramType = bepLauncherAsm.GetType("BepInEx.NET.Framework.Launcher.Program", false);
            PropertyInfo resolveDirsProp = bepProgramType != null ? bepProgramType.GetProperty("ResolveDirectories", Any) : null;

            Type sharedEntryType = bepLauncherAsm.GetType("BepInEx.NET.Shared.SharedEntrypoint", false);
            MethodInfo remoteResolve = sharedEntryType != null
                ? sharedEntryType.GetMethod("RemoteResolve", Any, null, new[] { typeof(List<string>) }, null)
                : null;
            MethodInfo localResolve = sharedEntryType != null
                ? sharedEntryType.GetMethod("LocalResolve", Any, null, new[] { typeof(object), typeof(ResolveEventArgs) }, null)
                : null;

            Type assemblyFixesType = bepLauncherAsm.GetType("BepInEx.NET.Framework.Launcher.RuntimeFixes.AssemblyFixes", false);
            MethodInfo assemblyFixesExecute = assemblyFixesType != null
                ? assemblyFixesType.GetMethod("Execute", Any, null, new[] { typeof(Assembly) }, null)
                : null;

            Type runnerType = bepLauncherAsm.GetType("BepInEx.NET.Framework.Launcher.NetPreloaderRunner", false);
            MethodInfo preloaderMain = runnerType != null
                ? runnerType.GetMethod("PreloaderMain", Any, null, new[] { typeof(string[]) }, null)
                : null;

            if (setPlatform == null || setExecutablePath == null || assemblyFixesExecute == null || preloaderMain == null)
            {
                throw new MissingMethodException("Unsupported BepInEx.NET.Framework.Launcher.exe layout.");
            }

            if (resolveDirsProp != null)
            {
                var resolveDirs = resolveDirsProp.GetValue(null, null) as List<string>;
                if (resolveDirs != null && !resolveDirs.Contains(_bepInExCoreDir))
                {
                    resolveDirs.Add(_bepInExCoreDir);
                    if (remoteResolve != null)
                    {
                        var handler = remoteResolve.Invoke(null, new object[] { resolveDirs }) as ResolveEventHandler;
                        if (handler != null) AppDomain.CurrentDomain.AssemblyResolve += handler;
                    }
                }
            }

            setPlatform.Invoke(null, null);

            string virtualExePath = Path.Combine(_gameDir, Path.GetFileName(Assembly.GetExecutingAssembly().Location));
            setExecutablePath.Invoke(null, new object[] { virtualExePath, _bepInExRootDir, null, false, null });

            if (localResolve != null)
            {
                var localHandler = (ResolveEventHandler)Delegate.CreateDelegate(typeof(ResolveEventHandler), localResolve);
                AppDomain.CurrentDomain.AssemblyResolve += localHandler;
            }

            // 1b. Allocate a Windows console window if BepInEx's [Logging.Console] Enabled = true.
            // BepInEx.NET.Framework.Launcher.exe is a console-subsystem exe so PreloaderMain calls
            // ConsoleManager.Initialize(alreadyActive: true, true) assuming a console already exists.
            if (!dryRun)
            {
                TryAllocateBepInExConsole(bepCoreAsm, logger);
            }

            // 2. Attach HarmonyX bridge hooks:
            //    - Prefix on Paths.SetExecutablePath preserves custom _bepInExRootDir when NetPreloader.Start
            //      re-invokes SetExecutablePath(underrail.exe, null, ...)
            //    - Postfix on AssemblyFixes.Execute initializes our modules right after BepInEx loads plugins
            _bepBridgeHarmony = new Harmony("underrail.modloader.bepinex.bridge");
            _bepBridgeHarmony.Patch(
                setExecutablePath,
                prefix: new HarmonyMethod(typeof(BootstrapRunner), "OnBepInExSetExecutablePathPrefix"));
            _bepBridgeHarmony.Patch(
                assemblyFixesExecute,
                postfix: new HarmonyMethod(typeof(BootstrapRunner), "OnBepInExAssemblyFixesPostfix"));

            logger.Info("Hooked BepInEx Paths.SetExecutablePath & AssemblyFixes.Execute; handing control to BepInEx preloader and plugin chainloader...");

            // 3. Run BepInEx preloader, plugin chainloader (FlippySwitchy etc.), our postfix, and underrail.exe
            preloaderMain.Invoke(null, new object[] { gameArgs });

            if (!_bepModulesInitialized)
            {
                logger.Warn("BepInEx exited before reaching AssemblyFixes.Execute (check BepInEx/LogOutput.log for details).");
                return 1;
            }

            return 0;
        }

        private static void OnBepInExSetExecutablePathPrefix(ref string __1)
        {
            if (string.IsNullOrEmpty(__1) && !string.IsNullOrEmpty(_bepInExRootDir))
            {
                __1 = _bepInExRootDir;
            }
        }

        private static void OnBepInExAssemblyFixesPostfix(Assembly __0)
        {
            if (_bepModulesInitialized || __0 == null || _bepLogger == null) return;
            _bepModulesInitialized = true;

            try
            {
                _bepLogger.Info("BepInEx finished loading plugins! Initializing UnderrailModFramework modules on shared assembly: " + __0.FullName);
                InitializeFrameworkAndModules(__0, _bepLogger, _bepLoadedModules);

                if (_bepDryRun)
                {
                    _bepLogger.Info("Dry-run completed successfully in BepInEx coexistence mode (" + _bepLoadedModules.Count + " module(s) loaded).");
                    Console.WriteLine("DRY-RUN OK (BepInEx coexistence): " + _bepLoadedModules.Count + " module(s) initialized.");

                    MethodInfo ep = __0.EntryPoint;
                    if (ep != null && _bepBridgeHarmony != null)
                    {
                        _bepBridgeHarmony.Patch(
                            ep,
                            prefix: new HarmonyMethod(typeof(BootstrapRunner), "OnDryRunSkipGameEntryPrefix"));
                    }
                }
                else
                {
                    _bepLogger.Info("All UnderrailModFramework modules initialized alongside BepInEx. Launching Underrail...");
                }
            }
            catch (Exception ex)
            {
                _bepLogger.Error("Error initializing UnderrailModFramework modules during BepInEx coexistence.", ex);
            }
        }

        private static bool OnDryRunSkipGameEntryPrefix()
        {
            return false;
        }

        private static void TryAllocateBepInExConsole(Assembly bepCoreAsm, ModLogger logger)
        {
            try
            {
                bool consoleEnabled = true;
                Type consoleMgrType = bepCoreAsm.GetType("BepInEx.ConsoleManager", false);
                if (consoleMgrType != null)
                {
                    PropertyInfo enabledProp = consoleMgrType.GetProperty(
                        "ConsoleEnabled",
                        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                    if (enabledProp != null)
                    {
                        object val = enabledProp.GetValue(null, null);
                        if (val is bool) consoleEnabled = (bool)val;
                    }
                }

                if (consoleEnabled && GetConsoleWindow() == IntPtr.Zero)
                {
                    if (AllocConsole())
                    {
                        var stdOut = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
                        Console.SetOut(stdOut);
                        var stdErr = new StreamWriter(Console.OpenStandardError()) { AutoFlush = true };
                        Console.SetError(stdErr);
                        logger.Info("Allocated BepInEx console window ([Logging.Console] Enabled=true).");
                    }
                }
            }
            catch (Exception ex)
            {
                logger.Warn("Could not allocate BepInEx console window: " + ex.Message);
            }
        }

        private static void InitializeFrameworkAndModules(
            Assembly gameAsm,
            ModLogger logger,
            List<IUnderrailModule> loadedModules)
        {
            var gameApi = new UnderrailGameApi(gameAsm, logger.CreateScoped("GameApi"));
            if (!gameApi.IsInitialized)
            {
                logger.Warn("UnderrailGameApi could not resolve all symbols. Dependent modules may remain inactive.");
            }

            LoadModules(gameApi, logger, loadedModules);
        }

        private sealed class DiscoveredModule
        {
            public IUnderrailModule Instance;
            public string ModuleDirectory;
            public string DllPath;
            public int LoadOrder;
        }

        private static void LoadModules(UnderrailGameApi gameApi, ModLogger logger, List<IUnderrailModule> loadedModules)
        {
            if (!Directory.Exists(_modulesDir))
            {
                Directory.CreateDirectory(_modulesDir);
            }

            string configPath = Path.Combine(_modsRootDir, "modules.json");
            bool configHasEnableBepInEx = true;
            if (File.Exists(configPath))
            {
                try
                {
                    string rawConfig = File.ReadAllText(configPath, Encoding.UTF8);
                    configHasEnableBepInEx = rawConfig.IndexOf("\"EnableBepInEx\"", StringComparison.OrdinalIgnoreCase) >= 0;
                }
                catch { }
            }

            ModuleLoaderConfig config = JsonConfig.LoadOrCreate(configPath, ModuleLoaderConfig.CreateDefault, logger);
            bool configDirty = !configHasEnableBepInEx;

            var dllFiles = new List<string>();
            if (!Program.IsBepInExDirectory(_modulesDir))
            {
                dllFiles.AddRange(Directory.GetFiles(_modulesDir, "*.dll", SearchOption.TopDirectoryOnly));
            }

            foreach (string subDir in Directory.GetDirectories(_modulesDir))
            {
                if (Program.IsBepInExDirectory(subDir))
                {
                    logger.Info("Skipping BepInEx directory during framework module scan: " + subDir);
                    continue;
                }
                dllFiles.AddRange(Directory.GetFiles(subDir, "*.dll", SearchOption.TopDirectoryOnly));
            }

            var toLoad = new List<DiscoveredModule>();

            foreach (string dllPath in dllFiles)
            {
                string fileName = Path.GetFileName(dllPath);
                if (string.Equals(fileName, "0Harmony.dll", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(fileName, "UnderrailModFramework.dll", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                try
                {
                    Assembly modAsm = Assembly.LoadFrom(dllPath);
                    Type[] types;
                    try
                    {
                        types = modAsm.GetTypes();
                    }
                    catch (ReflectionTypeLoadException rtle)
                    {
                        types = rtle.Types.Where(t => t != null).ToArray();
                    }

                    foreach (Type type in types)
                    {
                        if (type.IsAbstract || type.IsInterface) continue;
                        if (!typeof(IUnderrailModule).IsAssignableFrom(type)) continue;

                        var instance = (IUnderrailModule)Activator.CreateInstance(type);
                        ModuleEntry entry = config.FindEntry(instance.Id);

                        if (entry == null)
                        {
                            if (!config.AutoDiscoverNewModules)
                            {
                                logger.Info("Module ignored (AutoDiscoverNewModules=false): " + instance.Id);
                                continue;
                            }
                            entry = new ModuleEntry
                            {
                                Id = instance.Id,
                                Enabled = true,
                                LoadOrder = 100
                            };
                            config.Modules.Add(entry);
                            configDirty = true;
                            logger.Info("Discovered new module and added to modules.json: " + instance.Id);
                        }

                        if (!entry.Enabled)
                        {
                            logger.Info("Module disabled in modules.json: " + instance.Id);
                            continue;
                        }

                        toLoad.Add(new DiscoveredModule
                        {
                            Instance = instance,
                            ModuleDirectory = Path.GetDirectoryName(dllPath),
                            DllPath = dllPath,
                            LoadOrder = entry.LoadOrder
                        });
                    }
                }
                catch (Exception ex)
                {
                    logger.Error("Error inspecting module DLL: " + dllPath, ex);
                }
            }

            if (configDirty)
            {
                JsonConfig.Save(configPath, config, logger);
            }

            toLoad.Sort((a, b) =>
            {
                int cmp = a.LoadOrder.CompareTo(b.LoadOrder);
                return cmp != 0 ? cmp : string.Compare(a.Instance.Id, b.Instance.Id, StringComparison.OrdinalIgnoreCase);
            });

            foreach (DiscoveredModule item in toLoad)
            {
                try
                {
                    var harmony = new Harmony("underrail.mod." + item.Instance.Id);
                    var modLogger = logger.CreateScoped(item.Instance.Id);
                    var context = new ModContext(
                        item.Instance.Id,
                        _gameDir,
                        _modsRootDir,
                        item.ModuleDirectory,
                        harmony,
                        modLogger,
                        gameApi);

                    logger.Info(string.Format("Initializing module '{0}' ({1} v{2}) from {3}",
                        item.Instance.Id, item.Instance.Name, item.Instance.Version, Path.GetFileName(item.DllPath)));

                    item.Instance.Initialize(context);
                    loadedModules.Add(item.Instance);

                    logger.Info("Module loaded successfully: " + item.Instance.Id);
                }
                catch (Exception ex)
                {
                    logger.Error("Failed to initialize module '" + item.Instance.Id + "'.", ex);
                }
            }
        }
    }
}
