namespace CSweet.Agent.Finance.TaxPrep.Tests;

public partial class IntakeTests
{
    private async Task<string> LossCompany(string alias)
    {
        await Enter($"[business 2025 {alias}] interview", "entity partnership", "members 2", "states CA",
            "state CA nexus", "state CA activity llc", "state CA revenue 30000", "llctax calculate",
            "state CA paid 800", "receipts 30000", "returns 0", "cogs 0", "expenses 50000", "other 0",
            "depreciation 0", "guaranteed 0", "deductions 13=50000", "review owners",
            "partner alpha -12000 0 0", "partner beta -8000 0 0",
            "partner alpha capital 15000 0 -12000 0 0", "partner beta capital 10000 0 -8000 0 0",
            "partner alpha terms 50 60 60 0 0 0 0 0 0", "partner beta terms 50 40 40 0 0 0 0 0 0",
            "partner alpha closing none 0 passive", "partner beta closing none 0 active",
            "balance cash 25000 5000 -20000 0 0 0 0", "partner alpha statement ordinary 0 0");
        Assert.Contains("Statement A", await Say("questions"));
        await Enter("partner beta statement ordinary 0 0", "records checked");
        var company = await Say("official forms");
        Assert.Contains("CA-LLC/1 alpha,beta", company);
        Assert.Contains("save editable review PDFs", company);
        Assert.Contains("both sets of K-1s for 2 members", company);
        Assert.Contains("Print Statement A separately", company);
        Assert.Contains("Schedule B line 21 attachment", company);
        Assert.Contains("23=-20000", company);
        Assert.Contains("|qbi=-12000:0:0,-8000:0:0", company);
        if (alias == "south") await TransferDraft("negative-llc25", company);
        var amount = company.Split('\n').First(x => x.StartsWith("K1 1=")).Split(' ')[1].Split('=')[1];
        Assert.Equal("-12000", amount);
        return amount;
    }

    [Fact]
    public async Task Photo2025UsesActualLossK1FromLlcAndSeparatesBasisFromPassiveLimits()
    {
        await LossCase(120000, 2, 2);
        await Enter("rental loft interest 5000", "rental loft confirm");
        var amount = await LossCompany("south");
        await Enter("[personal 2025] k1 north primary 1065 3000 0 0 0",
            "k1 north primary treatment passive passive", "k1 north primary confirm");
        string prompt = await Say($"k1 south spouse 1065 {amount} 0 0 0");
        Assert.Contains("outside basis", prompt);
        await TransferDraft("basis-question25", prompt);
        string review = await Say("k1 south spouse basis 8000 8000 0 0 passive");
        Assert.Contains("basis suspended 4,000.00", review);
        Assert.Contains("closing outside basis 0.00", review);
        await Enter("k1 south spouse confirm", "passive prior k1 south spouse 1000 1000");
        var stale = ConfirmPlan(await Say("passive"));
        var id = Guid.NewGuid();
        await Say("k1 south spouse basis 7000 7000 0 0 passive", id);
        var count = Saved.Count();
        await Say("k1 south spouse basis 7000 7000 0 0 passive", id);
        Assert.Equal(count, Saved.Count());
        await Enter("k1 south spouse confirm");
        Assert.Contains("Review the current amounts", await Say(stale));
        var preview = await Say("interview");
        // 32k rental + 8k partner. 15k rental allowance, 15k gains.
        // Remaining 10k apportioned 17:8 => 6800 and 3200 suspended.
        Assert.Contains("allowed 25,200.00 USD · suspended 6,800.00", preview);
        Assert.Contains("allowed 4,800.00 USD · suspended 3,200.00", preview);
        await Enter(ConfirmPlan(preview), "rental birch confirm", "qbi none",
            "resident CA standard 0", "state CA paid 1800", "records checked");
        var reply = await Say("official forms");
        Assert.Contains("basis suspended 5,000.00", reply);
        Assert.Contains("Reconcile Schedule E. Direct rentals 2 · recipient K-1s 2", reply);
        Assert.DoesNotContain("Print Statement A separately", reply);
        Assert.Contains("|basis=0,south:spouse:12000:7000:7000:0:0", reply);
        Assert.Contains("PBg=4800 PBh=0", reply);
        Assert.Contains("26=-13200 32=-1800 41=-15000", reply);
        Assert.Contains("8=-15000 9=105000", reply);
        await TransferDraft("basis25", reply);
        await Enter("k1 south spouse basis 7000 6000 0 0 passive");
        Assert.Contains("basis differ", await Say("questions"));
        Assert.DoesNotContain("save editable review PDFs", await Say("official forms"));
        Assert.DoesNotContain("CA-E/1", await Say("official forms"));
        Assert.Contains("basis differ", await Say("k1 south spouse confirm"));

        // Reuse the actual member's loss from the LLC. $2k CA basis plus $1k
        // prior PAL enters the pool. $5k remains suspended in the ratio 17:3.
        await Enter("k1 south spouse basis 7000 2000 0 0 passive separate", "k1 south spouse confirm");
        Assert.Contains("Review the current amounts", await Say(ConfirmPlan(preview)));
        var separate = await Say("passive");
        Assert.Contains("California rental birch · allowed 27,750.00 USD · suspended 4,250.00", separate);
        Assert.Contains("California k1 south spouse · allowed 2,250.00 USD · suspended 750.00", separate);
        await Enter(ConfirmPlan(separate), "rental birch confirm", "qbi none",
            "resident CA standard 0", "state CA paid 1800", "records checked");
        var mixed = await Say("official forms");
        Assert.Contains("California k1 south spouse · prior 1,000.00 USD · allowed 2,250.00 USD · suspended 750.00", mixed);
        Assert.Contains("|caLoss=birch:27750:4250,south:spouse:2250:750|prior=", mixed);
        Assert.Contains("federal=105000 sub=0 add=0 agi=105000", mixed);
        await TransferDraft("split-mixed25", mixed);
    }

