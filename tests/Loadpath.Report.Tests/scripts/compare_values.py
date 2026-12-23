"""Compares the formula cells of two workbooks. Needs nothing but Python.

    compare_values.py strip report.xlsx copy.xlsx        copies a workbook without the stored values of its formulas
    compare_values.py compare report.xlsx other.xlsx     fails if a formula cell differs, is empty or holds an error
"""

import math
import posixpath
import re
import sys
import xml.etree.ElementTree as ET
import zipfile

MAIN = "{http://schemas.openxmlformats.org/spreadsheetml/2006/main}"
RELATIONSHIP = "{http://schemas.openxmlformats.org/officeDocument/2006/relationships}id"
RELATIVE = 1e-9
ABSOLUTE = 1e-12
SHOWN = 20


def sheets(book):
    """Names of the sheets and the parts they are in."""
    relationships = ET.fromstring(book.read("xl/_rels/workbook.xml.rels"))
    targets = {r.get("Id"): posixpath.normpath(posixpath.join("xl", r.get("Target"))) for r in relationships}
    for sheet in ET.fromstring(book.read("xl/workbook.xml")).iter(MAIN + "sheet"):
        yield sheet.get("name"), targets[sheet.get(RELATIONSHIP)].lstrip("/")


def plain(text):
    """Undoes the escapes for characters that XML cannot hold."""
    return re.sub("_x([0-9A-Fa-f]{4})_", lambda m: chr(int(m.group(1), 16)), text)


def text_of(element):
    """The text of a string item, without phonetic hints."""
    parts = element.findall(MAIN + "t") + element.findall(f"{MAIN}r/{MAIN}t")
    return plain("".join(part.text or "" for part in parts))


def read(path):
    """All cells with a value or formula: {(sheet, address): (has a formula, value)}."""
    cells = {}
    with zipfile.ZipFile(path) as book:
        shared = []
        if "xl/sharedStrings.xml" in book.namelist():
            shared = [text_of(item) for item in ET.fromstring(book.read("xl/sharedStrings.xml")).findall(MAIN + "si")]
        for name, part in sheets(book):
            for cell in ET.fromstring(book.read(part)).iter(MAIN + "c"):
                formula = cell.find(MAIN + "f") is not None
                value = value_of(cell, shared)
                if formula or value is not None:
                    cells[name, cell.get("r")] = (formula, value)
    return cells


def value_of(cell, shared):
    kind = cell.get("t", "n")
    if kind == "inlineStr":
        return text_of(cell.find(MAIN + "is"))
    stored = cell.find(MAIN + "v")
    if stored is None:
        return None
    text = stored.text or ""
    if kind == "s":
        return shared[int(text)]
    if kind == "str":
        return plain(text)
    if kind == "b":
        return text == "1"
    if kind == "e":
        return Error(text)
    return float(text) if text else None


class Error(str):
    """An error value such as #DIV/0!."""


def strip(source, target):
    with zipfile.ZipFile(source) as old, zipfile.ZipFile(target, "w", zipfile.ZIP_DEFLATED) as new:
        parts = {part for _, part in sheets(old)}
        for name in old.namelist():
            content = old.read(name)
            if name in parts:
                content = re.sub(rb"(</f>)(?:<v>[^<]*</v>|<v ?/>)", rb"\1", content)
                content = re.sub(rb'(<c [^>]*?) t="[a-z]+"([^>]*><f)', rb"\1\2", content)
                if any(c.find(MAIN + "f") is not None and c.find(MAIN + "v") is not None for c in ET.fromstring(content).iter(MAIN + "c")):
                    sys.exit(f"{source}: a stored value could not be taken out of {name}.")
            new.writestr(name, content)


def problem(expected, actual):
    """What is wrong with a value, or None."""
    if isinstance(expected, Error):
        return f"the report itself holds {expected}"
    if expected is None:
        return "the report holds no value for this formula"
    if isinstance(actual, Error):
        return f"{actual} instead of {expected!r}"
    if actual is None:
        # An empty text is not always written.
        return None if expected == "" else f"no value instead of {expected!r}"
    if isinstance(expected, float) and isinstance(actual, float):
        close = math.isclose(expected, actual, rel_tol=RELATIVE, abs_tol=ABSOLUTE)
        return None if close else f"{actual!r} instead of {expected!r}"
    return None if type(expected) is type(actual) and expected == actual else f"{actual!r} instead of {expected!r}"


def compare(report, other):
    expected, actual = read(report), read(other)
    formulas = {place: value for place, (formula, value) in expected.items() if formula}
    if not formulas:
        sys.exit(f"{report}: there is no formula in it.")
    problems = []
    for place, value in formulas.items():
        formula, found = actual.get(place, (False, None))
        what = problem(value, found) if formula else "the formula is gone"
        if what:
            problems.append((place, what))
    problems += [(place, f"error value {value}") for place, (_, value) in actual.items() if isinstance(value, Error) and place not in formulas]
    for (sheet, address), what in problems[:SHOWN]:
        print(f"{report}: {sheet}!{address}: {what}")
    print(f"{report}: {len(formulas)} formulas, {len(problems)} wrong")
    return 1 if problems else 0


def main():
    if len(sys.argv) != 4 or sys.argv[1] not in ("strip", "compare"):
        sys.exit(__doc__)
    sys.exit((strip if sys.argv[1] == "strip" else compare)(sys.argv[2], sys.argv[3]))


if __name__ == "__main__":
    main()
