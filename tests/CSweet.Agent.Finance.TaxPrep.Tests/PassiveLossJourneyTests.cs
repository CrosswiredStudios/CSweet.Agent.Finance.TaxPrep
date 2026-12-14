using System.Text.RegularExpressions;

namespace CSweet.Agent.Finance.TaxPrep.Tests;

public partial class IntakeTests
{
    private async Task LossCase(int wages, int properties, int shares)
    {
        await Photo2025(wages, 12000);
        await Enter("interview", "jobs 1", $"properties {properties}", $"k1s {shares}");
        foreach (var (name, mortgage) in new[] { ("birch", 49000), ("loft", 25000) }.Take(properties))
        {
            await Property(name);
            await Enter($"rental {name} improvements 0", $"rental {name} costs 9=600 16=1200 17=200",
                $"rental {name} interest {mortgage}");
        }
    }

    [Fact]
    public async Task Photo2025AllocatesPassiveLossesAndRejectsStaleConfirmations()
    {
        await LossCase(120000, 2, 2);
        Assert.EndsWith("Next field · add k1", await Say("interview"));
        await Enter("k1 north primary 1065 12000 0 0 0", "k1 north primary treatment passive passive",
            "k1 north primary confirm", "k1 south spouse 1065 8000 0 0 0",
            "k1 south spouse treatment nonpassive passive", "k1 south spouse confirm");
        var preview = await Say("interview");
        Assert.Contains("Modified income 128,000.00", preview);
        Assert.Contains("Special allowance 11,000.00", preview);
        Assert.Contains("allowed 18,400.00 USD · suspended 13,600.00", preview);
        Assert.Contains("allowed 4,600.00 USD · suspended 3,400.00", preview);
        var command = Regex.Match(preview, @"passive confirm [0-9a-f]{12}").Value;
        Assert.EndsWith("Next field · " + command, preview);
        await TransferDraft("loss-question25", preview);
        await Enter(command, "rental birch confirm", "rental loft confirm", "qbi none",
            "resident CA standard 0", "state CA paid 1800", "records checked");
        var reply = await Say("official forms");
        Assert.Contains("CA-ROWS/1 birch,loft|north:primary,south:spouse|0|pal", reply);
        Assert.Contains("A21=-32000 A22=18400", reply);
        Assert.Contains("B21=-8000 B22=4600", reply);
        Assert.Contains("26=-23000 32=20000 41=-3000", reply);
        Assert.Contains("8=-3000 9=117000", reply);
        await TransferDraft("loss-official25", reply);
        await Say(command);
        Assert.Equal(reply, await Say("official forms"));
        await Enter("k1 south spouse treatment passive passive", "k1 south spouse confirm");
        Assert.Contains("Review the current amounts", await Say(command));
        Assert.Contains("Special allowance 15,000.00", await Say("interview"));
        Assert.DoesNotContain("CA-E/1", await Say("official forms"));
        await Enter("passive manual");
        Assert.Contains("passive confirm", await Say("questions"));
        Assert.DoesNotContain("CA-E/1", await Say("official forms"));
    }

    [Fact]
    public async Task StructuralAssetEditsReopenPassiveReviewEvenAtIdenticalRoundedLoss()
    {
        await LossCase(120000, 1, 0);
        await Enter("rental birch improvements 12000",
            "rental birch building 110000 2022 2 addition 6000 4 addition 6000 8");
        var command = Regex.Match(await Say("passive"), @"passive confirm [0-9a-f]{12}").Value;
        Assert.NotEmpty(command);
        await Enter(command, "rental birch confirm", "rental birch building 110000 2022 2 addition 6000 5 addition 6000 7");
        Assert.Contains("Review the current amounts", await Say(command));
        Assert.DoesNotContain(command, await Say("passive"));
        await Enter("rental birch building 110000 2022 2 prior sl 11500 addition 6000 5 addition 6000 7");
        command = Regex.Match(await Say("passive"), @"passive confirm [0-9a-f]{12}").Value;
        Assert.NotEmpty(command);
        await Enter(command, "rental birch confirm",
            "rental birch building 110000 2022 5 prior sl 10500 addition 6000 5 addition 6000 7");
        Assert.DoesNotContain(command, await Say("passive"));
        await Enter("rental birch depreciation 4236");
        Assert.DoesNotContain("passive confirm", await Say("passive"));
    }

    [Theory]
    [InlineData(100000, "25,000.00", "7,000.00")]
    [InlineData(120000, "15,000.00", "17,000.00")]
    [InlineData(150000, "0.00", "32,000.00")]
    public async Task Photo2025RentalAllowancePhaseout(int wages, string allowed, string suspended)
    {
        await LossCase(wages, 1, 0);
        var preview = await Say("passive");
        Assert.Contains($"allowed {allowed} USD · suspended {suspended} USD", preview);
        await Enter("rental birch personal 1");
        Assert.Contains("separately", await Say("passive"));
        Assert.DoesNotContain("CA-E/1", await Say("official forms"));
    }
}
