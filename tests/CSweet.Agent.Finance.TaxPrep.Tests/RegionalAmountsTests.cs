namespace CSweet.Agent.Finance.TaxPrep.Tests;

public partial class IntakeTests
{
    [Theory]
    [InlineData("CA", "joint", 125000, "4,590.24")]
    [InlineData("GA", "single", 100000, "4,990.00")]
    [InlineData("SC", "single", 120000, "5,286.00")]
    [InlineData("MS", "single", 10001, "0.04")]
    [InlineData("OH", "single", 26050, "0.00")]
    [InlineData("OH", "single", 26051, "332.03")]
    [InlineData("AR", "single", 94701, "3,136.00")]
    [InlineData("AR", "single", 97600, "3,519.00")]
    [InlineData("MA", "single", 1207750, "64,387.50")]
    [InlineData("NY", "single", 8500, "331.50")]
    [InlineData("WV", "single", 25000, "632.50")]
    [InlineData("ND", "head of household", 66400, "0.00")]
    [InlineData("NE", "single", 14130, "452.60")]
    [InlineData("DC", "single", 60000, "3,500.00")]
    public async Task ResidentNumbersUseStateStatusAndStopAtAllocation(string code, string status, int basis, string expected)
    {
        foreach (var line in new[]{"personal 2026","filing single","states "+code,$"state {code} resident",
            $"state {code} filing {status}",$"state {code} base {basis}"}) await Say(line);
        Assert.Contains($"{status} rate check · {expected} USD", await Say("draft"));
        await Say($"state {code} part-year");
        Assert.DoesNotContain($"{status} rate check ·", await Say("draft"));
    }

    [Theory]
    [InlineData("NJ", 40000, "entire 50000", "2,600.00")]
    [InlineData("NJ", 40000, "entire 100000", "3,000.00")]
    [InlineData("NJ", 40000, "entire 100001", "3,600.00")]
    [InlineData("AK", 49000, "", "480.00")]
    [InlineData("NY", 5000001, "", "362,500.07")]
    [InlineData("NC", 500000, "", "10,000.00")]
    [InlineData("OH", 7000000, "", "2,600.00")]
    [InlineData("TX", 1000000, "activity retail", "3,750.00")]
    [InlineData("NV", 5000000, "activity professional", "1,810.00")]
    [InlineData("NV", 5000000, "activity 722", "1,940.00")]
    [InlineData("WA", 1000000, "activity service", "21,000.00")]
    public async Task CorporateAndReceiptsChecksRequireTheirOwnInputs(string code, int basis, string extra, string expected)
    {
        foreach (var line in new[] { "business 2026", "entity c corp", "states " + code, $"state {code} nexus", $"state {code} base {basis}" }) await Say(line);
        if (extra != "") Assert.DoesNotContain($"· {expected} USD", await Say("draft"));
        if (extra != "") await Say($"state {code} {extra}");
        if (code == "TX") await Say("state TX revenue 3000000");
        if (code == "WA") await Say("state WA prior 5000000");
        Assert.Contains("· " + expected + " USD", await Say("draft"));
        if (code == "TX")
        {
            await Say("state TX revenue 2650000");
            Assert.Contains("no-tax-due threshold", await Say("draft"));
        }
        Assert.Contains("settlement pending", await Say("draft"));
    }

    [Theory]
    [InlineData("CT", 56500, 40000, "1,550.00")]
    [InlineData("CT", 56501, 40000, "1,575.00")]
    [InlineData("CT", 205000, 200000, "11,340.00")]
    [InlineData("NY", 157650, 120000, "7,080.00")]
    [InlineData("NY", 26000000, 25000000, "2,725,000.00")]
    public async Task AgiMustBeSuppliedForRecapture(string code, int agi, int income, string expected)
    {
        foreach (var line in new[] { "personal 2026", "filing single", "states " + code, $"state {code} resident", $"state {code} base {income}" }) await Say(line);
        Assert.Contains("Confirm state AGI", await Say("draft"));
        await Say($"state {code} agi {agi}");
        Assert.Contains("recapture · " + expected + " USD", await Say("draft"));
    }

    [Theory]
    [InlineData("PR", "", "27,735.00", "22,200.00")]
    [InlineData("AS", "historical", "31,881.00", "30,050.00")]
    [InlineData("GU", "mirror", "21,398.00", "25,200.00")]
    [InlineData("MP", "mirror", "21,398.00", "25,200.00")]
    [InlineData("VI", "mirror", "21,398.00", "25,200.00")]
    public async Task TerritoryRequiresSeparateBasisAndPreservesFilingReview(string code, string mode, string personal, string corporate)
    {
        foreach (bool company in new[] { false, true })
        {
            foreach (var line in new[]{company?"business 2026":"personal 2026",company?"entity c corp":"filing single",
                "states "+code,$"state {code} "+(company?"nexus":"resident"),$"state {code} base 120000"}) await Say(line);
            if (mode != "")
            {
                Assert.Contains("Ordinary tax withheld", await Say("draft"));
                await Say($"state {code} code {mode}");
            }
            if (!company && code is "AS" or "MP") await Say($"state {code} wages 50000");
            if (company && code is "VI" or "PR") await Say($"state {code} surtaxbase 80000");
            var draft = await Say("draft");
            Assert.Contains("Federal calculation withheld", draft);
            Assert.Contains((company ? corporate : personal) + " USD", draft);
            if (code == "AS" && !company) Assert.Contains("1,000.00 USD", draft);
            if (code == "MP" && !company) Assert.Contains("4,000.00 USD", draft);
            if (code == "VI" && company) Assert.Contains("8,000.00 USD", draft);
            if (code == "PR" && company) Assert.Contains("Combined check · 26,700.00 USD", draft);
            Assert.Contains("settlement pending", draft);
        }
    }

    [Theory]
    [InlineData("NY nyc", "base 45000", "1,621.80")]
    [InlineData("IN 01", "base 50000", "800.00")]
    [InlineData("IN 92", "base 100000", "1,682.90")]
    [InlineData("IN 06", "q4 10000", "171.00")]
    [InlineData("MD 02", "base 60000", "1,644.00")]
    [InlineData("MD 11", "base 60000", "1,546.00")]
    [InlineData("MD 24", "base 60000", "1,350.00")]
    [InlineData("PA philly-resident", "first 30000", "2,167.80")]
    [InlineData("PA philly-nonresident", "first 30000", "1,988.00")]
    [InlineData("OH school-1234", "rate 1.5", "750.00")]
    public async Task LocalWorksheetStaysSeparateAcrossTurnsAndCases(string key, string line, string expected)
    {
        var prefix = "local " + key + " ";
        foreach (var command in new[] { "personal 2026", "filing single", "states " + key[..2], prefix + line }) await Say(command);
        if (key.StartsWith("PA"))
        {
            Assert.Contains(prefix + "second", await Say("questions"));
            await Say(prefix + "second 28000");
        }
        if (key.StartsWith("OH")) await Say(prefix + "base 50000");
        Assert.Contains("· " + expected + " USD", await Say("draft"));
        await Say(prefix + "tax 500");
        await Say(prefix + "paid 450");
        var draft = await Say("draft");
        Assert.Contains("Estimated balance due 50.00", draft);
        Assert.Contains("settlement pending", draft);
        await Say("business 2026");
        Assert.DoesNotContain("local worksheet", await Say("draft"));
        await Say("personal 2025");
        Assert.DoesNotContain("local worksheet", await Say("draft"));
    }
}
