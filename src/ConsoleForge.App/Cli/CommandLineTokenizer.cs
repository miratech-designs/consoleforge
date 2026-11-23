namespace ConsoleForge.App.Cli;

/// <summary>
/// Splits an interactive input line into arguments. Supports single and double
/// quotes and backslash escapes inside double quotes. No shell expansion of any
/// kind is performed.
/// </summary>
public static class CommandLineTokenizer
{
    public static IReadOnlyList<string> Split(string? input)
    {
        var tokens = new List<string>();
        if (string.IsNullOrWhiteSpace(input))
        {
            return tokens;
        }

        var current = new System.Text.StringBuilder();
        var inQuotes = false;
        var quote = '\0';
        var hasContent = false;

        for (var index = 0; index < input.Length; index++)
        {
            var character = input[index];

            if (inQuotes)
            {
                if (quote == '"' && character == '\\' && index + 1 < input.Length)
                {
                    current.Append(input[++index]);
                    hasContent = true;
                    continue;
                }

                if (character == quote)
                {
                    inQuotes = false;
                    continue;
                }

                current.Append(character);
                hasContent = true;
                continue;
            }

            if (character is '"' or '\'')
            {
                inQuotes = true;
                quote = character;
                hasContent = true;
                continue;
            }

            if (char.IsWhiteSpace(character))
            {
                if (hasContent)
                {
                    tokens.Add(current.ToString());
                    current.Clear();
                    hasContent = false;
                }

                continue;
            }

            current.Append(character);
            hasContent = true;
        }

        if (hasContent)
        {
            tokens.Add(current.ToString());
        }

        return tokens;
    }
}
