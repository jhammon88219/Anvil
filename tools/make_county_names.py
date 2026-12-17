"""Generate Anvil.Core/Assets/county-names.txt - the name of every US county by its NWS code, for CountyNames.cs.

WHY: an archived NWS bulletin lists its counties as codes only ("NDC093-" is Stutsman County, North Dakota), and
PastCast's warning header says where the warning is. The county labels file can't be used: it has no codes, and it
leaves the independent cities out.

Source: the same Census county gazetteer as make_county_labels.py (read through it, same cache).

    py -3 tools/make_county_names.py

Output: one line per county, sorted: the state's letters and the county's three digits, a tab, the name.
    ND093<tab>Stutsman

RETIRED holds the codes that bulletins still use, or used, and the 2024 gazetteer no longer has.

REGENERATE, NEVER EDIT the output by hand.
"""

import os

from make_county_labels import label_of, read_lines

OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "Anvil.Core", "Assets", "county-names.txt")

RETIRED = {
    # Connecticut's counties: the Census counts planning regions since 2022, the NWS still warns by county.
    "CT001": "Fairfield", "CT003": "Hartford", "CT005": "Litchfield", "CT007": "Middlesex",
    "CT009": "New Haven", "CT011": "New London", "CT013": "Tolland", "CT015": "Windham",
    # Renamed Oglala Lakota (SD102) in 2015.
    "SD113": "Shannon",
    # Part of Bedford County since 2013.
    "VA515": "City of Bedford",
}


def name_of(name):
    # "Richmond city" -> "City of Richmond", as the NWS writes it: Virginia has a Richmond County too.
    return "City of " + name[: -len(" city")] if name.endswith(" city") else label_of(name)


def main():
    lines = read_lines(None)
    col = {h.strip(): i for i, h in enumerate(lines[0].split("\t"))}
    names = dict(RETIRED)
    for line in lines[1:]:
        c = [v.strip() for v in line.split("\t")]
        if len(c) >= len(col):
            names[c[col["USPS"]] + c[col["GEOID"]][2:]] = name_of(c[col["NAME"]])
    with open(OUT, "w", encoding="utf-8", newline="\n") as f:
        for code in sorted(names):
            f.write(f"{code}\t{names[code]}\n")
    print(f"wrote {len(names)} counties -> {os.path.normpath(OUT)}")


if __name__ == "__main__":
    main()
