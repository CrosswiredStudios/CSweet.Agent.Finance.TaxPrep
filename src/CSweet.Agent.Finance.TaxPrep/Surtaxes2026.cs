using System.Text;

namespace CSweet.Agent.Finance.TaxPrep;

internal sealed partial class ReturnFile
{
    internal const string SurtaxHelp = """
        For 2025 or 2026 personal cases use “medicare BOX5 BOX6 RRTA RRTAWITHHELD” for joint totals from all W-2s. Last two amounts are railroad compensation and its additional Medicare withholding. Use zeros if none. Forms 4137 and 8919 require separate review. Include the computed additional withholding exactly once in the OTHER amount of “payments”.
        For domestic ordinary income use “niit ADJUSTMENT INTEREST TAX EXPENSES MODIFICATIONS” for reviewed Form 8960 lines 4b, 9a, 9b, 9c and 10. Use signed 4b and 10. Review passive treatment, non-investment activities and permitted expenses. Assumes no gains, foreign exclusions, dividends, annuities or other adjustments. Review other situations separately.
        Use “medicare clear” or “niit clear” to withdraw that worksheet. Review taxes, credits and payments again.
        """;

    // Keep reviewed inputs tied to the income that was used to make each decision.
    public sealed record MedicareReview(decimal Wages, decimal Withheld, decimal Railroad, decimal RailroadWithheld,
        string Status, decimal BoxOne, decimal Primary, decimal Spouse, string[] Statements);
    public sealed record InvestmentReview(decimal Adjustment, decimal Interest, decimal Taxes, decimal Expenses, decimal Modifications,
        string Status, decimal InterestIncome, decimal Trade, decimal Rent, decimal Share, string[] Activities);
    public MedicareReview? Medicare { get; set; }
    public InvestmentReview? Investment { get; set; }
    private decimal Income(string key) => Amounts.GetValueOrDefault(key);
    private decimal Shares => Interests.Values.Sum(x => x.Net);
    private string[] InvestmentActivities() => Interests.OrderBy(p => p.Key, StringComparer.Ordinal)
        .Select(p => FormattableString.Invariant($"{p.Key} {p.Value.Form} {p.Value.Net} {p.Value.OrdinaryTreatment} {p.Value.RentalTreatment}"))
        .Concat(Interests.OrderBy(p => p.Key, StringComparer.Ordinal).Where(p => p.Value.Guaranteed > 0)
            .Select(p => FormattableString.Invariant($"{p.Key} {p.Value.Ordinary} {p.Value.Guaranteed} {p.Value.ServicesReviewed}")))
        .Concat(Activities.Where(p => Rental(p.Key)).OrderBy(p => p.Key, StringComparer.Ordinal)
            .Select(p => FormattableString.Invariant($"{p.Key} {p.Value.Carry(true)}"))).ToArray();
    private decimal MedicareThreshold => Filing == "joint" ? Edition.Payroll.JointThreshold : Edition.Payroll.Threshold;
    private decimal InvestmentThreshold => Filing is "joint" or "surviving spouse" ? Edition.Payroll.JointThreshold : Edition.Payroll.Threshold;
    private decimal AdditionalWithholding(MedicareReview m) =>
        Math.Max(0, m.Withheld - Cents(m.Wages * Edition.Payroll.RegularWithholding)) + m.RailroadWithheld;

    private string? AnswerSurtax(string text)
    {
        var w = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (!HasReturnEdition || Business) return SurtaxHelp;
        if (w is ["medicare", "clear"]) Medicare = null;
        else if (w is ["niit", "clear"]) Investment = null;
        else if (Filing is "" or "separate" || PendingW2 != null || WageMismatch || Income("other") != 0 ||
                 Flags.Contains("investments")) return "Review filing status, wages and unclassified income first. " + SurtaxHelp;
        else if (w is ["medicare", var w5, var w6, var rr, var rw] &&
            Amount(w5, out var wages) && Amount(w6, out var withheld) && Amount(rr, out var rail) &&
            Amount(rw, out var rrWithheld) && withheld <= wages && rrWithheld <= rail)
            Medicare = new(wages, withheld, rail, rrWithheld, Filing, Income("wages"), PrimaryProfit, SpouseProfit,
                ConfirmedW2.Select(x => x.Digest).ToArray());
        else if (w is ["niit", var adj, var i, var t, var e, var mod] && Signed(adj, out var adjustment) &&
            Amount(i, out var interest) && Amount(t, out var taxes) && Amount(e, out var expenses) && Signed(mod, out var changes))
            Investment = new(adjustment, interest, taxes, expenses, changes, Filing, Income("interest"), Income("profit"), RentalIncome, Shares, InvestmentActivities());
        else return SurtaxHelp;
        RecordsChecked = false;
        return null;
    }

