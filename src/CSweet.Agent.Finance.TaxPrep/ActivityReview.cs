using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using CSweet.Agent.SDK;

namespace CSweet.Agent.Finance.TaxPrep;

public sealed partial class TaxPreparer
{
    private static string PersonalLink(AgentRuntimeContext c, int year) =>
        $"[Personal bank accounts](/businesses/{c.BusinessId}/personal-bank) · Choose {year}, connect SimpleFIN or import one annual CSV, select your accounts and grant me read-only access. Then send “review bank”. Keep setup tokens out of chat.";

    private static async Task<string> ReviewActivityAsync(int year, Guid? personalTurn, int number, AgentRuntimeContext c, CancellationToken ct,
        Guid? expected = null, string? reference = null)
    {
        bool personal = personalTurn.HasValue;
        const string invalid = "Incomplete snapshot. Bank totals withheld. Refresh the account selection and retry.";
        Page? first = null;
        var rows = new List<Entry>();
        var seen = new Dictionary<string, Entry>();
        Dictionary<string, string> accounts = [];
        int offset = 0;
        while (true)
        {
            var args = new Dictionary<string, object> { { "offset", offset } };
            if (personal)
            {
                args["personalTurnId"] = personalTurn!.Value;
                args["year"] = year;
            }
            else args["bankActivity"] = true;
            if ((first?.Revision ?? expected) is Guid pinned) args["revision"] = pinned;
            var page = await c.Platform.InvokeAsync<object, Page>(PlatformCapabilities.FinanceProfileRead, args, ct);
            if (page?.Accounts is not { Length: > 0 and <= 250 } || page.Revision == Guid.Empty)
                return first != null ? invalid : personal ? PersonalLink(c, year) : "No consistent snapshot available. " + Grant;
            if (expected != null && page.Revision != expected) return invalid;
            if (page.Entries is not { Length: <= 100 } || page.Since >= page.SyncedAt || string.IsNullOrEmpty(page.Status) ||
                page.Status.StartsWith("Revoked") || page.Accounts.Any(a => a == null || string.IsNullOrEmpty(a.Key) ||
                    a.Currency == null || !Regex.IsMatch(a.Currency, "^[A-Z]{3}$")) ||
                page.Accounts.DistinctBy(a => a.Key).Count() != page.Accounts.Length) return invalid;
            if (first == null)
            {
                first = page;
                accounts = page.Accounts.ToDictionary(a => a.Key, a => a.Currency);
            }
            else if (first.Revision != page.Revision || first.Status != page.Status || first.Since != page.Since ||
                first.SyncedAt != page.SyncedAt || page.Accounts.Length != accounts.Count ||
                page.Accounts.Any(a => accounts.GetValueOrDefault(a.Key) != a.Currency)) return invalid;
            foreach (var row in page.Entries)
            {
                if (row == null || string.IsNullOrEmpty(row.Account) || !accounts.ContainsKey(row.Account) ||
                    row.Posted < page.Since || row.Posted >= page.SyncedAt || Math.Abs(row.Amount) > 10000000000000000m) return invalid;
                if (!string.IsNullOrEmpty(row.Reference))
                {
                    if (!seen.TryAdd(row.Reference, row))
                    {
                        if (seen[row.Reference] != row) return invalid;
                        continue;
                    }
                }
                else if (personal || page.NextOffset != null || offset > 0) return invalid;
                rows.Add(row);
            }
            offset += page.Entries.Length;
            if (offset > 50000) return invalid;
            if (page.NextOffset == null) break;
            if (page.Entries.Length == 0 || offset == 50000 || page.NextOffset != offset) return invalid;
        }
        var jan = new DateTimeOffset(year, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var start = first.Since > jan ? first.Since : jan;
        var end = first.SyncedAt < jan.AddYears(1) ? first.SyncedAt : jan.AddYears(1);
        if (start >= end) return $"No bank coverage for {year}. Supply the annual ledger.";
        var data = rows.Where(e => e.Posted >= start && e.Posted < end).OrderBy(x => x.Posted).ThenBy(x => x.Reference, StringComparer.Ordinal).ToArray();
        if (reference != null)
        {
            if (data.Where(e => e.Reference == reference).ToArray() is not [var item])
                return "Posting unavailable for this year and grant. Recheck your selection in Finance.";
            var reason = item.Amount < 0 ? Candidate(item.Description ?? "", personal) : null;
            return FormattableString.Invariant($"{item.Posted:u} · {item.Amount:N2} {accounts[item.Account]}. ") +
                (reason ?? "No clear deduction signal. Check the purpose and any related payments.") +
                " Verify receipts, reimbursements and eligibility. No amounts were applied to the return.";
        }
        string period = start == jan && end == jan.AddYears(1) ? "annual window, verify completeness" : "partial evidence";
        var text = new StringBuilder($"{(personal ? "Personal activity" : "SimpleFIN")} · {period} · {start:u} to {end:u} (end excluded) · {first.Status}\n");
        foreach (var currency in accounts.Values.Distinct())
        {
            var part = data.Where(e => accounts[e.Account] == currency).ToArray();
            var incoming = part.Where(e => e.Amount > 0).Sum(e => e.Amount);
            var outgoing = -part.Where(e => e.Amount < 0).Sum(e => e.Amount);
            text.AppendLine(FormattableString.Invariant($"{currency} · {part.Length} posted · In {incoming:N2} · Out {outgoing:N2} · Net {incoming - outgoing:N2}"));
        }
        if (number == 0) return text + "Reconcile to the full-year ledger, excluding transfers, financing and personal items. No postings were applied as tax figures.";
        var months = Enumerable.Range(1, 12).Where(m => !data.Any(e => e.Posted.UtcDateTime.Month == m)).ToArray();
        if (months.Length > 0) text.AppendLine("Months with no posted activity · " + string.Join(", ", months) + ". Check missing statements and unfinished months.");
        text.AppendLine("Reconcile each selected account to its statements. No amounts were applied to the return. Merchant names alone do not establish eligibility.");
        var expenses = data.Where(e => e.Amount < 0).Select(e => (Row: e, Reason: Candidate(e.Description ?? "", personal))).ToArray();
        var candidates = expenses.Where(x => x.Reason != null).ToArray();
        const int size = 20;
        text.AppendLine($"{candidates.Length} possible deductions to check out of {expenses.Length} debits. Also review unmatched charges, refunds and reimbursements.");
        foreach (var (row, reason) in candidates.Skip((number - 1) * size).Take(size))
        {
            string label = Regex.Replace(row.Description ?? "", @"[^\p{L}\p{N} ]", " ");
            label = Regex.Replace(label, @"\d(?:\s*\d){3,}", "…");
            label = label[..Math.Min(40, label.Length)];
            text.AppendLine(FormattableString.Invariant($"- {row.Posted.UtcDateTime:yyyy-MM-dd} · {-row.Amount:N2} {accounts[row.Account]} · {label} · {reason}"));
        }
        if (candidates.Length > number * size) text.AppendLine($"More items · “review bank {number + 1}”.");
        text.AppendLine(personal ?
            "Check [Schedule A](https://www.irs.gov/instructions/i1040sca), [rental guidance](https://www.irs.gov/publications/p527) and [Schedule C](https://www.irs.gov/instructions/i1040sc) for the applicable year." :
            "Check [business evidence](https://www.irs.gov/businesses/small-businesses-self-employed/what-kind-of-records-should-i-keep) and the applicable year’s instructions.");
        return text.ToString();
    }

    // Local triage only. No raw transaction is added to an inference payload or return field.
    private static string? Candidate(string description, bool personal)
    {
        var s = description.ToLowerInvariant();
        bool Has(params string[] words) => words.Any(w => s.Contains(w, StringComparison.Ordinal));
        if (Has("transfer", "credit card payment", "card autopay", "cash withdrawal", "loan payment", "atm withdrawal", "principal", "refund", "reimbursement")) return null;
        if (Has("property tax", "real estate tax", "county tax")) return "Property tax · obtain the bill and separate personal, rental and business use.";
        if (Has("mortgage", "home loan")) return "Mortgage · verify qualifying interest on Form 1098. Exclude principal and escrow deposits.";
        if (personal)
        {
            if (Has("clinic", "hospital", "pharmacy", "dental", "dentist", "optomet", "medical", "physician", "orthodont"))
                return "Medical · verify eligibility, receipts, reimbursements and the applicable threshold.";
            if (Has("donation", "charity", "food bank", "red cross", "foundation", "church", "nonprofit"))
                return "Charity · verify qualified recipient, acknowledgment and any benefits received.";
            if (Has("tuition", "university", "college")) return "Education · check eligible costs, aid and Form 1098-T for possible credits.";
            if (Has("student loan")) return "Student loan · verify actual interest against Form 1098-E.";
            if (Has("property management", "plumbing", "hvac", "roofing", "landscaping"))
                return "Rental · which property? Verify rental use and separate repairs from improvements.";
        }
        if (Has("office supply", "office supplies", "software", "hosting", "cloud services", "accounting", "bookkeeping", "business insurance", "professional fees", "advertising", "office depot", "staples", "printer"))
            return "Business · verify purpose, receipt and business percentage. Separate equipment from supplies.";
        if (!personal && Has("hotel", "airline", "parking", "taxi", "uber", "lyft", "restaurant", "fuel", "rental car"))
            return "Travel or meals · document purpose, attendees, mileage method and applicable limits.";
        if (!personal && Has("rent", "maintenance", "insurance", "repair", "utilities", "electric", "internet", "telephone", "legal fees", "contractor", "merchant fee", "service fee", "postage"))
            return "Operating cost · check invoice, business use and capitalization.";
        return null;
    }
}
