using System.Text;
using CSweet.Agent.SDK;

namespace CSweet.Agent.Finance.TaxPrep;

internal sealed partial class ReturnFile
{
    internal sealed record StateWages(string Code, decimal? Wages, decimal? Withheld);
    internal sealed record WageBoxes(string Form, int? TaxYear, decimal? Wages, decimal? Withheld, StateWages[] States, bool Unclear);
    internal sealed record WageProposal(string Digest, WageBoxes Boxes);
    public WageProposal? PendingW2 { get; set; }
    public List<WageProposal> ConfirmedW2 { get; set; } = [];

    private static readonly AgentAttachmentRequest W2Request = new(
        "Redact names, addresses, SSNs, EINs, barcodes and account numbers first. The original stays in chat history and the configured vision provider receives the entire upload. " +
        "To authorize extraction, attach one clear redacted W-2 image or supported PDF with the message “read w2”. " +
        "Alternatively enter combined “wages” from box 1 and total “paid” including box 2 manually.",
        ["image/jpeg", "image/png", "image/webp", "application/pdf"]);

    private static bool AmountOk(decimal? value) => value is >= 0 and <= 99999999.99m && decimal.Round(value.Value, 2) == value;

    private bool Valid(WageBoxes boxes) =>
        boxes.Form == "W-2" && boxes.TaxYear == Year && !boxes.Unclear &&
        AmountOk(boxes.Wages) && AmountOk(boxes.Withheld) &&
        boxes.States is { Length: <= 12 } && boxes.States.All(s => s != null && s.Code is { Length: 2 } && s.Code != "US" &&
            Library.Authorities.ContainsKey(s.Code) && (s.Wages == null || AmountOk(s.Wages)) &&
            (s.Withheld == null || AmountOk(s.Withheld)));

    private static string Describe(WageBoxes boxes)
    {
        var text = new StringBuilder($"{boxes.TaxYear} W-2 · box 1 {Money(boxes.Wages!.Value)} · box 2 {Money(boxes.Withheld!.Value)}");
        foreach (var s in boxes.States)
            text.Append($"\n{s.Code} · box 16 {(s.Wages is decimal w ? Money(w) : "verify")} · box 17 {(s.Withheld is decimal h ? Money(h) : "verify")}");
        return text.ToString();
    }

    internal const string Confirmation = "Compare each field with the source. “confirm w2” replaces wages and paid with totals from all confirmed forms. Re-enter any other payments in the combined paid total. Use “discard w2” to reject.";
    internal static string W2Help => W2Request.Prompt;

    internal async Task<(bool Changed, string Reply)> WageIntake(string command, CommunicationMessageReceivedEvent turn, AgentRuntimeContext context, CancellationToken ct)
    {
        if (Business) return (false, "Open a personal case first. Employee forms do not belong in company workpapers.");
        if (turn.Attachments.Count > 0 && command != "read w2") return (false, W2Help);
        if (command == "clear w2s" && ConfirmedW2.Count > 0 && PendingW2 == null)
        {
            ConfirmedW2.Clear();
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
            if (command != "confirm w2")
                return (false, Describe(proposed.Boxes) + "\n" + Confirmation);
            if (!Valid(proposed.Boxes) || ConfirmedW2.Any(f => f.Digest == proposed.Digest))
                return (false, "Discard the unverified form and enter reviewed totals manually.");
            decimal wages = ConfirmedW2.Sum(f => f.Boxes.Wages!.Value) + proposed.Boxes.Wages!.Value;
            decimal paid = ConfirmedW2.Sum(f => f.Boxes.Withheld!.Value) + proposed.Boxes.Withheld!.Value;
            if (!AmountOk(wages) || !AmountOk(paid)) return (false, "Combined amount exceeds the supported range. Discard this proposal and review manually.");
            ConfirmedW2.Add(proposed);
            PendingW2 = null;
            Amounts["wages"] = wages;
            Amounts["paid"] = paid;
            foreach (var row in proposed.Boxes.States)
                if (States.TryAdd(row.Code, new())) StatesConfirmed = false;
            RecordsChecked = false;
            return (true, $"Confirmed {ConfirmedW2.Count} W-2 form(s). Wages {Money(wages)} and withholding {Money(paid)}. Verify total payments, other boxes and state sourcing separately.\n" + Status());
        }
        if (command != "read w2" || !W2Request.Accepts(turn)) return (false, W2Help);
        if (ConfirmedW2.Count >= 16) return (false, "Use reviewed combined totals for additional forms.");
        string digest = turn.Attachments[0].Sha256.ToUpperInvariant();
        if (ConfirmedW2.Any(f => f.Digest == digest)) return (false, "Already confirmed this upload. No amounts changed.");
        const string manual = "I could not verify one clear W-2 for this year. Check the year, image and vision settings or enter wages and paid manually. No amounts changed.";
        WageBoxes? boxes;
        try
        {
            boxes = await W2Request.ExtractAsync<WageBoxes>(context, turn,
                "Transcribe one distinct US W-2. Read printed form (W-2), taxYear, wages (box 1), withheld (box 2) and states " +
                "(one row per populated box 15 with two-letter code only, wages from 16 and withheld from 17). Use JSON numbers in dollars, null for absent amounts, [] for no states. " +
                "Set unclear true for ambiguity, unreadable fields, multiple distinct forms, corrections or other document types. Omit all identifiers and prose.",
                AgentModelJson.SchemaFor<WageBoxes>(), Valid, ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is PlatformCapabilityException or InvalidOperationException or TimeoutException)
        {
            return (false, manual);
        }
        if (boxes == null) return (false, manual);
        PendingW2 = new(digest, boxes);
        RecordsChecked = false;
        bool match = ConfirmedW2.Any(f => f.Boxes.Wages == boxes.Wages && f.Boxes.Withheld == boxes.Withheld);
        return (true, "Proposal only. " + Describe(boxes) + (match ? "\nPossible duplicate. Confirm only if this is a distinct job." : "") + "\n" + Confirmation);
    }

    private bool WageMismatch => ConfirmedW2.Count > 0 &&
        (Amounts.GetValueOrDefault("wages") != ConfirmedW2.Sum(f => f.Boxes.Wages!.Value) ||
         Amounts.GetValueOrDefault("paid") < ConfirmedW2.Sum(f => f.Boxes.Withheld!.Value));

    private void WageDraft(StringBuilder output)
    {
        if (ConfirmedW2.Count == 0) return;
        output.AppendLine("### Confirmed wage statements");
        foreach (var form in ConfirmedW2) output.AppendLine(Describe(form.Boxes));
        output.AppendLine("Reconcile boxes 1 and 2 with the combined wages and payments above. Verify all other boxes, including benefits, local taxes and retirement plans. State wages and withholding are evidence only. Do not double count.");
        if (WageMismatch) output.AppendLine("Manual totals conflict with confirmed forms. Reconcile wages and paid or use “clear w2s” to remove the forms and both totals.");
    }
}
