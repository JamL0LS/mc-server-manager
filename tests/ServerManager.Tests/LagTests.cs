using System.IO.Compression;
using ServerManager.Core;
using Xunit;

namespace ServerManager.Tests;

public class LagTests
{
    const string Dump = """
        --- BEGIN PROFILE DUMP ---

        [00] tick(200/1) - 90.00%/90.00%
        [01] |   levels(200/1) - 100.00%/90.00%
        [02] |   |   ServerLevel[world] minecraft:overworld(200/1) - 100.00%/90.00%
        [03] |   |   |   entities(200/1) - 55.00%/50.00%
        [04] |   |   |   |   minecraft:cow(9000/45) - 60.00%/30.00%
        [05] |   |   |   |   |   travel(9000/45) - 50.00%/15.00%
        [04] |   |   |   |   minecraft:zombie(100/0) - 20.00%/10.00%
        [04] |   |   |   |   #getChunk 4/2
        [03] |   |   |   blockEntities(200/1) - 33.00%/30.00%
        [04] |   |   |   |   minecraft:hopper(100/0) - 90.00%/27.00%
        [03] |   |   |   commandFunctions(200/1) - 1.00%/1.00%
        [00] nextTickWait(200/1) - 10.00%/10.00%
        [01] |   chunks(200/1) - 100.00%/10.00%
        --- END PROFILE DUMP ---
        """;

    [Fact]
    public void Names_the_biggest_job_and_ignores_waiting()
    {
        var r = LagProfile.Parse(Dump)!;
        Assert.Equal(LagCause.Mobs, r.Main);
        Assert.Equal("cow", r.Worst);
        Assert.Equal([LagCause.Machines], r.Also);
        Assert.Null(LagProfile.Parse("Unknown command"));
    }

    [Fact]
    public void Reads_the_newest_profile_zip()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        Assert.Null(LagProfile.Newest(folder, DateTime.MinValue));
        var dir = Directory.CreateDirectory(Path.Combine(folder, "debug", "profiling")).FullName;
        using (var zip = ZipFile.Open(Path.Combine(dir, "a.zip"), ZipArchiveMode.Create))
        {
            using var w = new StreamWriter(zip.CreateEntry("server/profiling.txt").Open());
            w.Write(Dump);
        }
        Assert.Equal(LagCause.Mobs, LagProfile.Newest(folder, DateTime.Now.AddMinutes(-1))!.Main);
        Assert.Null(LagProfile.Newest(folder, DateTime.Now.AddMinutes(1)));
        Directory.Delete(folder, true);
    }

    [Fact]
    public void Offers_one_fix_only_when_a_setting_can_still_go_down()
    {
        Assert.Equal(("simulation-distance", 7), LagProfile.Fix(LagCause.Mobs, 10, 10));
        Assert.Equal(("view-distance", 6), LagProfile.Fix(LagCause.Land, 8, 10));
        Assert.Null(LagProfile.Fix(LagCause.Mobs, 10, 5));
        Assert.Null(LagProfile.Fix(LagCause.Saving, 10, 10));
    }

    [Theory]
    [InlineData("[12:00:00] [Server thread/WARN]: **** FAILED TO BIND TO PORT!", "port")]
    [InlineData("java.lang.OutOfMemoryError: Java heap space", "memory")]
    [InlineData("[12:00:00] [Server thread/WARN]: Can't keep up! Is the server overloaded?", "Lag page")]
    public void Explains_common_errors(string line, string word) => Assert.Contains(word, LogExplain.Explain(line));

    [Theory]
    [InlineData("[12:00:00] [Server thread/INFO]: <Steve> Can't keep up!")]
    [InlineData("[12:00:00] [Server thread/INFO]: [Not Secure] <Steve> OutOfMemoryError")]
    [InlineData("[12:00:00] [Server thread/INFO]: Done (3.1s)! For help, type \"help\"")]
    public void Leaves_chat_and_normal_lines_alone(string line) => Assert.Null(LogExplain.Explain(line));
}
