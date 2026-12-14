namespace LlrpCli.Commands;

internal static class TagHex
{
    public static byte[] Parse(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var normalized = new char[value.Length];
        int length = 0;
        foreach (char character in value)
        {
            if (char.IsWhiteSpace(character) || character is ':' or '-')
            {
                continue;
            }

            if (!Uri.IsHexDigit(character))
            {
                throw new FormatException($"Character '{character}' is not hexadecimal.");
            }

            normalized[length++] = character;
        }

        if (length == 0)
        {
            throw new FormatException("A hexadecimal frame cannot be empty.");
        }

        if ((length & 1) != 0)
        {
            throw new FormatException("A hexadecimal frame must contain an even number of digits.");
        }

        return Convert.FromHexString(normalized.AsSpan(0, length));
    }
}
