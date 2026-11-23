using ConsoleForge.Data;
using ConsoleForge.Plugins.Customers.Domain;

using Microsoft.Data.SqlClient;

namespace ConsoleForge.Plugins.Customers.Data;

/// <summary>
/// SQL Server implementation. Every operation is a stored-procedure call; no SQL
/// text appears in C#. Column order matches <c>dbo.usp_Customer_*</c> SELECTs.
/// </summary>
public sealed class SqlCustomerRepository : ICustomerRepository
{
    public const string ListProcedure = "dbo.usp_Customer_List";
    public const string GetProcedure = "dbo.usp_Customer_Get";
    public const string CreateProcedure = "dbo.usp_Customer_Create";
    public const string UpdateProcedure = "dbo.usp_Customer_Update";
    public const string DeleteProcedure = "dbo.usp_Customer_Delete";
    public const string UpsertProcedure = "dbo.usp_Customer_Upsert";

    private readonly IStoredProcedureExecutor _executor;

    public SqlCustomerRepository(IStoredProcedureExecutor executor)
    {
        _executor = executor ?? throw new ArgumentNullException(nameof(executor));
    }

    public async Task<IReadOnlyList<Customer>> ListAsync(
        string? search,
        int limit,
        CancellationToken cancellationToken = default)
    {
        var call = StoredProcedureCall.To(ListProcedure)
            .With(
                SqlParameterSpec.Text("@Search", string.IsNullOrWhiteSpace(search) ? null : search.Trim(), 200),
                SqlParameterSpec.Int("@Limit", Math.Clamp(limit, 1, 500)));

        var result = await _executor
            .QueryAsync(call, CustomerMapper.Instance, cancellationToken)
            .ConfigureAwait(false);

        return result.Items;
    }

    public async Task<Customer?> GetAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var result = await _executor
            .QueryAsync(
                StoredProcedureCall.To(GetProcedure).With(SqlParameterSpec.Guid("@Id", id)),
                CustomerMapper.Instance,
                cancellationToken)
            .ConfigureAwait(false);

        return result.Items.Count == 0 ? null : result.Items[0];
    }

    public async Task<Customer> CreateAsync(CustomerInput input, CancellationToken cancellationToken = default)
    {
        var normalized = input.Normalize();

        var result = await _executor
            .QueryAsync(
                StoredProcedureCall.To(CreateProcedure)
                    .With(
                        SqlParameterSpec.Text("@Name", normalized.Name, 200),
                        SqlParameterSpec.Text("@Email", normalized.Email, 320),
                        SqlParameterSpec.Text("@Company", normalized.Company, 200),
                        SqlParameterSpec.Text("@Status", normalized.Status, 32)),
                CustomerMapper.Instance,
                cancellationToken)
            .ConfigureAwait(false);

        return result.Items.Count > 0
            ? result.Items[0]
            : throw new DataAccessException("Customer was created but the procedure returned no row.");
    }

    public async Task<Customer> UpdateAsync(
        Guid id,
        CustomerInput input,
        int version,
        CancellationToken cancellationToken = default)
    {
        var normalized = input.Normalize();

        var result = await _executor
            .QueryAsync(
                StoredProcedureCall.To(UpdateProcedure)
                    .With(
                        SqlParameterSpec.Guid("@Id", id),
                        SqlParameterSpec.Text("@Name", normalized.Name, 200),
                        SqlParameterSpec.Text("@Email", normalized.Email, 320),
                        SqlParameterSpec.Text("@Company", normalized.Company, 200),
                        SqlParameterSpec.Text("@Status", normalized.Status, 32),
                        SqlParameterSpec.Int("@Version", version)),
                CustomerMapper.Instance,
                cancellationToken)
            .ConfigureAwait(false);

        return result.Items.Count > 0
            ? result.Items[0]
            : throw new RecordNotFoundException($"Customer '{id}' no longer exists.");
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        // The procedure THROWs 50002 when the row is missing and RETURNs 1 when
        // it deleted one, so the outcome does not depend on RecordsAffected
        // (which is -1 with SET NOCOUNT ON).
        var result = await _executor
            .ExecuteAsync(
                StoredProcedureCall.To(DeleteProcedure)
                    .With(SqlParameterSpec.Guid("@Id", id))
                    .WithReturnValue(),
                cancellationToken)
            .ConfigureAwait(false);

        return result.ReturnValue is > 0;
    }

    public async Task<int> UpsertManyAsync(
        IReadOnlyList<CustomerInput> inputs,
        CancellationToken cancellationToken = default)
    {
        if (inputs.Count == 0)
        {
            return 0;
        }

        await using var session = await _executor
            .OpenSessionAsync(useTransaction: true, cancellationToken)
            .ConfigureAwait(false);

        var written = 0;
        try
        {
            foreach (var input in inputs)
            {
                var normalized = input.Normalize();
                await session.ExecuteAsync(
                        StoredProcedureCall.To(UpsertProcedure)
                            .With(
                                SqlParameterSpec.Text("@Name", normalized.Name, 200),
                                SqlParameterSpec.Text("@Email", normalized.Email, 320),
                                SqlParameterSpec.Text("@Company", normalized.Company, 200),
                                SqlParameterSpec.Text("@Status", normalized.Status, 32)),
                        cancellationToken)
                    .ConfigureAwait(false);

                written++;
            }

            await session.CommitAsync(cancellationToken).ConfigureAwait(false);
            return written;
        }
        catch
        {
            await session.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            throw;
        }
    }

    private sealed class CustomerMapper : IRowMapper<Customer>
    {
        public static readonly CustomerMapper Instance = new();

        public Customer Map(SqlDataReader reader) =>
            new(
                reader.GetGuid("Id"),
                reader.GetString("Name"),
                reader.GetString("Email"),
                reader.GetNullableString("Company"),
                reader.GetString("Status"),
                reader.GetInt32("Version"),
                new DateTimeOffset(reader.GetUtcDateTime("CreatedUtc")),
                new DateTimeOffset(reader.GetUtcDateTime("UpdatedUtc")));
    }
}
