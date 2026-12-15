namespace OnScreenKeyboard.LayoutGen;

/// <summary>The <c>--name value</c> pairs that follow a command on the command line.</summary>
internal sealed class CommandOptions
{
    private readonly Dictionary<string, string> _values;

    private CommandOptions(Dictionary<string, string> values) => _values = values;

    /// <summary>Parses option pairs, accepting only the names in <paramref name="allowed"/>.</summary>
    /// <exception cref="UsageException">An option is unknown, repeated or has no value.</exception>
    public static CommandOptions Parse(ReadOnlySpan<string> args, params ReadOnlySpan<string> allowed)
    {
        Dictionary<string, string> values = new(StringComparer.Ordinal);
        for (int i = 0; i < args.Length; i += 2)
        {
            string name = args[i];
            if (!allowed.Contains(name))
            {
                throw new UsageException($"unknown option \"{name}\".");
            }

            if (i + 1 >= args.Length || allowed.Contains(args[i + 1]))
            {
                throw new UsageException($"option {name} needs a value.");
            }

            if (!values.TryAdd(name, args[i + 1]))
            {
                throw new UsageException($"option {name} is given more than once.");
            }
        }

        return new CommandOptions(values);
    }

    /// <summary>Returns the value of an option that must be present and not empty.</summary>
    /// <exception cref="UsageException">The option is missing or empty.</exception>
    public string Require(string name)
    {
        if (_values.TryGetValue(name, out string? value) && value.Length > 0)
        {
            return value;
        }

        throw new UsageException($"option {name} is required.");
    }
}
