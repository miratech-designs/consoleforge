using System.Data;

using ConsoleForge.Data;

using Microsoft.Data.SqlClient;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ConsoleForge.Data.Tests;

[TestClass]
public sealed class SqlBatchSplitterTests
{
    [TestMethod]
    public void Split_SeparatesOnGo()
    {
        var batches = SqlBatchSplitter.Split("SELECT 1\nGO\nSELECT 2\nGO\n");

        Assert.HasCount(2, batches);
        StringAssert.Contains(batches[0], "SELECT 1");
        StringAssert.Contains(batches[1], "SELECT 2");
    }

    [TestMethod]
    public void Split_AcceptsLowercaseAndTrailingSemicolon()
    {
        var batches = SqlBatchSplitter.Split("SELECT 1\ngo;\nSELECT 2");

        Assert.HasCount(2, batches);
    }

    [TestMethod]
    public void Split_IgnoresEmptyBatches()
    {
        var batches = SqlBatchSplitter.Split("GO\nGO\nSELECT 1\nGO");

        Assert.HasCount(1, batches);
        Assert.AreEqual("SELECT 1", batches[0]);
    }
}

[TestClass]
public sealed class SqlIdentifierTests
{
    [TestMethod]
    public void ValidateProcedureName_AcceptsSchemaQualifiedName()
    {
        Assert.AreEqual("dbo.usp_Customer_List", SqlIdentifier.ValidateProcedureName("dbo.usp_Customer_List"));
    }

    [TestMethod]
    [DataRow("dbo.usp_Customer_List; DROP TABLE dbo.Customers")]
    [DataRow("dbo.usp Customer")]
    [DataRow("")]
    [DataRow("dbo..customers")]
    public void ValidateProcedureName_RejectsUnsafeText(string name)
    {
        Assert.ThrowsExactly<ArgumentException>(() => SqlIdentifier.ValidateProcedureName(name));
    }

    [TestMethod]
    public void ValidateParameterName_AddsAtSign()
    {
        Assert.AreEqual("@Id", SqlIdentifier.ValidateParameterName("Id"));
        Assert.AreEqual("@Id", SqlIdentifier.ValidateParameterName("@Id"));
    }

    [TestMethod]
    public void Quote_EscapesClosingBrackets()
    {
        Assert.AreEqual("[a]]b]", SqlIdentifier.Quote("a]b"));
    }

    [TestMethod]
    public void QuoteQualified_QuotesEachSegment()
    {
        Assert.AreEqual("[dbo].[Customers]", SqlIdentifier.QuoteQualified("dbo.Customers"));
    }

    [TestMethod]
    public void ValidateDatabaseName_RejectsStatementTerminator()
    {
        Assert.ThrowsExactly<ArgumentException>(() => SqlIdentifier.ValidateDatabaseName("ConsoleForge;DROP DATABASE master"));
    }
}

[TestClass]
public sealed class StoredProcedureCallTests
{
    [TestMethod]
    public void With_DuplicateParameter_ThrowsOnValidate()
    {
        var call = StoredProcedureCall
            .To("dbo.usp_Test")
            .With(SqlParameterSpec.Int("@Id", 1), SqlParameterSpec.Int("@Id", 2));

        Assert.ThrowsExactly<InvalidOperationException>(call.Validate);
    }

    [TestMethod]
    public void With_OutputParameter_IgnoresSuppliedValue()
    {
        // The constructor normalizes output parameters, so Validate never sees
        // a stray input value for an output parameter.
        var call = StoredProcedureCall
            .To("dbo.usp_Test")
            .With(new SqlParameterSpec("Id", SqlDbType.Int, 5, ParameterDirection.Output));

        call.Validate();
        Assert.IsNull(call.Parameters[0].Value);
    }

    [TestMethod]
    public void WithReturnValue_SetsFlag()
    {
        var call = StoredProcedureCall.To("dbo.usp_Test").WithReturnValue();

        Assert.IsTrue(call.WantReturnValue);
    }

    [TestMethod]
    public void WithTimeout_RejectsNonPositiveValue()
    {
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() =>
            StoredProcedureCall.To("dbo.usp_Test").WithTimeout(0));
    }
}

[TestClass]
public sealed class SqlParameterSpecTests
{
    [TestMethod]
    public void Text_SetsSizeAndValue()
    {
        var parameter = SqlParameterSpec.Text("@Name", "Ada", 200);

        Assert.AreEqual(SqlDbType.NVarChar, parameter.Type);
        Assert.AreEqual(200, parameter.Size);
        Assert.AreEqual("Ada", parameter.Value);
    }

    [TestMethod]
    public void DateTimeUtc_ConvertsToUtcDateTime()
    {
        var offset = new DateTimeOffset(2026, 1, 2, 15, 0, 0, TimeSpan.FromHours(2));
        var parameter = SqlParameterSpec.DateTimeUtc("@At", offset);

        var value = Assert.IsInstanceOfType<DateTime>(parameter.Value);
        Assert.AreEqual(DateTimeKind.Utc, value.Kind);
        Assert.AreEqual(offset.UtcDateTime, value);
    }

    [TestMethod]
    public void Text_NullStaysNull()
    {
        Assert.IsNull(SqlParameterSpec.Text("@Company", null, 200).Value);
    }
}

[TestClass]
public sealed class SqlServerOptionsTests
{
    [TestMethod]
    public void EnsureConfigured_ThrowsFriendlyUnavailableError()
    {
        var options = new SqlServerOptions();

        var exception = Assert.ThrowsExactly<DatabaseUnavailableException>(options.EnsureConfigured);
        StringAssert.Contains(exception.Message, "ConnectionStrings:ConsoleForge");
    }

    [TestMethod]
    public void Provider_IsCaseInsensitive()
    {
        Assert.IsTrue(new SqlServerOptions { Provider = "inmemory" }.IsInMemory);
        Assert.IsFalse(new SqlServerOptions { Provider = "SqlServer" }.IsInMemory);
    }
}
