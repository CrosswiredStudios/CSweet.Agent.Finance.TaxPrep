using System.Text;
using CSweet.Agent.SDK;

namespace CSweet.Agent.Finance.TaxPrep;

internal sealed partial class ReturnFile
{
    // Recompute from the authorized case and the same library as the draft.
    // A cached source and a complete interview never confer filing approval.
    internal async Task<string> CheckReturnAsync(AgentRuntimeContext context, DateTimeOffset now, string filter, CancellationToken ct)
    {
        var areas = States.Keys.Union(WageCodes).Order(StringComparer.Ordinal).Prepend("US").ToArray();
        if (filter != "" && !areas.Contains(filter))
            return "Choose US or one of the jurisdictions in this case. Review “states” before adding a new one.";
        if (Form == "") return "Confirm the federal entity classification first. Use “questions”.";
        var output = new StringBuilder($"## {Label} · return checks\n");
        var missing = Missing().ToArray();
        var general = missing.Where(q => !q.Key.StartsWith("state ") && !q.Key.StartsWith("local ")).ToArray();
        output.AppendLine($"Open interview items · {missing.Length}. Use “questions” for the full list.");
        if (general.Length > 0) output.AppendLine($"Next · {general[0].Key} — {general[0].Prompt}");
        if (Year == now.Year) output.AppendLine("The calendar year is still in progress. Reconcile final year-end documents before filing.");
        if (Year != 2026) output.AppendLine("The jurisdiction rate cross-check below is only available for 2026.");
        if (PendingW2 != null || WageMismatch) output.AppendLine("W-2 review unresolved. Check “review w2s” before using any totals.");
        int editions = 0, compared = 0, gaps = 0, reviews = 0;
        foreach (var area in areas.Where(x => filter == "" || filter == x))
        {
            output.AppendLine($"\n### {area} · {Year}");
            if (area != "US" && States.TryGetValue(area, out var exempt) && exempt.Scope == "exempt")
            {
                output.AppendLine($"No filing marked by user. Verify with [{area} authority]({Library.Authorities[area]}).");
                if (WageCodes.Contains(area)) output.AppendLine("W-2 evidence is present. Verify the filing decision and withholding.");
                var local = Locals.Keys.Where(k => k.StartsWith(area + " ")).ToArray();
                if (local.Length > 0) output.AppendLine("Check local obligations separately · " + string.Join(", ", local));
                reviews++;
                continue;
            }
            var edition = await Library.CheckEditionAsync(context, this, area, now, ct);
            output.AppendLine(edition.Detail);
            bool separateEdition = area != "US" && States.TryGetValue(area, out var regional) &&
                regional.Scope is "nonresident" or "part-year";
            if (separateEdition)
                output.AppendLine("Verify the nonresident or part-year instructions and income allocation separately.");
            if (!edition.Complete || separateEdition) editions++;
            if (area == "US")
            {
                output.AppendLine("Federal track · " + (Form == "1040sc" ? "Schedule C" : Form == "1120s" ? "1120-S" : Form));
                OwnershipDraft(output);
                if (general.Length == 0 && !States.Keys.Any(Territory))
                {
                    if (Business) BusinessDraft(output); else PersonalDraft(output);
                }
                else output.AppendLine("Finish federal intake and review territory sourcing before relying on the estimate.");
                if (Business && Form != "1120") output.AppendLine("Separate owner and entity workpapers need review.");
                if (!Business && ConfirmedW2.Count > 0)
                    output.AppendLine($"Confirmed W-2s · {ConfirmedW2.Count}. Federal withholding {Money(ConfirmedW2.Sum(f => f.Boxes.Withheld!.Value))}. Verify other payments separately.");
                continue;
            }
            if (!States.TryGetValue(area, out var sheet))
            {
                output.AppendLine(RestoreWageStates());
                reviews++;
                continue;
            }
            var open = missing.Where(q => q.Key == "state " + area ||
                q.Key.StartsWith("state " + area + " ") || q.Key.StartsWith("local " + area + " ")).ToArray();
            if (open.Length > 0) output.AppendLine("Verify · " + string.Join(", ", open.Select(q => q.Key)));
            if (PaymentCheck(area, sheet) is { } reason) output.AppendLine(reason);
            if (sheet.WageDifferenceChecked) output.AppendLine("Manually reviewed difference in state withholding. Retain supporting evidence.");
            if (Locals.Keys.Any(k => k.StartsWith(area + " "))) output.AppendLine("Reconcile local returns separately to avoid counting a payment twice.");
            if (Year == 2026) output.AppendLine(RegionalGuide(area));
            var lines = sheet.Lines;
            if (!Territory(area) && !Alternative(area, Business) &&
                new[] { "federal", "additions", "reductions", "allocation", "base" }.All(lines.ContainsKey))
            {
                var bridge = (lines["federal"] + lines["additions"] - lines["reductions"]) * lines["allocation"] / 100;
                var difference = Math.Abs(bridge - lines["base"]);
                if (difference > 1)
                {
                    gaps++;
                    output.AppendLine($"Base difference · {Money(difference)}. Check modification and allocation ordering.");
                }
            }
            var rate = RateCheck(area, sheet);
            if (rate == null)
            {
                reviews++;
                output.AppendLine("Separate worksheet review required. No ordinary resident or corporate comparison applied.");
            }
            else if (rate.Adjusted == null)
            {
                reviews++;
                output.AppendLine($"Check state {area} agi against the taxable base before recapture.");
            }
            else if (rate.Modeled == null)
            {
                reviews++;
                output.AppendLine($"Rate check · {Money(rate.Adjusted.Value)} before credits and additions. " +
                    $"Supply “state {area} credits AMOUNT” and “state {area} additional AMOUNT” for comparison. Verify zeros.");
            }
            else
            {
                output.AppendLine($"Provisional tax after supplied credits and additions · {Money(rate.Modeled.Value)}.");
                if (lines.TryGetValue("tax", out var tax))
                {
                    compared++;
                    var difference = Math.Abs(tax - rate.Modeled.Value);
                    if (difference > 1) gaps++;
                    output.AppendLine($"Reviewed liability {Money(tax)} · difference {Money(difference)}. " +
                        (difference > 1 ? "Check applicable tables, minimums, special taxes and credits." : "Within the one-dollar comparison tolerance."));
                }
                else output.AppendLine($"Enter the independently reviewed liability with “state {area} tax AMOUNT”.");
            }
        }
        output.AppendLine($"\nInstruction editions needing review · {editions}. Regional liabilities compared · {compared}. " +
            $"Differences over one dollar · {gaps}. Separate regional reviews · {reviews}.");
        output.AppendLine("Review only. Verify all current forms, supporting schedules and provider acceptance independently. No return has been signed or transmitted.");
        return output.ToString();
    }
}
