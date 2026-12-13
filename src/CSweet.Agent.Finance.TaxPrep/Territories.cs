using System.Text;

namespace CSweet.Agent.Finance.TaxPrep;

internal sealed partial class ReturnFile
{
    private IEnumerable<(string Key, string Prompt)> TerritoryQuestions(string code, StateSheet sheet)
    {
        if (Form is not ("1040" or "1120")) yield break;
        string prefix = "state " + code + " ";
        if (code != "PR" && sheet.TaxCode == "")
            yield return (prefix + "code", code == "AS" ?
                "Have you confirmed the applicable American Samoa historical schedule and local amendments? Answer historical or review." :
                "Have you verified the territory mirror rules for this filing and year? Answer mirror or review.");
        if (sheet.TaxCode != "review" && !sheet.Lines.ContainsKey("base"))
            yield return (prefix + "base", "What is the territory's separately reviewed ordinary taxable base after adjustments?");
        if (!Business && code is "MP" or "AS" && !sheet.Lines.ContainsKey("wages"))
            yield return (prefix + "wages", code == "MP" ? "CNMI taxable wages for Part A line 5?" : "Wages subject to American Samoa wage tax?");
        if (Business && code is "PR" or "VI" && !sheet.Lines.ContainsKey("surtaxbase"))
            yield return (prefix + "surtaxbase", code == "PR" ? "Puerto Rico surtax income after the applicable exemption?" : "Reviewed Virgin Islands corporate tax subject to surtax, before the surtax itself?");
    }

    private void TerritoryDraft(StringBuilder output, string code, StateSheet sheet)
    {
        if (Form is not ("1040" or "1120"))
        {
            output.AppendLine("Confirm territory entity classification, owner allocations and local business taxes.");
            return;
        }
        var l = sheet.Lines;
        if (!Business && l.TryGetValue("wages", out var wages))
        {
            if (code == "AS") output.AppendLine($"[AS wage tax check](https://asbar.org/code-annotated/11-0607-wage-tax/) · {Money(.02m * wages)}. Reconcile separately.");
            if (code == "MP")
            {
                decimal rate = wages switch
                {
                    <= 1000 => 0,
                    <= 5000 => 2,
                    <= 7000 => 3,
                    <= 15000 => 4,
                    <= 22000 => 5,
                    <= 30000 => 6,
                    <= 40000 => 7,
                    <= 50000 => 8,
                    _ => 9
                };
                output.AppendLine($"CNMI Part A wage check · {Money(wages * rate / 100)} before credits. Reconcile earnings tax, withholding and rebate separately.");
            }
        }
        if (code != "PR" && sheet.TaxCode != (code == "AS" ? "historical" : "mirror"))
        {
            output.AppendLine("Ordinary tax withheld pending confirmation of the applicable territory code. Use “questions” to review.");
            return;
        }
        if (!l.TryGetValue("base", out var taxable)) return;
        string status = sheet.Filing == "" ? Filing : sheet.Filing;
        if (!Business && status == "") return;
        if (code == "PR")
        {
            if (!Business)
            {
                decimal regular = Progressive(taxable, [9000, 25000, 41500, 61500], [0, 7, 14, 25, 33]);
                output.AppendLine($"Puerto Rico initial regular tax · {Money(regular)} before percentage reductions, gradual adjustment, alternate tax, preferential rates and credits.");
            }
            else
            {
                decimal normal = taxable * .185m;
                output.AppendLine($"Puerto Rico normal corporate tax · {Money(normal)}.");
                if (l.TryGetValue("surtaxbase", out var excess))
                {
                    decimal surtax = Progressive(excess, [75000, 125000, 175000, 225000, 275000], [5, 15, 16, 17, 18, 19]);
                    output.AppendLine($"Surtax · {Money(surtax)}. Combined check · {Money(normal + surtax)} before minimum tax, credits and incentives.");
                }
            }
            return;
        }
        if (code == "AS")
        {
            if (Business)
            {
                decimal tax = Progressive(taxable, [50000, 75000, 650000], [15, 25, 34, 44]) + Math.Clamp((taxable - 100000) * .05m, 0, 11750);
                output.AppendLine($"[AS corporate comparison](https://asbar.org/code-annotated/11-0533-partial-recoupment-of-corporate-taxes/) · {Money(tax)}. Verify applicability and exemptions with the Tax Office.");
            }
            else
            {
                decimal[] edges = status switch
                {
                    "single" => [26250, 63550, 132600, 288350],
                    "separate" => [21925, 52975, 80725, 144175],
                    "head of household" => [35150, 90800, 147050, 288350],
                    _ => [43850, 105950, 161450, 288350]
                };
                decimal historical = Progressive(taxable, edges, [15, 28, 31, 36, 39.6m]);
                output.AppendLine($"[AS historical comparison](https://www.irs.gov/pub/irs-prior/i1040tt--2000.pdf) · {Money(historical)} under the 2000 rate schedule before table rounding. Check territorial modifications and minimum tax.");
            }
            return;
        }
        decimal mirror = Business ? taxable * .21m : OrdinaryTax(taxable, Rules(Year, status).Edges, Year);
        output.AppendLine($"Confirmed mirror basis · ordinary comparison {Money(mirror)}. Verify local modifications, allocation, rebates, credits and separate levies.");
        if (code == "VI" && Business && l.TryGetValue("surtaxbase", out var liability))
            output.AppendLine($"[USVI corporate surtax check](https://bir.vi.gov/content/booklets/tax_structure.pdf) · {Money(liability * .10m)} on reviewed tax.");
    }
}
