using System.Globalization;
using System.Text;

namespace CSweet.Agent.Finance.TaxPrep;

internal sealed partial class ReturnFile
{
    internal const string StateCalculationHelp = """
        For 2025 only, use “resident CA standard COUNT” with the verified count of California dependent exemptions. This confirms full-year residence, federal AGI with only recorded California annual tax additions from K-1s, standard deduction, regular personal exemptions, no other credits, taxes or penalties, and full health coverage. Use “resident CA compare COUNT” with the same assumptions except for the standard deduction after confirming the 2025 Schedule A worksheet. Otherwise supply the reviewed amounts below.
        Complete the 2025 or 2026 federal income interview first. For full-year residents whose calculation starts with federal AGI, use “resident CA SUBTRACTIONS ADDITIONS DEDUCTION CREDITS ADDITIONAL” with reviewed state amounts. Enter total allowable deductions, exemption and other nonrefundable credits after limits, and additional taxes excluding California's 1% behavioral health tax. Review conformity, alternate bases and credit limits separately.
        This replaces the state base and credit fields. California also computes regular tax and replaces liability. For other states use the rate comparison and enter reviewed liability with “state XX tax AMOUNT”. Enter withholding, estimates and refundable credits with “state XX paid AMOUNT”.
        For a regular California partnership LLC enter reviewed Schedule IW income with “state CA revenue AMOUNT” then “llctax calculate” only if no other taxes or adjustments apply. Use “resident CA clear” or “llctax clear” to withdraw calculated figures and enter manual amounts.
        """;

    public sealed record StateCalculation(string Status, decimal StartingAmount, decimal Subtractions,
        decimal Additions, decimal Deduction, decimal Credits, decimal OtherTax, string? EditionId = null, int? StandardDependents = null,
        int? ReviewedChildren = null, int? ReviewedOthers = null);

