using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using DriftwoodHost;
using Xunit;

namespace DriftwoodServer.Tests;

// World restore imports: an uploaded or stored archive is unpacked into the staged-restore folder
// and swapped into the save folder at the next start. These prove the caps on what an archive may
// unpack to, and that a link or junction at any folder the restore uses stops it with nothing
// changed. A folder link here is a real junction on Windows (mklink /J) and a directory symbolic
// link elsewhere. The free-space probe and the refusal detail are static and other tests swap the
// probe, so these run in the store's collection, one at a time.
[Collection("Snapshot store")]
public class RestoreImportTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "dw-restore-" + Guid.NewGuid().ToString("N"));
    private readonly string _instance;   // the server's own folder
    private readonly string _saves;      // <instance>\Saves
    private readonly string _snapshots;  // <instance>\Snapshots
    private readonly string _elsewhere;  // where a link would send the restore

    public RestoreImportTests()
    {
        _instance = Path.Combine(_root, "instance");
        _saves = Path.Combine(_instance, "Saves");
        _snapshots = Path.Combine(_instance, "Snapshots");
        _elsewhere = Path.Combine(_root, "elsewhere");
        Directory.CreateDirectory(_instance);
        Directory.CreateDirectory(_elsewhere);
        File.WriteAllText(Path.Combine(_elsewhere, "Driftwood.txt"), "a world that is not this server's");
        File.WriteAllText(Path.Combine(_elsewhere, "keep.txt"), "outside");
    }

    public void Dispose()
    {
        WorldSwap.TestBeforeMove = null;
        // Links first, as links, never into what they point at.
        try { RemoveLinks(_root); } catch { }
        try { Directory.Delete(_root, true); } catch { }
    }

    private static void RemoveLinks(string folder)
    {
        foreach (string entry in Directory.GetFileSystemEntries(folder))
        {
            if (FolderLinks.IsLink(entry))
            {
                if (Directory.Exists(entry)) Directory.Delete(entry, false); else File.Delete(entry);
            }
            else if (Directory.Exists(entry)) RemoveLinks(entry);
        }
    }

    private static void FolderLink(string link, string target)
    {
        if (OperatingSystem.IsWindows())
        {
            var start = new ProcessStartInfo("cmd.exe", "/c mklink /J \"" + link + "\" \"" + target + "\"")
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
            };
            using (var process = Process.Start(start)!) { process.WaitForExit(15000); }
            Assert.True(Directory.Exists(link), "the junction was not made");
        }
        else
        {
            Directory.CreateSymbolicLink(link, target);
        }
        // The check the host relies on: a reparse point, seen without following it.
        Assert.True(FolderLinks.IsLink(link));
    }

    private string Zip(string name, params (string Entry, string Text)[] entries)
    {
        string path = Path.Combine(_root, name);
        using (ZipArchive archive = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            foreach (var (entry, text) in entries)
            {
                using (var writer = new StreamWriter(archive.CreateEntry(entry).Open())) writer.Write(text);
            }
        }
        return path;
    }

    private void LiveWorld()
    {
        Directory.CreateDirectory(_saves);
        File.WriteAllText(Path.Combine(_saves, "Driftwood.txt"), "live world");
    }

    private void OneSnapshot()
    {
        Directory.CreateDirectory(_snapshots);
        File.Copy(Zip("seed.zip", ("Driftwood.txt", "an older world")), Path.Combine(_snapshots, "driftwood-older.zip"));
    }

    // Everything under the folder, links named and not followed, files with a hash of their bytes.
    private static string Tree(string folder)
    {
        var lines = new List<string>();
        Walk(folder, folder, lines);
        lines.Sort(StringComparer.Ordinal);
        return string.Join("\n", lines);
    }

    private static void Walk(string top, string folder, List<string> lines)
    {
        foreach (string entry in Directory.GetFileSystemEntries(folder))
        {
            string relative = Path.GetRelativePath(top, entry);
            if (FolderLinks.IsLink(entry)) lines.Add("link " + relative);
            else if (Directory.Exists(entry)) { lines.Add("folder " + relative); Walk(top, entry, lines); }
            else lines.Add("file " + relative + " " + Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(entry))));
        }
    }

    private string Pending => SnapshotFiles.PendingDirectory(_snapshots);

    // ---- the link check itself ------------------------------------------------------------------

    [Fact]
    public void LinkCheck_SeesAFolderLinkWithOrWithoutATrailingSeparator()
    {
        string link = Path.Combine(_root, "link");
        FolderLink(link, _elsewhere);
        Assert.True(FolderLinks.IsLink(link + Path.DirectorySeparatorChar));
        Assert.False(FolderLinks.IsLink(_elsewhere));
        Assert.False(FolderLinks.IsLink(Path.Combine(_root, "not-there")));
        Assert.Null(FolderLinks.Problem(_root, Path.Combine(_root, "not-there", "below")));
    }

    [Fact]
    public void LinkCheck_TheServerFolderItselfMayBeALink()
    {
        // A hosting panel may keep a whole server folder on a second drive behind one link. The
        // check starts below the server folder, so a restore through it works as before.
        string real = Path.Combine(_root, "second-drive", "instance");
        Directory.CreateDirectory(Path.Combine(real, "Saves"));
        Directory.CreateDirectory(Path.Combine(real, "Snapshots"));
        File.WriteAllText(Path.Combine(real, "Saves", "Driftwood.txt"), "live world");
        string server = Path.Combine(_root, "linked-instance");
        FolderLink(server, real);
        string saves = Path.Combine(server, "Saves");
        string snapshots = Path.Combine(server, "Snapshots");

        Assert.Null(SnapshotFiles.RestoreLinkProblem(server, snapshots, saves));
        Assert.True(SnapshotFiles.Stage(Zip("restore.zip", ("Driftwood.txt", "restored")), server, snapshots, saves, out string failure), failure);
        Assert.Equal(WorldSwapResult.Applied, WorldSwap.Apply(SnapshotFiles.PendingDirectory(snapshots), saves, out failure));
        Assert.Equal("restored", File.ReadAllText(Path.Combine(real, "Saves", "Driftwood.txt")));
    }

    // ---- staging a restore ----------------------------------------------------------------------

    [Fact]
    public void Restore_ANormalArchiveStagesAndApplies()
    {
        LiveWorld();
        OneSnapshot();
        string archive = Zip("restore.zip", ("Saves/Driftwood.txt", "restored"), ("Saves/Driftwood.txt.backup", "restored backup"));

        Assert.True(SnapshotFiles.Stage(archive, _instance, _snapshots, _saves, out string failure), failure);
        Assert.Equal("restored", File.ReadAllText(Path.Combine(Pending, "Driftwood.txt")));
        Assert.Equal(WorldSwapResult.Applied, WorldSwap.Apply(Pending, _saves, out failure));
        Assert.Null(failure);
        Assert.Equal("restored", File.ReadAllText(Path.Combine(_saves, "Driftwood.txt")));
        Assert.Equal("restored backup", File.ReadAllText(Path.Combine(_saves, "Driftwood.txt.backup")));
        Assert.True(File.Exists(Path.Combine(_snapshots, "driftwood-older.zip")));
    }

    [Fact]
    public void Restore_KeepsOnlyBareFileNamesInsideTheStagedFolder()
    {
        LiveWorld();
        string archive = Zip("restore.zip", ("Driftwood.txt", "restored"), ("nested/deeper/inner.txt", "y"), (@"other\folder\side.txt", "z"));

        Assert.True(SnapshotFiles.Stage(archive, _instance, _snapshots, _saves, out string failure), failure);
        Assert.True(File.Exists(Path.Combine(Pending, "inner.txt")));
        // '\' is a separator in a zip on every system, not part of a file name.
        Assert.True(File.Exists(Path.Combine(Pending, "side.txt")));
        Assert.Equal(new[] { "Driftwood.txt", "inner.txt", "side.txt" },
            Directory.GetFiles(Pending).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal).ToArray());
    }

    // ---- Security's restore set (2026-11-17): refused before anything is written ----------------

    [Theory]
    [InlineData("../../escape.txt")]
    [InlineData(@"..\..\escape.txt")]
    [InlineData("Saves/../../escape.txt")]
    [InlineData("/escape.txt")]
    [InlineData(@"\escape.txt")]
    [InlineData(@"\\server\share\escape.txt")]
    [InlineData("C:escape.txt")]
    [InlineData(@"C:\escape.txt")]
    [InlineData("CON")]
    [InlineData("con.txt")]
    [InlineData("NUL")]
    [InlineData("aux.sav")]
    [InlineData("PRN")]
    [InlineData("COM1.txt")]
    [InlineData("lpt9")]
    [InlineData("COM0")]
    [InlineData("COM\u00B9.txt")]
    [InlineData("LPT\u00B3")]
    [InlineData("CONIN$")]
    [InlineData("conout$.txt")]
    [InlineData("CON .txt")]
    [InlineData("Saves/NUL/Driftwood.txt")]
    [InlineData("Driftwood.txt.")]
    [InlineData("Driftwood.txt ")]
    [InlineData("Saves./Driftwood.txt")]
    [InlineData("Driftwood.txt:hidden")]
    [InlineData("Drift*wood.txt")]
    [InlineData("Drift\u0001wood.txt")]
    public void Restore_AnEntryWindowsCannotStoreAsAPlainFileInsideTheFolderIsRefusedBeforeAnythingIsWritten(string entry)
    {
        LiveWorld();
        OneSnapshot();
        string archive = Zip("refused.zip", ("Driftwood.txt", "restored"), (entry, "x"));
        string before = Tree(_instance);

        Assert.False(SnapshotFiles.Stage(archive, _instance, _snapshots, _saves, out string failure));
        Assert.Equal("Your world is safe. That zip is damaged. Make the zip again and upload it.", failure);
        Assert.StartsWith("zip entry 2: ", SnapshotFiles.LastRefusalDetail);
        Assert.DoesNotContain("escape", SnapshotFiles.LastRefusalDetail);
        Assert.False(Directory.Exists(Pending));
        Assert.Equal(before, Tree(_instance));
        Assert.False(File.Exists(Path.Combine(_root, "escape.txt")));
    }

    [Theory]
    [InlineData("Driftwood.txt")]
    [InlineData("Saves/Driftwood.txt")]
    [InlineData(@"Saves\Driftwood.txt")]
    [InlineData("./Driftwood.txt")]
    [InlineData("Saves/../Driftwood.txt")]
    [InlineData("CONSOLE.txt")]
    [InlineData("com10.txt")]
    [InlineData("Driftwood.leaderboard.json")]
    [InlineData("local.txt")]
    public void Restore_OrdinaryNamesStillStage(string entry)
    {
        LiveWorld();
        string archive = Zip("ok.zip", (entry, "restored"));

        Assert.True(SnapshotFiles.Stage(archive, _instance, _snapshots, _saves, out string failure), failure);
        Assert.Null(SnapshotFiles.LastRefusalDetail);
        Assert.Single(Directory.GetFiles(Pending));
    }

    [Fact]
    public void Restore_AnEntryThatHoldsLessThanItStatesIsRefused()
    {
        LiveWorld();
        // A compressed entry of 1,000 bytes whose headers say 100,000: the reader ends the entry where its
        // data ends, so only the count shows it was cut short.
        string archive = Path.Combine(_root, "short.zip");
        using (ZipArchive zip = ZipFile.Open(archive, ZipArchiveMode.Create))
        using (Stream entry = zip.CreateEntry("Driftwood.txt", CompressionLevel.Optimal).Open())
        {
            entry.Write(Encoding.ASCII.GetBytes(new string('a', 1000)));
        }
        Assert.Equal(2, PatchUncompressedSize(archive, 100_000u));
        string saves = Tree(_saves);

        Assert.False(SnapshotFiles.Stage(archive, _instance, _snapshots, _saves, out string failure));
        Assert.Equal("Your world is safe. That zip is damaged. Make the zip again and upload it.", failure);
        Assert.Equal("zip entry 1: it holds 1000 bytes but states 100000", SnapshotFiles.LastRefusalDetail);
        Assert.False(Directory.Exists(Pending));
        Assert.Equal(saves, Tree(_saves));
    }

    [Theory]
    [InlineData(CompressionLevel.NoCompression)]
    [InlineData(CompressionLevel.Optimal)]
    public void Restore_AnEntryWhoseDataDoesNotMatchItsChecksumIsRefused(CompressionLevel level)
    {
        LiveWorld();
        string archive = Path.Combine(_root, "crc.zip");
        using (ZipArchive zip = ZipFile.Open(archive, ZipArchiveMode.Create))
        {
            using (Stream entry = zip.CreateEntry("Driftwood.txt", level).Open())
                entry.Write(Encoding.ASCII.GetBytes("restored world"));
        }
        // The same data, sizes left honest, only the checksum the zip states changed (local header and
        // central directory both).
        byte[] bytes = File.ReadAllBytes(archive);
        int patched = 0;
        for (int i = 0; i + 4 <= bytes.Length; i++)
        {
            uint signature = BitConverter.ToUInt32(bytes, i);
            int at = signature == 0x04034b50 ? i + 14 : signature == 0x02014b50 ? i + 16 : -1;
            if (at < 0) continue;
            uint stated = BitConverter.ToUInt32(bytes, at);
            BitConverter.GetBytes(stated ^ 0x00010000u).CopyTo(bytes, at);
            patched++;
        }
        Assert.Equal(2, patched);
        File.WriteAllBytes(archive, bytes);
        string saves = Tree(_saves);

        Assert.False(SnapshotFiles.Stage(archive, _instance, _snapshots, _saves, out string failure));
        Assert.Equal("Your world is safe. That zip is damaged. Make the zip again and upload it.", failure);
        // This runtime's reader does not check the checksum itself (nor does the game's Mono), so the
        // refusal is ours.
        Assert.Equal("zip entry 1: its data does not match its CRC-32", SnapshotFiles.LastRefusalDetail);
        Assert.False(Directory.Exists(Pending));
        Assert.Equal(saves, Tree(_saves));
    }

    [Fact]
    public void Restore_ChecksumMatchesForEveryEntryOfAGoodZip()
    {
        LiveWorld();
        var entries = new List<(string, string)>();
        for (int i = 0; i < 20; i++) entries.Add(("world" + i + ".txt", new string((char)('a' + i), 1000 + i * 4099)));
        string archive = Zip("good.zip", entries.ToArray());

        Assert.True(SnapshotFiles.Stage(archive, _instance, _snapshots, _saves, out string failure), failure);
        Assert.Equal(20, Directory.GetFiles(Pending).Length);
        Assert.Equal(new string('t', 1000 + 19 * 4099), File.ReadAllText(Path.Combine(Pending, "world19.txt")));
    }

    [Fact]
    public void Restore_AZipThatStatesMoreThanTheCapIsRefusedBeforeAnythingIsWritten()
    {
        LiveWorld();
        // States 64 MB + 1 in its headers and holds only a few bytes: refused from the directory alone.
        string archive = Path.Combine(_root, "states-big.zip");
        using (ZipArchive zip = ZipFile.Open(archive, ZipArchiveMode.Create))
        {
            using (var writer = new StreamWriter(zip.CreateEntry("Driftwood.txt").Open())) writer.Write("restored");
            using (Stream filler = zip.CreateEntry("filler.txt", CompressionLevel.NoCompression).Open())
                filler.Write(new byte[16]);
        }
        byte[] bytes = File.ReadAllBytes(archive);
        int central = 0;
        for (int i = 0; i + 4 <= bytes.Length; i++)
        {
            if (BitConverter.ToUInt32(bytes, i) != 0x02014b50) continue;
            if (++central == 2) BitConverter.GetBytes((uint)SnapshotFiles.MaxUnpackedBytes).CopyTo(bytes, i + 24);
        }
        File.WriteAllBytes(archive, bytes);

        Assert.False(SnapshotFiles.Stage(archive, _instance, _snapshots, _saves, out string failure));
        Assert.Equal("Your world is safe. That zip holds more than 64 MB, far more than a How to Fish world. Zip only the Saves folder and try again.", failure);
        Assert.StartsWith("zip entry 2: the zip states more than", SnapshotFiles.LastRefusalDetail);
        Assert.False(Directory.Exists(Pending));
    }

    [Fact]
    public void Restore_AnUnpackThatWouldLeaveTheDriveUnderTheFloorIsRefused()
    {
        LiveWorld();
        OneSnapshot();
        string archive = Zip("restore.zip", ("Driftwood.txt", "restored"));
        long stated = "restored".Length;
        string before = Tree(_instance);
        Func<string, long?> probe = SnapshotFiles.FreeBytes;
        try
        {
            SnapshotFiles.FreeBytes = _ => SnapshotFiles.FreeSpaceFloorBytes + stated - 1;
            Assert.False(SnapshotFiles.Stage(archive, _instance, _snapshots, _saves, out string failure));
            Assert.Equal("Your world is safe. It wasn't replaced because the server's drive is too full to back it up first. Free up space, or ask your host.", failure);
            Assert.False(Directory.Exists(Pending));
            Assert.Equal(before, Tree(_instance));

            // Exactly at the floor is enough room.
            SnapshotFiles.FreeBytes = _ => SnapshotFiles.FreeSpaceFloorBytes + stated;
            Assert.True(SnapshotFiles.Stage(archive, _instance, _snapshots, _saves, out failure), failure);
        }
        finally { SnapshotFiles.FreeBytes = probe; }
    }

    [Theory]
    [InlineData("Driftwood.txt", null)]
    [InlineData("a/b/c.txt", null)]
    [InlineData("a/../b.txt", null)]
    [InlineData("..", "its path leaves the folder it unpacks into")]
    [InlineData("a/../../b.txt", "its path leaves the folder it unpacks into")]
    [InlineData("//x", "its path starts at the top of a drive or a network share")]
    [InlineData("nul.tar.gz", "a part of its name is a Windows device name")]
    [InlineData("Lpt1 ", "a part of its name ends in a dot or a space")]
    [InlineData("x|y", "its name has a character Windows can't store in a file name")]
    public void EntryNameProblem_ReadsBothSeparatorsAndEveryPart(string name, string? expected)
    {
        Assert.Equal(expected, SnapshotFiles.EntryNameProblem(name));
    }

    private static int PatchUncompressedSize(string archive, uint size)
    {
        byte[] bytes = File.ReadAllBytes(archive);
        int patched = 0;
        for (int i = 0; i + 4 <= bytes.Length; i++)
        {
            uint signature = BitConverter.ToUInt32(bytes, i);
            if (signature == 0x04034b50) { BitConverter.GetBytes(size).CopyTo(bytes, i + 22); patched++; }   // local header
            if (signature == 0x02014b50) { BitConverter.GetBytes(size).CopyTo(bytes, i + 24); patched++; }   // central directory
        }
        File.WriteAllBytes(archive, bytes);
        return patched;
    }

    public static TheoryData<string> RestorePlaces => new()
    {
        "Snapshots",
        "Snapshots/.pending-restore",
        "Saves",
        "Saves.restore-incoming",
        "Saves.restore-replaced",
    };

    [Theory]
    [MemberData(nameof(RestorePlaces))]
    public void Restore_ALinkAtAnyFolderItUsesRefusesAndChangesNothing(string place)
    {
        string link = Path.Combine(_instance, place.Replace('/', Path.DirectorySeparatorChar));
        if (place != "Saves") LiveWorld();
        if (place != "Snapshots") OneSnapshot();
        Directory.CreateDirectory(Path.GetDirectoryName(link)!);
        FolderLink(link, _elsewhere);
        string archive = Zip("restore.zip", ("Driftwood.txt", "restored"));
        string before = Tree(_root);

        Assert.False(SnapshotFiles.Stage(archive, _instance, _snapshots, _saves, out string failure));
        Assert.Equal("Nothing was changed. A folder on this server points somewhere else, so the restore stopped. Contact your host.", failure);
        Assert.Contains("is a link or junction", SnapshotFiles.LastLinkProblem);
        Assert.Equal(before, Tree(_root));
        // The same check runs at the next start, before a staged world is swapped in.
        Assert.NotNull(SnapshotFiles.RestoreLinkProblem(_instance, _snapshots, _saves));
    }

    // ---- what an archive may unpack to --------------------------------------------------------

    [Fact]
    public void Restore_AnArchiveThatUnpacksPastTheCapStopsAndLeavesNoStagedFolder()
    {
        Assert.Equal(64L * 1024 * 1024, SnapshotFiles.MaxUnpackedBytes);
        LiveWorld();
        OneSnapshot();
        // Honest sizes, a few hundred KB of zip: a small world, then one file the size of the cap.
        string archive = Path.Combine(_root, "big.zip");
        using (ZipArchive zip = ZipFile.Open(archive, ZipArchiveMode.Create))
        {
            using (var writer = new StreamWriter(zip.CreateEntry("Driftwood.txt").Open())) writer.Write("restored");
            using (Stream big = zip.CreateEntry("filler.txt").Open())
            {
                byte[] zeros = new byte[1024 * 1024];
                for (int i = 0; i < 64; i++) big.Write(zeros, 0, zeros.Length);
            }
        }
        Assert.True(new FileInfo(archive).Length < SnapshotFiles.MaxUnpackedBytes / 16);
        string saves = Tree(_saves);

        Assert.False(SnapshotFiles.Stage(archive, _instance, _snapshots, _saves, out string failure));
        Assert.Equal("Your world is safe. That zip holds more than 64 MB, far more than a How to Fish world. Zip only the Saves folder and try again.", failure);
        Assert.False(Directory.Exists(Pending));
        Assert.Equal(saves, Tree(_saves));
    }

    [Fact]
    public void Restore_AnEntryThatHoldsMoreThanItStatesIsRefused()
    {
        LiveWorld();
        // A stored (uncompressed) entry of 100,000 bytes whose headers say 1,000. .NET reads a
        // stored entry for as long as its data runs, so only the count stops it.
        string archive = Path.Combine(_root, "lying.zip");
        using (ZipArchive zip = ZipFile.Open(archive, ZipArchiveMode.Create))
        using (Stream entry = zip.CreateEntry("Driftwood.txt", CompressionLevel.NoCompression).Open())
        {
            entry.Write(Encoding.ASCII.GetBytes(new string('a', 100_000)));
        }
        byte[] bytes = File.ReadAllBytes(archive);
        int patched = 0;
        for (int i = 0; i + 4 <= bytes.Length; i++)
        {
            uint signature = BitConverter.ToUInt32(bytes, i);
            if (signature == 0x04034b50) { BitConverter.GetBytes(1000u).CopyTo(bytes, i + 22); patched++; }   // local header
            if (signature == 0x02014b50) { BitConverter.GetBytes(1000u).CopyTo(bytes, i + 24); patched++; }   // central directory
        }
        Assert.Equal(2, patched);
        File.WriteAllBytes(archive, bytes);

        Assert.False(SnapshotFiles.Stage(archive, _instance, _snapshots, _saves, out string failure));
        Assert.Equal("Your world is safe. That zip is damaged. Make the zip again and upload it.", failure);
        Assert.False(Directory.Exists(Pending));
        Assert.Equal("live world", File.ReadAllText(Path.Combine(_saves, "Driftwood.txt")));
    }

    [Fact]
    public void CopyCapped_StopsAStreamThatRunsPastItsStatedSizeBeforeWritingIt()
    {
        // What a runtime that does not stop a compressed entry at its stated size hands over.
        using var source = new MemoryStream(new byte[200_000]);
        using var destination = new MemoryStream();
        long left = SnapshotFiles.MaxUnpackedBytes;
        Assert.False(SnapshotFiles.CopyCapped(source, destination, 1000, ref left, SnapshotFiles.MaxUnpackedBytes, out string failure));
        Assert.Equal("Your world is safe. That zip is damaged. Make the zip again and upload it.", failure);
        Assert.True(destination.Length <= 1000);
    }

    [Fact]
    public void Restore_AnArchiveWithTooManyFilesIsRefusedBeforeAnythingIsWritten()
    {
        LiveWorld();
        var entries = new List<(string, string)> { ("Driftwood.txt", "restored") };
        for (int i = 0; i < SnapshotFiles.MaxEntries; i++) entries.Add(("empty" + i + ".txt", ""));
        string archive = Zip("many.zip", entries.ToArray());

        Assert.False(SnapshotFiles.Stage(archive, _instance, _snapshots, _saves, out string failure));
        Assert.Equal("Your world is safe. That zip has more than 1,000 files. Zip only the Saves folder and try again.", failure);
        Assert.False(Directory.Exists(Pending));
    }

    // ---- the swap at the next start -----------------------------------------------------------

    [Theory]
    [InlineData("pending")]
    [InlineData("Saves")]
    [InlineData("Saves.restore-incoming")]
    [InlineData("Saves.restore-replaced")]
    public void WorldSwap_ALinkAtAnyFolderItUsesRefusesAndChangesNothing(string place)
    {
        string staging = Path.Combine(_root, "pending");
        if (place != "Saves") LiveWorld();
        if (place != "pending")
        {
            Directory.CreateDirectory(staging);
            File.WriteAllText(Path.Combine(staging, "Driftwood.txt"), "restored");
        }
        FolderLink(place == "pending" ? staging : Path.Combine(_instance, place), _elsewhere);
        string before = Tree(_root);

        Assert.Equal(WorldSwapResult.Untouched, WorldSwap.Apply(staging, _saves, out string failure));
        Assert.Contains("is a link or junction, so nothing was changed", failure);
        Assert.Equal(before, Tree(_root));
    }

    [Fact]
    public void WorldSwap_AStagedFileThatIsALinkIsRefused()
    {
        LiveWorld();
        string staging = Path.Combine(_root, "pending");
        Directory.CreateDirectory(staging);
        File.CreateSymbolicLink(Path.Combine(staging, "Driftwood.txt"), Path.Combine(_elsewhere, "keep.txt"));
        Assert.True(FolderLinks.IsLink(Path.Combine(staging, "Driftwood.txt")));

        Assert.Equal(WorldSwapResult.Untouched, WorldSwap.Apply(staging, _saves, out string failure));
        Assert.Contains("is a link", failure);
        Assert.Equal("live world", File.ReadAllText(Path.Combine(_saves, "Driftwood.txt")));
        Assert.False(Directory.Exists(WorldSwap.IncomingFolder(_saves)));
    }

    [Fact]
    public void WorldSwap_ALinkThatAppearsRightBeforeTheWorldIsMovedAsideStopsIt()
    {
        LiveWorld();
        File.WriteAllText(Path.Combine(_saves, "Players.txt"), "players");
        string staging = Path.Combine(_root, "pending");
        Directory.CreateDirectory(staging);
        File.WriteAllText(Path.Combine(staging, "Driftwood.txt"), "restored");
        string replaced = WorldSwap.ReplacedFolder(_saves);
        string elsewhere = Tree(_elsewhere);
        bool swapped = false;
        WorldSwap.TestBeforeMove = destination =>
        {
            if (swapped || !destination.StartsWith(replaced + Path.DirectorySeparatorChar, StringComparison.Ordinal)) return;
            swapped = true;
            Directory.Delete(replaced);    // empty: the swap has only just made it
            FolderLink(replaced, _elsewhere);
        };

        WorldSwapResult result = WorldSwap.Apply(staging, _saves, out string failure);
        WorldSwap.TestBeforeMove = null;

        Assert.True(swapped);
        Assert.Equal(WorldSwapResult.Untouched, result);
        Assert.Contains("is a link or junction", failure);
        Assert.Equal("live world", File.ReadAllText(Path.Combine(_saves, "Driftwood.txt")));
        Assert.Equal("players", File.ReadAllText(Path.Combine(_saves, "Players.txt")));
        Assert.Equal(elsewhere, Tree(_elsewhere));
    }

    [Fact]
    public void WorldSwap_ALinkThatAppearsRightBeforeTheNewWorldIsMovedInStopsItAndPutsTheOldWorldBack()
    {
        LiveWorld();
        string staging = Path.Combine(_root, "pending");
        Directory.CreateDirectory(staging);
        File.WriteAllText(Path.Combine(staging, "Driftwood.txt"), "restored");
        string incoming = WorldSwap.IncomingFolder(_saves);
        string elsewhere = Tree(_elsewhere);
        bool swapped = false;
        WorldSwap.TestBeforeMove = destination =>
        {
            if (swapped || !destination.StartsWith(_saves + Path.DirectorySeparatorChar, StringComparison.Ordinal)) return;
            swapped = true;
            Directory.Move(incoming, incoming + ".moved");
            FolderLink(incoming, _elsewhere);
        };

        WorldSwapResult result = WorldSwap.Apply(staging, _saves, out string failure);
        WorldSwap.TestBeforeMove = null;

        Assert.True(swapped);
        Assert.Equal(WorldSwapResult.Untouched, result);
        Assert.Contains("is a link or junction", failure);
        Assert.Equal("live world", File.ReadAllText(Path.Combine(_saves, "Driftwood.txt")));
        Assert.Equal(elsewhere, Tree(_elsewhere));
    }

    // The approved owner words name the caps (2026-11-18): a change to either cap must change the words too.
    [Fact]
    public void TheOwnerWordsMatchTheCaps()
    {
        Assert.Equal(64L * 1024L * 1024L, SnapshotFiles.MaxUnpackedBytes);
        Assert.Contains("64 MB", SnapshotFiles.TooBigWords);
        Assert.Equal(1000, SnapshotFiles.MaxEntries);
        Assert.Contains("1,000 files", SnapshotFiles.TooManyFilesWords);
    }

    // A backup or an upload refused for a linked snapshot store says "backup"; a restore keeps its own
    // sentence (both approved 2026-11-18).
    [Fact]
    public void ABackupOrUploadRefusedForALinkedStoreSaysBackupAndARestoreSaysRestore()
    {
        Assert.Null(SnapshotFiles.StoreLinkProblem(_instance, _snapshots));

        string target = Path.Combine(_elsewhere, "zips");
        Directory.CreateDirectory(target);
        if (Directory.Exists(_snapshots)) Directory.Delete(_snapshots, true);
        FolderLink(_snapshots, target);

        Assert.Equal("Nothing was changed. A folder on this server points somewhere else, so the backup stopped. Contact your host.",
            SnapshotFiles.StoreLinkProblem(_instance, _snapshots));
        Assert.Contains("is a link or junction", SnapshotFiles.LastLinkProblem);

        Assert.False(SnapshotFiles.Stage(Zip("restore.zip", ("Driftwood.txt", "restored")), _instance, _snapshots, _saves, out string failure));
        Assert.Equal("Nothing was changed. A folder on this server points somewhere else, so the restore stopped. Contact your host.", failure);
    }

    // Security 11/19: an exception's text (which can carry the server's paths) never goes back to the owner.
    [Fact]
    public void AnUnexpectedFailureGivesTheOwnerTheFixedSentenceAndKeepsTheDetailForTheLog()
    {
        string notAZip = Path.Combine(_root, "not-a-zip.zip");
        File.WriteAllText(notAZip, "this is not a zip archive");

        Assert.False(SnapshotFiles.Stage(notAZip, _instance, _snapshots, _saves, out string failure));

        Assert.Equal("Your world was not changed. The server could not finish this. Try again, and contact your host if it happens again.", failure);
        Assert.DoesNotContain(_root, failure);
        Assert.Contains("Exception", SnapshotFiles.LastFailureDetail);
        Assert.False(Directory.Exists(SnapshotFiles.PendingDirectory(_snapshots)));
    }
}
