// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho

using System;
using System.IO;
using FluentAssertions;
using Xunit;

namespace MUOC.UnitTests.Utility.FileSystemHelper
{
    public class EnsureFileExists
    {
        [Fact]
        public void EnsureFileExists_For_InvalidPath_Should_ThrowException()
        {
            Action act = () => MUOC.Utility.FileSystemHelper.EnsureFileExists("abc\\invalid_file\\name.extension");

            act.Should().Throw<FileNotFoundException>();
        }

        [Fact]
        public void EnsureFileExists_ValidPath_Should_Not_ThrowException()
        {
            var validFileName = Path.GetTempFileName();

            Action act = () => MUOC.Utility.FileSystemHelper.EnsureFileExists(validFileName);

            act.Should().NotThrow<FileNotFoundException>();

            File.Delete(validFileName);
        }
    }
}