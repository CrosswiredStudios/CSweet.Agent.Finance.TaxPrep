using System.Text;
using System.Text.Json;

namespace CSweet.Agent.Finance.TaxPrep;

internal sealed partial class ReturnFile
{
    internal sealed record Reference(string Individual, string Corporate);
    internal static readonly Dictionary<string, Reference> Sources2026 = ReadReferences();

    private static Dictionary<string, Reference> ReadReferences()
    {
        using var stream = typeof(ReturnFile).Assembly.GetManifestResourceStream(
            "CSweet.Agent.Finance.TaxPrep.Sources2026.json")!;
        return JsonSerializer.Deserialize<Dictionary<string, Reference>>(stream, JsonSerializerOptions.Web)!;
    }

    internal static string RegionalSource(string code, bool business)
    {
        var sources = Sources2026[code];
        return business ? sources.Corporate : sources.Individual;
    }

    private string BasisNote(string code) => (Form, code) switch
    {
        (_, "PR") => "Check Puerto Rico source, bona fide residence, exclusions and Hacienda reporting.",
        (_, "AS") => "Check American Samoa source, residence and potential Form 4563 treatment.",
        (_, "GU" or "MP") => "Verify the mirror-code return, allocation and any Form 5074 requirement.",
        (_, "VI") => "Check USVI mirror-code filing and any Form 8689 allocation.",
        ("1040", "ID") => "Use only the state taxable remainder above the zero-rate allowance.",
        ("1040", "OH") => "Use Ohio taxable nonbusiness income. Reconcile taxable business income separately.",
        ("1040", "MS") => "Use one person's total taxable income before the zero band. Compute spouses separately.",
        ("1040", "CA") => "Use Form 540 line 19. Check the official table through 100,000 and the additional tax above one million.",
        ("1040", "MA") => "Ordinary Part B income only. Surtax assumes no other taxable income.",
        ("1040", "NY") => "Supply “state NY agi” for benefit recapture. Check any city return separately.",
        ("1040", "CT") => "Supply “state CT agi” for add-back and recapture. Check personal tax credits separately.",
        ("1040", "MD" or "IN") => "Check county tax and state withholding separately.",
        ("1040", "WA") => "Review Washington capital gains and any business activity.",
        ("1040", "PA") => "Use PA taxable income by class. Check local earned income tax.",
        ("1040", "SC") => "Use South Carolina taxable income after the 2026 state deduction and modifications.",
        ("1040", "MT") => "Use ordinary income only. Apply the capital gains schedule separately.",
        ("1040", "MI" or "KY" or "OR") => "Check applicable city, district and payroll taxes.",
        ("1120", "IL") => "Regular income tax only. Compute replacement tax separately.",
        ("1120", "CT") => "Before surtax and minimum. Compare the capital base and check combined filing.",
        ("1120", "NY") => "Business income base only. Compare capital, minimum, MTA and city taxes.",
        ("1120", "NJ") => "Supply entire net income before allocation with “state NJ entire <amount>”. Check minimum and transit fees.",
        ("1120", "CA") => "General corporations only. Check franchise minimum, first-year treatment, AMT and financial institutions.",
        ("1120", "NH") => "Business profits tax only. Reconcile business enterprise tax and offset.",
        ("1120", "FL") => "Use apportioned taxable income after the applicable Florida exemption.",
        ("1120", "TN") => "Use net earnings after applicable excise deductions. Check franchise liability.",
        ("1120", "OR") => "Check the sales-based minimum and corporate activity tax separately.",
        ("1120", "MA") => "Income measure only. Review the non-income measure and minimum excise.",
        ("1120", "SD") => "Check financial institution franchise rules.",
        ("1120", "WY") => "Check annual report license tax.",
        ("1120", "TX") => "Use apportioned margin for the applicable report year. Check annualized revenue and reporting period.",
        ("1120", "NV") => "Use Nevada gross revenue after adjustments, before the 4 million exclusion. Check the fiscal period.",
        ("1120", "WA") => "Use taxable Washington receipts by B&O classification. Check thresholds and credits.",
        ("1120", "OH") => "Use Ohio taxable gross receipts before the annual exclusion. Check group status.",
        _ => "Use the jurisdiction's taxable amount after its adjustments, exemptions and deductions."
    };

