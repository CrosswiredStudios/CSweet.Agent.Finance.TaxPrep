namespace CSweet.Agent.Finance.TaxPrep.Tests;

public partial class IntakeTests
{
    // Only non-identifying, numeric inputs from the IRS's public 2026 scenarios.
    // These are local line checks. They never connect to ATS.
    [Fact]
    public async Task IndividualScenarioFiveCarriesWageAndPaymentLinesOnceAcrossRestart()
    {
        // https://www.irs.gov/pub/irs-efile/1040-mef-ats-scenario-5-09222026.pdf p.4
        await OwnerCase();
        await Enter("wages 50510", "payments 10268 0 0 0", "records checked");
        var draft = await Say("form drafts");
        Assert.Contains("11b=50510 12e=16100", draft);
        Assert.Contains("15=34410 16=3883", draft);
        Assert.Contains("25a=10268 25b=0 25c=0 25d=10268 26=0 28=0 33=10268 34=6385", draft);
        await TransferDraft("wage-lines", draft);
        await Enter("payments 10268 212 103 2400", "records checked");
        Assert.Contains("25d=10583 26=2400 28=0 33=12983 34=9100", await Say("form drafts"));
        await Enter("wages 55000", "records checked");
        Assert.Contains("payments", await Say("form drafts"));
        Assert.Contains("Estimate withheld", await Say("draft"));
        await Enter("paid 5000", "records checked");
        var revised = await Say("form drafts");
        Assert.DoesNotContain("25d=", revised);
        Assert.Contains("33=5000", revised);
    }

    [Fact]
    public async Task ConfirmedWagesRequirePaymentReconciliationAcrossCorrections()
    {
        await OwnerCase();
        var id = Guid.NewGuid();
        Vision(Boxes());
        await Say("read w2", id, [Image(id)]);
        await Enter("confirm w2", "payments 6000 200 0 700");
        int saved = Saved.Count();
        Assert.Contains("differs", await Say("payments 7000 200 0 700"));
        Assert.Equal(saved, Saved.Count());
        Assert.Contains("25d 6,200.00 USD", await Say("draft"));
        await Enter("clear w2s", "records checked");
        Assert.Contains("payments", await Say("questions"));
        Assert.DoesNotContain("25d 6,200.00", await Say("draft"));
    }

    [Fact]
    public async Task PartnershipScenarioTwoReconcilesExpenseStatementAndThreeCapitalAccounts()
    {
        // https://www.irs.gov/pub/irs-wi/ty26-f1065-ats-scenario02.pdf pp.2–3,7,9–11
        await Enter("business 2026 boats", "entity partnership", "states none", "review owners",
            "receipts 435,300,387", "returns 0", "other 0", "cogs 0", "expenses 52122551", "guaranteed 0",
            "depreciation 0", "deductions legal=26124657 bank=6022367 professional=10421080 insurance=9554447",
            "partner alpha 114,953,351 0", "partner beta 153,271,134 0", "partner gamma 114,953,351 0",
            "partner alpha capital 741958 0 125187 0 42300", "partner beta capital 1189277 0 0 -87834 1650",
            "partner gamma capital 741958 0 125187 0 42300", "records checked");
        var reply = await Say("[business 2026 boats] form drafts");
        Assert.Contains("8=435300387 10=0 16c=0 22=52122551 23=383177836 K1=383177836", reply);
        Assert.Contains("21=52122551", reply);
        Assert.Contains("Legal and accounting · 26,124,657.00 USD", reply);
        Assert.Equal(2, reply.Split("L6=824845").Length - 1);
        Assert.Contains("L4=-87834 L5=1650 L6=1099793", reply);
        Assert.Equal(reply, await Say("form drafts"));
        await TransferDraft("member-lines", reply);
        var saved = Saved.Count();
        foreach (var invalid in new[] { "deductions bank=1 bank=2", "deductions 10=500", "deductions 16c=150",
                     "partner beta 153271134 0", "partner beta 30000 0", "receipts 435300387" })
            await Say(invalid);
        Assert.Equal(saved, Saved.Count());
        await Enter("expenses 52122550", "records checked");
        Assert.Contains("deductions", await Say("form drafts"));
        Assert.Contains("Estimate withheld", await Say("draft"));
        Assert.Empty(documents);
        Assert.Empty(deliveries);
    }

    [Fact]
    public async Task ItemizationLocksEntityUntilClearedAndEnablesLineTenWithoutAnAlias()
    {
        await Enter("business 2026", "entity partnership", "deductions bank=200");
        var saved = Saved.Count();
        Assert.Contains("mix tax treatments", await Say("entity c corp"));
        Assert.Equal(saved, Saved.Count());
        Assert.Contains("guaranteed", await Say("questions"));
        await Enter("deductions clear", "entity c corp");
        Assert.DoesNotContain("Bank fees", await Say("draft"));
        Assert.DoesNotContain("guaranteed", await Say("questions"));
    }

    [Fact]
    public async Task SplitPaymentsReconcileToTheReturnWithoutDoubleCountingLineTen()
    {
        await Enter("business 2026 sample", "entity partnership", "states none", "review owners", "receipts 40000",
            "returns 0", "cogs 5000", "other 0", "expenses 12000", "depreciation 3000", "guaranteed 500",
            "partner alpha 12000 300 100", "partner beta 8000 75 25", "deductions 9=5000 13=6000 bank=500", "records checked");
        var output = await Say("form drafts");
        Assert.Contains("22=15000 23=20000", output);
        Assert.Contains("21=500 K4a=375 K4b=125", output);
        Assert.Contains("K1 1=12000 4c=400 4a=300 4b=100", output);
        await TransferDraft("split-lines", output);
        await Enter("partner beta 8000 100", "records checked");
        Assert.DoesNotContain("K4a=", await Say("form drafts"));
        await Enter("deductions clear", "records checked");
        Assert.DoesNotContain("21=500", await Say("form drafts"));
    }
}
