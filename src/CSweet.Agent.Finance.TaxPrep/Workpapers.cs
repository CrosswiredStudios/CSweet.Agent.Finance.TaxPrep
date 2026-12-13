using System.Text;

namespace CSweet.Agent.Finance.TaxPrep;

internal sealed partial class ReturnFile
{
    // IRS Rev. Proc. 2024-40 §3.01 and 2025-32 (2025 standard deduction amendments and 2026 tables).
    internal static (decimal Standard, decimal[] Edges) Rules(int year, string filing) => (year, filing) switch
    {
        (2025, "single") => (15750, [11925, 48475, 103350, 197300, 250525, 626350]),
        (2025, "separate") => (15750, [11925, 48475, 103350, 197300, 250525, 375800]),
        (2025, "joint" or "surviving spouse") => (31500, [23850, 96950, 206700, 394600, 501050, 751600]),
        (2025, "head of household") => (23625, [17000, 64850, 103350, 197300, 250500, 626350]),
        (2026, "single") => (16100, [12400, 50400, 105700, 201775, 256225, 640600]),
        (2026, "separate") => (16100, [12400, 50400, 105700, 201775, 256225, 384350]),
        (2026, "joint" or "surviving spouse") => (32200, [24800, 100800, 211400, 403550, 512450, 768700]),
        (2026, "head of household") => (24150, [17700, 67450, 105700, 201750, 256200, 640600]),
        _ => throw new ArgumentOutOfRangeException(nameof(year))
    };

    internal static decimal Progressive(decimal amount, decimal[] edges, decimal[] rates)
    {
        decimal result = 0, previous = 0;
        for (int i = 0; i < rates.Length && amount > previous; i++)
        {
            var top = i == edges.Length ? amount : edges[i];
            result += (Math.Min(amount, top) - previous) * rates[i] / 100;
            previous = top;
        }
        return result;
    }

    // Publication 1040, Tax Table below $100,000. The published cells are rounded
    // from interval midpoints. The live validation checks every cell for both editions.
    internal static decimal OrdinaryTax(decimal amount, decimal[] brackets)
    {
        decimal midpoint = amount switch
        {
            < 5 => 0,
            < 15 => 10,
            < 25 => 20,
            < 3000 => decimal.Floor(amount / 25) * 25 + 12.5m,
            < 100000 => decimal.Floor(amount / 50) * 50 + 25,
            _ => amount
        };
        var regular = Progressive(midpoint, brackets, [10, 12, 22, 24, 32, 35, 37]);
        return amount < 100000 ? decimal.Round(regular, 0, MidpointRounding.AwayFromZero) : regular;
    }

    private static void Settlement(StringBuilder output, decimal tax, decimal paid)
    {
        var diff = decimal.Round(tax, 2, MidpointRounding.AwayFromZero) - paid;
        output.AppendLine(diff > 0 ? $"Estimated balance due {Money(diff)}" : diff < 0 ?
            $"Potential overpayment {Money(-diff)} before offsets and elections" : "Payments match estimated tax.");
    }

