namespace CSweet.Agent.Finance.TaxPrep.Tests;

public partial class IntakeTests
{
    [Fact]
    public async Task MemberImport2025RecomputesForm8995AfterWageChangesAndCarryover()
    {
        var initial = await AnnualTaxHousehold(importMembers: true);
        Assert.Contains("8995 B1=10940 B2=11011 2=21951", initial);
        Assert.Contains("13a=4390", initial);
        var writes = Saved.Count();
        Assert.Contains("cannot supply", await Say("qbi linked 0.25"));
        Assert.Equal(writes, Saved.Count());
        var proposed = await Say("qbi linked 1000");
        Assert.Contains("Proposed deduction 4,190.00 USD", proposed);
        Assert.EndsWith("Next field · qbi confirm", proposed);
        await Enter("sswages 176100");
        writes = Saved.Count();
        await Say("qbi confirm");
        Assert.Equal(writes, Saved.Count());
        Assert.DoesNotContain("CA-E/", await Say("official forms"));
        var adjusted = await Say("qbi linked 1000");
        Assert.Contains("line 13 201.00 USD = 11,799.00 USD", adjusted);
        Assert.Contains("line 13 989.00 USD = 11,011.00 USD", adjusted);
        Assert.Contains("Proposed deduction 4,362.00 USD", adjusted);
        await Enter("qbi confirm");
        var result = Case("personal-2025").GetProperty("qbi");
        Assert.Equal(1000m, result.GetProperty("priorLoss").GetDecimal());
        Assert.True(result.GetProperty("confirmed").GetBoolean());
    }

    [Theory]
    [InlineData("two businesses for one filer")]
    [InlineData("missing statement")]
    [InlineData("manual K-1")]
    [InlineData("other adjustments")]
    public async Task MemberImport2025RequestsManualQbiForUnverifiedAllocations(string variation)
    {
        await AnnualTaxHousehold(importMembers: true);
        if (variation == "other adjustments") await Enter("adjustments 100");
        else
        {
            await Enter("k1 south spouse remove");
            if (variation == "missing statement")
                await Enter("[business 2025 south] partner alpha statement clear", "partner beta statement clear",
                    "records checked", "[personal 2025] interview");
            var who = variation == "two businesses for one filer" ? "primary" : "spouse";
            string key = "k1 south " + who;
            if (variation == "manual K-1") await Enter(key + " 1065 12000 0 2000 14000");
            else await Enter(await PreviewMember("south", who, "alpha"));
            await Enter(key + " treatment nonpassive passive", key + " confirm services");
            if (who == "spouse") await Enter("spousewages 0");
        }
        var writes = Saved.Count();
        Assert.Contains("cannot supply", await Say("qbi linked 0"));
        Assert.Equal(writes, Saved.Count());
        Assert.EndsWith("Next field · qbi", await Say("interview"));
        Assert.DoesNotContain("CA-E/", await Say("official forms"));
    }
}
