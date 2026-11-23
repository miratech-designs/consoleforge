using System.Globalization;

using ConsoleForge.Contracts.Commands;
using ConsoleForge.Contracts.Output;
using ConsoleForge.Data;
using ConsoleForge.Plugins.Customers.Data;
using ConsoleForge.Plugins.Customers.Domain;

namespace ConsoleForge.Plugins.Customers.Commands;

internal static class CustomerPresentation
{
    public static Table ToTable(IReadOnlyList<Customer> customers, string title = "Customers") =>
        Table.Of(
            $"{title} ({customers.Count})",
            ["Id", "Name", "Email", "Company", "Status", "Ver"],
            customers
                .Select(customer => (IReadOnlyList<string>)new[]
                {
                    customer.Id.ToString()[..8],
                    customer.Name,
                    customer.Email,
                    customer.Company ?? "-",
                    customer.Status,
                    customer.Version.ToString(CultureInfo.InvariantCulture),
                })
                .ToList());

    public static void WriteJson(ICommandContext context, IEnumerable<Customer> customers)
    {
        var items = customers.Select(customer => new
        {
            customer.Id,
            customer.Name,
            customer.Email,
            customer.Company,
            customer.Status,
            customer.Version,
            customer.CreatedUtc,
            customer.UpdatedUtc,
        }).ToArray();

        context.Output.WriteJson(new { count = items.Length, items });
    }

    public static bool TryParseId(string? text, out Guid id) =>
        Guid.TryParse(text, out id);
}

public sealed class CustomerListCommand : ICommand
{
    private readonly ICustomerRepository _repository;

    public CustomerListCommand(ICustomerRepository repository)
    {
        _repository = repository;
    }

    public CommandDescriptor Descriptor { get; } = new()
    {
        Name = "customer list",
        Summary = "List customers, optionally filtered by a search term.",
        Options =
        [
            new CommandOption("search", "s", "Match name, email or company.", RequiresValue: true),
            new CommandOption("limit", "n", "Maximum rows to return (default 25, max 500).", RequiresValue: true),
        ],
        Examples =
        [
            "customer list",
            "customer list --search ada --limit 10",
        ],
    };

    public async Task<CommandResult> ExecuteAsync(
        CommandInvocation invocation,
        ICommandContext context,
        CancellationToken cancellationToken)
    {
        var limit = Math.Clamp(invocation.GetIntOption("limit", 25), 1, 500);
        var customers = await _repository
            .ListAsync(invocation.GetOption("search"), limit, cancellationToken)
            .ConfigureAwait(false);

        if (context.Output.JsonMode)
        {
            CustomerPresentation.WriteJson(context, customers);
            return CommandResult.Ok();
        }

        if (customers.Count == 0)
        {
            context.Output.WriteLine("No customers matched.", OutputStyle.Muted);
            return CommandResult.Ok();
        }

        context.Output.WriteTable(CustomerPresentation.ToTable(customers));
        return CommandResult.Ok();
    }
}

public sealed class CustomerGetCommand : ICommand
{
    private readonly ICustomerRepository _repository;

    public CustomerGetCommand(ICustomerRepository repository)
    {
        _repository = repository;
    }

    public CommandDescriptor Descriptor { get; } = new()
    {
        Name = "customer get",
        Summary = "Show one customer by id.",
        Arguments = [new CommandArgument("id", "Customer GUID.")],
        Examples = ["customer get 11111111-1111-1111-1111-111111111111"],
    };

    public async Task<CommandResult> ExecuteAsync(
        CommandInvocation invocation,
        ICommandContext context,
        CancellationToken cancellationToken)
    {
        if (!CustomerPresentation.TryParseId(invocation.GetArgument(0), out var id))
        {
            return CommandResult.Usage("customer get expects a valid GUID.");
        }

        var customer = await _repository.GetAsync(id, cancellationToken).ConfigureAwait(false);
        if (customer is null)
        {
            return CommandResult.Fail($"Customer '{id}' was not found.");
        }

        if (context.Output.JsonMode)
        {
            CustomerPresentation.WriteJson(context, [customer]);
            return CommandResult.Ok();
        }

        var rows = new List<IReadOnlyList<string>>
        {
            new[] { "Id", customer.Id.ToString() },
            new[] { "Name", customer.Name },
            new[] { "Email", customer.Email },
            new[] { "Company", customer.Company ?? "-" },
            new[] { "Status", customer.Status },
            new[] { "Version", customer.Version.ToString(CultureInfo.InvariantCulture) },
            new[] { "Created (UTC)", customer.CreatedUtc.ToString("u", CultureInfo.InvariantCulture) },
            new[] { "Updated (UTC)", customer.UpdatedUtc.ToString("u", CultureInfo.InvariantCulture) },
        };

        context.Output.WriteTable(Table.Of("Customer", ["Field", "Value"], rows));
        return CommandResult.Ok();
    }
}

