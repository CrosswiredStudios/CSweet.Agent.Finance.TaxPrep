using System.Text.RegularExpressions;

namespace CSweet.Agent.Finance.TaxPrep.Tests;

public partial class IntakeTests
{
    private static string ConfirmPlan(string preview)
    {
        string command = Regex.Match(preview, @"passive confirm [0-9a-f]{12}").Value;
        Assert.NotEmpty(command);
        return command;
    }

    [Fact]
    public async Task Photo2025CarriesSuspensionsByRentalAndRecipientThroughTwoPartnerships()
    {
        await LossCase(120000, 2, 2);
        await Enter("rental loft interest 15000", "k1 north primary 1065 12000 0 0 0",
            "k1 north primary treatment passive passive", "k1 north primary confirm",
            "k1 south spouse 1065 8000 0 0 0", "k1 south spouse treatment nonpassive passive", "k1 south spouse confirm",
            "passive prior rental birch 1000 1000", "passive prior rental loft 13000 13000");
        var old = ConfirmPlan(await Say("passive"));
        await Enter("passive prior k1 north primary 18000 17000");
        Assert.Contains("differ", await Say("questions"));
        Assert.DoesNotContain("CA-E/1", await Say("official forms"));
        Assert.Contains("differ", await Say(old));
        var delivery = Guid.NewGuid();
        await Say("passive prior k1 north primary 18000 18000", delivery);
        int writes = Saved.Count();
        await Say("passive prior k1 north primary 18000 18000", delivery);
        Assert.Equal(writes, Saved.Count());
        Assert.Contains("Review the current amounts", await Say(old));
        var preview = await Say("interview");
        Assert.Contains("rental loft · current 2,000.00 USD · prior 13,000.00", preview);
        Assert.Contains("allowed 4,750.00 USD · suspended 8,250.00", preview);
        Assert.Contains("allowed 12,000.00 USD · suspended 6,000.00", preview);
        await TransferDraft("prior-question25", preview);
        var command = ConfirmPlan(preview);
        await Enter(command, "rental birch confirm", "rental loft confirm", "qbi none",
            "resident CA standard 0", "state CA paid 1800", "records checked");
        var result = await Say("official forms");
        Assert.Contains("|pal|prior=birch:1000:1000,loft:13000:13000,north:primary:18000:18000,south:spouse:0:0", result);
        Assert.Contains("A21=-32000 A22=8250", result);
        Assert.Contains("B21=2000 B22=4750", result);
        Assert.Contains("PAg=12000 PAh=12000", result);
        Assert.Contains("24=2000 25=13000 26=-11000 32=8000 41=-3000", result);
        Assert.Contains("8=-3000 9=117000", result);
        await TransferDraft("prior-official25", result);
        Assert.Contains("prior balances", await Say("passive manual"));
        Assert.Equal(result, await Say("official forms"));
        await Enter("k1 north primary 1065 12000 0 0 0", "k1 north primary treatment nonpassive passive",
            "k1 north primary confirm");
        Assert.Contains("continuing passive partnerships", await Say("questions"));
        Assert.DoesNotContain("CA-E/1", await Say("official forms"));
        await Enter("passive prior k1 north primary 0 0");
        Assert.Contains("Review the current amounts", await Say(command));
    }

    [Theory]
    [InlineData(5000, "5,000.00", "0.00", "26=7000")]
    [InlineData(12000, "12,000.00", "0.00", "26=0")]
    [InlineData(40000, "37,000.00", "3,000.00", "26=-25000")]
    public async Task ProfitableRentalKeepsCurrentProfitSeparateFromPriorLoss(int prior, string allowed, string held, string net)
    {
        await LossCase(100000, 1, 0);
        await Enter("rental birch interest 5000", $"passive prior rental birch {prior} {prior}");
        var preview = await Say("passive");
        Assert.Contains($"allowed {allowed} USD · suspended {held} USD", preview);
        await Enter(ConfirmPlan(preview), "rental birch confirm", "qbi none",
            "resident CA standard 0", "state CA paid 1800", "records checked");
        var result = await Say("official forms");
        Assert.Contains("A21=12000 A22=", result);
        Assert.Contains(net, result);
        Assert.Contains("24=12000", result);
        if (prior == 5000) await TransferDraft("released-official25", result);
        await Enter("passive prior rental birch 0 0");
        Assert.DoesNotContain("CA-E/1", await Say("official forms"));
        Assert.DoesNotContain("passive confirm", await Say("passive"));
    }

