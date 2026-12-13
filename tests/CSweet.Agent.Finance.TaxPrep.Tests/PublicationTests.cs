using CSweet.Agent.SDK;
using System.Text;
using System.Text.Json;

namespace CSweet.Agent.Finance.TaxPrep.Tests;

public partial class IntakeTests
{
    int downloads;
    string? search;
    void Web(string title, bool redirect = false, bool truncated = false, string? finalUrlOverride = null, string? californiaTitle = null)
    {
        platform.RegisterCapability<JsonElement, object>(WebCapabilities.Fetch, (r, _) =>
        {
            downloads++;
            var url = r.GetProperty("url").GetString()!;
            var heading = new Uri(url).Host == "www.ftb.ca.gov" ? californiaTitle ?? title : title;
            Assert.StartsWith("https://", url);
            Assert.Equal("GET", r.GetProperty("method").GetString());
            return Task.FromResult<object>(new
            {
                statusCode = 200,
                finalUrl = redirect ? "https://invalid.example/" : finalUrlOverride ?? url,
                contentType = "text/html",
                truncated,
                body = Encoding.UTF8.GetBytes($"<html><title>{heading}</title><main>For this edition, check the standard deduction in the annual instructions. Keep records relating to the tax return with the taxpayer.<script>secret</script></main></html>")
            });
        });
        platform.RegisterCapability<WebSearchRequest, WebSearchResult>(ResearchCapabilities.Search, (r, _) =>
        {
            search = r.Query;
            return Task.FromResult(new WebSearchResult([new("Distractor", "https://example.org/example", ""), new("Forms", "https://www.mass.gov/forms", "")], []));
        });
    }

    [Fact]
    public async Task FailedEditionAdvancesToAnotherJurisdictionAfterRestart()
    {
        Web("2025 Form 1040 instructions");
        await Say("personal 2026");
        await Say("states CA NY");
        var turn = Guid.NewGuid();
        Assert.Contains("Check [CA authority]", await Say("prepare", turn));
        int attempted = downloads;
        Assert.Contains("recorded", await Say("prepare", turn));
        Assert.Equal(attempted, downloads);
        Assert.Contains("Check [NY authority]", await Say("prepare"));
        Assert.DoesNotContain("2026.CA.", await Say("years"));
    }

    [Theory]
    [InlineData("2026 Form 1040 instructions", "https://www.irs.gov/pub/irs-dft/i1040gi--dft.pdf")]
    [InlineData("2026 Form 1040 instructions", "https://www.irs.gov/pub/irs-prior/i1040gi--2025.pdf")]
    [InlineData("2025 Form 1040 instructions for filing in 2026", null)]
    [InlineData("2026 Form 1040-NR instructions", null)]
    [InlineData("2026 Form 1040 instructions DRAFT", null)]
    public async Task DraftsAndPriorEditionsCannotSupplyTheCurrentYear(string title, string? url)
    {
        Web(title, finalUrlOverride: url);
        await Say("personal 2026");
        Assert.Contains("No substitute", await Say("fetch US"));
        Assert.DoesNotContain("2026.US.", await Say("coverage"));
    }

    [Fact]
    public async Task YearAndTrackCacheSurvivesRestartAndSeparatesRefresh()
    {
        Web("2025 Form 1040 instructions");
        await Say("personal 2025");
        Assert.Contains("SHA-256", await Say("fetch US"));
        var reply = await Say("lookup US deduction");
        Assert.Contains("standard deduction", reply);
        Assert.DoesNotContain("secret", reply);
        Assert.Equal(1, downloads);
        await Say("refresh US");
        Assert.Equal(2, downloads);
        Assert.Contains("2025.US", await Say("years"));
        await Say("business 2025");
        await Say("entity c corp");
        Assert.DoesNotContain("SHA-256", await Say("sources"));
        await Say("personal 2024");
        Assert.Contains("No substitute", await Say("fetch US"));
    }

    [Theory]
    [InlineData("2024 Form 1040 instructions", false, false)]
    [InlineData("2024 Form 1040 instructions filed in 2025", false, false)]
    [InlineData("2025 Draft Form 1040", false, false)]
    [InlineData("2025 Form 1040 instructions", true, false)]
    [InlineData("2025 Form 1040 instructions", false, true)]
    [InlineData("2025 Form 1120 instructions", false, false)]
    public async Task UnverifiedPublicationsNeverBecomeRules(string title, bool redirect, bool truncated)
    {
        Web(title, redirect, truncated);
        await Say("personal 2025");
        Assert.Contains("No substitute", await Say("fetch US"));
        Assert.DoesNotContain("2025.US", await Say("years"));
    }

