using ConsoleForge.Plugins.Customers.Domain;

namespace ConsoleForge.Plugins.Customers.Data;

/// <summary>
/// The only persistence surface commands see. Two implementations exist: stored
/// procedures (production) and an in-memory demo used by <c>Provider=InMemory</c>.
/// </summary>
public interface ICustomerRepository
{
    Task<IReadOnlyList<Customer>> ListAsync(string? search, int limit, CancellationToken cancellationToken = default);

    Task<Customer?> GetAsync(Guid id, CancellationToken cancellationToken = default);

    Task<Customer> CreateAsync(CustomerInput input, CancellationToken cancellationToken = default);

    Task<Customer> UpdateAsync(Guid id, CustomerInput input, int version, CancellationToken cancellationToken = default);

    Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>Imports rows by email; returns the number written.</summary>
    Task<int> UpsertManyAsync(IReadOnlyList<CustomerInput> inputs, CancellationToken cancellationToken = default);
}
