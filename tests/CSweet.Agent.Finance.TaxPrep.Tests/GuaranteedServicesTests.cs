namespace CSweet.Agent.Finance.TaxPrep.Tests;

public partial class IntakeTests
{
    private async Task<string> ServicePartnership(string alias, int payment)
    {
        await Enter($"business 2025 {alias}", "interview", "entity partnership", "members 2", "states CA",
            "state CA nexus", "state CA activity llc", "state CA revenue 30000", "llctax calculate",
            "state CA paid 800", "receipts 30000", "returns 0", "cogs 0", "expenses 10000", "other 0",
            "depreciation 0", $"guaranteed {payment}", $"deductions 13={10000-payment}", "review owners",
            $"partner alpha 12000 {payment}", "partner beta 8000 0 0", "records checked");
        Assert.DoesNotContain("CA-LLC/", await Say("official forms"));
        await Enter($"partner alpha 12000 0 {payment}", "records checked");
        Assert.DoesNotContain("CA-LLC/", await Say("official forms"));
        await Enter($"partner alpha 12000 {payment} 0", "records checked");
        Assert.Contains("nonfarm worksheet", await Say("official forms"));
        Assert.Contains("verified box 14", await Say("partner alpha se 12000 18000"));
        await Enter($"partner alpha se {12000+payment} 18000", "partner beta se 8000 12000",
            "partner alpha statement ordinary 0 0", "partner beta statement ordinary 0 0",
            "partner alpha capital 6000 1200 12000 0 3600", "partner beta capital 4000 800 8000 0 2400",
            "partner alpha terms 60 60 60 0 0 0 0 600 480", "partner beta terms 40 40 40 0 0 0 0 400 320",
            "partner beta closing no-services 80 passive");
        Assert.Contains("conflicts with box 4a", await Say("partner alpha closing no-services 120 active"));
        Assert.Contains("conflicts with box 4a", await Say("partner alpha closing a 120 active"));
        Assert.Contains("Did alpha perform services", await Say("questions"));
        await Enter("partner alpha closing f 120 active", $"balance cash 11000 26800 {20000+payment} 400 300 600 500");
        Assert.Contains("Book income", await Say("records checked"));
        await Enter("balance cash 11000 26800 20000 400 300 600 500", "records checked");
        var reply = await Say("official forms");
        Assert.Contains("CA-LLC/1 alpha,beta", reply);
        Assert.Contains("M-1 line 3 add-back", reply);
        Assert.Contains($"K1 1=12000 4c={payment} 4a={payment} 4b=0", reply);
        Assert.Contains($"|se={12000+payment}:18000,8000:12000|qbi=12000:0:0,8000:0:0", reply);
        Assert.Contains("Remove this member first", await Say($"partner alpha 12000 0 {payment}"));
        Assert.Equal(reply, await Say("official forms"));
        await TransferDraft($"service-{alias}25", reply);
        return reply;
    }

    [Fact]
    public async Task GuaranteedServices2025AChangedSplitReopensInvestmentReviewEvenWhenTotalsMatch()
    {
        await Photo2025(260000, 40000);
        await Enter("interview", "jobs 1", "properties 0", "k1s 2",
            "k1 north primary 1065 9000 0 3000 12000", "k1 north primary treatment nonpassive passive",
            "k1 north primary confirm", "k1 south spouse 1065 8000 0 0 8000",
            "k1 south spouse treatment nonpassive passive", "k1 south spouse confirm",
            "sswages 176100", "spousewages 0", "qbi none", "resident CA standard 0", "state CA paid 1800",
            "medicare 260000 4310 0 0", "payments 40000 0 540 0", "niit -17000 0 0 0 0", "records checked");
        Assert.DoesNotContain("CA-E/", await Say("official forms"));
        await Enter("k1 north primary confirm services");
        Assert.Contains("re-enter", await Say("questions"));
        Assert.EndsWith("Next field · niit", await Say("interview"));
        await Enter("niit -17000 0 0 0 0");
        Assert.EndsWith("Next field · qbi", await Say("interview"));
        await Enter("qbi none", "records checked");
        Assert.Contains("line 4b", await Say("official forms"));
        await Enter("niit -20000 0 0 0 0", "records checked");
        var forms = await Say("official forms");
        Assert.Contains("|earn=12000,8000|services=9000:3000,0", forms);
        Assert.Contains("4a=20000 4b=-20000 4c=0", forms);
        await Enter("k1 north primary 1065 10000 0 2000 12000",
            "k1 north primary treatment nonpassive passive", "k1 north primary confirm services");
        Assert.Contains("re-enter", await Say("questions"));
        Assert.DoesNotContain("CA-E/", await Say("official forms"));
        Assert.EndsWith("Next field · niit", await Say("interview"));
        await Enter("niit -20000 0 0 0 0");
        Assert.EndsWith("Next field · qbi", await Say("interview"));
        await Enter("qbi none", "records checked");
        Assert.Contains("|services=10000:2000,0", await Say("official forms"));
    }

    [Fact]
    public async Task GuaranteedServices2025TwoEntitiesFeedTheCorrectSpousesAndDoNotIncreaseCapital()
    {
        var north = await ServicePartnership("north", 3000);
        var south = await ServicePartnership("south", 2000);
        await Photo2025(120000, 16500);
        await Enter("interview", "jobs 1", "properties 2", "k1s 2");
        foreach (var name in new[] { "birch", "loft" })
        {
            await Property(name);
            await Enter($"rental {name} improvements 0", $"rental {name} costs 9=600 16=1200 17=200",
                $"rental {name} building 330000 2025 7", $"rental {name} rented 180", $"rental {name} confirm");
        }
        foreach (var (alias, owner, entity) in new[] { ("north","primary",north), ("south","spouse",south) })
        {
            var fields = entity.Split('\n').First(l => l.StartsWith("K1 1=")).Trim().Split(' ').Skip(1)
                .Select(t => t.Split('=')).ToDictionary(t => t[0], t => t[1]);
            var earned = entity.Split("|se=")[1].Split(':')[0];
            var key = $"k1 {alias} {owner}";
            await Enter($"{key} 1065 {fields["1"]} 0 {fields["4c"]} {earned}", $"{key} treatment nonpassive passive");
            var prompt = await Say("questions");
            Assert.Contains(key + " confirm services", prompt);
            if (alias == "south")
            {
                string step = await Say("interview");
                Assert.EndsWith("Next field · k1 south spouse confirm services", step.TrimEnd());
                await TransferDraft("service-step25", step);
            }
            await Enter(key + " confirm services");
        }
        await Enter("sswages 120000", "spousewages 0", "qbi simplified 0 10940 11011", "qbi confirm",
            "family 2 0", "family earned 146951", "family confirm", "resident CA standard 2",
            "state CA paid 1800", "records checked");
        string forms = await Say("official forms");
        Assert.Contains("|earn=15000,14000|services=12000:3000,12000:2000", forms);
        Assert.Contains("PAk=15000", forms);
        Assert.Contains("PBk=14000", forms);
        Assert.Contains("9=174000 10=2049 11a=171951", forms);
        Assert.Contains("13a=4390", forms);
        await TransferDraft("service-household25", forms);
        await Enter("k1 north primary 1065 12000 0 3000 12000", "k1 north primary treatment nonpassive passive");
        Assert.Contains("Check the final K-1", await Say("k1 north primary confirm services"));
        Assert.DoesNotContain("CA-E/", await Say("official forms"));
    }
}
