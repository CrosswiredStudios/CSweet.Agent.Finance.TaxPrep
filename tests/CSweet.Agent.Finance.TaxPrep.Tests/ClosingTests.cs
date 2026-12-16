namespace CSweet.Agent.Finance.TaxPrep.Tests;

public partial class IntakeTests
{
    [Fact]
    public async Task CashBooksReopenAfterCapitalOrDebtChangesAndKeepDistributionsOutOfProfit()
    {
        await Enter("[business 2025 oak] interview", "entity partnership", "members 2", "states CA",
            "state CA nexus", "state CA activity llc", "state CA revenue 30000", "llctax calculate",
            "state CA paid 800", "receipts 30000", "returns 0", "cogs 0", "expenses 10000", "other 0",
            "depreciation 0", "guaranteed 0", "deductions 13=10000", "review owners",
            "partner alpha 12000 0 0", "partner beta 8000 0 0",
            "partner alpha capital 6000 0 12000 0 600", "partner beta capital 4000 0 8000 0 400",
            "partner alpha terms 60 60 60 0 0 0 0 0 0", "partner beta terms 40 40 40 0 0 0 0 0 0",
            "partner alpha closing f 0 active", "partner beta closing a 0 passive",
            "balance cash 10000 29000 20000 0 0 0 0", "records checked");
        var original = await Say("official forms");
        Assert.Contains("23=20000 K1=20000", original);
        Assert.Contains("|close=f:600:0:active,a:400:0:passive", original);
        Assert.Contains("whole dollars", await Say("balance cash 10000 29000.99 20000 0 0 0 0"));
        Assert.Equal(original, await Say("official forms"));
        Assert.Contains("zero guaranteed pay", await Say("partner alpha closing unknown 0 active"));
        Assert.Equal(original, await Say("official forms"));
        await Enter("partner alpha closing services 0 passive", "partner beta closing no-services 0 active");
        Assert.DoesNotContain("CA-LLC/1", await Say("official forms"));
        await Enter("records checked");
        Assert.Contains("|close=f:600:0:passive,a:400:0:active", await Say("official forms"));
        await Enter("partner alpha closing services 0 active", "partner beta closing no-services 0 passive", "records checked");
        Assert.Equal(original, await Say("official forms"));
        await Enter("partner alpha capital 6000 0 12000 0 1200");
        Assert.EndsWith("Next field · partner closing", await Say("interview"));
        await Enter("partner alpha closing f 0 active");
        Assert.Contains("out of balance", await Say("records checked"));
        await Enter("balance cash 10000 28400 20000 0 0 0 0", "records checked");
        Assert.Contains("Schedule K line 19a 1,600.00", await Say("official forms"));
        await Enter("partner beta terms 40 40 40 0 0 0 0 100 0");
        Assert.EndsWith("Next field · partner closing", await Say("interview"));
        await Enter("balance clear", "partner alpha closing clear", "partner beta closing clear", "records checked");
        Assert.DoesNotContain("CA-LLC/1", await Say("official forms"));
        Assert.Contains("2025 partnership", await Say("[personal 2025] balance cash 1 2 1 0 0 0 0"));
    }
}
