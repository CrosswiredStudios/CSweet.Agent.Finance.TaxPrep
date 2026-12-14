namespace CSweet.Agent.Finance.TaxPrep.Tests;

public partial class IntakeTests
{
    [Fact]
    public async Task GuidedInterviewResumesPhotoThroughReviewAndInvalidatesCorrections()
    {
        const string scope = "[personal 2025] ";
        Assert.EndsWith("Next field · states", await Say(scope + "interview"));
        await Enter("states CA", "filing joint");
        var counter = await Say(scope + "interview");
        Assert.EndsWith("Next field · jobs", counter);
        await TransferDraft("guide25", counter);
        Assert.Contains("from 0 to 16", await Say("jobs 17"));
        await Enter("1", "properties 0");
        Assert.EndsWith("Next field · upload", await Say("k1s 0"));
        Vision(Boxes(2025));
        var id = Guid.NewGuid();
        var answer = await Say(scope + "read w2", id, [Image(id)]);
        Assert.Contains("Proposal only", answer);
        Assert.EndsWith("Next field · confirm w2", answer);
        Assert.Contains("Proposal only", await Say(scope + "interview"));
        Assert.Contains("Finish the checklist", await Say("records checked"));
        await Say(scope + "read w2", id, [Image(id)]);
        var accept = Guid.NewGuid();
        Assert.Contains("W-2s 1/1", await Say(scope + "confirm w2", accept));
        await Say(scope + "confirm w2", accept);
        Assert.Single(Case("personal-2025").GetProperty("confirmedW2").EnumerateArray());
        Assert.Contains("Existing entries", await Say("jobs 0"));
        Assert.Contains("W-2s 0/?", await Say("[personal 2026] interview"));
        Assert.Contains("W-2s 1/1", await Say(scope + "interview"));
        await Enter("states CA PA", "interest 0", "other 0", "profit 0", "adjustments 0", "itemized 0", "extra 0", "credits 0");
        Assert.Contains("payments", await Say("questions"));
        Assert.Contains("payments", await Say("form drafts"));
        await Enter("payments 6000 0 0 0", "review none", "eic none", "state PA resident",
            "state PA base 60000", "state PA tax 1842", "state PA paid 1842",
            "state CA exempt");
        Assert.EndsWith("Next field · complete", await Say("records checked"));
        Assert.Contains("CSWEET-2025", await Say("form drafts"));
        await Say("interest 10");
        Assert.DoesNotContain("CSWEET-2025", await Say("form drafts"));
    }

    [Fact]
    public async Task GuidedInterviewPreservesMissingPropertyAndRequiresK1Treatment()
    {
        await Photo2025(120000, 16500);
        await Enter("interview", "jobs 1", "properties 2", "k1s 1", "rental birch");
        Assert.EndsWith("Next field · rental birch rent", await Say("interview"));
        await Property("birch");
        await Enter("rental birch confirm", "leave interview");
        Assert.Contains("rental 2 of 2", await Say("form drafts"));
        Assert.Contains("Finish the checklist", await Say("records checked"));
        var second = await Say("[personal 2025] interview");
        Assert.Contains("Rentals 1/2", second);
        Assert.EndsWith("Next field · add rental", second);
        await TransferDraft("rental25", second);
        await Property("loft");
        Assert.EndsWith("Next field · add k1", await Say("rental loft confirm"));
        Assert.Contains("Existing entries", await Say("properties 1"));
        Assert.EndsWith("Next field · k1 north spouse losses", await Say("k1 north spouse 1065 -500 0 0 0"));
        var treatment = await Say("k1 north spouse losses 200 0");
        Assert.EndsWith("Next field · k1 north spouse treatment", treatment);
        await TransferDraft("treatment25", treatment);
        Assert.EndsWith("Next field · k1 north spouse treatment", await Say("k1 north spouse confirm"));
        Assert.EndsWith("Next field · k1 north spouse confirm", await Say("k1 north spouse treatment passive passive"));
        await Enter("k1 north spouse confirm", "qbi none", "resident CA standard 0", "state CA paid 1800");
        Assert.EndsWith("Next field · complete", await Say("records checked"));
        Assert.Contains("CSWEET-2025", await Say("form drafts"));
        await Enter("properties 3");
        Assert.DoesNotContain("CSWEET-2025", await Say("form drafts"));
        await Enter("properties 2");
        Assert.EndsWith("Next field · records", await Say("interview"));
    }

    [Fact]
    public async Task GuidedInterviewRequiresEveryMemberEvenWhenTwoAlreadyBalance()
    {
        await Enter("[business 2025 north] interview", "states none", "entity partnership", "members 3",
            "receipts 500", "returns 0", "cogs 0", "expenses 0", "other 0", "depreciation 0",
            "guaranteed 0", "review owners", "partner east 300 0", "partner west 200 0");
        Assert.Contains("from 2 to 32", await Say("members 1"));
        Assert.Contains("member 3 of 3", await Say("form drafts"));
        Assert.Contains("Members 2/3", await Say("interview"));
        Assert.Contains("Business", await Say("[business 2025 south] interview"));
        Assert.Contains("Members 0/?", await Say("entity partnership"));
        Assert.EndsWith("Next field · records", await Say("[business 2025 north] partner bay 0 0"));
        await Say("records checked");
        Assert.StartsWith("# 2025 form drafts · business 2025 north", await Say("form drafts"));
        await Say("partner bay remove");
        Assert.Contains("member 3 of 3", await Say("form drafts"));
    }
}
