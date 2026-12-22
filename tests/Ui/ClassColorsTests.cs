using Xunit;
using STS2_DamageCharts.Ui;

public class ClassColorsTests
{
    [Theory]
    [InlineData("CHARACTER.IRONCLAD", "#ec6a5e")]
    [InlineData("CHARACTER.SILENT", "#6fbf68")]
    [InlineData("DEFECT", "#5fb0e8")]
    [InlineData("CHARACTER.REGENT", "#e8a944")]
    [InlineData("CHARACTER.NECROBINDER", "#c49ae6")]
    [InlineData("CHARACTER.FOOL", null)]
    [InlineData(null, null)]
    public void WebsiteClassColours(string? id, string? want) => Assert.Equal(want, ClassColors.Hex(id));
}
