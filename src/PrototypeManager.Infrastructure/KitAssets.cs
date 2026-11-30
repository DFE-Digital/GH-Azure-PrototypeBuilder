using System.Reflection;

namespace PrototypeManager.Infrastructure;

internal static class KitAssets
{
    private static readonly Assembly Assembly = typeof(KitAssets).Assembly;

    public static byte[] Read(string relativePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);

        var normalised = relativePath.Replace('\\', '/').TrimStart('/');
        var suffix = $".KitAssets.{normalised.Replace('/', '.')}";
        var resourceName = Assembly.GetManifestResourceNames()
            .FirstOrDefault(name => name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"Embedded kit asset '{relativePath}' was not found.");

        using var stream = Assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Embedded kit asset '{relativePath}' could not be opened.");

        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }
}
