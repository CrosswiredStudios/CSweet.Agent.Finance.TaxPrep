namespace CSweet.Agent.Finance.TaxPrep.Tests;

public partial class IntakeTests
{
    [Fact]
    public async Task PartnershipTransfersReviewedOperatingCostsAndReopensAfterReplacement()
    {
        const string costs = "deductions 11=1000 13=2000 14=2500 utilities=900 insurance=300 travel=800 " +
            "office=500 legal=400 bank=200 software=700 advertising=100 professional=600";
        const string evidence = "|other=advertising:100,bank:200,insurance:300,legal:400,office:500,professional:600,software:700,travel:800,utilities:900";
        await Enter("business 2025 north", "interview", "entity partnership", "members 2", "states CA", "state CA nexus",
            "state CA activity llc", "state CA revenue 30000", "llctax calculate", "state CA paid 800",
            "receipts 30000", "returns 0", "cogs 0", "expenses 10000", "other 0", "depreciation 0",
            "guaranteed 0", costs, "state CA annualtax 0", "review owners", "partner alpha 12000 0 0", "partner beta 8000 0 0", "records checked");
        var reply = await Say("official forms");
        Assert.Contains("CA-LLC/1 alpha,beta" + evidence, reply);
        Assert.Contains("21=4500", reply);
        Assert.Contains("Form 1065 line 21 statement for 4,500.00", reply);
        Assert.Contains("Schedule B line 21 attachment", reply);
        Assert.Equal(reply, await Say("official forms"));
        await TransferDraft("operating-official25", reply);

        await Enter("deductions bank=9999");
        Assert.DoesNotContain("CA-LLC/1", await Say("official forms"));
        Assert.Contains("expenses", await Say("records checked"));
        foreach (var split in new[] { "bank=9999.50 legal=0.50", "20=10000" })
        {
            await Enter("deductions " + split, "records checked");
            Assert.DoesNotContain("CA-LLC/1", await Say("official forms"));
        }
        await Enter("deductions 13=10000 bank=0");
        Assert.DoesNotContain("CA-LLC/1", await Say("official forms"));
        await Enter("records checked");
        var replaced = await Say("official forms");
        Assert.Contains("CA-LLC/1 alpha,beta", replaced);
        Assert.DoesNotContain("|other=", replaced);
        Assert.DoesNotContain("Form 1065 line 21 statement for", replaced);
        await Enter("deductions legal=10000", "records checked");
        Assert.Contains("CA-LLC/1 alpha,beta|other=legal:10000", await Say("official forms"));
    }
}
