using System.Text;

namespace CSweet.Agent.Finance.TaxPrep;

internal sealed partial class ReturnFile
{
    private TaxEdition Edition => TaxEdition.For(Year);
    internal static (decimal Standard, decimal[] Edges) Rules(int year, string filing) =>
        TaxEdition.For(year).Ordinary(filing);

    internal static decimal Progressive(decimal amount, decimal[] edges, decimal[] rates) =>
        new RateBands([..edges], [..rates]).Compute(amount);

    // Publication 1040, Tax Table below $100,000. The published cells are rounded
    // from interval midpoints. The live validation checks every cell for both editions.
    internal static decimal OrdinaryTax(decimal amount, decimal[] brackets, int year = 2026)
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
        var regular = new RateBands([..brackets], TaxEdition.For(year).Rates).Compute(midpoint);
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
        else if (SurtaxQuestions().Any()) output.AppendLine("Estimate withheld until additional taxes and withholding are reviewed again.");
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
            if (Year == 2026 && Flags.Contains("charity")) output.AppendLine("Verify donation acknowledgments, valuation and applicable deduction limits.");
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

    private decimal Earnings(decimal profit)
    {
        decimal earnings = EmploymentAmount(profit * Edition.Payroll.EarningsFactor);
        return earnings >= Edition.Payroll.Minimum ? earnings : 0;
    }
    private decimal Employment(string person, decimal profit, decimal wages, ReviewForms? forms)
    {
        decimal cap = Edition.Payroll.WageCap;
        var earnings = Earnings(profit);
        if (earnings == 0)
        {
            // Preserve the signed amount for the earned-income worksheet.
            // Regular nonfarm method only. Schedule SE stops at line 4c.
            if (forms != null && WholeMemberTax && HasNetLossShare(person))
            {
                var adjusted = profit > 0 ? EmploymentAmount(profit * Edition.Payroll.EarningsFactor) : profit;
                forms.Add("SE-" + person, ("2", profit), ("3", profit), ("4a", adjusted), ("4c", adjusted));
            }
            return 0;
        }
        var room = Math.Max(0, cap - wages);
        var social = EmploymentAmount(Edition.Payroll.Social * Math.Min(earnings, room));
        var medicare = EmploymentAmount(Edition.Payroll.Medicare * earnings);
        var amount = social + medicare;
        forms?.Add("SE-" + person, ("2", profit), ("3", profit), ("4a", earnings), ("4c", earnings),
            ("6", earnings), ("8d", wages), ("9", room), ("10", social), ("11", medicare),
            ("12", amount), ("13", EmploymentAmount(amount / 2)));
        return amount;
    }

