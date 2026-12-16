using System.Collections.Generic;
using System.Runtime.Serialization;

namespace UnderrailModFramework
{
    [DataContract]
    public sealed class ModuleLoaderConfig
    {
        [DataMember(Order = 1)]
        public bool AutoDiscoverNewModules { get; set; }

        [DataMember(Order = 2)]
        public bool EnableBepInEx { get; set; }

        [DataMember(Order = 3)]
        public List<ModuleEntry> Modules { get; set; }

        public ModuleLoaderConfig()
        {
            AutoDiscoverNewModules = true;
            EnableBepInEx = true;
            Modules = new List<ModuleEntry>();
        }

        [OnDeserializing]
        private void OnDeserializing(StreamingContext context)
        {
            AutoDiscoverNewModules = true;
            EnableBepInEx = true;
            Modules = new List<ModuleEntry>();
        }

        public static ModuleLoaderConfig CreateDefault()
        {
            var cfg = new ModuleLoaderConfig
            {
                AutoDiscoverNewModules = true,
                EnableBepInEx = true
            };
            cfg.Modules.Add(new ModuleEntry
            {
                Id = "AlliesFriendlyFire",
                Enabled = true,
                LoadOrder = 100
            });
            return cfg;
        }

        public ModuleEntry FindEntry(string id)
        {
            if (Modules == null) return null;
            for (int i = 0; i < Modules.Count; i++)
            {
                if (string.Equals(Modules[i].Id, id, System.StringComparison.OrdinalIgnoreCase))
                {
                    return Modules[i];
                }
            }
            return null;
        }
    }

    [DataContract]
    public sealed class ModuleEntry
    {
        [DataMember(Order = 1)]
        public string Id { get; set; }

        [DataMember(Order = 2)]
        public bool Enabled { get; set; }

        [DataMember(Order = 3)]
        public int LoadOrder { get; set; }
    }
}
