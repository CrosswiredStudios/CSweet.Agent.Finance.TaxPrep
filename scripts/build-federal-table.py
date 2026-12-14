"""Reproduce ordinary federal tax below $100,000 from IRS Publication 1040."""
import hashlib
import io
import logging
from pathlib import Path
import re
import sys
from pypdf import PdfReader

logging.getLogger("pypdf").setLevel(logging.ERROR)

source = Path(sys.argv[1]).read_bytes()
if hashlib.sha256(source).hexdigest() != '8ae019bd3b28b07b37e46e18597d8e899222a2224ce7482c015b130033403532':
    raise ValueError("Unknown IRS publication. Review the edition first.")
rows = {}
for page in PdfReader(io.BytesIO(source)).pages:
    for line in page.extract_text(extraction_mode="layout").splitlines():
        cells = list(map(int, re.findall(r"\b\d+\b", line.replace(",", ""))))
        for i in range(0, len(cells)-5, 6):
            start, end, *values = cells[i:i+6]
            if (start, end) in [(0,5), (5,15), (15,25)] or (
                25 <= start < 100000 and end-start == (25 if start < 3000 else 50)):
                if start in rows:
                    raise ValueError(f"Duplicate row {start}")
                rows[start] = [end, *values]
    if 99950 in rows:
        break
current = 0
csv = []
prior = [0]*4
for start, (end, *values) in sorted(rows.items()):
    if start != current or any(a > b for a, b in zip(prior, values)):
        raise ValueError(f"Check bracket {start}")
    csv.append(",".join(map(str,[end,*values]))+"\n")
    current, prior = end, values
if current != 100000 or len(csv) != 2062:
    raise ValueError("Missing brackets")
target = Path(__file__).resolve().parents[1] / "src/CSweet.Agent.Finance.TaxPrep/FederalTable2025.csv"
if "--check" in sys.argv:
    if target.read_text(encoding="ascii") != "".join(csv):
        raise ValueError("Unreviewed IRS table differences")
else:
    target.write_text("".join(csv), encoding="ascii", newline="\n")
print("Verified", len(rows)*4, "tax amounts")

# Publication 1040 EIC table. Asterisks denote partial final intervals.
# Each footnote below is keyed by start and zero-based filing column.
footnotes = {(19100,0):0,(50400,1):3,(57300,2):1,(61550,3):1,
             (26200,4):1,(57550,5):0,(64400,6):3,(68650,7):3}
credits = {}
for page in PdfReader(io.BytesIO(source)).pages:
    for line in page.extract_text(extraction_mode="layout").splitlines():
        parts = line.replace(",", "").split()
        if len(parts) not in (10,20) or not all(x.isdigit() or x in ("*","**","***") for x in parts):
            continue
        for i in range(0,len(parts),10):
            start,end = map(int,parts[i:i+2])
            if end != (50 if start == 1 else start+50) or end % 50:
                continue
            if end in credits:
                raise ValueError(f"Duplicate EIC row {end}")
            credits[end] = [int(v) if v.isdigit() else footnotes.pop((start,j))
                            for j,v in enumerate(parts[i+2:i+10])]
if footnotes or sorted(credits) != list(range(50,68701,50)):
    raise ValueError(f"Missing EIC rows: {sorted(set(range(50,68701,50))-credits.keys())[:10]}")
target = target.with_name("EarnedCredit2025.csv")
content = "".join(",".join(map(str,credits[key]))+"\n" for key in sorted(credits))
if "--check" in sys.argv:
    if target.read_text(encoding="ascii") != content:
        raise ValueError("Unreviewed EIC table differences")
else:
    target.write_text(content,encoding="ascii",newline="\n")
print("Verified",len(credits)*8,"EIC amounts")
