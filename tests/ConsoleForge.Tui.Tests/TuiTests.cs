using ConsoleForge.Contracts.Output;
using ConsoleForge.Tui;

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ConsoleForge.Tui.Tests;

[TestClass]
public sealed class TextWrapTests
{
    [TestMethod]
    public void Wrap_BreaksOnWordBoundary()
    {
        var lines = TextWrap.Wrap("the quick brown fox", 10);

        CollectionAssert.AreEqual(new[] { "the quick", "brown fox" }, lines.ToArray());
    }

    [TestMethod]
    public void Wrap_BreaksLongWord()
    {
        var lines = TextWrap.Wrap("abcdefghijkl", 5);

        CollectionAssert.AreEqual(new[] { "abcde", "fghij", "kl" }, lines.ToArray());
    }

    [TestMethod]
    public void Wrap_PreservesEmptyLines()
    {
        var lines = TextWrap.Wrap("a\n\nb", 10);

        CollectionAssert.AreEqual(new[] { "a", string.Empty, "b" }, lines.ToArray());
    }

    [TestMethod]
    public void Truncate_UsesEllipsisWhenItFits()
    {
        Assert.AreEqual("ab…", TextWrap.Truncate("abcdef", 3));
        Assert.AreEqual("abc", TextWrap.Truncate("abcdef", 3, "..."));
    }

    [TestMethod]
    public void Fit_PadsToExactWidth()
    {
        Assert.AreEqual("abc  ", TextWrap.Fit("abc", 5));
    }
}

[TestClass]
public sealed class ScreenBufferTests
{
    [TestMethod]
    public void Write_ClipsAtTheRightEdge()
    {
        var buffer = new ScreenBuffer(5, 2);

        buffer.Write(3, 0, "abcdef", Style.Default);

        Assert.AreEqual('a', buffer.Get(3, 0).Character);
        Assert.AreEqual('b', buffer.Get(4, 0).Character);
    }

    [TestMethod]
    public void Write_IgnoresOutOfBounds()
    {
        var buffer = new ScreenBuffer(2, 2);

        buffer.Write(-4, -4, "x", Style.Default);
        buffer.Write(10, 10, "x", Style.Default);

        Assert.AreEqual(' ', buffer.Get(0, 0).Character);
    }

    [TestMethod]
    public void Fill_ClipsToBuffer()
    {
        var buffer = new ScreenBuffer(4, 4);

        buffer.Fill(new Rect(-2, -2, 10, 10), '#', Style.Default);

        Assert.AreEqual('#', buffer.Get(0, 0).Character);
        Assert.AreEqual('#', buffer.Get(3, 3).Character);
    }

    [TestMethod]
    public void DrawBox_DrawsCornersAndTitle()
    {
        var buffer = new ScreenBuffer(20, 5);

        buffer.DrawBox(new Rect(0, 0, 20, 5), TuiGlyphs.Unicode, Style.Default, Style.Default, "Hi");

        Assert.AreEqual('┌', buffer.Get(0, 0).Character);
        Assert.AreEqual('┐', buffer.Get(19, 0).Character);
        Assert.AreEqual('└', buffer.Get(0, 4).Character);
        Assert.AreEqual('H', buffer.Get(3, 0).Character);
    }

    [TestMethod]
    public void Resize_ResetsContentAndSize()
    {
        var buffer = new ScreenBuffer(2, 2);
        buffer.Write(0, 0, "x", Style.Default);

        buffer.Resize(4, 3);

        Assert.AreEqual(4, buffer.Width);
        Assert.AreEqual(3, buffer.Height);
        Assert.AreEqual(' ', buffer.Get(0, 0).Character);
    }
}

[TestClass]
public sealed class InputLineTests
{
    [TestMethod]
    public void Insert_MovesCursor()
    {
        var line = new InputLine();

        line.Insert("abc");
        line.MoveLeft();
        line.Insert("X");

        Assert.AreEqual("abXc", line.Text);
        Assert.AreEqual(3, line.Cursor);
    }

    [TestMethod]
    public void Backspace_DeletesCharacterBeforeCursor()
    {
        var line = new InputLine();
        line.SetText("abc", cursor: 1);

        line.Backspace();

        Assert.AreEqual("bc", line.Text);
        Assert.AreEqual(0, line.Cursor);
    }

    [TestMethod]
    public void DeleteWordBefore_RemovesTrailingSpacesAndWord()
    {
        var line = new InputLine();
        line.SetText("customer list   ");

        line.DeleteWordBefore();

        Assert.AreEqual("customer ", line.Text);
    }