    internal string Draft()
    {
        var output = new StringBuilder($"## {Label} · preparation draft · USD\n");
        output.AppendLine("Review before filing. No return has been signed, transmitted or paid.");
        output.AppendLine($"Classification {Entity}{Filing} · {string.Join(", ", Flags)}");
        foreach (var field in Fields())
            if (Amounts.TryGetValue(field.Field, out var n)) output.AppendLine($"- {field.Field} · {(field.Field is "aged" or "enhanced" or "blindcount" ? n.ToString("0") : Money(n))}");
        WageDraft(output);
        ActivityDraft(output);
        OwnershipDraft(output);
        DetailDraft(output);
        if (PendingW2 != null) output.AppendLine("Estimate withheld until you confirm or discard the proposed W-2.");
        else if (WageMismatch) output.AppendLine("Estimate withheld until wages and payments are reconciled.");
        else if (PaymentReviewPending) output.AppendLine("Estimate withheld until federal payment details are reviewed again.");
        else if (DeductionMismatch) output.AppendLine("Estimate withheld until itemized costs agree with expenses and line 10.");
        else if (ActivityQuestions().Any()) output.AppendLine("Estimate withheld until all activity worksheets are complete and reviewed.");
        else if (!Business && (FamilyQuestions().Any() || OwnershipQuestions().Any()))
            output.AppendLine("Estimate withheld until dependent and K-1 entries have been reviewed. See open items.");
        else if (LossReviewPending)
            output.AppendLine("Estimate withheld. Recheck allowed losses across activities, basis, at-risk and passive limits before “records checked”.");
        else if (States.Keys.Any(Territory))
            output.AppendLine("Federal calculation withheld pending territory residence, filing destination and income sourcing review.");
        else if (Business) BusinessDraft(output); else PersonalDraft(output);
        foreach (var (code, sheet) in States) StateDraft(output, code, sheet);
        LocalDraft(output);
        output.AppendLine("\n### Savings and substantiation");
        output.AppendLine("Check prior-year carryovers and reconcile all estimated payments against receipts. Count each payment once.");
        if (Business)
        {
            output.AppendLine("Compare documented costs with the full-year ledger. Separate transfers, loan principal, owner draws and personal use. Check repair versus capitalization treatment.");
            if (Flags.Contains("office")) output.AppendLine("Compare eligible home office methods after verifying exclusive and regular use. Check Form 8829.");
            if (Flags.Contains("vehicle"))
            {
                output.AppendLine("Compare eligible mileage and actual costs with dated logs. Verify eligibility, prior elections, vehicle ownership and reimbursements. Count one method only.");
                if (Year is 2025 or 2026 && Comparison.TryGetValue("miles1", out var first) &&
                    Comparison.TryGetValue("miles2", out var second) && Comparison.TryGetValue("actual", out var actual))
                {
                    var mileage = Year == 2025 ? (first + second) * .70m : first * .725m + second * .76m;
                    output.AppendLine($"[IRS business mileage rates](https://www.irs.gov/tax-professionals/standard-mileage-rates) · Jan–Jun {first} miles, Jul–Dec {second} miles. Mileage {Money(mileage)} vs actual {Money(actual)}. Potential deduction difference {Money(Math.Abs(mileage - actual))}. Update expenses once after verifying. No automatic change to tax.");
                }
            }
            if (Flags.Contains("assets")) output.AppendLine("Review placed-in-service dates, basis, business use and Section 179 versus depreciation on Form 4562.");
            if (Flags.Contains("payroll")) output.AppendLine("Tie payroll to W-2, 941 and state filings. Check employment credits and wage overlap.");
            if (Flags.Contains("owners")) output.AppendLine("Reconcile distributions, owner basis and compensation with the entity election and K-1 records.");
        }
        else
        {
            if (Flags.Contains("children")) output.AppendLine("Check dependency, age, residency and income tests for Schedule 8812 and EITC. Verify custody and competing claims.");
            if (Flags.Contains("education")) output.AppendLine("Compare eligible education credits on Form 8863 after scholarships and tax-free reimbursements.");
            if (Flags.Contains("retirement")) output.AppendLine("Review deductible IRA contributions and Form 8880 eligibility against plan coverage and income.");
            if (Flags.Contains("health")) output.AppendLine("Check HSA eligibility and Form 8889. Exclude contributions already made pre-tax.");
            if (Flags.Contains("charity")) output.AppendLine("Verify donation acknowledgments, valuation and applicable deduction limits.");
            if (Flags.Intersect(["tips", "overtime", "senior"]).Any() && Year is 2025 or 2026)
                output.AppendLine("Check Schedule 1-A with wage breakdowns, age, income limits and filing status. Do not deduct the entire paycheck.");
            if (Amounts.GetValueOrDefault("profit") > 0) output.AppendLine("Check qualified business income using Form 8995 or 8995-A. Reconcile eligible income, limitations and prior losses.");
        }
        output.AppendLine("\n### Open items\n" + Questions());
        output.AppendLine("Verify state conformity, residency, nexus, local returns, credits for taxes paid elsewhere and year-specific filing and extension deadlines.");
        return output.ToString();
    }

