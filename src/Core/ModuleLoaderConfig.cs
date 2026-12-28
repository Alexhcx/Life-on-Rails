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
