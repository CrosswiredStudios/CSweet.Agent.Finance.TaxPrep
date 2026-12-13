using System.Text;

namespace CSweet.Agent.Finance.TaxPrep;

internal sealed partial class ReturnFile
{
    // Read-only navigation. Never transmit answers, infer eligibility, or treat an
    // organizer decision as an acknowledgement from the filing authority.
    internal string FilingOptions(DateTimeOffset now, string filter)
    {
        var regions = States.Keys.Union(WageCodes).Order(StringComparer.Ordinal).ToArray();
        if (filter is not ("" or "US") && !regions.Contains(filter))
            return "Choose US or a jurisdiction in this case. Check your list with “questions”.";
        if (Form == "")
            return "Which classification applies? Confirm with “entity sole proprietor”, “entity partnership”, “entity s corp” or “entity c corp” before choosing a filing route.";

        var guide = new StringBuilder($"## {Label} · filing options\n");
        var incomplete = Missing().ToArray();
        if (incomplete.Length != 0)
            guide.AppendLine($"Open items · {incomplete.Length}. Next · {incomplete[0].Prompt} Use “questions” and “check return” before filing.");
        if (Year == now.Year)
            guide.AppendLine($"Calendar year {Year} is in progress. Gather final records and check {Year + 1} filing-season availability for tax year {Year}.");
        else if (Year < now.Year - 1)
            guide.AppendLine("Prior-year return. Check availability for this specific tax year with each authority. Current-season offers may exclude it.");
        if (PendingW2 != null || WageMismatch)
            guide.AppendLine("Resolve outstanding wage evidence with “review w2s” before copying any figures.");
        else if (ConfirmedW2.Count > 0)
            guide.AppendLine($"Compare {ConfirmedW2.Count} confirmed W-2(s) with the originals one at a time. Use “review w2s” for control totals. Transfer each complete original separately.");
        if (regions.Any(Territory))
            guide.AppendLine("Verify residence, source and filing destination under the [IRS territory guidance](https://www.irs.gov/publications/p570) before selecting a US filing route.");

        if (filter is "" or "US")
        {
            if (Form is "1040" or "1040sc")
            {
                guide.AppendLine(Form == "1040sc"
                    ? "### Owner's Form 1040 · Schedule C\nReconcile the business worksheet to the owner's individual return. Avoid double-counting the profit."
                    : "### Individual Form 1040");
                if (Activities.Count > 0)
                    guide.AppendLine("Check support for all needed schedules, including any Schedule C or E, depreciation and loss limitations. Confirm worksheet totals with “questions”.");
                if (Year >= now.Year - 1)
                {
                    guide.AppendLine("* [Free File Fillable Forms](https://www.irs.gov/e-file-providers/free-file-fillable-forms) offers federal self-entry without an income cap. Check that the program currently accepts this year, all schedules and attachments. File state returns separately.");
                    guide.AppendLine("* [Guided IRS Free File](https://www.irs.gov/e-file-do-your-taxes-for-free) uses private partners. Start at IRS.gov, check this season's qualifications and confirm any state charge before sharing information. Both Free File paths are part of the IRS public-private program.");
                }
                guide.AppendLine("* [Volunteer assistance](https://www.irs.gov/individuals/irs-free-tax-return-preparation-programs) may be available. Confirm the site's scope and the tax year.");
            }
            else
            {
                string label = Form == "1120s" ? "1120-S" : Form;
                guide.AppendLine($"### Entity Form {label}\nCheck the [IRS business filing options](https://www.irs.gov/e-file-providers/e-file-for-business-and-self-employed-taxpayers) and [electronic filing requirements](https://www.irs.gov/taxtopics/tc803). Check any required electronic filing and waiver rules before considering paper. Verify support and price for this entity separately.");
                if (Form is "1065" or "1120s") guide.AppendLine("Reconcile each owner's Schedule K-1 separately before completing the owner's individual return.");
            }
            guide.AppendLine("For a route without commercial preparation software, check [official forms](https://www.irs.gov/forms-instructions) and [mailing instructions](https://www.irs.gov/filing/where-to-file-paper-tax-returns-with-or-without-a-payment) if paper filing is permitted. Allow for printing and postage.");
        }
        if (filter != "US")
        {
            if (!StatesConfirmed) guide.AppendLine("Confirm every jurisdiction where you lived, worked or operated before choosing a state route.");
            foreach (var area in regions.Where(code => filter == "" || filter == code))
            {
                string action = States.TryGetValue(area, out var sheet) && sheet.Scope == "exempt"
                    ? "No filing marked by you. Recheck obligations and any withholding."
                    : "Check filing obligations, form support and any state-only no-fee route.";
                guide.AppendLine($"* [{area} authority]({Library.Authorities[area]}) · {action}");
            }
            if (Locals.Count > 0) guide.AppendLine("Review each local obligation and acknowledgement separately.");
        }
        guide.AppendLine("Use Finance → Books & planning → Tax center to compare routes and record each response. Keep IDs, PINs, receipts and bank details outside chat. Confirm receipt with the authority before retrying a submission. Nothing has been signed, paid or filed here.");
        return guide.ToString();
    }
}
