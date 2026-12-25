using System.Collections;
using Microsoft.Extensions.FileProviders;
using Volo.Abp;

namespace Docket.VirtualFileSystem;

public sealed class AssetDirectoryContents : IDirectoryContents
{
    private readonly IReadOnlyList<IFileInfo> _entries;

    public AssetDirectoryContents(IReadOnlyList<IFileInfo> entries)
    {
        _entries = Check.NotNull(entries, nameof(entries));
    }

    public bool Exists => true;

    public IEnumerator<IFileInfo> GetEnumerator() => _entries.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
