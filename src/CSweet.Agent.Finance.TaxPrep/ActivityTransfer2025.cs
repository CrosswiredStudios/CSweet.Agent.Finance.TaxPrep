using System.Globalization;
using System.Text;

namespace CSweet.Agent.Finance.TaxPrep;

internal sealed partial class ReturnFile
{
    // Only emit machine-readable activity rows for a freshly reconciled case.
    // Never put names, addresses, EINs or a raw reply into the transfer.
    private string? ScheduleTransferIssue()
    {
        if (Business || Year != 2025 || Interview == null || Qbi is not { Confirmed: true, Mode: "simplified" or "none" })
            return "Complete the guided interview, including expected document counts and the section 199A decision. External deductions need separate forms.";
        if (HasTrade || PropertyCount > 3 || Interests.Count > 4)
            return "The current transfer supports one Schedule E with up to three direct rentals and four ordinary partnership interests. Check trades, carryovers and losses separately.";
        if ((HasPriorPassive || HasPartnerLoss || Activities.Values.Any(a => a.Net(true) < 0)) && (PlanLosses() is not { } plan || !Applied(plan)))
            return "Review the active-participation worksheet using “passive”. Separately reviewed losses require separate preparation.";
        foreach (var (key, a) in Activities)
        {
            if (a.BuildingBasis != null && a.ServiceYear < Year && a.History.Length == 0)
                return $"Review {key}. " + HistoryHelp;
            if (!a.Confirmed || !a.Eligible(true) || !CheckBuilding(a) || UnallocatedImprovements(a) ||
                a.Costs.Values.Sum() != a.Value("expenses") ||
                a.Lines.Values.Concat(a.Costs.Values).Any(n => n != Dollars(n)))
                return $"Review {key}. Use “{key} costs” to itemize other expenses. This transfer requires whole-dollar entries, verified service dates, separate structural bases for improvements, no personal use and a shared description for any line 19 amounts.";
        }
        foreach (var (key, k) in Interests)
        {
            if (!OrdinaryShare(k))
                return $"Review K-1 {key}. Transfer requires verified positive whole-dollar box 1 income or a reviewed passive or fully covered nonpassive box 1 loss using the outside basis worksheet, no rental share and a verified service split for any guaranteed payment. Use “k1 {key} confirm services” only after checking box 4a equals 4c. Nonzero box 14 code A must match the signed nonpassive share plus service payments. Keep other situations in separate review.";
        }
        if (MemberAdditionIssue() is { } annualIssue) return annualIssue;
        if (EmploymentTransferIssue() is { } problem) return problem;
        var agi = FederalIncome(null).AGI;
        if (agi < Edition.EarnedCredit.Joint.Max() ||
            Qbi.Businesses.Any(n => n != Dollars(n)) || Qbi.PriorLoss != Dollars(Qbi.PriorLoss))
            return "Check wages, whole-dollar QBI, earned income credit and additional taxes. Income outside this transfer range needs separate preparation.";
        if (Qbi.Mode == "simplified" && BeforeQbi() is decimal before)
        {
            var deduction = QbiDeduction(Qbi, before);
            if (deduction != Dollars(deduction))
                return "Check Form 8995 separately. This transfer requires a whole-dollar deduction. Keep the original statement amounts.";
        }
        return null;
    }

