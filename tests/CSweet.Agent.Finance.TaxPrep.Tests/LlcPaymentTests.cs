namespace CSweet.Agent.Finance.TaxPrep.Tests;

public partial class IntakeTests
{
    [Fact]
    public async Task ThirtyTwoIndividualsKeepBothK1RostersAndLlcCreditsAcrossRestart()
    {
        await Enter("business 2025 studio", "interview", "entity partnership", "members 32", "states CA",
            "state CA nexus", "state CA activity llc", "state CA revenue 42000", "llctax calculate",
            "state CA llcpayments 600 0 0 200", "receipts 42000", "returns 0", "cogs 0", "expenses 10000",
            "other 0", "depreciation 0", "guaranteed 0", "deductions 13=10000", "review owners");
        var names = Enumerable.Range(0, 32).Select(i => $"owner{(char)('a'+i/26)}{(char)('a'+i%26)}").ToArray();
        foreach (var alias in names.Reverse()) await Enter($"partner {alias} 1000 0 0");
        await Enter("records checked");
        var result = await Say("official forms");
        Assert.Contains("CA-LLC/1 " + string.Join(',', names) + "|ftb=600:0:0:200", result);
        Assert.Equal(32, result.Split('\n').Count(x=>x.StartsWith("K1 1=1000")));
        Assert.Equal(result, await Say("[business 2025 studio] official forms"));
        await TransferDraft("roster-official25", result);
        await Enter("state CA llcpayments 600 0 0 199");
        Assert.DoesNotContain("CA-LLC/1", await Say("official forms"));
        await Enter("records checked");
        Assert.Contains("Form 568 balance of 1.00 USD", await Say("official forms"));
        Assert.Contains("llcpayments ANNUAL", await Say("[personal 2025] state CA llcpayments 100 0 0 0"));
        Assert.Contains("llcpayments ANNUAL", await Say("[business 2026 studio] state CA llcpayments 100 0 0 0"));
    }
}
