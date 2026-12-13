"""Prepare or compare local, public rule data. This tool never promotes an edition."""
import argparse
import json
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
SOURCE = ROOT / "src" / "CSweet.Agent.Finance.TaxPrep" / "Rules"


def unique(items):
    result = dict(items)
    if len(result) != len(items):
        raise ValueError("Duplicate rule key")
    return result


def read(path):
    return json.loads(path.read_text(encoding="utf-8"), object_pairs_hook=unique)


def changes(a, b, path=""):
    if isinstance(a, dict) and isinstance(b, dict):
        for key in sorted(a.keys() | b.keys()):
            label = f"{path}.{key}" if path else key
            if key not in a or key not in b:
                yield label, "added" if key in b else "removed"
            else:
                yield from changes(a[key], b[key], label)
    elif a != b:
        yield path, f"{a} -> {b}"


def stage(base, year):
    if year != base["Year"] + 1 or (SOURCE / f"{year}.json").exists():
        raise ValueError("Choose the next unpublished year")
    folder = ROOT / "artifacts" / "rule-review" / str(year)
    folder.mkdir(parents=True, exist_ok=False)
    draft = {**base, "Year": year, "Revision": 1, "Stage": "candidate", "Sources": []}
    if draft.get("California"):
        draft["California"] = {**draft["California"], "TableSha256": ""}
    (folder / f"{year}.json").write_text(json.dumps(draft, indent=2) + "\n", encoding="utf-8")
    checklist = [f"# {year} rule review", "",
                 f"Copied values from {base['Year']} are unverified. Record the current authority and test cases for each item.",
                 "", "- [ ] Check status rules, new programs and retired forms.",
                 "- [ ] Replace sources, table pins and the annual form field profile.",
                 "- [ ] Verify both sides of every changed threshold and test prior years.",
                 "- [ ] Check special calculations, including recapture, alternative taxes and apportionment."]
    for name in ["Federal", "Payroll", "Family", "Deductions", "California", "Resident", "Corporate"]:
        if not base.get(name):
            continue
        for item in sorted(base[name]):
            checklist.append(f"- [ ] {name} / {item}")
    (folder / "review.md").write_text("\n".join(checklist) + "\n", encoding="utf-8")
    print(f"Candidate only. Review {folder}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("operation", choices=["stage", "compare"])
    parser.add_argument("base", type=int)
    parser.add_argument("target", help="Next year for stage, or candidate JSON file for compare")
    args = parser.parse_args()
    prior = read(SOURCE / f"{args.base}.json")
    if prior["Year"] != args.base or prior["Stage"] != "review":
        raise ValueError("Expected a reviewed base edition")
    if args.operation == "stage":
        stage(prior, int(args.target))
    else:
        for key, change in changes(prior, read(Path(args.target))):
            print(f"{key}   {change}")


if __name__ == "__main__":
    main()
