using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CSweet.Agent.Finance.TaxPrep.Tests;

public partial class IntakeTests
{
    [Fact]
    public async Task RuleYearsReportInstalledEditionsWithoutChangingTheActiveCase()
    {
        await OwnerCase();
        await Enter("records checked");
        var before = await Say("form drafts");
        var count = Saved.Count();
        var answer = await Say("rule years");
        Assert.Contains("2025 revision 7", answer);
        Assert.Contains("2026 revision 1", answer);
        Assert.DoesNotContain("2027 revision", answer);
        Assert.Contains($"Tax rules · 2026 revision 1 · {TaxEdition.For(2026).Fingerprint}", before);
        Assert.Equal(before, await Say("form drafts"));
        Assert.Equal(count, Saved.Count());
    }
}

public sealed class TaxEditionTests
{
    private static string Source()
    {
        using var input = new StreamReader(typeof(TaxEdition).Assembly.GetManifestResourceStream("TaxEdition.2026.json")!);
        return input.ReadToEnd();
    }

    private static TaxEdition Load(string json, int year = 2026) =>
        TaxEdition.Read(new MemoryStream(Encoding.UTF8.GetBytes(json)), year);

    [Fact]
    public void PriorAndFutureEditionsCannotFallBackOrReplaceReviewedData()
    {
        var edition = TaxEdition.For(2026);
        Assert.Equal(31500, TaxEdition.For(2025).Ordinary("joint").Standard);
        Assert.Throws<ArgumentOutOfRangeException>(() => TaxEdition.For(2027));
        Assert.Throws<InvalidDataException>(() => Load(Source(), 2027));
        var draft = JsonNode.Parse(Source())!;
        draft["Year"] = 2027;
        draft["Stage"] = "candidate";
        Assert.Throws<InvalidDataException>(() => Load(draft.ToJsonString(), 2027));
        draft["Stage"] = "review";
        draft["Federal"]!["joint"]!["Standard"] = 35000;
        var synthetic = Load(draft.ToJsonString(), 2027);
        Assert.Equal(35000, synthetic.Ordinary("joint").Standard);
        Assert.Equal(32200, edition.Ordinary("joint").Standard);
        Assert.NotEqual(edition.Fingerprint, synthetic.Fingerprint);
        Assert.Equal(edition.Fingerprint, Load(Source().ReplaceLineEndings("\r\n")).Fingerprint);
    }

    [Fact]
    public void BankRulesAreRequiredForTheInterestEdition()
    {
        using var reader = new StreamReader(typeof(TaxEdition).Assembly.GetManifestResourceStream("TaxEdition.2025.json")!);
        var input = JsonNode.Parse(reader.ReadToEnd())!;
        input["Bank"]!["PayerRows"] = 15;
        Assert.Throws<InvalidDataException>(() => Load(input.ToJsonString(), 2025));
        input["Bank"] = null;
        Assert.Throws<InvalidDataException>(() => Load(input.ToJsonString(), 2025));
    }

    [Fact]
    public void MemberWorkflowsRequireTheReviewedEditionAndKnownProjection()
    {
        static Stream Rules(string entries) => new MemoryStream(Encoding.UTF8.GetBytes("[" + entries + "]"));
        const string row = """{"Year":2025,"RulesRevision":7,"Projection":"ca-ordinary-1065","Qbi":null}""";
        Assert.Null(MemberWorkflow.For(2026));
        Assert.Equal("gross-income-by-filer", MemberWorkflow.For(2025)!.Qbi);
        Assert.Null(MemberWorkflow.Read(Rules(row))[2025].Qbi);
        Assert.Null(MemberWorkflow.Read(Rules(row))[2025].Agreement);
        Assert.Equal("fixed-cash-full-se", MemberWorkflow.For(2025)!.Agreement);
        Assert.Throws<InvalidDataException>(() => MemberWorkflow.Read(Rules(row[..^1] + ",\"Agreement\":\"guess\"}")));
        var cash = MemberWorkflow.For(2025)!.CashDistributions!;
        Assert.Equal("f", cash.Code("services"));
        Assert.Equal("a", cash.Code("no-services"));
        Assert.Null(cash.Code("active"));
        foreach (var invalid in new[] { cash with { Method = "auto" }, cash with { Instructions = "prior" } })
        {
            var broken = row[..^1] + ",\"CashDistributions\":" + System.Text.Json.JsonSerializer.Serialize(invalid) + "}";
            Assert.Throws<InvalidDataException>(() => MemberWorkflow.Read(Rules(broken)));
        }
        var policy = MemberWorkflow.For(2025)!.RentalQbi!;
        Assert.Equal(5, policy.RowLimit);
        Assert.Equal(3, policy.RentalLimit);
        foreach (var invalid in new[] { policy with { Method = "automatic" }, policy with { RowLimit = 6 },
            policy with { RentalLimit = 4 }, policy with { Instructions = "prior" } })
        {
            var broken = row[..^1] + ",\"RentalQbi\":" + System.Text.Json.JsonSerializer.Serialize(invalid) + "}";
            Assert.Throws<InvalidDataException>(() => MemberWorkflow.Read(Rules(broken)));
        }
        foreach (var broken in new[] {row + "," + row, row.Replace("1065","1120"), row.Replace("null","\"unknown\""),
            row.Replace(":7",":6"), row.Replace("2025","2026").Replace(":7",":1")})
            Assert.Throws<InvalidDataException>(() => MemberWorkflow.Read(Rules(broken)));
    }

