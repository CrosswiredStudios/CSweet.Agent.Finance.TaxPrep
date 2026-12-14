namespace CSweet.Agent.Finance.TaxPrep.Tests;

public partial class IntakeTests
{
    [Fact]
    public async Task JointRentalAndBusinessTaxesReconcileAcrossMultipleSchedules()
    {
        await OwnerCase();
        await Enter("filing joint", "wages 260000", "interest 1000");
        await Property("maple");
        await Enter("rental maple confirm", "k1 north primary 1065 10000 0 0 10000", "k1 north primary confirm",
            "k1 north primary treatment nonpassive passive", "k1 north primary confirm",
            "sswages 184500", "medicare 260000 4310 0 0", "niit -10000 100 200 0 0", "records checked");
        Assert.Contains("540.00 USD", await Say("form drafts"));
        await Enter("payments 30000 0 540 0", "records checked");
        var draft = await Say("form drafts");
        Assert.Contains("8959 1=260000", draft);
        Assert.Contains("12=90 13=9235", draft);
        Assert.Contains("17=9235 18=83.12", draft);
        Assert.Contains("24=540", draft);
        Assert.Contains("8960 1=1000 2=0 3=0 4a=24000 4b=-10000 4c=14000", draft);
        Assert.Contains("16=14700 17=558.6", draft);
        Assert.Contains("S2 4=267.82 6=558.6 11=83.12 15=909.54 17b=90 17d=90 20=90 21=999.54", draft);
        Assert.Contains("25c=540 25d=30540", draft);
        Assert.Contains("PAg=0 PAh=0 PAi=0 PAk=10000", draft);
        Assert.Equal(draft, await Say("form drafts"));
        await TransferDraft("surtaxes", draft);
        await Enter("k1 north primary treatment passive passive", "k1 north primary confirm", "records checked");
        Assert.Contains("niit", await Say("form drafts"));
        await Enter("niit 0 100 200 0 0", "records checked");
        Assert.Contains("17=938.6", await Say("form drafts"));
        await Enter("interest 1100", "records checked");
        Assert.Contains("niit", await Say("form drafts"));
        await Enter("niit -10000 100 200 0 0", "wages 270000", "payments 30000 0 540 0", "records checked");
        Assert.Contains("medicare", await Say("form drafts"));
        Assert.Empty(documents);
        Assert.Empty(deliveries);
    }

    [Fact]
    public async Task PartnershipActivityColumnsCarryAcrossCopiesAndReopenAfterLossChanges()
    {
        await OwnerCase();
        foreach (string name in new[] { "west", "east", "north", "south", "lake" })
            await Enter($"k1 {name} primary 1065 500 -300 100 0", $"k1 {name} primary losses 0 200",
                $"k1 {name} primary treatment nonpassive passive", $"k1 {name} primary confirm");
        await Enter("records checked");
        var output = await Say("form drafts");
        Assert.Equal(2, output.Split("E PAg=200").Length - 1);
        Assert.Contains("32=2000 41=2000 29ah=0 29ak=3000 29bg=1000 29bi=0 30=3000 31=1000", output);
        await TransferDraft("activities", output);
        await Enter("k1 west primary losses 0 150", "records checked");
        Assert.DoesNotContain("CSWEET-2026", await Say("form drafts"));
        await Enter("k1 west primary confirm", "records checked");
        Assert.DoesNotContain("29ah=", await Say("form drafts"));
    }

    [Fact]
    public async Task ScheduleOneADeductionsReachThe1040AndRespectDistinctRoundingRules()
    {
        await OwnerCase();
        await Enter("filing joint", "wages 300501", "review tips overtime vehicle senior", "magiadds 0",
            "tips 5000", "overtime 1000", "carinterest 5000", "aged 2", "enhanced 2", "records checked");
        string draft = await Say("form drafts");
        Assert.Contains("S1A 1=300501", draft);
        Assert.Contains("12=501 13=0 14=0 15=5000", draft);
        Assert.Contains("33=100501 34=101 35=20200 36=0", draft);
        Assert.Contains("43=0 44=6000", draft);
        Assert.Contains("13a=6000", draft);
        await TransferDraft("additional", draft);
    }

