using ConsoleForge.Data;
using ConsoleForge.Plugins.Customers.Domain;

namespace ConsoleForge.Plugins.Customers.Data;

/// <summary>
/// Demo repository. It exists so the host, TUI and plugin model can be evaluated
/// without a SQL Server. Never use it for real data: it is process-local and
/// loses everything on exit.
/// </summary>
public sealed class InMemoryCustomerRepository : ICustomerRepository
{
    private readonly object _gate = new();
    private readonly Dictionary<Guid, Customer> _customers = [];

    public InMemoryCustomerRepository()
    {
        var now = DateTimeOffset.UtcNow;
        Add(new Customer(
            Guid.Parse("11111111-1111-1111-1111-111111111111"),
            "Ada Lovelace",
            "ada@example.com",
            "Analytical Engines",
            "active",
            1,
            now,
            now));

        Add(new Customer(
            Guid.Parse("22222222-2222-2222-2222-222222222222"),
            "Grace Hopper",
            "grace@example.com",
            "US Navy",
            "active",
            1,
            now,
            now));

        Add(new Customer(
            Guid.Parse("33333333-3333-3333-3333-333333333333"),
            "Alan Turing",
            "alan@example.com",
            null,
            "prospect",
            1,
            now,
            now));
    }

    public Task<IReadOnlyList<Customer>> ListAsync(
        string? search,
        int limit,
        CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            IEnumerable<Customer> query = _customers.Values;

            if (!string.IsNullOrWhiteSpace(search))
            {
                var needle = search.Trim();
                query = query.Where(customer =>
                    customer.Name.Contains(needle, StringComparison.OrdinalIgnoreCase) ||
                    customer.Email.Contains(needle, StringComparison.OrdinalIgnoreCase) ||
                    (customer.Company?.Contains(needle, StringComparison.OrdinalIgnoreCase) ?? false));
            }

            IReadOnlyList<Customer> result = query
                .OrderBy(customer => customer.Name, StringComparer.OrdinalIgnoreCase)
                .Take(Math.Clamp(limit, 1, 500))
                .ToArray();

            return Task.FromResult(result);
        }
    }

    public Task<Customer?> GetAsync(Guid id, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            return Task.FromResult(_customers.TryGetValue(id, out var customer) ? customer : null);
        }
    }

    public Task<Customer> CreateAsync(CustomerInput input, CancellationToken cancellationToken = default)
    {
        var normalized = input.Normalize();
        lock (_gate)
        {
            if (_customers.Values.Any(customer =>
                    string.Equals(customer.Email, normalized.Email, StringComparison.OrdinalIgnoreCase)))
            {
                throw new DuplicateRecordException(
                    $"A customer with email '{normalized.Email}' already exists.");
            }

            var now = DateTimeOffset.UtcNow;
            var customer = new Customer(Guid.NewGuid(), normalized.Name, normalized.Email, normalized.Company, normalized.Status, 1, now, now);
            _customers[customer.Id] = customer;
            return Task.FromResult(customer);
        }
    }

    public Task<Customer> UpdateAsync(
        Guid id,
        CustomerInput input,
        int version,
        CancellationToken cancellationToken = default)
    {
        var normalized = input.Normalize();
        lock (_gate)
        {
            if (!_customers.TryGetValue(id, out var existing))
            {
                throw new RecordNotFoundException($"Customer '{id}' was not found.");
            }

            if (existing.Version != version)
            {
                throw new ConflictException(
                    $"Customer '{id}' was modified by someone else (expected version {version}, found {existing.Version}).");
            }

            if (_customers.Values.Any(customer =>
                    customer.Id != id &&
                    string.Equals(customer.Email, normalized.Email, StringComparison.OrdinalIgnoreCase)))
            {
                throw new DuplicateRecordException($"A customer with email '{normalized.Email}' already exists.");
            }

            var updated = existing with
            {
                Name = normalized.Name,
                Email = normalized.Email,
                Company = normalized.Company,
                Status = normalized.Status,
                Version = existing.Version + 1,
                UpdatedUtc = DateTimeOffset.UtcNow,
            };

            _customers[id] = updated;
            return Task.FromResult(updated);
        }
    }

    public Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            if (!_customers.Remove(id))
            {
                throw new RecordNotFoundException($"Customer '{id}' was not found.");
            }

            return Task.FromResult(true);
        }
    }

    public Task<int> UpsertManyAsync(
        IReadOnlyList<CustomerInput> inputs,
        CancellationToken cancellationToken = default)
    {
        var written = 0;
        lock (_gate)
        {
            foreach (var input in inputs)
            {
                var normalized = input.Normalize();
                var existing = _customers.Values.FirstOrDefault(customer =>
                    string.Equals(customer.Email, normalized.Email, StringComparison.OrdinalIgnoreCase));

                if (existing is null)
                {
                    var now = DateTimeOffset.UtcNow;
                    var created = new Customer(
                        Guid.NewGuid(),
                        normalized.Name,
                        normalized.Email,
                        normalized.Company,
                        normalized.Status,
                        1,
                        now,
                        now);

                    _customers[created.Id] = created;
                }
                else
                {
                    _customers[existing.Id] = existing with
                    {
                        Name = normalized.Name,
                        Company = normalized.Company,
                        Status = normalized.Status,
                        Version = existing.Version + 1,
                        UpdatedUtc = DateTimeOffset.UtcNow,
                    };
                }

                written++;
            }
        }

        return Task.FromResult(written);
    }

    private void Add(Customer customer) => _customers[customer.Id] = customer;
}
