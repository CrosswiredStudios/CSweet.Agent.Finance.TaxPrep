using System.Security.Cryptography;
using System.Text.Json;

namespace CSweet.Agent.Finance.TaxPrep;

internal sealed partial class ReturnFile
{
    // The ordinary Schedule SE transfer supports only W-2 wages on line 8a.
    // Keep the payroll cap per earner and never infer the owner from a name.
    private (string Field, string Problem)? CoveredWageConflict()
    {
        if (Business || !WholeMemberTax || ConfirmedW2.Count == 0 || Interview?.Jobs != ConfirmedW2.Count)
            return null;
        decimal RequiredJobs(string field) => decimal.Ceiling(Income(field) / Edition.Payroll.WageCap);
        decimal primary = PrimaryProfit > 0 ? RequiredJobs("sswages") : 0;
        decimal spouse = SpouseProfit > 0 ? RequiredJobs("spousewages") : 0;
        if (primary + spouse <= ConfirmedW2.Count) return null;
        var field = primary > ConfirmedW2.Count || spouse == 0 ? "sswages" : "spousewages";
        return (field, $"Check Schedule SE. The covered wages need at least {primary + spouse} W-2s, but you confirmed {ConfirmedW2.Count}. Each W-2 belongs to one person. Check boxes 3 and 7 for each job. Correct “sswages” or “spousewages”, including zero if applicable, or update the job count and add missing statements.");
    }

    private string? SocialReviewKey(string? field)
    {
        if (!Guided || Business || Year != 2025 || !WholeMemberTax || Filing is not ("single" or "joint") ||
            field is not ("sswages" or "spousewages") || PendingW2 != null || PendingMember != null ||
            ConfirmedW2.Count == 0 || Interview!.Jobs != ConfirmedW2.Count || WageMismatch ||
            Interview.Shares != Interests.Count || Interests.Values.Any(k => !k.Confirmed) ||
            Amounts.ContainsKey("sswages") || Amounts.ContainsKey("spousewages")) return null;
        foreach (var job in ConfirmedW2)
        {
            var b = job.Boxes;
            if (!AmountOk(b.SocialWages) || !AmountOk(b.SocialTips) ||
                b.SocialWages + b.SocialTips > Edition.Payroll.WageCap) return null;
        }
        return Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Year, Filing, field, Edition.Fingerprint, PrimaryProfit, SpouseProfit,
            Jobs = ConfirmedW2.Select(job => new { job.Digest, job.Review, job.Boxes })
        })))[..16];
    }

    private string SocialReviewPrompt(string key)
    {
        if (SocialReviewKey(key) is not { } code) return "";
        var rows = ConfirmedW2.Select(job => FormattableString.Invariant(
            $"{job.Boxes.Wages:0.00},{job.Boxes.SocialWages:0.00},{job.Boxes.SocialTips:0.00}"));
        return $"\nCheck each W-2 in order (boxes 1, 3, 7). Use only final W-2s with no other covered pay. " +
            $"Use “se wages {Year} {code} OWNERS” with one letter per job, p for you" +
            (Filing == "joint" ? " or s for your spouse" : "") +
            ". I add boxes 3 and 7 by earner and round once. Use the separate total below if the readings need correction." +
            $"\nSchedule SE jobs · {Filing} {code} {string.Join(" ", rows)}";
    }

    private string? ApproveSocialWages(string command)
    {
        if (command.Split(' ') is not ["se", "wages", var year, var code, var owners] ||
            year != Year.ToString(System.Globalization.CultureInfo.InvariantCulture) ||
            code != SocialReviewKey(Missing().FirstOrDefault().Key) || owners.Length != ConfirmedW2.Count ||
            owners.Any(c => c != 'p' && (c != 's' || Filing != "joint")))
            return "Review the current Schedule SE question. Choose one recipient per confirmed W-2. No change.";

        decimal Total(char owner) => Dollars(ConfirmedW2.Where((_, i) => owners[i] == owner)
            .Sum(job => job.Boxes.SocialWages!.Value + job.Boxes.SocialTips!.Value));

        if (PrimaryProfit > 0) Amounts["sswages"] = Total('p');
        if (SpouseProfit > 0) Amounts["spousewages"] = Total('s');
        InvalidateDependentReview();
        RecordsChecked = false;
        return null;
    }
}
