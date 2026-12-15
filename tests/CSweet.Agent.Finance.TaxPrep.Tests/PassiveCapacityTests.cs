namespace CSweet.Agent.Finance.TaxPrep.Tests;

public partial class IntakeTests
{
    private async Task ManyLosses(int members, bool rentalsCovered, bool firstUsOnly = false, bool firstStateOnly = false)
    {
        await LossCase(120000, 2, members);
        if (rentalsCovered)
            await Enter("rental birch interest 23000"); // 6k + 8k < 15k special allowance
        foreach (var (i, alias) in new[] { "ash", "bay", "cedar", "dune" }.Take(members).Index())
        {
            int amount = 5000 + 1000*i;
            string k = $"k1 {alias} " + (i % 2 == 0 ? "primary " : "spouse ");
            string basis = i == 0 && firstUsOnly ? $"{amount} 0 0 0 passive separate" :
                i == 0 && firstStateOnly ? $"0 {amount} 0 0 passive separate" : $"{amount} {amount} 0 0 passive";
            await Enter(k + $"1065 -{amount} 0 0 0", k + "basis " + basis, k + "confirm");
        }
    }

    [Theory]
    [InlineData(2, false, "four-loss25")]
    [InlineData(3, false, "five-loss25")]
    [InlineData(3, false, "ca-five-loss25")]
    [InlineData(4, true, "covered-loss25")]
    public async Task Photo2025TwoRentalsWithSeveralLosingPartnershipsUseTheAvailableRows(int members, bool covered, string sample)
    {
        await ManyLosses(members, covered, firstUsOnly: sample == "five-loss25", firstStateOnly: sample == "ca-five-loss25");
        var proposal = await Say("interview");
        Assert.Contains("k1 bay spouse", proposal);
        Assert.Contains("suspended 6,000.00", proposal);
        Assert.Contains(covered ? "Special allowance 14,000.00" : "Special allowance 15,000.00", proposal);
        await Enter(ConfirmPlan(proposal), "rental birch confirm", "rental loft confirm", "qbi none",
            "resident CA standard 0", "state CA paid 1800", "records checked");
        var result = await Say("official forms");
        Assert.Contains("CA-ROWS/1 birch,loft|ash:primary,bay:spouse", result);
        Assert.Contains(covered ? "26=-14000 32=0 41=-14000" : "26=-15000 32=0 41=-15000", result);
        if (sample == "ca-five-loss25") Assert.Contains("California k1 ash primary · prior 0.00 USD · allowed 0.00 USD · suspended 5,000.00", result);
        if (sample == "five-loss25") Assert.Contains("California k1 ash primary · prior 0.00 USD · allowed 0.00 USD · suspended 0.00", result);
        await TransferDraft(sample, result);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Photo2025StopsBeforeAnAllocationWouldBeTruncatedInEitherJurisdiction(bool firstUsOnly)
    {
        await ManyLosses(4, false, firstUsOnly, !firstUsOnly);
        string review = await Say("passive");
        string form = firstUsOnly ? "Federal Form 8582" : "California Form 3801";
        Assert.Contains(form + " needs 6 rows in Parts VII and VIII. This kit supports 5.", review);
        Assert.Contains(form + " needs 6 rows", await Say("questions"));
        Assert.DoesNotContain("passive confirm ", review);
        Assert.DoesNotContain("CA-E/1", await Say("official forms"));
    }
}
