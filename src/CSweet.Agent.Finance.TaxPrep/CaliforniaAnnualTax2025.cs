using System.Globalization;
using System.Text;

namespace CSweet.Agent.Finance.TaxPrep;

internal sealed partial class ReturnFile
{
    // The Form 3522 payment record is never evidence of a line 14 deduction.
    private string AnnualTaxHelp => $"Check Form 1065 line 14 against the ledger. Use “state CA annualtax {California.AnnualTax:0}” only for one full California annual LLC tax included there, allocated by fixed profit percentages for income or fixed loss percentages for losses. Use “state CA annualtax 0” if none was deducted. Exclude the LLC fee, estimates, penalties and prior years. Review partial deductions or different allocations separately.";

    private string? RecordAnnualTax(string text)
    {
        if (Year != 2025 || !Business || Form != "1065" ||
            !States.TryGetValue("CA", out var ca) || ca is not { Scope: "nexus", Activity: "llc" } ||
            text.Split(' ', StringSplitOptions.RemoveEmptyEntries) is not [_, _, _, var value] ||
            !Amount(value, out var tax) || tax != 0 && tax != California.AnnualTax ||
            tax > DeductionLines.GetValueOrDefault("14")) return AnnualTaxHelp;
        ca.DeductedAnnualTax = tax;
        RecordsChecked = false;
        return null;
    }

    private string? AnnualTaxIssue(StateSheet state)
    {
        var line = DeductionLines.GetValueOrDefault("14");
        if (state.DeductedAnnualTax is not { } tax) return line > 0 ? AnnualTaxHelp : null;
        if (tax == 0) return null;
        if (tax != California.AnnualTax || tax > line) return AnnualTaxHelp;
        if (PartnershipResult == 0 || !ReviewingBooks || Partners.Values.Any(p => p.Terms == null))
            return "For the annual tax adjustment, verify nonzero federal ordinary income or loss, fixed interests, member terms and cash books. Complete other cases separately.";
        if (PartnershipResult < 0 && PartnershipResult + tax > 0 &&
            Partners.Values.Any(p => p.Terms!.Profit != p.Terms.Loss))
            return "The annual tax changes this loss to a California profit. Check differing profit and loss interests separately.";
        return null;
    }

    private decimal[] AnnualTaxShares(KeyValuePair<string, Allocation>[] members, decimal tax)
    {
        if (tax == 0) return new decimal[members.Length];
        // Allocate the residual whole dollars to the largest fractions, breaking ties
        // by the roster's ordinal alias order. The filer checks the actual shares.
        var exact = members.Select(p => tax * (PartnershipResult < 0 ? p.Value.Terms!.Loss : p.Value.Terms!.Profit) / 100m).ToArray();
        var shares = exact.Select(decimal.Floor).ToArray();
        foreach (var i in Enumerable.Range(0, shares.Length).OrderByDescending(i => exact[i] - shares[i])
            .ThenBy(i => i).Take((int)(tax - shares.Sum()))) shares[i]++;
        return shares;
    }

    private void WriteAnnualShares(StringBuilder output, KeyValuePair<string, Allocation>[] members)
    {
        if (States["CA"].DeductedAnnualTax is not { } tax) return;
        if (tax == 0)
        {
            output.Append("|annual=0");
            return;
        }
        var shares = AnnualTaxShares(members, tax);
        output.Append("|annual=").Append(string.Join(',', shares.Select(x => x.ToString("0", CultureInfo.InvariantCulture))));
        output.AppendLine();
        output.AppendLine("California annual LLC tax · Verify Schedule K line 1 and each Schedule K-1 (568) line 1 column (c) and line 18c. Enter each recipient’s addition only once with “k1 ALIAS OWNER caannual AMOUNT” before confirming the K-1.");
        foreach (var (i, member) in members.Index())
            output.AppendLine($"CA member {member.Key} · addition {Money(shares[i])} · California ordinary income {Money(member.Value.Ordinary + shares[i])}");
    }

    private const string AnnualMemberHelp = "Use “k1 north primary caannual AMOUNT” with the final California K-1 line 1 column (c) only for the member’s share of the annual LLC tax deducted in federal ordinary income. Verify the matching line 18c. For a box 1 loss, review outside basis and the remaining California income or loss. Enter whole dollars or zero to clear. Confirm the K-1 again and recalculate California.";

    private decimal AnnualMemberTotal => Interests.Values.Sum(k => k.AnnualTaxShare);
    // A reclassification within a loss only increases income to the extent
    // that the California amount is positive. Loss releases are compared separately.
    private decimal AnnualIncomeChange => Interests.Values.Sum(k => k.Ordinary < 0 && k.Basis?.Nonpassive != true
        ? Math.Max(0, k.Ordinary + k.AnnualTaxShare) : k.AnnualTaxShare);
    private string? MemberAdditionIssue() => MemberAdditionIssue(out _);

    private string? MemberAdditionIssue(out decimal addition)
    {
        addition = AnnualIncomeChange;
        if (AnnualMemberTotal == 0 && !DifferentPrior && !DifferentBasis) return null;
        if (Interests.GroupBy(p => p.Key.Split(' ')[0]).Any(group => group.Sum(p => p.Value.AnnualTaxShare) > California.AnnualTax))
            return "The household’s combined shares for one LLC exceed its annual tax. Check both recipients and remove duplicate additions.";
        if (Interests.Values.Any(k => k.AnnualTaxShare > 0 &&
                (k.Ordinary <= 0 && (!BasisReviewed(k) || !CaliforniaBasisCase) || k.Rental != 0 || k.Form != "1065" || !k.Confirmed)))
            return AnnualMemberHelp;
        if (HasPartnerLoss || HasPriorPassive || Activities.Any(p => Rental(p.Key) && p.Value.Loss > 0) || PassiveReview != null)
        {
            if (PlanLosses() is not { } plan || !Applied(plan))
                return "Review both Form 8582 and California Form 3801 with “passive” after confirming each K-1. Check changed amounts before calculating California.";
            addition = plan.NetAddition;
        }
        return null;
    }
}
