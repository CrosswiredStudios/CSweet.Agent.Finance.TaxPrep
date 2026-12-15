using System.Text.RegularExpressions;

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
        Assert.Contains("Box 20 code AJ · Check gross income 30,000.00 USD and deductions 10,000.00 USD", reply);
        Assert.Contains("Schedule K line 20c totals", reply);
        Assert.Contains("principal activity codes separately for Form 1065 and Form 568", reply);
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

    private async Task<string> AnnualTaxHousehold(bool linkedOcr = false, bool importMembers = false)
    {
        var north = await AnnualTaxCase("north", 3000);
        var south = await AnnualTaxCase("south", 2000);
        if (linkedOcr)
        {
            await TransferDraft("ocr-annual-north25", north.Entity);
            await TransferDraft("ocr-annual-south25", south.Entity);
        }
        // Keep manual entry as the scripted control. Replay the actual OCR
        // fixture for member corrections and allocations on Windows runs.
        bool scan = linkedOcr || importMembers &&
            !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(LinkedOcrVariable));
        await Photo2025(120000, 16500, scan);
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
            if (linkedOcr || importMembers)
            {
                var command = await PreviewMember(alias, owner, "alpha", linkedOcr);
                await Enter(command);
                var saved = PersonalShares.GetProperty(alias + " " + owner);
                Assert.Equal(decimal.Parse(fields["1"], System.Globalization.CultureInfo.InvariantCulture), saved.GetProperty("ordinary").GetDecimal());
                Assert.Equal(decimal.Parse(fields["4c"], System.Globalization.CultureInfo.InvariantCulture), saved.GetProperty("guaranteed").GetDecimal());
                Assert.Equal(decimal.Parse(earned, System.Globalization.CultureInfo.InvariantCulture), saved.GetProperty("earnings").GetDecimal());
                Assert.Equal(decimal.Parse(entity.Addition, System.Globalization.CultureInfo.InvariantCulture), saved.GetProperty("annualTaxShare").GetDecimal());
                Assert.False(saved.GetProperty("confirmed").GetBoolean());
                var confirmation = await Say($"{key} treatment nonpassive passive");
                Assert.EndsWith($"Next field · {key} confirm services linked", confirmation);
                if (linkedOcr) await TransferDraft($"linked-confirm-{alias}25", confirmation);
                await Enter(key + " confirm services");
            }
            else
            {
                await Enter($"{key} 1065 {fields["1"]} 0 {fields["4c"]} {earned}", $"{key} treatment nonpassive passive");
                Assert.Contains("K-1 line 1", await Say(key + " caannual 801"));
                await Enter($"{key} caannual {entity.Addition}", key + " confirm services");
            }
        }
        await Enter("sswages 120000", "spousewages 0");
        if (linkedOcr || importMembers)
        {
            var choice = await Say("interview");
            Assert.EndsWith("Next field · qbi linked", choice);
            var preview = await Say("qbi linked 0");
            Assert.Contains("Row 1 · north primary · Statement A 12,000.00 USD less Schedule SE line 13 1,060.00 USD = 10,940.00 USD", preview);
            Assert.Contains("Row 2 · south spouse · Statement A 12,000.00 USD less Schedule SE line 13 989.00 USD = 11,011.00 USD", preview);
            Assert.Contains("Proposed deduction 4,390.00 USD", preview);
            Assert.False(Case("personal-2025").GetProperty("qbi").GetProperty("confirmed").GetBoolean());
            Assert.DoesNotContain("CA-E/", await Say("official forms"));
            if (linkedOcr)
            {
                await TransferDraft("member-qbi25", choice);
                await TransferDraft("member-review25", preview);
            }
        }
        else await Enter("qbi simplified 0 10940 11011");
        await Enter("qbi confirm", "family 2 0", "family earned 146951", "family confirm", "resident CA standard 2",
            "state CA paid 1800", "records checked");
        var home = await Say("official forms");
        Assert.Contains("|annual=480,480", home);
        Assert.Contains("federal=171951 sub=0 add=960 agi=172911", home);
        Assert.Contains("11b=171951", home);
        return home;
    }

    [LinkedWindowsOcrFact]
    [Trait("Inference", "WindowsOCR")]
    public async Task WindowsOcr2025JointReturnUsesTwoRentalsAndBothLlcReplies()
    {
        var reply = await AnnualTaxHousehold(linkedOcr: true);
        Assert.Contains("CA-E/1 2 120000.00,16500.00,120000.00,1800.00", reply);
        Assert.Contains("north:primary,south:spouse", reply);
        Assert.Contains("37=2959.42", reply);
        Assert.Contains("due=4841", reply);
        Assert.Single(Case("personal-2025").GetProperty("confirmedW2").EnumerateArray());
        await TransferDraft("ocr-annual-household25", reply);
    }

    [Fact]
    public async Task CaliforniaAnnualTax2025TwoLlcAdjustmentsReachOnlyTheResidentReturn()
    {
        var home = await AnnualTaxHousehold();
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

    [Theory]
    [InlineData(320)]
    [InlineData(0)]
    public async Task CaliforniaAnnualTax2025PassiveIncomeReleasesOnlyStateLosses(int active)
    {
        await LossCase(120000, 2, 2);
        await Enter("k1 north primary 1065 12000 0 0 0", "k1 north primary treatment passive passive",
            "k1 north primary caannual 480", "k1 north primary confirm",
            "k1 south spouse 1065 8000 0 0 0", "k1 south spouse treatment nonpassive passive",
            $"k1 south spouse caannual {active}", "k1 south spouse confirm");
        var preview = await Say("interview");
        Assert.Contains("Modified income 128,000.00", preview);
        Assert.Contains("California rental birch · allowed 18,784.00 USD · suspended 13,216.00", preview);
        Assert.Contains("California rental loft · allowed 4,696.00 USD · suspended 3,304.00", preview);
        Assert.Contains($"additional allowed losses 480.00 USD · net Schedule CA addition {active}.00", preview);
        var command = Regex.Match(preview, "passive confirm [0-9a-f]{12}").Value;
        await Enter(command, "rental birch confirm", "rental loft confirm", "qbi none",
            "resident CA standard 0", "state CA paid 1800", "records checked");
        var result = await Say("official forms");
        Assert.Contains($"|pal|annual=480,{active}", result);
        Assert.Contains($"federal=117000 sub=0 add={active} agi={117000+active}", result);
        Assert.Contains("A21=-32000 A22=18400", result);
        Assert.Contains("B21=-8000 B22=4600", result);
        await TransferDraft(active == 0 ? "offset25" : "mixed25", result);
        await Enter("k1 north primary caannual 200", "k1 north primary confirm");
        Assert.Contains("Review the current amounts", await Say(command));
        Assert.DoesNotContain("CA-E/", await Say("official forms"));
        Assert.Contains("additional allowed losses 200.00", await Say("passive"));
    }

    [Fact]
    public async Task CaliforniaAnnualTax2025TwoBusinessesWithServiceIncomeAndRentalLosses()
    {
        await AnnualTaxHousehold();
        await Enter("rental birch interest 35000");
        var review = await Say("passive");
        Assert.Contains("Modified income 149,000.00", review);
        Assert.Contains("Special allowance 500.00", review);
        Assert.Contains("net Schedule CA addition 960.00", review);
        await Enter(Regex.Match(review, "passive confirm [0-9a-f]{12}").Value, "rental birch confirm",
            "qbi simplified 0 10940 11011", "qbi confirm", "family 2 0", "family earned 146951",
            "family confirm", "resident CA standard 2", "records checked");
        var home = await Say("official forms");
        Assert.Contains("federal=146451 sub=0 add=960 agi=147411", home);
        Assert.Contains("A21=-19500 A22=13000", home);
        Assert.Contains("|pal|build=7:330000,7:330000|earn=15000,14000|services=12000:3000,12000:2000|annual=480,480", home);
        await TransferDraft("combined25", home);
    }
}
