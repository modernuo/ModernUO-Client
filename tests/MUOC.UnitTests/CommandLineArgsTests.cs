using System.Collections.Generic;
using Xunit;

namespace MUOC.UnitTests
{
    public class CommandLineArgsTests
    {
        private static List<(string Name, string Value)> Read(params string[] args)
        {
            var read = new List<(string, string)>();

            for (int i = 0; i < args.Length; i++)
            {
                if (CommandLineArgs.TryRead(args, ref i, out string name, out string value))
                {
                    read.Add((name, value));
                }
            }

            return read;
        }

        [Theory]
        [InlineData("-pack", "/My/Pack")]
        [InlineData("--pack", "/My/Pack")]
        [InlineData("-PACK", "/My/Pack")]
        [InlineData("-pack=/My/Pack")]
        [InlineData("--Pack=/My/Pack")]
        public void Every_spelling_gives_the_same_name_and_value(params string[] args)
        {
            Assert.Equal(new[] { ("pack", "/My/Pack") }, Read(args));
        }

        [Fact]
        public void A_flag_does_not_take_the_next_argument_as_its_value()
        {
            Assert.Equal(new[] { ("nomessagebox", ""), ("pack", "p"), ("debug", "") }, Read("-nomessagebox", "--pack", "p", "-debug"));
        }

        [Fact]
        public void Only_the_first_equals_sign_splits_and_the_next_argument_is_left_alone()
        {
            Assert.Equal(new[] { ("password", "-a=B"), ("ip", "x") }, Read("-password=-a=B", "-ip", "x"));
        }

        [Fact]
        public void An_equals_sign_in_a_separate_value_stays()
        {
            Assert.Equal(new[] { ("password", "a=B") }, Read("-password", "a=B"));
        }

        [Theory]
        [InlineData("")]
        [InlineData("-")]
        [InlineData("--")]
        [InlineData("-=x")]
        [InlineData("word")]
        public void Anything_without_a_name_is_skipped(string arg)
        {
            Assert.Empty(Read(arg));
        }
    }
}