    private void BusinessDraft(StringBuilder output)
    {
        if (Form == "") { output.AppendLine("Confirm federal entity classification first."); return; }
        var form = Form == "1040sc" ? "Schedule C" : Form == "1120s" ? "1120-S" : Form;
        output.AppendLine($"\n### Federal {form} reconciliation");
        if (!Amounts.ContainsKey("receipts") || !Amounts.ContainsKey("expenses")) return;
        decimal N(string key) => Amounts.GetValueOrDefault(key);
        var gross = N("receipts") - N("returns") - N("cogs");
        var net = gross + N("other") - N("expenses") - N("depreciation");
        output.AppendLine($"Provisional gross profit {Money(gross)} · ordinary result {Money(net)}. Missing amounts are excluded.");
        if (Form == "1040sc") output.AppendLine("Carry reviewed Schedule C line 31 into the owner's personal return and check Schedule SE. Review losses and at-risk limits separately.");
        if (Form is "1065" or "1120s") output.AppendLine("Reconcile page 1 ordinary income to Schedule K. Prepare separate K-1 allocations, ownership changes, basis, separately stated items and any entity-level taxes.");
        if (Form != "1120" || Fields().Any(x => !Amounts.ContainsKey(x.Field))) return;
        var taxable = net + N("additions") - N("reductions");
        if (Year is not (2025 or 2026) || taxable < 0) { output.AppendLine("Review the loss or year-specific tax rules separately."); return; }
        var tax = taxable * .21m;
        output.AppendLine($"Form 1120 regular taxable income {Money(taxable)} · Schedule J regular tax at 21% {Money(tax)}. Check AMT, special taxes and credit limits separately.");
        Settlement(output, Math.Max(0, tax - N("credits")), N("paid"));
    }

    private void PersonalDraft(StringBuilder output, ReviewForms? forms = null)
    {
        output.AppendLine("\n### Federal Form 1040 · ordinary income planning estimate");
        if (Year is not (2025 or 2026) || Filing == "" || Flags.Length == 0 || Fields().Any(x => !Amounts.ContainsKey(x.Field)))
        {
            output.AppendLine("Estimate withheld until the year has reviewed rules and the federal inputs and review topics are complete.");
            return;
        }
        if (Flags.Intersect(["investments", "dependent"]).Any() ||
            Year == 2025 && Flags.Intersect(["blind", "senior"]).Any() || Filing == "separate")
        {
            output.AppendLine("Estimate withheld. Check preferential rates, special deduction rules or the spouse's itemization election.");
            return;
        }
        decimal N(string k) => Amounts.GetValueOrDefault(k);
        decimal cap = Year == 2025 ? 176100 : 184500;
        decimal Employment(string person, decimal profit, decimal wages)
        {
            var earnings = Cents(profit * .9235m);
            if (earnings < 400) return 0;
            var room = Math.Max(0, cap - wages);
            var social = Cents(.124m * Math.Min(earnings, room));
            var medicare = Cents(.029m * earnings);
            var amount = social + medicare;
            forms?.Add("SE-" + person, ("2", profit), ("3", profit), ("4a", earnings), ("4c", earnings),
                ("6", earnings), ("8d", wages), ("9", room), ("10", social), ("11", medicare),
                ("12", amount), ("13", Cents(amount / 2)));
            return amount;
        }
        var primary = Employment("primary", PrimaryProfit, N("sswages"));
        var spouse = Employment("spouse", SpouseProfit, N("spousewages"));
        decimal se = primary + spouse;
        decimal half = Cents(primary / 2) + Cents(spouse / 2);
        decimal passThrough = Interests.Values.Sum(x => x.Net);
        if (Interests.Count != 0 || Activities.Keys.Any(Rental))
        {
            output.AppendLine($"Schedule E line 26 {Money(RentalIncome)} · line 32 {Money(passThrough)} · Schedule 1 line 5 {Money(RentalIncome + passThrough)} from these activities.");
            if (Interests.Count != 0)
                output.AppendLine($"Schedule SE · primary {Money(primary)} · spouse {Money(spouse)}. Box 14 is used for SE only. Check Additional Medicare Tax and net investment income tax separately.");
        }
        decimal total = N("wages") + N("interest") + N("other") + N("profit") + RentalIncome + passThrough;
        decimal agi = total - half - N("adjustments");
        output.AppendLine($"Total income {Money(total)} · adjustments including deductible half of SE tax {Money(half + N("adjustments"))}");
        output.AppendLine($"Estimated Schedule SE {Money(se)} · adjusted gross income {Money(agi)}");
        var (standard, brackets) = Rules(Year, Filing);
        decimal additional = 0, gifts = 0;
        if (Year == 2026)
        {
            standard += (N("aged") + N("blindcount")) * (Filing is "joint" or "surviving spouse" ? 1650 : 2050);
            if (Flags.Contains("charity"))
            {
                gifts = Math.Min(N("cashgifts"), Filing == "joint" ? 2000 : 1000);
                output.AppendLine($"[Eligible nonitemizer gifts](https://www.irs.gov/taxtopics/tc506) · {Money(gifts)} added only to the standard option. Verify the itemized alternative after the applicable floor.");
                standard += gifts;
            }
            if (Flags.Intersect(["tips", "overtime", "vehicle", "senior"]).Any())
                additional = Cents(Schedule1A(output, agi));
        }
        decimal Base(decimal deduction) => Math.Max(0, agi - deduction - N("extra") - additional);
        decimal Available(decimal deduction) => Math.Max(0, Cents(OrdinaryTax(Base(deduction), brackets)) - N("credits"));
        decimal Projected(decimal deduction)
        {
            var available = Available(deduction);
            var credit = FamilyCredit(agi, available, null);
            return available - credit.Nonrefundable + se - credit.Additional;
        }
        decimal itemized = N("itemized");
        var best = Math.Max(standard, itemized);
        output.AppendLine($"Standard option {Money(standard)} vs allowable itemized {Money(itemized)}. Using {(standard >= itemized ? "standard" : "itemized")} reduces modeled tax by {Money(Math.Abs(Projected(standard) - Projected(itemized)))} versus the other option. Recheck income-dependent deductions and credit limits under both scenarios.");
        var credit = FamilyCredit(agi, Available(best), output, forms);
        var tax = Available(best) - credit.Nonrefundable + se;
        if (forms != null)
            PersonalForms(forms, total, agi, half, passThrough, best, best == standard ? gifts : 0,
                additional, Base(best), Cents(OrdinaryTax(Base(best), brackets)), credit, se, tax);
        output.AppendLine($"Taxable income {Money(Base(best))} · estimated federal tax including SE {Money(tax)}");
        if (Year == 2026)
            output.AppendLine($"Form 1040 cross-check · line 9 {Money(total)} · 11b {Money(agi)} · 15 {Money(Base(best))} · 16 {Money(OrdinaryTax(Base(best), brackets))}.");
        if (credit.Additional > 0) output.AppendLine(RefundReview);
        else Settlement(output, tax, N("paid"));
        var url = Year == 2025 ? "https://www.irs.gov/pub/irs-prior/p1040--2025.pdf" : "https://www.irs.gov/pub/irs-pdf/p1040.pdf";
        output.AppendLine($"[IRS Publication 1040 · {Year}]({url}) · tax table below 100,000 and marginal computation above. Verify the edition, credits, special taxes, AMT, additional Medicare, penalties and any missing income before relying on the result.");
    }

