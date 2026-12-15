namespace CSweet.Agent.Finance.TaxPrep.Tests;

public partial class IntakeTests
{
    [Fact]
    public async Task Nonpassive2025TransfersLlcLossAndAnnualTaxWithoutUsingPassiveIncome()
    {
        await LossCase(120000, 2, 2);
        await LossCompany("cove");
        await Enter("deductions 13=49200 14=800", "state CA annualtax 800",
            "partner alpha se 0 18000", "partner beta se -8000 12000", "records checked");
        var business = await Say("official forms");
        var amount = business.Split('\n').Last(x => x.StartsWith("K1 1=")).Split(' ')[1].Split('=')[1];
        var earned = business.Split("|se=")[1].Split(',')[1].Split(':')[0];
        var annual = business.Split("|annual=")[1].Split(',')[1].Split('|', '\r', '\n')[0];
        var qualified = business.Split("|qbi=")[1].Split(',')[1].Split(':')[0];
        Assert.Equal(("-8000", "-8000", "320", "-8000"), (amount, earned, annual, qualified));

        const string key = "k1 cove spouse ";
        await Enter("[personal 2025] k1 west primary 1065 12000 0 0 0",
            "k1 west primary treatment nonpassive passive", "k1 west primary confirm",
            key + $"1065 {amount} 0 0 {earned}", key + "caannual " + annual);
        Assert.Contains("verified zero", await Say(key + "basis 10000 10000 0 0 passive"));
        Assert.Contains("sufficient federal", await Say(key + "basis 10000 7999 0 0 nonpassive separate"));
        Assert.Contains("nonpassive deduction 8,000.00", await Say(key + "basis 10000 10000 0 0 nonpassive"));
        Assert.Contains("Only continuing passive", await Say("passive prior k1 cove spouse 100 100"));
        await Enter(key + "confirm");
        var review = await Say("passive");
        Assert.Contains("13,000.00", review);
        await Enter(ConfirmPlan(review), "rental birch confirm", "rental loft confirm",
            $"qbi simplified 0 {qualified} 12000", "qbi confirm",
            "family 2 0", "family earned 112000", "family confirm", "resident CA standard 2",
            "state CA paid 1800", "records checked");
        var home = await Say("official forms");
        Assert.Contains("|basis=cove:spouse:8000:10000:10000:0:0:7680:0:2000:320:0:active,0|annual=320,0", home);
        Assert.Contains("federal=111000 sub=0 add=320 agi=111320", home);
        Assert.Contains("SE-spouse 2=-8000 3=-8000 4a=-8000 4c=-8000", home);
        Assert.Contains("29bi=8000", home);
        Assert.Contains("41=-9000", home);
        await TransferDraft("direct-loss25", home);
        await Enter(key + "basis clear");
        Assert.DoesNotContain("CA-E/", await Say("official forms"));
    }

    [Theory]
    [InlineData("direct-same25", "primary", 12000, -8000, 283)]
    [InlineData("direct-split25", "spouse", 12000, -8000, 848)]
    [InlineData("direct-cancel25", "primary", 8000, -8000, 0)]
    [InlineData("direct-small25", "primary", 8300, -8000, 0)]
    [InlineData("direct-zero25", "spouse", 12000, 0, 848)]
    public async Task Nonpassive2025NetsScheduleSeOnlyForTheSameEarner(
        string sample, string owner, int profit, int earnings, int half)
    {
        await LossCase(120000, 0, 2);
        var key = $"k1 cove {owner} ";
        await Enter($"k1 west primary 1065 {profit} 0 0 {profit}", "k1 west primary treatment nonpassive passive",
            "k1 west primary confirm", key + $"1065 -8000 0 0 {earnings}",
            key + "basis 8400 8600 100 500 nonpassive separate", key + "confirm");
        if (profit + (owner == "primary" ? earnings : 0) > 0) await Enter("sswages 120000");
        await Enter("qbi none", "resident CA standard 0", "state CA paid 1800", "records checked");
        var home = await Say("official forms");
        Assert.Contains($"|earn={earnings},{profit}", home);
        Assert.Contains($"federal={112000 + profit - half} sub=0 add=0", home);
        Assert.Contains($"SE-primary 2={profit + (owner == "primary" ? earnings : 0)} ", home);
        Assert.Equal(owner == "spouse" && earnings != 0, home.Contains("SE-spouse 2=-8000 "));
        await TransferDraft(sample, home);
    }

    [Fact]
    public async Task Nonpassive2025RejectsPartialSharesAndPreviousSuspensions()
    {
        await LossCase(120000, 0, 1);
        const string key = "k1 cove primary ";
        const string review = "basis 8100 8100 0 100 nonpassive";
        await Enter(key + "1065 -8000 0 0 -5000");
        Assert.Contains("For a continuing", await Say(key + review));
        await Enter(key + "1065 -8000 0 0 0", "passive prior k1 cove primary 200 200");
        Assert.Contains("no prior suspensions", await Say(key + review));
        await Enter("passive prior k1 cove primary 0 0", key + review, key + "confirm",
            "qbi none", "resident CA standard 0", "state CA paid 1800", "records checked");
        var home = await Say("official forms");
        Assert.Contains("|earn=0|basis=", home);
        Assert.DoesNotContain("SE-primary 2=", home);
        Assert.Contains("federal=112000 sub=0 add=0", home);
        await TransferDraft("direct-exempt25", home);
    }
}
