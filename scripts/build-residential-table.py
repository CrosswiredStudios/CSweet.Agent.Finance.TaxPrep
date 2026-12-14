"""Reproduce the reviewed transcription of IRS Publication 946 (2025), p. 73.
Table A-6 is outlined artwork. Rates are thousandths of a percent, by service month.
"""
import hashlib
from pathlib import Path
import sys

pdf = Path(sys.argv[1]).read_bytes()
if hashlib.sha256(pdf).hexdigest() != "07fadfb2a6ee34767d77b9a2d3a28413c4afa2d0bd2f0488fd6a4b1b9b5904c4":
    raise ValueError("Review IRS Publication 946 (2025) before changing Table A-6")

rates = [[3485, 3182, 2879, 2576, 2273, 1970, 1667, 1364, 1061, 758, 455, 152]]
rates.extend([[3636] * 12 for _ in range(2, 10)])
for year in range(10, 28):
    # Years 10 and 12 share the same pattern. Year 11 is uniform.
    rates.append([3636 + int(year % 2 == 0)] * 6 + [3636 + int(year >= 13 and year % 2 == 1)] * 6)
rates.append([1970, 2273, 2576, 2879, 3182, 3485] + [3636] * 6)
rates.append([0] * 6 + [152, 455, 758, 1061, 1364, 1667])
# Preserve printed precision. July through December sum to 99.999%, not 100%.
if len(rates) != 29 or list(map(sum, zip(*rates))) != [100000] * 6 + [99999] * 6:
    raise ValueError("Check the 12 service month columns")
csv = "".join(",".join(map(str, [year, *row])) + "\n" for year, row in enumerate(rates, 1))
target = Path(__file__).resolve().parents[1] / "src/CSweet.Agent.Finance.TaxPrep/ResidentialTable2025.csv"
if "--check" in sys.argv:
    if target.read_text(encoding="ascii") != csv:
        raise ValueError("Unreviewed Table A-6 differences")
else:
    target.write_text(csv, encoding="ascii", newline="\n")
print("Verified 29 years of residential rates", hashlib.sha256(csv.encode("ascii")).hexdigest().upper())