public sealed class CustomerAddCommand : ICommand
{
    private readonly ICustomerRepository _repository;

    public CustomerAddCommand(ICustomerRepository repository)
    {
        _repository = repository;
    }

    public CommandDescriptor Descriptor { get; } = new()
    {
        Name = "customer add",
        Summary = "Create a customer.",
        Arguments =
        [
            new CommandArgument("name", "Customer name."),
            new CommandArgument("email", "Unique email address."),
        ],
        Options =
        [
            new CommandOption("company", "c", "Company name.", RequiresValue: true),
            new CommandOption("status", null, "active, inactive or prospect (default active).", RequiresValue: true),
        ],
        Examples = ["customer add \"Ada Lovelace\" ada@example.com --company \"Analytical Engines\""],
    };

    public async Task<CommandResult> ExecuteAsync(
        CommandInvocation invocation,
        ICommandContext context,
        CancellationToken cancellationToken)
    {
        var input = CustomerInput.Create(
            invocation.GetArgument(0),
            invocation.GetArgument(1),
            invocation.GetOption("company"),
            invocation.GetOption("status"));

        var customer = await _repository.CreateAsync(input, cancellationToken).ConfigureAwait(false);
        if (context.Output.JsonMode)
        {
            CustomerPresentation.WriteJson(context, [customer]);
        }
        else
        {
            context.Output.WriteSuccess($"Created customer {customer.Id} ({customer.Email}).");
        }

        return CommandResult.Ok();
    }
}

public sealed class CustomerUpdateCommand : ICommand
{
    private readonly ICustomerRepository _repository;

    public CustomerUpdateCommand(ICustomerRepository repository)
    {
        _repository = repository;
    }

    public CommandDescriptor Descriptor { get; } = new()
    {
        Name = "customer update",
        Summary = "Update fields of an existing customer (optimistic concurrency).",
        Arguments = [new CommandArgument("id", "Customer GUID.")],
        Options =
        [
            new CommandOption("name", null, "New name.", RequiresValue: true),
            new CommandOption("email", null, "New unique email.", RequiresValue: true),
            new CommandOption("company", null, "New company; pass an empty string to clear.", RequiresValue: true),
            new CommandOption("status", null, "active, inactive or prospect.", RequiresValue: true),
            new CommandOption("version", null, "Expected version (defaults to the current version).", RequiresValue: true),
        ],
        Examples =
        [
            "customer update 11111111-1111-1111-1111-111111111111 --status inactive",
            "customer update 1111... --name \"Ada L.\" --version 3",
        ],
    };

    public async Task<CommandResult> ExecuteAsync(
        CommandInvocation invocation,
        ICommandContext context,
        CancellationToken cancellationToken)
    {
        if (!CustomerPresentation.TryParseId(invocation.GetArgument(0), out var id))
        {
            return CommandResult.Usage("customer update expects a valid GUID.");
        }

        var current = await _repository.GetAsync(id, cancellationToken).ConfigureAwait(false);
        if (current is null)
        {
            return CommandResult.Fail($"Customer '{id}' was not found.");
        }

        var input = CustomerInput.Create(
            invocation.GetOption("name") ?? current.Name,
            invocation.GetOption("email") ?? current.Email,
            invocation.Options.ContainsKey("company") ? invocation.GetOption("company") : current.Company,
            invocation.GetOption("status") ?? current.Status);

        var version = int.TryParse(invocation.GetOption("version"), out var parsedVersion)
            ? parsedVersion
            : current.Version;

        var updated = await _repository.UpdateAsync(id, input, version, cancellationToken).ConfigureAwait(false);
        if (context.Output.JsonMode)
        {
            CustomerPresentation.WriteJson(context, [updated]);
        }
        else
        {
            context.Output.WriteSuccess($"Updated customer {updated.Id} (version {updated.Version}).");
        }

        return CommandResult.Ok();
    }
}

public sealed class CustomerDeleteCommand : ICommand
{
    private readonly ICustomerRepository _repository;

    public CustomerDeleteCommand(ICustomerRepository repository)
    {
        _repository = repository;
    }

    public CommandDescriptor Descriptor { get; } = new()
    {
        Name = "customer delete",
        Summary = "Delete a customer after explicit confirmation.",
        Arguments = [new CommandArgument("id", "Customer GUID.")],
        Options = [new CommandOption("yes", "y", "Confirm deletion.")],
        Examples = ["customer delete 11111111-1111-1111-1111-111111111111 --yes"],
    };

