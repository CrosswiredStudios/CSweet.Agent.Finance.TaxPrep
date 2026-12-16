namespace CSweet.Agent.Finance.TaxPrep.Tests;

public partial class IntakeTests
{
    [Fact]
    public async Task WithholdingReviewCombinesBothJobsAndRejectsStaleApprovals()
    {
        await Enter("personal 2025", "interview", "filing joint", "jobs 2", "properties 0", "k1s 0");
        var entry = await Say("w2 enter 2025 41000.36 500.29 CA 41000.36 150.25");
        await Enter(WageConsent(entry));
        entry = await Say("w2 enter 2025 34000.36 700.21 CA 34000.36 200.35");
        await Enter(WageConsent(entry), "states CA", "state CA resident", "interest 0", "other 0",
            "profit 0", "adjustments 0", "itemized 0", "extra 0");
        var question = await Say("credits 0");
        const string federal = "payments only 2025 federal 1200.50";
        Assert.Contains("W-2 payments only · " + federal, question);
        Assert.EndsWith("Next field · payments", question);
        await TransferDraft("two-job-federal25", question);
        int writes = Saved.Count();
        foreach (var wrong in new[] { "payments only 2025 ca 350.60", "payments only 2025 federal 1200.51",
                                      "payments only 2026 federal 1200.50" })
            Assert.Contains("No change", await Say(wrong));
        Assert.Equal(writes, Saved.Count());
        Guid approval = Guid.NewGuid();
        await Say(federal, approval);
        await Say(federal, approval);
        Assert.Equal(writes + 1, Saved.Count());
        Assert.Equal(1200.50m, Case("personal-2025").GetProperty("payments").GetProperty("wages").GetDecimal());

        await Enter("review none");
        var state = await Say("resident CA standard 0");
        const string california = "payments only 2025 ca 350.60";
        Assert.Contains("W-2 payments only · " + california, state);
        await TransferDraft("two-job-ca25", state);
        await Enter(california);
        Assert.Equal(350.60m, Case("personal-2025").GetProperty("states").GetProperty("CA")
            .GetProperty("lines").GetProperty("paid").GetDecimal());
        await Enter("payments 1200.50 0 0 300 10", "state CA payments 200 0 50");
        var before = Case("personal-2025").GetRawText();
        Assert.Contains("No change", await Say(california));
        Assert.Contains("No change", await Say(federal));
        Assert.Equal(before, Case("personal-2025").GetRawText());
    }

    [Fact]
    public async Task WithholdingReviewRequiresFreshAmountsAfterCorrectingAPhoto()
    {
        await Enter("personal 2025", "interview", "filing joint", "jobs 1", "properties 0", "k1s 0");
        Vision("""{"form":"W-2","taxYear":2025,"wages":41000,"withheld":500,"states":[{"code":"CA","wages":41000,"withheld":100}],"unclear":false}""");
        var id = Guid.NewGuid();
        await Say("read w2", id, [Image(id)]);
        await Enter("confirm w2", "states CA", "state CA resident", "interest 0", "other 0",
            "profit 0", "adjustments 0", "itemized 0", "extra 0");
        var question = await Say("credits 0");
        var old = question.Split("W-2 payments only · ")[1].Split('\n')[0].Trim();
        var edit = await Say("w2 replace 1 2025 41000 123.45 CA 41000 100");
        Assert.Contains("No change", await Say(old));
        await Enter(WageConsent(edit));
        Assert.Contains("No change", await Say(old));
        Assert.EndsWith("Next field · states", await Say("interview"));
        Assert.Contains("payments only 2025 federal 123.45", await Say("states CA"));
        await Enter("payments only 2025 federal 123.45");
        Assert.Equal(123.45m, Case("personal-2025").GetProperty("payments").GetProperty("wages").GetDecimal());
    }
}
