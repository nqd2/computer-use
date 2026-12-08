using ComputerUse.Core.Overlay;
using Xunit;

namespace WinComputerUse.Tests;

public sealed class ActionLabelFormatterTests
{
    [Fact]
    public void ThinkingLabelMatchesBrowserPlugin()
    {
        Assert.Equal("Thinking...", ActionLabelFormatter.ThinkingLabel);
    }

    [Theory]
    [InlineData("left", 1, "Save", "Click on \"Save\"")]
    [InlineData("left", 2, "README.md", "Double-click on \"README.md\"")]
    [InlineData("right", 1, "File", "Right-click on \"File\"")]
    [InlineData("left", 1, null, "Click")]
    [InlineData("left", 1, "   ", "Click")]
    [InlineData("left", 2, null, "Double-click")]
    [InlineData("right", 1, null, "Right-click")]
    [InlineData("middle", 1, null, "Middle-click")]
    public void FormatClickFormatsExpectedLabel(string button, int count, string? elementName, string expected)
    {
        Assert.Equal(expected, ActionLabelFormatter.FormatClick(button, count, elementName));
    }

    [Fact]
    public void FormatClickTruncatesLongElementNameWithEllipsis()
    {
        string result = ActionLabelFormatter.FormatClick("left", 1, "VoltAgent / awesome-design-md-really-long-repository-name");
        Assert.StartsWith("Click on \"VoltAgent", result);
        Assert.EndsWith("...", result);
        Assert.True(result.Length <= ActionLabelFormatter.MaxLength, $"Expected length <= {ActionLabelFormatter.MaxLength}, got {result.Length}: '{result}'");
    }

    [Theory]
    [InlineData("Settings", "Hover over \"Settings\"")]
    [InlineData(null, "Move cursor")]
    [InlineData("", "Move cursor")]
    public void FormatHoverFormatsExpectedLabel(string? elementName, string expected)
    {
        Assert.Equal(expected, ActionLabelFormatter.FormatHover(elementName));
    }

    [Fact]
    public void FormatTypeTextStripsNewlinesAndTruncates()
    {
        string simple = ActionLabelFormatter.FormatTypeText("hello\r\nworld");
        Assert.Equal("Type \"hello world\"", simple);

        string longText = ActionLabelFormatter.FormatTypeText("this is a very long piece of text that should definitely be truncated with ellipsis");
        Assert.StartsWith("Type \"", longText);
        Assert.EndsWith("...", longText);
        Assert.True(longText.Length <= ActionLabelFormatter.MaxLength, $"Expected length <= {ActionLabelFormatter.MaxLength}, got {longText.Length}: '{longText}'");
    }

    [Theory]
    [InlineData("Control_L+s", "Press Ctrl+S")]
    [InlineData("Return", "Press Enter")]
    public void FormatPressKeyNormalizesKeyNames(string chord, string expected)
    {
        Assert.Equal(expected, ActionLabelFormatter.FormatPressKey(chord));
    }

    [Theory]
    [InlineData(0, 120, "Scroll down")]
    [InlineData(0, -120, "Scroll up")]
    [InlineData(120, 0, "Scroll right")]
    [InlineData(-120, 0, "Scroll left")]
    public void FormatScrollReturnsDirection(int scrollX, int scrollY, string expected)
    {
        Assert.Equal(expected, ActionLabelFormatter.FormatScroll(scrollX, scrollY));
    }

    [Fact]
    public void FormatDragReturnsDrag()
    {
        Assert.Equal("Drag", ActionLabelFormatter.FormatDrag());
    }

    [Fact]
    public void FormatSetValueFormatsWithAndWithoutElementName()
    {
        string named = ActionLabelFormatter.FormatSetValue("Search", "query");
        Assert.StartsWith("Set \"Search\"", named);
        Assert.Contains("query", named);

        string unnamed = ActionLabelFormatter.FormatSetValue(null, "query");
        Assert.StartsWith("Set", unnamed);
    }

    [Theory]
    [InlineData("Toggle", "Dark mode", "Toggle \"Dark mode\"")]
    [InlineData("Expand", "Menu", "Expand \"Menu\"")]
    public void FormatSecondaryActionFormatsExpectedLabel(string action, string elementName, string expected)
    {
        Assert.Equal(expected, ActionLabelFormatter.FormatSecondaryAction(action, elementName));
    }
}
