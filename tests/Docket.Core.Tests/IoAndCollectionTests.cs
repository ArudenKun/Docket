using System.Text;
using Docket.Core.Collections;
using Docket.Core.Extensions;
using Docket.Core.IO;
using Docket.Core.IO.Backups;
using Microsoft.Extensions.Time.Testing;

namespace Docket.Core.Tests;

public class IoAndCollectionTests
{
    private sealed class TempDirectory : IDisposable
    {
        public TempDirectory()
        {
            Path = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                "docket-core-tests-" + Guid.NewGuid().ToString("N")
            );
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public string File(string name) => System.IO.Path.Combine(Path, name);

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(Path))
                    Directory.Delete(Path, recursive: true);
            }
            catch
            {
                // Best-effort cleanup for test temp files.
            }
        }
    }

    [Fact]
    public async Task AtomicFile_writes_and_replaces_contents_completely()
    {
        using var temp = new TempDirectory();
        var path = temp.File(Path.Combine("nested", "data.txt"));

        AtomicFile.WriteAllText(path, "hello");
        Assert.Equal("hello", File.ReadAllText(path));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp"));

        AtomicFile.WriteAllBytes(path, Encoding.UTF8.GetBytes("bytes"));
        Assert.Equal("bytes", File.ReadAllText(path));

        AtomicFile.Write(
            path,
            stream =>
            {
                stream.Write(Encoding.UTF8.GetBytes("stream"));
            }
        );
        Assert.Equal("stream", File.ReadAllText(path));

        await AtomicFile.WriteAllTextAsync(path, "async");
        Assert.Equal("async", File.ReadAllText(path));

        await AtomicFile.WriteAsync(
            path,
            async (stream, ct) =>
            {
                await stream.WriteAsync(Encoding.UTF8.GetBytes("write-async"), ct);
            }
        );
        Assert.Equal("write-async", File.ReadAllText(path));

        Assert.Throws<InvalidOperationException>(() =>
            AtomicFile.Write(
                path,
                stream =>
                {
                    stream.Write(Encoding.UTF8.GetBytes("partial"));
                    throw new InvalidOperationException("failed");
                }
            )
        );
        Assert.Equal("write-async", File.ReadAllText(path));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(path)!));
    }

    [Fact]
    public async Task Stream_extensions_read_remaining_data()
    {
        Assert.Equal("text", new MemoryStream(Encoding.UTF8.GetBytes("text")).ReadToString());
        Assert.Equal(
            [1, 2, 3],
            new MemoryStream([1, 2, 3]).ReadToBytes()
        );
        Assert.Equal(
            "async bytes",
            await new MemoryStream(Encoding.UTF8.GetBytes("async bytes")).ReadToStringAsync()
        );
    }

    [Fact]
    public void Path_helpers_sanitize_and_combine_paths()
    {
        Assert.Equal(
            "a_b",
            Path.SanitizeFileName("a" + Path.GetInvalidFileNameChars()[0] + "b")
        );
        Assert.Equal("unnamed", Path.SanitizeFileName("   "));
        Assert.Equal("unnamed", Path.SanitizeFileName("..."));
        Assert.Equal("valid-name", Path.SanitizeFileName(" valid-name "));
        Assert.Equal(Path.Combine("base", "child", "file"), "base".CombinePath("child", "file"));
        Assert.Equal(Path.Combine("child", "file"), "".CombinePath("child", "file"));

        using var temp = new TempDirectory();
        Directory.CreateDirectory(temp.File("bin"));
        Directory.CreateDirectory(temp.File("docs").CombinePath("drafts"));
        var rootFile = temp.File("root.log");
        File.WriteAllText(rootFile, "");
        var nestedLog = temp.File("docs").CombinePath("nested.log");
        File.WriteAllText(nestedLog, "");
        var draft = temp.File("docs").CombinePath("drafts").CombinePath("x.txt");
        File.WriteAllText(draft, "");

        Assert.True(Path.IsInList(rootFile, temp.Path, ["*.log"]));
        Assert.True(Path.IsInList(nestedLog, temp.Path, ["docs/**"]));
        Assert.True(Path.IsInList(nestedLog, temp.Path, ["**/*.log"]));
        Assert.True(Path.IsInList(temp.File("bin"), temp.Path, ["/bin"]));
        Assert.True(Path.IsInList(temp.File("bin"), temp.Path, ["bin/"]));
        Assert.True(Path.IsInList(draft, temp.Path, ["docs/drafts/"]));
        Assert.False(Path.IsInList(rootFile, temp.Path, ["root.log/"]));
        Assert.False(Path.IsInList(temp.Path, temp.Path, ["**"]));
        Assert.True(Path.IsInList(rootFile, temp.Path, ["/*.log"]));
        Assert.False(Path.IsInList(nestedLog, temp.Path, ["/*.log"]));
        Assert.False(Path.IsInList(rootFile, Path.Combine(temp.Path, "other"), ["*.log"]));
    }

    [Fact]
    public void File_backups_use_timestamp_numbering_labels_and_pruning()
    {
        using var temp = new TempDirectory();
        var path = temp.File("report.txt");
        File.WriteAllText(path, "contents");
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 9, 28, 14, 3, 12, TimeSpan.Zero));

        var first = File.Backup(path, timeProvider: clock);
        Assert.Equal(temp.File("report.backup-20260928T140312Z.txt"), first);
        Assert.Equal("contents", File.ReadAllText(first!));

        var second = File.Backup(path, timeProvider: clock);
        Assert.Equal(temp.File("report.backup-20260928T140312Z-2.txt"), second);

        var numbered = File.Backup(path, naming: BackupNaming.Numbered);
        Assert.Equal(temp.File("report.backup-1.txt"), numbered);
        var numbered2 = File.Backup(path, naming: BackupNaming.Numbered);
        Assert.Equal(temp.File("report.backup-2.txt"), numbered2);

        var labelled = File.Backup(
            path,
            naming: BackupNaming.Numbered,
            label: "old",
            extension: ".bak"
        );
        Assert.Equal(temp.File("report.txt.old-1.bak"), labelled);

        var missing = File.Backup(temp.File("missing.txt"));
        Assert.Null(missing);

        clock.Advance(TimeSpan.FromSeconds(1));
        var latest = File.Backup(path, keep: 2, timeProvider: clock);
        Assert.NotNull(latest);
        Assert.Equal(
            2,
            Directory.GetFiles(temp.Path, "report.backup-2026*").Length
        );
        Assert.False(File.Exists(temp.File("report.backup-20260928T140312Z.txt")));
        Assert.True(File.Exists(temp.File("report.backup-20260928T140312Z-2.txt")));
        Assert.True(File.Exists(latest));

        Assert.ThrowsAny<ArgumentException>(() => File.Backup(path, keep: 0));
        Assert.Throws<ArgumentException>(() => File.Backup(path, label: "bad/name"));
        Assert.Throws<ArgumentException>(() => File.Backup(path, extension: "."));
    }

    [Fact]
    public void Collection_and_enum_helpers_behave_predictably()
    {
        var left = new List<int> { 3, 1, 2 };
        var right = new List<int> { 2, 3 };
        Assert.Equal([3, 1, 2, 2, 3], left.CombineLists(right));
        Assert.Equal([3, 1, 2], left);
        Assert.True(left.CompareLists([1, 2, 3]));
        Assert.False(left.CompareLists([1, 2]));

        Assert.True(new List<string> { "Alpha" }.IsContained("alpha", caseSensitive: false));
        Assert.False(new List<string> { "Alpha" }.IsContained("alpha"));
        Assert.False(new List<string>().IsContained("anything"));

        Assert.Empty(ItemPage<int>.Empty.Items);
        Assert.Equal(1, ItemPage<int>.Empty.PageCount);
        Assert.Equal(0, ItemPage<int>.Empty.TotalCount);

        var flags = SampleFlags.Read | SampleFlags.Write;
        Assert.True(flags.HasAllFlags(SampleFlags.Read | SampleFlags.Write));
        Assert.False(flags.HasAllFlags(SampleFlags.Execute));
        Assert.True(flags.HasAnyFlag(SampleFlags.Write | SampleFlags.Execute));
        Assert.False(flags.HasAnyFlag(SampleFlags.Execute));

        var paths = AppPaths.Portable(tempBase());
        Assert.Contains("Cache", paths.Cache);
        Assert.Contains("Logs", paths.Logs);

        static string tempBase() => System.IO.Path.Combine(
            System.IO.Path.GetTempPath(),
            "docket-app-paths"
        );
    }

    [Flags]
    private enum SampleFlags : byte
    {
        None = 0,
        Read = 1,
        Write = 2,
        Execute = 4,
    }
}
