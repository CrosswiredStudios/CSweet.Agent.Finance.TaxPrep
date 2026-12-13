namespace CSweet.Agent.Finance.TaxPrep.Tests;

public partial class IntakeTests
{
    private async Task WageDraftCase(string filing = "single", decimal amount = 60000.49m)
    {
        await Enter("personal 2026");
        await Propose(Boxes(amount: amount), 'A');
        await Enter("confirm w2", "states PA", "filing " + filing, "interest 0", "other 0", "profit 0",
            "adjustments 0", "itemized 0", "extra 0", "credits 0", "review none");
    }

    [Fact]
    public async Task WageWorksheetReplaysOnlyConfirmedAmountsAfterRestart()
    {
        await WageDraftCase();
        await Propose(Boxes(amount: 2300.49m).Replace("6000", "500"), 'B');
        Assert.Contains("pending", await Say("1040 worksheet"));
        await Enter("confirm w2", "states PA");
        int count = Saved.Count();
        var turn = Guid.NewGuid();
        var response = await Say("[personal 2026] 1040 worksheet", turn);
        Assert.Equal(response, await Say("[personal 2026] 1040 worksheet", turn));
        Assert.Contains("W2-2026|single|2\n60000.49|6000.00\n2300.49|500.00\n", response.ReplaceLineEndings("\n"));
        Assert.Contains("1a 62,301.00 USD", response);
        Assert.Contains("16 5,299.00 USD", response);
        Assert.Contains("25a 6,500.00 USD", response);
        Assert.DoesNotContain("1842", response);
        Assert.DoesNotContain(new string('A', 64), response);
        Assert.Equal(count, Saved.Count());
        Assert.Empty(deliveries);
        Assert.Empty(documents);
        Assert.Equal(0, bankReads);
        Assert.Equal(0, downloads);
        isPrivate = false;
        Assert.DoesNotContain("W2-2026|", await Say("1040 worksheet"));
    }

    [Theory]
    [InlineData("interest 1")]
    [InlineData("paid 7000")]
    [InlineData("credits 1")]
    [InlineData("itemized 1")]
    [InlineData("review dependent")]
    [InlineData("filing separate")]
    [InlineData("states PA PR")]
    [InlineData("trade design receipts 2000")]
    [InlineData("rental cabin rent 1200")]
    [InlineData("clear w2s")]
    public async Task WageWorksheetReevaluatesEditsWithoutReusingAPriorDraft(string change)
    {
        await WageDraftCase("joint");
        Assert.Contains("W2-2026|joint|1", await Say("1040 worksheet"));
        await Enter(change);
        Assert.DoesNotContain("W2-2026|", await Say("1040 worksheet"));
    }

    [Theory]
    [InlineData(39999, false)]
    [InlineData(40000, true)]
    [InlineData(116099, true)]
    [InlineData(116100, false)]
    public async Task WageWorksheetRestrictsYearScopeAndTableRange(int wages, bool supported)
    {
        await WageDraftCase(amount: wages);
        Assert.Equal(supported, (await Say("1040 worksheet")).Contains("W2-2026|"));
        Assert.DoesNotContain("W2-2026|", await Say("[business 2026] 1040 worksheet"));
        Assert.DoesNotContain("W2-2026|", await Say("[personal 2025] 1040 worksheet"));
    }
}