    [Fact]
    public async Task RentalAllowanceStopsAtRentalLossEvenWhenPartnerLossRemains()
    {
        await LossCase(100000, 1, 1);
        await Enter("rental birch interest 25000", "k1 north primary 1065 12000 0 0 0",
            "k1 north primary treatment passive passive", "k1 north primary confirm",
            "passive prior k1 north primary 18000 18000");
        var preview = await Say("passive");
        Assert.Contains("Special allowance 8,000.00", preview);
        Assert.Contains("allowed 12,000.00 USD · suspended 6,000.00", preview);
        await Enter(ConfirmPlan(preview), "rental birch confirm", "qbi none", "resident CA standard 0",
            "state CA paid 1800", "records checked");
        var reply = await Say("official forms");
        Assert.Contains("26=-8000 32=0 41=-8000", reply);
        Assert.Contains("8=-8000 9=92000", reply);
        await Enter("rental birch interest 17000");
        Assert.DoesNotContain("CA-E/1", await Say("official forms"));
        Assert.Contains("Review the current amounts", await Say(ConfirmPlan(preview)));
    }

    [Fact]
    public async Task NewRentalRejectsEarlierSuspensionAndKeepsItUntilExplicitCorrection()
    {
        await LossCase(120000, 1, 0);
        await Enter("rental birch rented 120", "rental birch building 330000 2025 7",
            "passive prior rental birch 4000 4000");
        Assert.Contains("first rented in 2025", await Say("questions"));
        Assert.DoesNotContain("passive confirm", await Say("passive"));
        Assert.DoesNotContain("CA-E/1", await Say("official forms"));
        await Enter("passive prior rental birch 0 0");
        Assert.Contains("passive confirm", await Say("passive"));
        await Enter("personal 2026");
        Assert.DoesNotContain("4,000.00", await Say("questions"));
        Assert.DoesNotContain("passive confirm", await Say("passive prior rental birch 4000 4000"));
    }

    [Fact]
    public async Task PassivePartnerCannotUseRentalAllowanceOrAnotherRecipientsPriorLoss()
    {
        await LossCase(120000, 0, 1);
        await Enter("k1 north spouse 1065 12000 0 0 0", "k1 north spouse treatment passive passive", "k1 north spouse confirm");
        Assert.Contains("matching", await Say("passive prior k1 north primary 18000 18000"));
        Assert.Contains("whole-dollar", await Say("passive prior k1 north spouse 10.25 10.25"));
        await Enter("passive prior k1 north spouse 18000 18000");
        string preview = await Say("passive");
        Assert.Contains("Special allowance 0.00", preview);
        await Enter(ConfirmPlan(preview), "qbi none", "resident CA standard 0", "state CA paid 1800", "records checked");
        string forms = await Say("official forms");
        Assert.Contains("PAg=12000 PAh=12000", forms);
        Assert.Contains("32=0 41=0", forms);
        await TransferDraft("partner-prior-official25", forms);
    }

    [Theory]
    [InlineData(2000, 5000, "state-prior25")]
    [InlineData(5000, 2000, "federal-prior25")]
    [InlineData(0, 5000, "only-ca25")]
    [InlineData(5000, 0, "only-us25")]
    public async Task CaliforniaPrior2025SeparateCarryoversRequireReviewAndReleaseOnce(int federal, int ca, string sample)
    {
        await LossCase(100000, 1, 0);
        await Enter("rental birch interest 5000", $"passive prior rental birch {federal} {ca}");
        var preview = await Say("interview");
        Assert.Contains("Prior suspensions differ", preview);
        Assert.Contains(ca > federal ? "net Schedule CA subtraction" : "net Schedule CA addition", preview);
        var command = ConfirmPlan(preview);
        Assert.DoesNotContain("CA-E/1", await Say("official forms"));
        await Enter(command, "rental birch confirm", "qbi none", "resident CA standard 0", "state CA paid 1800", "records checked");
        var result = await Say("official forms");
        Assert.Contains($"|pal|caLoss=birch:{ca}:0|prior=birch:{federal}:{ca}", result);
        Assert.Contains($"federal={112000-federal} sub={Math.Max(0,ca-federal)} add={Math.Max(0,federal-ca)} agi={112000-ca}", result);
        await TransferDraft(sample, result);
        await Enter($"passive prior rental birch {federal} {ca+1}");
        Assert.Contains("Review the current amounts", await Say(command));
        Assert.DoesNotContain("CA-E/1", await Say("official forms"));
    }
}
