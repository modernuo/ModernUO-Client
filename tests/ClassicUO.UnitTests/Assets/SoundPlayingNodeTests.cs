using ClassicUO.IO.Audio;
using ClassicUO.UnitTests.TestSupport;
using Xunit;
using SoundLimits = ClassicUO.Renderer.Sounds.Sound;

namespace ClassicUO.UnitTests.Assets;

[Collection("CachePool")]
public class SoundPlayingNodeTests
{
    private static UOSound NewSound(int id) => new UOSound("node", id, new byte[128]);

    [Fact]
    public void Audio_Manager_Stop_Clears_Ownership_And_Allows_Replay()
    {
        var manager = new ClassicUO.Game.Managers.AudioManager();
        var playing = (LinkedList<UOSound>)typeof(ClassicUO.Game.Managers.AudioManager)
            .GetField("_currentSounds", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(manager)!;
        using var sound = NewSound(1);
        sound.AddToPlaying(playing);
        var node = playing.First;
        manager.StopSounds();
        Assert.Empty(playing);
        Assert.Null(node.List);
        sound.AddToPlaying(playing);
        Assert.Same(node, playing.First);
        manager.StopSounds();
    }

    [Fact]
    public void Replay_Reuses_Node_And_Moves_Sound_To_Newest()
    {
        var playing = new LinkedList<UOSound>();
        using var first = NewSound(1);
        using var second = NewSound(2);
        first.AddToPlaying(playing);
        var node = playing.First;
        second.AddToPlaying(playing);
        Assert.Equal(0, SoundLimits.LimitPlaying(playing, first));
        first.AddToPlaying(playing);
        Assert.Equal(new[] { second, first }, playing);
        Assert.Same(node, playing.Last);
        AllocationAssert.Zero(() =>
        {
            SoundLimits.LimitPlaying(playing, first);
            first.AddToPlaying(playing);
        }, operationsPerBatch: 100);
    }

    [Fact]
    public void Stop_Removal_And_Voice_Eviction_Leave_Node_Reusable()
    {
        var playing = new LinkedList<UOSound>();
        using var first = NewSound(1);
        using var second = NewSound(2);
        first.AddToPlaying(playing);
        var node = playing.First;
        first.Stop();
        playing.RemoveFirst(); // AudioManager's finished-sound sweep
        first.AddToPlaying(playing);
        Assert.Same(node, playing.First);
        Assert.Equal(1, SoundLimits.LimitPlaying(playing, second, maxCount: 1));
        Assert.Null(node.List);
        second.AddToPlaying(playing);
        Assert.Equal(new[] { second }, playing);
        playing.Clear();
        first.AddToPlaying(playing);
        Assert.Same(node, playing.First);
    }

    [Fact]
    public void Foreign_Or_Duplicate_Ownership_Is_Refused_Without_Corrupting_Lists()
    {
        var owner = new LinkedList<UOSound>();
        var other = new LinkedList<UOSound>();
        using var sound = NewSound(1);
        sound.AddToPlaying(owner);
        var node = owner.First;
        Assert.Throws<InvalidOperationException>(() => sound.AddToPlaying(other));
        Assert.Throws<InvalidOperationException>(() => sound.AddToPlaying(owner));
        Assert.Single(owner);
        Assert.Empty(other);
        Assert.Same(owner, node.List);
        owner.Remove(node);
        sound.AddToPlaying(other);
        Assert.Same(node, other.First);
    }
}
