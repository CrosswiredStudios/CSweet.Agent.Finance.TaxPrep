namespace CSweet.Agent.Finance.TaxPrep.Tests;

public partial class IntakeTests
{
    private async Task<(string Entity, string Addition)> AnnualTaxCase(string alias, int service)
    {
        var original = await ServicePartnership(alias, service);
        Assert.DoesNotContain("|annual=", original);
        Assert.Contains("line 14", await Say("state CA annualtax 800"));
        var costs = $"deductions 13={9000-service} 14=1000";
        await Enter(costs);
        string step = await Say("interview");
        Assert.Contains("state CA annualtax", step);
        if (alias == "north") await TransferDraft("annual-step25", step);
        Assert.Contains("line 14", await Say("state CA annualtax 801"));
        Assert.DoesNotContain("CA-LLC/", await Say("official forms"));
        await Enter("state CA annualtax 800", "records checked");
        var reply = await Say("official forms");
        Assert.Contains("|annual=480,320", reply);
        Assert.Contains("CA member alpha · addition 480.00 USD", reply);
        Assert.Contains("CA member beta · addition 320.00 USD", reply);
        Assert.Contains("22=10000 23=20000", reply);
        await TransferDraft($"annual-{alias}25", reply);
        await Enter(costs);
        Assert.DoesNotContain("CA-LLC/", await Say("official forms"));
        await Enter("state CA annualtax 0", "records checked");
        Assert.Contains("|annual=0", await Say("official forms"));
        await Enter("state CA annualtax 800", "records checked");
        Assert.Equal(reply, await Say("official forms"));
        return (reply, reply.Split("|annual=")[1].Split(',')[0]);
    }

    [Fact]
    public async Task CaliforniaAnnualTax2025TwoLlcAdjustmentsReachOnlyTheResidentReturn()
    {
        var north = await AnnualTaxCase("north", 3000);
        var south = await AnnualTaxCase("south", 2000);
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
            var fields = entity.Entity.Split('\n').First(l => l.StartsWith("K1 1=")).Trim().Split(' ').Skip(1)
                .Select(t => t.Split('=')).ToDictionary(t => t[0], t => t[1]);
            var earned = entity.Entity.Split("|se=")[1].Split(':')[0];
            var key = $"k1 {alias} {owner}";
            await Enter($"{key} 1065 {fields["1"]} 0 {fields["4c"]} {earned}", $"{key} treatment nonpassive passive");
            Assert.Contains("K-1 line 1", await Say(key + " caannual 801"));
            await Enter($"{key} caannual {entity.Addition}", key + " confirm services");
        }
        await Enter("sswages 120000", "spousewages 0", "qbi simplified 0 10940 11011", "qbi confirm",
            "family 2 0", "family earned 146951", "family confirm", "resident CA standard 2",
            "state CA paid 1800", "records checked");
        var home = await Say("official forms");
        Assert.Contains("|annual=480,480", home);
        Assert.Contains("federal=171951 sub=0 add=960 agi=172911", home);
        Assert.Contains("11b=171951", home);
        await TransferDraft("annual-household25", home);
        await Enter("k1 north primary caannual 0");
        Assert.DoesNotContain("CA-E/", await Say("official forms"));
        await Enter("k1 north primary confirm services", "qbi simplified 0 10940 11011", "qbi confirm",
            "family 2 0", "family earned 146951", "family confirm");
        Assert.Contains("resident CA", await Say("questions"));
        await Enter("resident CA standard 2", "records checked");
        var revised = await Say("official forms");
        Assert.Contains("|annual=0,480", revised);
        Assert.Contains("federal=171951 sub=0 add=480 agi=172431", revised);
    }
}
