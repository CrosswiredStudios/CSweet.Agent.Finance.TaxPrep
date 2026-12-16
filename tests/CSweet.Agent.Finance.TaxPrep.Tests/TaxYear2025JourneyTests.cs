using CSweet.Agent.SDK;
using System.Text.Json;

namespace CSweet.Agent.Finance.TaxPrep.Tests;

public partial class IntakeTests
{
    [Theory]
    [InlineData(60000, true, 2, 928)]
    [InlineData(64400, true, 2, 3)]
    [InlineData(64430, true, 2, 0)]
    [InlineData(68674, true, 3, 3)]
    [InlineData(68675, true, 3, 0)]
    [InlineData(50400, false, 1, 3)]
    [InlineData(50434, false, 1, 0)]
    public void PublishedEicCutoffs(int wages, bool joint, int children, int expected) =>
        Assert.Equal(expected, ReturnFile.WageCredit2025(wages, joint, children));

    [Fact]
    public async Task Photo2025RejectsWrongEditionAndUnconfirmedIncome()
    {
        await Enter("personal 2025");
        Vision(Boxes(2026));
        var id = Guid.NewGuid();
        var result = await Say("read w2", id, [Image(id)]);
        Assert.DoesNotContain("Proposal only", result);
        Assert.DoesNotContain("CSWEET-2025", await Say("form drafts"));
        Assert.Empty(Case("personal-2025").GetProperty("confirmedW2").EnumerateArray());
        Assert.Empty(Case("personal-2025").GetProperty("amounts").EnumerateObject());
    }

    [Fact]
    public async Task Photo2025PassiveLossAndMidMonthBasisMustBeReviewed()
    {
        await Photo2025(125000, 12500);
        await Property("bay");
        await Enter("rental bay improvements 0", "rental bay building 330000 2025 7", "rental bay rented 180", "rental bay rent 10000");
        Assert.Contains("allowed", await Say("questions"));
        await Enter("rental bay allowed 900", "rental bay confirm", "resident CA standard 0",
            "state CA paid 1800", "records checked");
        var draft = await Say("form drafts");
        Assert.Contains("A18=5500", draft);
        Assert.Contains("A21=-1500 A22=900", draft);
        Assert.Contains("26=-900", draft);
        Assert.Contains("9=124100", draft);
        await Enter("rental bay repairs 1100");
        Assert.Contains("allowed", await Say("questions"));
        Assert.DoesNotContain("CSWEET-2025", await Say("form drafts"));
    }

    [Fact]
    public void TableIntervalsAndNewYearBracketsStayDistinct()
    {
        Assert.Equal(0, ReturnFile.TableTax2025(4.99m, "joint"));
        Assert.Equal(1, ReturnFile.TableTax2025(5, "joint"));
        Assert.Equal(11823, ReturnFile.TableTax2025(99999, "joint"));
        Assert.Throws<ArgumentOutOfRangeException>(() => ReturnFile.TableTax2025(100000, "joint"));
        Assert.Equal(750, ReturnFile.CaliforniaTax("joint",48588,2025));
        Assert.Equal(7440, ReturnFile.CaliforniaTax("joint",156588,2025));
        Assert.NotEqual(7440, ReturnFile.CaliforniaTax("joint",156588,2026));
    }

    [Fact]
    public async Task Photo2025StateExemptionsRequireAnotherReviewAfterFamilyCorrection()
    {
        await Enter("personal 2025", "filing joint", "states CA", "state CA resident");
        Assert.Contains("reconcile federal income", await Say("resident CA standard 2"));
        await Photo2025(120000, 12000);
        await Enter("family 2 0", "family earned 120000", "family confirm", "resident CA standard 2",
            "state CA paid 1800", "records checked");
        Assert.Contains("CSWEET-2025", await Say("form drafts"));
        await Enter("family 1 0", "family earned 120000", "family confirm", "records checked");
        Assert.Contains("exemptions", await Say("questions"));
        Assert.DoesNotContain("CSWEET-2025", await Say("form drafts"));
        await Enter("resident CA standard 1", "records checked");
        Assert.Contains("credits=781", await Say("form drafts"));
    }

