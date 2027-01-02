using System;
using System.Collections.Generic;

namespace MUOC
{
    /// <summary>
    /// The language list of the options: first "follow the system" (an empty preference), then the languages the pack
    /// has. A preference the pack does not have stays in the list, so that opening the options does not change it.
    /// </summary>
    internal sealed class LanguageChoices
    {
        /// <summary>The preference of each row, as <see cref="Configuration.Settings.ChooseLanguage"/> takes it.</summary>
        public string[] Codes { get; private init; }

        public string[] Labels { get; private init; }

        /// <summary>The row of the preference in use.</summary>
        public int Selected { get; private init; }

        public static LanguageChoices Create(IEnumerable<string> available, string configured, string automatic, string notInPack)
        {
            var languages = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            if (available != null)
            {
                foreach (string code in available)
                {
                    string c = code.Trim().ToUpperInvariant();
                    languages[Name(c)] = c;
                }
            }

            var codes = new List<string> { "" };
            var labels = new List<string> { automatic };

            foreach (KeyValuePair<string, string> language in languages)
            {
                codes.Add(language.Value);
                labels.Add(language.Key);
            }

            string wanted = string.IsNullOrWhiteSpace(configured) || OsLanguage.IsNoLanguage(configured) ? "" : configured.Trim().ToUpperInvariant();
            int selected = codes.IndexOf(wanted);

            if (selected < 0)
            {
                selected = codes.Count;
                codes.Add(wanted);
                labels.Add(string.Format(notInPack, Name(wanted)));
            }

            return new LanguageChoices { Codes = codes.ToArray(), Labels = labels.ToArray(), Selected = selected };
        }

        // In English, as the options are; the font of the list has no Cyrillic or Asian letters. A shard may add any
        // language, so a code that is not here shows as it is.
        private static string Name(string code) => code switch
        {
            "CHS" => "Chinese (Simplified)",
            "CHT" => "Chinese (Traditional)",
            "CSY" => "Czech",
            "DEU" => "German",
            "ENU" => "English",
            "ESP" => "Spanish",
            "FRA" => "French",
            "ITA" => "Italian",
            "JPN" => "Japanese",
            "KOR" => "Korean",
            "PLK" => "Polish",
            "PTB" => "Portuguese (Brazil)",
            "RUS" => "Russian",
            _ => code
        };
    }
}
