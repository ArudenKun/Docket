using System.Reflection;
using Avalonia.Platform;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Primitives;
using Volo.Abp;

namespace Docket.VirtualFileSystem;

public class AssetFileProvider : IFileProvider
{
    private readonly string _assemblyName;
    private readonly string _baseFolder;
    private readonly DateTimeOffset _lastModified;

    public AssetFileProvider(Assembly assembly, string? baseFolder = null)
    {
        Check.NotNull(assembly, nameof(assembly));

        _assemblyName = assembly.GetName().Name
            ?? throw new ArgumentException("Assembly name cannot be null.", nameof(assembly));

        if (!TryNormalizePath(baseFolder, out _baseFolder))
        {
            throw new ArgumentException(
                "Base folder cannot contain '..' segments.",
                nameof(baseFolder)
            );
        }

        _lastModified = ResolveLastModified(assembly);
    }

    public IDirectoryContents GetDirectoryContents(string subpath)
    {
        if (!TryNormalizePath(subpath, out var relativeDir))
        {
            return NotFoundDirectoryContents.Singleton;
        }

        var combinedDir = CombinePath(_baseFolder, relativeDir);
        var dirPrefix = string.IsNullOrEmpty(combinedDir) ? "/" : $"/{combinedDir}/";
        var dirUri = BuildUri(combinedDir, isDirectory: true);

        var entries = new List<IFileInfo>();
        var seenFiles = new HashSet<string>(StringComparer.Ordinal);
        var seenDirectories = new HashSet<string>(StringComparer.Ordinal);

        // AssetLoader.GetAssets returns all nested descendants recursively,
        // so we project only direct child files and subdirectories.
        foreach (var assetUri in AssetLoader.GetAssets(dirUri, null))
        {
            var assetPath = Uri.UnescapeDataString(assetUri.AbsolutePath);
            if (!assetPath.StartsWith(dirPrefix, StringComparison.Ordinal))
            {
                continue;
            }

            var remainder = assetPath.Substring(dirPrefix.Length);
            if (string.IsNullOrEmpty(remainder))
            {
                continue;
            }

            var slashIndex = remainder.IndexOf('/');
            if (slashIndex < 0)
            {
                if (seenFiles.Add(remainder))
                {
                    entries.Add(new AssetFileInfo(assetUri, remainder, _lastModified));
                }
            }
            else
            {
                var directoryName = remainder.Substring(0, slashIndex);
                if (seenDirectories.Add(directoryName))
                {
                    entries.Add(new AssetDirectoryInfo(directoryName, _lastModified));
                }
            }
        }

        return entries.Count > 0
            ? new AssetDirectoryContents(entries)
            : NotFoundDirectoryContents.Singleton;
    }

    public IFileInfo GetFileInfo(string subpath)
    {
        if (
            string.IsNullOrWhiteSpace(subpath)
            || subpath.EndsWith('/')
            || subpath.EndsWith('\\')
            || !TryNormalizePath(subpath, out var relativePath)
            || string.IsNullOrEmpty(relativePath)
        )
        {
            return new NotFoundFileInfo(subpath);
        }

        var combinedPath = CombinePath(_baseFolder, relativePath);
        var fileUri = BuildUri(combinedPath, isDirectory: false);

        if (!AssetLoader.Exists(fileUri))
        {
            return new NotFoundFileInfo(relativePath);
        }

        var name = relativePath.Substring(relativePath.LastIndexOf('/') + 1);
        return new AssetFileInfo(fileUri, name, _lastModified);
    }

    public IChangeToken Watch(string filter) => NullChangeToken.Singleton;

    private Uri BuildUri(string normalizedPath, bool isDirectory)
    {
        if (string.IsNullOrEmpty(normalizedPath))
        {
            return new Uri($"avares://{_assemblyName}/");
        }

        var escapedPath = string.Join(
            "/",
            normalizedPath
                .Split('/', StringSplitOptions.RemoveEmptyEntries)
                .Select(Uri.EscapeDataString)
        );

        return new Uri(
            isDirectory
                ? $"avares://{_assemblyName}/{escapedPath}/"
                : $"avares://{_assemblyName}/{escapedPath}"
        );
    }

    private static string CombinePath(string left, string right)
    {
        if (string.IsNullOrEmpty(left))
            return right;
        if (string.IsNullOrEmpty(right))
            return left;
        return $"{left}/{right}";
    }

    private static bool TryNormalizePath(string? path, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(path))
        {
            return true;
        }

        var parts = new List<string>();
        foreach (
            var segment in path.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries)
        )
        {
            if (segment == ".")
            {
                continue;
            }

            if (segment == "..")
            {
                return false;
            }

            parts.Add(segment);
        }

        normalized = string.Join("/", parts);
        return true;
    }

    private static DateTimeOffset ResolveLastModified(Assembly assembly)
    {
        if (!string.IsNullOrEmpty(assembly.Location))
        {
            try
            {
                var info = new FileInfo(assembly.Location);
                if (info.Exists)
                {
                    return info.LastWriteTimeUtc;
                }
            }
            catch
            {
                // Single-file publishes or restricted environments may disallow file metadata access.
            }
        }

        return DateTimeOffset.UtcNow;
    }
}
