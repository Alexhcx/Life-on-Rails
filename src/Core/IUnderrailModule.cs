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