    [Fact]
    public async Task Photo2025SingleTwoEmployersReconcilesCentsAndBalancesDue()
    {
        await Enter("personal 2025", "filing single");
        foreach (var (digest, wages) in new[] { ('A', 41000.36m), ('B', 34000.36m) })
        {
            Vision(JsonSerializer.Serialize(new
            {
                form = "W-2", taxYear = 2025, wages, withheld = 500.29m,
                states = new[] { new { code = "CA", wages, withheld = 150.25m } }, unclear = false
            }));
            var id = Guid.NewGuid();
            Assert.Contains("Proposal only", await Say("read w2", id, [Image(id, digest)]));
            Assert.DoesNotContain("CA-W2/1", await Say("form drafts"));
            await Say("confirm w2");
        }
        await Enter("states CA", "state CA resident", "interest 0", "other 0", "profit 0", "adjustments 0",
            "itemized 0", "extra 0", "credits 0", "payments 1000.58 0 0 0", "review none",
            "resident CA standard 0", "state CA paid 300.50", "records checked");
        string draft = await Say("form drafts");
        Assert.Contains("CA-W2/1 0 41000.36,500.29,41000.36,150.25 34000.36,500.29,34000.36,150.25", draft);
        Assert.Contains("status=1 1a=75001 1z=75001 2b=0 8=0 9=75001", draft);
        Assert.Contains("wages=75001 withheld=301", draft);
        Assert.Contains(" 37=", draft);
        await TransferDraft("single25", draft);
        await Enter("review tips", "magiadds 0", "tips 28000", "workpay multiple",
            "resident CA standard 0", "records checked");
        var tips = await Say("official forms");
        Assert.Contains("CA-WORK/1 multiple 28000 0", tips);
        Assert.Contains("13b=25000 14=40750 15=34251", tips);
        await TransferDraft("tips25", tips);
        await Enter("clear w2s", "records checked");
        Assert.DoesNotContain("CA-W2/1", await Say("form drafts"));
    }

    [Fact]
    public async Task Photo2025WorkPayRequiresVerifiedSourcesAndReopensAfterCorrection()
    {
        await Photo2025(60000, 6000);
        await Enter("interview", "jobs 1", "properties 0", "k1s 0", "review children tips overtime",
            "magiadds 0", "tips 6000", "overtime 2000");
        string question = await Say("interview");
        Assert.EndsWith("Next field · workpay", question);
        Assert.Contains("FLSA", question);
        await TransferDraft("workpay-question25", question);
        Assert.Contains("at least two", await Say("workpay multiple"));
        Assert.Contains("Reconcile tips", await Say("workpay overtime"));
        var confirm = Guid.NewGuid();
        await Say("workpay single", confirm);
        await Say("workpay single", confirm);
        await Enter("family 2 0", "family earned 60000", "family confirm", "eic eligible 2",
            "resident CA standard 2", "state CA paid 1800", "records checked");
        string draft = await Say("official forms");
        Assert.Contains("CA-WORK/1 single 6000 2000", draft);
        Assert.Contains("13b=8000 14=39500 15=20500", draft);
        Assert.Contains("27a=928", draft);
        Assert.Contains("basis=48588", draft);
        Assert.Equal(draft, await Say("official forms"));
        await TransferDraft("workpay25", draft);

        await Enter("overtime 55000");
        Assert.EndsWith("Next field · workpay", await Say("interview"));
        Assert.Contains("exceed confirmed", await Say("workpay single"));
        Assert.DoesNotContain("CA-WORK/", await Say("official forms"));
        await Enter("overtime 2000", "magiadds 250");
        Assert.Contains("zero Schedule", await Say("workpay single"));
        await Enter("magiadds 0", "workpay external", "family earned 60000", "family confirm",
            "eic eligible 2", "resident CA standard 2", "records checked");
        Assert.Contains("complete Schedule 1-A separately", await Say("official forms"));
        Assert.DoesNotContain("CA-W2/", await Say("official forms"));
        await Enter("workpay single", "clear w2s");
        Assert.Contains("Confirm W-2s", await Say("workpay single"));
    }

    [Fact]
    public async Task Photo2025OvertimeUsesSingleCapAndCompletedPhaseoutSteps()
    {
        await Photo2025(151999, 16000);
        await Enter("filing single", "review overtime", "magiadds 0", "overtime 15000", "workpay overtime",
            "resident CA standard 0", "state CA paid 1800", "records checked");
        var draft = await Say("official forms");
        Assert.Contains("CA-WORK/1 overtime 0 15000", draft);
        Assert.Contains("24=1999 25=1 26=100 27=12400 44=12400", draft);
        Assert.Contains("13b=12400 14=28150 15=123849", draft);
        await TransferDraft("overtime25", draft);
    }

