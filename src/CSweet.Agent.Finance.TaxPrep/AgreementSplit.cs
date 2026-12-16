namespace CSweet.Agent.Finance.TaxPrep;

internal static class AgreementSplit
{
    // Use roster order to break ties. Allocate the residual once so the K-1s
    // sum to the return even when independent rounding would leave a dollar.
    internal static decimal[] Dollars(decimal total, decimal[] percentages)
    {
        if (decimal.Truncate(total) != total || percentages.Any(x => x < 0) || percentages.Sum() != 100)
            throw new ArgumentException("Expected a whole-dollar amount and a complete agreement.");
        var exact = percentages.Select(p => Math.Abs(total) * p / 100m).ToArray();
        var shares = exact.Select(decimal.Floor).ToArray();
        foreach (var i in Enumerable.Range(0, shares.Length)
            .OrderByDescending(i => exact[i] - shares[i]).ThenBy(i => i).Take((int)(Math.Abs(total) - shares.Sum())))
            shares[i]++;
        return total < 0 ? shares.Select(x => -x).ToArray() : shares;
    }
}
