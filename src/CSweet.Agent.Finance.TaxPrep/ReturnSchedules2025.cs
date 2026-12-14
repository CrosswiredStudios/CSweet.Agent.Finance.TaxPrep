using System.Globalization;
using System.Text;

namespace CSweet.Agent.Finance.TaxPrep;

internal sealed partial class ReturnFile
{
    // Use the unrounded straight-line fraction before rounding to the return's whole dollars.
    private decimal ResidentialExpense(decimal basis, int year, int month)
    {
        decimal months = year == Year ? 12.5m - month : 12;
        decimal deduction = basis * months / Edition.ResidentialMonths;
        return Year == 2025 && year == Year ? Dollars(deduction) : Cents(deduction);
    }

    private bool CurrentBuilding(OwnerActivity a) => a.BuildingBasis != null && a.ServiceYear == Year;

    private int AvailableRentalDays(int month) =>
        (new DateTime(Year + 1, 1, 1) - new DateTime(Year, month, 1)).Days;

    private bool CheckBuilding(OwnerActivity a)
    {
        if (!CurrentBuilding(a)) return true;
        decimal basis = a.BuildingBasis!.Value;
        return a.ServiceMonth is >= 1 and <= 12 && basis == Dollars(basis) && basis > 0 &&
            a.Value("rented") <= AvailableRentalDays(a.ServiceMonth) &&
            a.Value("depreciation") == ResidentialExpense(basis, Year, a.ServiceMonth);
    }

    private bool WholeMemberTax => Year == 2025 && Interests.Values.Any(k => k.Earnings > 0) &&
        !HasTrade && Income("profit") == 0;
    private decimal EmploymentAmount(decimal amount) => WholeMemberTax ? Dollars(amount) : Cents(amount);
    private bool HasOwnerPay(string key) => key is "wages" or "paid" ||
        key == "sswages" && PrimaryProfit > 0 || key == "spousewages" && SpouseProfit > 0;

    private decimal ReviewedEarnedIncome(decimal wages) =>
        WholeMemberTax ? wages + PrimaryProfit + SpouseProfit - FederalIncome(null).Half : wages;

    private string? EmploymentTransferIssue()
    {
        if (!WholeMemberTax) return null;
        foreach (var (person, profit, key) in new[] { ("primary", PrimaryProfit, "sswages"), ("spouse", SpouseProfit, "spousewages") })
        {
            if (profit == 0) continue;
            if (!Amounts.TryGetValue(key, out var wages) || wages != Dollars(wages) || Earnings(profit) == 0)
                return $"Review {person} Schedule SE. Use whole-dollar Social Security wages. Earnings below the regular filing threshold need separate preparation.";
        }
        decimal threshold = Filing == "joint" ? Edition.Payroll.JointThreshold : Edition.Payroll.Threshold;
        if (Income("wages") + Earnings(PrimaryProfit) + Earnings(SpouseProfit) > threshold)
            return "Review Form 8959 and actual Medicare wages separately.";
        return null;
    }

    private void WriteScheduleInputs(StringBuilder output)
    {
        if (Activities.Values.Any(CurrentBuilding))
        {
            string Building(OwnerActivity a) => CurrentBuilding(a)
                ? FormattableString.Invariant($"{a.ServiceMonth}:{a.BuildingBasis:0}") : "0";
            output.Append("|build=").Append(string.Join(',', Activities.OrderBy(p => p.Key, StringComparer.Ordinal)
                .Select(p => Building(p.Value))));
        }
        if (WholeMemberTax)
            output.Append("|earn=").Append(string.Join(',', Interests.OrderBy(p => p.Key, StringComparer.Ordinal)
                .Select(p => p.Value.Earnings.ToString("0", CultureInfo.InvariantCulture))));
        output.AppendLine();
    }
}
