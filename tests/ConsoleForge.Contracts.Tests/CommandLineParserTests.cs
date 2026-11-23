using ConsoleForge.Contracts.Cli;
using ConsoleForge.Contracts.Commands;
using ConsoleForge.Contracts.Output;

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ConsoleForge.Contracts.Tests;

[TestClass]
public sealed class CommandLineParserTests
{
    private static readonly CommandOption Limit = new("limit", "n", "Maximum rows.", RequiresValue: true);
    private static readonly CommandOption Tag = new("tag", null, "Repeatable label.", RequiresValue: true, Repeatable: true);
    private static readonly CommandOption Verbose = new("verbose", "v", "Verbose output.");

    private static CommandLineParser BuildParser(out ICommand customerList)
    {
        customerList = new FakeCommand(new CommandDescriptor
        {
            Name = "customer list",
            Summary = "List customers.",
            Options = [Limit, Tag],
            Arguments = [new CommandArgument("search", Required: false)],
        });

        var deploy = new FakeCommand(new CommandDescriptor
        {
            Name = "deploy",
            Summary = "Deploy something.",
            Options = [Tag, new CommandOption("force", "f", "Force.")],
        });

        return new CommandLineParser([customerList, deploy], [Verbose]);
    }

    [TestMethod]
    public void Parse_ResolvesLongestMultiWordVerb()
    {
        var parser = BuildParser(out var customerList);

        var result = parser.Parse(["customer", "list", "--limit", "5", "ada"]);

        Assert.IsTrue(result.Success);
        Assert.IsNotNull(result.CommandLine);
        Assert.AreSame(customerList, result.CommandLine.Command);
        Assert.AreEqual("customer list", result.CommandLine.Verb);
        Assert.AreEqual("5", result.CommandLine.GetOption("limit"));
        CollectionAssert.AreEqual(new[] { "ada" }, result.CommandLine.Arguments.ToArray());
    }

    [TestMethod]
    public void Parse_AcceptsGlobalOptionsBeforeVerb()
    {
        var parser = BuildParser(out _);

        var result = parser.Parse(["--verbose", "deploy", "--force"]);

        Assert.IsTrue(result.Success);
        Assert.IsNotNull(result.CommandLine);
        Assert.AreEqual("deploy", result.CommandLine.Verb);
        Assert.IsTrue(result.CommandLine.GetFlag("verbose"));
        Assert.IsTrue(result.CommandLine.GetFlag("force"));
    }

    [TestMethod]
    public void Parse_AccumulatesRepeatableOptions()
    {
        var parser = BuildParser(out _);

        var result = parser.Parse(["deploy", "--tag", "one", "--tag", "two"]);

        Assert.IsTrue(result.Success);
        CollectionAssert.AreEqual(new[] { "one", "two" }, result.CommandLine!.GetOptionValues("tag").ToArray());
    }

    [TestMethod]
    public void Parse_LastValueWinsForNonRepeatableOption()
    {
        var parser = BuildParser(out _);

        var result = parser.Parse(["customer", "list", "--limit", "10", "--limit", "3"]);

        Assert.IsTrue(result.Success);
        Assert.AreEqual("3", result.CommandLine!.GetOption("limit"));
    }

    [TestMethod]
    public void Parse_SupportsInlineOptionValues()
    {
        var parser = BuildParser(out _);

        var result = parser.Parse(["customer", "list", "--limit=7"]);

        Assert.IsTrue(result.Success);
        Assert.AreEqual("7", result.CommandLine!.GetOption("limit"));
    }

    [TestMethod]
    public void Parse_ExplicitFalseDisablesAFlag()
    {
        var parser = BuildParser(out _);

        var result = parser.Parse(["deploy", "--force=false"]);

        Assert.IsTrue(result.Success);
        Assert.IsFalse(result.CommandLine!.GetFlag("force"));
    }

    [TestMethod]
    public void Parse_HelpFlagSetsHelpRequested()
    {
        var parser = BuildParser(out _);

        var result = parser.Parse(["customer", "list", "--help"]);

        Assert.IsTrue(result.Success);
        Assert.IsTrue(result.HelpRequested);
    }

    [TestMethod]
    public void Parse_UnknownCommandFails()
    {
        var parser = BuildParser(out _);

        var result = parser.Parse(["nonsense"]);

        Assert.IsFalse(result.Success);
        StringAssert.Contains(result.Error, "Unknown command");
    }

    [TestMethod]
    public void Parse_UnknownOptionFailsWithCommandContext()
    {
        var parser = BuildParser(out _);

        var result = parser.Parse(["customer", "list", "--nope"]);

        Assert.IsFalse(result.Success);
        StringAssert.Contains(result.Error, "customer list");
    }

    [TestMethod]
    public void Parse_EmptyArgumentsReturnsNoCommand()
    {
        var parser = BuildParser(out _);

        var result = parser.Parse([]);

        Assert.IsTrue(result.Success);
        Assert.IsNull(result.CommandLine);
    }

    private sealed class FakeCommand(CommandDescriptor descriptor) : ICommand
    {
        public CommandDescriptor Descriptor { get; } = descriptor;

        public Task<CommandResult> ExecuteAsync(
            CommandInvocation invocation,
            ICommandContext context,
            CancellationToken cancellationToken) =>
            Task.FromResult(CommandResult.Ok());
    }
}

[TestClass]
public sealed class TableTests
{
    [TestMethod]
    public void Of_BuildsColumnsWithRequestedAlignment()
    {
        var table = Table.Of(
            "Numbers",
            ["Name", "Count"],
            [new[] { "a", "1" }],
            [ColumnAlignment.Left, ColumnAlignment.Right]);

        Assert.AreEqual("Numbers", table.Title);
        Assert.AreEqual(2, table.Columns.Count);
        Assert.AreEqual(ColumnAlignment.Right, table.Columns[1].Alignment);
    }

    [TestMethod]
    public void Of_RejectsMismatchedAlignmentCount()
    {
        Assert.ThrowsExactly<ArgumentException>(() =>
            Table.Of(null, ["A", "B"], [], [ColumnAlignment.Left]));
    }
}

[TestClass]
public sealed class CommandResultTests
{
    [TestMethod]
    public void ExitCodesAreStable()
    {
        Assert.AreEqual(0, CommandResult.Ok().ExitCode);
        Assert.AreEqual(1, CommandResult.Fail("x").ExitCode);
        Assert.AreEqual(2, CommandResult.Usage("x").ExitCode);
        Assert.AreEqual(3, CommandResult.Unavailable("x").ExitCode);
        Assert.AreEqual(130, CommandResult.Cancelled().ExitCode);
    }
}
