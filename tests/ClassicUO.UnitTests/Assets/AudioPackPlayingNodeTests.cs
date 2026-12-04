using ClassicUO.IO.Audio;
using Xunit;

namespace ClassicUO.UnitTests.Assets;

public sealed partial class AudioPackTests
{
    [Fact]
    public void Evicted_Sound_And_Recreated_Id_Never_Share_Playing_Node()
    {
        var (loader, _) = PackClient("playing-nodes", Pcm(128, 1), Pcm(128, 2));
        var playing = new LinkedList<UOSound>();
        var cache = new ClassicUO.Renderer.Sounds.SoundCache(loader, 256, 1, playing.Contains);
        try
        {
            var first = cache.Get(0);
            first.AddToPlaying(playing);
            var originalNode = playing.First;
            playing.Clear();
            Assert.NotNull(cache.Get(1));
            Assert.Equal(1, cache.Evictions);
            var recreated = cache.Get(0);
            Assert.NotSame(first, recreated);
            recreated.AddToPlaying(playing);
            Assert.NotSame(originalNode, playing.First);
            Assert.Null(originalNode.List);
            Assert.Same(recreated, playing.First.Value);
            Assert.Equal(2, cache.Evictions);
        }
        finally { playing.Clear(); cache.Clear(); loader.Dispose(); }
    }
}
