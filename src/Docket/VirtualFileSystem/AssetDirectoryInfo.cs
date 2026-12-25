using Microsoft.Extensions.FileProviders;
using Volo.Abp;

namespace Docket.VirtualFileSystem;

public sealed class AssetDirectoryInfo : IFileInfo
{
    public AssetDirectoryInfo(string name, DateTimeOffset lastModified)
    {
        Name = Check.NotNull(name, nameof(name));
        LastModified = lastModified;
    }

    public bool Exists => true;
    public long Length => -1;
    public string? PhysicalPath => null;
    public string Name { get; }
    public DateTimeOffset LastModified { get; }
    public bool IsDirectory => true;

    public Stream CreateReadStream() =>
        throw new InvalidOperationException("Cannot create a stream for a directory.");
}