    private enum PhotoSource { Scripted, WindowsOcr, Live }

    private async Task Photo2025(int wages, int withheld, PhotoSource source = PhotoSource.Scripted)
    {
        await Enter("personal 2025", "filing joint");
        Guid id;
        CommunicationAttachment image;
        if (source == PhotoSource.Live)
        {
            (id, image) = await RegisterLiveFixture(2025, linked: true);
        }
        else if (source == PhotoSource.WindowsOcr)
        {
            (id, image) = await RegisterOcrFixture(2025, linked: true);
        }
        else
        {
            Vision(JsonSerializer.Serialize(new
            {
                form = "W-2", taxYear = 2025, wages, withheld,
                states = new[] { new { code = "CA", wages, withheld = 1800 } }, unclear = false
            }));
            id = Guid.NewGuid();
            image = Image(id);
        }
        var proposal = await Say("[personal 2025] read w2", id, [image]);
        Assert.Contains("Proposal only", proposal);
        if (source != PhotoSource.Scripted)
        {
            if (source == PhotoSource.Live)
                Assert.Contains("Social Security · box 3 120,000.00 USD · box 7 0.00 USD", proposal);
            Assert.Contains("box 1 120,000.00", proposal);
            Assert.Contains("box 2 16,500.00", proposal);
            Assert.Contains("CA · box 16 120,000.00", proposal);
            Assert.Contains("box 17 1,800.00", proposal);
        }
        Assert.Empty(Case("personal-2025").GetProperty("amounts").EnumerateObject());
        await Say("[personal 2025] read w2", id, [image]);
        Assert.Single(Calls(PlatformCapabilities.LlmChatStream));
        var confirm = Guid.NewGuid();
        await Say("confirm w2", confirm);
        await Say("confirm w2", confirm);
        Assert.Single(Case("personal-2025").GetProperty("confirmedW2").EnumerateArray());
        await Enter("states CA", "state CA resident", "interest 0", "other 0", "profit 0",
            "adjustments 0", "itemized 0", "extra 0", "credits 0", $"payments {withheld} 0 0 0", "review none");
    }

    [Fact]
    public async Task Photo2025FamilyReturnsUsePublishedTablesAndRecheckEdits()
    {
        await Photo2025(60000, 6000);
        await Enter("family 2 0", "family earned 60000", "family confirm", "eic eligible 2", "resident CA standard 2",
            "state CA paid 1800", "records checked");
        var forms = await Say("[personal 2025] form drafts");
        Assert.StartsWith("# 2025 form drafts", forms);
        Assert.Contains("15=28500 16=2946", forms);
        Assert.Contains("19=2946", forms);
        Assert.Contains("28=1454 27a=928 32=2382 33=8382 34=8382", forms);
        Assert.Contains("deduction=11412 basis=48588", forms);
        Assert.Contains("credits=1256", forms);
        Assert.Contains("wages=60000 withheld=1800", forms);
        Assert.Contains("CA-W2/1 2 60000.00,6000.00,60000.00,1800.00", forms);
        Assert.Contains("line 31 750.00", forms);
        Assert.DoesNotContain("line 31 743.00", forms);
        await TransferDraft("family25", forms);
        Assert.Equal(forms, await Say("form drafts"));
        await Enter("interest 500");
        Assert.DoesNotContain("CSWEET-2025", await Say("form drafts"));
        Assert.Contains("resident CA", await Say("questions"));
        Assert.DoesNotContain("CSWEET-2025", await Say("[personal 2026] form drafts"));
    }

