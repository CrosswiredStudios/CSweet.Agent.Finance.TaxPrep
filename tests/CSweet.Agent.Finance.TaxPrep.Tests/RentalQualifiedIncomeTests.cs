using System.Text.RegularExpressions;

namespace CSweet.Agent.Finance.TaxPrep.Tests;

public partial class IntakeTests
{
    private static string RentalConfirmation(string reply)
    {
        var command = reply.Split("Next field · ")[^1].Trim();
        Assert.Matches("^qbi confirm rentals [0-9a-f]{12}$", command);
        return command;
    }

    [Fact]
    public async Task RentalQbi2025ReconcilesTwoBusinessesAndBothImportedStatements()
    {
        await AnnualTaxHousehold(importMembers: true);
        await Enter("sswages 120001", "sswages 120000");
        string question = await Say("interview");
        Assert.Contains("Rental choices · birch loft", question);
        Assert.Contains("Ownership alone does not qualify", question);
        await TransferDraft("rental-qbi-question25", question);
        var writes = Saved.Count();
        foreach (var wrong in new[] { "birch:162", "birch:no loft:no", "birch:162 birch:no",
            "loft:162 birch:no", "birch:162 loft:yes", "birch:162 loft:162 extra:no" })
            Assert.Contains("Check each rental", await Say("qbi rentals 0 " + wrong));
        Assert.Equal(writes, Saved.Count());
        var one = await Say("qbi rentals 0 birch:no loft:162");
        Assert.Contains("excluded by your choice", one);
        Assert.Contains("Proposed deduction 6,890.00 USD", one);
        var sameTotal = await Say("qbi rentals 0 birch:162 loft:no");
        Assert.NotEqual(RentalConfirmation(one), RentalConfirmation(sameTotal));
        Assert.Contains("matching confirmation", await Say(RentalConfirmation(one)));
        var both = await Say("qbi rentals 0 birch:162 loft:162");
        Assert.Contains("section 162 · row 4 · 12,500.00 USD", both);
        Assert.Contains("Proposed deduction 9,390.00 USD", both);
        Assert.DoesNotContain("CA-E/", await Say("official forms"));
        Assert.Contains("matching confirmation", await Say("qbi confirm"));
        await TransferDraft("rental-qbi-review25", both);
        await Enter(RentalConfirmation(both), "family 2 0", "family earned 146951", "family confirm",
            "resident CA standard 2", "records checked");
        var reply = await Say("official forms");
        Assert.Contains("|annual=480,480|qbiRent=birch:162,loft:162", reply);
        Assert.Contains("8995 B1=10940 B2=11011 B3=12500 B4=12500 2=46951", reply);
        Assert.Contains("13a=9390", reply);
        Assert.Contains("37=1859", reply);
        Assert.Contains("agi=172911", reply);
        Assert.Contains("due=4841", reply);
        await TransferDraft("rental-qbi25", reply);
        await Enter("rental birch rent 24500", "rental birch confirm");
        Assert.DoesNotContain("CA-E/", await Say("official forms"));
        var revision = await Say("qbi rentals 0 birch:162 loft:162");
        Assert.Contains("section 162 · row 3 · 13,000.00 USD", revision);
        Assert.Contains("matching confirmation", await Say(RentalConfirmation(both)));
    }

    [Fact]
    public async Task RentalQbi2025OnlyTransfersAllowedCurrentLoss()
    {
        await LossCase(120000, 1, 0);
        var proposal = await Say("passive");
        await Enter(Regex.Match(proposal, @"passive confirm [0-9a-f]{12}").Value, "rental birch confirm");
        var review = await Say("qbi rentals 0 birch:162");
        Assert.Contains("line 22 allowed 15,000.00 USD · suspended 17,000.00 USD", review);
        await Enter(RentalConfirmation(review), "resident CA standard 0", "state CA paid 1800", "records checked");
        var home = await Say("official forms");
        Assert.Contains("|qbiRent=birch:162", home);
        Assert.Contains("8995 B1=-15000 2=-15000", home);
        Assert.Contains("16=15000 17=0", home);
        await TransferDraft("rental-qbi-loss25", home);
        await Enter("passive prior rental birch 4000 4000");
        Assert.DoesNotContain("CA-E/", await Say("official forms"));
        Assert.DoesNotContain("qbi confirm rentals", await Say("qbi rentals 0 birch:162"));
    }
}
