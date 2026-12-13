using System.Text;

namespace CSweet.Agent.Finance.TaxPrep;

internal sealed partial class ReturnFile
{
    // The owner explicitly requests and reviews the handoff. No identifiers,
    // attachment references, state amounts, free text or mutable case keys.
    internal string WageWorksheet()
    {
        const string scope = "The 1040 worksheet covers only personal 2026 single or joint W-2-only cases with the standard deduction and no additional items. Use “check return” for a broader review.";
        if (Business || Year != 2026 || Family != null || Interests.Count > 0 || Medicare != null || Investment != null) return scope;
        if (PendingW2 != null) return "Confirm or discard the pending form before exporting. Use “review w2s”.";
        if (ConfirmedW2.Count == 0) return "No confirmed W-2s. Use “w2” for redacted intake or enter box 1 and box 2 from each original directly in Finance → Tax prep.";
        if (ConfirmedW2.Count > 20 || ConfirmedW2.Any(f => !Valid(f.Boxes) || f.Boxes.Wages <= 0 ||
            f.Boxes.Withheld > f.Boxes.Wages) || ConfirmedW2.Select(f => f.Digest).Distinct().Count() != ConfirmedW2.Count)
            return "Review the original statements. This worksheet supports 1 to 20 distinct, verified W-2s.";
        if (PaymentReviewPending || WageMismatch || ConfirmedW2.Sum(f => f.Boxes.Withheld!.Value) != Amounts.GetValueOrDefault("paid"))
            return "Wages or payments differ from the confirmed W-2s. Reconcile the originals with “review w2s”. If you have other payments, use the full interview.";
        if (States.Keys.Union(WageCodes).Any(Territory)) return "Check territory residence, sourcing and filing destination separately.";
        if (Filing == "" || !StatesConfirmed || Flags.Length == 0 || Fields().Any(f => !Amounts.ContainsKey(f.Field)))
            return "Finish the federal interview, review topics and jurisdiction list first. Use “questions”. Only enter zero for verified zeros.";
        if (Filing is not ("single" or "joint") || Flags is not ["none"] || Activities.Count > 0 ||
            Amounts.Any(a => a.Key is not ("wages" or "paid") && a.Value != 0))
            return scope;

        decimal Whole(decimal n) => decimal.Round(n, 0, MidpointRounding.AwayFromZero);
        var wages = Whole(Amounts["wages"]);
        var (deduction, brackets) = Rules(2026, Filing);
        var taxable = wages - deduction;
        if (wages < 40000 || taxable >= 100000)
            return "This first worksheet requires at least 40,000 USD of rounded wages and taxable income below 100,000 USD. Review potential credits or the separate tax computation worksheet with your preparer.";
        var tax = OrdinaryTax(taxable, brackets);
        var output = new StringBuilder("## 2026 federal wage worksheet · review only\n");
        output.AppendLine("Copy just the block into Finance → Personal → Tax prep → 2026 wage draft. This contains private amounts. Never paste identifiers. Verify every row against its original W-2.");
        output.AppendLine("```text");
        output.AppendLine(FormattableString.Invariant($"W2-2026|{Filing}|{ConfirmedW2.Count}"));
        foreach (var form in ConfirmedW2)
            output.AppendLine(FormattableString.Invariant($"{form.Boxes.Wages:F2}|{form.Boxes.Withheld:F2}"));
        output.AppendLine("```");
        output.AppendLine($"Whole-dollar cross-check · 1a {Money(wages)} · 12e {Money(deduction)} · 15 {Money(taxable)} · 16 {Money(tax)} · 25a {Money(Whole(Amounts["paid"]))}.");
        output.AppendLine("Check [Form 1040](https://www.irs.gov/pub/irs-pdf/f1040.pdf) and [the tax table](https://www.irs.gov/publications/p1040) for 2026. Confirm eligibility and all other boxes separately. Recreate this snapshot after any change. No return was signed, submitted or paid.");
        return output.ToString();
    }
}