    [Theory]
    [InlineData("care25", 50000, 40000)]
    [InlineData("care-low25", 35000, 25000)]
    public async Task TwoWagePhotosHandOffCareWithoutCollectingProviderIds(string sample, int first, int second)
    {
        await Enter("personal 2025", "filing joint");
        foreach (var (digest, wages) in new[] { ('A', first), ('B', second) })
        {
            Vision(JsonSerializer.Serialize(new
            {
                form = "W-2", taxYear = 2025, wages, withheld = 3000,
                states = new[] { new { code = "CA", wages, withheld = 900 } }, unclear = false
            }));
            var id = Guid.NewGuid();
            Assert.Contains("Proposal only", await Say("read w2", id, [Image(id, digest)]));
            var confirmation = Guid.NewGuid();
            await Say("confirm w2", confirmation);
            await Say("confirm w2", confirmation);
        }
        Assert.Equal(2, Case("personal-2025").GetProperty("confirmedW2").GetArrayLength());
        await Enter("states CA", "state CA resident", "interest 0", "other 0", "profit 0",
            "adjustments 0", "itemized 0", "extra 0", "credits 0", "payments 6000 0 0 0",
            "review none", "family 2 0", $"family earned {first + second}");
        Assert.Contains("private Form 2441", await Say("questions"));
        await Enter("family confirm");
        if (first + second == 60000) await Enter("eic eligible 2");
        await Enter("resident CA standard 2", "state CA paid 1800", "records checked");
        var packet = await Say("official forms");
        Assert.Contains("Form 2441 and California FTB 3506", packet);
        Assert.Contains("2024 resident return", packet);
        Assert.Contains("your own principal home", packet);
        Assert.Contains("Keep landlord and address details out of chat.", packet);
        Assert.Contains($"CA-W2/1 2 {first}.00,3000.00,{first}.00,900.00 {second}.00,3000.00,{second}.00,900.00", packet);
        await TransferDraft(sample, packet);
        Assert.Equal(packet, await Say("official forms"));
        await Enter("family remove");
        Assert.DoesNotContain("Form 2441 and California FTB 3506", await Say("official forms"));
    }

