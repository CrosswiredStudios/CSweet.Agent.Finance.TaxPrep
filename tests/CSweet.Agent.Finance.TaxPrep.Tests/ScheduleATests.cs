namespace CSweet.Agent.Finance.TaxPrep.Tests;

public partial class IntakeTests
{
    [Theory]
    [InlineData("ca-only25","0 0 6300 100 8000 1000",31500,15400)]
    [InlineData("both-itemized25","8000 16200 22000 1000 4000 2000",49500,32500)]
    [InlineData("federal-only25","0 30000 0 0 0 0",31800,11412)]
    [InlineData("fees25","0 0 0 0 11000 0 2000",31500,11800)]
    [InlineData("neither25","0 0 0 0 0 0",31500,11412)]
    public async Task ConfirmedPhotoComparesBothDeductionsAndReopensAfterCorrections(
        string sample, string entry, int federal, int california)
    {
        await Photo2025(60000, 6000);
        await Enter("interview","jobs 1","properties 0","k1s 0");
        var proposal = await Say("schedulea " + entry);
        Assert.Contains("Federal itemized", proposal);
        Assert.Contains("California itemized", proposal);
        Assert.DoesNotContain("CA-W2/", await Say("official forms"));
        if (sample == "ca-only25") await TransferDraft("itemized-question25", proposal);
        await Enter("schedulea confirm");
        Assert.Contains("compare COUNT", await Say("resident CA standard 0"));
        await Enter("eic none", "resident CA compare 0", "state CA paid 1800", "records checked");
        var packet = await Say("official forms");
        var row = "CA-A/1 " + entry.Replace(' ', ',') + (entry.Split(' ').Length == 6 ? ",0" : "");
        Assert.Contains(row, packet);
        if (sample == "fees25") Assert.Contains("California after floor 800.00", proposal);
        Assert.Contains($"12e={federal}", packet);
        Assert.Contains($"deduction={california}", packet);
        Assert.Equal(packet, await Say("[personal 2025] official forms"));
        await TransferDraft(sample, packet);
        Assert.Contains("contribution limits", await Say("schedulea 0 0 0 0 0 30001"));
        Assert.Equal(packet, await Say("official forms"));
        await Enter("other 1");
        Assert.Contains("Re-enter Schedule A", await Say("questions"));
        Assert.DoesNotContain("CA-W2/", await Say("official forms"));
        await Enter("other 0", "schedulea 0 0 0 0 0 10");
        Assert.DoesNotContain("CA-A/1", await Say("official forms"));
        await Enter("schedulea clear", "itemized 0", "eic none", "resident CA standard 0", "records checked");
        var cleared = await Say("official forms");
        Assert.Contains("CA-W2/1", cleared);
        Assert.DoesNotContain("CA-A/1", cleared);
        Assert.Contains("No active Schedule A", await Say("schedulea clear"));
        Assert.Equal(cleared, await Say("official forms"));
    }
}
