// SPDX-License-Identifier: BSD-2-Clause

using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace ClassicUO.Utility
{
    [SupportedOSPlatform("windows")]
    internal static class WindowsAtomicRename
    {
        private const uint DeleteAccess = 0x10000;
        private const uint OpenReparsePoint = 0x200000;
        private const int FileRenameInfoEx = 22;
        private const uint ReplaceIfExists = 1;
        private const uint PosixSemantics = 2;

        internal static unsafe void Move(string temp, string target)
        {
            string source = WindowsPath(temp);
            string destination = WindowsPath(target);
            if (destination.Length >= 32767)
            {
                throw new PathTooLongException();
            }

            // DELETE access renames the source itself, including a source reparse point, without opening its data.
            IntPtr handle = CreateFileW(source, DeleteAccess, FileShare.ReadWrite | FileShare.Delete,
                IntPtr.Zero, FileMode.Open, OpenReparsePoint, IntPtr.Zero);
            if (handle == new IntPtr(-1))
            {
                ThrowLastError(source);
            }
            try
            {
                // FILE_RENAME_INFO has a pointer-aligned RootDirectory followed by a byte count and inline UTF-16 name.
                // The path limit bounds this stack buffer to about 64 KiB; ordinary profile paths use a few hundred bytes.
                int nameOffset = IntPtr.Size == 8 ? 20 : 12;
                int nameBytes = destination.Length * sizeof(char);
                int size = nameOffset + nameBytes + sizeof(char);
                byte* info = stackalloc byte[size];
                new Span<byte>(info, size).Clear();
                *(uint*)info = ReplaceIfExists | PosixSemantics;
                *(uint*)(info + nameOffset - sizeof(uint)) = (uint)nameBytes;
                destination.AsSpan().CopyTo(new Span<char>(info + nameOffset, destination.Length));

                // Basic FileRenameInfo and MoveFileEx can reject concurrent name opens with FILE_NOT_FOUND/FILE_DELETED.
                // Fail without modifying the target when POSIX semantics are unsupported; neither is a safe fallback.
                if (!SetFileInformationByHandle(handle, FileRenameInfoEx, info, (uint)size))
                {
                    ThrowLastError(destination);
                }
            }
            finally
            {
                // This handle never escapes this synchronous operation; avoid a managed owner allocation per save.
                CloseHandle(handle);
            }
        }

        private static string WindowsPath(string path)
        {
            string full = Path.GetFullPath(path);
            if (full.StartsWith(@"\\?\", StringComparison.Ordinal) || full.StartsWith(@"\\.\", StringComparison.Ordinal) ||
                (full.Length < 260 && full[full.Length - 1] != '.' && full[full.Length - 1] != ' '))
            {
                return full;
            }
            return full.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + full.Substring(2) : @"\\?\" + full;
        }

        internal static bool HasDirectoryEntry(string path)
        {
            try
            {
                string full = Path.GetFullPath(path);
                string name = Path.GetFileName(full);
                string directory = Path.GetDirectoryName(full);
                // An exact-name attribute/search request can resolve an invalidated identity during replacement.
                // A wildcard forces directory enumeration; similarly named temp files are not an existence witness.
                foreach (string entry in Directory.EnumerateFiles(directory, name + "*"))
                {
                    string entryName = Path.GetFileName(entry);
                    if (string.Equals(entryName, name, StringComparison.Ordinal) ||
                        (string.Equals(entryName, name, StringComparison.OrdinalIgnoreCase) && !IsCaseSensitiveDirectory(directory)))
                    {
                        return true;
                    }
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                // Preserve the original open error when the directory cannot provide a witness.
            }
            return false;
        }

        private static unsafe bool IsCaseSensitiveDirectory(string directory)
        {
            const uint readAttributes = 0x80, backupSemantics = 0x2000000;
            const int fileCaseSensitiveInfo = 23;
            IntPtr handle = CreateFileW(WindowsPath(directory), readAttributes, FileShare.ReadWrite | FileShare.Delete,
                IntPtr.Zero, FileMode.Open, backupSemantics, IntPtr.Zero);
            if (handle == new IntPtr(-1))
            {
                return true; // without evidence, do not let a differently cased name witness a missing file
            }
            try
            {
                uint flags = 0;
                return !GetFileInformationByHandleEx(handle, fileCaseSensitiveInfo, &flags, sizeof(uint)) || (flags & 1) != 0;
            }
            finally
            {
                CloseHandle(handle);
            }
        }

        private static void ThrowLastError(string path)
        {
            int code = Marshal.GetLastPInvokeError();
            string message = new Win32Exception(code).Message;
            throw code switch
            {
                2 => new FileNotFoundException(message, path),
                3 => new DirectoryNotFoundException(message),
                5 => new UnauthorizedAccessException(message),
                206 => new PathTooLongException(message),
                _ => new IOException(message, unchecked((int)0x80070000) | code)
            };
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateFileW(string path, uint access, FileShare share, IntPtr security,
            FileMode creation, uint flags, IntPtr template);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern unsafe bool SetFileInformationByHandle(IntPtr handle, int infoClass, void* info, uint size);

        [DllImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CloseHandle(IntPtr handle);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern unsafe bool GetFileInformationByHandleEx(IntPtr handle, int infoClass, void* info, uint size);
    }
}