    private decimal Schedule1A(StringBuilder output, decimal agi)
    {
        decimal N(string k) => Amounts.GetValueOrDefault(k);
        decimal magi = agi + N("magiadds");
        bool joint = Filing == "joint";
        decimal reduction = 100 * decimal.Floor(Math.Max(0, magi - (joint ? 300000 : 150000)) / 1000);
        decimal tips = Math.Max(0, Math.Min(N("tips"), 25000) - reduction);
        decimal overtime = Math.Max(0, Math.Min(N("overtime"), joint ? 25000 : 12500) - reduction);
        decimal car = Math.Max(0, Math.Min(N("carinterest"), 10000) - 200 * decimal.Ceiling(Math.Max(0, magi - (joint ? 200000 : 100000)) / 1000));
        decimal seniors = N("enhanced") * Math.Max(0, 6000 - .06m * Math.Max(0, magi - (joint ? 150000 : 75000)));
        decimal total = tips + overtime + car + seniors;
        output.AppendLine($"[2026 Schedule 1-A](https://www.irs.gov/pub/irs-pdf/f1040s1a.pdf) · MAGI {Money(magi)}. " +
            $"Tips {Money(tips)}, overtime {Money(overtime)}, vehicle interest {Money(car)}, enhanced senior {Money(seniors)}. Additional deductions {Money(total)}.");
        output.AppendLine("Check qualifying amounts, filing status and identifier eligibility offline. Exclude these deductions from extra. Payroll tax still needs separate review.");
        return total;
    }

