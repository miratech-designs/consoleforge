namespace ConsoleForge.Data;

/// <summary>
/// Explicit row mapping. One mapper class per result shape keeps SQL column
/// knowledge out of domain code and avoids both reflection and expression trees.
/// </summary>
public interface IRowMapper<out T>
{
    T Map(Microsoft.Data.SqlClient.SqlDataReader reader);
}

/// <summary>Reads a column by name; ordinals are resolved per row for clarity.</summary>
public static class DbReaderExtensions
{
    public static string GetString(this Microsoft.Data.SqlClient.SqlDataReader reader, string name) =>
        reader.GetFieldValue<string>(reader.GetOrdinal(name));

    public static string? GetNullableString(this Microsoft.Data.SqlClient.SqlDataReader reader, string name)
    {
        var ordinal = reader.GetOrdinal(name);
        return reader.IsDBNull(ordinal) ? null : reader.GetFieldValue<string>(ordinal);
    }

    public static int GetInt32(this Microsoft.Data.SqlClient.SqlDataReader reader, string name) =>
        reader.GetFieldValue<int>(reader.GetOrdinal(name));

    public static int? GetNullableInt32(this Microsoft.Data.SqlClient.SqlDataReader reader, string name)
    {
        var ordinal = reader.GetOrdinal(name);
        return reader.IsDBNull(ordinal) ? null : reader.GetFieldValue<int>(ordinal);
    }

    public static long GetInt64(this Microsoft.Data.SqlClient.SqlDataReader reader, string name) =>
        reader.GetFieldValue<long>(reader.GetOrdinal(name));

    public static bool GetBoolean(this Microsoft.Data.SqlClient.SqlDataReader reader, string name) =>
        reader.GetFieldValue<bool>(reader.GetOrdinal(name));

    public static decimal GetDecimal(this Microsoft.Data.SqlClient.SqlDataReader reader, string name) =>
        reader.GetFieldValue<decimal>(reader.GetOrdinal(name));

    public static Guid GetGuid(this Microsoft.Data.SqlClient.SqlDataReader reader, string name) =>
        reader.GetFieldValue<Guid>(reader.GetOrdinal(name));

    public static DateTime GetUtcDateTime(this Microsoft.Data.SqlClient.SqlDataReader reader, string name)
    {
        var value = reader.GetFieldValue<DateTime>(reader.GetOrdinal(name));
        return DateTime.SpecifyKind(value, DateTimeKind.Utc);
    }

    public static DateTime? GetNullableUtcDateTime(this Microsoft.Data.SqlClient.SqlDataReader reader, string name)
    {
        var ordinal = reader.GetOrdinal(name);
        return reader.IsDBNull(ordinal)
            ? null
            : DateTime.SpecifyKind(reader.GetFieldValue<DateTime>(ordinal), DateTimeKind.Utc);
    }

    public static byte[] GetBytes(this Microsoft.Data.SqlClient.SqlDataReader reader, string name) =>
        reader.GetFieldValue<byte[]>(reader.GetOrdinal(name));
}
