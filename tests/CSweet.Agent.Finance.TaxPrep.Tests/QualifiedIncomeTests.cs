namespace CSweet.Agent.Finance.TaxPrep.Tests;

public partial class IntakeTests
{
    [Theory]
    [InlineData("single", 203050, true)]
    [InlineData("single", 203051, false)]
    [InlineData("joint", 416100, true)]
    [InlineData("joint", 416101, false)]
    public async Task SimplifiedQbiUsesInstalledThresholdBeforeDeduction(string status, int wages, bool eligible)
    {
        await Enter("personal 2025", "filing " + status, "states none", "wages " + wages, "interest 0",
            "other 0", "profit 0", "adjustments 0", "itemized 0", "extra 0", "credits 0", "payments 0 0 0 0",
            "review none", "k1 north primary 1065 10000 0 0 0", "k1 north primary treatment passive passive",
            "k1 north primary confirm");
        var count = Saved.Count();
        string result = await Say("qbi simplified 0 10000");
        if (!eligible)
        {
            Assert.Contains("8995-A", result);
            Assert.Equal(count, Saved.Count());
            return;
        }
        Assert.Contains("Proposed deduction 2,000.00 USD", result);
        await Enter("qbi confirm", "records checked");
        Assert.Contains("13a=2000", await Say("form drafts"));
        await Enter("interest 1");
        Assert.Contains("qbi", await Say("questions"));
        Assert.Contains("8995-A", await Say("qbi confirm"));
        Assert.DoesNotContain("CSWEET-2025", await Say("form drafts"));
    }

    [Fact]
    public async Task SimplifiedQbiRequiresReviewedSourcesAndLimitsLossesWithoutDoubleCounting()
    {
        await Enter("personal 2025", "filing joint", "states none", "wages 24000", "interest 0", "other 0",
            "profit 0", "adjustments 0", "itemized 0", "extra 0", "credits 0", "payments 0 0 0 0",
            "review none", "k1 north primary 1065 10000 0 0 0", "k1 north primary treatment passive passive");
        Assert.Contains("Review all income", await Say("qbi simplified 0 10000"));
        await Enter("k1 north primary confirm", "qbi simplified 0 10000", "qbi confirm", "records checked");
        Assert.Contains("11=2500 12=0 13=2500 14=500 15=500", await Say("form drafts"));
        await Enter("qbi simplified 12000 10000", "qbi confirm", "records checked");
        var loss = await Say("form drafts");
        Assert.Contains("2=10000 3=12000 4=0 5=0", loss);
        Assert.Contains("15=0 16=2000 17=0", loss);
        Assert.Contains("13a=0 13b=0 14=31500 15=2500", loss);
        await Enter("extra 400");
        Assert.Contains("Review all income", await Say("qbi simplified 0 10000"));
        await Enter("qbi external", "records checked");
        var manual = await Say("form drafts");
        Assert.DoesNotContain("8995 B1", manual);
        Assert.Contains("14=31900 15=2100", manual);
        Assert.Contains("2025 personal", await Say("[personal 2026] qbi simplified 0 10000"));
        Assert.Contains("2025 personal", await Say("[business 2025 north] qbi simplified 0 10000"));
    }
}
