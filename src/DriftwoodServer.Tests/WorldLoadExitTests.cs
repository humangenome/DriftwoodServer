using Xunit;

namespace DriftwoodServer.Tests;

// What status.json says when the game ends before its world loads.
public class WorldLoadExitTests
{
    [Fact]
    public void Exit_53_names_the_Steam_launcher_check()
    {
        Assert.Equal(53, HostApplication.SteamWrapperExitCode);
        Assert.Equal(
            "How to Fish closed as it started (exit code 53). A copy taken straight from a Steam install does this when it is started outside Steam.",
            HostApplication.WorldLoadExitReason(53));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    [InlineData(-1073741819)]
    public void Any_other_code_keeps_the_plain_sentence(int code)
    {
        Assert.Equal($"This server stopped while loading its world (exit code {code}).", HostApplication.WorldLoadExitReason(code));
    }
}
