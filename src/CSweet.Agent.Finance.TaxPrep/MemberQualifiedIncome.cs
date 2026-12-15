using System.Security.Cryptography;
using System.Text.Json;
using CSweet.TaxEngine.Calculations;

namespace CSweet.Agent.Finance.TaxPrep;

internal sealed partial class ReturnFile
{
    private const string MemberQbiHelp = "Use “qbi linked 0” for one eligible business per filer or “qbi allocate 0” for multiple eligible businesses of the same filer. Replace zero with the prior business loss as a positive whole amount. Use only if all QBI comes from the imported Statements A and the only adjustment is the deductible self-employment tax. Check rental eligibility separately. Otherwise enter all reviewed amounts manually.";
    private const string GrossReview = "Confirm only if each K-1 box 14 code C amount shown is the gross income taken into account for this deduction. Check the actual records. If those amounts differ, use the full manual worksheet. This calculation uses the regular Schedule SE method.";

    private sealed record MemberIncome(string Key, string Owner, decimal Statement, int? Gross, decimal DeductibleTax)
    {
        internal decimal Qualified => Statement - DeductibleTax;
    }

    private static bool SharedDeduction(MemberIncome[] rows) => rows.DistinctBy(r => r.Owner).Count() < rows.Length;

    private MemberIncome[]? MemberIncomes()
    {
        if (!CanImportMember || MemberWorkflow.For(Year)?.Qbi is not { } method ||
            PendingMember != null || Interests.Count is < 1 or > 4 || HasTrade || Income("profit") != 0 ||
            Income("other") != 0 || Income("adjustments") != 0 || EmploymentTransferIssue() != null ||
            BeforeQbi() is not decimal before || !InRange(before)) return null;

        var companies = new HashSet<string>();
        var rows = new List<MemberIncome>();
        foreach (var (key, entry) in Interests.OrderBy(x => x.Key, StringComparer.Ordinal))
        {
            var pair = key.Split(' ');
            if (pair.Length != 2 || !companies.Add(pair[0]) ||
                pair[1] is not ("primary" or "spouse") || pair[1] == "spouse" && Filing != "joint" ||
                entry.Link is not { Stale: false, StatementOrdinary: decimal ordinary } link ||
                entry.Form != "1065" || !entry.Confirmed || entry.OrdinaryTreatment != "nonpassive" ||
                entry.Rental != 0 || ordinary <= 0 || ordinary != entry.Ordinary || entry.Prior != null ||
                entry.Released > 0 || entry.Guaranteed != 0 && !entry.ServicesReviewed ||
                entry.Earnings != ordinary + entry.Guaranteed && (entry.Earnings != 0 || entry.Guaranteed != 0))
                return null;
            rows.Add(new(key, pair[1], ordinary, link.CodeC, 0));
        }

        var income = FederalIncome(null);
        var result = rows.ToArray();
        bool split = SharedDeduction(result);
        // Never infer gross income from net earnings. Require a reviewed positive
        // code A and the corresponding gross amount for the allocation workflow.
        if (split && (method != "gross-income-by-filer" || rows.Any(r => r.Gross is not > 0 ||
            Interests[r.Key].Earnings <= 0 || Interests[r.Key].Earnings > r.Gross))) return null;

        foreach (var group in rows.Index().GroupBy(p => p.Item.Owner))
        {
            var tax = group.Key == "primary" ? income.Primary : income.Spouse;
            var half = EmploymentAmount(tax / 2);
            var members = group.ToArray();
            if (members.Length == 1)
            {
                var (index, row) = members[0];
                result[index] = row with { DeductibleTax = half };
                continue;
            }
            var amounts = MemberDeduction.Allocate((int)half, members.Select(p => p.Item.Gross!.Value).ToArray());
            if (amounts == null) return null;
            for (int i = 0; i < amounts.Length; i++)
                result[members[i].Index] = members[i].Item with { DeductibleTax = amounts[i] };
        }
        return result.Sum(x => x.DeductibleTax) == income.Half ? result : null;
    }

    private string? AllocationReview(MemberIncome[] rows, decimal loss) => !SharedDeduction(rows) ? null :
        Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Edition.Fingerprint, rows, loss, sources = rows.Select(r => Interests[r.Key].Link!.Digest)
        })))[..12];

    private static string QbiConfirmation(QbiReview review) => review.RentalReview is { } rental
        ? "qbi confirm rentals " + rental : review.AllocationReview is { } code
        ? "qbi confirm gross " + code : "qbi confirm";

    private bool CurrentMemberAmounts(QbiReview review) =>
        review.RentalChoices != null || review.RentalReview != null ? CurrentRentalAmounts(review) :
        review.MemberKeys == null ? review.AllocationReview == null :
        MemberIncomes() is { } rows && rows.Select(r => r.Key).SequenceEqual(review.MemberKeys) &&
        rows.Select(r => r.Qualified).SequenceEqual(review.Businesses) &&
        review.AllocationReview == AllocationReview(rows, review.PriorLoss);

    private string MemberBreakdown(QbiReview review)
    {
        if (review.MemberKeys == null || MemberIncomes() is not { } rows) return "";
        bool split = SharedDeduction(rows);
        var details = rows.Select((row, i) =>
            $"Row {i + 1} · {row.Key} · Statement A {Money(row.Statement)} less Schedule SE line 13 {Money(row.DeductibleTax)} = {Money(row.Qualified)}." +
            (split ? $" Gross {Money(row.Gross!.Value)} of {Money(rows.Where(r => r.Owner == row.Owner).Sum(r => (decimal)r.Gross!.Value))} for {row.Owner}." : ""));
        var totals = split ? GrossReview + "\n" + string.Join("\n", rows.GroupBy(r => r.Owner).Select(group =>
            $"{group.Key} · Schedule SE line 13 total {Money(group.Sum(r => r.DeductibleTax))}.")) + "\n" : "";
        if (review.RentalChoices != null) return totals + string.Join("\n", details) + "\nGuaranteed payments are excluded from QBI.\n";
        return totals + string.Join("\n", details) +
            "\nConfirm only if the allocation and eligibility are correct. This excludes guaranteed payments and all rentals from QBI. Check all deductions and any suspended losses. Use the complete manual worksheet if anything differs.\n";
    }
}