    private (decimal Total, decimal Half, decimal SE, decimal AGI, decimal Primary, decimal Spouse) FederalIncome(ReviewForms? forms)
    {
        decimal primary = Employment("primary", PrimaryProfit, Income("sswages"), forms);
        decimal spouse = Employment("spouse", SpouseProfit, Income("spousewages"), forms);
        decimal half = EmploymentAmount(primary / 2) + EmploymentAmount(spouse / 2);
        decimal total = ReturnWages + Income("interest") + Income("other") + Income("profit") + RentalIncome + Shares;
        return (total, half, primary + spouse, total - half - Income("adjustments"), primary, spouse);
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
            Filing == "separate")
        {
            output.AppendLine("Estimate withheld. Check preferential rates, special deduction rules or the spouse's itemization election.");
            return;
        }
        decimal N(string k) => Amounts.GetValueOrDefault(k);
        var (total, half, se, agi, primary, spouse) = FederalIncome(forms);
        decimal passThrough = Shares;
        if (Interests.Count != 0 || Activities.Keys.Any(Rental))
        {
            output.AppendLine($"Schedule E line 26 {Money(RentalIncome)} · line 32 {Money(passThrough)} · Schedule 1 line 5 {Money(RentalIncome + passThrough)} from these activities.");
            if (Interests.Count != 0)
                output.AppendLine($"Schedule SE · primary {Money(primary)} · spouse {Money(spouse)}. Box 14 is used for SE only. Check Additional Medicare Tax and net investment income tax separately.");
        }
        Surtaxes taxes = HasReturnEdition ? CalculateSurtaxes(agi, Earnings(PrimaryProfit) + Earnings(SpouseProfit), output, forms) : default;
        output.AppendLine($"Total income {Money(total)} · adjustments including deductible half of SE tax {Money(half + N("adjustments"))}");
        output.AppendLine($"Estimated Schedule SE {Money(se)} · adjusted gross income {Money(agi)}");
        var brackets = Rules(Year, Filing).Edges;
        var standard = BasicDeduction();
        decimal additional = 0, gifts = 0;
        if (HasReturnEdition)
        {
            if (Year == 2026 && Flags.Contains("charity"))
            {
                gifts = Math.Min(N("cashgifts"), Edition.Deductions.CashGifts * (Filing == "joint" ? 2 : 1));
                output.AppendLine($"[Eligible nonitemizer gifts](https://www.irs.gov/taxtopics/tc506) · {Money(gifts)} added only to the standard option. Verify the itemized alternative after the applicable floor.");
                standard += gifts;
            }
            if (Flags.Intersect(["tips", "overtime", "vehicle", "senior"]).Any())
                additional = Cents(Schedule1A(output, agi, forms));
        }
        var simplified = Qbi is { Mode: "simplified", Confirmed: true } && Year == 2025;
        if (QbiQuestions().Any())
        {
            output.AppendLine("Federal estimate withheld until the qualified business income review is complete.");
            return;
        }
        decimal Qualified(decimal deduction, ReviewForms? target = null) =>
            simplified ? QbiDeduction(Qbi!, agi - deduction - additional, target) : 0;
        decimal Base(decimal deduction) => Math.Max(0, agi - deduction - N("extra") - additional - Qualified(deduction));
        decimal Available(decimal deduction) => Math.Max(0, RegularTax(Base(deduction), brackets) - N("credits"));
        decimal Projected(decimal deduction)
        {
            var available = Available(deduction);
            var credit = FamilyCredit(agi, available, null);
            return available - credit.Nonrefundable + se - credit.Additional;
        }
        decimal itemized = N("itemized");
        var best = Math.Max(standard, itemized);
        decimal? qbi = simplified ? Qualified(best, forms) : null;
        if (qbi.HasValue)
            output.AppendLine($"Form 8995 line 15 · qualified business income deduction {Money(qbi.Value)} on Form 1040 line 13a. Verify loss carryovers and statements.");
        if (simplified && (!InRange(agi - standard - additional) || !InRange(agi - itemized - additional)))
            output.AppendLine("Compare the alternative deduction separately under the applicable QBI rules.");
        else output.AppendLine($"Standard option {Money(standard)} vs allowable itemized {Money(itemized)}. Using {(standard >= itemized ? "standard" : "itemized")} reduces modeled tax by {Money(Math.Abs(Projected(standard) - Projected(itemized)))} versus the other option. Recheck income-dependent deductions and credit limits under both scenarios.");
        var credit = FamilyCredit(agi, Available(best), output, forms);
        var tax = Available(best) - credit.Nonrefundable + se + taxes.Total;
        if (forms != null)
            PersonalForms(forms, total, agi, half, passThrough, best, best == standard ? gifts : 0,
                additional, qbi, Base(best), RegularTax(Base(best), brackets), credit, se, taxes, tax);
        output.AppendLine($"Taxable income {Money(Base(best))} · estimated federal tax including SE {Money(tax)}");
        if (HasReturnEdition)
            output.AppendLine($"Form 1040 cross-check · line 9 {Money(total)} · 11b {Money(agi)} · 15 {Money(Base(best))} · 16 {Money(RegularTax(Base(best), brackets))}.");
        if (credit.Additional > 0 && Year == 2026) output.AppendLine(RefundReview);
        else
        {
            if (AskEarned && EarnedCreditChildren == null) output.AppendLine("EIC excluded until reviewed. " + EarnedHelp);
            if (EarnedAmount > 0) output.AppendLine($"Form 1040 line 27a · earned income credit {Money(EarnedAmount)}. Verify Schedule EIC and all eligibility rules.");
            Settlement(output, tax, N("paid") + credit.Additional + EarnedAmount);
        }
        var url = Year == 2025 ? "https://www.irs.gov/pub/irs-prior/p1040--2025.pdf" : "https://www.irs.gov/pub/irs-pdf/p1040.pdf";
        output.AppendLine($"[IRS Publication 1040 · {Year}]({url}) · tax table below 100,000 and marginal computation above. Verify the edition, credits, special taxes, AMT, additional Medicare, penalties and any missing income before relying on the result.");
    }

    private decimal Schedule1A(StringBuilder output, decimal agi, ReviewForms? forms)
    {
        decimal N(string k) => Amounts.GetValueOrDefault(k);
        decimal magi = agi + N("magiadds");
        bool joint = Filing == "joint";
        var d = Edition.Deductions;
        decimal scale = joint ? 2 : 1;
        decimal reduction = d.WorkReduction * decimal.Floor(Math.Max(0, magi - (d.WorkThreshold * scale)) / d.Step);
        decimal tips = Math.Max(0, Math.Min(N("tips"), d.Tips) - reduction);
        decimal overtime = Math.Max(0, Math.Min(N("overtime"), d.Overtime * scale) - reduction);
        decimal car = Math.Max(0, Math.Min(N("carinterest"), d.Vehicle) - d.VehicleReduction * decimal.Ceiling(Math.Max(0, magi - (d.VehicleThreshold * scale)) / d.Step));
        decimal seniors = N("enhanced") * Math.Max(0, d.Senior - Cents(d.SeniorRate * Math.Max(0, magi - (d.SeniorThreshold * scale))));
        decimal total = tips + overtime + car + seniors;
        if (forms != null)
        {
            List<(string, decimal?)> lines = [("1", agi), ("2e", N("magiadds")), ("3", magi)];
            decimal cutoff = d.WorkThreshold * scale;
            decimal above = Math.Max(0, magi - cutoff);
            if (Flags.Contains("tips"))
                lines.AddRange([("8", N("tips")), ("9", Math.Min(N("tips"), d.Tips)), ("10", magi), ("11", cutoff),
                    ("12", above), ("13", reduction / d.WorkReduction), ("14", reduction), ("15", tips)]);
            if (Flags.Contains("overtime"))
                lines.AddRange([("20", N("overtime")), ("21", Math.Min(N("overtime"), d.Overtime * scale)),
                    ("22", magi), ("23", cutoff), ("24", above), ("25", reduction / d.WorkReduction), ("26", reduction), ("27", overtime)]);
            if (Flags.Contains("vehicle"))
            {
                decimal excess = Math.Max(0, magi - (d.VehicleThreshold * scale));
                decimal steps = decimal.Ceiling(excess / d.Step);
                lines.AddRange([("29", N("carinterest")), ("30", Math.Min(N("carinterest"), d.Vehicle)), ("31", magi),
                    ("32", d.VehicleThreshold * scale), ("33", excess), ("34", steps), ("35", steps * d.VehicleReduction), ("36", car)]);
            }
            if (Flags.Contains("senior"))
            {
                decimal excess = Math.Max(0, magi - (d.SeniorThreshold * scale));
                decimal phase = Cents(excess * d.SeniorRate);
                decimal perPerson = Math.Max(0, d.Senior - phase);
                lines.AddRange([("37", magi), ("38", d.SeniorThreshold * scale), ("39", excess), ("40", phase), ("41", perPerson),
                    ("42a", N("enhanced") == 2 || !joint && N("enhanced") == 1 ? perPerson : null),
                    ("42b", N("enhanced") == 2 ? perPerson : null), ("43", seniors)]);
            }
            lines.Add(("44", total));
            forms.Add("S1A", lines.ToArray());
            forms.Notes.AppendLine("Schedule 1-A · verify source rows, excluded income, occupations, vehicle eligibility and which spouse qualifies for each deduction. Complete identifying fields offline.");
        }
        output.AppendLine($"[{Year} Schedule 1-A]({IrsForm("f1040s1a")}) · MAGI {Money(magi)}. " +
            $"Tips {Money(tips)}, overtime {Money(overtime)}, vehicle interest {Money(car)}, enhanced senior {Money(seniors)}. Additional deductions {Money(total)}.");
        output.AppendLine("Check qualifying amounts, filing status and identifier eligibility offline. Exclude these deductions from extra. Payroll tax still needs separate review.");
        return total;
    }

    private void StateDraft(StringBuilder output, string code, StateSheet sheet)
    {
        var lines = sheet.Lines;
        output.AppendLine($"\n### [{code} authority]({Library.Authorities[code]}) · {Year} · {sheet.Scope}");
        if (sheet.Scope == "exempt") { output.AppendLine("User marked no filing. Verify with authority."); return; }
        if (StateCalculationIssue(code, sheet) is string issue) { output.AppendLine(issue); return; }
        WriteCalculation(output, code, sheet);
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
            if (code == "CA" && Filing != "" && sheet.Calculation == null)
            {
                var regular = CaliforniaTax(StateStatus(sheet), amount, Year);
                output.AppendLine($"Form 540 regular tax check {Money(regular)} before credits and additional taxes. [Form 540 instructions](https://www.ftb.ca.gov/forms/2025/2025-540-instructions.html)");
            }
        }
        if (code == "CA" && HasReturnEdition && Form == "1065" && (sheet.CaliforniaReviewPending ||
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
