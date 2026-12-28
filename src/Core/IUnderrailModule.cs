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

namespace UnderrailModFramework
{
    /// <summary>
    /// Interface implemented by all loadable Underrail mod modules.
    /// Drop a compiled DLL implementing this interface into UnderrailMods/Modules/&lt;ModuleName&gt;/
    /// and enable it in UnderrailMods/modules.json.
    /// </summary>
    public interface IUnderrailModule
    {
        string Id { get; }
        string Name { get; }
        string Version { get; }
        string Author { get; }
        string Description { get; }

        void Initialize(ModContext context);
        void Unload();
    }
}
