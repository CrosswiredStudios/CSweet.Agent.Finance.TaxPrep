using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace CSweet.Agent.Finance.TaxPrep;

internal sealed partial class ReturnFile
{
    public sealed record SplitOffer(string Input, string Digest, string Code);
    public SplitOffer? PendingSplit { get; set; }
    public bool FixedRoster { get; set; }

    private bool CanSplit => Business && Form == "1065" && Interview?.Members >= 2 &&
        MemberWorkflow.For(Year)?.Agreement == "fixed-cash-full-se";

    private const string SplitHelp = "For a cash-only partnership use “allocation preview fullse qualified alpha:60:0:6000:1200:3600:600:480 beta:40:0:4000:800:2400:400:320”. " +
        "Each row gives alias, fixed agreement percent, guaranteed services, opening tax capital, cash in, cash out and the member’s opening and ending recourse debt. " +
        "Use only for identical full-year profit, loss, gross and capital percentages with no special allocations. " +
        "Verify full ordinary shares and service pay belong in 14A for every member and ordinary shares alone qualify for Statement A, with zero wages and qualified property. Otherwise enter members individually.";

    private sealed record CashMember(string Alias, decimal Percent, decimal Services, decimal Opening,
        decimal Contributions, decimal Cash, decimal DebtStart, decimal DebtEnd);

