using System.Text.Json;
using System.Text.RegularExpressions;

namespace CSweet.Agent.Finance.TaxPrep.Tests;

public partial class IntakeTests
{
    private JsonElement PersonalShares => Case("personal-2025").GetProperty("interests");

    private async Task<string> PreviewMember(string company, string owner, string member, bool export = false)
    {
        var key = $"k1 {company} {owner}";
        var before = PersonalShares.GetRawText();
        var preview = await Say($"{key} preview {member}");
        Assert.Contains("Preview only", preview);
        Assert.Equal(before, PersonalShares.GetRawText());
        Assert.DoesNotContain("member " + (member == "alpha" ? "beta" : "alpha"), preview);
        var command = Regex.Match(preview, key + " import " + member + " [a-p]{16}").Value;
        Assert.NotEmpty(command);
        Assert.EndsWith("Next field · " + command, preview);
        if (export)
        {
            Assert.Contains("Box 19 · cash F 3,600.00 USD · debt reduction D 120.00 USD · total 3,720.00 USD", preview);
            Assert.Contains("Match LLC member copies", preview);
            await TransferDraft($"import-{company}25", preview);
        }
        return command;
    }

    [Fact]
    public async Task MemberImport2025RechecksAccessAndRecipientAcrossRestart()
    {
        await AnnualTaxCase("north", 3000);
        await Enter("personal 2025", "interview", "filing single", "states CA");
        Assert.Contains("joint", await Say("k1 north spouse preview alpha"));
        Assert.Contains("No reviewed match", await Say("k1 north primary preview gamma"));
        await Enter("filing joint");
        var import = await PreviewMember("north", "primary", "beta");
        int writes = Saved.Count();
        authorized = false;
        Assert.Contains("current CEO", await Say("k1 north primary preview beta"));
        Assert.Contains("current CEO", await Say(import));
        authorized = true;
        Assert.Contains("outdated", await Say(import.Replace("primary", "spouse")));
        Assert.Contains("outdated", await Say(import.Replace("beta", "alpha")));
        Assert.Equal(writes, Saved.Count());
        Assert.Empty(PersonalShares.EnumerateObject());
        var turn = Guid.NewGuid();
        Assert.Contains("Imported one unconfirmed", await Say(import, turn));
        Assert.Contains("turn was recorded", await Say(import, turn));
        Assert.Contains("already imported", await Say(import));
        Assert.Contains("other filer", await Say("k1 north spouse preview beta"));
        Assert.Equal(writes + 1, Saved.Count());
        var item = Assert.Single(PersonalShares.EnumerateObject());
        Assert.Equal("north primary", item.Name);
        Assert.Equal(8000m, item.Value.GetProperty("ordinary").GetDecimal());
        Assert.Equal(320m, item.Value.GetProperty("annualTaxShare").GetDecimal());
        Assert.Equal("beta", item.Value.GetProperty("link").GetProperty("member").GetString());
        Assert.Contains("came from the LLC", await Say("k1 north primary caannual 0"));
        await Enter(await PreviewMember("north", "spouse", "alpha"));
        Assert.Equal(2, PersonalShares.EnumerateObject().Count());
        Assert.Equal(480m, PersonalShares.GetProperty("north spouse").GetProperty("annualTaxShare").GetDecimal());
        Assert.Empty(documents);
        Assert.Empty(deliveries);
    }

    [Fact]
    public async Task MemberImport2025ReplacesOnlyTheCorrectedK1AndReopensReturns()
    {
        var original = await AnnualTaxHousehold(importMembers: true);
        Assert.Contains("|annual=480,480", original);
        await Enter("[business 2025 north] state CA annualtax 0");
        Assert.True(PersonalShares.GetProperty("north primary").GetProperty("link").GetProperty("stale").GetBoolean());
        Assert.False(PersonalShares.GetProperty("north primary").GetProperty("confirmed").GetBoolean());
        Assert.True(PersonalShares.GetProperty("south spouse").GetProperty("confirmed").GetBoolean());
        Assert.False(Case("personal-2025").GetProperty("recordsChecked").GetBoolean());
        Assert.Contains("No reviewed match", await Say("[personal 2025] k1 north primary preview alpha"));
        Assert.DoesNotContain("CA-E/", await Say("[personal 2025] official forms"));
        Assert.Contains("another review", await Say("[personal 2025] k1 north primary confirm services"));
        await Enter("[business 2025 north] records checked", "[personal 2025] interview");
        Assert.EndsWith("Next field · k1 north primary preview alpha", await Say("interview"));
        var command = await PreviewMember("north", "primary", "alpha");
        await Enter(command);
        Assert.Equal(2, PersonalShares.EnumerateObject().Count());
        await Enter("k1 north primary treatment nonpassive passive", "k1 north primary confirm services",
            "qbi simplified 0 10940 11011", "qbi confirm", "family 2 0", "family earned 146951", "family confirm",
            "resident CA standard 2", "records checked");
        var corrected = await Say("official forms");
        Assert.Contains("|annual=0,480", corrected);
        Assert.Contains("federal=171951 sub=0 add=480 agi=172431", corrected);
        await Enter("[business 2025 north] forget this case");
        Assert.DoesNotContain("CA-E/", await Say("[personal 2025] official forms"));
        await Enter("[personal 2025] k1 north primary remove");
        Assert.Single(PersonalShares.EnumerateObject());
    }

