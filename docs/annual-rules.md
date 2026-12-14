# Annual tax rule workflow

## Choosing the right place for a change

| Change | Source of truth | Verification |
| --- | --- | --- |
| Annual limits, filing status, payroll, family credits, deduction parameters | `TaxEdition` reads `src/CSweet.Agent.Finance.TaxPrep/Rules/<year>.json` once and freezes it. | `TaxEditionTests`, the federal table comparison and harness journeys |
| Flat or progressive rate change | `FilingBands` selects a whole status schedule. `Default` covers single and all omitted overrides. Joint includes qualifying surviving spouse. The regional percentages use 9.3 for 9.3 percent. Federal and California program fractions use 0.093 for 9.3 percent. | Test below, at and above each threshold. Check taxable base instructions in the matching jurisdiction source. |
| Special computation or new program | Add a focused calculator and reviewed data contract. The current special cases include Arkansas, Kansas, Maine and Ohio resident rules, NJ and NY corporation selection, NY and CT recapture and alternative business levies. | Keep prior years runnable. Add a public callback test with a representative return, invalid input and corrected data. |
| Year-specific public document | Review the government publication, edition and changes, then update the year-specific references, asset hash and test vectors. | Rebuild the table or template offline. Only deliberately reviewed documents become calculations. |
| Layout or new form | C-Sweet `scripts/return-forms/<year>.json` holds the public document hashes and AcroForm field coordinates. | Update the line producer, reconciliation and template as a single change. Verify widget values, appearance streams and rendered output. |

## Starting a year

From the agent repository run the following commands. Candidates live under ignored artifacts and do not change the active editions.

```powershell
python scripts/tax-edition.py stage 2026 2027
python scripts/tax-edition.py compare 2026 artifacts/rule-review/2027/2027.json
```

1. Work through the checklist next to the candidate. Replace last year's numbers only after checking the official guidance for the selected tax year. Check every unchanged entry too. The starter removes source links and the state table hash. Enter new references after verifying their year. Track superseding documents and effective dates.
2. Review `Sources2026.json`, jurisdiction routes, filing status rules, exceptional computations and any program starting or expiring. Separate calculation availability from library coverage. Fetching publications by itself cannot activate a program. `rule years` reports the installed calculation editions.
3. Keep candidates outside `Rules`. After review, set the edition stage to `review`, set an explicit revision and add it to `Rules` in a release branch. Bump the revision for corrections. The loader rejects unknown schemas, duplicate keys, incomplete data and unordered brackets. A missing year never falls back to the previous year. New form years require explicit registration of supported programs, templates, source coverage, workflow tests and release checks. A copied rules file alone cannot enable new filing workflows.
4. For 2025, use the C-Sweet script `python scripts/fetch-return-sources.py --year 2025` to populate the public cache. From TaxPrep check those inputs with `python scripts/build-federal-table.py path/to/p1040.pdf --check` and `python scripts/build-california-table.py path/to/ca540-taxtable.pdf --check`. The imported federal tax, EIC and California CSVs are embedded and digest-checked at runtime. For the 2026 California table, run `python scripts/build-california-table.py path/to/540-taxtable.pdf --check`. If the publication changes, inspect every layout and rate change before updating the source pin, rebuilding the CSV and updating the normalized SHA-256 in the edition. The 2026 CSV uses the FTB upper bound and the three filing columns.
5. Run the agent release tests and the C-Sweet annual check as described in the client guide. Review prior-year regression results, generated forms, agency approvals and unresolved cases separately. Package the agent and use Installed Agents updates for deployment.

An edition fingerprint covers the rule JSON normalized to LF. California's edition also identifies the separate tax table by digest. A code-only change to a calculation must bump the corresponding revision. The agent keeps prior facts and requests renewed review after the fingerprint changes. Recompute previously derived state values. Previously downloaded snapshots remain historical and must be regenerated after corrections.

## Current boundaries

The [2025 edition](coverage-2025.md) supports selected individual and partnership reviews, including California. The 2026 edition includes the full federal ordinary bracket set and ordinary regional rate comparisons. Detailed reporting, form identifiers and special programs are still year-specific. A resident rate comparison cannot establish the correct income base, residency, conformity, special taxes or state filing eligibility. Neither the rule stage nor a successful test authorizes filing.
