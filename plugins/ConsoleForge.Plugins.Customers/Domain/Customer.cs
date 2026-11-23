using ConsoleForge.Data;

namespace ConsoleForge.Plugins.Customers.Domain;

/// <summary>A customer as returned by the database. Version drives optimistic concurrency.</summary>
public sealed record Customer(
    Guid Id,
    string Name,
    string Email,
    string? Company,
    string Status,
    int Version,
    DateTimeOffset CreatedUtc,
    DateTimeOffset UpdatedUtc);

/// <summary>Writable customer fields. Validation is duplicated in SQL: never trust the client.</summary>
public sealed record CustomerInput(string Name, string Email, string? Company, string Status)
{
    public const int MaxNameLength = 200;
    public const int MaxEmailLength = 320;
    public const int MaxCompanyLength = 200;

    public static CustomerInput Create(string? name, string? email, string? company, string? status) =>
        new(
            (name ?? string.Empty).Trim(),
            (email ?? string.Empty).Trim().ToLowerInvariant(),
            string.IsNullOrWhiteSpace(company) ? null : company.Trim(),
            string.IsNullOrWhiteSpace(status) ? "active" : status.Trim().ToLowerInvariant());

    public CustomerInput Normalize()
    {
        var normalized = Create(Name, Email, Company, Status);

        if (normalized.Name.Length == 0)
        {
            throw new DataValidationException("Customer name is required.");
        }

        if (normalized.Name.Length > MaxNameLength)
        {
            throw new DataValidationException($"Customer name must be at most {MaxNameLength} characters.");
        }

        if (normalized.Email.Length == 0)
        {
            throw new DataValidationException("Customer email is required.");
        }

        if (normalized.Email.Length > MaxEmailLength ||
            normalized.Email.IndexOf('@') <= 0 ||
            normalized.Email.LastIndexOf('.') < normalized.Email.IndexOf('@'))
        {
            throw new DataValidationException($"'{normalized.Email}' is not a valid email address.");
        }

        if (normalized.Company is { Length: > MaxCompanyLength })
        {
            throw new DataValidationException($"Company must be at most {MaxCompanyLength} characters.");
        }

        if (normalized.Status is not ("active" or "inactive" or "prospect"))
        {
            throw new DataValidationException("Status must be active, inactive or prospect.");
        }

        return normalized;
    }
}
