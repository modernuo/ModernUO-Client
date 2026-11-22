// SPDX-License-Identifier: BSD-2-Clause
// Copyright (c) 2025, andreakarasho
// Copyright (c) 2026, ModernUO Development Team

using MUOC.Utility.Logging;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace MUOC.IO
{
    public class DefReader : IDisposable
    {
        private const char COMMENT = '#';

        private static readonly char[] _tokens =
        {
            '\t', ' '
        };

        private static readonly char[] _tokensGroup =
        {
            ',', ' ', '{', '}'
        };
        private readonly string _file;
        private List<string[]> _groups = new List<string[]>();

        private readonly int _minSize;
        private List<string[]> _parts = new List<string[]>();

        private StreamReader _reader;

        public DefReader(string file, int minsize = 2)
        {
            _file = file;
            _reader = new StreamReader(File.OpenRead(file));
            Line = -1;
            Position = 0;
            _minSize = minsize;
            Parse();
        }

        public int Line { get; private set; }
        public int Position { get; private set; }
        public int LinesCount => _parts.Count;

        public int PartsCount => _parts[Line].Length;

        private bool IsEOF => Line + 1 >= LinesCount;


        public void Dispose()
        {
            if (_reader == null)
            {
                return;
            }

            _reader.Dispose();
            _reader = null;
            _parts = null;
            _groups = null;
        }

        public bool Next()
        {
            if (!IsEOF)
            {
                Line++;
                Position = 0;

                return true;
            }

            return false;
        }

        private void Parse()
        {
            if (_parts.Count > 0)
            {
                _parts.Clear();
            }

            if (_groups.Count > 0)
            {
                _groups.Clear();
            }

            string line;

            while ((line = _reader.ReadLine()) != null)
            {
                line = line.Trim();

                if (line.Length <= 0 || line[0] == COMMENT || !char.IsNumber(line[0]))
                {
                    continue;
                }

                int comment = line.IndexOf(COMMENT);

                if (comment >= 0)
                {
                    line = line.Substring(0, comment);
                }

                int groupStart = line.IndexOf('{');
                int groupEnd = line.IndexOf('}');

                string[] p;

                if (groupStart >= 0 && groupEnd >= 0)
                {
                    string[] firstPart = line.Substring(0, groupStart).Split(_tokens, StringSplitOptions.RemoveEmptyEntries);

                    string group = line.Substring(groupStart, groupEnd - groupStart + 1);

                    string[] lastPart = line.Substring(groupEnd + 1, line.Length - groupEnd - 1).Split(_tokens, StringSplitOptions.RemoveEmptyEntries);

                    p = firstPart.Concat(new[] { group }).Concat(lastPart).ToArray();
                }
                else
                {
                    p = line.Split(_tokens, StringSplitOptions.RemoveEmptyEntries);
                }

                if (p.Length >= _minSize)
                {
                    _parts.Add(p);
                }
            }
        }

        private string[] GetTokensAtLine(int line)
        {
            if (line >= _parts.Count || line < 0)
            {
                Log.Error($"Index out of range [Line: {line}]. Returned '0'");

                return new[] { "0" };
            }

            return _parts[line];
        }


        private string TokenAt(int line, int index)
        {
            string[] p = GetTokensAtLine(line);

            if (index >= p.Length || index < 0)
            {
                Log.Error($"Index out of range [Line: {line}]. Returned '0'");

                return "0";
            }

            return p[index];
        }

        public int ReadInt()
        {
            return ReadInt(Line, Position++);
        }

        public int ReadGroupInt(int index = 0)
        {
            if (!TryReadGroup(TokenAt(Line, Position++), out string[] group))
            {
                throw new Exception("It's not a group");
            }

            if (index >= group.Length)
            {
                throw new IndexOutOfRangeException();
            }

            string token = group[index].Trim();

            if (TryParseHex(token, out int hex))
            {
                return hex;
            }

            SanitizeStringNumber(ref token);

            return int.Parse(token);
        }

        public int[] ReadGroup()
        {
            string s = TokenAt(Line, Position++);

            if (s.Length > 0)
            {
                if (s[0] == '{')
                {
                    if (s[s.Length - 1] == '}')
                    {
                        List<int> results = new List<int>();

                        string[] splitRes = s.Split(_tokensGroup, StringSplitOptions.RemoveEmptyEntries);

                        for (int i = 0; i < splitRes.Length; i++)
                        {
                            string token = splitRes[i].Trim();

                            if (token.Length != 0 && char.IsNumber(token[0]))
                            {
                                if (TryParseHex(token, out int hex))
                                {
                                    results.Add(hex);
                                }
                                else if (int.TryParse(token, NumberStyles.Any, null, out int res))
                                {
                                    results.Add(res);
                                }
                            }
                        }

                        return results.ToArray();
                    }

                    Log.Error($"Missing }} at line {Line + 1}, in '{_file}'");
                }
            }

            return null;
        }

        private static bool TryReadGroup(string s, out string[] group)
        {
            if (s.Length > 0)
            {
                if (s[0] == '{')
                {
                    if (s[s.Length - 1] == '}')
                    {
                        group = s.Split(_tokensGroup, StringSplitOptions.RemoveEmptyEntries);

                        return true;
                    }
                }
            }

            group = null;

            return false;
        }

        private int ReadInt(int line, int index)
        {
            string token = TokenAt(line, index).Trim();

            if (IsHex(token))
            {
                if (TryParseHex(token, out int hex))
                {
                    return hex;
                }

                Log.Error($"error while parsing {_file} - Line: {line}, index: {index}");

                return -1;
            }

            SanitizeStringNumber(ref token);

            if (!string.IsNullOrEmpty(token))
            {
                if (int.TryParse(token, out var res))
                {
                    return res;
                }
                else
                {
                    Log.Error($"error while parsing {_file} - Line: {line}, index: {index}");
                }
            }

            return -1;
        }

        // "0x" hex, whitespace trimmed first (upstream d4a188976). The sanitizer below keeps only the leading digits, so a
        // hex token reached it as "0" before, and NumberStyles.HexNumber refuses the "0x" prefix in a group.
        private static bool IsHex(string token) =>
            token.Length > 2 && token[0] == '0' && (token[1] == 'x' || token[1] == 'X');

        internal static bool TryParseHex(string token, out int value)
        {
            value = 0;

            return IsHex(token) && int.TryParse(token.AsSpan(2).Trim(), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value);
        }

        private static void SanitizeStringNumber(ref string token)
        {
            if (string.IsNullOrEmpty(token))
            {
                return;
            }

            for (int i = 0; i < token.Length; ++i)
            {
                char c = token[i];

                if (!char.IsNumber(c) && c != '-' && c != '+')
                {
                    token = token.Substring(0, i);

                    break;
                }
            }
        }
    }
}
