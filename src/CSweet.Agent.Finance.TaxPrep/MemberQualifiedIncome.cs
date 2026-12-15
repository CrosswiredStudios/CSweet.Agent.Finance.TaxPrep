namespace CSweet.Agent.Finance.TaxPrep;

internal sealed partial class ReturnFile
{
    private const string MemberQbiHelp = "Use “qbi linked 0” to preview Form 8995 from the imported Statements A. Replace zero with the prior qualified business loss as a positive whole amount. Use only if each filer has one eligible business or none, all Schedule SE line 13 for that filer belongs to it, and no rentals, other businesses or other adjustments enter QBI. Otherwise enter all reviewed amounts separately.";

    private sealed record MemberIncome(string Key, decimal Statement, decimal DeductibleTax)
    {
        internal decimal Qualified => Statement - DeductibleTax;
    }

    private MemberIncome[]? MemberIncomes()
    {
        if (!CanImportMember || MemberWorkflow.For(Year)?.Qbi != "single-business-per-filer" ||
            PendingMember != null || Interests.Count is < 1 or > 2 || HasTrade || Income("profit") != 0 ||
            Income("other") != 0 || Income("adjustments") != 0 || EmploymentTransferIssue() != null ||
            BeforeQbi() is not decimal before || !InRange(before)) return null;

        var income = FederalIncome(null);
        var earners = new HashSet<string>();
        var companies = new HashSet<string>();
        var rows = new List<MemberIncome>();
        foreach (var (key, entry) in Interests.OrderBy(x => x.Key, StringComparer.Ordinal))
        {
            var pair = key.Split(' ');
            if (pair.Length != 2 || !companies.Add(pair[0]) || !earners.Add(pair[1]) ||
                pair[1] is not ("primary" or "spouse") || pair[1] == "spouse" && Filing != "joint" ||
                entry.Link is not { Stale: false, StatementOrdinary: decimal ordinary } ||
                entry.Form != "1065" || !entry.Confirmed || entry.OrdinaryTreatment != "nonpassive" ||
                entry.Rental != 0 || ordinary <= 0 || ordinary != entry.Ordinary || entry.Prior != null ||
                entry.Released > 0 || entry.Guaranteed != 0 && !entry.ServicesReviewed ||
                entry.Earnings != ordinary + entry.Guaranteed && (entry.Earnings != 0 || entry.Guaranteed != 0))
                return null;
            // Only one source per earner. Guaranteed service payments can affect
            // Schedule SE, but never increase the Statement A amount.
            var tax = pair[1] == "primary" ? income.Primary : income.Spouse;
            rows.Add(new(key, ordinary, EmploymentAmount(tax / 2)));
        }
        return rows.Sum(x => x.DeductibleTax) == income.Half ? rows.ToArray() : null;
    }

    private bool CurrentMemberAmounts(QbiReview review) => review.MemberKeys == null ||
        MemberIncomes() is { } rows && rows.Select(r => r.Key).SequenceEqual(review.MemberKeys) &&
        rows.Select(r => r.Qualified).SequenceEqual(review.Businesses);

    private string MemberBreakdown(QbiReview review)
    {
        if (review.MemberKeys == null || MemberIncomes() is not { } rows) return "";
        var details = rows.Select((row, i) =>
            $"Row {i + 1} · {row.Key} · Statement A {Money(row.Statement)} less Schedule SE line 13 {Money(row.DeductibleTax)} = {Money(row.Qualified)}.");
        return string.Join("\n", details) +
            "\nConfirm only if both the allocation and eligibility are correct. This excludes guaranteed payments and all rentals from QBI. Check all deductions and any suspended losses. Use the complete manual worksheet if anything differs.\n";
    }
}
