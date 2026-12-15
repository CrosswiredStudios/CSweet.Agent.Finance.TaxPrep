namespace CSweet.Agent.Finance.TaxPrep.Tests;

public partial class IntakeTests
{
    [Fact]
    public async Task Surtax2025JointOverwithholdingIsCreditedOnce()
    {
        await Photo2025(210000, 30000);
        await Enter("interview", "jobs 1", "properties 0", "k1s 0", "resident CA standard 0", "state CA paid 1800");
        Assert.EndsWith("Next field · medicare", await Say("interview"));
        Assert.DoesNotContain("CA-W2/", await Say("official forms"));
        await Enter("medicare 210000 3135 0 0");
        Assert.Contains("90.00 USD", await Say("interview"));
        await Enter("payments 30000 0 180 0", "records checked");
        Assert.DoesNotContain("CA-W2/", await Say("official forms"));
        await Enter("payments 30000 0 90 0", "records checked");
        var forms = await Say("official forms");
        Assert.Contains("CA-W2/1", forms);
        Assert.Contains("25c=90 25d=30090", forms);
        await TransferDraft("withheld-official25", forms);
        await Enter("medicare 210000 3135 5000 0", "records checked");
        Assert.DoesNotContain("CA-W2/", await Say("official forms"));
        await Enter("medicare clear");
        Assert.EndsWith("Next field · medicare", await Say("interview"));
    }

    [Fact]
    public async Task Surtax2025UsesActualMedicareWagesAndRequiresZeroInvestmentReview()
    {
        await Photo2025(251000, 40000);
        await Enter("resident CA standard 0", "state CA paid 1800", "medicare 255000 4192.50 0 0",
            "payments 40000 0 495 0", "records checked");
        Assert.DoesNotContain("CA-W2/", await Say("official forms"));
        await Enter("niit 0 0 0 0 0", "records checked");
        var reply = await Say("official forms");
        Assert.Contains("CA-W2/", reply);
        Assert.Contains("8959 1=255000", reply);
        Assert.Contains("15=1000 16=0 17=0", reply);
        Assert.Contains("S2 4=0 11=45 12=0 21=45", reply);
        await TransferDraft("zero-investment25", reply);
    }

    [Theory]
    [InlineData(400001, "7600.02", "1800.01", 1000, 50, 4350, "reduced")]
    [InlineData(488000, "9668", "2592", 88000, 4400, 0, "phased")]
    public async Task Surtax2025ChildCreditFollowsAnnualSteps(int wages, string box6, string withheld,
        int excess, int reduction, int credit, string sample)
    {
        await Photo2025(wages, 90000);
        await Enter("family 2 0", $"family earned {wages}", "family confirm", "resident CA standard 2",
            "state CA paid 1800", $"medicare {wages} {box6} 0 0", $"payments 90000 0 {withheld} 0",
            "niit 0 0 0 0 0", "records checked");
        var reply = await Say("official forms");
        Assert.Contains("CA-W2/", reply);
        Assert.Contains($"10={excess} 11={reduction} 12={credit}", reply);
        Assert.Contains($"19={credit} 21={credit}", reply);
        await TransferDraft(sample + "-credit25", reply);
    }

    [Fact]
    public async Task Surtax2025TwoRentalsAndTwoMembersRequireBothReviews()
    {
        await Photo2025(260000, 40000);
        await Enter("interview", "jobs 1", "properties 2", "k1s 2");
        foreach (var name in new[] { "birch", "loft" })
        {
            await Property(name);
            await Enter($"rental {name} improvements 0", $"rental {name} costs 9=600 16=1200 17=200",
                $"rental {name} building 330000 2025 7", $"rental {name} rented 180", $"rental {name} confirm");
        }
        foreach (var (alias, person, share) in new[] { ("north","primary",12000), ("south","spouse",8000) })
            await Enter($"k1 {alias} {person} 1065 {share} 0 0 {share}",
                $"k1 {alias} {person} treatment nonpassive passive", $"k1 {alias} {person} confirm");
        await Enter("sswages 176100", "spousewages 0", "qbi none", "family 2 0", "family earned 279274",
            "family confirm", "resident CA standard 2", "state CA paid 1800", "medicare 260000 4310 0 0",
            "payments 40000 0 540 0");
        Assert.EndsWith("Next field · niit", await Say("interview"));
        Assert.DoesNotContain("CA-E/", await Say("official forms"));
        await Enter("niit 0 0 0 0 0", "records checked");
        Assert.Contains("line 4b", await Say("official forms"));
        await Enter("niit -20000 0 0 0 0", "records checked");
        var forms = await Say("official forms");
        Assert.Contains("CA-E/1", forms);
        Assert.Contains("Review Form 8959 for Additional Medicare Tax", forms);
        Assert.DoesNotContain("No optional methods or additional payroll taxes", forms);
        Assert.Contains("4b=-20000 4c=25000", forms);
        Assert.Contains("11=256.23 12=950 21=2657.23", forms);
        Assert.Contains("25c=540 25d=40540", forms);
        await TransferDraft("surtaxes-official25", forms);
        await Enter("rental loft repairs 1100", "rental loft confirm");
        Assert.DoesNotContain("CA-E/", await Say("official forms"));
        Assert.Contains("re-enter", await Say("questions"));
    }
}