    private string? PartnershipTransferIssue()
    {
        if (Year != 2025 || !Business || Form != "1065" || Interview?.Members != Partners.Count ||
            States.Count != 1 || !States.TryGetValue("CA", out var ca) ||
            ca is not { Scope: "nexus", Activity: "llc", Calculation.Status: "llc" } || Locals.Count != 0)
            return "Complete the member interview and checked California LLC calculation for this entity. The transfer covers a single California partnership LLC.";
        if (AnnualTaxIssue(ca) is { } annualIssue) return annualIssue;
        if (ServicePaymentIssue() is { } issue) return issue;
        if (Amounts.Any(p => p.Value != Dollars(p.Value) || p.Key is not ("receipts" or "returns" or "expenses" or "guaranteed") && p.Value != 0) ||
            Amounts["receipts"] <= Amounts["returns"] || PartnershipResult == 0 ||
            Partners.Values.Any(p => Math.Sign(p.Ordinary) != Math.Sign(PartnershipResult) || p.Ordinary != Dollars(p.Ordinary) || !ServiceAllocation(p)) ||
            DeductionLines.Values.Sum() + Income("guaranteed") != Amounts["expenses"] || DeductionLines.Any(p => p.Value != Dollars(p.Value) ||
                p.Value is < 0 or > 99999999 || !(OperatingLines.Contains(p.Key) || OtherCosts.ContainsKey(p.Key))) ||
            DeductionLines.GetValueOrDefault("20") != 0)
            return "Check member allocations and “deductions”. Transfer covers positive net receipts, whole-dollar ordinary income or loss allocated in the same direction to each member, and reviewed operating costs including supported line 21 categories. Complete inventory, depreciation, payments for capital, line 20 and other adjustments separately.";
        if (ca.Payments568 is { } payments && !payments.Matches(ca.Lines["paid"])) return LlcPaymentsHelp;
        if (ca.Lines["revenue"] != Amounts["receipts"] - Amounts["returns"] || ca.Lines["paid"] != Dollars(ca.Lines["paid"]))
            return "California Schedule IW must reconcile with wholly California net receipts. Verify payments separately.";
        return MemberEarningsIssue() ?? StatementIssue() ?? BooksTransferIssue() ?? TermsTransferIssue();
    }

    private void WriteActivityOrder(StringBuilder output)
    {
        if (PlanLosses() is { } plan && Applied(plan))
        {
            output.AppendLine("Keep the suspended losses with next year's records. Check Form 8582 and California 3801 attachment exceptions separately.");
            foreach (var row in plan.Rows)
            {
                output.AppendLine($"{row.Key} · prior {Money(row.Prior)} · allowed {Money(row.Allowed)} · suspended {Money(row.Loss - row.Allowed)}");
                if (DifferentBasis || DifferentPrior || plan.Annual > 0)
                    output.AppendLine($"California {row.Key} · prior {Money(row.StatePrior)} · allowed {Money(row.StateAllowed)} · suspended {Money(row.StateLoss - row.StateAllowed)}");
            }
        }
        foreach (var (key, k) in Interests.Where(x => x.Value.Basis != null).OrderBy(x => x.Key, StringComparer.Ordinal))
            output.AppendLine($"K-1 {key} · {DescribeBasis(k)} Keep basis and passive suspensions separate for next year.");
        foreach (var (key, a) in Activities.OrderBy(p => p.Key, StringComparer.Ordinal))
            ShowHistory(output, key, a);
        foreach (var (key, a) in Activities.Where(p => Needs4562(p.Value)).OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            output.AppendLine($"Form 4562 · {key} · building {a.ServiceMonth:00}/{a.ServiceYear} · basis {Money(a.BuildingBasis!.Value)} · line 22 {Money(a.Value("depreciation"))}.");
            foreach (var asset in a.Additions)
                output.AppendLine($"Line 19i · structural improvement {asset.Month:00}/{Year} · basis {Money(asset.Basis)} · depreciation {Money(ResidentialExpense(asset.Basis, Year, asset.Month))}.");
        }
        if (Activities.Count > 0)
            output.AppendLine("Answer Schedule E questions A and B in the private guide. Check rental payments and required information returns separately. The guide cannot file Forms 1099.");
        if (Activities.Values.Any(a => a.Costs.GetValueOrDefault("19") > 0))
            output.AppendLine("Describe Schedule E line 19 offline. Use one expense type across all nonzero rows. Itemize multiple categories separately before filing.");
        if (WholeMemberTax)
            output.AppendLine("Verify each filer’s signed box 14 code A amount and Schedule SE. For a return stopping at line 4c check the signed amount and earned income. Otherwise verify line 8a, the deductible half and adjustments to qualified business income. Review Form 8959 for Additional Medicare Tax. Complete optional methods and other payroll taxes separately.");
        var properties = Activities.Keys.Order(StringComparer.Ordinal).Select(k => k.Split(' ')[1]);
        var owners = Interests.Keys.Order(StringComparer.Ordinal).Select(k => k.Replace(' ', ':'));
        output.Append("CA-ROWS/1 ").Append(string.Join(',', properties)).Append('|').Append(string.Join(',', owners))
            .Append('|').Append(Qbi!.Businesses.Length.ToString(CultureInfo.InvariantCulture)).Append(PassiveReview == null ? "" : "|pal");
        WriteScheduleInputs(output);
    }
}
