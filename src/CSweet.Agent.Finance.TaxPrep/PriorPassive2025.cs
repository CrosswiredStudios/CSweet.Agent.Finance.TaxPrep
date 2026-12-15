using System.Text;

namespace CSweet.Agent.Finance.TaxPrep;

internal sealed partial class ReturnFile
{
    // Keep both source amounts. Differing balances require a fresh dual-jurisdiction review.
    public sealed record PriorPassive(decimal Federal, decimal California);
    private bool HasPriorPassive => Activities.Values.Any(a => a.Prior != null) ||
        Interests.Values.Any(k => k.Prior != null);
    private bool DifferentPrior => Activities.Values.Select(a => a.Prior).Concat(Interests.Values.Select(k => k.Prior))
        .Any(p => p != null && p.Federal != p.California);
    private const string PriorHelp = "Enter a 2024 suspended passive loss from Form 8582 Part VII column (c) and the corresponding California Form 3801 balance. Use “passive prior rental birch FEDERAL CA” or “passive prior k1 north primary FEDERAL CA”. Enter whole-dollar magnitudes, both zero to clear. Use continuing activities and Schedule E amounts only. Exclude basis, at-risk, QBI and credit carryovers.";

    private string? RecordPrior(string[] words)
    {
        if (words.Length is not (6 or 7) || !Amount(words[^2], out decimal federal) ||
            !Amount(words[^1], out decimal california) || federal != Dollars(federal) ||
            california != Dollars(california)) return PriorHelp;
        PriorPassive? next = federal == 0 && california == 0 ? null : new(federal, california);
        if (words is [_, _, "rental", var alias, _, _] &&
            Activities.TryGetValue("rental " + alias, out var rental))
        {
            rental.Prior = next;
            rental.Confirmed = false;
            rental.AllowedLoss = null;
        }
        else if (words is [_, _, "k1", var name, var person, _, _] &&
            Interests.TryGetValue(name + " " + person, out var interest))
        {
            if (next != null && interest.Basis?.Nonpassive == true)
                return "Only continuing passive interests can use this worksheet. Review any change in participation separately.";
            interest.Prior = next;
            interest.Released = null;
        }
        else return "Record the matching rental or recipient K-1 first. " + PriorHelp;
        if (PassiveReview != null) ClearComputedLosses();
        RecordsChecked = false;
        InvalidateDependentReview();
        return null;
    }

    private string? PriorIssue()
    {
        if (DifferentBasis && !CaliforniaBasisCase)
            return "Different outside basis requires a full-year California-only resident return. Review other jurisdictions separately.";
        foreach (var (key, sheet) in Activities)
            if (sheet.Prior is { } p)
            {
                if (p.Federal != p.California && !Resident()) return DifferentBalances(key, p);
                if (CurrentBuilding(sheet))
                    return $"Check {key}. A building first rented in 2025 cannot use this continuing-property worksheet.";
            }
        foreach (var (key, share) in Interests)
            if (share.Prior is { } p)
            {
                if (p.Federal != p.California && !Resident()) return DifferentBalances("k1 " + key, p);
                if (share.Basis?.Nonpassive == true || !BasisReviewed(share) && (share.Form != "1065" || share.Ordinary <= 0 || share.Rental != 0 ||
                    share.Guaranteed != 0 || share.Earnings != 0 || share.OrdinaryTreatment == "nonpassive"))
                    return $"Check k1 {key}. Only continuing passive partnerships with positive box 1 income or a reviewed cash-basis loss and no other items can use this worksheet.";
            }
        return null;
        bool Resident() => Year == 2025 && States.TryGetValue("CA", out var sheet) && sheet.Scope == "resident";
        static string DifferentBalances(string key, PriorPassive p) =>
            $"Review {key}. Federal {Money(p.Federal)} and California {Money(p.California)} differ. Check the prior returns and prepare differing state amounts separately. Never force the amounts to agree.";
    }

    private void ClearComputedLosses()
    {
        foreach (var a in Activities.Values.Where(a => a.AllowedLoss != null))
        {
            a.AllowedLoss = null;
            a.Confirmed = false;
        }
        foreach (var k in Interests.Values) k.Released = null;
        PassiveReview = null;
    }

    private void WritePriorRows(StringBuilder output)
    {
        if (DifferentPrior || DifferentBasis && (HasPartnerLoss || HasPriorPassive || Activities.Values.Any(a => a.Net(true) < 0)))
        {
            // A changed opening balance alone cannot stand in for reviewing both results.
            var plan = PlanLosses() ?? throw new InvalidDataException();
            output.Append("|caLoss=").Append(string.Join(',', plan.Rows.Select(p =>
                FormattableString.Invariant($"{p.Key.Replace("k1 ", "").Replace("rental ", "").Replace(' ', ':')}:{p.StateAllowed:0}:{p.StateLoss - p.StateAllowed:0}"))));
        }
        if (!HasPriorPassive) return;
        var rows = Activities.OrderBy(p => p.Key, StringComparer.Ordinal)
            .Select(p => (Alias: p.Key.Split(' ')[1], p.Value.Prior))
            .Concat(Interests.OrderBy(p => p.Key, StringComparer.Ordinal)
                .Select(p => (Alias: p.Key.Replace(' ', ':'), p.Value.Prior)));
        output.Append("|prior=").Append(string.Join(',', rows.Select(p =>
            FormattableString.Invariant($"{p.Alias}:{p.Prior?.Federal ?? 0:0}:{p.Prior?.California ?? 0:0}"))));
    }
}
