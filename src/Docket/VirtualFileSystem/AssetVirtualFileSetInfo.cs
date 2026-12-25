using System.Reflection;
using Volo.Abp;
using Volo.Abp.VirtualFileSystem;

namespace Docket.VirtualFileSystem;

public class AvaloniaAssetVirtualFileSetInfo : VirtualFileSetInfo
{
    public Assembly Assembly { get; }
    public string? BaseFolder { get; }

    public AvaloniaAssetVirtualFileSetInfo(Assembly assembly, string? baseFolder = null)
        : base(new AssetFileProvider(assembly, baseFolder))
    {
        Assembly = Check.NotNull(assembly, nameof(assembly));
        BaseFolder = baseFolder;
    }
}