    [Fact]
    public async Task PrepareChecksBothEditionsAndAvoidsRefetchingOnRestart()
    {
        Web("2025 Form 1040 individual income tax instructions", californiaTitle: "2025 California 540 personal income tax booklet");
        await Say("personal 2025");
        await Say("states CA");
        var response = await Say("prepare");
        Assert.Contains("2025.US", response);
        Assert.Contains("2025.CA", response);
        Assert.Equal(2, downloads);
        await Say("prepare");
        Assert.Equal(2, downloads);
    }

    [Fact]
    public async Task StateDiscoverySendsOnlyPublicSearchTerms()
    {
        Web("2025 individual income tax instructions");
        await Say("personal 2025");
        await Say("wages 77239");
        Assert.Contains("standard deduction", await Say("lookup MA standard"));
        Assert.Equal(1, downloads);
        Assert.Contains("site:www.mass.gov", search);
        Assert.DoesNotContain("77239", search);
        Assert.DoesNotContain(ceo.ToString(), search);
    }

    [Fact]
    [Trait("Category", "PublicSourceSmoke")]
    public async Task LiveGovernmentPdfAndHtmlCanBeIndexed()
    {
        if (Environment.GetEnvironmentVariable("CSWEET_TAX_DEMO") != "1") return;
        using var http = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, AutomaticDecompression = System.Net.DecompressionMethods.All });
        http.DefaultRequestHeaders.UserAgent.ParseAdd("CSweet-TaxPrep/0.3");
        platform.RegisterCapability<JsonElement, object>(WebCapabilities.Fetch, async (r, ct) =>
        {
            var uri = new Uri(r.GetProperty("url").GetString()!);
            Assert.Contains(uri.Host, new[] { "www.irs.gov", "www.ftb.ca.gov" });
            using var response = await http.GetAsync(uri, ct);
            return new
            {
                statusCode = (int)response.StatusCode,
                finalUrl = uri.AbsoluteUri,
                contentType = response.Content.Headers.ContentType?.MediaType,
                body = await response.Content.ReadAsByteArrayAsync(ct),
                truncated = false
            };
        });
        platform.RegisterCapability<WebSearchRequest, WebSearchResult>(ResearchCapabilities.Search, (_, _) =>
            Task.FromResult(new WebSearchResult([], [])));
        await Say("business 2025");
        await Say("entity c corp");
        Assert.Contains("SHA-256", await Say("fetch US"));
        Assert.Contains("Publication excerpt", await Say("lookup US income"));
        Assert.Contains("Publication excerpt", await Say("How do I compare mileage?"));
        Assert.Contains("2025.US.p463", await Say("years"));
        await Say("personal 2025");
        Assert.Contains("SHA-256", await Say("fetch CA"));
        Assert.Contains("Publication excerpt", await Say("lookup CA income"));
        Assert.Contains("Publication excerpt", await Say("research education tuition"));
        Assert.Contains("SHA-256", await Say("fetch US"));
        Assert.Contains("Publication excerpt", await Say("lookup US tax"));
        await Say("personal 2026");
        Assert.Contains("2026.CA.", await Say("fetch CA"));
        Assert.Contains("Publication excerpt", await Say("lookup CA taxable"));
        Assert.Contains("Publication excerpt", await Say("research schedule1a"));
        foreach (var (topic, form) in new[] { ("8812", "f1040s8"), ("schedulee", "f1040se"), ("schedulese", "f1040sse"),
                                            ("partner", "f1065sk1"), ("partnership", "f1065") })
        {
            string reply = await Say($"research {topic}");
            Assert.True(reply.Contains($"2026.US.{form}") && reply.Contains("Publication excerpt"), $"{topic}: {reply}");
            Assert.Contains($"2026.US.{form}", await Say("years"));
        }
        Assert.Contains("Publication excerpt", await Say("research tables"));
        Assert.Contains("2026.US.f1040s1a", await Say("years"));
        Assert.Contains("2026.US.p1040", await Say("years"));
        Assert.DoesNotContain("2026.US.1040gi", await Say("years"));
        Assert.Contains("2025.US.1040gi", await Say("years"));
    }
}
