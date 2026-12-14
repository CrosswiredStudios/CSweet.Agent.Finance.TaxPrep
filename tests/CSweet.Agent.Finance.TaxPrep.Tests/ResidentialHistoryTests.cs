namespace CSweet.Agent.Finance.TaxPrep.Tests;

public partial class IntakeTests
{
    [Theory]
    [InlineData("330000 1998 1 prior sl 323500", 6500)]
    [InlineData("330000 1997 7 prior sl 329500", 500)]
    [InlineData("330000 1994 11 prior sl 330000", 0)]
    [InlineData("100000 1998 1 prior table 98030", 1970)]
    [InlineData("100000 2024 1 prior table 3485", 3636)]
    [InlineData("100000 2024 1 prior sl 3485", 3636)]
    [InlineData("100000 2016 1 prior table 32573", 3637)]
    public async Task PriorAssetReplayRespectsMethodAndRemainingRecovery(string asset, int deduction)
    {
        await Enter("personal 2025", "rental bay improvements 0", $"rental bay building {asset}");
        var sheet = Case("personal-2025").GetProperty("activities").GetProperty("rental bay");
        Assert.Single(sheet.GetProperty("history").EnumerateArray());
        Assert.Equal(deduction, sheet.GetProperty("lines").GetProperty("depreciation").GetInt32());
        await Enter("rental bay depreciation 500");
        Assert.Empty(Case("personal-2025").GetProperty("activities").GetProperty("rental bay")
            .GetProperty("history").EnumerateArray());
    }

    [Fact]
    public async Task UnmatchedPriorHistoriesCannotOverwriteTheRetainedRegister()
    {
        await Enter("personal 2025", "rental bay building 330000 2024 1 prior sl 11500");
        string snapshot = Case("personal-2025").GetProperty("activities").GetRawText();
        foreach (string invalid in new[] { "330000 2024 1 prior sl 11501", "330000 2024 1 prior ads 11500",
            "330000 2024 1 prior sl 11500 asset 33000 2023 7 sl 1750", "330000 2024 1 prior sl 11500 asset 33000 2025 1 sl 0",
            "330000 2024 1 prior sl 11500 asset 0 2024 1 sl 0", "330000 2024 1 prior sl 11500 asset",
            "100000 1997 7 prior table 99847", "330000 2025 1 prior sl 0",
            "330000 2024 1 prior sl 11500" + string.Concat(Enumerable.Repeat(" asset 33000 2024 7 sl 550", 8)) })
        {
            Assert.Contains("prior sl AMOUNT", await Say($"rental bay building {invalid}"));
            Assert.Equal(snapshot, Case("personal-2025").GetProperty("activities").GetRawText());
        }
    }
}