    private static readonly Lazy<int[][]> California2025 = new(() => LoadCalifornia(2025));
    private static readonly Lazy<int[][]> California2026 = new(() => LoadCalifornia(2026));
    private static int[][] LoadCalifornia(int year)
    {
        using var reader = new StreamReader(typeof(ReturnFile).Assembly.GetManifestResourceStream(
            $"CSweet.Agent.Finance.TaxPrep.CaliforniaTable{year}.csv")!);
        var csv = reader.ReadToEnd().ReplaceLineEndings("\n");
        if (Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(csv))) != TaxEdition.For(year).California.TableSha256)
            throw new InvalidDataException("Unexpected FTB tax table edition.");
        List<int[]> rows = [];
        using var cells = new StringReader(csv);
        while (cells.ReadLine() is string line)
        {
            var values = line.Split(',').Select(x => int.Parse(x, CultureInfo.InvariantCulture)).ToArray();
            if (values.Length != 4 || values[0] != Math.Min(100000, 50 + rows.Count * 100))
                throw new InvalidDataException("Invalid FTB table.");
            rows.Add(values);
        }
        return rows.Count == 1001 ? rows.ToArray() : throw new InvalidDataException("Incomplete FTB table.");
    }

    private static decimal Dollars(decimal value) => decimal.Round(value, 0, MidpointRounding.AwayFromZero);

    // FTB 540 line 31. Use the published fixed amount and round the excess
    // percentage to cents before rounding the final sum to dollars.
    internal static decimal CaliforniaTax(string filing, decimal taxable, int year)
    {
        decimal amount = Dollars(taxable);
        int column = filing switch
        {
            "single" or "separate" => 1, "joint" or "surviving spouse" => 2, "head of household" => 3,
            _ => throw new ArgumentException("Confirm California filing status.")
        };
        if (taxable < 0) throw new ArgumentOutOfRangeException(nameof(taxable));
        var table = year switch { 2025 => California2025, 2026 => California2026, _ => throw new ArgumentOutOfRangeException(nameof(year)) };
        if (amount <= 100000) return table.Value[((int)amount + 49) / 100][column];
        var bands = TaxEdition.For(year).Resident["CA"].For(filing);
        int bracket = bands.Edges.Count(edge => amount > edge);
        decimal floor = bracket == 0 ? 0 : bands.Edges[bracket - 1];
        decimal excess = decimal.Round((amount - floor) * bands.Rates[bracket] / 100, 2, MidpointRounding.AwayFromZero);
        return Dollars(TaxEdition.For(year).California.FixedTax[column - 1][bracket] + excess);
    }

    private StateFees California => Edition.California;
    private decimal CaliforniaFee(decimal income)
    {
        for (int i = California.Floors.Length - 1; i >= 0; i--)
            if (Dollars(income) >= California.Floors[i]) return California.Fees[i];
        return 0;
    }

    private decimal BehavioralTax(decimal basis) =>
        Dollars(Math.Max(0, Dollars(basis) - California.HealthThreshold) * California.HealthRate);
    private string StateStatus(StateSheet s) => s.Filing == "" ? Filing : s.Filing;

    private static void DropCalculation(StateSheet s)
    {
        if (s.Calculation is not { } previous) return;
        s.Calculation = null;
        s.Lines.Remove("tax");
        if (previous.Status == "llc") return;
        foreach (var key in new[] { "base", "agi", "additional", "credits" }) s.Lines.Remove(key);
        s.Row = null;
    }

    private string? AnswerStateCalculation(string text)
    {
        var w = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool llc = w[0] == "llctax";
        string code = llc ? "CA" : w[1].ToUpperInvariant();
        if (!HasReturnEdition || Year == 2025 && code != "CA" || Business != llc || !States.TryGetValue(code, out var s)) return StateCalculationHelp;
        int? dependents = null;
        if (Year == 2025 && w is ["resident", "ca", "standard" or "compare", var count])
        {
            if (!int.TryParse(count, NumberStyles.None, CultureInfo.InvariantCulture, out int n) || n is < 0 or > 30 ||
                Family is { Confirmed: false } || Flags.Intersect(["senior", "blind", "dependent"]).Any() ||
                StateStatus(s) != Filing || Filing is not ("joint" or "single" or "head of household" or "surviving spouse"))
                return StateCalculationHelp;
            var r = Edition.ResidentDefaults;
            bool couple = Filing is "joint" or "surviving spouse";
            decimal exemptions = (couple ? 2 : 1) * r.Personal + n * r.Dependent;
            decimal standard = Filing == "single" ? r.Single : r.Household;
            if (w[2] == "compare")
            {
                if (ItemizationReview == null || DeductionIssue() != null) return "Complete and confirm Schedule A first.";
                standard = Math.Max(standard, CompareDeductions(ItemizationReview.Expenses).CaliforniaTotal);
            }
            else if (ItemizationReview != null) return "Use “resident CA compare COUNT” to review the larger deduction.";
            dependents = n;
            if (MemberAdditionIssue(out var netAddition) is { } issue) return issue;
            w = ["resident", "ca", Math.Max(0, -netAddition).ToString(CultureInfo.InvariantCulture),
                Math.Max(0, netAddition).ToString(CultureInfo.InvariantCulture), standard.ToString(CultureInfo.InvariantCulture),
                exemptions.ToString(CultureInfo.InvariantCulture), "0"];
        }
        if (w is ["resident", _, "clear"] or ["llctax", "clear"])
        {
            if (s.Calculation == null) return "No active calculation to clear.";
            DropCalculation(s);
        }
        else if (llc && w is [_, "calculate"] && Form == "1065" && s.Scope == "nexus" && s.Activity == "llc" &&
                 s.Lines.TryGetValue("revenue", out var revenue))
        {
            s.Calculation = new("llc", revenue, 0, 0, 0, 0, 0, Edition.Fingerprint);
            s.Lines["tax"] = California.AnnualTax + CaliforniaFee(revenue);
            s.CaliforniaReviewPending = false;
        }
        else if (!llc && w.Length == 7 && s.Scope == "resident" && !Territory(code) && !Alternative(code, false) &&
                 Amount(w[2], out var sub) && Amount(w[3], out var add) && Amount(w[4], out var deduction) &&
                 Amount(w[5], out var credits) && Amount(w[6], out var other))
        {
            if (Filing is "" or "separate" || Flags.Length == 0 || Flags.Intersect(["investments", "dependent"]).Any() ||
                Fields().Any(f => !Amounts.ContainsKey(f.Field)) || ActivityQuestions().Any() || OwnershipQuestions().Any() ||
                WageMismatch || PendingW2 != null || PaymentReviewPending)
                return "Complete and reconcile federal income before calculating a resident worksheet. Use “questions”.";
            decimal Round(decimal amount) => code == "CA" ? Dollars(amount) : amount;
            var calc = new StateCalculation(StateStatus(s), Round(FederalIncome(null).AGI), Round(sub), Round(add),
                Round(deduction), Round(credits), Round(other), Edition.Fingerprint, dependents,
                Family?.Children, Family?.Others);
            if (dependents != null)
            {
                var r = Edition.ResidentDefaults;
                decimal limit = Filing is "joint" or "surviving spouse" ? r.JointLimit :
                    Filing == "single" ? r.SingleLimit : r.HeadLimit;
                if (calc.StartingAmount > limit)
                    return "Complete the Form 540 line 32 limitation worksheet and use the reviewed resident amounts.";
            }
            decimal agi = calc.StartingAmount - calc.Subtractions + calc.Additions;
            if (agi < 0) return "Review negative state AGI, losses and carryovers separately.";
            decimal basis = Math.Max(0, agi - calc.Deduction);
            s.Calculation = calc;
            s.Lines["base"] = basis;
            s.Lines["credits"] = calc.Credits;
            s.Lines["additional"] = calc.OtherTax + (code == "CA" ? BehavioralTax(basis) : 0);
            if (code is "NY" or "CT") s.Lines["agi"] = agi;
            if (code == "CA")
            {
                s.Lines["tax"] = Math.Max(0, CaliforniaTax(calc.Status, basis, Year) - calc.Credits) + s.Lines["additional"];
                s.WageLiabilityPending = false;
            }
            else s.Lines.Remove("tax");
            s.Row = null;
        }
        else return StateCalculationHelp;
        RecordsChecked = false;
        return null;
    }

    private string? StateCalculationIssue(string code, StateSheet s)
    {
        if (s.Calculation is not { } calc) return null;
        if (calc.EditionId != Edition.Fingerprint) return calc.Status == "llc"
            ? "Rules changed. Use “llctax calculate” again or “llctax clear”."
            : $"Rules changed. Re-enter “resident {code}” or use “resident {code} clear”.";
        if (calc.Status == "llc")
            return s.Scope != "nexus" || s.Activity != "llc" || s.Lines.GetValueOrDefault("revenue") != calc.StartingAmount
                ? "Recheck California classification and income. Use “llctax calculate” or “llctax clear”." : null;
        if (code == "CA" && Year == 2025 && calc.StandardDependents != null &&
            (MemberAdditionIssue(out var adjustment) != null || calc.Additions != Math.Max(0, adjustment) || calc.Subtractions != Math.Max(0, -adjustment)))
            return "California K-1 additions or passive balances changed. Recheck the member amounts and re-enter “resident CA”.";
        if (calc.StandardDependents != null && (Flags.Intersect(["senior", "blind", "dependent"]).Any() ||
            Family is { Confirmed: false } || calc.Status != Filing ||
            calc.ReviewedChildren != Family?.Children || calc.ReviewedOthers != Family?.Others))
            return "Recheck the California exemptions with “resident CA” after editing the household.";
        decimal agi = FederalIncome(null).AGI;
        if (s.Scope != "resident" || StateStatus(s) != calc.Status || calc.StartingAmount != (code == "CA" ? Dollars(agi) : agi) ||
            s.WageLiabilityPending && code == "CA")
            return $"Federal income or filing assumptions changed. Re-enter “resident {code}” with reviewed values or use “resident {code} clear”.";
        return null;
    }

    internal string CalculationSummary(string code)
    {
        if (!States.TryGetValue(code, out var s) || s.Calculation == null) return "";
        var text = new StringBuilder();
        WriteCalculation(text, code, s);
        if (s.Lines.TryGetValue("tax", out var tax)) text.AppendLine($"Calculated liability {Money(tax)}. Review before relying on this amount.");
        return text.ToString();
    }

    private void ExportState(StringBuilder text, string code, StateSheet sheet)
    {
        if (sheet.Scope == "exempt") return;
        var lines = sheet.Lines;
        if (!lines.TryGetValue("tax", out var tax) || !lines.TryGetValue("paid", out var paid)) return;
        var values = new List<(string, decimal?)>();
        string method = "reviewed";
        if (sheet.Calculation is { } c)
        {
            if (c.Status == "llc")
            {
                method = "llc";
                values.AddRange([("revenue", Dollars(c.StartingAmount)), ("annual", California.AnnualTax), ("fee", CaliforniaFee(c.StartingAmount))]);
            }
            else
            {
                method = code == "CA" ? "california" : "resident";
                values.AddRange([("federal", c.StartingAmount), ("sub", c.Subtractions), ("add", c.Additions),
                    ("agi", c.StartingAmount - c.Subtractions + c.Additions), ("deduction", c.Deduction), ("basis", lines["base"]),
                    ("regular", code == "CA" ? CaliforniaTax(c.Status, lines["base"], Year) : null),
                    ("credits", c.Credits), ("health", code == "CA" ? BehavioralTax(lines["base"]) : null), ("other", c.OtherTax)]);
            }
        }
        else if (lines.TryGetValue("base", out var basis)) values.Add(("basis", basis));
        values.AddRange([("tax", tax), ("paid", paid), ("over", Math.Max(0, paid - tax)), ("due", Math.Max(0, tax - paid))]);
        if (Year == 2025 && method == "california")
        {
            var rows = ConfirmedW2.SelectMany(w => w.Boxes.States).Where(row => row.Code == "CA").ToArray();
            if (rows.Length > 0 && rows.All(row => row.Wages.HasValue))
                values.Add(("wages", Dollars(rows.Sum(row => row.Wages!.Value))));
            if (rows.Length > 0 && rows.All(row => row.Withheld.HasValue) && Dollars(rows.Sum(row => row.Withheld!.Value)) <= Dollars(paid))
                values.Add(("withheld", Dollars(rows.Sum(row => row.Withheld!.Value))));
            if (sheet.Payments540 is { Total: > 0 } payments)
            {
                values.Add(("estimates", payments.Estimates));
                values.Add(("applied", payments.Applied));
                values.Add(("extension", payments.Extension));
            }
            if (sheet.Calculation!.StandardDependents is int n)
            {
                values.Add(("dependents", n));
                values.Add(("taxpayers", sheet.Calculation.Status is "joint" or "surviving spouse" ? 2 : 1));
            }
        }
        var export = new ReviewForms();
        export.Add("STATE", values.ToArray());
        text.Append($"CSWEET-STATE/1 {code} {sheet.Scope} {method} ").Append(export.Lines);
    }

    private void WriteCalculation(StringBuilder text, string code, StateSheet s)
    {
        if (s.Calculation is not { } c) return;
        if (StateCalculationIssue(code, s) is string issue) { text.AppendLine(issue); return; }
        if (c.Status == "llc")
        {
            text.AppendLine($"Form 568 · regular LLC fee {Money(CaliforniaFee(c.StartingAmount))} plus annual tax {Money(California.AnnualTax)}. Verify Schedule IW, member withholding, elective taxes and exceptions.");
            return;
        }
        text.AppendLine($"Resident reconciliation · {c.Status}. Federal AGI {Money(c.StartingAmount)} less {Money(c.Subtractions)} plus {Money(c.Additions)} gives state AGI {Money(c.StartingAmount - c.Subtractions + c.Additions)}.");
        text.AppendLine($"Deduction {Money(c.Deduction)} · taxable {Money(s.Lines["base"])} · credits {Money(c.Credits)} · other tax {Money(c.OtherTax)}.");
        if (code == "CA")
            text.AppendLine($"Form 540 · line 19 {Money(s.Lines["base"])} · line 31 {Money(CaliforniaTax(c.Status, s.Lines["base"], Year))} · behavioral health tax {Money(BehavioralTax(s.Lines["base"]))}. Verify Schedule CA, standard or itemized deduction, exemption phaseout, coverage and other taxes.");
        else if (RateCheck(code, s)?.Modeled is decimal modeled)
            text.AppendLine($"Provisional comparison {Money(modeled)}. Confirm the starting basis, state rules and enter the reviewed liability.");
    }
}
