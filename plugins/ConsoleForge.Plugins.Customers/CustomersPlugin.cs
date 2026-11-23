using ConsoleForge.Contracts.Plugins;
using ConsoleForge.Data;
using ConsoleForge.Plugins.Customers.Commands;
using ConsoleForge.Plugins.Customers.Data;
using ConsoleForge.Plugins.Customers.Workers;

using Microsoft.Extensions.DependencyInjection;

namespace ConsoleForge.Plugins.Customers;

/// <summary>
/// Business plugin example. The repository is chosen once, at registration time:
/// SQL Server (stored procedures) by default, or the in-memory demo repository
/// when <c>ConsoleForge:Data:Provider</c> is <c>InMemory</c>.
/// </summary>
public sealed class CustomersPlugin : IPluginModule
{
    public PluginDescriptor Descriptor { get; } = new()
    {
        Id = "customers",
        Name = "ConsoleForge Customers",
        Description = "Customer CRUD over stored procedures, plus a sample CSV importer.",
        Version = new Version(0, 1, 0),
    };

    public void Register(IPluginRegistrationContext context)
    {
        context.Services.AddSingleton<SqlCustomerRepository>();
        context.Services.AddSingleton<InMemoryCustomerRepository>();
        context.Services.AddSingleton<ICustomerRepository>(provider =>
        {
            var options = provider.GetRequiredService<SqlServerOptions>();
            return options.IsInMemory
                ? provider.GetRequiredService<InMemoryCustomerRepository>()
                : provider.GetRequiredService<SqlCustomerRepository>();
        });

        context.AddCommand<CustomerListCommand>();
        context.AddCommand<CustomerGetCommand>();
        context.AddCommand<CustomerAddCommand>();
        context.AddCommand<CustomerUpdateCommand>();
        context.AddCommand<CustomerDeleteCommand>();
        context.AddCommand<CustomerImportCommand>();

        context.AddWorker<CustomerCacheWorker>();
    }
}
