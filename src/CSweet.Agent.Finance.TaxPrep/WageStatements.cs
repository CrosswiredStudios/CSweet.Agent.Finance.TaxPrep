using System.Text;
using CSweet.Agent.SDK;

namespace CSweet.Agent.Finance.TaxPrep;

internal sealed partial class ReturnFile
{
    internal sealed record StateWages(string Code, decimal? Wages, decimal? Withheld);
    internal sealed record WageBoxes(string Form, int? TaxYear, decimal? Wages, decimal? Withheld, StateWages[] States, bool Unclear,
        decimal? SocialWages = null, decimal? SocialTips = null);
    public WageProposal? PendingW2 { get; set; }
    public List<WageProposal> ConfirmedW2 { get; set; } = [];

    private static readonly AgentAttachmentRequest W2Request = new(
        "Redact names, addresses, SSNs, EINs, barcodes and account numbers first. The original stays in chat history and the configured vision provider receives the entire upload. " +
        "To authorize extraction, attach one clear redacted W-2 image or supported PDF with the message “read w2”. " +
        "Combined “wages” and “paid” alone will not supply the individual statements needed for forms.",
        ["image/jpeg", "image/png", "image/webp", "application/pdf"]);

    private static bool AmountOk(decimal? value) => value is >= 0 and <= 99999999.99m && decimal.Round(value.Value, 2) == value;

    private bool Valid(WageBoxes boxes) =>
        boxes.Form == "W-2" && boxes.TaxYear == Year && !boxes.Unclear &&
        AmountOk(boxes.Wages) && AmountOk(boxes.Withheld) &&
        (boxes.SocialWages == null || AmountOk(boxes.SocialWages)) &&
        (boxes.SocialTips == null || AmountOk(boxes.SocialTips)) &&
        boxes.States is { Length: <= 12 } && boxes.States.All(s => s != null && s.Code is { Length: 2 } && s.Code != "US" &&
            Library.Authorities.ContainsKey(s.Code) && (s.Wages == null || AmountOk(s.Wages)) &&
            (s.Withheld == null || AmountOk(s.Withheld)));

    private static string Describe(WageBoxes boxes, bool includeSocial = true)
    {
        var text = new StringBuilder($"{boxes.TaxYear} W-2 · box 1 {Money(boxes.Wages!.Value)} · box 2 {Money(boxes.Withheld!.Value)}");
        if (includeSocial && (boxes.SocialWages != null || boxes.SocialTips != null))
            text.Append($"\nSocial Security · box 3 {(boxes.SocialWages is decimal wage ? Money(wage) : "verify")} · box 7 {(boxes.SocialTips is decimal tips ? Money(tips) : "verify")}");
        foreach (var s in boxes.States)
            text.Append($"\n{s.Code} · box 16 {(s.Wages is decimal w ? Money(w) : "verify")} · box 17 {(s.Withheld is decimal h ? Money(h) : "verify")}");
        return text.ToString();
    }

    private const int MaxWageStatements = 16;
    internal static string W2Help => W2Request.Prompt;

