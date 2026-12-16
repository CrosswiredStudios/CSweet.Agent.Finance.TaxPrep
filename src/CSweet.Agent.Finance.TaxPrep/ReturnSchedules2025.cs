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

    internal sealed record Addition(decimal Basis, int Month);

    private static void ClearBuilding(OwnerActivity sheet)
    {
        sheet.BuildingBasis = null;
        sheet.ServiceYear = sheet.ServiceMonth = 0;
        sheet.Additions = [];
        sheet.History = [];
        sheet.Lines.Remove("depreciation");
    }

    private string? RecordBuilding(OwnerActivity sheet, string[] words)
    {
        const string help = "Use “rental cabin building BASIS YEAR MONTH” only for a 100% residential rental building under 27.5-year GDS held through year-end. Exclude land, personal use, conversions, dispositions, basis changes and prior corrections. Otherwise enter reviewed depreciation manually.";
        if (words.Length < 6 || !Amount(words[3], out var basis) || basis <= 0 ||
            !int.TryParse(words[4], out int start) || !int.TryParse(words[5], out int month) || month is < 1 or > 12 ||
            start < 1987 || start > Year || sheet.Value("personal") != 0) return help;
        int pos = 6;
        if (ReadHistory(words, ref pos, start, month, basis, out var history) is { } problem) return problem;
        if (history.Length == 0 && (Year - start) * 12 - month >= Edition.ResidentialMonths - 12)
            return "Review the final recovery year and accumulated depreciation before entering the amount.";
        if (Year == 2025 && (start == Year || words.Length > 6) && Dollars(basis) != basis)
            return "Use a reviewed whole-dollar building basis for Form 4562.";

        const string separate = "Use one “addition BASIS MONTH” per separately placed 2025 structural improvement after the building details. Match the recorded improvements total with whole dollars. Only 27.5-year GDS, held through year-end, up to two new assets including the building. Exclude equipment, furnishings and land. Otherwise enter reviewed depreciation manually.";
        var additions = new List<Addition>();
        for (int i = pos; i < words.Length; i += 3)
        {
            if (Year != 2025 || i + 2 >= words.Length || words[i] != "addition" ||
                additions.Count >= (start == Year ? 1 : 2) ||
                !Amount(words[i + 1], out var cost) || cost <= 0 || cost != Dollars(cost) ||
                !int.TryParse(words[i + 2], out int placed) || placed is < 1 or > 12 ||
                start == Year && placed < month) return separate;
            additions.Add(new(cost, placed));
        }
        if (Year == 2025 && additions.Sum(x => x.Basis) != sheet.Value("improvements")) return separate;
        sheet.History = history;
        sheet.BuildingBasis = basis;
        sheet.ServiceYear = start;
        sheet.ServiceMonth = month;
        sheet.Additions = additions.ToArray();
        sheet.Lines["depreciation"] = TotalDepreciation(sheet);
        return null;
    }

    private decimal TotalDepreciation(OwnerActivity a)
    {
        if (a.History.Length > 0)
            return a.History.Sum(x => AnnualExpense(x, Year, x.Prior)) +
                a.Additions.Sum(x => ResidentialExpense(x.Basis, Year, x.Month));
        decimal building = ResidentialExpense(a.BuildingBasis!.Value, a.ServiceYear, a.ServiceMonth);
        if (a.Additions.Length == 0) return building;
        // For a prior-year building round the exact full-year amount once on line 17.
        if (!CurrentBuilding(a)) building = Dollars(a.BuildingBasis.Value * 12 / Edition.ResidentialMonths);
        return building + a.Additions.Sum(x => ResidentialExpense(x.Basis, Year, x.Month));
    }

    private bool Needs4562(OwnerActivity a) => CurrentBuilding(a) || a.Additions.Length > 0;

    private bool CheckBuilding(OwnerActivity a)
    {
        if (a.BuildingBasis is not decimal basis) return a.Additions.Length == 0 && a.History.Length == 0;
        return basis > 0 && a.ServiceMonth is >= 1 and <= 12 && a.ServiceYear >= 1987 && a.ServiceYear <= Year &&
            (a.History.Length > 0 ? MatchedHistory(a.History, a.ServiceYear, a.ServiceMonth, basis) :
                (Year - a.ServiceYear) * 12 - a.ServiceMonth < Edition.ResidentialMonths - 12) &&
            (!Needs4562(a) || basis == Dollars(basis)) &&
            (!CurrentBuilding(a) || a.Value("rented") <= AvailableRentalDays(a.ServiceMonth)) &&
            a.Additions.Length <= (CurrentBuilding(a) ? 1 : 2) &&
            a.Additions.All(x => x.Month is >= 1 and <= 12 && (!CurrentBuilding(a) || x.Month >= a.ServiceMonth) &&
                x.Basis > 0 && x.Basis == Dollars(x.Basis)) &&
            a.Additions.Sum(x => x.Basis) == a.Value("improvements") &&
            a.Value("depreciation") == TotalDepreciation(a);
    }

    private static bool UnallocatedImprovements(OwnerActivity a) =>
        a.Value("improvements") != a.Additions.Sum(x => x.Basis);

    private bool WholeMemberTax => Year == 2025 && Interests.Values.Any(k => k.Earnings > 0 || k.Basis?.Nonpassive == true && k.Earnings < 0) &&
        !HasTrade && Income("profit") == 0;
    private decimal EmploymentAmount(decimal amount) => WholeMemberTax ? Dollars(amount) : Cents(amount);
    private bool HasOwnerPay(string key) => key is "wages" or "paid" || key == "itemized" && ItemizationReview != null ||
        key == "interest" && ReviewedBankInterest != null ||
        NeedsWorkPay && key is ("tips" or "overtime") ||
        key == "sswages" && PrimaryProfit > 0 || key == "spousewages" && SpouseProfit > 0;

    private decimal ReviewedEarnedIncome(decimal wages) =>
        WholeMemberTax ? wages + PrimaryProfit + SpouseProfit - FederalIncome(null).Half : wages;

    private bool HasNetLossShare(string person) => Year == 2025 && Interests.Any(x =>
        x.Key.EndsWith(" " + person, StringComparison.Ordinal) && x.Value.Earnings < 0 &&
        x.Value.Basis?.Nonpassive == true && BasisReviewed(x.Value));

    private string? EmploymentTransferIssue()
    {
        if (!WholeMemberTax) return null;
        if (CoveredWageConflict() is { } conflict) return conflict.Problem;
        foreach (var (person, profit, key) in new[] { ("primary", PrimaryProfit, "sswages"), ("spouse", SpouseProfit, "spousewages") })
        {
            if (profit == 0 || HasNetLossShare(person) && Earnings(profit) == 0) continue;
            if (!Amounts.TryGetValue(key, out var wages) || wages != Dollars(wages) || Earnings(profit) == 0)
                return $"Review {person} Schedule SE. Use whole-dollar Social Security wages. Earnings below the regular filing threshold need separate preparation.";
        }
        return null;
    }

    private void WriteScheduleInputs(StringBuilder output)
    {
        if (Activities.Values.Any(a => Needs4562(a) || a.History.Length > 0))
        {
            string Building(OwnerActivity a)
            {
                if (a.History.Length > 0)
                    return "h" + string.Join('~', a.History.Select(x => x.Marker)) +
                        string.Concat(a.Additions.Select(x => FormattableString.Invariant($"+{x.Month}:{x.Basis:0}")));
                if (!Needs4562(a)) return "0";
                string prefix = CurrentBuilding(a) ? "" : a.ServiceYear.ToString(CultureInfo.InvariantCulture) + ":";
                return prefix + FormattableString.Invariant($"{a.ServiceMonth}:{a.BuildingBasis:0}") +
                    string.Concat(a.Additions.Select(x => FormattableString.Invariant($":{x.Month}:{x.Basis:0}")));
            }
            output.Append("|build=").Append(string.Join(',', Activities.OrderBy(p => p.Key, StringComparer.Ordinal)
                .Select(p => Building(p.Value))));
        }
        if (WholeMemberTax || Interests.Values.Any(k => k.Basis?.Nonpassive == true))
            output.Append("|earn=").Append(string.Join(',', Interests.OrderBy(p => p.Key, StringComparer.Ordinal)
                .Select(p => p.Value.Earnings.ToString("0", CultureInfo.InvariantCulture))));
        if (Interests.Values.Any(k => k.Guaranteed > 0))
            output.Append("|services=").Append(string.Join(',', Interests.OrderBy(p => p.Key, StringComparer.Ordinal)
                .Select(p => p.Value.Guaranteed == 0 ? "0" : FormattableString.Invariant($"{p.Value.Ordinary:0}:{p.Value.Guaranteed:0}"))));
        WritePriorRows(output);
        WriteBasisRows(output);
        if (AnnualMemberTotal > 0)
            output.Append("|annual=").Append(string.Join(',', Interests.OrderBy(p => p.Key, StringComparer.Ordinal)
                .Select(p => p.Value.AnnualTaxShare.ToString("0", CultureInfo.InvariantCulture))));
        if (Qbi is { AllocationReview: not null, MemberKeys: { } keys })
            output.Append("|qbiGross=").Append(string.Join(',', keys.Select(key =>
                key.Replace(' ', ':') + ":" + Interests[key].Link!.CodeC!.Value.ToString(CultureInfo.InvariantCulture))));
        // Preserve the user's Statement A order even when each filer owns
        // just one business. A matching manual total cannot establish a link.
        else if (Qbi is { Confirmed: true, RentalChoices: null, MemberKeys: { Length: > 0 } linked })
            output.Append("|qbiMembers=").Append(string.Join(',', linked.Select(key => key.Replace(' ', ':'))));
        if (Qbi?.RentalChoices is { } choices)
            output.Append("|qbiRent=").Append(string.Join(',', choices));
        output.AppendLine();
    }
}
