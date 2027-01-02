// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho

using System;
using System.IO;
using System.Text;

namespace MUOC.Utility
{
    public static class FileSystemHelper
    {
        public static string CreateFolderIfNotExists(string path, params string[] parts)
        {
            if (!Directory.Exists(path))
            {
                Directory.CreateDirectory(path);
            }

            char[] invalid = Path.GetInvalidFileNameChars();

            for (int i = 0; i < parts.Length; i++)
            {
                for (int j = 0; j < invalid.Length; j++)
                {
                    parts[i] = parts[i].Replace(invalid[j].ToString(), "");
                }
            }

            StringBuilder sb = new StringBuilder();

            foreach (string part in parts)
            {
                sb.Append(Path.Combine(path, part));

                string r = sb.ToString();

                if (!Directory.Exists(r))
                {
                    Directory.CreateDirectory(r);
                }

                path = r;
                sb.Clear();
            }

            // On Windows, a directory created as "Name " ends up on disk as "Name". GetFullPath applies
            // the same rule, otherwise files below the returned path would not be found.
            return Path.GetFullPath(path);
        }

        /// <summary>
        /// The path of <paramref name="relativePath"/> inside <paramref name="directory"/>. On case-sensitive file systems
        /// every part is matched ignoring case, so "Music/Digital/Config.txt" finds "music/digital/Config.txt". The plain
        /// combined path when nothing matches.
        /// </summary>
        public static string GetPathIgnoreCase(string directory, string relativePath)
        {
            string path = Path.Combine(directory, relativePath);

            return File.Exists(path) || Directory.Exists(path) ? path : MatchPathIgnoreCase(directory, relativePath) ?? path;
        }

        /// <summary><see cref="GetPathIgnoreCase"/>'s search: each part as the folder lists it, an exact name first; null when a part is missing.</summary>
        internal static string MatchPathIgnoreCase(string directory, string relativePath)
        {
            string current = directory;

            foreach (string part in relativePath.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (!Directory.Exists(current))
                {
                    return null;
                }

                string match = null;

                foreach (string entry in Directory.EnumerateFileSystemEntries(current))
                {
                    string name = Path.GetFileName(entry);

                    if (name == part)
                    {
                        match = entry;

                        break;
                    }

                    if (match == null && string.Equals(name, part, StringComparison.OrdinalIgnoreCase))
                    {
                        match = entry;
                    }
                }

                if (match == null)
                {
                    return null;
                }

                current = match;
            }

            return current;
        }

        public static void EnsureFileExists(string path)
        {
            if (!File.Exists(path))
            {
                throw new FileNotFoundException(path);
            }
        }


        public static void CopyAllTo(this DirectoryInfo source, DirectoryInfo target)
        {
            Directory.CreateDirectory(target.FullName);

            // Copy each file into the new directory.
            foreach (FileInfo fi in source.GetFiles())
            {
                Console.WriteLine(@"Copying {0}\{1}", target.FullName, fi.Name);
                fi.CopyTo(Path.Combine(target.FullName, fi.Name), true);
            }

            // Copy each subdirectory using recursion.
            foreach (DirectoryInfo diSourceSubDir in source.GetDirectories())
            {
                DirectoryInfo nextTargetSubDir = target.CreateSubdirectory(diSourceSubDir.Name);

                diSourceSubDir.CopyAllTo(nextTargetSubDir);
            }
        }
    }
}