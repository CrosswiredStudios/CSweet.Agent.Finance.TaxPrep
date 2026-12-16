using System.Globalization;
using System.Text;

namespace CSweet.Agent.Finance.TaxPrep;

internal sealed partial class ReturnFile
{
    // The books are independent evidence. Never solve for a missing balance by
    // adjusting capital, debt or income to make the return appear reconciled.
    public sealed record CashBooks(decimal Open, decimal End, decimal Income,
        decimal ShortOpen, decimal ShortEnd, decimal LongOpen, decimal LongEnd);
    public sealed record MemberClosing(string Code, decimal Cash, decimal Deemed, string Classification);
    public CashBooks? Books { get; set; }

    private const string BooksHelp = "Use “balance cash OPEN END NET SHORT_OPEN SHORT_END LONG_OPEN LONG_END” from the books, or “balance clear”. Enter whole dollars for cash, signed book income or loss and third-party recourse notes due in less than one year and in one year or more. Cash must be the only asset. Use only matching book, federal and California amounts with cash contributions. Check Schedule M-3, prior closing balances and filing exceptions separately.";
    private string ClosingHelp => ClosingPrompt("alpha");

    private string ClosingPrompt(string alias) =>
        $"Did {alias} perform services for the partnership? For box 19 cash withdrawals after an income allocation, choose services (F) or no-services (A). A member can perform services even with zero guaranteed pay. Review what the member did separately from the active or passive classification. " +
        $"Use “partner {alias} closing services DEEMED CLASS” after capital and terms. Replace services with no-services when applicable or none for no cash. Verify the separate section 752(b) code D amount from transactions, including zero. For the individual net income analysis enter active or passive after reviewing the LLC rules. Exclude property, securities, service fees, multiple debt shifts and partner-level basis exceptions. Use “partner {alias} closing clear” to remove the review. See {MemberWorkflow.For(Year)?.CashDistributions?.Instructions}";

    private bool ReviewingBooks => Year == 2025 && (FixedRoster || Books != null || Partners.Values.Any(x => x.Closing != null));

    private string? AnswerBalance(string text)
    {
        if (!Business || Form != "1065" || Year != 2025) return "Use a 2025 partnership case for the cash balance worksheet.";
        var w = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (w is [_, "clear"]) Books = null;
        else
        {
            if (w.Length != 9 || w[1] != "cash") return BooksHelp;
            var v = new decimal[7];
            for (int i = 0; i < v.Length; i++)
                if (!(i == 2 ? Signed(w[i + 2], out v[i]) : Amount(w[i + 2], out v[i])) || v[i] != Dollars(v[i])) return BooksHelp;
            Books = new(v[0], v[1], v[2], v[3], v[4], v[5], v[6]);
        }
        RecordsChecked = false;
        return null;
    }

    private string? AnswerClosing(string[] words)
    {
        if (Year != 2025 || !Partners.TryGetValue(words[1], out var member)) return ClosingHelp;
        MemberClosing? next = null;
        if (words is not [_, _, _, "clear"])
        {
            if (words is not [_, _, _, var answer, var raw, "active" or "passive"] ||
                MemberWorkflow.For(Year)?.CashDistributions?.Code(answer) is not { } code ||
                member.Capital is not { } capital || member.Terms is not { } terms ||
                !Amount(raw, out decimal deemed) || deemed != Dollars(deemed) ||
                capital.Withdrawals != Dollars(capital.Withdrawals) ||
                (code == "none") != (capital.Withdrawals == 0)) return ClosingPrompt(words[1]);
            if (code == "a" && member.Guaranteed > 0)
                return "Code A for a member providing no services conflicts with box 4a. Check the service payment and the cash distribution separately.";
            // A change in year-end balances is not proof of a deemed distribution.
            // Require a separately reviewed amount and support only one direction.
            if (deemed != Math.Max(0, terms.RecourseStart - terms.RecourseEnd))
                return "Recheck code D from the transaction history against the member’s recourse debt. Changes that do not reconcile require separate preparation.";
            next = new(code, capital.Withdrawals, deemed, words[5]);
        }
        Partners[words[1]] = member with { Closing = next };
        RecordsChecked = false;
        return null;
    }