    [Fact]
    public async Task ResidentCalculationReconcilesPublishedCaliforniaExampleAndRequiresFreshIncome()
    {
        await OwnerCase();
        await Enter("filing joint", "wages 140000", "states CA", "state CA resident", "resident CA 5000 2000 12000 100 20",
            "state CA paid 4900", "records checked");
        var output = await Say("form drafts");
        Assert.Contains("federal=140000 sub=5000 add=2000 agi=137000 deduction=12000 basis=125000 regular=4590", output);
        Assert.Contains("tax=4510 paid=4900 over=390 due=0", output);
        await TransferDraft("resident", output);
        Assert.Contains("clear", await Say("state CA tax 0"));
        await Enter("wages 115000", "records checked");
        Assert.Contains("resident CA", await Say("form drafts"));
        await Enter("resident CA 5000 2000 12000 100 20", "records checked");
        Assert.Contains("basis=100000 regular=2969", await Say("form drafts"));
        await Enter("resident CA clear", "records checked");
        Assert.Contains("state CA base", await Say("form drafts"));
    }

    [Theory]
    [InlineData("single", 50, 0)]
    [InlineData("single", 51, 1)]
    [InlineData("single", 100000, 5615)]
    [InlineData("head of household", 100000, 3549)]
    [InlineData("separate", 100000, 5615)]
    [InlineData("joint", 100001, 2970)]
    [InlineData("surviving spouse", 125000, 4590)]
    [InlineData("joint", 1100000, 100034)]
    public async Task CaliforniaTableAndRateScheduleBoundaries(string status, int income, int regular)
    {
        Assert.Equal(regular, ReturnFile.CaliforniaTax(status, income, 2026));
        if (status == "separate") return;
        await OwnerCase();
        await Enter("filing " + status, "wages " + income, "states CA", "state CA resident",
            "resident CA 0 0 0 0 0", "state CA paid 0", "records checked");
        string output = await Say("form drafts");
        Assert.Contains($"basis={income} regular={regular}", output);
        if (income > 1000000) Assert.Contains("health=1000", output);
    }

    [Fact]
    public async Task OtherResidentCalculationsRequireIndependentLiabilityAndDoNotLeakAcrossStates()
    {
        await OwnerCase();
        await Enter("states NY CA", "state NY resident", "state CA nonresident", "resident NY 0 0 8000 0 0");
        int saved = Saved.Count();
        Assert.Contains("full-year", await Say("resident CA 0 0 0 0 0"));
        Assert.Equal(saved, Saved.Count());
        Assert.Contains("state NY tax", await Say("questions"));
        await Enter("state NY tax 2000", "state NY paid 2100", "state CA base 100", "state CA tax 12", "state CA paid 10", "records checked");
        var draft = await Say("form drafts");
        Assert.Contains("NY resident resident STATE federal=50000", draft);
        Assert.Contains("CA nonresident reviewed STATE basis=100 tax=12 paid=10 over=0 due=2", draft);
    }

    [Fact]
    public async Task RegularCaliforniaLlcChargesRequireRecalculationWhenSourcedRevenueChanges()
    {
        await Enter("business 2026 north", "entity partnership", "states CA", "state CA nexus", "state CA activity llc",
            "state CA revenue 499999.50", "llctax calculate", "state CA paid 3000", "review owners",
            "receipts 40000", "returns 0", "cogs 0", "other 0", "expenses 20000", "guaranteed 0",
            "depreciation 0", "partner east 10000 0", "partner west 10000 0", "records checked");
        var draft = await Say("form drafts");
        Assert.Contains("revenue=500000 annual=800 fee=2500 tax=3300 paid=3000 over=0 due=300", draft);
        await TransferDraft("llc", draft);
        await Enter("state CA revenue 249999", "records checked");
        Assert.Contains("llctax", await Say("form drafts"));
        await Enter("llctax calculate", "records checked");
        Assert.Contains("annual=800 fee=0 tax=800 paid=3000 over=2200", await Say("form drafts"));
        await Enter("llctax clear", "state CA activity partnership");
        Assert.DoesNotContain("annual=800", await Say("form drafts"));
    }
}
