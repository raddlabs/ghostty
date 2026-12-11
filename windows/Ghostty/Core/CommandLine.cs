using System.Text;

namespace Ghostty.Core;

/// <summary>
/// Builds a Windows command line from an argv, with the quoting rules
/// CommandLineToArgvW (and libghostty's split of a command string) parse,
/// so the argv comes back exactly. Mirrors windowsCommandLine in
/// src/global.zig.
/// </summary>
internal static class CommandLine
{
    public static string Join(IEnumerable<string> argv)
    {
        var sb = new StringBuilder();
        bool first = true;
        foreach (var arg in argv)
        {
            if (!first) sb.Append(' ');
            if (first)
            {
                // The program is parsed specially: quotes toggle and
                // backslashes are literal. Paths can't contain quotes.
                var program = arg.Replace("\"", "");
                if (program.Length == 0 || program.IndexOfAny([' ', '\t']) >= 0)
                    sb.Append('"').Append(program).Append('"');
                else
                    sb.Append(program);
                first = false;
                continue;
            }
            AppendQuoted(sb, arg);
        }
        return sb.ToString();
    }

    static void AppendQuoted(StringBuilder sb, string arg)
    {
        if (arg.Length > 0 && arg.IndexOfAny([' ', '\t', '"']) < 0)
        {
            sb.Append(arg);
            return;
        }
        sb.Append('"');
        int backslashes = 0;
        foreach (var c in arg)
        {
            if (c == '\\') { backslashes++; continue; }
            // Backslashes before a quote are doubled and the quote escaped;
            // elsewhere they're literal.
            sb.Append('\\', c == '"' ? backslashes * 2 + 1 : backslashes);
            backslashes = 0;
            sb.Append(c);
        }
        // Trailing backslashes precede the closing quote, so double them.
        sb.Append('\\', backslashes * 2).Append('"');
    }
}
