namespace CSweet.Agent.Finance.TaxPrep.Tests;

public partial class IntakeTests
{
    [Theory]
    [InlineData("bank25","1200.25:120.10 799.75:79.90",2000,507,200,true)]
    [InlineData("bank-threshold25","1500",1500,612,0,false)]
    public async Task ConfirmedW2AndInterestReconcileTheTwoCreditLookupsAndPayments(
        string sample, string input, int total, int credit, int backup, bool schedule)
    {
        await Photo2025(60000, 6000);
        await Enter("interview", "jobs 1", "properties 0", "k1s 0");
        var prompt = await Say("bankinterest " + input);
        Assert.Contains("bankinterest confirm", prompt);
        Assert.Equal(schedule, prompt.Contains("Schedule B required"));
        if (schedule) await TransferDraft("interest-question25",prompt);
        Assert.DoesNotContain("CA-W2/", await Say("official forms"));
        await Enter("bankinterest confirm");
        if (backup != 0)
        {
            Assert.Contains("1099 withholding", await Say("questions"));
            await Enter($"payments 6000 {backup} 0 0");
        }
        await Enter("family 2 0", "family earned 60000", "family confirm", "eic eligible 2",
            "resident CA standard 2", "state CA paid 1800","records checked");
        var packet = await Say("[personal 2025] official forms");
        Assert.Contains("CA-INT/1 ", packet);
        Assert.Contains($"2b={total}", packet);
        Assert.Contains($"25b={backup}", packet);
        Assert.Contains($"27a={credit}", packet);
        Assert.Equal(packet, await Say("official forms"));
        await TransferDraft(sample,packet);
        foreach (var invalid in new[] { "100:101", "100:2:2", "12.001", "some bank", "0", string.Join(" ", Enumerable.Repeat("1",15)) })
        {
            await Say("bankinterest " + invalid);
            Assert.Equal(packet, await Say("official forms"));
        }
        await Enter("bankinterest 500");
        Assert.DoesNotContain("CA-INT/", await Say("official forms"));
        await Enter("bankinterest clear", "interest 0", "payments 6000 0 0 0", "family earned 60000",
            "family confirm", "eic eligible 2", "resident CA standard 2", "records checked");
        var restored = await Say("official forms");
        Assert.Contains("27a=928",restored);
        Assert.DoesNotContain("CA-INT/",restored);
    }

    [Theory]
    [InlineData(131499,11823)]
    [InlineData(131500,11828)]
    [InlineData(180000,22498)]
    public async Task WagePhotoUsesTheReviewedTableOrWorksheetAcrossTheBoundary(int wages, int tax)
    {
        await Photo2025(wages, 20000);
        await Enter("resident CA standard 0","state CA paid 1800","records checked");
        var packet = await Say("official forms");
        Assert.Contains("CA-W2/1",packet);
        Assert.Contains($"16={tax}",packet);
        await TransferDraft("high-"+wages+"-25",packet);
    }

    [Fact]
    public async Task InterestChangesRentalAllowanceAndInvalidatesPriorConsent()
    {
        await LossCase(120000,1,0);
        static string Command(string text) => System.Text.RegularExpressions.Regex.Match(text, @"passive confirm [0-9a-f]{12}").Value;
        var earlier = Command(await Say("passive"));
        Assert.NotEmpty(earlier);
        await Enter("bankinterest 2000", "bankinterest confirm");
        var updated = await Say("passive");
        Assert.Contains("Modified income 122,000.00",updated);
        Assert.Contains("Special allowance 14,000.00",updated);
        Assert.DoesNotContain(earlier,updated);
        Assert.Contains("Review the current amounts",await Say(earlier));
        await Enter(Command(updated), "rental birch confirm", "qbi none", "resident CA standard 0",
            "state CA paid 1800", "records checked");
        var packet = await Say("official forms");
        Assert.Contains("CA-INT/1 2000.00,0.00",packet);
        Assert.Contains("9=108000",packet);
        await TransferDraft("bank-loss25",packet);
    }

    [Fact]
    public async Task TwoEmployersKeepSourceCentsAcrossTheWorksheetBoundary()
    {
        await Enter("personal 2025","filing joint");
        foreach (var (digest, wages, withheld) in new[] { ('A',80000.25m,12000.25m), ('B',51499.25m,7999.25m) })
        {
            Vision(System.Text.Json.JsonSerializer.Serialize(new
            {
                form = "W-2", taxYear = 2025, wages, withheld,
                states = new[] { new { code = "CA", wages, withheld = 900.25m } }, unclear = false
            }));
            var id = Guid.NewGuid();
            Assert.Contains("Proposal only", await Say("read w2",id,[Image(id,digest)]));
            await Enter("confirm w2");
        }
        await Enter("states CA","state CA resident","interest 0","other 0","profit 0","adjustments 0",
            "itemized 0","extra 0","credits 0","payments 19999.50 0 0 0","review none",
            "resident CA standard 0","state CA paid 1800.50","records checked");
        var packet = await Say("official forms");
        Assert.Contains("CA-W2/1 0 80000.25,12000.25,80000.25,900.25 51499.25,7999.25,51499.25,900.25",packet);
        Assert.Contains("1a=131500 1z=131500",packet);
        Assert.Contains("15=100000 16=11828",packet);
        await TransferDraft("high-cents25",packet);
        await Enter("bankinterest 1500.25 500.25:120.50", "bankinterest confirm",
            "payments 19999.50 120.50 0 0", "family 2 0", "family earned 131499.50","family confirm",
            "resident CA standard 2", "records checked");
        var revised = await Say("official forms");
        Assert.Contains("2b=2001 8=0 9=133501",revised);
        Assert.Contains("25a=19999.5 25b=120.5 25c=0 25d=20120",revised);
        Assert.Contains("CA-INT/1",revised);
        await TransferDraft("bank-cents25",revised);
    }

    [Fact]
    public async Task WageTransferBlocksUnreviewedInterestAndAdditionalTaxes()
    {
        await Photo2025(180000,20000);
        await Enter("interest 1","resident CA standard 0","state CA paid 1800","records checked");
        Assert.DoesNotContain("CA-W2/",await Say("official forms"));
        await Enter("bankinterest 70000","bankinterest confirm","resident CA standard 0","records checked");
        var atThreshold = await Say("official forms");
        Assert.Contains("CA-W2/", atThreshold);
        Assert.DoesNotContain("8960 1=", atThreshold);
        await Enter("bankinterest 71000","bankinterest confirm","resident CA standard 0","records checked");
        Assert.DoesNotContain("CA-W2/",await Say("official forms"));
        Assert.Contains("Form 8960", await Say("questions"));
        await Enter("niit 0 0 0 0 0", "records checked");
        var limited = await Say("official forms");
        Assert.Contains("CA-W2/", limited);
        Assert.Contains("15=1000 16=1000 17=38", limited);
        Assert.Contains("S2 4=0 11=0 12=38 21=38", limited);
        Assert.DoesNotContain("8959 1=", limited);
        await TransferDraft("interest-surtax25", limited);
        await Enter("bankinterest 71001", "bankinterest confirm", "resident CA standard 0", "records checked");
        Assert.DoesNotContain("CA-W2/", await Say("official forms"));
    }
}
