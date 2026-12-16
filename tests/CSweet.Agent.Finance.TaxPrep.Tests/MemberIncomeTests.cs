namespace CSweet.Agent.Finance.TaxPrep.Tests;

public partial class IntakeTests
{
    [Theory]
    [InlineData("primary", "south", "spouse", 14000)]
    [InlineData("spouse", "north", "primary", 15000)]
    public async Task MemberImport2025AllocatesOneScheduleSeAcrossTwoLlcStatements(
        string recipient, string move, string oldOwner, int earnings)
    {
        await AnnualTaxHousehold(importMembers: true);
        await Enter($"k1 {move} {oldOwner} remove",
            $"[business 2025 {move}] partner alpha se {earnings} 21000",
            "partner beta se 8000 9000", "records checked");
        var business = await Say("official forms");
        Assert.Contains($"|se={earnings}:21000,8000:9000", business);
        await Enter("[personal 2025] interview");
        var key = $"k1 {move} {recipient}";
        var preview = await Say(key + " preview alpha");
        Assert.Contains("14C 21,000.00 USD", preview);
        await Enter(preview.Split("Next field · ")[^1].Trim(),
            key + " treatment nonpassive passive", key + " confirm services");
        var question = await Say("interview");
        Assert.EndsWith("Next field · qbi allocate", question);
        var writes = Saved.Count();
        Assert.Contains("cannot supply", await Say("qbi linked 0"));
        Assert.Equal(writes, Saved.Count());

        static string Confirm(string reply)
        {
            var action = reply.Split("Next field · ")[^1].Trim();
            Assert.Matches("^qbi confirm gross [0-9a-f]{12}$", action);
            return action;
        }
        string old = Confirm(await Say("qbi allocate 500"));
        string proposal = await Say("qbi allocate 0");
        Assert.Contains(recipient + " · Schedule SE line 13 total 2,049.00 USD", proposal);
        Assert.Contains("Gross 21,000.00 USD of 39,000.00 USD", proposal);
        Assert.Contains("line 13 946.00 USD = 11,054.00 USD", proposal);
        Assert.Contains("line 13 1,103.00 USD = 10,897.00 USD", proposal);
        Assert.Contains("Proposed deduction 4,390.00 USD", proposal);
        var action = Confirm(proposal);
        writes = Saved.Count();
        Assert.NotEqual(old, action);
        Assert.Contains("matching confirmation", await Say(old));
        Assert.Contains("matching confirmation", await Say("qbi confirm"));
        Assert.DoesNotContain("CA-E/", await Say("official forms"));
        Assert.Equal(writes, Saved.Count());
        await Enter(action, "family 2 0", "family earned 146951", "family confirm",
            "resident CA standard 2", "records checked");
        var home = await Say("official forms");
        Assert.Contains($"SE-{recipient} 2=29000 3=29000", home);
        Assert.DoesNotContain($"SE-{oldOwner} 2=", home);
        Assert.Contains("13a=4390", home);
        Assert.Contains("federal=171951 sub=0 add=960 agi=172911", home);
        if (recipient == "primary")
        {
            Assert.Contains("8995 B1=11054 B2=10897 2=21951", home);
            Assert.Contains("|qbiGross=north:primary:18000,south:primary:21000", home);
            await TransferDraft("allocate25", home);
            await TransferDraft("allocate-south25", business);
            await TransferDraft("allocate-request25", question);
            await TransferDraft("allocate-review25", proposal);
        }
        else Assert.Contains("8995 B1=10897 B2=11054 2=21951", home);

        var rentals = await Say("qbi rentals 0 birch:no loft:162");
        Assert.Contains("Proposed deduction 6,890.00 USD", rentals);
        Assert.Contains("line 13 total 2,049.00 USD", rentals);
        Assert.Contains("matching confirmation", await Say(action));
        await Enter(RentalConfirmation(rentals), "family 2 0", "family earned 146951", "family confirm",
            "resident CA standard 2", "records checked");
        var mixed = await Say("official forms");
        Assert.Contains((recipient == "primary" ? "21000" : "18000") + "|qbiRent=birch:no,loft:162", mixed);
        if (recipient == "primary") await TransferDraft("rental-allocate25", mixed);

        // A gross-only correction matters even when box 1 and 14A remain unchanged.
        await Enter($"[business 2025 {move}] partner alpha se {earnings} 18000",
            "partner beta se 8000 12000", "records checked");
        Assert.DoesNotContain("CA-E/", await Say("[personal 2025] official forms"));
        await Enter("[personal 2025] interview");
        await Enter(await PreviewMember(move, recipient, "alpha"),
            key + " treatment nonpassive passive", key + " confirm services");
        var current = await Say("qbi allocate 0");
        Assert.Contains("line 13 1,025.00 USD = 10,975.00 USD", current);
        Assert.Contains("line 13 1,024.00 USD = 10,976.00 USD", current);
        Assert.NotEqual(action, Confirm(current));
        Assert.Contains("matching confirmation", await Say(action));
    }

    [Fact]
    public async Task MemberImport2025RecomputesForm8995AfterWageChangesAndCarryover()
    {
        var initial = await AnnualTaxHousehold(importMembers: true);
        Assert.Contains("8995 B1=10940 B2=11011 2=21951", initial);
        Assert.Contains("13a=4390", initial);
        Assert.DoesNotContain("|qbiGross=", initial);
        await TransferDraft("annual-household25", initial);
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
            const string key = "k1 south spouse";
            if (variation == "manual K-1") await Enter(key + " 1065 12000 0 2000 14000");
            else await Enter(await PreviewMember("south", "spouse", "alpha"));
            await Enter(key + " treatment nonpassive passive", key + " confirm services");
            await Enter("spousewages 0");
        }
        var writes = Saved.Count();
        Assert.Contains("cannot supply", await Say("qbi linked 0"));
        Assert.Equal(writes, Saved.Count());
        Assert.EndsWith("Next field · qbi", await Say("interview"));
        Assert.DoesNotContain("CA-E/", await Say("official forms"));
    }
}