    [TestMethod]
    public void GetView_ScrollsToKeepCursorVisible()
    {
        var line = new InputLine();
        line.SetText("abcdefgh", cursor: 8);

        var (text, offset) = line.GetView(5);

        Assert.AreEqual("efgh", text);
        Assert.AreEqual(4, offset);
    }

    [TestMethod]
    public void SetText_ClampsCursor()
    {
        var line = new InputLine();
        line.SetText("abc", cursor: 99);

        Assert.AreEqual(3, line.Cursor);
    }
}

[TestClass]
public sealed class ScrollbackBufferTests
{
    [TestMethod]
    public void Add_SplitsLines()
    {
        var buffer = new ScrollbackBuffer();

        buffer.Add("one\ntwo", Style.Default);

        Assert.AreEqual(2, buffer.LogicalLineCount);
    }

    [TestMethod]
    public void Render_ShowsNewestLinesAtTheBottom()
    {
        var buffer = new ScrollbackBuffer();
        for (var index = 0; index < 10; index++)
        {
            buffer.Add(index.ToString(System.Globalization.CultureInfo.InvariantCulture), Style.Default);
        }

        var lines = buffer.Render(width: 10, height: 3);

        CollectionAssert.AreEqual(new[] { "7", "8", "9" }, lines.Select(line => line.Text).ToArray());
    }

    [TestMethod]
    public void ScrollBy_NegativeShowsOlderLines()
    {
        var buffer = new ScrollbackBuffer();
        for (var index = 0; index < 10; index++)
        {
            buffer.Add(index.ToString(System.Globalization.CultureInfo.InvariantCulture), Style.Default);
        }

        buffer.ScrollBy(-2);
        var lines = buffer.Render(width: 10, height: 3);

        CollectionAssert.AreEqual(new[] { "5", "6", "7" }, lines.Select(line => line.Text).ToArray());
        Assert.IsFalse(buffer.IsAtBottom);
    }

    [TestMethod]
    public void Render_WrapsToWidth()
    {
        var buffer = new ScrollbackBuffer();
        buffer.Add("abcdefghij", Style.Default);

        var lines = buffer.Render(width: 4, height: 5);

        Assert.AreEqual(3, lines.Count);
    }

    [TestMethod]
    public void Add_WhenScrolled_PreservesViewport()
    {
        var buffer = new ScrollbackBuffer();
        for (var index = 0; index < 6; index++)
        {
            buffer.Add(index.ToString(System.Globalization.CultureInfo.InvariantCulture), Style.Default);
        }

        buffer.ScrollBy(-2);
        buffer.Add("new", Style.Default);

        var lines = buffer.Render(width: 10, height: 3);
        CollectionAssert.AreEqual(new[] { "1", "2", "3" }, lines.Select(line => line.Text).ToArray());
    }

    [TestMethod]
    public void Clear_ResetsEverything()
    {
        var buffer = new ScrollbackBuffer();
        buffer.Add("a", Style.Default);

        buffer.Clear();

        Assert.AreEqual(0, buffer.LogicalLineCount);
        Assert.IsTrue(buffer.IsAtBottom);
    }
}

[TestClass]
public sealed class TableRendererTests
{
    [TestMethod]
    public void ComputeWidths_ShrinksToAvailableWidth()
    {
        var table = Table.Of(
            null,
            ["Name", "Description"],
            [new[] { new string('a', 60), new string('b', 60) }]);

        var widths = TableRenderer.ComputeWidths(table, 40);

        Assert.IsTrue(widths.Sum() + (3 * 2) + 1 <= 40);
    }

    [TestMethod]
    public void RenderPlain_ProducesAsciiTable()
    {
        var table = Table.Of("People", ["Name", "Role"], [new[] { "Ada", "Engineer" }]);

        var lines = TableRenderer.RenderPlain(table, 60);

        Assert.AreEqual("People", lines[0].Text);
        StringAssert.Contains(lines[1].Text, "+");
        StringAssert.Contains(string.Join('\n', lines.Select(line => line.Text)), "Engineer");
    }

    [TestMethod]
    public void Render_UsesTruncationForLongCells()
    {
        var table = Table.Of(null, ["Value"], [new[] { new string('x', 50) }]);

        var lines = TableRenderer.RenderPlain(table, 20);

        Assert.IsTrue(lines.All(line => line.Text.Length <= 20));
    }
}
