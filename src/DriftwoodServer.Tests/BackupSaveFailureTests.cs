using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using DriftwoodHost;
using Xunit;

namespace DriftwoodServer.Tests;

// A backup saves the world first. When that save throws, the exception's text (which can carry the
// server's paths) goes to the host log only; the owner gets the approved sentence (Security, 2026-11-19).
[Collection("Snapshot store")]
public class BackupSaveFailureTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "dw-savefail-" + Guid.NewGuid().ToString("N"));
    private readonly string _saves;
    private readonly string _snapshots;

    public BackupSaveFailureTests()
    {
        _saves = Path.Combine(_root, "Saves");
        _snapshots = Path.Combine(_root, "Snapshots");
        Directory.CreateDirectory(_saves);
        File.WriteAllText(Path.Combine(_saves, "Island.txt"), "live world");
        SnapshotStore.Initialise(_saves, _root, "Island");
    }

    public void Dispose()
    {
        WorldLifecycle.Flush = () => true;
        try { Directory.Delete(_root, true); } catch { }
    }

    private static T WithMainThread<T>(Func<T> call)
    {
        MainThread.Pump();
        Task<T> running = Task.Run(call);
        DateTime until = DateTime.UtcNow.AddSeconds(60);
        while (!running.IsCompleted && DateTime.UtcNow < until)
        {
            MainThread.Pump();
            Thread.Sleep(5);
        }
        Assert.True(running.IsCompleted, "the store did not answer");
        return running.Result;
    }

    private int Count() => Directory.Exists(_snapshots) ? Directory.GetFiles(_snapshots).Length : 0;

    [Fact]
    public void A_save_that_throws_gives_the_owner_the_fixed_sentence_and_no_path()
    {
        WorldLifecycle.Flush = () => throw new IOException(@"Access to the path 'D:\GameHost\fish-01\Saves\Island.txt' is denied.");

        (bool ok, string failure) = WithMainThread(() => (SnapshotStore.Create("manual", out _, out string why), why));

        Assert.False(ok);
        Assert.Equal("Your world was not changed. The server could not finish this. Try again, and contact your host if it happens again.", failure);
        Assert.DoesNotContain("GameHost", failure);
        Assert.DoesNotContain("IOException", failure);
        Assert.Equal(0, Count());
    }

    [Fact]
    public void A_restore_whose_save_throws_passes_the_fixed_sentence_through_as_it_is()
    {
        Directory.CreateDirectory(_snapshots);
        string stored = Path.Combine(_snapshots, "driftwood-20250101-000000-manual-000001.zip");
        using (var archive = System.IO.Compression.ZipFile.Open(stored, System.IO.Compression.ZipArchiveMode.Create))
        using (var writer = new StreamWriter(archive.CreateEntry("Island.txt").Open())) writer.Write("stored world");
        WorldLifecycle.Flush = () => throw new UnauthorizedAccessException(@"D:\GameHost\fish-01\Saves");

        (bool ok, string failure) = WithMainThread(() => (SnapshotStore.Restore("driftwood-20250101-000000-manual-000001", out string why), why));

        Assert.False(ok);
        Assert.Equal("Your world was not changed. The server could not finish this. Try again, and contact your host if it happens again.", failure);
        Assert.Equal("live world", File.ReadAllText(Path.Combine(_saves, "Island.txt")));
        Assert.False(Directory.Exists(SnapshotFiles.PendingDirectory(_snapshots)));
        Assert.Equal(1, Count());
    }

    [Fact]
    public void A_save_the_game_refuses_keeps_its_plain_reason()
    {
        WorldLifecycle.Flush = () => false;

        (bool ok, string failure) = WithMainThread(() => (SnapshotStore.Create("manual", out _, out string why), why));

        Assert.False(ok);
        Assert.Equal("the world could not be saved before the snapshot (the game refused the request)", failure);
        Assert.Equal(0, Count());
    }
}
