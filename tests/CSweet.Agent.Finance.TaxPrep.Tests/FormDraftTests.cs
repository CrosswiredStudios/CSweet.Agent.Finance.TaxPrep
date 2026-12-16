namespace CSweet.Agent.Finance.TaxPrep.Tests;

public partial class IntakeTests
{
    private static Task TransferDraft(string name, string content) =>
        Environment.GetEnvironmentVariable("CSWEET_TEST_PACKET_DIR") is { Length: > 0 } folder
            ? File.WriteAllTextAsync(Path.Combine(folder, $"forms-{name}.txt"), content)
            : Task.CompletedTask;

    [Fact]
    public async Task JointFormDraftsReconcileAcrossTwoSpousesAndWithholdAfterEdits()
    {
        await Joint();
        await Property("birch");
        await Property("loft");
        await Enter("rental birch costs 9=600 16=1200 17=200", "rental birch confirm",
            "rental loft costs 5=500 11=1000 13b=500", "rental loft confirm",
            "k1 north primary 1065 12000 0 500 12500", "k1 south spouse 1065 8000 0 0 8000",
            "sswages 184500", "spousewages 40000", "k1 north primary confirm", "k1 south spouse confirm",
            "state CA resident", "state CA base 144500", "state CA tax 4100", "state CA paid 4200",
            "family 2 0", "family earned 137000", "family confirm");
        Assert.Contains("records checked", await Say("form drafts"));
        await Enter("records checked");
        var before = Saved.Count();
        var result = await Say("[personal 2026] form drafts");
        Assert.StartsWith("# 2026 form drafts · personal 2026", result);
        Assert.Equal(result, await Say("form drafts"));
        Assert.Equal(before, Saved.Count());
        Assert.Contains("SE-primary 2=12500", result);
        Assert.Contains("SE-spouse 2=8000", result);
        Assert.Contains("S2 4=1465.13 15=1465.13 21=1465.13", result);
        Assert.Contains("S1 3=0 5=48500 10=48500 15=732.57 26=732.57", result);
        Assert.Contains("1040 status=2 1a=120000 1z=120000 2b=0 8=48500 9=168500 10=732.57 11a=167767.43", result);
        Assert.Contains("8812 1=167767.43 2d=0 3=167767.43 4=2 5=4400", result);
        Assert.Contains("26=28000 32=20500 41=48500", result);
        Assert.Contains("## State worksheet · CA", result);
        Assert.DoesNotContain("25a=", result);
        await TransferDraft("household", result);
        await Enter("wages 127000");
        Assert.DoesNotContain("CSWEET-2026", await Say("form drafts"));
        Assert.Empty(documents);
        Assert.Empty(deliveries);
        Assert.Equal(0, bankReads);
        isPrivate = false;
        Assert.DoesNotContain("birch", await Say("form drafts"));
    }

    [Fact]
    public async Task PartnershipPdfInputsReconcileOnceAndStayInNamedCase()
    {
        await Enter("business 2026 north", "entity partnership", "states CA", "state CA nexus", "state CA activity llc", "state CA revenue 40000",
            "state CA tax 800", "state CA paid 800", "receipts 40000", "returns 0", "cogs 5000", "expenses 12000",
            "other 0", "depreciation 3000", "guaranteed 500", "review owners", "partner beta 8000 0",
            "partner alpha 12001 500", "records checked");
        Assert.DoesNotContain("CSWEET-2026", await Say("form drafts"));
        await Enter("partner alpha 12000 500", "records checked", "[business 2026 south] entity partnership");
        var result = await Say("[business 2026 north] form drafts");
        Assert.StartsWith("# 2026 form drafts · business 2026 north", result);
        Assert.Contains("8=35000 10=500 16c=3000 22=15000 23=20000 K1=20000 K4c=500", result);
        Assert.Contains("combined 800.00 USD", result);
        Assert.Contains("K1 1=12000 4c=500\nK1 1=8000 4c=0 4a=0 4b=0", result.ReplaceLineEndings("\n"));
        Assert.DoesNotContain("CSWEET-2026", await Say("[business 2026 south] form drafts"));
        await TransferDraft("partnership", result);
        await Enter("[business 2026 north] state CA revenue 250000", "records checked");
        Assert.Contains("state CA tax", await Say("form drafts"));
        await Enter("state CA tax 1700", "records checked");
        Assert.Contains("combined 1,700.00 USD", await Say("form drafts"));
    }

    [Theory]
    [InlineData("249999.49", "800.00")]
    [InlineData("249999.50", "1,700.00")]
    [InlineData("499999", "1,700.00")]
    [InlineData("500000", "3,300.00")]
    [InlineData("1000000", "6,800.00")]
    [InlineData("5000000", "12,590.00")]
    public async Task CaliforniaFeeNeedsExplicitLlcAndReviewedIncome(string income, string expected)
    {
        await Enter("business 2026 north", "entity partnership", "states CA", "state CA nexus");
        Assert.Contains("state CA activity", await Say("questions"));
        Assert.DoesNotContain("combined ", await Say("draft"));
        await Enter("state CA activity llc", "state CA revenue " + income);
        Assert.Contains($"combined {expected} USD", await Say("draft"));
        await Enter("state CA activity partnership");
        Assert.DoesNotContain("combined ", await Say("draft"));
        await Enter("state CA activity llc");
        Assert.Contains("state CA revenue", await Say("questions"));
    }

    [Fact]
    public async Task PersonalDraftIncludesAllFiftyStatesAndDcWithoutInventingTax()
    {
        await OwnerCase();
        var codes = Library.Authorities.Keys.Where(k => k != "US" && !ReturnFile.Territory(k)).Order().ToArray();
        await Enter("states " + string.Join(" ", codes));
        foreach (var code in codes) await Enter($"state {code} exempt");
        await Enter("records checked");
        string output = await Say("form drafts");
        Assert.Equal(51, output.Split("## State worksheet · ").Length - 1);
        Assert.Equal(51, output.Split("User marked no filing").Length - 1);
        await TransferDraft("jurisdictions", output);
    }

    [Fact]
    public async Task FormDraftsCarryRentalTotalsOnlyOnceAcrossExtraSheets()
    {
        await OwnerCase();
        foreach (var id in new[] { "oak", "loft", "pine", "elm" })
        {
            await Property(id);
            await Enter($"rental {id} confirm");
        }
        await Enter("records checked");
        var result = (await Say("form drafts")).ReplaceLineEndings("\n");
        Assert.Equal(2, result.Split("\nE ").Length - 1);
        Assert.Contains("26=56000\nE Adays=310", result);
        Assert.Equal(1, result.Split("23a=96000").Length - 1);
        await Enter("review investments", "records checked");
        Assert.DoesNotContain("CSWEET-2026", await Say("form drafts"));
        Assert.DoesNotContain("CSWEET-2026", await Say("[personal 2025] form drafts"));
    }

    [Fact]
    public async Task PayrollAlternativeKeepsReviewedInputsThroughRestart()
    {
        await OwnerCase();
        await Enter("wages 2000", "family 3 0", "family earned 2000", "family payroll 120 30 50",
            "family confirm", "records checked");
        var result = await Say("form drafts");
        Assert.Contains("20=0 21=120 22=30 23=150 24=50 25=100 26=100 27=100", result);
        Assert.DoesNotContain(" 19=0 20=0 21=120", result);
        Assert.Contains("Schedule 3-A", result);
        Assert.DoesNotContain(" 33=", result);
        Assert.DoesNotContain("Potential overpayment", await Say("draft"));
        await TransferDraft("family", result);
    }
}
