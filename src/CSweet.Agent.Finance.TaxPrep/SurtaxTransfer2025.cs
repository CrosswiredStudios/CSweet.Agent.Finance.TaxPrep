namespace CSweet.Agent.Finance.TaxPrep;

internal sealed partial class ReturnFile
{
    // Box 1 is a prompt to verify the original, never a substitute for box 5.
    private decimal ExcludedTradeIncome => Interests.Values.Where(k => k.OrdinaryTreatment == "nonpassive").Sum(k => k.Ordinary + (k.ServicesReviewed ? k.Guaranteed : 0));

    private IEnumerable<(string Key, string Prompt)> RequiredSurtaxReviews()
    {
        if (Year != 2025 || Business || Filing is not ("single" or "joint") ||
            ConfirmedW2.Count == 0 || PendingW2 != null || WageMismatch) yield break;
        if (Medicare == null && (ConfirmedW2.Any(w => w.Boxes.Wages > Edition.Payroll.Threshold) ||
            Income("wages") + Earnings(PrimaryProfit) + Earnings(SpouseProfit) > MedicareThreshold))
            yield return ("medicare", "Check every W-2 for Form 8959, including your spouse’s. Use “medicare BOX5 BOX6 RRTA RRTAWITHHELD” with totals from the originals. Use zero for absent railroad amounts. Box 5 can differ from box 1.");
        if (Investment == null && FederalIncome(null).AGI > InvestmentThreshold)
            yield return ("niit", $"Review Form 8960 even if you have no investment income. Check passive rent and K-1 classifications. Verify whether {Money(ExcludedTradeIncome)} of nonpassive ordinary business income qualifies for exclusion. Enter its negative on line 4b only if eligible. " +
                "Use “niit ADJUSTMENT INTEREST TAX EXPENSES MODIFICATIONS” for lines 4b, 9a, 9b, 9c and 10. Use zeros when none apply.");
    }

    private string? SurtaxTransferIssue()
    {
        if (RequiredSurtaxReviews().FirstOrDefault().Prompt is { } missing) return missing;
        if (Medicare is { } m)
        {
            if (m.Railroad != 0 || m.RailroadWithheld != 0 || m.Wages > 99999999)
                return "Review railroad compensation, withholding and out-of-range Medicare totals separately.";
            if (Payments?.Other != AdditionalWithholding(m))
                return $"Check payments. Include only Form 8959 line 24 of {Money(AdditionalWithholding(m))} in OTHER, exactly once.";
        }
        if (Investment is not { } n) return null;
        decimal localTaxes = ItemizationReview is { Confirmed: true } a && Income("itemized") > BasicDeduction()
            ? CompareDeductions(a.Expenses).FederalLocalTaxes : 0;
        if (n.Adjustment != -ExcludedTradeIncome || n.Interest != 0 || n.Expenses != 0 || n.Modifications != 0 ||
            n.Taxes != Dollars(n.Taxes) || n.Taxes > localTaxes)
            return "Check Form 8960. Transfer supports passive rents and shares, ordinary bank interest, qualifying nonpassive business exclusions on line 4b and reviewed whole-dollar line 9b taxes within federal Schedule A. Review other adjustments separately.";
        return null;
    }
}
