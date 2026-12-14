namespace CSweet.Agent.Finance.TaxPrep.Tests;

public partial class IntakeTests
{
    [Fact]
    public async Task TwoNewRentalsAndTwoMemberReturnsFlowToSeparateSpouseSchedules()
    {
        await Photo2025(120000, 16500);
        await Enter("interview", "jobs 1", "properties 2", "k1s 2");
        await CheckMemberSchedules("earnings-official25", 120000);
    }

    [Theory]
    [InlineData(176100, "9=0 10=0 11=268 12=268 13=134")]
    [InlineData(176000, "9=100 10=12 11=268 12=280 13=140")]
    public async Task MemberEarningsRespectRemainingSocialSecurityWageBase(int wage, string calculation)
    {
        await Photo2025(wage, 25000);
        await Enter("interview", "jobs 1", "properties 0", "k1s 1", "k1 north primary 1065 10000 0 0 10000",
            "k1 north primary treatment nonpassive passive", "k1 north primary confirm", $"sswages {wage}",
            "qbi none", "resident CA standard 0", "state CA paid 1800", "records checked");
        var forms = await Say("official forms");
        Assert.Contains("CA-ROWS/1 |north:primary|0|earn=10000", forms);
        Assert.Contains(calculation, forms);
        Assert.DoesNotContain("SE-spouse", forms);
        if (wage == 176100) await TransferDraft("cap-official25", forms);
    }

    private async Task CheckMemberSchedules(string sample, int wages)
    {
        foreach (var (name, basis, month, days) in new[] { ("birch",330000,7,180), ("loft",132000,10,80) })
        {
            if (name == "birch" && wages == 120000)
            {
                await Enter("rental birch rent 24000", "rental birch rented 310", "rental birch personal 0",
                    "rental birch repairs 1000", "rental birch interest 3000", "rental birch expenses 2000", "rental birch improvements 0");
                string step = await Say("interview");
                Assert.EndsWith("Next field · rental birch depreciation", step);
                await TransferDraft("building-question25", step);
                Assert.Contains("whole-dollar", await Say("rental birch building 330000.12 2025 7"));
            }
            else await Property(name);
            await Enter($"rental {name} improvements 0", $"rental {name} costs 9=600 16=1200 17=200",
                $"rental {name} building {basis} 2025 {month}");
            Assert.EndsWith($"Next field · rental {name} rented", await Say("interview"));
            Assert.Contains("rental days", await Say($"rental {name} confirm"));
            await Enter($"rental {name} rented {days}", $"rental {name} confirm");
        }
        foreach (var (alias, person, share) in new[] { ("north","primary",12000), ("south","spouse",8000) })
        {
            if (wages == 120000)
                await Enter($"[business 2025 {alias}] interview", "entity partnership", "members 2", "states CA",
                    "state CA nexus", "state CA activity llc", "state CA revenue 30000", "llctax calculate",
                    "state CA paid 800", "receipts 30000", "returns 0", "cogs 0", "expenses 10000", "other 0",
                    "depreciation 0", "guaranteed 0", "deductions 13=10000", "review owners",
                    $"partner alpha {share} 0 0", $"partner beta {20000-share} 0 0");
            await Enter($"[business 2025 {alias}] partner alpha se {share} {share*3/2}");
            var question = await Say("interview");
            Assert.EndsWith("Next field · partner se", question);
            if (alias == "north" && wages == 120000) await TransferDraft("se-question25", question);
            await Enter($"partner beta se {20000-share} 20000");
            Assert.Contains("Reconcile box 14", await Say("questions"));
            Assert.DoesNotContain("CA-LLC/1", await Say("official forms"));
            await Enter($"partner beta se {20000-share} {30000-share*3/2}", "records checked");
            var entity = await Say("official forms");
            Assert.Contains("CA-LLC/1 alpha,beta|se=", entity);
            if (alias == "north" && wages == 120000) await TransferDraft("se-north-official25", entity);
            var amount = entity.Split('\n').First(x => x.StartsWith("K1 1=")).Split(' ')[1].Split('=')[1];
            var net = entity.Split('\n').Single(x => x.StartsWith("CA-LLC/1")).Split("|se=")[1].Split(':')[0];
            await Enter($"[personal 2025] k1 {alias} {person} 1065 {amount} 0 0 {net}",
                $"k1 {alias} {person} treatment nonpassive passive", $"k1 {alias} {person} confirm");
        }
        await Enter($"sswages {wages}", "spousewages 0", "qbi simplified 0 11152 7435", "qbi confirm",
            "family 2 0", $"family earned {wages+18587}", "family confirm", "resident CA standard 2",
            "state CA paid 1800", "records checked");
        string forms = await Say("official forms");
        await TransferDraft(sample, forms);
        Assert.Contains("CA-ROWS/1 birch,loft|north:primary,south:spouse|2|build=7:330000,10:132000|earn=12000,8000", forms);
        Assert.Contains("A18=5500", forms);
        Assert.Contains("B18=1000", forms);
        Assert.Contains("12=1695 13=848", forms);
        Assert.Contains("12=1130 13=565", forms);
        Assert.Contains("15=1413 26=1413", forms);
        Assert.Contains($"9={wages+49500} 10=1413 11a={wages+48087} 11b={wages+48087}", forms);
        await Enter("rental birch building 330000 2025 8");
        Assert.DoesNotContain("CA-ROWS/1", await Say("official forms"));
    }
}
