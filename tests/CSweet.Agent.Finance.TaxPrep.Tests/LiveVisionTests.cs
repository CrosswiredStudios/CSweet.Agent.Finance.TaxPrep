using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using CSweet.Agent.SDK;

namespace CSweet.Agent.Finance.TaxPrep.Tests;

public partial class IntakeTests
{
    public sealed class VisionFactAttribute : FactAttribute
    {
        public VisionFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("CSWEET_TAX_VISION_MODEL")) ||
                string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("CSWEET_TAX_VISION_URL")))
                Skip = "Set CSWEET_TAX_VISION_MODEL and CSWEET_TAX_VISION_URL to test the production prompt on a local vision endpoint.";
        }
    }

    [VisionFact]
    [Trait("Inference", "Live")]
    public Task LiveSyntheticWageImageBecomesAProposalThenConfirmedIncome() => RunWagePhoto(2026);

    [VisionFact]
    [Trait("Inference", "Live")]
    public Task Live2025WageImageToFederalAndCaliforniaForms() => RunWagePhoto(2025);

    public sealed class WindowsOcrFactAttribute : FactAttribute
    {
        public WindowsOcrFactAttribute(int year)
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(OcrVariable(year))))
                Skip = "Use the annual verification script with -WindowsOcr for the synthetic fixture.";
        }
    }

    private static string OcrVariable(int year) => year switch
    {
        2025 => "CSWEET_TAX_FIXTURE_OCR",
        2026 => "CSWEET_TAX_FIXTURE_OCR_2026",
        _ => throw new ArgumentOutOfRangeException(nameof(year))
    };

    private const string LinkedOcrVariable = "CSWEET_TAX_LINKED_OCR_2025";

    public sealed class LinkedWindowsOcrFactAttribute : FactAttribute
    {
        public LinkedWindowsOcrFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(LinkedOcrVariable)))
                Skip = "Run the 2025 annual check with -WindowsOcr for the linked household.";
        }
    }

    private async Task<(Guid Id, CommunicationAttachment Image)> RegisterOcrFixture(int year, bool linked = false)
    {
        var source = linked ? LinkedOcrVariable : OcrVariable(year);
        using var scan = JsonDocument.Parse(await File.ReadAllBytesAsync(Environment.GetEnvironmentVariable(source)!));
        var proposal = scan.RootElement.GetProperty("proposal");
        Assert.Equal(year, proposal.GetProperty("taxYear").GetInt32());
        if (linked)
        {
            Assert.Equal(2025, year);
            Assert.Equal(120000m, proposal.GetProperty("wages").GetDecimal());
            Assert.Equal(16500m, proposal.GetProperty("withheld").GetDecimal());
            var state = Assert.Single(proposal.GetProperty("states").EnumerateArray());
            Assert.Equal("CA", state.GetProperty("code").GetString());
            Assert.Equal(120000m, state.GetProperty("wages").GetDecimal());
            Assert.Equal(1800m, state.GetProperty("withheld").GetDecimal());
        }
        string text = proposal.GetRawText();
        string file = linked ? "synthetic-wages-linked-2025.png" :
            year == 2025 ? "synthetic-wages-2025.png" : "synthetic-wages.png";
        var bytes = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, file));
        string digest = Convert.ToHexString(SHA256.HashData(bytes));
        Assert.Equal(digest, scan.RootElement.GetProperty("digest").GetString());
        var id = Guid.NewGuid();
        var image = new CommunicationAttachment(Guid.NewGuid(), id, "test.png", "image/png", bytes.Length, digest);
        platform.RegisterCapability<JsonElement, object>(PlatformCapabilities.LlmChatStream, (request, ct) =>
        {
            var media = Assert.Single(request.GetProperty("messages").EnumerateArray()
                .SelectMany(m => m.GetProperty("contents").EnumerateArray()),
                item => item.GetProperty("kind").GetString() == "media_reference");
            Assert.Equal(image.Id, media.GetProperty("attachmentId").GetGuid());
            Assert.Equal(id, media.GetProperty("messageId").GetGuid());
            return Task.FromResult<object>(new { text });
        });
        return (id, image);
    }

    [WindowsOcrFact(2026)]
    [Trait("Inference", "WindowsOCR")]
    public async Task WindowsOcr2026PhotoHandsOffConfirmedWagesAndStopsAfterActivities()
    {
        var (id, image) = await RegisterOcrFixture(2026);
        await ConfirmImageToWorksheet(id, image);
    }

    [WindowsOcrFact(2025)]
    [Trait("Inference", "WindowsOCR")]
    public async Task WindowsOcrSyntheticPhotoToCaliforniaKit()
    {
        var (id, image) = await RegisterOcrFixture(2025);
        await ConfirmImageToKit(id, image, "ocr-family25");

        // Reopen the retained case with the same confirmed image. No new OCR or
        // duplicate W-2 may be necessary when the owner adds two more properties.
        await Enter("properties 2", "k1s 2");
        Assert.DoesNotContain("CA-W2/1", await Say("official forms"));
        foreach (var name in new[] { "birch", "loft" })
        {
            await Property(name);
            await Enter($"rental {name} improvements 0", $"rental {name} costs 9=600 16=1200 17=200",
                $"rental {name} confirm");
        }
        foreach (var (alias, person, share) in new[] { ("north","primary",12000), ("south","spouse",8000) })
        {
            await Enter($"[business 2025 {alias}] interview", "entity partnership", "members 2", "states CA",
                "state CA nexus", "state CA activity llc", "state CA revenue 30000", "llctax calculate",
                "state CA paid 800", "receipts 30000", "returns 0", "cogs 0", "expenses 10000", "other 0",
                "depreciation 0", "guaranteed 0", "deductions 13=10000", "review owners",
                $"partner alpha {share} 0 0", $"partner beta {20000-share} 0 0", "records checked");
            var entity = await Say("official forms");
            Assert.Contains("CA-LLC/1 alpha,beta", entity);
            var amount = entity.Split('\n').First(x => x.StartsWith("K1 1=")).Split(' ')[1].Split('=')[1];
            await Enter($"[personal 2025] k1 {alias} {person} 1065 {amount} 0 0 0",
                $"k1 {alias} {person} treatment passive passive", $"k1 {alias} {person} confirm");
        }
        await Enter("qbi simplified 0 12000 8000", "qbi confirm", "family earned 60000", "family confirm",
            "resident CA standard 2", "state CA paid 1800", "records checked");
        string activity = await Say("official forms");
        Assert.Contains("CA-E/1 2 60000.00,6000.00,60000.00,1800.00", activity);
        Assert.Contains("9=108000", activity);
        Assert.Contains("14=35500 15=72500", activity);
        Assert.Contains("27a=0", activity);
        Assert.Contains("basis=96588", activity);
        Assert.Single(Case("personal-2025").GetProperty("confirmedW2").EnumerateArray());
        Assert.Single(Calls(PlatformCapabilities.LlmChatStream));
        await TransferDraft("ocr-activity25", activity);
        await Enter("review children tips overtime", "magiadds 0", "tips 3500", "overtime 500", "workpay single",
            "qbi simplified 0 12000 8000", "qbi confirm", "family earned 60000", "family confirm",
            "resident CA standard 2", "records checked");
        string payroll = await Say("official forms");
        Assert.Contains("CA-WORK/1 single 3500 500", payroll);
        Assert.Contains("13a=4000 13b=4000 14=39500 15=68500", payroll);
        Assert.Contains("11=72500 12=0 13=72500 14=14500", payroll);
        Assert.Contains("basis=96588", payroll);
        await TransferDraft("ocr-workpay25", payroll);
        await Enter("review children");
        await Enter("schedulea 9000 12000 13500 200 15000 500", "schedulea confirm",
            "qbi simplified 0 12000 8000", "qbi confirm", "family earned 60000", "family confirm",
            "resident CA compare 2", "records checked");
        var personal = await Say("official forms");
        Assert.Contains("CA-A/1 9000,12000,13500,200,15000,500", personal);
        Assert.Contains("12e=43900", personal);
        Assert.Contains("14=47900 15=60100", personal);
        Assert.Contains("deduction=30100", personal);
        await TransferDraft("ocr-itemized25", personal);
        await Enter("bankinterest 1200.40 799.60", "bankinterest confirm");
        Assert.Contains("Re-enter Schedule A", await Say("questions"));
        Assert.DoesNotContain("CA-INT/", await Say("official forms"));
        await Enter("schedulea 9000 12000 13500 200 15000 500", "schedulea confirm",
            "qbi simplified 0 12000 8000", "qbi confirm", "family earned 60000", "family confirm",
            "resident CA compare 2", "records checked");
        var interest = await Say("official forms");
        Assert.Contains("CA-INT/1 1200.40,0.00 799.60,0.00", interest);
        Assert.Contains("9=110000", interest);
        Assert.Contains("12e=43750", interest);
        Assert.Contains("deduction=29950", interest);
        await TransferDraft("ocr-bank25", interest);
        await Enter("bankinterest clear","interest 0","schedulea clear", "itemized 0", "qbi simplified 0 12000 8000", "qbi confirm",
            "family earned 60000", "family confirm", "resident CA standard 2", "records checked");
        var restored = await Say("official forms");
        Assert.DoesNotContain("CA-A/1", restored);
        static string[] ReturnLines(string packet) => packet.Split('\n').Where(line =>
            line.StartsWith("1040 ") || line.StartsWith("CSWEET-STATE/1 ") || line.StartsWith("8995 ") ||
            line.StartsWith("CA-E/") || line.StartsWith("8812 ") || line.StartsWith("E ")).ToArray();
        Assert.Equal(ReturnLines(activity), ReturnLines(restored));

        // One W-2, two children, two rentals and two actual K-1 transfers.
        // Assume the released spouse loss reduces reviewed QBI by $3,000.
        await Enter("passive prior rental birch 6000 6000", "passive prior k1 south spouse 3000 3000");
        await Enter(ConfirmPlan(await Say("passive")), "rental birch confirm",
            "qbi simplified 0 12000 5000", "qbi confirm", "family earned 60000", "family confirm",
            "resident CA standard 2", "state CA paid 1800", "records checked");
        var prior = await Say("official forms");
        Assert.Contains("A21=14000 A22=6000", prior);
        Assert.Contains("PBg=3000 PBh=8000", prior);
        Assert.Contains("26=22000 32=17000 41=39000", prior);
        Assert.Contains("9=99000", prior);
        Assert.Contains("13a=3400", prior);
        await TransferDraft("ocr-prior-official25", prior);

        // Add a signed Statement A from a third LLC. Of its $12,000 loss,
        // only $7,000 survives basis and the passive income covers it all.
        var loss = await LossCompany("west");
        await Enter("[personal 2025] k1s 3", $"k1 west primary 1065 {loss} 0 0 0",
            "k1 west primary basis 7000 7000 0 0 passive", "k1 west primary confirm");
        await Enter(ConfirmPlan(await Say("passive")), "rental birch confirm",
            "qbi simplified 0 12000 5000 -7000", "qbi confirm", "family earned 60000", "family confirm",
            "resident CA standard 2", "state CA paid 1800", "records checked");
        var limited = await Say("official forms");
        Assert.Contains("basis suspended 5,000.00", limited);
        Assert.Contains("PCg=7000 PCh=0", limited);
        Assert.Contains("26=22000 32=10000 41=32000", limited);
        Assert.Contains("9=92000", limited);
        Assert.Contains("13a=2000", limited);
        Assert.Contains("Reconcile Schedule E. Direct rentals 2 · recipient K-1s 3", limited);
        Assert.Contains("This download does not file a return", limited);
        await TransferDraft("ocr-basis25", limited);

        await Enter("payments 6000 0 0 1250 250", "state CA payments 450 100 25", "records checked");
        var paid = await Say("official forms");
        Assert.Contains("CA-E/2 2 1250.00,450.00,100.00,25.00,250.00 ", paid);
        Assert.Contains("S3 10=250 15=250", paid);
        Assert.Contains("26=22000 32=10000 41=32000", paid);
        Assert.Contains("withheld=1800 estimates=450 applied=100 extension=25", paid);
        await TransferDraft("ocr-estimates25", paid);
        await Enter("payments 6000 0 0 0", "state CA paid 1800");
        await Enter("k1 west primary remove", "k1s 2");
        await Enter("passive prior rental birch 0 0", "passive prior k1 south spouse 0 0");
        await CheckMemberSchedules("ocr-earnings25", 60000);
        Assert.Single(Calls(PlatformCapabilities.LlmChatStream));
    }

    private async Task ConfirmImageToKit(Guid id, CommunicationAttachment image, string sample)
    {
        await Enter("personal 2025", "interview", "filing joint", "jobs 1", "properties 0", "k1s 0");
        string answer = await Say("[personal 2025] read w2", Guid.NewGuid(), [image], messageId: id);
        Assert.EndsWith("Next field · confirm w2", answer);
        await TransferDraft("proposal-" + sample, answer);
        Assert.Contains("box 1 60,000.00", answer);
        Assert.Contains("box 2 6,000.00", answer);
        Assert.Contains("CA · box 16 60,000.00", answer);
        Assert.Contains("box 17 1,800.00", answer);
        Assert.Empty(Case("personal-2025").GetProperty("amounts").EnumerateObject());
        await Enter("confirm w2", "states CA", "state CA resident", "interest 0", "other 0", "profit 0",
            "adjustments 0", "itemized 0", "extra 0");
        var federal = await Say("credits 0");
        Assert.EndsWith("Next field · payments", federal);
        Assert.Contains("W-2 payments only · payments only 2025 federal 6000.00", federal);
        await TransferDraft("federal-payments-" + sample, federal);
        await Enter("payments only 2025 federal 6000.00", "review none",
            "family 2 0", "family earned 60000", "family confirm", "eic eligible 2");
        var statePayment = await Say("resident CA standard 2");
        Assert.EndsWith("Next field · state CA paid", statePayment);
        Assert.Contains("state CA payments ESTIMATES APPLIED EXTENSION", statePayment);
        Assert.Contains("W-2 payments only · payments only 2025 ca 1800.00", statePayment);
        await TransferDraft("state-payments-" + sample, statePayment);
        await Enter("payments only 2025 ca 1800.00", "records checked");
        var result = await Say("form drafts");
        Assert.Contains("33=8382 34=8382", result);
        Assert.Contains("CA resident california STATE", result);
        await TransferDraft(sample, result);
        Assert.Contains("CA-W2/1 2 ", result);
    }

    private async Task RunWagePhoto(int year)
    {
        var (id, image) = await RegisterLiveFixture(year);
        if (year == 2025)
            await ConfirmImageToKit(id, image, "live-family25");
        else
            await ConfirmImageToWorksheet(id, image);
    }

    [VisionFact]
    [Trait("Inference", "Live")]
    public async Task Live2025DeclinesAnotherYearsWageImage()
    {
        var observations = new List<string>();
        var (id, image) = await RegisterLiveFixture(2026, observe: observations.Add);
        await Enter("[personal 2025] interview", "states CA", "filing single", "jobs 1", "properties 0", "k1s 0");
        var reply = await Say("[personal 2025] read w2", id, [image], messageId: id);
        Assert.Contains("I could not verify", reply);
        Assert.Single(Calls(PlatformCapabilities.LlmChatStream));
        // A connection error or malformed reply is not evidence of a year check.
        using var raw = JsonDocument.Parse(Assert.Single(observations));
        Assert.Equal(2026, raw.RootElement.GetProperty("taxYear").GetInt32());
        Assert.False(raw.RootElement.GetProperty("unclear").GetBoolean());
        var result = Case("personal-2025");
        Assert.Empty(result.GetProperty("confirmedW2").EnumerateArray());
        Assert.Empty(result.GetProperty("amounts").EnumerateObject());
        Assert.False(result.TryGetProperty("pendingW2", out var pending) && pending.ValueKind != JsonValueKind.Null);

        var entry = await Say("w2 enter 2025 60000 6000 CA 60000 1800");
        Assert.Empty(Case("personal-2025").GetProperty("amounts").EnumerateObject());
        await Enter(WageConsent(entry));
        var recovered = Case("personal-2025");
        Assert.Single(recovered.GetProperty("confirmedW2").EnumerateArray());
        Assert.Equal(60000m, recovered.GetProperty("amounts").GetProperty("wages").GetDecimal());
        Assert.Single(Calls(PlatformCapabilities.LlmChatStream));
    }

    private async Task<(Guid Id, CommunicationAttachment Image)> RegisterLiveFixture(int year, bool linked = false, Action<string>? observe = null, bool tips = false)
    {
        var url = new Uri(Environment.GetEnvironmentVariable("CSWEET_TAX_VISION_URL")!);
        Assert.True(url.IsLoopback && url.Scheme is "http" or "https" && url.UserInfo.Length == 0);
        var (fixture, digest) = (year, linked, tips) switch
        {
            (2025, false, true) => ("synthetic-wages-tips-2025.png", "BF896C6A814938B018FAAB4402004E3152C13D70AA491171793C8065E5B5EA32"),
            (2025, true, false) => ("synthetic-wages-linked-2025.png", "3A72F313DA46B5121A359C7523743731CDE3B7E59CA69382FC6FEFC8360F5A13"),
            (2025, false, false) => ("synthetic-wages-2025.png", "0B9457ABAAB8FD5C53D56975672EE81D4164AF24F5C4277EF5BB17939FFEB056"),
            (2026, false, false) => ("synthetic-wages.png", "FBE945E3D06E375A208B548283C5BD8AB8AB7EF0E04283DAD039DA68F0BA9B53"),
            _ => throw new ArgumentOutOfRangeException(nameof(year))
        };
        var bytes = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, fixture));
        var id = Guid.NewGuid();
        Assert.Equal(digest, Convert.ToHexString(SHA256.HashData(bytes)));
        var image = new CommunicationAttachment(Guid.NewGuid(), id, "test.png", "image/png", bytes.Length, digest);
        // Rehydrate only our synthetic fixture. Prompt, schema and attachment reference
        // are the agent's actual serialized broker request.
        platform.RegisterCapability<JsonElement, object>(PlatformCapabilities.LlmChatStream, async (input, ct) =>
        {
            object Part(JsonElement item)
            {
                if (item.GetProperty("kind").GetString() == "text")
                    return new { type = "text", text = item.GetProperty("text").GetString() };
                Assert.Equal("media_reference", item.GetProperty("kind").GetString());
                Assert.Equal(image.Id, item.GetProperty("attachmentId").GetGuid());
                Assert.Equal(id, item.GetProperty("messageId").GetGuid());
                return new { type = "image_url", image_url = new { url = "data:image/png;base64," + Convert.ToBase64String(bytes) } };
            }
            var messages = input.GetProperty("messages").EnumerateArray().Select(m => new
            {
                role = m.GetProperty("role").GetString(),
                content = m.GetProperty("contents").EnumerateArray().Select(Part).ToArray()
            }).ToArray();
            using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false })
            { Timeout = TimeSpan.FromMinutes(3) };
            using var response = await client.PostAsJsonAsync(url, new
            {
                model = Environment.GetEnvironmentVariable("CSWEET_TAX_VISION_MODEL"),
                messages,
                temperature = input.GetProperty("temperature"),
                max_tokens = 2048,
                response_format = new
                {
                    type = "json_schema",
                    json_schema = new
                    {
                        name = input.GetProperty("responseSchemaName"),
                        schema = input.GetProperty("responseSchema"),
                        strict = true
                    }
                }
            }, ct);
            response.EnsureSuccessStatusCode();
            var json = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
            var choice = json.GetProperty("choices")[0];
            var content = choice.GetProperty("message").GetProperty("content").GetString()!;
            observe?.Invoke(content);
            return new
            {
                text = content,
                finishReason = choice.GetProperty("finish_reason").GetString()
            };
        });
        return (id, image);
    }

    private async Task ConfirmImageToWorksheet(Guid id, CommunicationAttachment image)
    {
        await Enter("personal 2026");
        Assert.Contains("read w2", await Say("w2"));
        var proposal = await Say("[personal 2026] read w2", Guid.NewGuid(), [image], messageId: id);
        Assert.Contains("box 1 62,348.27", proposal);
        Assert.Contains("box 2 6,721.49", proposal);
        Assert.Contains("PA · box 16 62,348.27", proposal);
        Assert.Contains("box 17 1,914.09", proposal);
        Assert.Empty(Case("personal-2026").GetProperty("amounts").EnumerateObject());
        await Enter("[personal 2026] confirm w2");
        var amounts = Case("personal-2026").GetProperty("amounts");
        Assert.Equal(62348.27m, amounts.GetProperty("wages").GetDecimal());
        Assert.Equal(6721.49m, amounts.GetProperty("paid").GetDecimal());
        await Enter("states PA", "state PA resident", "filing single", "interest 0", "other 0", "profit 0",
            "adjustments 0", "itemized 0", "extra 0", "credits 0", "review none");
        var draft = await Say("draft");
        Assert.Contains("adjusted gross income 62,348.27", draft);
        Assert.Contains("estimated federal tax including SE", draft);
        Assert.Contains("State settlement pending", draft);
        var worksheet = (await Say("[personal 2026] 1040 worksheet")).ReplaceLineEndings("\n");
        var block = worksheet.Split("```text\n")[1].Split("\n```")[0];
        Assert.Equal("W2-2026|single|1\n62348.27|6721.49", block);
        Assert.Contains("16 5,299.00 USD", worksheet);
        // Only this exact synthetic fixture may be handed to the UI test.
        var directory = Environment.GetEnvironmentVariable("CSWEET_TEST_WAGE_PDF_DIR");
        if (!string.IsNullOrEmpty(directory))
            await File.WriteAllTextAsync(Path.Combine(directory, "synthetic-worksheet.txt"), block);
        // The owner supplies all classifications, allocations and eligibility decisions.
        // Reusing a confirmed image must not reopen the wages-only transfer after these changes.
        await Enter("filing joint", "states PA CA", "state CA resident");
        await Property("birch");
        await Property("elm");
        await Enter("rental birch confirm", "rental elm confirm", "k1 north primary 1065 12000 0 0 12000",
            "k1 north primary confirm", "k1 south primary 1065 8000 0 0 8000", "k1 south primary confirm",
            "sswages 62348.27", "family 2 0", "family earned 80000", "family confirm");
        string packet = await Say("[personal 2026] filing packet");
        Assert.Contains("line 9 110,348.27", packet);
        Assert.Contains("line 19 4,400.00 USD", packet);
        Assert.Contains("line 32 20,000.00", packet);
        Assert.DoesNotContain("W2-2026|", await Say("1040 worksheet"));
        Assert.Single(Calls(PlatformCapabilities.LlmChatStream));
    }
}
