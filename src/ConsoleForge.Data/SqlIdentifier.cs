using System.Text.RegularExpressions;

namespace ConsoleForge.Data;

/// <summary>
/// SQL identifiers used by the data layer. Stored-procedure names are validated
/// so no caller can smuggle SQL through a name; dynamic identifiers are quoted.
/// </summary>
public static partial class SqlIdentifier
{
    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*(\.[A-Za-z_][A-Za-z0-9_]*)?$", RegexOptions.CultureInvariant)]
    private static partial Regex ProcedureNamePattern();

    [GeneratedRegex(@"^@?[A-Za-z_][A-Za-z0-9_]*$", RegexOptions.CultureInvariant)]
    private static partial Regex ParameterNamePattern();

    [GeneratedRegex(@"^[A-Za-z0-9_ #$@-]+$", RegexOptions.CultureInvariant)]
    private static partial Regex DatabaseNamePattern();

    public static string ValidateProcedureName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || !ProcedureNamePattern().IsMatch(name))
        {
            throw new ArgumentException(
                $"'{name}' is not a valid stored-procedure name. Use 'proc' or 'schema.proc'.",
                nameof(name));
        }

        return name;
    }

    public static string ValidateParameterName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || !ParameterNamePattern().IsMatch(name))
        {
            throw new ArgumentException(
                $"'{name}' is not a valid parameter name. Use letters, digits and underscores.",
                nameof(name));
        }

        return name.StartsWith('@') ? name : "@" + name;
    }

    /// <summary>Wraps an identifier in brackets and escapes closing brackets.</summary>
    public static string Quote(string identifier)
    {
        ArgumentNullException.ThrowIfNull(identifier);
        return "[" + identifier.Replace("]", "]]", StringComparison.Ordinal) + "]";
    }

    /// <summary>Quotes a dotted name, for example <c>dbo.Customers</c>.</summary>
    public static string QuoteQualified(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return string.Join('.', name.Split('.').Select(Quote));
    }

    /// <summary>
    /// Validates a database name used in CREATE/DROP DATABASE. Identifiers cannot
    /// be parameterized, so this allow-list plus <see cref="Quote"/> is required.
    /// </summary>
    public static string ValidateDatabaseName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || !DatabaseNamePattern().IsMatch(name))
        {
            throw new ArgumentException(
                $"'{name}' is not a valid database name. Use letters, digits, spaces, '_', '-', '#', '$' or '@'.",
                nameof(name));
        }

        return name;
    }
}
