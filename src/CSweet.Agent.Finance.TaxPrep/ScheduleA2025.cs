using CSweet.TaxEngine.Calculations;
using System.Globalization;

namespace CSweet.Agent.Finance.TaxPrep;

internal sealed partial class ReturnFile
{
    public sealed record DeductionReview(ItemizedExpenses Expenses, string EditionId, decimal Agi, decimal Withheld,
        string Filing, bool Confirmed);
    public DeductionReview? ItemizationReview { get; set; }

    internal const string ScheduleAHelp =
        "Use “schedulea MEDICAL OTHERINCOMETAX REALTY PROPERTY MORTGAGE CASH [PREPFEES]”. Enter whole dollars, zero where absent. " +
        "Use eligible unreimbursed medical costs, additional state and local income taxes actually paid during 2025 (including eligible SDI, excluding W-2 box 17), " +
        "personal real estate tax, annual value-based personal property tax, fully deductible home acquisition interest from Form 1098 and eligible cash gifts to public charities. " +
        "Optionally add personal tax preparation fees paid in 2025 for California. Exclude rental and business amounts. Check receipts, loan limits and California differences. Use “schedulea clear” to replace this worksheet.";

    private decimal StateIncomeWithheld => Dollars(ConfirmedW2.Sum(w => w.Boxes.States.Single().Withheld!.Value));

    private ItemizationResult CompareDeductions(ItemizedExpenses costs) =>
        Itemization.Calculate(Edition.Itemization, costs, FederalIncome(null).AGI, StateIncomeWithheld,
            Filing == "joint" ? Edition.ResidentDefaults.JointLimit : Edition.ResidentDefaults.SingleLimit);

    private bool CanCompareDeductions() =>
        Year == 2025 && !Business && Filing is "single" or "joint" &&
        States.Count == 1 && States.TryGetValue("CA", out var ca) && ca.Scope == "resident" &&
        PendingW2 == null && ConfirmedW2.Count > 0 && !WageMismatch &&
        ConfirmedW2.All(w => w.Boxes.States is [{ Code: "CA", Withheld: >= 0 }]) &&
        Fields().TakeWhile(f => f.Field != "itemized").All(f => Amounts.ContainsKey(f.Field)) &&
        !HasTrade && !Flags.Intersect(["investments","dependent","blind","senior"]).Any();

    private string? DeductionIssue()
    {
        if (ItemizationReview is not { } a) return null;
        const string invalid = "Income, withholding, status, expenses or rules changed. Re-enter Schedule A or clear it. " + ScheduleAHelp;
        if (a.Expenses == null || !CanCompareDeductions() || a.EditionId != Edition.Fingerprint || a.Filing != Filing ||
            a.Agi != FederalIncome(null).AGI || a.Withheld != StateIncomeWithheld ||
            !Amounts.TryGetValue("itemized", out var amount)) return invalid;
        try
        {
            if (amount != CompareDeductions(a.Expenses).FederalTotal) return invalid;
        }
        catch (InvalidDataException) { return invalid; }
        return a.Confirmed ? null : DeductionComparison() + " Verify eligibility and amounts before “schedulea confirm”.";
    }

    internal string DeductionComparison()
    {
        if (ItemizationReview is not { } a) return "Schedule A cleared.";
        var result = CompareDeductions(a.Expenses);
        var ca = Filing == "joint" ? Edition.ResidentDefaults.Household : Edition.ResidentDefaults.Single;
        return $"Schedule A · AGI {Money(a.Agi)} · medical after floor {Money(result.AllowedMedical)} · W-2 state income tax {Money(a.Withheld)} · SALT {Money(result.TotalLocalTaxes)} before limits, {Money(result.FederalLocalTaxes)} allowed. " +
            $"Federal itemized {Money(result.FederalTotal)} vs standard {Money(BasicDeduction())}. " +
            $"Personal tax preparation fees {Money(a.Expenses.TaxPreparationFees)} · California after floor {Money(result.CaliforniaMiscAllowed)}. " +
            $"California itemized {Money(result.CaliforniaTotal)} vs standard {Money(ca)}. " +
            "After checking the household use “resident CA compare COUNT” with the number of dependent exemptions. " +
            "Complete sales tax elections, other deductions, contributions with special limits, carryovers and loan adjustments separately.";
    }

    private void DropDeductionReview()
    {
        if (ItemizationReview == null) return;
        ItemizationReview = null;
        Amounts.Remove("itemized");
        if (States.TryGetValue("CA", out var ca)) DropCalculation(ca);
    }

    private string? AnswerScheduleA(string text)
    {
        if (Business || Year != 2025) return "Schedule A comparison requires a 2025 personal case.";
        if (text == "schedulea clear")
        {
            if (ItemizationReview == null) return "No active Schedule A worksheet.";
            DropDeductionReview();
            InvalidateDependentReview();
        }
        else if (text == "schedulea confirm")
        {
            if (ItemizationReview is not { } review) return ScheduleAHelp;
            var validation = review with { Confirmed = true };
            ItemizationReview = validation;
            if (DeductionIssue() is { } issue)
            {
                ItemizationReview = review;
                return issue;
            }
        }
        else
        {
            var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length is not (7 or 8) || !parts.Skip(1).All(s => s.Length <= 8 &&
                int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out _))) return ScheduleAHelp;
            if (!CanCompareDeductions())
                return "Verify the California W-2s, full-year residence, single or joint status and federal income entries first.";
            var v = parts.Skip(1).Select(s => decimal.Parse(s, CultureInfo.InvariantCulture)).ToArray();
            var costs = new ItemizedExpenses(v[0], v[1], v[2], v[3], v[4], v[5], v.ElementAtOrDefault(6));
            ItemizationResult result;
            try { result = CompareDeductions(costs); }
            catch (InvalidDataException ex) { return ex.Message; }
            ItemizationReview = new(costs, Edition.Fingerprint, FederalIncome(null).AGI, StateIncomeWithheld, Filing, false);
            Amounts["itemized"] = result.FederalTotal;
            DropCalculation(States["CA"]);
            InvalidateDependentReview();
        }
        RecordsChecked = false;
        return null;
    }
}
