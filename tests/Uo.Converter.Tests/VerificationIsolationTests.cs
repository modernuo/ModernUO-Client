using ClassicUO.Assets;
using ClassicUO.Utility;
using Uo.Pack;
using Xunit;

namespace Uo.Converter.Tests;

public sealed class VerificationIsolationTests
{
    [Fact]
    public async Task Concurrent_Verifications_Keep_Their_Own_Failures_Across_Reset()
    {
        string root = Path.Combine(Path.GetTempPath(), "verify-isolation-" + Guid.NewGuid().ToString("N"));
        string source = Path.Combine(root, "source"), pack = Path.Combine(root, "pack");
        Directory.CreateDirectory(source);
        Directory.CreateDirectory(pack);
        string name = MiscConst.LooseFiles[0];
        File.WriteAllText(Path.Combine(source, name), "synthetic source");
        var failed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reset = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            var bad = Task.Run(async () =>
            {
                Verify.Reset();
                MiscConvert.VerifyLoose(new UOFileManager(ClientVersion.CV_7090, source), pack);
                failed.SetResult();
                await reset.Task.WaitAsync(TimeSpan.FromSeconds(30));
                return Verify.Failures.ToArray();
            });
            var good = Task.Run(async () =>
            {
                await failed.Task.WaitAsync(TimeSpan.FromSeconds(30));
                Verify.Reset();
                MiscConvert.VerifyLoose(new UOFileManager(ClientVersion.CV_7090, pack), pack);
                reset.SetResult();
                return Verify.Failures.ToArray();
            });
            await Task.WhenAll(bad, good);
            Assert.Equal(new[] { "loose: " + name + " missing" }, await bad);
            Assert.Empty(await good);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task Verification_Workers_Share_The_Run_And_Reset_Detaches_Child_Flow()
    {
        Verify.Reset();
        Parallel.For(0, 40, i => Verify.Fail("worker " + i));
        Assert.Equal(40, Verify.Failures.Count);
        await Task.Run(() =>
        {
            Verify.Reset();
            Verify.Fail("child run");
            Assert.Equal(new[] { "child run" }, Verify.Failures.ToArray());
        });
        Assert.Equal(40, Verify.Failures.Count);
    }
}
