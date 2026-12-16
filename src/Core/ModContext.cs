using System;
using System.IO;
using HarmonyLib;

namespace UnderrailModFramework
{
    public sealed class ModContext
    {
        public string ModuleId { get; private set; }
        public string GameDirectory { get; private set; }
        public string ModsRootDirectory { get; private set; }
        public string ModuleDirectory { get; private set; }
        public Harmony Harmony { get; private set; }
        public ModLogger Logger { get; private set; }
        public UnderrailGameApi GameApi { get; private set; }

        public ModContext(
            string moduleId,
            string gameDirectory,
            string modsRootDirectory,
            string moduleDirectory,
            Harmony harmony,
            ModLogger logger,
            UnderrailGameApi gameApi)
        {
            ModuleId = moduleId;
            GameDirectory = gameDirectory;
            ModsRootDirectory = modsRootDirectory;
            ModuleDirectory = moduleDirectory;
            Harmony = harmony;
            Logger = logger;
            GameApi = gameApi;
        }

        public string GetConfigPath(string fileName = "config.json")
        {
            return Path.Combine(ModuleDirectory, fileName);
        }

        public T LoadConfig<T>(Func<T> createDefault, string fileName = "config.json") where T : class
        {
            return JsonConfig.LoadOrCreate(GetConfigPath(fileName), createDefault, Logger);
        }

        public void SaveConfig<T>(T config, string fileName = "config.json")
        {
            JsonConfig.Save(GetConfigPath(fileName), config, Logger);
        }
    }
}
