using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using ServerManager.Core;

namespace ServerManager.Tests;

public class TrimTests : IDisposable
{
    readonly ServerEntry _e = new() { Folder = Directory.CreateTempSubdirectory().FullName };
    public void Dispose() => Directory.Delete(_e.Folder, true);

    static byte[] Chunk(long ticks)
    {
        var ms = new MemoryStream();
        using (var z = new ZLibStream(ms, CompressionLevel.Fastest, true))
        {
            var name = Encoding.UTF8.GetBytes("InhabitedTime");
            var value = new byte[8];
            BinaryPrimitives.WriteInt64BigEndian(value, ticks);
            z.Write([10, 0, 0, 4, 0, (byte)name.Length, .. name, .. value, 0]);
        }
        return ms.ToArray();
    }

    string Region(string kind, int rx, params (int Slot, byte[] Data)[] chunks)
    {
        var file = new byte[8192 + 4096 * chunks.Length];
        for (int i = 0; i < chunks.Length; i++)
        {
            BinaryPrimitives.WriteInt32BigEndian(file.AsSpan(chunks[i].Slot * 4), (2 + i) << 8 | 1);
            BinaryPrimitives.WriteInt32BigEndian(file.AsSpan(8192 + i * 4096), chunks[i].Data.Length + 1);
            file[8192 + i * 4096 + 4] = 2;
            chunks[i].Data.CopyTo(file, 8192 + i * 4096 + 5);
        }
        var path = Path.Combine(_e.Folder, "world", kind, $"r.{rx}.0.mca");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, file);
        return path;
    }

    static bool Has(string path, int slot) => BinaryPrimitives.ReadInt32BigEndian(File.ReadAllBytes(path).AsSpan(slot * 4)) != 0;

    [Fact]
    public async Task Removes_only_unused_far_chunks_and_backs_up_first()
    {
        // Region 4 is far from spawn. Slot 0 was used, 1 is beside it, 10 is untouched land, 20 can't be read.
        var region = Region("region", 4, (0, Chunk(100_000)), (1, Chunk(0)), (10, Chunk(5)), (20, [1, 2, 3]));
        var entities = Region("entities", 4, (10, Chunk(0)));
        var near = Region("region", 0, (0, Chunk(0)));
        var before = File.ReadAllBytes(region);

        var preview = await Trim.Preview(_e, 60);
        Assert.Equal((5, 1), (preview.Chunks, preview.Removed));
        Assert.Equal(before, File.ReadAllBytes(region));

        var done = await Trim.Apply(_e, 60);
        Assert.Equal(1, done.Removed);
        Assert.False(Has(region, 10));
        Assert.True(Has(region, 0) && Has(region, 1) && Has(region, 20) && Has(near, 0));
        Assert.False(File.Exists(entities)); // nothing left in it
        Assert.Equal(1, (await Trim.Preview(_e, 60)).Chunks - 3); // the rewritten file reads back

        await BackupRestore.Restore(_e, done.Backup!);
        Assert.Equal(before, File.ReadAllBytes(region));
        Assert.True(File.Exists(entities));
    }

    [Fact]
    public void Prune_keeps_the_newest_of_each_kind_and_all_manual_ones()
    {
        var dir = Directory.CreateDirectory(Backups.Dir(_e)).FullName;
        foreach (var kind in new[] { "scheduled", "manual", "reset-end", "before-update" })
            for (int day = 1; day <= 3; day++) File.WriteAllText(Path.Combine(dir, $"{kind}-2026-01-0{day}_00-00-00.zip"), "");
        _e.KeepBackups = 0;
        Assert.Empty(Backups.Prune(_e));
        _e.KeepBackups = 2;
        Assert.Equal(["before-update-2026-01-01_00-00-00.zip", "scheduled-2026-01-01_00-00-00.zip"], Backups.Prune(_e).Order());
        Assert.Equal(10, Directory.GetFiles(dir).Length);
    }

    [Fact]
    public void Clearing_logs_keeps_the_current_log_and_newest_crash_report()
    {
        foreach (var f in new[] { "logs/latest.log", "logs/2026-01-01-1.log.gz", "crash-reports/a.txt", "crash-reports/b.txt" })
        {
            var p = Path.Combine(_e.Folder, f);
            Directory.CreateDirectory(Path.GetDirectoryName(p)!);
            File.WriteAllText(p, "x");
        }
        File.SetLastWriteTimeUtc(Path.Combine(_e.Folder, "crash-reports/a.txt"), DateTime.UtcNow.AddDays(-1));
        Assert.Equal(2, DiskSpace.ClearOldLogs(_e));
        Assert.True(File.Exists(Path.Combine(_e.Folder, "logs/latest.log")) && File.Exists(Path.Combine(_e.Folder, "crash-reports/b.txt")));
        Assert.Equal(1, DiskSpace.Measure(_e).Single(p => p.Name == "Logs and crash reports").Bytes - 1);
    }
}
