"""Rebuild the reviewed 2026 FTB taxable-income table with pypdf 6.21.4.

Pass the unmodified https://www.ftb.ca.gov/forms/2026/2026-540-taxtable.pdf.
Each output row has the inclusive upper limit and the three filing columns.
"""
import hashlib
import io
import re
import sys
from pathlib import Path

from pypdf import PdfReader

source = Path(sys.argv[1]).read_bytes()
if hashlib.sha256(source).hexdigest() != "14a48183b32bd4b78a7a8e99b43d80436e1d7c5b883f41ff23787c76c950f570":
    raise ValueError("Check the FTB edition and ranges before changing the source pin.")
rows = []
for page in PdfReader(io.BytesIO(source)).pages:
    for line in page.extract_text(extraction_mode="layout").splitlines():
        amounts = [int(s) for s in re.findall(r"\b[0-9]+\b", line.replace(",", ""))]
        for offset in range(0, len(amounts) - 4, 5):
            cells = amounts[offset:offset+5]
            if cells[:2] == [1, 50] or cells[0] % 100 == 51:
                rows.append(cells)

rows.sort()
if len(rows) != 1001:
    raise ValueError(f"Unexpected number of brackets {len(rows)}")
for i, (low, high, *tax) in enumerate(rows):
    if low != max(1, i * 100 - 49) or high != min(100000, i * 100 + 50):
        raise ValueError(f"Check bracket {low} to {high}")
    if i and any(x < y for x, y in zip(tax, rows[i-1][2:])):
        raise ValueError(f"Tax decreases at {low}")

target = Path(__file__).resolve().parents[1] / "src/CSweet.Agent.Finance.TaxPrep/CaliforniaTable2026.csv"
csv = "".join(",".join(map(str, r[1:])) + "\n" for r in rows)
if "--check" in sys.argv:
    if target.read_text(encoding="ascii") != csv:
        raise ValueError("Unreviewed California table differences")
else:
    target.write_text(csv, encoding="ascii", newline="\n")
print("Verified", len(rows)*3, "tax amounts")