    internal async Task<(bool Changed, string Reply)> WageIntake(string command, CommunicationMessageReceivedEvent turn, AgentRuntimeContext context, CancellationToken ct)
    {
        if (Business) return (false, "Open a personal case first. Employee forms do not belong in company workpapers.");
        if (turn.Attachments.Count > 0 && command != "read w2") return (false, W2Help);
        if (command.StartsWith("w2 ", StringComparison.Ordinal)) return EnterWage(command, turn.TurnId);
        if (command == "review w2s")
        {
            var report = new StringBuilder();
            if (ConfirmedW2.Count == 0) report.AppendLine("No confirmed W-2s for this case.");
            WageDraft(report, includeSocial: true);
            if (PendingW2 != null)
            {
                if (Guided) return (false, InterviewStep(report.AppendLine("Excluded unconfirmed proposal.").ToString()));
                report.AppendLine("Excluded unconfirmed proposal. " + ProposalText);
            }
            else if (HasReturnEdition)
            {
                report.AppendLine(EntryHelp);
                if (Guided && ConfirmedW2.Count > 0) return (false, InterviewStep(report.ToString(), "w2 replace"));
            }
            return (false, report.ToString());
        }
        if (command == "clear w2s" && ConfirmedW2.Count > 0 && PendingW2 == null)
        {
            foreach (var code in WageCodes)
                if (States.TryGetValue(code, out var sheet)) sheet.InvalidateWageReview();
            ConfirmedW2.Clear();
            InvalidateWageDependents();
            WorkPaySource = null;
            if (Payments != null) PaymentReviewPending = true;
            Amounts.Remove("wages");
            Amounts.Remove("paid");
            StatesConfirmed = false;
            RecordsChecked = false;
            return (true, "Cleared confirmed forms, wages and paid from the case. Recheck state worksheets and enter fresh totals. Chat history remains.");
        }
        if (command == "discard w2" && PendingW2 != null)
        {
            PendingW2 = null;
            return (true, "Discarded the proposed numbers. The original message remains in conversation history.");
        }
        if (PendingW2 is { } proposed)
        {
            if (command != WageApproval) return (false, Guided ? InterviewStep() : ProposalText);
            int index = proposed.Replace is int n ? n-1 : ConfirmedW2.Count;
            if (!Valid(proposed.Boxes) || index < 0 || index >= MaxWageStatements ||
                proposed.Replace != null && (index >= ConfirmedW2.Count || proposed.Review == null ||
                    ConfirmedW2[index].Digest != proposed.Digest) ||
                ConfirmedW2.Where((_, i) => i != index).Any(f => f.Digest == proposed.Digest))
                return (false, "Discard the unverified form and enter reviewed totals manually.");
            var retained = ConfirmedW2.Where((_, i) => i != index);
            decimal wages = retained.Sum(f => f.Boxes.Wages!.Value) + proposed.Boxes.Wages!.Value;
            decimal paid = retained.Sum(f => f.Boxes.Withheld!.Value) + proposed.Boxes.Withheld!.Value;
            if (!AmountOk(wages) || !AmountOk(paid)) return (false, "Combined amount exceeds the supported range. Discard this proposal and review manually.");
            if (proposed.Replace != null)
            {
                foreach (var old in ConfirmedW2[index].Boxes.States)
                    if (States.TryGetValue(old.Code, out var sheet)) sheet.InvalidateWageReview();
                ConfirmedW2[index] = proposed with { Replace = null };
                StatesConfirmed = false;
            }
            else ConfirmedW2.Add(proposed);
            WorkPaySource = null;
            if (Payments != null) PaymentReviewPending = true;
            PendingW2 = null;
            InvalidateWageDependents();
            Amounts["wages"] = wages;
            Amounts["paid"] = paid;
            foreach (var code in proposed.Boxes.States.Select(row => row.Code).Distinct())
            {
                if (States.TryAdd(code, new())) StatesConfirmed = false;
                var sheet = States[code];
                sheet.InvalidateWageReview();
                if (sheet.Scope == "exempt") sheet.Scope = "review";
            }
            RecordsChecked = false;
            return (true, $"Confirmed {ConfirmedW2.Count} W-2 form(s). Wages {Money(wages)} and withholding {Money(paid)}. Verify total payments, other boxes and state sourcing separately." + (Guided ? "" : "\n" + Status()));
        }
        if (command != "read w2" || !W2Request.Accepts(turn)) return (false, HasReturnEdition ? W2Help + " " + EntryHelp : W2Help);
        if (ConfirmedW2.Count >= MaxWageStatements) return (false, "Use reviewed combined totals for additional forms.");
        string digest = turn.Attachments[0].Sha256.ToUpperInvariant();
        if (ConfirmedW2.Any(f => f.Digest == digest)) return (false, "Already confirmed this upload. No amounts changed.");
        string manual = "I could not verify one clear W-2 for this year. Check the year, image and vision settings. No amounts changed. " +
            (HasReturnEdition ? EntryHelp : W2Help);
        if (Guided && HasReturnEdition) manual = InterviewStep(manual, "upload");
        WageBoxes? boxes;
        try
        {
            boxes = await W2Request.ExtractAsync<WageBoxes>(context, turn,
                "Transcribe one distinct US W-2. Read printed form (W-2), taxYear, wages (box 1), withheld (box 2) and states " +
                "(one row per populated box 15 with two-letter code only, wages from 16 and withheld from 17). Use JSON numbers in dollars, null for absent amounts, [] for no states. " +
                "Also copy socialWages from box 3 and socialTips from box 7. For these two optional fields use 0 for a visible empty box, " +
                "null if missing, cropped or uncertain. Never infer either from box 1 or other numbers. " +
                "Set unclear to false when this is one legible W-2 and you can read the printed year, boxes 1 and 2 and any populated state rows. " +
                "Ignore redacted identifiers and unrelated boxes. Set unclear to true if the year, boxes 1 or 2 or a populated state row is uncertain, " +
                "the document is a correction or another type, or there are multiple distinct forms. Never guess. Omit all identifiers and prose.",
                AgentModelJson.SchemaFor<WageBoxes>(), Valid, ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is PlatformCapabilityException or InvalidOperationException or TimeoutException)
        {
            return (false, manual);
        }
        if (boxes == null) return (false, manual);
        PendingW2 = new(digest, boxes);
        RecordsChecked = false;
        return (true, ProposalText);
    }

    private bool WageMismatch => ConfirmedW2.Count > 0 &&
        (Amounts.GetValueOrDefault("wages") != ConfirmedW2.Sum(f => f.Boxes.Wages!.Value) ||
         Amounts.GetValueOrDefault("paid") < ConfirmedW2.Sum(f => f.Boxes.Withheld!.Value));

    private void WageDraft(StringBuilder output, bool includeSocial = false)
    {
        if (ConfirmedW2.Count == 0) return;
        output.AppendLine("### Confirmed wage statements");
        foreach (var (i, form) in ConfirmedW2.Index())
            output.AppendLine($"W-2 {i+1} · " + (form.Review == null ? "" : "Reviewed entry · ") + Describe(form.Boxes, includeSocial));
        output.AppendLine($"Federal totals · box 1 {Money(ConfirmedW2.Sum(f => f.Boxes.Wages!.Value))} · box 2 {Money(ConfirmedW2.Sum(f => f.Boxes.Withheld!.Value))}");
        foreach (var code in WageCodes)
        {
            var rows = WageRows(code);
            output.AppendLine($"{code} · {rows.Length} row(s) · box 16 {WageTotal(rows.Select(s => s.Wages))} · box 17 {WageTotal(rows.Select(s => s.Withheld))}");
            if (!States.TryGetValue(code, out var sheet)) output.AppendLine(RestoreWageStates());
            else if (sheet.Scope == "exempt") output.AppendLine($"Review {code} withholding even if no filing is expected.");
            else if (sheet.WageLiabilityPending) output.AppendLine($"Recheck {code} liability and payments using “questions”.");
            else if (PaymentCheck(code, sheet) is { } check) output.AppendLine(check);
            else if (!sheet.Lines.ContainsKey("paid")) output.AppendLine($"Verify total payments with “state {code} paid AMOUNT”.");
            else if (sheet.WageDifferenceChecked) output.AppendLine($"{code} · payment difference manually reviewed.");
        }
        output.AppendLine("Reconcile boxes 1 and 2 with the combined wages and payments above. Verify all other boxes, including benefits, local taxes and retirement plans. State wages and withholding are evidence only. Do not double count.");
        if (WageMismatch) output.AppendLine("Manual totals conflict with confirmed forms. Reconcile wages and paid or use “clear w2s” to remove the forms and both totals.");
    }

    private IEnumerable<string> WageCodes => ConfirmedW2.SelectMany(f => f.Boxes.States)
        .Select(s => s.Code).Distinct().Order(StringComparer.Ordinal);

    private StateWages[] WageRows(string code) => ConfirmedW2.SelectMany(f => f.Boxes.States)
        .Where(s => s.Code == code).ToArray();

    private static string WageTotal(IEnumerable<decimal?> values)
    {
        var amounts = values.ToArray();
        var missing = amounts.Count(x => !x.HasValue);
        var known = Money(amounts.Sum(x => x ?? 0));
        return missing == 0 ? known : $"{known} known ({missing} missing, verify)";
    }

    private string RestoreWageStates() => "Keep all confirmed W-2 jurisdictions. Use “states " +
        string.Join(" ", States.Keys.Union(WageCodes).Order(StringComparer.Ordinal)) +
        "” including any other states. Review each filing obligation separately.";

    private string? PaymentCheck(string code, StateSheet sheet)
    {
        if (sheet.WageReviewPending && sheet.Payments540 != null)
            return "Recheck California payments after the wage change. " + CaliforniaPaymentHelp;
        if (sheet.WageReviewPending) return $"Recheck {code} payments after the wage change. Re-enter “state {code} paid AMOUNT” after review.";
        if (sheet.WageDifferenceChecked) return null;
        var rows = WageRows(code);
        if (rows.Any(r => r.Withheld == null) || sheet.Lines.TryGetValue("paid", out var paid) && paid < rows.Sum(r => r.Withheld ?? 0))
            return $"Reconcile {code} box 17 ({WageTotal(rows.Select(r => r.Withheld))}) with total payments. " +
                $"Correct “state {code} paid AMOUNT” or, only after verifying missing amounts or differences, use “state {code} paid verified AMOUNT”.";
        return null;
    }
}
