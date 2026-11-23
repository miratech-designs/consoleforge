using System.Data;

using Microsoft.Data.SqlClient;

namespace ConsoleForge.Data;

/// <summary>
/// Describes one stored-procedure invocation. Repositories compose these; they
/// never contain SQL text, and parameter names/types are explicit.
/// </summary>
public sealed class StoredProcedureCall
{
    private readonly List<SqlParameterSpec> _parameters = [];

    private StoredProcedureCall(string name)
    {
        Name = name;
    }

    public string Name { get; }

    public IReadOnlyList<SqlParameterSpec> Parameters => _parameters;

    public int? CommandTimeoutSeconds { get; private set; }

    /// <summary>Adds a <c>@RETURN_VALUE</c> parameter, for procedures that return an int.</summary>
    public bool WantReturnValue { get; private set; }

    public static StoredProcedureCall To(string procedureName)
    {
        var name = SqlIdentifier.ValidateProcedureName(procedureName);
        return new StoredProcedureCall(name);
    }

    public StoredProcedureCall With(SqlParameterSpec parameter)
    {
        ArgumentNullException.ThrowIfNull(parameter);
        _parameters.Add(parameter);
        return this;
    }

    public StoredProcedureCall With(params SqlParameterSpec[] parameters)
    {
        foreach (var parameter in parameters)
        {
            With(parameter);
        }

        return this;
    }

    public StoredProcedureCall WithTimeout(int seconds)
    {
        if (seconds <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(seconds), "Timeout must be positive.");
        }

        CommandTimeoutSeconds = seconds;
        return this;
    }

    public StoredProcedureCall WithReturnValue()
    {
        WantReturnValue = true;
        return this;
    }

    public void Validate()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var parameter in _parameters)
        {
            if (!names.Add(parameter.Name))
            {
                throw new InvalidOperationException(
                    $"Procedure '{Name}' receives parameter '{parameter.Name}' more than once.");
            }

            if (parameter.Direction == ParameterDirection.Output && parameter.Value is not null)
            {
                throw new InvalidOperationException(
                    $"Output parameter '{parameter.Name}' must not supply a value. Use InputOutput if both directions are needed.");
            }
        }
    }

    public override string ToString() => $"{Name} ({_parameters.Count} parameters)";
}

/// <summary>Typed parameter definition with helpers for the common SQL types.</summary>
public sealed class SqlParameterSpec
{
    public SqlParameterSpec(
        string name,
        SqlDbType type,
        object? value = null,
        ParameterDirection direction = ParameterDirection.Input,
        int? size = null,
        byte? precision = null,
        byte? scale = null)
    {
        Name = SqlIdentifier.ValidateParameterName(name);
        Type = type;
        Direction = direction;
        Value = direction == ParameterDirection.Output ? null : value;
        Size = size;
        Precision = precision;
        Scale = scale;
    }

    public string Name { get; }

    public SqlDbType Type { get; }

    public object? Value { get; }

    public ParameterDirection Direction { get; }

    public int? Size { get; }

    public byte? Precision { get; }

    public byte? Scale { get; }

    public static SqlParameterSpec Input(string name, object? value, SqlDbType type, int? size = null) =>
        new(name, type, value, ParameterDirection.Input, size);

    public static SqlParameterSpec Text(string name, string? value, int size = 4000) =>
        new(name, SqlDbType.NVarChar, value, ParameterDirection.Input, size);

    public static SqlParameterSpec Int(string name, int? value) =>
        new(name, SqlDbType.Int, value);

    public static SqlParameterSpec BigInt(string name, long? value) =>
        new(name, SqlDbType.BigInt, value);

    public static SqlParameterSpec Bit(string name, bool? value) =>
        new(name, SqlDbType.Bit, value);

    public static SqlParameterSpec Guid(string name, Guid? value) =>
        new(name, SqlDbType.UniqueIdentifier, value);

    public static SqlParameterSpec Decimal(string name, decimal? value, byte precision = 18, byte scale = 2) =>
        new(name, SqlDbType.Decimal, value, ParameterDirection.Input, size: null, precision, scale);

    public static SqlParameterSpec DateTimeUtc(string name, DateTimeOffset? value) =>
        new(name, SqlDbType.DateTime2, value?.UtcDateTime, ParameterDirection.Input, 3);

    public static SqlParameterSpec Output(string name, SqlDbType type, int? size = null) =>
        new(name, type, null, ParameterDirection.Output, size);

    public static SqlParameterSpec InputOutput(string name, SqlDbType type, object? value, int? size = null) =>
        new(name, type, value, ParameterDirection.InputOutput, size);

    public static SqlParameterSpec IntOutput(string name) => Output(name, SqlDbType.Int);

    public static SqlParameterSpec TextOutput(string name, int size = 4000) => Output(name, SqlDbType.NVarChar, size);
}
