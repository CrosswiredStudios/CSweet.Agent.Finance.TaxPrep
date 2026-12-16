using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CSweet.Agent.Finance.TaxPrep;

internal sealed partial class ReturnFile
{
    // Only the reviewed California operating LLC projection is enabled. A new
    // edition can reuse the consent flow after its K-1 and state lines agree.
    internal bool CanImportMember => !Business && MemberWorkflow.For(Year) != null;
    internal const string ImportHelp = "For an LLC prepared in this private chat, use “k1 north primary preview alpha” with the company alias, primary or spouse, and member alias. Verify the recipient against the final K-1s before importing. Use “k1 cancel” to discard a preview.";

    public sealed record MemberLink(string Member, string Digest, bool Stale = false, decimal? StatementOrdinary = null, int? CodeC = null);
    public sealed record MemberOffer(string Key, string Member, string Digest, string Code, int? CodeC = null);
    public MemberOffer? PendingMember { get; set; }

    private sealed record MemberProjection(string Member, Allocation Allocation, decimal Addition, string Edition)
    {
        // Bind all reviewed member facts, including basis evidence and Statement A,
        // even when the three federal income figures have not changed.
        internal string Digest => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(this)));
    }

    private MemberProjection? ProjectMember(string alias)
    {
        if (!Business || MemberWorkflow.For(Year) == null || Form != "1065" || !RecordsChecked ||
            Next() != null || PartnershipTransferIssue() != null) return null;
        var roster = OrderedRoster();
        int index = Array.FindIndex(roster, p => p.Key == alias);
        if (index < 0 || roster[index].Value.SelfEmployment == null) return null;
        decimal tax = States["CA"].DeductedAnnualTax ?? 0;
        return new(alias, roster[index].Value, AnnualTaxShares(roster, tax)[index], Edition.Fingerprint);
    }

    private static string DistributionPreview(Allocation allocation)
    {
        if (allocation.Closing is not { } row || row.Cash + row.Deemed == 0) return "";
        string cash = row.Cash == 0 ? "" : $"cash {row.Code.ToUpperInvariant()} {Money(row.Cash)} · ";
        string debt = row.Deemed == 0 ? "" : $"debt reduction D {Money(row.Deemed)} · ";
        string guide = allocation.Ordinary > 0 && allocation.SelfEmployment!.Net == allocation.Ordinary + allocation.Guaranteed
            ? "For a matching year-end distribution, open Match LLC member copies in the household guide. " : "";
        return $"Box 19 · {cash}{debt}total {Money(row.Cash + row.Deemed)}. " +
            "Check the total against this partner’s outside basis before the distribution. Count code D only once. " +
            guide + "Use your own federal and California records. Keep opening basis offline.\n";
    }

    internal static readonly Regex MemberRequest = new(
        @"\Ak1 (?<company>[a-z][a-z-]{0,19}) (?<recipient>primary|spouse) (?<action>preview|import) (?<member>[a-z][a-z-]{0,19})(?: (?<code>[a-p]{16}))?\z",
        RegexOptions.CultureInvariant);

    internal (bool Changed, string Reply) TransferMember(Match command, ReturnFile? source, Guid turn)
    {
        var company = command.Groups["company"].Value;
        var recipient = command.Groups["recipient"].Value;
        var member = command.Groups["member"].Value;
        var key = company + " " + recipient;
        var preview = command.Groups["action"].Value == "preview";
        var code = command.Groups["code"].Value;
        if (!CanImportMember || preview != (code.Length == 0)) return (false, ImportHelp);
        if (Filing == "" || !States.ContainsKey("CA"))
            return (false, "Confirm the personal filing status and California in the same year first.");
        if (recipient == "spouse" && Filing != "joint")
            return (false, "Spouse entries require confirmed joint filing status.");
        if (source?.Year != Year || source.Alias != company || source.ProjectMember(member) is not { } current)
            return (false, "No reviewed match. Verify the same-year LLC and member aliases, box 14, California and the LLC’s official forms eligibility. Recheck the business records before previewing again.");
        var prior = Interests.GetValueOrDefault(key);
        if (prior != null && prior.Link?.Member != member)
            return (false, $"There is already a different entry for {key}. Review it before using “k1 {key} remove”. No amounts changed.");
        if (prior == null && Interests.Count >= MaxInterests)
            return (false, "Check the number of K-1s before adding another recipient.");
        foreach (var (other, row) in Interests)
        {
            if (other == key || !other.StartsWith(company + " ", StringComparison.Ordinal)) continue;
            if (row.Link == null || row.Link.Member == member)
                return (false, "This LLC already has a manual entry or this member was assigned to the other filer. Check both recipients before continuing.");
        }
        var digest = current.Digest;
        int gross = (int)current.Allocation.SelfEmployment!.Gross;
        if (prior?.Link is { Stale: false } link && link.Digest == digest && link.CodeC == gross)
            return (false, $"The same K-1 for {key} is already imported. No amounts changed. Use “interview” to resume.");
        var allocation = current.Allocation;
        var net = allocation.SelfEmployment!.Net;
        if (preview)
        {
            // A one-use review reference, scoped to the current owner's private
            // FileSet. The referenced numbers are re-read under current grants.
            var nonce = new string(turn.ToByteArray().Select(b => (char)('a' + (b & 15))).ToArray());
            PendingMember = new(key, member, digest, nonce, gross);
            var action = $"k1 {key} import {member} {nonce}";
            var note = $"Preview only · {Year} · LLC {company} · member {member} → {recipient}\n" +
                $"Form 1065 K-1 · box 1 {Money(allocation.Ordinary)} · box 2 zero · service payments 4a/4c {Money(allocation.Guaranteed)} · 14A {Money(net)} · 14C {Money(gross)}\n" +
                (allocation.Guaranteed == 0 && allocation.Ordinary > 0 && net == allocation.Ordinary
                    ? "Check boxes 4a, 4b and 4c are blank or zero. Box 14A repeats the ordinary share for self-employment review. Do not add it to box 1.\n"
                    : "") +
                $"California K-1 · line 1(c) annual tax adjustment {Money(current.Addition)} · line 1(d) {Money(allocation.Ordinary + current.Addition)}\n" +
                DistributionPreview(allocation) +
                (allocation.Statement == null ? "Verify QBI separately. " : $"Statement A · ordinary {Money(allocation.Ordinary)} before partner adjustments. ") +
                (prior == null ? "This creates one unconfirmed entry. " : "This replaces the earlier entry and resets its loss and activity review. ") +
                "Import only if authorized, the final federal and California K-1s match this recipient, box 14A needs no adjustment and income is not duplicated. Verify distributions, basis, passive limits and QBI separately. Chat retains this preview.\n" +
                $"Send “{action}” to import or “k1 cancel” to discard.";
            return (true, Guided ? InterviewStep(note, action) : note);
        }
        if (PendingMember != new MemberOffer(key, member, digest, code, gross))
            return (false, $"That review is missing or outdated. Request “k1 {key} preview {member}” again. No amounts changed.");

        PendingMember = null;
        Interests[key] = new Interest {
            Form = "1065", Ordinary = allocation.Ordinary, Guaranteed = allocation.Guaranteed,
            Earnings = net, AnnualTaxShare = current.Addition, Prior = prior?.Prior,
            Link = new(member, digest, StatementOrdinary: allocation.Statement == null ? null : allocation.Ordinary, CodeC: gross)
        };
        ResetMemberReview();
        var reply = $"Imported one unconfirmed K-1 for {key}. Verify treatment, basis, QBI and the final K-1s before confirming.";
        return (true, Guided ? InterviewStep(reply) : reply + "\n" + Status());
    }

    // Business changes and the resulting household hold share one revisioned
    // operating-state write. Never replace personal amounts in the background.
    internal void RecheckMemberLinks(ReturnFile company, bool removed)
    {
        if (!CanImportMember || company.Year != Year || !company.Business || company.Alias == "") return;
        var prefix = company.Alias + " ";
        bool Changed(string member, string digest) => removed || company.ProjectMember(member)?.Digest != digest;
        if (PendingMember is { } offer && offer.Key.StartsWith(prefix, StringComparison.Ordinal) &&
            Changed(offer.Member, offer.Digest)) PendingMember = null;
        bool invalidate = false;
        foreach (var (key, row) in Interests)
        {
            if (!key.StartsWith(prefix, StringComparison.Ordinal) || row.Link is not { Stale: false } link ||
                !Changed(link.Member, link.Digest)) continue;
            row.Link = link with { Stale = true };
            row.Confirmed = row.ServicesReviewed = false;
            invalidate = true;
        }
        if (invalidate) ResetMemberReview();
    }

    private void ResetMemberReview()
    {
        if (PassiveReview != null) ClearComputedLosses();
        if (PrimaryProfit <= 0) Amounts.Remove("sswages");
        if (SpouseProfit <= 0) Amounts.Remove("spousewages");
        if (States.TryGetValue("CA", out var ca)) DropCalculation(ca);
        InvalidateDependentReview();
        RecordsChecked = false;
    }

    private static string ReviewAgain(string key, MemberLink link) =>
        $"The LLC source for {key} needs another review. Verify the business records, then use “k1 {key} preview {link.Member}” or “k1 {key} remove” and enter the final K-1 separately.";
}
