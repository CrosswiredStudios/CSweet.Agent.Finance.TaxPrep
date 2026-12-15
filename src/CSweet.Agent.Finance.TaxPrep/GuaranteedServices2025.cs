namespace CSweet.Agent.Finance.TaxPrep;

internal sealed partial class ReturnFile
{
    // Eligibility depends on an explicit split and an independently reviewed
    // nonfarm box 14. A guaranteed total alone cannot establish either.
    private static bool ServiceAllocation(Allocation member) =>
        member.Guaranteed == 0 || member.Ordinary > 0 && member.Guaranteed == member.Services &&
        member.Guaranteed == Dollars(member.Guaranteed);

    private static bool MemberNetMatches(Allocation member, decimal net) =>
        ServiceAllocation(member) && (member.Guaranteed == 0 && net == 0 ||
            net == member.Ordinary + member.Guaranteed);

    private static bool ServiceCandidate(Interest item) =>
        item.Form == "1065" && item.Ordinary > 0 && item.Ordinary == Dollars(item.Ordinary) &&
        item.OrdinaryTreatment == "nonpassive" && item.Rental == 0 && item.Guaranteed > 0 &&
        item.Guaranteed == Dollars(item.Guaranteed) && item.Earnings == item.Ordinary + item.Guaranteed;

    private const string ServiceHelp =
        "Check the final K-1. Confirm services only if all of box 4c is currently taxable service pay in 4a, " +
        "4b is zero, the positive ordinary share is nonpassive, and box 14 code A includes boxes 1 and 4a in full. " +
        "Exclude guaranteed payments from QBI and capital. Use ordinary confirmation for a draft requiring separate review.";

    private string? ServicePaymentIssue()
    {
        if (Income("guaranteed") == 0) return null;
        if (Partners.Values.Any(p => !ServiceAllocation(p)))
            return "Review the guaranteed payment split. Use “partner ALIAS ORDINARY SERVICES CAPITAL” with separately verified 4a and 4b. The kit covers positive ordinary shares and deductible service payments only.";
        if (Partners.Values.Any(p => p.SelfEmployment == null))
            return "Check every member’s “partner ALIAS se NET GROSS” against the nonfarm worksheet. Service recipients must include the entire ordinary share and box 4a in code A.";
        return null;
    }
}
