using System.Reflection;
using Volo.Abp;
using Volo.Abp.VirtualFileSystem;

namespace Docket.VirtualFileSystem;

public static class AssetVirtualFileSetListExtensions
{
    public static void AddAsset<T>(this VirtualFileSetList list, string? baseFolder = null)
    {
        Check.NotNull(list, nameof(list));
        list.AddAsset(typeof(T).Assembly, baseFolder);
    }

    public static void AddAsset(
        this VirtualFileSetList list,
        Assembly assembly,
        string? baseFolder = null
    )
    {
        Check.NotNull(list, nameof(list));
        Check.NotNull(assembly, nameof(assembly));

        list.Add(new AvaloniaAssetVirtualFileSetInfo(assembly, baseFolder));
    }
}
