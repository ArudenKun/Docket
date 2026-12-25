using Avalonia.Platform;
using Microsoft.Extensions.FileProviders;
using Volo.Abp;

namespace Docket.VirtualFileSystem;

public sealed class AssetFileInfo : IFileInfo
{
    private readonly Uri _uri;
    private readonly Lazy<long> _length;

    public AssetFileInfo(Uri uri, string name, DateTimeOffset lastModified)
    {
        _uri = Check.NotNull(uri, nameof(uri));
        Name = Check.NotNull(name, nameof(name));
        LastModified = lastModified;
        _length = new Lazy<long>(ComputeLength, LazyThreadSafetyMode.ExecutionAndPublication);
    }

    public bool Exists => true;
    public long Length => _length.Value;
    public string? PhysicalPath => null;
    public string Name { get; }
    public DateTimeOffset LastModified { get; }
    public bool IsDirectory => false;

    public Stream CreateReadStream() => AssetLoader.Open(_uri);

    private long ComputeLength()
    {
        using var stream = CreateReadStream();
        if (stream.CanSeek)
        {
            return stream.Length;
        }

        var buffer = new byte[81920];
        long total = 0;
        int read;
        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
        {
            total += read;
        }

        return total;
    }
}