    private void StateDraft(StringBuilder output, string code, StateSheet sheet)
    {
        var lines = sheet.Lines;
        output.AppendLine($"\n### [{code} authority]({Library.Authorities[code]}) · {Year} · {sheet.Scope}");
        if (sheet.Scope == "exempt") { output.AppendLine("User marked no filing. Verify with authority."); return; }
        if (Year == 2026) RegionalDraft(output, code, sheet);
        output.AppendLine(Business ? "Check entity and owner filings, apportionment, franchise, gross receipts, payroll and sales/use obligations." :
            "Reconcile resident and source income, part-year dates, additions, subtractions, credits and local tax.");
        foreach (var (key, value) in lines) output.AppendLine($"- {key} · {(key == "allocation" ? value + "%" : Money(value))}");
        if (new[] { "federal", "additions", "reductions", "allocation" }.All(lines.ContainsKey))
        {
            var bridge = (lines["federal"] + lines["additions"] - lines["reductions"]) * lines["allocation"] / 100;
            output.AppendLine($"Reconciliation only · adjusted starting amount × allocation {Money(bridge)}. Confirm the state's prescribed order and base.");
        }
        if (sheet.Row is { } row && lines.TryGetValue("base", out var basis))
        {
            var regular = row.FixedTax + (basis - row.Floor) * row.Percent / 100;
            output.AppendLine($"User-supplied rate row · {Money(row.FixedTax)} plus {row.Percent}% over {Money(row.Floor)} gives {Money(regular)}. Confirm bracket ceiling, filing status and applicable tax schedule.");
            if (lines.TryGetValue("credits", out var credits) && lines.TryGetValue("additional", out var extra))
            {
                var check = Math.Max(0, regular - credits) + extra;
                output.AppendLine($"Cross-check after nonrefundable credits and additional tax {Money(check)}. Verify order, minimum taxes and limits on the official form.");
                if (lines.TryGetValue("tax", out var reviewed) && Math.Abs(check - reviewed) > 1)
                    output.AppendLine($"Review difference from reported liability of {Money(Math.Abs(reviewed - check))} before filing.");
            }
        }
        if (Form == "1120" && Year == 2025 && sheet.Scope == "nexus" && lines.TryGetValue("base", out var corporateBase) &&
            Library.Corporate.TryGetValue(code, out var corp))
        {
            output.AppendLine($"2025 general C corporation income tax check {Money(corporateBase * corp.Rate)} on the state taxable base. Verify eligibility, exceptions, minimum, replacement, franchise and other taxes and credits separately. [State rate]({corp.Url})");
        }
        if (!Business && Year == 2025 && sheet.Scope == "resident" && lines.TryGetValue("base", out var amount))
        {
            decimal? rate = code switch
            {
                "PA" => .0307m,
                "IL" => .0495m,
                "CO" => .044m,
                "LA" or "IN" => .03m,
                "NC" or "MI" => .0425m,
                "KY" => .04m,
                "IA" => .038m,
                "AZ" => .025m,
                "GA" => .0519m,
                "UT" => .045m,
                _ => null
            };
            if (code == "MS" && Filing == "single")
                output.AppendLine($"2025 regular income tax check {Money(Math.Max(0, amount - 10000) * .044m)} before credits, using total taxable income before the zero bracket. [Rate source]({Library.Rates[code]})");
            if (rate != null) output.AppendLine($"2025 regular income tax check {Money(amount * rate.Value)} before credits and other taxes. [Rate source]({Library.Rates[code]})");
            if (code == "CA" && amount > 100000 && Filing != "")
            {
                decimal[] edges = Filing switch
                {
                    "joint" or "surviving spouse" => [22158, 52528, 82904, 115084, 145448, 742958, 891542, 1485906],
                    "head of household" => [22173, 52530, 67716, 83805, 98990, 505208, 606251, 1010417],
                    _ => [11079, 26264, 41452, 57542, 72724, 371479, 445771, 742953]
                };
                var regular = Progressive(amount, edges, [1, 2, 4, 6, 8, 9.3m, 10.3m, 11.3m, 12.3m]);
                output.AppendLine($"Form 540 regular tax check {Money(regular)} before credits and additional taxes. [Rate schedules]({Library.Rates[code]})");
            }
        }
        if (code == "CA" && Year == 2026 && Form == "1065" && (sheet.CaliforniaReviewPending ||
            sheet.Activity == "" || sheet.Activity == "llc" && !sheet.Lines.ContainsKey("revenue")))
            output.AppendLine("California settlement pending. Recheck legal form, applicable fee and total liability.");
        else if (PendingW2 != null || sheet.WageLiabilityPending || PaymentCheck(code, sheet) != null)
            output.AppendLine($"State settlement pending. Review the W-2 evidence and {code} payments.");
        else if (sheet.Scope is not ("" or "review") && lines.TryGetValue("tax", out var tax) && lines.TryGetValue("paid", out var paid))
        {
            output.AppendLine("Using your reviewed state liability and payments");
            Settlement(output, tax, paid);
        }
        else output.AppendLine("State settlement pending. Use the official year-specific worksheet for total liability.");
    }
}
