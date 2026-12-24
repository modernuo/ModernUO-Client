using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using ClassicUO.UnitTests.Ecs;
using FluentAssertions;
using Xunit;

namespace ClassicUO.UnitTests
{
    // FocusRule: automation (bench, driver, CUO_IGNORE_FOCUS) counts as focused and not minimized; the simulated states force the
    // throttled paths; a normal session follows the real window.
    public class FocusRuleTests
    {
        [Theory]
        //     windowActive automation forced  inactive
        [InlineData(true,  false, false, false)]
        [InlineData(false, false, false, true)]   // a real unfocused player client
        [InlineData(false, true,  false, false)]  // an unfocused bench client counts as focused
        [InlineData(true,  true,  true,  true)]   // `inactive on` forces the throttle even in automation
        [InlineData(false, true,  true,  true)]
        [InlineData(true,  false, true,  true)]
        public void IsInactive(bool windowActive, bool automation, bool forced, bool expected)
        {
            FocusRule.IsInactive(windowActive, automation, forced).Should().Be(expected);
        }

        [Theory]
        //     windowActive inputFocus eventLoop  focus
        [InlineData(true,  true,  true,  true)]
        [InlineData(true,  false, true,  false)]  // shown behind another window: no focus event ever came
        [InlineData(false, true,  true,  false)]  // the focus event is still queued
        [InlineData(false, false, true,  false)]
        [InlineData(true,  true,  false, true)]
        [InlineData(true,  false, false, true)]   // the legacy loop would sleep between packet reads
        [InlineData(false, false, false, false)]
        public void HasFocus(bool windowActive, bool inputFocus, bool eventLoop, bool expected)
        {
            FocusRule.HasFocus(windowActive, inputFocus, eventLoop).Should().Be(expected);
        }

        // The rule needs a window to be tried for real, so this follows the values through the source: SDL's focus flag into HasFocus,
        // that into IsInactive, and that into the drawing rate. Names, line breaks and the file of the partial class may change.
        [Fact]
        public void The_Drawing_Rate_Follows_The_Polled_Focus()
        {
            string folder = Path.Combine(WriteSiteScanner.FindRepoRoot(), "src", "ClassicUO.Client");
            string source = string.Join("\n", Directory.GetFiles(folder, "GameController*.cs")
                .Select(f => WriteSiteScanner.StripCommentsAndStrings(File.ReadAllText(f))));

            string flag = Assigned(source, @"[^;]*\bSDL_GetWindowFlags\s*\([^;]*\bSDL_WINDOW_INPUT_FOCUS\b[^;]*");
            string focus = Assigned(source, $@"FocusRule\.HasFocus\s*\(\s*IsActive\s*,\s*{flag}\s*,[^;]*");
            string inactive = Assigned(source, $@"FocusRule\.IsInactive\s*\(\s*{focus}\s*,[^;]*");

            source.Should().MatchRegex($@"_intervalFixedUpdate\s*\[\s*{inactive}\s*\?\s*1\s*:\s*0\s*\]", "the frame interval depends on it");
            source.Should().MatchRegex($@"\bDisplayDrawDue\s*\(\s*{inactive}\s*,", "the display-rate schedule stops for it");
        }

        // the name of the one local that gets this value
        private static string Assigned(string source, string value)
        {
            MatchCollection found = Regex.Matches(source, $@"\bbool\s+(\w+)\s*=\s*{value};");
            found.Count.Should().Be(1, $"GameController has one local set from {value}");

            return found[0].Groups[1].Value;
        }

        [Theory]
        //     real   automation forced  minimized
        [InlineData(false, false, false, false)]
        [InlineData(true,  false, false, true)]   // a really minimized player client
        [InlineData(true,  true,  false, false)]  // a minimized bench client still draws
        [InlineData(false, true,  true,  true)]   // `minimized on` forces the skip in automation
        [InlineData(false, false, true,  true)]
        public void IsMinimized(bool real, bool automation, bool forced, bool expected)
        {
            FocusRule.IsMinimized(real, automation, forced).Should().Be(expected);
        }

#if CUO_DEVTOOLS
        [Fact]
        public void A_Driver_Session_Is_Automation()
        {
            bool before = FocusRule.DriverSession;

            try
            {
                FocusRule.DriverSession = true;
                FocusRule.Automation.Should().BeTrue();
            }
            finally
            {
                FocusRule.DriverSession = before;
            }
        }
#endif
    }
}
