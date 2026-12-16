using System.Text.Json;

namespace CSweet.Agent.Finance.TaxPrep.Tests;

public partial class IntakeTests
{
    private static string SocialChoice(string question, string owners)
    {
        var row = Assert.Single(question.Split('\n'), line => line.StartsWith("Schedule SE jobs · "));
        var items = row.Trim().Split(' ');
        Assert.Matches("^[0-9a-f]{16}$", items[5]);
        return $"se wages 2025 {items[5]} {owners}";
    }

    private async Task SocialPhoto(char digest, int wages, decimal? socialWages, decimal? socialTips)
    {
        Vision(JsonSerializer.Serialize(new
        {
            form = "W-2", taxYear = 2025, wages, withheld = 6000, socialWages, socialTips,
            states = new[] { new { code = "CA", wages, withheld = 1800 } }, unclear = false
        }));
        var id = Guid.NewGuid();
        var reply = await Say("read w2", id, [Image(id, digest)]);
        Assert.Contains("Proposal only", reply);
        await Enter("confirm w2");
    }

    private async Task<string> EmploymentQuestion(int count, int withholding = 6000)
    {
        await Enter("states CA", "state CA resident", "interest 0", "other 0", "profit 0", "adjustments 0",
            "itemized 0", "extra 0", "credits 0", $"payments {count * withholding} 0 0 0", "review none",
            "interview", $"jobs {count}", "properties 0", "k1s 2");
        foreach (var (key, amount) in new[] { ("north primary", 15000), ("south spouse", 14000) })
            await Enter($"k1 {key} 1065 {amount} 0 0 {amount}", $"k1 {key} treatment nonpassive passive", $"k1 {key} confirm");
        var question = await Say("interview");
        Assert.EndsWith("Next field · sswages", question);
        return question;
    }

    [VisionFact]
    [Trait("Inference", "Live")]
    public async Task LiveScheduleSeUsesCoveredPayRatherThanBoxOne()
    {
        await Enter("personal 2025", "filing joint");
        var (id, image) = await RegisterLiveFixture(2025, tips: true);
        var proposal = await Say("[personal 2025] read w2", id, [image], messageId: id);
        Assert.Contains("box 1 160,000.00", proposal);
        Assert.Contains("box 3 164,000.00 USD · box 7 5,000.00 USD", proposal);
        await Enter("confirm w2");
        var assignment = await EmploymentQuestion(1, 16500);
        await Enter(SocialChoice(assignment, "p"));
        var amounts = Case("personal-2025").GetProperty("amounts");
        Assert.Equal(160000, amounts.GetProperty("wages").GetDecimal());
        Assert.Equal(169000, amounts.GetProperty("sswages").GetDecimal());
        Assert.Equal(0, amounts.GetProperty("spousewages").GetDecimal());
        // Only 7,100 of wage base remains for this person's 15,000 K-1.
        // Primary SE 880 + 402. Spouse SE 1,603 + 375.
        Assert.Contains("Estimated Schedule SE 3,260.00", await Say("draft"));
    }

    [Fact]
    public async Task ScheduleSeAssignsThreeReviewedJobsToTwoFilersOnce()
    {
        await Enter("personal 2025", "filing joint");
        await SocialPhoto('A', 30000, 31900.20m, 100);
        await SocialPhoto('B', 40000, 41000, 0);
        await SocialPhoto('C', 50000, 48990.30m, 10);
        var question = await EmploymentQuestion(3);
        await TransferDraft("social-assignment25", question);
        var command = SocialChoice(question, "psp");
        var before = Saved.Count();
        foreach (var wrong in new[] {command[..^1], command + "p", command.Replace("psp", "p1p"), command.Replace("2025", "2026")})
            Assert.Contains("No change", await Say(wrong));
        Assert.Equal(before, Saved.Count());
        var delivery = Guid.NewGuid();
        await Say(command, delivery);
        await Say(command, delivery);
        Assert.Contains("No change", await Say(command));
        Assert.Equal(before + 1, Saved.Count());
        var amounts = Case("personal-2025").GetProperty("amounts");
        Assert.Equal(81001m, amounts.GetProperty("sswages").GetDecimal());
        Assert.Equal(41000m, amounts.GetProperty("spousewages").GetDecimal());
        Assert.Equal(120000m, amounts.GetProperty("wages").GetDecimal());
    }

    [Fact]
    public async Task ScheduleSeStopsDoubleUseOfOneStatementAndRecovers()
    {
        await Enter("personal 2025", "filing joint");
        await SocialPhoto('A', 120000, 120000, 0);
        var approval = SocialChoice(await EmploymentQuestion(1), "p");
        await Enter("sswages 120000", "spousewages 1");
        Assert.Contains("need at least 2 W-2s", await Say("interview"));
        Assert.Contains("No change", await Say(approval));
        Assert.DoesNotContain("CA-E/", await Say("official forms"));
        await Enter("spousewages 0");
        Assert.DoesNotContain("need at least", await Say("interview"));
        Assert.Equal(120000m, Case("personal-2025").GetProperty("amounts").GetProperty("sswages").GetDecimal());
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData(120000, null)]
    [InlineData(176100, 1)]
    public async Task ScheduleSeCannotInferCoveredPayFromBoxOne(int? wages, int? tips)
    {
        await Enter("personal 2025", "filing joint");
        await SocialPhoto('A', 120000, wages, tips);
        Assert.DoesNotContain("Schedule SE jobs ·", await EmploymentQuestion(1));
        await Enter("sswages 0", "spousewages 122000");
        Assert.Equal(122000m, Case("personal-2025").GetProperty("amounts").GetProperty("spousewages").GetDecimal());
    }

    [Fact]
    public async Task ScheduleSeRequiresFreshReviewAfterReplacingAJob()
    {
        await Enter("personal 2025", "filing joint");
        await SocialPhoto('A', 120000, 130000, 0);
        var option = SocialChoice(await EmploymentQuestion(1), "s");
        var replacement = await Say("w2 replace 1 2025 120000 6000 CA 120000 1800");
        Assert.Contains("No change", await Say(option));
        await Enter(WageConsent(replacement), "states CA", "payments 6000 0 0 0");
        Assert.Contains("No change", await Say(option));
        Assert.False(Case("personal-2025").GetProperty("amounts").TryGetProperty("spousewages", out _));
    }
}