    internal string RegionalGuide(string code)
    {
        if (!Sources2026.ContainsKey(code)) return "Use a two-letter state, district or territory code.";
        string route = Territory(code) ? "US territory review" : Alternative(code, Business)
            ? "No general " + (Business ? "C corporation net-income schedule" : "individual wage-income schedule")
            : Business && Form != "1120" ? "Confirm classification and entity-specific filing rules. The linked corporate schedule applies only to qualifying corporations"
            : Business ? "General C corporation rate check" : "Full-year resident rate check";
        return $"[2026 {code} reference]({RegionalSource(code, Business)}) · {route}. " + BasisNote(code);
    }

    private const string CaliforniaIncome = "Enter “state CA revenue AMOUNT” for reviewed California total income from Form 568 Schedule IW after applicable sourcing. Exclude other entities. Do not substitute net profit or raw bank deposits.";

    private static void CaliforniaPartnership(StringBuilder output, StateSheet sheet)
    {
        if (sheet.Activity != "llc")
        {
            output.AppendLine(sheet.Activity == "partnership" ? "Review Form 565 and each partner's California Schedule K-1." :
                "Verify legal form, annual tax exceptions and Form 565 or 568. No LLC charges assumed.");
            return;
        }
        output.AppendLine("[California LLC](https://www.ftb.ca.gov/file/business/types/limited-liability-company/index.html) · " +
            "Check 2026 Schedule IW, Schedule R sourcing, each member's Schedule K-1 (568), nonconsenting nonresident tax and elective pass-through tax separately.");
        if (!sheet.Lines.TryGetValue("revenue", out decimal amount)) { output.AppendLine(CaliforniaIncome); return; }
        var income = decimal.Round(amount, 0, MidpointRounding.AwayFromZero);
        decimal fee = CaliforniaFee(income);
        output.AppendLine($"Form 568 · California total income rounded {Money(income)} · " +
            $"[line 2 fee](https://www.ftb.ca.gov/forms/2026/2026-3536.pdf) {Money(fee)} · " +
            $"[regular annual tax](https://www.ftb.ca.gov/forms/2026/2026-3522.pdf) {Money(California.AnnualTax)} · combined {Money(California.AnnualTax + fee)}.");
        output.AppendLine("Reconcile FTB 3522 and 3536 payments once. Check exceptions, prior estimates, penalties and interest. The amounts above do not replace reviewed liability.");
        if (sheet.Lines.TryGetValue("tax", out var reviewed) && reviewed != California.AnnualTax + fee)
            output.AppendLine($"Explain the difference of {Money(Math.Abs(reviewed - California.AnnualTax - fee))} from the reviewed California liability.");
    }

    private void RegionalDraft(StringBuilder output, string code, StateSheet sheet)
    {
        output.AppendLine(RegionalGuide(code));
        if (Territory(code))
        {
            output.AppendLine("Use a separately reviewed territory return. Confirm residence, sourcing and the filing destination. " +
                "[IRS territory guide](https://www.irs.gov/publications/p570) · verify the edition. No automatic mainland substitution.");
            if (sheet.Scope is "resident" or "nexus") TerritoryDraft(output, code, sheet);
            return;
        }
        if (sheet.Scope is "" or "review") return;
        if (Business && Form == "") return;
        if (Business && Form != "1120")
        {
            if (code == "CA" && Form == "1065") CaliforniaPartnership(output, sheet);
            output.AppendLine(Form == "1040sc"
                ? "Reconcile this business with its owner's individual state return. Check independent business levies."
                : "Check pass-through entity elections, owner allocation and withholding, composite filing and entity minimums.");
            if (!Alternative(code, true)) return;
        }
        if (!Business && sheet.Scope != "resident")
        {
            output.AppendLine("Use the jurisdiction's part-year or nonresident allocation worksheet. Resident rate calculation withheld.");
            return;
        }
        var lines = sheet.Lines;
        if (Alternative(code, Business))
        {
            if (Business) AlternativeBusiness(output, code, sheet);
            return;
        }
        var check = RateCheck(code, sheet);
        if (check == null) return;
        output.AppendLine($"2026 {(Business ? "general C corporation" : check.Filing)} rate check · {Money(check.Regular)}. " +
            "Before credits, special adjustments, alternative bases, minimums and final table rounding.");
        if (check.Adjusted == null)
        {
            output.AppendLine("Confirm state AGI and taxable income before computing recapture or applying credits.");
            return;
        }
        if (!Business && code is "NY" or "CT")
            output.AppendLine($"Tax including rate phase-out and recapture · {Money(check.Adjusted.Value)} before credits.");
        if (check.Modeled is decimal modeled)
        {
            output.AppendLine($"Provisional after supplied credits and additional taxes · {Money(modeled)}.");
            if (lines.TryGetValue("tax", out var reviewed) && Math.Abs(reviewed - modeled) > 1)
                output.AppendLine($"Review {Money(Math.Abs(reviewed - modeled))} difference against the official worksheet.");
        }
    }

