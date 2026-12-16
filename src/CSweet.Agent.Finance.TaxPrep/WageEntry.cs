using System.Globalization;
using System.Text.RegularExpressions;

namespace CSweet.Agent.Finance.TaxPrep;

internal sealed partial class ReturnFile
{
    // Preserve the digest of a corrected upload for duplicate checks. Bind
    // consent and dependent worksheets to the most recent transcription.
    internal sealed record WageProposal(string Digest, WageBoxes Boxes, string? Review = null, int? Replace = null);
    private static string WageEvidence(WageProposal p) => p.Review ?? p.Digest;

    internal static bool WageCommand(string text) => text is "w2" or "read w2" or "review w2s" or
        "clear w2s" or "discard w2" or "confirm w2" or "confirm distinct w2" ||
        text.StartsWith("w2 ", StringComparison.Ordinal) || text.StartsWith("confirm w2 ", StringComparison.Ordinal) ||
        text.StartsWith("confirm distinct w2 ", StringComparison.Ordinal);

    private string EntryHelp => $"Type “w2 enter {Year} BOX1 BOX2 STATE BOX16 BOX17” for one original W-2. " +
        "Use dollars without commas and a two-letter state. For no state row, use “none” instead of the last three fields. " +
        "Use “w2 correct” instead of “w2 enter” to fix a pending reading, or “w2 replace N” to fix confirmed form N after “review w2s”. " +
        "Use only for transcription errors. Check W-2c and multiple state rows separately. Chat retains the amounts. Omit names and IDs.";

    private static bool BoxAmount(string text, out decimal amount)
    {
        amount = 0;
        return Regex.IsMatch(text, @"\A(?:0|[1-9][0-9]{0,7})(?:\.[0-9]{1,2})?\z") &&
            decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out amount);
    }

    private (bool Changed, string Reply) EnterWage(string command, Guid turn)
    {
        if (!HasReturnEdition || command.Length > 128) return (false, W2Help);
        var words = command.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length < 3) return (false, EntryHelp);
        int offset = 2;
        int? replace = null;
        WageProposal? source = null;
        if (words[1] == "correct")
        {
            if (PendingW2 == null) return (false, "There is no pending W-2 to correct. " + EntryHelp);
            source = PendingW2;
            replace = source.Replace;
        }
        else
        {
            if (PendingW2 != null) return (false, "Review the pending W-2 first. " + ProposalText);
            if (words[1] == "replace")
            {
                if (!int.TryParse(words[offset++], NumberStyles.None, CultureInfo.InvariantCulture, out int n) ||
                    n < 1 || n > ConfirmedW2.Count) return (false, "Check the form number with “review w2s”.");
                replace = n;
                source = ConfirmedW2[n-1];
            }
            else if (words[1] != "enter") return (false, EntryHelp);
            else if (ConfirmedW2.Count >= MaxWageStatements) return (false, "Review existing statements with “review w2s”.");
        }
        if (source?.Boxes.States.Length > 1)
            return (false, "Keep all state rows together. This entry method supports at most one state row.");
        var fields = words[offset..];
        if (fields.Length is not (4 or 6) || fields[0] != Year.ToString(CultureInfo.InvariantCulture) ||
            !BoxAmount(fields[1], out var wages) || !BoxAmount(fields[2], out var withheld))
            return (false, EntryHelp);
        StateWages[] states;
        if (fields.Length == 4 && fields[3] == "none") states = [];
        else if (fields.Length == 6 && Regex.IsMatch(fields[3], @"\A[a-z]{2}\z") &&
            BoxAmount(fields[4], out var stateWages) && BoxAmount(fields[5], out var stateTax))
            states = [new(fields[3].ToUpperInvariant(), stateWages, stateTax)];
        else return (false, EntryHelp);

        var boxes = new WageBoxes("W-2", Year, wages, withheld, states, false);
        if (!Valid(boxes)) return (false, "Check the state and amounts. " + EntryHelp);
        var review = new string(turn.ToByteArray().Select(b => (char)('a' + (b & 15))).ToArray());
        string digest = source?.Digest ?? $"entry-{turn:N}";
        PendingW2 = new(digest, boxes, review, replace);
        RecordsChecked = false;
        return (true, ProposalText);
    }

    private void InvalidateWageDependents()
    {
        InvalidateDependentReview();
        Amounts.Remove("sswages");
        Amounts.Remove("spousewages");
        if (PassiveReview != null) ClearComputedLosses();
    }

    private bool PossibleDuplicate => PendingW2 is { } next && ConfirmedW2.Where((_, i) => i+1 != next.Replace)
        .Any(f => f.Boxes.Wages == next.Boxes.Wages && f.Boxes.Withheld == next.Boxes.Withheld);
    private string WageApproval => (PossibleDuplicate ? "confirm distinct w2" : "confirm w2") +
        (PendingW2?.Review is string code ? " " + code : "");
    private string Confirmation =>
        (PossibleDuplicate ? "Possible duplicate. Boxes 1 and 2 match another confirmed form. Only for a separate job, " :
            "Compare each field with the source. ") + $"Use “{WageApproval}” to accept. " +
        "Confirmation replaces wages and paid with totals from all confirmed forms. Re-enter any other payments in the combined paid total. " +
        "Use “discard w2” to reject." + (HasReturnEdition ? $" To correct the reading, use “w2 correct {Year} BOX1 BOX2 STATE BOX16 BOX17”." : "");
    private string ProposalText => "Proposal only. " +
        (PendingW2!.Replace is int n ? $"Replace W-2 {n}. Previous amounts · {Describe(ConfirmedW2[n-1].Boxes)}\nProposed amounts · " : "") +
        Describe(PendingW2.Boxes) + "\n" + Confirmation;
}