    [Fact]
    public async Task Photo2025TwoRentalsAndTwoPartnershipsStaySeparate()
    {
        foreach (string alias in new[] { "north", "south" })
        {
            int ordinary = alias == "north" ? 12000 : 8000;
            await Enter($"business 2025 {alias}", "interview", "entity partnership", "members 2", "states CA", "state CA nexus",
                "state CA activity llc", "state CA revenue 30000", "llctax calculate", "state CA paid 800",
                "receipts 30000", "returns 0", "cogs 0", "expenses 10000", "other 0", "depreciation 0",
                "guaranteed 0", "deductions 13=10000", "review owners", $"partner alpha {ordinary} 0 0",
                $"partner beta {20000-ordinary} 0 0", "records checked");
            var business = await Say("form drafts");
            Assert.StartsWith($"# 2025 form drafts · business 2025 {alias}", business);
            Assert.Contains("23=20000 K1=20000", business);
            Assert.Contains("CA nexus llc STATE revenue=30000 annual=800 fee=0 tax=800 paid=800", business);
            await TransferDraft(alias+"25", business);
            var originals = await Say("official forms");
            Assert.Contains("CA-LLC/1 alpha,beta", originals);
            await TransferDraft(alias + "-official25", originals);
            if (alias == "north")
            {
                await Enter("partner alpha capital 6000 0 12000 0 0", "partner beta capital 4000 0 8000 0 0",
                    "partner alpha terms 60 60 60 0 0 0 0 600 480");
                var nextMember = await Say("interview");
                Assert.Contains("terms for beta", nextMember);
                await TransferDraft("terms-question25", nextMember);
                Assert.DoesNotContain("CA-LLC/1", await Say("official forms"));
                await Enter("partner beta terms 39 40 40 0 0 0 0 400 320");
                Assert.Contains("each total 100%", await Say("records checked"));
                await Enter("partner beta terms 40 40 40 0 0 0 0 400 320", "records checked");
                Assert.Contains("Review K-1 box 19", await Say("official forms"));
                await Enter("balance cash 11000 30800 20000 1000 800 0 0",
                    "partner alpha closing none 120 passive", "partner beta closing none 80 passive", "records checked");
                string members = await Say("official forms");
                Assert.Contains("|close=none:0:120:passive,none:0:80:passive|books=11000:30800:20000:1000:800:0:0", members);
                Assert.Contains("CA-LLC/1 alpha,beta|60,60,60,0,0,0,0,600,480|40,40,40,0,0,0,0,400,320", members);
                Assert.Contains("L6=18000", members);
                await TransferDraft("members-official25", members);
            }
            await Enter("members 3");
            Assert.DoesNotContain("CA-LLC/1", await Say("official forms"));
            await Enter("members 2", "records checked");
        }
        await Photo2025(120000, 16500);
        await Enter("interview", "jobs 1", "properties 2", "k1s 2");
        foreach (var name in new[] { "birch", "loft" })
        {
            Assert.EndsWith("Next field · add rental", await Say("[personal 2025] interview"));
            await Property(name);
            await Enter($"rental {name} improvements 0", $"rental {name} building 110000 2024 5 prior sl 2500",
                $"rental {name} costs 9=600 16=1200 17=200", $"rental {name} confirm");
        }
        foreach (var (alias,person) in new[] { ("north","primary"), ("south","spouse") })
        {
            Assert.EndsWith("Next field · add k1", await Say("[personal 2025] interview"));
            string actual = await Say($"[business 2025 {alias}] form drafts");
            var item = actual.Split('\n').First(x => x.StartsWith("K1 1=")).Split(' ')[1].Split('=')[1];
            await Enter($"[personal 2025] k1 {alias} {person} 1065 {item} 0 0 0",
                $"k1 {alias} {person} treatment passive passive", $"k1 {alias} {person} confirm");
        }
        Assert.Contains("wage-only", await Say("eic eligible 2"));
        var qbi = await Say("interview");
        Assert.EndsWith("Next field · qbi", qbi);
        await TransferDraft("qbi-question25", qbi);
        await Say("qbi none");
        await Enter("family 2 0", "family earned 120000", "family confirm", "resident CA standard 2",
            "state CA paid 1800", "records checked");
        string result = await Say("form drafts");
        Assert.StartsWith("# 2025 form drafts", result);
        Assert.Contains("26=28000 32=20000 41=48000", result);
        Assert.Contains("8=48000 9=168000", result);
        Assert.Contains("15=136500 16=19858", result);
        Assert.Contains("19=4400", result);
        Assert.Contains("basis=156588", result);
        Assert.DoesNotContain("CSWEET-2026", result);
        Assert.DoesNotContain("CA-W2/1 ", result);
        Assert.Contains("Reconcile each activity", result);
        await TransferDraft("household25", result);
        var household = await Say("official forms");
        Assert.Contains("CA-ROWS/1 birch,loft|north:primary,south:spouse|0", household);
        Assert.Contains("CA-E/1 2 120000.00,16500.00,120000.00,1800.00", household);
        Assert.Contains("|build=h2024:5:110000:sl:2500,h2024:5:110000:sl:2500", household);
        Assert.DoesNotContain("Form 4562 · rental", household);
        await TransferDraft("household-official25", household);
        // Only the two pass-through statements have verified eligible income in this scenario.
        var proposal = await Say("qbi simplified 0 12000 8000");
        Assert.Contains("Proposed deduction 4,000.00 USD", proposal);
        Assert.EndsWith("Next field · qbi confirm", proposal);
        Assert.DoesNotContain("CSWEET-2025", await Say("form drafts"));
        await Enter("qbi confirm", "family earned 120000", "family confirm", "records checked");
        var revised = await Say("form drafts");
        Assert.Contains("8995 B1=12000 B2=8000 2=20000", revised);
        Assert.Contains("13a=4000 13b=0 14=35500 15=132500", revised);
        Assert.Contains("basis=156588", revised);
        Assert.DoesNotContain("CA-W2/1", revised);
        await TransferDraft("qbi25", revised);
        string transfer = await Say("[personal 2025] official forms");
        Assert.Contains("CA-ROWS/1 birch,loft|north:primary,south:spouse|2", transfer);
        Assert.Equal(transfer, await Say("official forms"));
        await TransferDraft("qbi-official25", transfer);
        await Enter("rental loft repairs 1500");
        Assert.DoesNotContain("CSWEET-2025", await Say("form drafts"));
        Assert.DoesNotContain("CA-E/1", await Say("official forms"));
        Assert.Contains("rental loft confirm", await Say("questions"));
        Assert.Contains("qbi simplified", await Say("questions"));
    }