    public async Task<CommandResult> ExecuteAsync(
        CommandInvocation invocation,
        ICommandContext context,
        CancellationToken cancellationToken)
    {
        if (!CustomerPresentation.TryParseId(invocation.GetArgument(0), out var id))
        {
            return CommandResult.Usage("customer delete expects a valid GUID.");
        }

        if (!invocation.GetFlag("yes"))
        {
            return CommandResult.Usage("Refusing to delete without --yes.");
        }

        var deleted = await _repository.DeleteAsync(id, cancellationToken).ConfigureAwait(false);
        if (!deleted)
        {
            return CommandResult.Fail($"Customer '{id}' was not found.");
        }

        if (context.Output.JsonMode)
        {
            context.Output.WriteJson(new { deleted = true, id });
        }
        else
        {
            context.Output.WriteSuccess($"Deleted customer {id}.");
        }

        return CommandResult.Ok();
    }
}

public sealed class CustomerImportCommand : ICommand
{
    private readonly ICustomerRepository _repository;

    public CustomerImportCommand(ICustomerRepository repository)
    {
        _repository = repository;
    }

    public CommandDescriptor Descriptor { get; } = new()
    {
        Name = "customer import",
        Summary = "Import customers from a CSV file (name,email,company,status).",
        Description = "The header row is optional. Rows are upserted by email inside one transaction " +
                      "when the SQL Server provider is used. Quoted fields and doubled quotes are supported.",
        Arguments = [new CommandArgument("file", "Path to a UTF-8 CSV file.")],
        Options = [new CommandOption("dry-run", null, "Parse and validate without writing.")],
        Examples = ["customer import ./samples/customers.csv", "customer import data.csv --dry-run"],
    };

    public async Task<CommandResult> ExecuteAsync(
        CommandInvocation invocation,
        ICommandContext context,
        CancellationToken cancellationToken)
    {
        var path = invocation.GetArgument(0);
        if (string.IsNullOrWhiteSpace(path))
        {
            return CommandResult.Usage("customer import expects a file path.");
        }

        path = Path.GetFullPath(path);
        if (!File.Exists(path))
        {
            return CommandResult.Usage($"File '{path}' does not exist.");
        }

        var inputs = new List<CustomerInput>();
        var lineNumber = 0;
        foreach (var line in File.ReadLines(path))
        {
            cancellationToken.ThrowIfCancellationRequested();
            lineNumber++;

            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            var fields = SplitCsv(line);
            if (lineNumber == 1 && fields[0].Equals("name", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (fields.Count < 2)
            {
                return CommandResult.Usage($"Line {lineNumber}: expected at least name,email.");
            }

            inputs.Add(CustomerInput.Create(
                fields[0],
                fields[1],
                fields.Count > 2 ? fields[2] : null,
                fields.Count > 3 ? fields[3] : null).Normalize());
        }

        if (inputs.Count == 0)
        {
            if (context.Output.JsonMode)
            {
                context.Output.WriteJson(new { parsed = 0, imported = 0, dryRun = false });
            }
            else
            {
                context.Output.WriteLine("No data rows found.", OutputStyle.Muted);
            }

            return CommandResult.Ok();
        }

        if (invocation.GetFlag("dry-run"))
        {
            if (context.Output.JsonMode)
            {
                context.Output.WriteJson(new { parsed = inputs.Count, imported = 0, dryRun = true });
            }
            else
            {
                context.Output.WriteSuccess($"Parsed {inputs.Count} row(s); nothing was written.");
            }

            return CommandResult.Ok();
        }

        var written = await _repository.UpsertManyAsync(inputs, cancellationToken).ConfigureAwait(false);
        if (context.Output.JsonMode)
        {
            context.Output.WriteJson(new { parsed = inputs.Count, imported = written, dryRun = false });
        }
        else
        {
            context.Output.WriteSuccess($"Imported {written} row(s).");
        }

        return CommandResult.Ok();
    }

    /// <summary>Minimal RFC 4180 field splitter: quotes, escaped quotes, commas.</summary>
    internal static List<string> SplitCsv(string line)
    {
        var fields = new List<string>();
        var current = new System.Text.StringBuilder();
        var inQuotes = false;

        for (var index = 0; index < line.Length; index++)
        {
            var character = line[index];

            if (inQuotes)
            {
                if (character == '"')
                {
                    if (index + 1 < line.Length && line[index + 1] == '"')
                    {
                        current.Append('"');
                        index++;
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    current.Append(character);
                }

                continue;
            }

            switch (character)
            {
                case '"':
                    inQuotes = true;
                    break;
                case ',':
                    fields.Add(current.ToString().Trim());
                    current.Clear();
                    break;
                default:
                    current.Append(character);
                    break;
            }
        }

        fields.Add(current.ToString().Trim());
        return fields;
    }
}
