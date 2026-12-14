using System.Text;

namespace CSweet.Agent.Finance.TaxPrep;

internal sealed partial class ReturnFile
{
    private bool LossReviewPending => !RecordsChecked && (HasPriorPassive || Activities.Values.Any(x => x.AllowedLoss.HasValue) ||
        Interests.Values.Any(x => x.Ordinary < 0 || x.Rental < 0 || x.Earnings < 0));

    internal string FilingPacket(DateTimeOffset now)
    {
        var output = new StringBuilder($"# Filing review · {Label}\n");
        output.AppendLine("Private worksheet. Do not submit it. Verify all final forms, elections and supporting statements outside chat.");
        if (Year >= now.Year) output.AppendLine("Year in progress. Wait for the final year-end documents and current filing window.");
        if (Business && Form == "1065")
            output.AppendLine("Reconcile Form 1065 and each partner's K-1 first. Complete the applicable entity returns separately. Use final owner shares on personal returns.");
        if (!Business && Year == 2026)
        {
            if (Family != null) output.AppendLine("Reconcile dependents and childcare, Schedule 8812, education and earned income credits. Keep identifying details offline.");
            if (Activities.Keys.Any(Rental) || Interests.Count != 0)
                output.AppendLine("Check [Schedule E](https://www.irs.gov/instructions/i1040se), basis, Forms 4562, 6198 and 8582 where applicable, and prior carryovers. Resolve significant services, short stays and personal use separately.");
            if (Interests.Count != 0)
                output.AppendLine("Match each original K-1 with its entity and recipient. Review [Schedule SE](https://www.irs.gov/pub/irs-pdf/f1040sse.pdf) separately for each spouse.");
        }
        foreach (var code in States.Keys.Order())
        {
            output.AppendLine($"- [{code} authority]({Library.Authorities[code]}) · review {Year} residency or nexus, sourcing, state differences, withholding and estimated payments separately.");
            if (code == "CA" && Year == 2026)
                output.AppendLine(Business && Form == "1065"
                    ? "For a [California LLC](https://www.ftb.ca.gov/file/business/types/limited-liability-company/index.html) taxed as a partnership, check Form 568, annual tax, LLC fee and each member's Schedule K-1 (568). Confirm the entity type and current edition."
                    : !Business ? "Check California residence, Form 540 or 540NR, Schedule CA, state K-1 differences and depreciation adjustments." : "Verify the applicable California entity forms.");
        }
        output.AppendLine(Draft());
        output.AppendLine(FilingOptions(now, ""));
        return output.ToString();
    }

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
                if (Year == 2026 && (Interests.Count != 0 || Activities.Count != 0 || Family != null))
                    guide.AppendLine("Check the [season's form and attachment limits](https://www.irs.gov/e-file-providers/free-file-fillable-forms-program-limitations-and-available-forms) for each Schedule E, SE, 8812, depreciation, basis and loss worksheet. Individual Free File does not file a partnership return.");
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
                if (area == "CA" && !Business && Year == 2026 && (Interests.Count > 0 || Activities.Keys.Any(Rental)))
                    guide.AppendLine("The [CalFile eligibility page](https://www.ftb.ca.gov/file/ways-to-file/online/calfile/calfile-qualifications.html) excluded Schedule E income and losses for 2025. Check the 2026 rules before choosing a state filing route.");
            }
            if (Locals.Count > 0) guide.AppendLine("Review each local obligation and acknowledgement separately.");
        }
        if (Alias != "") guide.AppendLine($"Keep the business filing log separate using the same alias · {Alias}.");
        guide.AppendLine("Use Finance → Books & planning → Tax center to compare routes and record each response. Keep IDs, PINs, receipts and bank details outside chat. Confirm receipt with the authority before retrying a submission. Nothing has been signed, paid or filed here.");
        return guide.ToString();
    }
}
