using System.Globalization;
using System.Text;

namespace CSweet.Agent.Finance.TaxPrep;

internal sealed partial class ReturnFile
{
    // Separate the three agreement percentages from the six actual liability balances.
    // The current transfer covers a fixed interest, held all year.
    public sealed record MemberTerms(decimal Profit, decimal Loss, decimal Capital, decimal NonrecourseStart,
        decimal NonrecourseEnd, decimal QualifiedStart, decimal QualifiedEnd, decimal RecourseStart, decimal RecourseEnd)
    {
        internal string Transfer() => string.Join(',', new[] { Profit, Loss, Capital, NonrecourseStart, NonrecourseEnd,
            QualifiedStart, QualifiedEnd, RecourseStart, RecourseEnd }.Select(n => n.ToString("0.##", CultureInfo.InvariantCulture)));
    }

    private const string TermsHelp = "For a fixed interest held all year use “partner alpha terms PROFIT LOSS CAPITAL NR_START NR_END QUALIFIED_START QUALIFIED_END RECOURSE_START RECOURSE_END”. Enter percentages from the agreement, then whole-dollar beginning and ending shares of nonrecourse, qualified nonrecourse and recourse debt. Verify identical California treatment. Use “partner alpha terms clear” to remove that worksheet.";

    private string? SetTerms(string[] words)
    {
        if (Year != 2025 || !Partners.TryGetValue(words[1], out var partner)) return TermsHelp;
        MemberTerms? terms = null;
        if (words is not [_, _, _, "clear"])
        {
            if (words.Length != 12) return TermsHelp;
            var v = new decimal[9];
            for (int i = 0; i < v.Length; i++)
                if (!Amount(words[i + 3], out v[i]) || (i < 3 ? v[i] > 100 : v[i] != Dollars(v[i])))
                    return TermsHelp;
            terms = new(v[0], v[1], v[2], v[3], v[4], v[5], v[6], v[7], v[8]);
        }
        Partners[words[1]] = partner with { Terms = terms, Closing = null };
        RecordsChecked = false;
        return null;
    }

    private string? TermsIssue()
    {
        if (Year != 2025 || !Partners.Values.Any(p => p.Terms != null)) return null;
        foreach (var (alias, member) in Partners.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            if (member.Terms == null) return $"Enter the terms for {alias} or clear the other terms. " + TermsHelp;
            if (member.Capital == null) return $"Check beginning and ending tax capital for {alias}. Use “partner {alias} capital OPEN CONTRIBUTIONS NET OTHER WITHDRAWALS”.";
        }
        if (Partners.Values.Sum(p => p.Terms!.Profit) != 100 || Partners.Values.Sum(p => p.Terms!.Loss) != 100 ||
            Partners.Values.Sum(p => p.Terms!.Capital) != 100)
            return "Reconcile the agreement. Profit, loss and capital percentages must each total 100% across all members.";
        return null;
    }

    private string? TermsTransferIssue()
    {
        if (TermsIssue() is { } issue) return issue;
        foreach (var (alias, member) in Partners)
        {
            if (member.Terms is not { } t) continue;
            var c = member.Capital!;
            if (Math.Abs(PartnershipResult * (PartnershipResult < 0 ? t.Loss : t.Profit) / 100 - member.Ordinary) > 0.5m ||
                (c.Start <= 0 || c.End <= 0) && t.Capital != 0 || c.Income != member.Ordinary ||
                c.Other != 0 || c.Withdrawals != 0 && member.Closing == null || c.Start != Dollars(c.Start) || c.Contributions != Dollars(c.Contributions))
                return $"Review the agreement, tax capital and ordinary share for {alias}. Separate preparation is needed for unreviewed distributions, other changes, additional income items or special allocations.";
        }
        return null;
    }

    public sealed record MemberEarnings(decimal Net, decimal Gross);

    private const string MemberEarningsHelp = "Use “partner alpha se NET GROSS” for the independently verified box 14 A and C amounts or “partner alpha se clear”. Check the Schedule K line 14a worksheet first. Enter whole dollars for a nonfarm operating partnership. Enter zero or the full ordinary share in A, including a minus sign for a verified net loss. Enter a nonnegative gross share in C. For eligible service recipients A must include the full ordinary share plus box 4a. Review other adjustments separately. Never infer SE status from LLC membership.";

    private string? SetMemberEarnings(string[] w)
    {
        if (Year != 2025 || !Partners.TryGetValue(w[1], out var member)) return MemberEarningsHelp;
        MemberEarnings? next = null;
        if (w is not [_, _, _, "clear"])
        {
            if (w is not [_, _, _, var a, var c] || !Signed(a, out var net) || !Amount(c, out var gross) ||
                Dollars(net) != net || Dollars(gross) != gross || net > gross || !MemberNetMatches(member, net))
                return MemberEarningsHelp;
            next = new(net, gross);
        }
        Partners[w[1]] = member with { SelfEmployment = next };
        RecordsChecked = false;
        return null;
    }