    [Fact]
    public void MalformedRulesFailClosed()
    {
        foreach (Action<JsonNode> change in new Action<JsonNode>[]
        {
            n => n["Schema"] = 2, n => n["Revision"] = -1, n => n["Sources"]![0] = "http://unverified.invalid",
            n => n["Payroll"]!["Additional"] = 9, n => n["Rates"]![0] = -1,
            n => n["California"]!["Floors"]![2] = 1, n => n["California"]!["FixedTax"]![0] = new JsonArray(),
            n => n["Family"]!["Step"] = 0, n => n["Deductions"] = null,
            n => n["Resident"]!["CA"]!["Default"]!["Edges"]![1] = 1,
            n => n["Corporate"]!["AZ"]!["Default"]!["Rates"] = new JsonArray(),
            n => n["Federal"]!.AsObject().Remove("joint")
        })
        {
            var input = JsonNode.Parse(Source())!;
            change(input);
            Assert.Throws<InvalidDataException>(() => Load(input.ToJsonString()));
        }
        Assert.Throws<JsonException>(() => Load(Source().Replace("\"Schema\":", "\"Schema\":1, \"Schema\":")));
        Assert.Throws<JsonException>(() => Load(Source().Replace("\"Year\":", "\"Extra\":0, \"Year\":")));
    }

    [Fact]
    public void ReviewedCalculationBecomesStaleAfterEditionChange()
    {
        var file = new ReturnFile { Year = 2026, Business = true, Entity = "partnership" };
        Assert.Null(file.Answer("states ca"));
        Assert.Null(file.Answer("state ca nexus"));
        Assert.Null(file.Answer("state ca activity llc"));
        Assert.Null(file.Answer("state ca revenue 250000"));
        Assert.Null(file.Answer("llctax calculate"));
        Assert.Null(file.Answer("records checked"));
        var sheet = file.States["CA"];
        sheet.Calculation = sheet.Calculation! with { EditionId = "earlier" };
        file.ReviewedRules = "earlier";
        Assert.Contains("Rules changed", file.Questions());
        Assert.Contains("Tax rules changed", file.Questions());
        Assert.Null(file.Answer("llctax calculate"));
        Assert.Null(file.Answer("records checked"));
        Assert.DoesNotContain("rules changed", file.Questions(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1700m, sheet.Lines["tax"]);
    }

    [Fact]
    public void EveryRegionalBandHasOrderedBoundariesAndCoverage()
    {
        foreach (int year in TaxEdition.Years)
        {
            var edition = TaxEdition.For(year);
            Assert.Equal(year, edition.Year);
            foreach (var rates in edition.Resident.Values.Concat(edition.Corporate.Values))
                foreach (var status in new[] { "single", "joint", "separate", "head of household", "surviving spouse" })
                {
                    var schedule = rates.For(status);
                    foreach (var edge in schedule.Edges)
                    {
                        var at = schedule.Compute(edge);
                        Assert.InRange(at - schedule.Compute(edge - .01m), 0, .01m);
                        Assert.InRange(schedule.Compute(edge + .01m) - at, 0, .01m);
                    }
                }
        }
        var current = TaxEdition.For(2026);
        // An unchanged count can conceal a missing jurisdiction or a generic
        // schedule overriding a special computation.
        var regions = ReturnFile.Sources2026.Keys.Where(code => !ReturnFile.Territory(code)).ToArray();
        Assert.Equal(51, regions.Length);
        var ordinary = regions.Where(code => !ReturnFile.Alternative(code, false))
            .Except(["AR", "KS", "ME", "OH"]);
        var corporate = regions.Where(code => !ReturnFile.Alternative(code, true))
            .Except(["NJ", "NY"]);
        Assert.Equal(ordinary.Order(), current.Resident.Keys.Order());
        Assert.Equal(corporate.Order(), current.Corporate.Keys.Order());
    }
}
