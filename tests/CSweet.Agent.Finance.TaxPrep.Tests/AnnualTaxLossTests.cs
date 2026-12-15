namespace CSweet.Agent.Finance.TaxPrep.Tests;

public partial class IntakeTests
{
    [Fact]
    public async Task AnnualLoss2025UsesLlcLossInterestsAndTransfersBothK1AmountsToFamily()
    {
        await LossCase(120000, 2, 2);
        await Enter("rental loft interest 5000", "rental loft confirm");
        var original = await LossCompany("elm");
        await Enter("deductions 13=49200 14=800", "state CA annualtax 800",
            "partner alpha se 0 18000", "partner beta se -8000 12000", "records checked");
        var company = await Say("official forms");
        Assert.Contains("|se=0:18000,-8000:12000", company);
        Assert.Contains("|annual=480,320", company); // 60/40 loss interests, 50/50 profits
        Assert.Contains("California ordinary income -11,520.00", company);
        await TransferDraft("expense-llc25", company);
        var amount = company.Split('\n').First(x => x.StartsWith("K1 1=")).Split(' ')[1].Split('=')[1];
        Assert.Equal(original, amount);
        var earnings = company.Split("|se=")[1].Split(':')[0];
        var share = company.Split("|annual=")[1].Split(',')[0];
        const string key = "k1 elm spouse ";
        await Enter("[personal 2025] k1 north primary 1065 3000 0 0 0",
            "k1 north primary treatment passive passive", "k1 north primary confirm",
            key + $"1065 {amount} 0 0 {earnings}", key + "basis 7000 2000 0 0 passive separate", key + "confirm");
        var old = ConfirmPlan(await Say("passive"));
        await Enter(old);
        var prompt = await Say(key + "caannual " + share);
        Assert.Contains("line 18c 480.00", prompt);
        Assert.Contains("current loss entering passive review 1,520.00", prompt);
        await TransferDraft("expense-question25", prompt);
        await Enter(key + "confirm");
        Assert.Contains("Review the current amounts", await Say(old));
        var review = await Say("passive");
        Assert.Contains("net Schedule CA addition 0.00", review);
        await Enter(ConfirmPlan(review), "rental birch confirm", "qbi none", "family 2 0",
            "family earned 120000", "family confirm", "resident CA standard 2", "state CA paid 1800", "records checked");
        var home = await Say("official forms");
        Assert.Contains("|basis=elm:spouse:12000:7000:2000:0:0:1520:10000:0:480:0,0|annual=480,0", home);
        Assert.Contains("federal=105000 sub=0 add=0 agi=105000", home);
        await TransferDraft("expense-family25", home);
        await Enter(key + "caannual 0");
        Assert.DoesNotContain("CA-E/", await Say("official forms"));
    }

    [Theory]
    [InlineData(-12000, -8000)]
    [InlineData(0, 0)]
    public async Task Partnership2025LossRequiresVerifiedSignedBox14ForEveryMember(int first, int second)
    {
        await LossCompany("cove");
        const string start = "partner alpha se ";
        foreach (var bad in new[] { "-9000 18000", "12000 18000", "-12000 -18000", "-12000.50 18000" })
            Assert.Contains("verified box 14", await Say(start + bad));
        await Enter(start + $"{first} 18000");
        Assert.Contains("box 14 for beta", await Say("questions"));
        Assert.DoesNotContain("CA-LLC/", await Say("official forms"));
        await Enter($"partner beta se {second} 11000");
        Assert.Contains("Reconcile box 14 code C", await Say("questions"));
        await Enter($"partner beta se {second} 12000", "records checked");
        var result = await Say("official forms");
        Assert.Contains($"|se={first}:18000,{second}:12000", result);
        Assert.Contains("23=-20000", result);
        await TransferDraft(first == 0 ? "loss-exempt25" : "loss-earned25", result);
        await Enter("partner beta se clear");
        Assert.DoesNotContain("CA-LLC/", await Say("official forms"));
    }

    [Theory]
    [InlineData("expense-full25", 5000, 6000, 5000, 4520, 0, 1000, 0, 480)]
    [InlineData("expense-excess25", 5000, 200, 200, 0, 4520, 0, 280, 200)]
    [InlineData("expense-zero25", 5000, 0, 0, 0, 4520, 0, 480, 0)]
    [InlineData("expense-turn25", 300, 500, 300, 0, 0, 200, 0, 480)]
    [InlineData("expense-profit25", 300, 0, 0, 0, 0, 0, 300, 180)]
    public async Task AnnualLoss2025ReconcilesBasisBeforePassiveRelease(string sample, int loss,
        int opening, int federal, int state, int held, int closing, int excess, int difference)
    {
        await LossCase(100000, 0, 2);
        const string key = "k1 north primary ";
        await Enter(key + $"1065 -{loss} 0 0 0", key + "caannual 480",
            key + $"basis {opening} {opening} 0 0 passive", key + "confirm",
            "k1 south spouse 1065 8000 0 0 0", "k1 south spouse treatment passive passive", "k1 south spouse confirm");
        if (federal > 0) await Enter(ConfirmPlan(await Say("passive")));
        await Enter("qbi none", "resident CA standard 0", "state CA paid 1800", "records checked");
        var result = await Say("official forms");
        Assert.Contains($"|basis=north:primary:{loss}:{opening}:{opening}:0:0:{state}:{held}:{closing}:480:{excess},0|annual=480,0", result);
        Assert.Contains($"federal={108000-federal} sub=0 add={difference} agi={108000-federal+difference}", result);
        Assert.Equal(federal > 0, result.Contains("|caLoss="));
        await TransferDraft(sample, result);
    }
}