    private sealed record RegionalCheck(string Filing, decimal Regular, decimal? Adjusted, decimal? Modeled);

    private RegionalCheck? RateCheck(string code, StateSheet sheet)
    {
        var lines = sheet.Lines;
        var filing = sheet.Filing == "" ? Filing : sheet.Filing;
        if (Year != 2026 || Territory(code) || Alternative(code, Business) ||
            (Business ? Form != "1120" || sheet.Scope != "nexus" : sheet.Scope != "resident" || filing == "") ||
            !lines.TryGetValue("base", out var basis)) return null;
        decimal? entire = lines.TryGetValue("entire", out var net) ? net : null;
        if (Business && code == "NJ" && entire == null) return null;
        var regular = Business ? Corporate2026(code, basis, entire) : Resident2026(code, filing, basis);
        if (code == "CA" && !Business && sheet.Calculation != null) regular = CaliforniaTax(filing, basis);
        var adjusted = regular;
        if (!Business && code is "NY" or "CT")
        {
            if (!lines.TryGetValue("agi", out var agi) || agi < basis)
                return new(filing, regular, null, null);
            adjusted = code == "CT" ? regular + ConnecticutAdjustment(agi, filing)
                : NewYorkRecapture(agi, basis, filing, regular);
        }
        decimal? modeled = lines.TryGetValue("credits", out var credits) && lines.TryGetValue("additional", out var other)
            ? Math.Max(0, adjusted - credits) + other : null;
        return new(filing, regular, adjusted, modeled);
    }

    private static void AlternativeBusiness(StringBuilder output, string code, StateSheet sheet)
    {
        var l = sheet.Lines;
        if (!l.TryGetValue("base", out var basis)) return;
        if (code == "OH")
            output.AppendLine($"Ohio CAT annual check before credits · {Money(Math.Max(0, basis - 6000000) * .0026m)}. Reconcile quarterly filings.");
        if (code == "TX")
        {
            if (l.TryGetValue("revenue", out var gross) && gross <= 2650000)
                output.AppendLine("Below or at the general 2026 report-year no-tax-due threshold. Verify group eligibility and information reports.");
            else if (l.ContainsKey("revenue") && sheet.Activity is "retail" or "wholesale" or "general")
                output.AppendLine($"Texas franchise rate check on apportioned margin · {Money(basis * (sheet.Activity == "general" ? .0075m : .00375m))}. Check the minimum payment rule and alternative EZ method.");
            else output.AppendLine("Supply annualized revenue and activity retail, wholesale or general for the regular franchise method.");
        }
        if (code == "NV")
        {
            if (NevadaRate(sheet.Activity) is decimal nv)
                output.AppendLine($"Nevada commerce tax check · {Money(Math.Max(0, basis - 4000000) * nv)}. Category {sheet.Activity}.");
            else output.AppendLine("Enter the two or three digit NAICS category from the Nevada return, retail or professional.");
        }
        if (code == "WA")
        {
            decimal? rate = sheet.Activity switch
            {
                "retail" => .00471m,
                "manufacturing" => .00484m,
                "service" when l.TryGetValue("prior", out var prior) => prior < 1000000 ? .015m : prior < 5000000 ? .0175m : .021m,
                _ => null
            };
            if (rate == null) output.AppendLine("Specify retail, manufacturing or service. For service provide prior-year taxable service income. Check other classifications separately.");
            else output.AppendLine($"B&O rate check · {Money(basis * rate.Value)}. Verify affiliated group, credits, surcharges and classification. [Service bands](https://dor.wa.gov/forms-publications/publications-subject/special-notices/service-and-other-activities-rate-changes)");
        }
    }
}