    [Fact]
    public async Task Photo2025WagesAlonePrepareWithoutBorrowingNextYear()
    {
        await Photo2025(60000, 6000);
        Assert.Contains("eic eligible", await Say("questions"));
        await Enter("eic none", "resident CA standard 0", "state CA paid 1800", "records checked");
        var result = await Say("form drafts");
        Assert.Contains("24=2946", result);
        Assert.Contains("33=6000 34=3054", result);
        Assert.DoesNotContain("8812 ", result);
        Assert.Equal(result, await Say("1040 worksheet"));
        Assert.Contains("CA-W2/1 0 60000.00,6000.00,60000.00,1800.00", result);
        await TransferDraft("wages25", result);
        await Enter("payments 6000 0 0 100", "records checked");
        var updated = await Say("form drafts");
        Assert.DoesNotContain("CA-W2/1 ", updated);
        Assert.Contains("CA-W2/2 0 100.00,0.00,0.00,0.00,0.00 ", updated);
        Assert.Contains("33=6100 34=3154", updated);
    }

    private async Task TwoEmployerPhotos(int extension)
    {
        await Enter("personal 2025", "filing joint");
        foreach (var (digest, wages, withheld) in new[] { ('A', 110000, 13500), ('B', 80000, 10800) })
        {
            Vision(JsonSerializer.Serialize(new
            {
                form = "W-2", taxYear = 2025, wages, withheld,
                states = new[] { new { code = "CA", wages, withheld = 3900 } }, unclear = false
            }));
            var turn = Guid.NewGuid();
            Assert.Contains("Proposal only", await Say("read w2", turn, [Image(turn, digest)]));
            var confirmation = Guid.NewGuid();
            await Say("confirm w2", confirmation);
            await Say("confirm w2", confirmation);
        }
        Assert.Equal(2, Case("personal-2025").GetProperty("confirmedW2").GetArrayLength());
        await Enter("states CA", "state CA resident", "interest 0", "other 0", "profit 0",
            "adjustments 0", "itemized 0", "extra 0", "credits 0", $"payments 24300 0 0 0 {extension}",
            "review none", "eic none");
    }

    [Fact]
    public async Task TwoEmployersRentalsAndPartnershipsRespectSeparateSpouseWageBases()
    {
        await TwoEmployerPhotos(0);
        await Enter("interview", "jobs 2", "properties 2", "k1s 2");
        foreach (var (name, basis, month, days) in new[] { ("birch",330000,7,180), ("loft",132000,10,80) })
        {
            await Property(name);
            await Enter($"rental {name} improvements 0", $"rental {name} costs 9=600 16=1200 17=200",
                $"rental {name} building {basis} 2025 {month}", $"rental {name} rented {days}", $"rental {name} confirm");
        }
        foreach (var (firm, owner, share) in new[] { ("north", "primary", 12000), ("south", "spouse", 8000) })
            await Enter($"k1 {firm} {owner} 1065 {share} 0 0 {share}",
                $"k1 {firm} {owner} treatment nonpassive passive", $"k1 {firm} {owner} confirm");
        await Enter("sswages 190000", "spousewages 0", "qbi simplified 0 11839 7435", "qbi confirm",
            "family 2 0", "family earned 209274", "family confirm", "resident CA standard 2",
            "state CA paid 7800", "records checked");
        var packet = await Say("official forms");
        Assert.Contains("private Social Security review", packet);
        Assert.Contains("CA-ROWS/1 birch,loft|north:primary,south:spouse|2|build=7:330000,10:132000|earn=12000,8000", packet);
        Assert.Contains("8d=190000 9=0 10=0 11=321 12=321 13=161", packet);
        Assert.Contains("8d=0 9=176100 10=916 11=214 12=1130 13=565", packet);
        await TransferDraft("payroll-household25", packet);
    }

    [Theory]
    [InlineData("payroll-credit25", 0)]
    [InlineData("payroll-extension25", 100)]
    public async Task Two2025EmployersHandOffPrivateSocialSecurityReview(string sample, int extension)
    {
        await TwoEmployerPhotos(extension);
        await Enter("resident CA standard 0", "state CA paid 7800", "records checked");
        var packet = await Say("official forms");
        Assert.Contains("private Social Security review", packet);
        Assert.Contains("Schedule 3 line 11", packet);
        Assert.Contains("separately for each spouse", packet);
        Assert.Contains("110000.00,13500.00,110000.00,3900.00 80000.00,10800.00,80000.00,3900.00", packet);
        Assert.Contains($"33={24300 + extension} 37={398 - extension}", packet);
        Assert.Equal(packet, await Say("official forms"));
        await TransferDraft(sample, packet);
        await Enter("payments 24300 0 0 1000");
        Assert.DoesNotContain("CA-W2/", await Say("official forms"));
    }

