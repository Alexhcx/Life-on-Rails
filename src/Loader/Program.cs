using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Forms;
using HarmonyLib;
using UnderrailModFramework;

namespace UnderrailModLoader
{
    internal static class Program
    {
        private static string _gameDir;
        private static string _modsRootDir;
        private static string _libsDir;
        private static string _modulesDir;

        [STAThread]
        private static int Main(string[] args)
        {
            _gameDir = AppDomain.CurrentDomain.BaseDirectory;
            bool dryRun = false;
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
                else
                {
                    gameArgs.Add(args[i]);
                }
            }

            _modsRootDir = Path.Combine(_gameDir, "UnderrailMods");
            _libsDir = Path.Combine(_modsRootDir, "lib");
            _modulesDir = Path.Combine(_modsRootDir, "Modules");

            AppDomain.CurrentDomain.AssemblyResolve += OnAssemblyResolve;

            return RunBootstrap(gameArgs.ToArray(), dryRun);
        }

        private static Assembly OnAssemblyResolve(object sender, ResolveEventArgs args)
        {
            try
            {
                string simpleName = new AssemblyName(args.Name).Name;
                if (string.IsNullOrEmpty(simpleName)) return null;

                string[] candidates =
                {
                    Path.Combine(_libsDir, simpleName + ".dll"),
                    Path.Combine(_gameDir, simpleName + ".dll"),
                    Path.Combine(_gameDir, simpleName + ".exe"),
                    Path.Combine(_modulesDir, simpleName + ".dll")
                };

                for (int i = 0; i < candidates.Length; i++)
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

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int RunBootstrap(string[] gameArgs, bool dryRun)
        {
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

                logger.Info("Loading underrail.exe...");
                Assembly gameAsm = Assembly.LoadFrom(underrailExe);

                var gameApi = new UnderrailGameApi(gameAsm, logger.CreateScoped("GameApi"));
                if (!gameApi.IsInitialized)
                {
                    logger.Warn("UnderrailGameApi could not resolve all symbols. Dependent modules may remain inactive.");
                }

                LoadModules(gameApi, logger, loadedModules);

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
            ModuleLoaderConfig config = JsonConfig.LoadOrCreate(configPath, ModuleLoaderConfig.CreateDefault, logger);
            bool configDirty = false;

            var dllFiles = new List<string>();
            dllFiles.AddRange(Directory.GetFiles(_modulesDir, "*.dll", SearchOption.TopDirectoryOnly));
            foreach (string subDir in Directory.GetDirectories(_modulesDir))
            {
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