    private IEnumerable<(string Key, string Prompt)> SurtaxQuestions()
    {
        if (Medicare is { } m)
        {
            if (m.Status != Filing || m.BoxOne != Income("wages") || m.Primary != PrimaryProfit || m.Spouse != SpouseProfit ||
                !m.Statements.SequenceEqual(ConfirmedW2.Select(x => x.Digest)))
                yield return ("medicare", "Wages, filing status or self-employment changed. Review and enter “medicare” again.");
            if (AdditionalWithholding(m) > (Payments?.Other ?? 0))
                yield return ("payments", $"Include Form 8959 line 24 of {Money(AdditionalWithholding(m))} once in 25c with “payments”.");
        }
        if (Investment is { } n && (n.Status != Filing || n.InterestIncome != Income("interest") ||
            n.Trade != Income("profit") || n.Rent != RentalIncome || n.Share != Shares || !n.Activities.SequenceEqual(InvestmentActivities())))
            yield return ("niit", "Income or filing status changed. Check activity classification and re-enter “niit”.");
        if ((Medicare != null || Investment != null) && Income("other") != 0)
            yield return ("surtaxes", "Classify other income and review the additional taxes outside the ordinary-income calculation.");
    }

    private readonly record struct Surtaxes(decimal Employment, decimal SelfEmployment, decimal Investment)
    {
        public decimal Total => Employment + SelfEmployment + Investment;
    }

    private Surtaxes CalculateSurtaxes(decimal agi, decimal earnings, StringBuilder output, ReviewForms? forms)
    {
        decimal employment = 0, self = 0, niit = 0;
        void Explain(string text)
        {
            output.AppendLine(text);
            forms?.Notes.AppendLine(text);
        }
        if (Medicare is { } m)
        {
            decimal threshold = MedicareThreshold;
            decimal excess = Math.Max(0, m.Wages - threshold);
            decimal railroad = Math.Max(0, m.Railroad - threshold);
            decimal available = Math.Max(0, threshold - m.Wages);
            decimal taxable = Math.Max(0, earnings - available);
            decimal wageTax = Cents(excess * Edition.Payroll.Additional), railroadTax = Cents(railroad * Edition.Payroll.Additional);
            employment = wageTax + railroadTax;
            self = Cents(taxable * Edition.Payroll.Additional);
            decimal withheld = AdditionalWithholding(m);
            forms?.Add("8959", ("1", m.Wages), ("2", 0), ("3", 0), ("4", m.Wages), ("5", threshold),
                ("6", excess), ("7", wageTax), ("8", m.Railroad), ("9", threshold), ("10", railroad),
                ("11", railroadTax), ("12", employment), ("13", earnings), ("14", threshold), ("15", m.Wages),
                ("16", available), ("17", taxable), ("18", self), ("19", m.Withheld), ("20", m.Wages),
                ("21", Cents(m.Wages * Edition.Payroll.RegularWithholding)), ("22", withheld - m.RailroadWithheld), ("23", m.RailroadWithheld), ("24", withheld));
            Explain($"[Form 8959]({IrsForm("f8959")}) · employment {Money(employment)} · self-employment {Money(self)} · withholding included in payments {Money(withheld)}. Verify all W-2s and RRTA separately.");
        }
        else if (Income("wages") + earnings > MedicareThreshold)
            Explain("Review Form 8959 using “medicare”. Additional Medicare tax is excluded until box 5 and 6 totals are supplied.");
        if (Investment is { } n)
        {
            decimal business = Income("profit") + RentalIncome + Shares;
            decimal adjusted = business + n.Adjustment;
            decimal gross = Income("interest") + adjusted;
            decimal costs = n.Interest + n.Taxes + n.Expenses;
            decimal deductions = costs + n.Modifications;
            decimal net = Math.Max(0, gross - deductions);
            decimal over = Math.Max(0, agi - InvestmentThreshold);
            decimal taxable = Math.Min(net, over);
            niit = Cents(taxable * Edition.Payroll.InvestmentRate);
            forms?.Add("8960", ("1", Income("interest")), ("2", 0), ("3", 0), ("4a", business), ("4b", n.Adjustment),
                ("4c", adjusted), ("5d", 0), ("6", 0), ("7", 0), ("8", gross), ("9a", n.Interest), ("9b", n.Taxes),
                ("9c", n.Expenses), ("9d", costs), ("10", n.Modifications), ("11", deductions), ("12", net),
                ("13", agi), ("14", InvestmentThreshold), ("15", over), ("16", taxable), ("17", niit));
            Explain($"[Form 8960]({IrsForm("f8960")}) · net investment income {Money(net)} · tax {Money(niit)}. Check line 4b, allowed expenses and the assumption that MAGI equals AGI.");
        }
        else if (agi > InvestmentThreshold)
            Explain("Review Form 8960 using “niit”. Investment income tax is excluded until the activity and expense adjustments are reviewed.");
        return new(employment, self, niit);
    }
}