    [Fact]
    public async Task MemberImport2025PreservesLossAndRequiresSeparateBasisAndPassiveReview()
    {
        await LossCase(120000, 2, 2);
        await Enter("rental loft interest 5000", "rental loft confirm");
        await LossCompany("elm");
        await Enter("deductions 13=49200 14=800", "state CA annualtax 800",
            "partner alpha se 0 18000", "partner beta se -8000 12000", "records checked");
        var llc = await Say("official forms");
        Assert.Contains("|annual=480,320", llc);
        await Enter("[personal 2025] k1 north primary 1065 3000 0 0 0",
            "k1 north primary treatment passive passive", "k1 north primary confirm");
        var approval = await PreviewMember("elm", "spouse", "alpha");
        await Enter("personal 2025");
        Assert.EndsWith("Next field · k1 elm spouse losses", await Say(approval));
        Assert.Contains("Review each allowed loss", await Say("k1 elm spouse confirm"));
        Assert.EndsWith("Next field · k1 elm spouse confirm linked",
            await Say("k1 elm spouse basis 7000 2000 0 0 passive separate"));
        await Enter("k1 elm spouse confirm");
        var review = await Say("passive");
        Assert.Contains("net Schedule CA addition 0.00", review);
        await Enter(ConfirmPlan(review), "rental birch confirm", "qbi none", "family 2 0",
            "family earned 120000", "family confirm", "resident CA standard 2", "state CA paid 1800", "records checked");
        var home = await Say("official forms");
        Assert.Contains("|basis=elm:spouse:12000:7000:2000:0:0:1520:10000:0:480:0,0|annual=480,0", home);
        Assert.Contains("federal=105000 sub=0 add=0 agi=105000", home);
        await Enter("k1 elm spouse remove");
        Assert.DoesNotContain("CA-E/", await Say("official forms"));
        Assert.Single(PersonalShares.EnumerateObject());
    }

    [Fact]
    public async Task MemberImport2025RejectsOutdatedCancelledAndManualOverwrites()
    {
        await AnnualTaxCase("north", 3000);
        await Enter("personal 2025", "interview", "filing joint", "states CA");
        var first = await PreviewMember("north", "primary", "alpha");
        Assert.EndsWith("Next field · k1 north primary preview alpha", await Say("interview"));
        Assert.Contains("preview for north primary is waiting", await Say("official forms"));
        Assert.Contains("preview for north primary is waiting", await Say("records checked"));
        Assert.Contains("k1 cancel", await Say("k1 north primary 1065 123 0 0 0"));
        await Enter("k1 cancel");
        Assert.Contains("outdated", await Say(first));
        var second = await PreviewMember("north", "primary", "alpha");
        await Enter("[business 2025 north] state CA annualtax 0", "records checked");
        Assert.Contains("outdated", await Say("[personal 2025] " + second));
        await Enter("[personal 2025] k1 north primary 1065 777 0 0 0");
        Assert.Contains("different entry", await Say("k1 north primary preview alpha"));
        Assert.Equal(777m, PersonalShares.GetProperty("north primary").GetProperty("ordinary").GetDecimal());
        await Enter("personal 2026", "filing joint", "states CA");
        Assert.Contains("personal 2025", await Say("k1 north primary preview alpha"));
        var oldChat = chat;
        chat = Guid.NewGuid();
        await Enter("personal 2025", "interview", "filing joint", "states CA");
        Assert.Contains("No reviewed match", await Say("k1 north primary preview alpha"));
        chat = oldChat;
    }
}
