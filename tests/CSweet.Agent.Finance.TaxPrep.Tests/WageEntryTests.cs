using CSweet.Agent.SDK;

namespace CSweet.Agent.Finance.TaxPrep.Tests;

public partial class IntakeTests
{
    private static string WageConsent(string proposal, bool duplicate = false)
    {
        Assert.Contains("Proposal only.", proposal);
        string command = proposal.Split("Next field · ")[^1].Trim();
        Assert.Matches(duplicate ? "^confirm distinct w2 [a-p]{16}$" : "^confirm w2 [a-p]{16}$", command);
        Assert.Contains($"Use “{command}” to accept.", proposal);
        return command;
    }

    [Fact]
    public async Task WageEntryRecoversFailedPhotoCorrectsTwoJobsAndProducesCaliforniaForms()
    {
        await Say("[personal 2025] interview");
        await Enter("states CA", "filing single", "jobs 2", "properties 0", "k1s 0");
        Vision(Boxes(2025, unclear: true));
        var id = Guid.NewGuid();
        string failed = await Say("read w2", id, [Image(id)]);
        Assert.Contains("No amounts changed", failed);
        Assert.DoesNotContain("K-1s with the preview", failed);
        Assert.EndsWith("Next field · upload", failed);
        await TransferDraft("entry-upload25", failed);

        var first = await Say("[personal 2025] w2 enter 2025 41000.36 500.29 CA 41000.36 150.25");
        await TransferDraft("entry-approval25", first);
        var accept = Guid.NewGuid();
        string approval = WageConsent(first);
        await Say(approval, accept);
        int writes = Saved.Count();
        await Say(approval, accept);
        Assert.Equal(writes, Saved.Count());
        Assert.Single(Case("personal-2025").GetProperty("confirmedW2").EnumerateArray());

        Vision(Boxes(2025));
        var another = Guid.NewGuid();
        Assert.EndsWith("Next field · confirm w2", await Say("read w2", another, [Image(another, 'B')]));
        var fix = await Say("w2 correct 2025 34000.36 500.29 CA 34000.36 150");
        var confirmFix = WageConsent(fix);
        writes = Saved.Count();
        Assert.Equal(confirmFix, WageConsent(await Say("confirm w2")));
        Assert.Equal(confirmFix, WageConsent(await Say(approval)));
        Assert.Equal(confirmFix, WageConsent(await Say("review w2s")));
        Assert.Equal(writes, Saved.Count());
        await Enter(confirmFix);
        var retry = Guid.NewGuid();
        Assert.Contains("Already confirmed", await Say("read w2", retry, [Image(retry, 'B')]));
        string review = await Say("review w2s");
        Assert.Contains("W-2 2 · Reviewed entry", review);
        await TransferDraft("entry-replace25", review);
        await Enter("state CA resident", "interest 0", "other 0", "profit 0", "adjustments 0", "itemized 0",
            "extra 0", "credits 0", "payments 1000.58 0 0 0", "review none",
            "resident CA standard 0", "state CA paid 300.25", "records checked");
        Assert.Contains("CA-W2/1", await Say("form drafts"));
        var change = await Say("w2 replace 2 2025 34000.36 500.29 CA 34000.36 150.25");
        Assert.Contains("Replace W-2 2. Previous amounts", change);
        Assert.DoesNotContain("Possible duplicate", change);
        Assert.DoesNotContain("CA-W2/1", await Say("form drafts"));
        await Enter(WageConsent(change));
        Assert.DoesNotContain("CA-W2/1", await Say("form drafts"));
        await Enter("states CA", "payments 1000.58 0 0 0", "resident CA standard 0",
            "state CA paid 300.50", "records checked");
        string final = await Say("form drafts");
        Assert.Contains("CA-W2/1 0 41000.36,500.29,41000.36,150.25 34000.36,500.29,34000.36,150.25", final);
        Assert.Contains("status=1 1a=75001 1z=75001 2b=0 8=0 9=75001", final);
        Assert.Contains("wages=75001 withheld=301", final);
        Assert.Equal(2, Calls(PlatformCapabilities.LlmChatStream).Count());
        await TransferDraft("entry-final25", final);
    }

    [Fact]
    public async Task WageEntry2026RejectsStaleConsentAndRequiresDistinctFormsWithoutVision()
    {
        await Say("[personal 2026] interview");
        await Enter("filing single", "states none", "jobs 2");
        string first = WageConsent(await Say("w2 enter 2026 10000 1000 none"));
        var newReading = await Say("w2 correct 2026 50000 6000 none");
        string changed = WageConsent(newReading);
        Assert.NotEqual(first, changed);
        int count = Saved.Count();
        await Say(first);
        Assert.Equal(count, Saved.Count());
        await Enter(changed);
        string duplicate = await Say("w2 enter 2026 50000 6000 none");
        Assert.Contains("Possible duplicate", duplicate);
        string approve = WageConsent(duplicate, true);
        count = Saved.Count();
        await Say(approve.Replace("distinct ", ""));
        Assert.Equal(count, Saved.Count());
        await Enter(approve, "w2 replace 1 2026 75000 8000 none", "discard w2");
        Assert.Equal(100000m, Case("personal-2026").GetProperty("amounts").GetProperty("wages").GetDecimal());
        await Enter("interest 0", "other 0", "profit 0", "adjustments 0", "itemized 0", "extra 0", "credits 0", "review none");
        Assert.Contains("W2-2026|single|2\n50000.00|6000.00\n50000.00|6000.00", (await Say("1040 worksheet")).ReplaceLineEndings("\n"));
        Assert.Empty(Calls(PlatformCapabilities.LlmChatStream));
    }

    [Fact]
    public async Task WageEntryRejectsMalformedCrossYearOrBusinessAmounts()
    {
        await Enter("personal 2025");
        int count = Saved.Count();
        foreach (string args in new[] { "enter 2026 1 0 none", "enter 2025 1 0 ZZ 1 0", "enter 2025 1 0 CA",
            "enter 2025 1 0 CA 1 0 NY 1 0", "enter 2025 1 0.123 none", "enter 2025 1e5 0 none",
            "enter 2025 -1 0 none", "replace 1 2025 1 0 none", "correct 2025 1 0 none" })
            await Say("w2 " + args);
        Assert.Equal(count, Saved.Count());
        await Enter("business 2025");
        Assert.Contains("personal case", await Say("w2 enter 2025 1 0 none"));
        Assert.Empty(Calls(PlatformCapabilities.LlmChatStream));
    }
}
