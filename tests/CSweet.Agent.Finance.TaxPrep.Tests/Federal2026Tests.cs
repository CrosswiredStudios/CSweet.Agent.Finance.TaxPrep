namespace CSweet.Agent.Finance.TaxPrep.Tests;

public partial class IntakeTests
{
    [Theory]
    [InlineData(100000, "25,000.00", "12,500.00", "10,000.00", "4,500.00")]
    [InlineData(100001, "25,000.00", "12,500.00", "9,800.00", "4,499.94")]
    [InlineData(150999, "25,000.00", "12,500.00", "0.00", "1,440.06")]
    [InlineData(151000, "24,900.00", "12,400.00", "0.00", "1,440.00")]
    [InlineData(500000, "0.00", "0.00", "0.00", "0.00")]
    public async Task AdditionalDeductionsRequireQualifiedAmountsAndApplyDifferentRounding(int income, string tips, string overtime, string interest, string senior)
    {
        foreach (var input in new[]{"personal 2026","states none","filing single",$"wages {income}","interest 0","other 0",
            "profit 0","adjustments 0","itemized 19000","extra 0","credits 0","paid 0","review senior tips overtime vehicle charity"})
            await Say(input);
        Assert.Contains("Estimate withheld", await Say("draft"));
        Assert.Contains("whole count", await Say("aged 2"));
        foreach (var input in new[] { "magiadds 0", "tips 26000", "overtime 13000", "carinterest 11000", "aged 1", "enhanced 1", "cashgifts 3000" })
            await Say(input);
        var draft = await Say("draft");
        Assert.Contains($"Tips {tips} USD, overtime {overtime} USD, vehicle interest {interest} USD, enhanced senior {senior} USD", draft);
        Assert.Contains("Standard option 19,150.00", draft);
        Assert.Contains("Using standard", draft);
        await Say("review none");
        Assert.DoesNotContain("Additional deductions", await Say("draft"));
        await Say("review tips");
        Assert.Contains("Qualified tips", await Say("questions"));
    }

    [Fact]
    public async Task JointSeniorCountAndCharityDoNotLeakBetweenFilingStatuses()
    {
        foreach (var input in new[]{"personal 2026","states none","filing joint","wages 160000","interest 0","other 0","profit 0",
            "adjustments 0","itemized 39000","extra 0","credits 0","paid 0","review senior charity","aged 2","enhanced 2",
            "magiadds 0","cashgifts 5000"}) await Say(input);
        var draft = await Say("draft");
        Assert.Contains("Standard option 37,500.00", draft);
        Assert.Contains("Using itemized", draft);
        Assert.Contains("Additional deductions 10,800.00", draft);
        Assert.Contains("Taxable income 110,200.00", draft);
        await Say("filing single");
        Assert.Contains("Estimate withheld", await Say("draft"));
    }
}
