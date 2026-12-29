using System.Reflection;
using System.Runtime.Loader;
using HydrogenPlayer.Plugins.Abstractions;

namespace HydrogenPlayer.Plugins;

internal sealed class PluginLoadContext : AssemblyLoadContext
{
    private readonly string _pluginDirectory;
    private readonly AssemblyDependencyResolver? _resolver;
    private readonly string _abstractionsName = typeof(IHydrogenPlayerPlugin).Assembly.GetName().Name!;

    public PluginLoadContext(string assemblyPath) : base(isCollectible: true)
    {
        _pluginDirectory = Path.GetDirectoryName(assemblyPath)!;
        try
        {
            _resolver = new AssemblyDependencyResolver(assemblyPath);
        }
        catch (InvalidOperationException)
        {
            _resolver = null;
        }
    }

    protected override Assembly? Load(AssemblyName assemblyName)
    {
        // The contract assembly must be shared with the host so plugin instances
        // are assignable to IHydrogenPlayerPlugin across the isolation boundary.
        if (string.Equals(assemblyName.Name, _abstractionsName, StringComparison.OrdinalIgnoreCase))
            return null;

        var resolved = _resolver?.ResolveAssemblyToPath(assemblyName);
        if (!string.IsNullOrEmpty(resolved) && File.Exists(resolved))
            return LoadFromAssemblyPath(resolved);

        var local = Path.Combine(_pluginDirectory, assemblyName.Name + ".dll");
        return File.Exists(local) ? LoadFromAssemblyPath(local) : null;
    }

    protected override IntPtr LoadUnmanagedDll(string unmanagedDllName)
    {
        var resolved = _resolver?.ResolveUnmanagedDllToPath(unmanagedDllName);
        if (!string.IsNullOrEmpty(resolved) && File.Exists(resolved))
            return LoadUnmanagedDllFromPath(resolved);

        foreach (var extension in new[] { ".dll", ".so", ".dylib" })
        {
            var local = Path.Combine(_pluginDirectory, unmanagedDllName + extension);
            if (File.Exists(local))
                return LoadUnmanagedDllFromPath(local);
        }

        return IntPtr.Zero;
    }
}