    [Fact]
    public async Task Photo2025RefundStillRequiresPrivateInstallmentReview()
    {
        await Photo2025(120000, 1000);
        await Enter("eic none", "resident CA standard 0", "payments 1000 0 0 10000 1000",
            "state CA payments 2200 100 300", "records checked");
        var result = await Say("official forms");
        Assert.Contains("CA-W2/2 0 10000.00,2200.00,100.00,300.00,1000.00 ", result);
        Assert.Contains("33=12000 34=", result);
        Assert.Contains("paid=4400 over=", result);
        Assert.Contains("Form 2210 and FTB 5805", result);
        Assert.Contains("Keep prior-year figures offline", result);
        Assert.Equal(result, await Say("official forms"));
        await TransferDraft("installments25", result);

        await Enter("payments 1000 0 0 8000 1000");
        Assert.DoesNotContain("CA-W2/2", await Say("official forms"));
        await Enter("records checked");
        var updated = await Say("official forms");
        Assert.Contains("CA-W2/2 0 8000.00,2200.00,100.00,300.00,1000.00 ", updated);
        Assert.DoesNotContain("33=12000", updated);
    }

    [Fact]
    public async Task Photo2025SeparatesExtensionFromEstimatedPaymentsAndReopensOnCorrection()
    {
        await Photo2025(60000, 6000);
        await Enter("eic none", "resident CA standard 0", "state CA paid 1800", "payments 6000 0 0 0 405", "records checked");
        var result = await Say("official forms");
        Assert.Contains("CA-W2/2 0 0.00,0.00,0.00,0.00,405.00 ", result);
        Assert.Contains("S3 10=405 15=405", result);
        Assert.Contains("26=0 28=0 27a=0 31=405 32=405 33=6405 34=3459", result);
        await TransferDraft("extension25", result);
        await Enter("payments 6000 0 0 0");
        Assert.DoesNotContain("CSWEET-2025", await Say("official forms"));
        await Enter("records checked");
        var corrected = await Say("official forms");
        Assert.DoesNotContain("S3 ", corrected);
        Assert.Contains("CA-W2/1 ", corrected);
        Assert.Contains("33=6000 34=3054", corrected);
        await Enter("personal 2026");
        Assert.Contains("2025 only", await Say("payments 6000 0 0 0 405"));
        Assert.False(Case("personal-2026").GetProperty("amounts").TryGetProperty("paid", out _));
    }

    [Fact]
    public async Task Photo2025ReconcilesEstimatesAndAppliedAmountsBeforeExport()
    {
        await Photo2025(60000, 6000);
        await Enter("eic none", "resident CA standard 0", "state CA paid 2600", "records checked");
        Assert.Contains("state CA payments", await Say("official forms"));
        Assert.Contains("No change", await Say("state CA payments 99999999 0 0"));
        Assert.Contains("ESTIMATES APPLIED EXTENSION", await Say("state CA payments 300 -5 10"));
        await Enter("payments 6000 0 0 500.50", "state CA payments 300.25 200 299.25");
        Assert.DoesNotContain("CA-W2/2", await Say("official forms"));
        await Enter("records checked");
        var result = await Say("official forms");
        Assert.Contains("CA-W2/2 0 500.50,300.25,200.00,299.25,0.00 ", result);
        Assert.Contains("33=6500.5 34=3554.5", result);
        Assert.Contains("paid=2599.5 over=2155.5", result);
        Assert.Contains("withheld=1800 estimates=300.25 applied=200 extension=299.25", result);
        Assert.Equal(result, await Say("official forms"));
        await TransferDraft("estimates25", result);

        // Corrections replace the aggregate. Never infer categories from an excess payment.
        await Enter("state CA paid 2600", "records checked");
        var changed = await Say("official forms");
        Assert.DoesNotContain("CA-W2/2", changed);
        Assert.DoesNotContain("estimates=", changed);
        await Enter("state CA payments 0 50 0", "payments 6000 0 0 0", "records checked");
        Assert.Contains("CA-W2/2 0 0.00,0.00,50.00,0.00,0.00 ", await Say("official forms"));
        await Enter("payments 6000 40 0 0", "records checked");
        Assert.Contains("Official form transfer unavailable", await Say("official forms"));
    }
}