    private string? BuildSplit(string input, out Dictionary<string, Allocation> members)
    {
        members = [];
        if (!CanSplit || Partners.Count != 0)
            return "Start in a partnership interview with a member count and no recorded members. Existing allocations are protected.";
        if (Fields().Any(x => !Amounts.ContainsKey(x.Field)) ||
            Amounts.Any(p => p.Value != Dollars(p.Value) || p.Key is not ("receipts" or "returns" or "expenses" or "guaranteed") && p.Value != 0) ||
            Income("receipts") <= Income("returns") || DeductionLines.Values.Sum() + Income("guaranteed") != Income("expenses") ||
            DeductionLines.Values.Any(x => x != Dollars(x)) || DeductionLines.GetValueOrDefault("9") != 0 ||
            DeductionLines.GetValueOrDefault("20") != 0 || PartnershipResult == 0)
            return "Enter whole-dollar books and itemize expenses first. Check net receipts, guaranteed payments and ordinary income. Use individual entries for wages, inventory, depreciation or other income.";
        var parts = input.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts is not ["allocation", "preview", "fullse", "qualified", ..] || parts.Length != Interview!.Members + 4)
            return $"Include all {Interview!.Members} members. " + SplitHelp;
        var rows = new SortedDictionary<string, CashMember>(StringComparer.Ordinal);
        foreach (var part in parts.Skip(4))
        {
            var fields = part.Split(':');
            if (fields.Length != 8 || !ValidAlias(fields[0]) || rows.ContainsKey(fields[0])) return SplitHelp;
            var v = new decimal[7];
            for (int i = 0; i < v.Length; i++)
                if (!Amount(fields[i + 1], out v[i]) || (i == 0 ? v[i] is <= 0 or >= 100 : v[i] != Dollars(v[i])))
                    return SplitHelp;
            rows.Add(fields[0], new(fields[0], v[0], v[1], v[2], v[3], v[4], v[5], v[6]));
        }
        var rates = rows.Values.Select(r => r.Percent).ToArray();
        if (rates.Sum() != 100) return "The agreement percentages must total 100%.";
        if (rows.Values.Sum(r => r.Services) != Income("guaranteed"))
            return "The service payments must match Form 1065 line 10. They are already included in expenses.";
        var ordinary = AgreementSplit.Dollars(PartnershipResult, rates);
        var gross = AgreementSplit.Dollars(Income("receipts") - Income("returns"), rates);
        foreach (var (i, row) in rows.Values.Index())
        {
            var capital = new MemberCapital(row.Opening, row.Contributions, ordinary[i], 0, row.Cash);
            var member = new Allocation(ordinary[i], row.Services)
            {
                Services = row.Services,
                Capital = capital,
                Terms = new(row.Percent, row.Percent, row.Percent, 0, 0, 0, 0, row.DebtStart, row.DebtEnd),
                Statement = new(0, 0),
                SelfEmployment = new(ordinary[i] + row.Services, gross[i])
            };
            if (ordinary[i] == 0 || Math.Abs(ordinary[i] - PartnershipResult * row.Percent / 100) > 0.5m ||
                !ServiceAllocation(member) || member.SelfEmployment.Net > gross[i] ||
                capital.Start <= 0 || capital.End <= 0 || capital.End > 99999999 ||
                Math.Abs(member.SelfEmployment.Net) > 99999999 || gross[i] > 99999999)
                return $"Check the allocation for {row.Alias}. Review rounding, capital, earnings and service payments individually.";
            members.Add(row.Alias, member);
        }
        return null;
    }

    private string SplitDigest(Dictionary<string, Allocation> members) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Year, Alias, Edition.Fingerprint, MemberWorkflow.For(Year)!.Agreement, members,
            amounts = Amounts.OrderBy(p => p.Key, StringComparer.Ordinal),
            deductions = DeductionLines.OrderBy(p => p.Key, StringComparer.Ordinal)
        })));

    private const string ChangedSplit = "The allocation preview is no longer current. Check the books and members and preview again, or use “allocation cancel”.";

    internal string? ReviewSplit(string text, Guid turn)
    {
        if (text == "allocation cancel")
        {
            PendingSplit = null;
            return null;
        }
        if (text.StartsWith("allocation confirm ", StringComparison.Ordinal))
        {
            if (PendingSplit is not { } offer || text != $"allocation confirm {offer.Code}" ||
                BuildSplit(offer.Input, out var approved) != null || offer.Digest != SplitDigest(approved))
                return ChangedSplit;
            Partners = approved;
            PendingSplit = null;
            FixedRoster = true;
            RecordsChecked = false;
            return null;
        }
        if (text == "allocation") return SplitHelp;
        if (BuildSplit(text, out var members) is { } issue)
            return PendingSplit == null ? issue : issue + " No replacement made. Use “allocation cancel” to discard the earlier preview.";
        var code = new string(turn.ToByteArray().Select(b => (char)('a' + (b & 15))).ToArray());
        PendingSplit = new(text, SplitDigest(members), code);
        return null;
    }

    private (string Key, string Prompt) SplitQuestion(SplitOffer offer)
    {
        if (BuildSplit(offer.Input, out var members) != null || offer.Digest != SplitDigest(members))
            return ("allocation cancel", ChangedSplit);
        var prompt = new StringBuilder()
            .AppendLine($"Fixed agreement preview · {members.Count} members · Form 1065 line 23 {Money(PartnershipResult)}")
            .AppendLine($"Line 10 services {Money(Income("guaranteed"))} already deducted. Check every member’s share and full nonfarm self-employment treatment. Statement A uses only box 1, with zero wages and qualified property.");
        foreach (var (alias, row) in members)
        {
            var t = row.Terms!;
            var c = row.Capital!;
            prompt.AppendLine(FormattableString.Invariant($"- {alias} · {t.Profit:0.##}% · box 1 {Money(row.Ordinary)} · services 4a/4c {Money(row.Guaranteed)} · 14A {Money(row.SelfEmployment!.Net)} · 14C {Money(row.SelfEmployment.Gross)}"))
                .AppendLine($"  Capital {Money(c.Start)} plus contributions {Money(c.Contributions)} plus box 1 less cash {Money(c.Withdrawals)} = {Money(c.End)} · recourse debt {Money(t.RecourseStart)} to {Money(t.RecourseEnd)}");
        }
        var action = $"allocation confirm {offer.Code}";
        return (action, prompt.Append($"After checking the agreement and books, use “{action}” or “allocation cancel”.").ToString());
    }
}