    [Theory]
    [InlineData(0, 2000, "split-state25")]
    [InlineData(3000, 0, "split-us25")]
    [InlineData(2000, 6000, "split-higher25")]
    [InlineData(8000, 7000, "split-closing25")]
    public async Task CaliforniaBasis2025SeparateOpeningLimitsAreReviewedBeforeEachPassiveRelease(int federal, int ca, string sample)
    {
        await LossCase(100000, 0, 2);
        const string key = "k1 north primary ";
        await Enter(key + "1065 -5000 0 0 0", "k1 south spouse 1065 8000 0 0 0",
            "k1 south spouse treatment passive passive", "k1 south spouse confirm");
        await Enter(key + $"basis {federal} {ca} 1000 1000 passive");
        Assert.Contains("basis differ", await Say(key + "confirm"));
        Assert.DoesNotContain("CA-E/1", await Say("official forms"));
        var proposal = await Say(key + $"basis {federal} {ca} 1000 1000 passive separate");
        Assert.Contains("California available outside basis", proposal);
        await Enter(key + "confirm");
        var review = ConfirmPlan(await Say("passive"));
        await Enter(review, "qbi none", "resident CA standard 0", "state CA paid 1800", "records checked");
        var reply = await Say("official forms");
        int us = Math.Min(5000, federal), state = Math.Min(5000, ca);
        Assert.Contains($"|pal|caLoss=north:primary:{state}:0|basis=north:primary:5000:{federal}:{ca}:1000:1000:{state}:{5000-state}:{ca-state},0", reply);
        Assert.Contains($"PAg={us} PAh=0", reply);
        Assert.Contains($"federal={108000-us} sub={Math.Max(0,state-us)} add={Math.Max(0,us-state)} agi={108000-state}", reply);
        await TransferDraft(sample, reply);
        await Enter(key + $"basis {federal} {ca+1} 1000 1000 passive separate", key + "confirm");
        Assert.Contains("Review the current amounts", await Say(review));
        Assert.DoesNotContain("CA-E/1", await Say("official forms"));
    }

    [Theory]
    [InlineData(0, 0, 0, 0)]
    [InlineData(2000, 2000, 1000, 3000)]
    [InlineData(6000, 2000, 1000, 5000)]
    public async Task PartnerLossConsumesBasisBeforePassiveIncome(int opening, int add, int draw, int allowed)
    {
        await LossCase(100000, 0, 2);
        await Enter("k1 north primary 1065 -5000 0 0 0",
            $"k1 north primary basis {opening} {opening} {add} {draw} passive", "k1 north primary confirm",
            "k1 south spouse 1065 8000 0 0 0", "k1 south spouse treatment passive passive", "k1 south spouse confirm");
        if (allowed > 0) await Enter(ConfirmPlan(await Say("passive")));
        await Enter("qbi none", "resident CA standard 0", "state CA paid 1800", "records checked");
        var result = await Say("official forms");
        Assert.Contains($"PAg={allowed} PAh=0", result);
        Assert.Contains($"32={8000-allowed} 41={8000-allowed}", result);
        Assert.Contains($"|basis=north:primary:5000:{opening}:{opening}:{add}:{draw},0", result);
        await TransferDraft($"basis-{allowed}-25", result);
    }

    [Fact]
    public async Task LossBasisBlocksGainManualOverrideAndUnreviewedReplacement()
    {
        await LossCase(100000, 0, 1);
        await Enter("k1 north primary 1065 -5000 0 0 0");
        const string prefix = "k1 north primary ";
        Assert.Contains("whole-dollar", await Say(prefix + "basis 5000 5000 0.5 0 passive"));
        await Enter(prefix + "basis 1000 1000 100 1200 passive");
        Assert.Contains("distribution gain", await Say(prefix + "confirm"));
        Assert.Contains("basis clear", await Say(prefix + "losses 5000 0"));
        await Enter(prefix + "basis 5000 1000 100 1200 passive separate");
        Assert.Contains("distribution gain", await Say(prefix + "confirm"));
        await Enter(prefix + "basis 1000 5000 100 1200 passive separate");
        Assert.Contains("distribution gain", await Say(prefix + "confirm"));
        await Enter(prefix + "basis 5000 5000 0 0 passive", prefix + "confirm");
        var plan = await Say("passive");
        Assert.Contains("allowed 0.00 USD · suspended 5,000.00", plan);
        await Enter(ConfirmPlan(plan), prefix + "1065 -6000 0 0 0");
        Assert.EndsWith("Next field · k1 north primary losses", await Say("interview"));
        Assert.DoesNotContain("CA-E/1", await Say("official forms"));
    }
}