    private string? MemberEarningsIssue()
    {
        if (Year != 2025 || !Partners.Values.Any(p => p.SelfEmployment != null)) return null;
        foreach (var (alias, member) in Partners.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            if (member.SelfEmployment == null) return $"Check box 14 for {alias}. " + MemberEarningsHelp;
            if (!MemberNetMatches(member, member.SelfEmployment.Net) || member.Ordinary == 0) return MemberEarningsHelp;
        }
        if (Amounts.ContainsKey("receipts") && Amounts.ContainsKey("returns") &&
            (Income("cogs") != 0 || Income("other") != 0 ||
            Partners.Values.Sum(p => p.SelfEmployment!.Gross) != Income("receipts") - Income("returns")))
            return "Reconcile box 14 code C across all members with nonfarm gross income. Check returns and allowances. Other income or inventory needs separate preparation.";
        return null;
    }

    public sealed record Section199A(decimal Wages, decimal Ubia);

    private const string StatementHelp = "Use “partner alpha statement ordinary WAGES UBIA” only for a single domestic qualified business with all box 1 income or loss eligible before partner adjustments. Enter each member’s verified whole-dollar share of section 199A W-2 wages and unadjusted basis immediately after acquisition of qualified property, including explicit zeros. Exclude guaranteed payments, SSTBs, PTPs, aggregation, lower tiers, REIT dividends and other items. Use “partner alpha statement clear” to remove.";

    private string? SetStatement(string[] words)
    {
        if (Year != 2025 || !Partners.TryGetValue(words[1], out var member)) return StatementHelp;
        Section199A? next = null;
        if (words is not [_, _, _, "clear"])
        {
            if (words is not [_, _, _, "ordinary", var w, var u] ||
                member.Ordinary == 0 || member.Ordinary != Dollars(member.Ordinary) || !ServiceAllocation(member) ||
                !Amount(w, out var wages) || !Amount(u, out var ubia) || wages != Dollars(wages) || ubia != Dollars(ubia))
                return StatementHelp;
            next = new(wages, ubia);
        }
        Partners[words[1]] = member with { Statement = next };
        RecordsChecked = false;
        return null;
    }

    private string? StatementIssue()
    {
        if (Year != 2025 || !Partners.Values.Any(p => p.Statement != null)) return null;
        foreach (var (alias, p) in Partners.OrderBy(p => p.Key, StringComparer.Ordinal))
            if (p.Statement == null || !ServiceAllocation(p) || p.Ordinary == 0 || p.Ordinary != Dollars(p.Ordinary))
                return $"Review Statement A for {alias}. " + StatementHelp;
        return null;
    }

    private KeyValuePair<string, Allocation>[] OrderedRoster() =>
        Partners.OrderBy(p => p.Key, StringComparer.Ordinal).ToArray();

    private void WriteRoster(StringBuilder output)
    {
        var members = OrderedRoster();
        output.AppendLine("In the private guide, verify the principal activity codes separately for Form 1065 and Form 568. The two agency lists can differ. Keep company and member IDs out of chat.");
        output.AppendLine("Review Form 1065 Schedule B questions 16a and 16b for this partnership in the private guide. Verify any Forms 1099 separately.");
        output.Append("CA-LLC/1 ").Append(string.Join(',', members.Select(p => p.Key)));
        foreach (var (_, member) in members)
            if (member.Terms is { } t) output.Append('|').Append(t.Transfer());
        if (members.All(p => p.Value.SelfEmployment != null))
            output.Append("|se=").Append(string.Join(',', members.Select(p =>
                FormattableString.Invariant($"{p.Value.SelfEmployment!.Net:0}:{p.Value.SelfEmployment.Gross:0}"))));
        if (members.All(p => p.Value.Statement != null))
            output.Append("|qbi=").Append(string.Join(',', members.Select(p =>
                FormattableString.Invariant($"{p.Value.Ordinary:0}:{p.Value.Statement!.Wages:0}:{p.Value.Statement.Ubia:0}"))));
        WriteBookRows(output, members);
        if (States["CA"].Payments568 is { } p)
            output.Append(FormattableString.Invariant($"|ftb={p.Annual:0}:{p.Fee:0}:{p.Extension:0}:{p.Credit:0}"));
        if (Line21 > 0)
            output.Append("|other=").Append(string.Join(',', DeductionLines
                .Where(p => p.Value > 0 && OtherCosts.ContainsKey(p.Key))
                .OrderBy(p => p.Key, StringComparer.Ordinal)
                .Select(p => FormattableString.Invariant($"{p.Key}:{p.Value:0}"))));
        WriteAnnualShares(output, members);
        output.AppendLine();
    }
}
