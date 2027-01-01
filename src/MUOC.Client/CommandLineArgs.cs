namespace MUOC
{
    internal static class CommandLineArgs
    {
        /// <summary>
        /// Reads the option at <paramref name="i"/> and moves <paramref name="i"/> to the last argument it used. "-name value",
        /// "--name value", "-name=value" and "--name=value" are the same; the name comes back in lower case. Only the form
        /// with "=" takes a value that starts with "-". False: not an option.
        /// </summary>
        public static bool TryRead(string[] args, ref int i, out string name, out string value)
        {
            string arg = args[i];
            name = value = string.Empty;

            if (!arg.StartsWith('-'))
            {
                return false;
            }

            int start = arg.StartsWith("--", System.StringComparison.Ordinal) ? 2 : 1;
            int equals = arg.IndexOf('=');
            name = arg.Substring(start, (equals < 0 ? arg.Length : equals) - start).ToLowerInvariant();

            if (name.Length == 0)
            {
                return false;
            }

            if (equals >= 0)
            {
                value = arg.Substring(equals + 1);
            }
            else if (i + 1 < args.Length && !string.IsNullOrWhiteSpace(args[i + 1]) && !args[i + 1].StartsWith('-'))
            {
                value = args[++i];
            }

            return true;
        }
    }
}
