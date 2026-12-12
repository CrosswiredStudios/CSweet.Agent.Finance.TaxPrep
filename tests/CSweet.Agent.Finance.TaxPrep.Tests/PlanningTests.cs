using System.Text.Json;
using CSweet.Agent.SDK;

namespace CSweet.Agent.Finance.TaxPrep.Tests;

public partial class IntakeTests
{
    [Fact]
    public async Task StateRateRowShowsDiscrepancyAndInvalidatesOnChange()
    {
        foreach (var line in new[]{"personal 2025","states OR","state OR resident","state OR base 42000",
            "state OR bracket 10000 250 4.75","state OR credits 50","state OR additional 30","state OR tax 1600"}) await Say(line);
        var report = await Say("draft");
        Assert.Contains("gives 1,770.00", report);
        Assert.Contains("tax 1,750.00", report);
        Assert.Contains("difference from reported liability of 150.00", report);
        await Say("state OR base 3000");
        Assert.DoesNotContain("rate row", await Say("draft"));
    }

    [Fact]
    public async Task PriorYearProfileAndMidyearMileageChangeNeverCarryAmountsOrGrants()
    {
        foreach (var line in new[]{"business 2025","states CA","entity sole proprietor","review vehicle",
            "receipts 73000","expenses 2000","miles1 1000","miles2 2000","actual 1780"}) await Say(line);
        Assert.Contains("Mileage 2,100.00", await Say("draft"));
        await Say("business 2026");
        var next = await Say("use prior profile");
        Assert.Contains("sole proprietor", next);
        Assert.DoesNotContain("73,000", next);
        Assert.DoesNotContain("Mileage 2,100.00", await Say("draft"));
        await Say("miles1 1000");
        await Say("miles2 2000");
        await Say("actual 1780");
        var draft = await Say("draft");
        Assert.Contains("Mileage 2,245.00", draft);
        Assert.Contains("difference 465.00", draft);
        Assert.DoesNotContain("73,000", draft);
        await Say("personal 2026");
        Assert.Contains("No matching", await Say("use prior profile"));
    }

    [Fact]
    public async Task ResearchRoutesToTheCaseEditionOnly()
    {
        Web("Publication 463 · Travel and Car Expenses · For use in preparing 2025 Returns");
        await Say("personal 2025");
        Assert.Contains("2025.US.p463", await Say("Can I deduct mileage?"));
        await Say("personal 2026");
        Assert.Contains("No substitute", await Say("research vehicle"));
        Assert.DoesNotContain("2026.US.p463", await Say("years"));
    }
}

public class ManifestTests
{
    [Fact]
    public async Task DeclaredGrantsPortraitAndAgencyHostsAgreeWithCode()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "CSweet.Agent.Finance.TaxPrep.slnx"))) root = root.Parent;
        Assert.NotNull(root);
        var path = Path.Combine(root.FullName, "csweet-plugin.json");
        var manifest = await AgentManifestLoader.LoadAsync(path, default);
        var agent = new TaxPreparer();
        Assert.Equal(agent.AgentId, manifest.Id);
        Assert.Equal(agent.Version, manifest.Version);
        Assert.Contains("assistant.converse.v1", manifest.Capabilities);
        using var data = JsonDocument.Parse(File.ReadAllBytes(path));
        var grants = data.RootElement.GetProperty("requires").EnumerateArray().Select(x => x.GetProperty("name").GetString()).ToArray();
        foreach (string name in new[]{PlatformCapabilities.AgentOperatingStateRead,PlatformCapabilities.AgentOperatingStateWrite,
            CommunicationCapabilities.ChatCreate,CommunicationCapabilities.ChatRead,CommunicationCapabilities.MessageSend,
            PlatformCapabilities.FinanceProfileRead,PlatformCapabilities.ArtifactRead,PlatformCapabilities.ArtifactCreate,
            PlatformCapabilities.ArtifactRequestAccess,ResearchCapabilities.Search,WebCapabilities.Fetch}) Assert.Contains(name, grants);
        Assert.True(File.Exists(Path.Combine(root.FullName, "assets", "branding", "portrait-v1.png")));
        var rules = data.RootElement.GetProperty("webAccess").GetProperty("rules").EnumerateArray().ToArray();
        Assert.Equal(57, Library.Authorities.Count);
        Assert.Equal(Library.Authorities.Keys.Except(["US"]).Order(), ReturnFile.Sources2026.Keys.Order());
        foreach (var (code, pair) in ReturnFile.Sources2026)
            foreach (string link in new[] { pair.Individual, pair.Corporate })
            {
                var uri = new Uri(link);
                Assert.Equal("https", uri.Scheme);
                if (!uri.Host.EndsWith(".gov")) continue;
                Assert.True(Library.Allowed(link, code), link);
                Assert.Contains(rules, x => x.GetProperty("host").GetString() == uri.Host);
            }
        foreach (var source in Library.Authorities.Values)
            Assert.Contains(rules, x => x.GetProperty("host").GetString() == new Uri(source).Host && x.GetProperty("scheme").GetString() == "https");
    }
}