    private (string Key, string Prompt)? BooksQuestion()
    {
        if (!ReviewingBooks) return null;
        if (Partners.Count < 2) return ("partner", "Enter every member before reconciling the books.");
        foreach (var (alias, member) in Partners.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            if (member.Capital is not { } c) return ("partner capital", $"Review item L capital for {alias}.");
            if (member.Terms is not { } terms) return ("partner terms", $"Review terms for {alias}. " + TermsHelp);
            if (c.Start < 0 || c.End < 0 || c.Start != Dollars(c.Start) || c.Income != member.Ordinary ||
                c.Income != Dollars(c.Income) || c.Contributions != Dollars(c.Contributions) || c.Other != 0 ||
                member.Ordinary == 0 || Math.Sign(member.Ordinary) != Math.Sign(PartnershipResult) || !ServiceAllocation(member) || c.Withdrawals != Dollars(c.Withdrawals))
                return ("partner capital", $"Recheck {alias}. Use whole-dollar ordinary allocations matching the sign of the result, nonnegative capital, cash movements only and no other changes. Keep guaranteed payments outside capital.");
            if (terms.NonrecourseStart + terms.NonrecourseEnd + terms.QualifiedStart + terms.QualifiedEnd != 0)
                return ("partner terms", "The cash balance worksheet covers only third-party recourse notes. Review other debt separately.");
            if (member.Guaranteed > 0 && member.Closing?.Code == "a")
                return ("partner closing", $"Review {alias}. Code A for a member providing no services conflicts with box 4a. Review distribution codes separately.");
            if (member.Closing is not { } row || row.Cash != c.Withdrawals ||
                row.Deemed != Math.Max(0, terms.RecourseStart - terms.RecourseEnd))
                return ("partner closing", $"Review {alias} · recorded cash withdrawals {Money(c.Withdrawals)}. " + ClosingPrompt(alias));
        }
        if (Books is not { } b) return ("balance", BooksHelp);
        foreach (var (alias, member) in Partners.OrderBy(p => p.Key, StringComparer.Ordinal))
            if (member.Statement is { Ubia: > 0 })
                return ("partner statement", $"Review {alias}. Statement A reports qualified property but the balance sheet lists cash as the only asset. Check both records. Use separate preparation if qualified property is held.");
        decimal start = Partners.Values.Sum(p => p.Capital!.Start);
        decimal end = Partners.Values.Sum(p => p.Capital!.End);
        if (b.Income != PartnershipResult || b.Income != Partners.Values.Sum(p => p.Ordinary))
            return ("balance", "Book income must match Form 1065 line 23 and total ordinary allocations. Review book-tax differences separately.");
        if (b.ShortOpen + b.LongOpen != Partners.Values.Sum(p => p.Terms!.RecourseStart) ||
            b.ShortEnd + b.LongEnd != Partners.Values.Sum(p => p.Terms!.RecourseEnd))
            return ("balance", "Reconcile both debt balances against the recourse totals in every member’s terms.");
        if (start + b.ShortOpen + b.LongOpen != b.Open || end + b.ShortEnd + b.LongEnd != b.End)
            return ("balance", "Schedule L is out of balance. Compare opening and closing cash to capital plus notes at each date. Do not change the books to force a match.");
        return null;
    }

    private string? BooksTransferIssue()
    {
        if (BooksQuestion() is { } question) return question.Prompt;
        if (!ReviewingBooks && Partners.Values.Any(p => p.Capital?.Withdrawals > 0 || p.Terms is { } t &&
            (t.RecourseStart > t.RecourseEnd || t.NonrecourseStart > t.NonrecourseEnd || t.QualifiedStart > t.QualifiedEnd)))
            return "Review K-1 box 19 before transfer. For eligible cash-only books use “balance cash” and the member closing worksheet. Otherwise prepare distributions and liability changes separately.";
        return null;
    }

    private void WriteBookRows(StringBuilder output, KeyValuePair<string, Allocation>[] members)
    {
        if (Books is not { } b) return;
        output.Append("|close=").Append(string.Join(',', members.Select(p =>
        {
            var c = p.Value.Closing!;
            return FormattableString.Invariant($"{c.Code}:{c.Cash:0}:{c.Deemed:0}:{c.Classification}");
        })));
        output.Append("|books=").Append(string.Join(':',
            new[] { b.Open, b.End, b.Income, b.ShortOpen, b.ShortEnd, b.LongOpen, b.LongEnd }
                .Select(n => n.ToString("0", CultureInfo.InvariantCulture))));
    }

    private void BooksDraft(StringBuilder output)
    {
        if (!ReviewingBooks || BooksQuestion() != null || Books is not { } b) return;
        var roster = Partners.Values;
        decimal cash = roster.Sum(x => x.Closing!.Cash), deemed = roster.Sum(x => x.Closing!.Deemed);
        output.AppendLine($"Schedule L · cash {Money(b.Open)} to {Money(b.End)} · recourse notes {Money(b.ShortOpen + b.LongOpen)} to {Money(b.ShortEnd + b.LongEnd)}.");
        decimal services = Income("guaranteed");
        output.AppendLine($"M-1 · book income {Money(b.Income)} · return income {Money(b.Income + services)}. M-2 · opening capital {Money(roster.Sum(x => x.Capital!.Start))} · cash contributions {Money(roster.Sum(x => x.Capital!.Contributions))} · cash distributions {Money(cash)} · closing capital {Money(roster.Sum(x => x.Capital!.End))}.");
        if (services > 0)
            output.AppendLine($"Review the M-1 line 3 add-back of {Money(services)}. Federal M-2 uses return income and removes the payments on line 7. California M-2 starts with book income on line 3.");
        output.AppendLine($"Schedule K line 19a {Money(cash + deemed)} includes code D {Money(deemed)}. Check outside basis and any gain separately. Code D is excluded from the cash withdrawal on M-2.");
        foreach (var (alias, p) in Partners.OrderBy(x => x.Key, StringComparer.Ordinal))
            output.AppendLine($"- {alias} · {p.Closing!.Classification} · cash {p.Closing.Code.ToUpperInvariant()} {Money(p.Closing.Cash)} · D {Money(p.Closing.Deemed)}.");
    }
}
