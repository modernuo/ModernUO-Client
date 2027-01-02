using System;
using System.IO;
using FluentAssertions;
using Xunit;

namespace MUOC.UnitTests.Utility.FileSystemHelper
{
    // The search is tested on its own: Windows finds any casing before it is reached.
    public sealed class GetPathIgnoreCase : IDisposable
    {
        private readonly string _root = Directory.CreateTempSubdirectory("cuo-pathcase-").FullName;

        public GetPathIgnoreCase()
        {
            Directory.CreateDirectory(Path.Combine(_root, "music", "digital"));
            File.WriteAllText(Path.Combine(_root, "music", "digital", "config.TXT"), "");
        }

        public void Dispose() => Directory.Delete(_root, true);

        [Fact]
        public void Every_Part_Takes_The_Casing_On_Disk()
        {
            MUOC.Utility.FileSystemHelper.MatchPathIgnoreCase(_root, "Music/Digital/Config.txt")
                .Should().Be(Path.Combine(_root, "music", "digital", "config.TXT"));
        }

        [Fact]
        public void A_Missing_Path_Stays_As_Asked()
        {
            MUOC.Utility.FileSystemHelper.MatchPathIgnoreCase(_root, "Music/Digital/missing.mp3").Should().BeNull();
            MUOC.Utility.FileSystemHelper.GetPathIgnoreCase(_root, "Nope/Config.txt")
                .Should().Be(Path.Combine(_root, "Nope/Config.txt"));
        }
    }
}
