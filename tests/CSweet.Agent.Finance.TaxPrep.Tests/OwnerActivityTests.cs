using CSweet.Agent.SDK;

namespace CSweet.Agent.Finance.TaxPrep.Tests;

public partial class IntakeTests
{
    private Task OwnerCase() => Enter("personal 2026", "filing single", "states none", "wages 50000",
        "interest 0", "other 0", "profit 0", "adjustments 0", "itemized 0", "extra 0", "credits 0", "paid 3000", "review none");

    private Task Property(string name) => Enter($"rental {name} rent 24000", $"rental {name} rented 310",
        $"rental {name} personal 0", $"rental {name} repairs 1000", $"rental {name} interest 3000",
        $"rental {name} expenses 2000", $"rental {name} improvements 9000", $"rental {name} depreciation 4000");

    [Fact]
    public async Task RentalPropertiesCarryOnlyReviewedNetOnceExcludingCapitalWorkAndSelfEmployment()
    {
        await OwnerCase();
        await Property("birch");
        Assert.Contains("rental birch confirm", await Say("questions"));
        Assert.Contains("Estimate withheld", await Say("draft"));
        var confirm = Guid.NewGuid();
        await Say("rental birch confirm", confirm);
        await Say("rental birch confirm", confirm);
        var one = await Say("draft");
        Assert.Contains("Schedule E", one);
        Assert.Contains("9,000.00 USD", one);
        Assert.Contains("Estimated Schedule SE 0.00 USD · adjusted gross income 64,000.00", one);
        await Property("cabin");
        await Enter("rental cabin confirm");
        Assert.Contains("adjusted gross income 78,000.00", await Say("draft"));
        await Enter("rental cabin repairs 1500");
        Assert.Contains("Estimate withheld", await Say("draft"));
        await Enter("rental cabin confirm");
        Assert.Contains("adjusted gross income 77,500.00", await Say("draft"));
        await Enter("personal 2025");
        Assert.DoesNotContain("cabin", await Say("draft"));
        Assert.Empty(Calls(PlatformCapabilities.FinanceProfileRead));
        Assert.Empty(documents);
    }

    [Theory]
    [InlineData("personal 5")]
    [InlineData("rent 100")]
    [InlineData("rented 0")]
    public async Task RentalExceptionsBlockAutomaticCarryAndAllowCorrection(string exception)
    {
        await OwnerCase();
        await Property("loft");
        await Enter("rental loft " + exception);
        Assert.Contains("separate review", await Say("rental loft confirm"));
        Assert.Contains("Estimate withheld", await Say("draft"));
        Assert.Contains("whole", await Say("rental loft personal 2026"));
        Assert.Contains("whole", await Say("rental loft rented 3.5"));
        await Enter("rental loft remove");
        Assert.Contains("adjusted gross income 50,000.00", await Say("draft"));
    }

    [Fact]
    public async Task SoleProprietorReconciliationRequiresExplicitCarryAndRecomputesEmploymentTax()
    {
        await OwnerCase();
        await Enter("trade design receipts 21000", "trade design returns 1000", "trade design cogs 3500",
            "trade design other 0", "trade design expenses 5500", "trade design depreciation 1000");
        var proposal = await Say("draft");
        Assert.Contains("Schedule C", proposal);
        Assert.Contains("10,000.00", proposal);
        Assert.Contains("Estimate withheld", proposal);
        Assert.Contains("sswages", await Say("trade design confirm"));
        await Enter("sswages 50000");
        var draft = await Say("draft");
        Assert.Contains("Estimated Schedule SE 1,412.96", draft);
        Assert.Contains("adjusted gross income 59,293.52", draft);
        Assert.Contains("worksheet", await Say("profit 30000"));
        await Enter("trade design expenses 20000");
        Assert.Contains("separate review", await Say("trade design confirm"));
        Assert.Contains("Estimate withheld", await Say("draft"));
        await Enter("trade design remove");
        Assert.Contains("profit", await Say("questions"));
        Assert.Empty(documents);
    }

    [Fact]
    public async Task ActivitiesDoNotMixWithCompanyFilesOrAcceptIdentifiers()
    {
        await OwnerCase();
        Assert.Contains("alias", await Say("rental 12345 rent 100"));
        Assert.Contains("alias", await Say("trade x@y receipts 100"));
        await Enter("rental cabin");
        Assert.Contains("rental cabin rent", await Say("questions"));
        await Enter("business 2026");
        Assert.Contains("personal case", await Say("rental cabin rent 700"));
        Assert.Contains("personal case", await Say("trade design"));
        Assert.DoesNotContain("cabin", await Say("draft"));
    }
}
