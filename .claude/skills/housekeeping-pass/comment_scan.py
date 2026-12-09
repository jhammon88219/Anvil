"""Find and fix non-ASCII glyphs and drawn diagrams in COMMENTS only (never strings or UI text).

Usage:
  py -3 comment_scan.py report  <repo> [--only PATHPREFIX ...] [--exclude LISTFILE] [--blocks OUT.json]
  py -3 comment_scan.py fix     <repo> [--only PATHPREFIX ...] [--exclude LISTFILE]
  py -3 comment_scan.py apply   <repo> BLOCKS.json NEW.txt

report : counts comment lines with glyphs, lists characters with no mapping, finds diagram blocks
         (2+ drawn lines in one comment) and with --blocks writes them (with the whole comment) for rewriting.
fix    : replaces mapped glyphs in comments, skipping lines inside diagram blocks (rewrite those first).
apply  : NEW.txt holds "=== <id> ===" sections; each replaces block <id>'s WHOLE comment text (the part
         between the comment markers for XAML / block comments, or the run of // lines). The file must be
         unchanged since the report (checked by hash).
--exclude : a text file of repo-relative paths (one per line) that are left alone, e.g. the radar engine fence.
Lexing: C# (strings, verbatim, raw, interpolated holes, char literals), Python (# comments; strings skipped),
XML/XAML/csproj (<!-- -->). Only text inside comment spans is ever changed.
"""
import hashlib
import json
import os
import re
import sys
import unicodedata

SRC_EXTS = {".cs", ".xaml", ".hlsl", ".py", ".csproj", ".props", ".targets"}
SKIP_DIRS = {"bin", "obj", "Archive", ".vs", ".git", "node_modules", "__pycache__", "TestResults"}
SKIP_FILE_RE = re.compile(r"(\.g\.cs|\.g\.i\.cs|\.Designer\.cs)$", re.I)

MAP = {
    "—": "-", "–": "-", "−": "-", "‐": "-", "‑": "-",
    "→": "->", "←": "<-", "↔": "<->", "⇄": "<->", "⇆": "<->", "⇒": "=>",
    "↑": "up", "↓": "down", "↵": "Enter",
    "…": "...", "×": "x", "✕": "x", "✖": "x",
    "°": " deg", "≈": "~", "§": "section ", "•": "-", "·": ",",
    "≤": "<=", "≥": ">=", "≠": "!=", "±": "+/-", "µ": "u", "μ": "u",
    "‘": "'", "’": "'", "“": '"', "”": '"', " ": " ", " ": " ", " ": " ",
    "‹": "<", "›": ">", "«": "<<", "»": ">>", "˅": "v", "⌄": "v", "⌃": "^",
    "²": "^2", "³": "^3", "½": "1/2", "¼": "1/4", "¾": "3/4",
    "π": "pi", "Δ": "delta", "θ": "theta", "φ": "phi", "λ": "lambda", "σ": "sigma",
    "α": "alpha", "β": "beta", "γ": "gamma", "ρ": "rho", "ω": "omega", "δ": "delta",
    "√": "sqrt", "∞": "infinity", "′": "'", "″": '"',
    "✓": "tick", "✔": "tick", "✅": "OK:", "❌": "NO:",
    "●": "dot", "○": "circle", "◌": "circle", "■": "square", "□": "square",
    "◆": "diamond", "◇": "diamond", "▶": "play", "▲": "up", "▼": "down",
    "▸": ">", "◂": "<", "▾": "v", "▴": "^", "▬": "bar", "▮": "bar",
    "★": "star", "☆": "star",
    "⚠": "Important:", "⭐": "Note:", "⛔": "STOP:", "️": "", "​": "", "‍": "",
    "Φ": "Phi", "Σ": "Sigma", "÷": "/", "∈": "in", "≡": "menu", "⋮": "more", "˄": "^",
    "↗": "->", "↕": "up/down", "↺": "undo", "⟲": "undo", "⟳": "refresh", "⌂": "home",
    "☐": "unticked box", "☑": "ticked box", "◎": "target", "◍": "circle", "◗": "half circle",
    "⊞": "grid", "⏻": "power", "⛰": "terrain", "⚒": "tools", "✈": "airplane", "⚗": "lab",
    "⌕": "search", "⌸": "box", "📅": "calendar", "🕓": "clock", "📁": "folder",
    "⁘": "dots", "⁙": "dots", "⁚": "dots",
}
# box drawing -> ASCII (only used on single divider lines; real diagrams are rewritten by hand)
for c in range(0x2500, 0x2580):
    ch = chr(c)
    name = unicodedata.name(ch, "")
    if "HORIZONTAL" in name and "VERTICAL" not in name:
        MAP[ch] = "="if "DOUBLE" in name else "-"
    elif "VERTICAL" in name and "HORIZONTAL" not in name and ("AND" not in name):
        MAP[ch] = "|"
    elif "DIAGONAL" in name:
        MAP[ch] = "/" if "UPPER RIGHT" in name else "\\"
    else:
        MAP[ch] = "+"
for c in range(0x2580, 0x25A0):
    MAP[chr(c)] = "#"
for c in range(0x25A0, 0x2600):  # geometric shapes not named above (small squares, rectangles...)
    MAP.setdefault(chr(c), "square" if "SQUARE" in unicodedata.name(chr(c), "") else "shape")

ART_CHAR = re.compile(r"[─-▟]")
# ASCII art: a box edge (+---+, "+ Title ---+"), a box side line (starts AND ends with | or +), three bars in a row,
# a ruler line, or a slider sketch (----dot----). A box's inside lines count too, or a tall box reads as two lone edges.
ASCII_ART = re.compile(
    r"([+|][-=]{3,}[+|])|([-=]{3,}\+)|(\+-\s)|(\|[^|\n]{1,}\|[^|\n]*\|)|(^\s*[|+][-=+| ]{4,}$)"
    r"|(^\s*[|+]\s.*\s[|+]\s*$)|(^\s*[|+]\s.*\s[|+]\s{2,})|(-{4,}\s*(dot|o|O)\s*-{4,})"
    r"|(\S\s{6,}<-\s)")  # a mock-up's annotation column: "3:42 PM          <- digits 40 SemiLight"


def rel(repo, p):
    return os.path.relpath(p, repo).replace("\\", "/")


def files(repo, only, exclude):
    for dp, dn, fn in os.walk(repo):
        dn[:] = [d for d in dn if d not in SKIP_DIRS and not d.startswith(".") and not (dp == repo and d == "docs")]
        for f in fn:
            if os.path.splitext(f)[1].lower() not in SRC_EXTS or SKIP_FILE_RE.search(f):
                continue
            p = os.path.join(dp, f)
            r = rel(repo, p)
            if only and not any(r.startswith(o) for o in only):
                continue
            if r in exclude:
                continue
            yield p, r


# ---------- lexers: return a list of (start, end) comment spans ----------

def cs_spans(t):
    spans = []
    n = len(t)

    def code(i, in_hole):
        depth = 0
        while i < n:
            c = t[i]
            if t.startswith("//", i):
                j = t.find("\n", i)
                j = n if j < 0 else j
                spans.append((i, j))
                i = j
            elif t.startswith("/*", i):
                j = t.find("*/", i + 2)
                j = n if j < 0 else j + 2
                spans.append((i, j))
                i = j
            elif c in "$@\"":
                m = re.match(r'(\$*)(@?)(\$*)("+)', t[i:i + 12])
                if not m or (not m.group(4)):
                    i += 1
                    continue
                dollars = len(m.group(1)) + len(m.group(3))
                verbatim = bool(m.group(2))
                quotes = len(m.group(4))
                start = i + m.end()
                if quotes >= 3:
                    close = '"' * quotes
                    j = t.find(close, start)
                    i = n if j < 0 else j + quotes
                elif quotes == 2 and not verbatim:
                    i = start  # empty string ""
                else:
                    i = string_body(start, verbatim, dollars > 0)
            elif c == "'":
                j = i + 1
                if j < n and t[j] == "\\":
                    j += 2
                while j < n and t[j] != "'" and t[j] != "\n":
                    j += 1
                i = j + 1
            elif in_hole and c == "{":
                depth += 1
                i += 1
            elif in_hole and c == "}":
                if depth == 0:
                    return i + 1
                depth -= 1
                i += 1
            else:
                i += 1
        return n

    def string_body(i, verbatim, interp):
        while i < n:
            c = t[i]
            if verbatim:
                if c == '"':
                    if i + 1 < n and t[i + 1] == '"':
                        i += 2
                        continue
                    return i + 1
            else:
                if c == "\\":
                    i += 2
                    continue
                if c == '"':
                    return i + 1
                if c == "\n":
                    return i + 1
            if interp and c == "{":
                if i + 1 < n and t[i + 1] == "{":
                    i += 2
                    continue
                i = code(i + 1, True)
                continue
            i += 1
        return n

    code(0, False)
    return spans


def py_spans(t):
    spans = []
    n = len(t)
    i = 0
    while i < n:
        c = t[i]
        if c == "#":
            j = t.find("\n", i)
            j = n if j < 0 else j
            spans.append((i, j))
            i = j
        elif c in "\"'":
            q3 = t[i:i + 3]
            if q3 in ('"""', "'''"):
                j = t.find(q3, i + 3)
                i = n if j < 0 else j + 3
            else:
                j = i + 1
                while j < n and t[j] != c and t[j] != "\n":
                    j += 2 if t[j] == "\\" else 1
                i = j + 1
        else:
            i += 1
    return spans


def xml_spans(t):
    return [(m.start(), m.end()) for m in re.finditer(r"<!--.*?-->", t, re.S)]


def spans_for(path, text):
    ext = os.path.splitext(path)[1].lower()
    if ext in (".cs", ".hlsl"):
        return cs_spans(text)
    if ext == ".py":
        return py_spans(text)
    return xml_spans(text)


# ---------- comment units: a block comment, or a run of consecutive line comments ----------

def units(path, text):
    """Merge consecutive single-line comment spans (only whitespace/newline between) into one unit."""
    out = []
    for s, e in spans_for(path, text):
        if out:
            ps, pe = out[-1]
            gap = text[pe:s]
            if gap.strip() == "" and gap.count("\n") == 1 and not text.startswith(("/*", "<!--"), s) \
                    and not text.startswith(("/*", "<!--"), ps):
                out[-1] = (ps, e)
                continue
        out.append((s, e))
    return out


def is_art(line):
    body = re.sub(r"^\s*(///?|#|\*|<!--)?", "", line)
    if len(ART_CHAR.findall(body)) >= 2:
        return True
    return bool(ASCII_ART.search(body))


def diagram_lines(unit_text):
    """Indexes of lines in this comment unit that belong to a diagram (2+ art lines, gaps of 1 allowed)."""
    lines = unit_text.split("\n")
    art = [is_art(l) for l in lines]
    idx = [k for k, a in enumerate(art) if a]
    blocks, cur = [], []
    for k in idx:
        if cur and k - cur[-1] > 2:
            blocks.append(cur)
            cur = []
        cur.append(k)
    if cur:
        blocks.append(cur)
    keep = set()
    for b in blocks:
        if len(b) >= 2:
            keep.update(range(b[0], b[-1] + 1))
    return keep


def read(p):
    with open(p, "rb") as f:
        raw = f.read()
    bom = raw.startswith(b"\xef\xbb\xbf")
    text = raw[3:].decode("utf-8") if bom else raw.decode("utf-8")
    return text, bom


def write(p, text, bom):
    data = text.encode("utf-8")
    with open(p, "wb") as f:
        f.write((b"\xef\xbb\xbf" if bom else b"") + data)


def ascii_of(s):
    out = []
    for k, ch in enumerate(s):
        if ord(ch) < 128:
            out.append(ch)
        elif ch in MAP:
            rep = MAP[ch]
            if ch == "°" and not (k > 0 and s[k - 1].isdigit()):
                rep = "deg"
            if ch == "·":
                # "a · b" -> "a, b" ; "a·b" -> "a, b"
                if out and out[-1] == " ":
                    out.pop()
                rep = ","
                if k + 1 < len(s) and s[k + 1] != " ":
                    rep = ", "
            out.append(rep)
        else:
            d = unicodedata.normalize("NFKD", ch).encode("ascii", "ignore").decode()
            out.append(d if d else ch)
    return "".join(out)


def parse_args(argv):
    only, exclude, blocks = [], set(), None
    rest = []
    k = 0
    while k < len(argv):
        a = argv[k]
        if a == "--only":
            only.append(argv[k + 1]); k += 2
        elif a == "--exclude":
            exclude = {l.strip().replace("\\", "/") for l in open(argv[k + 1], encoding="utf-8") if l.strip()}; k += 2
        elif a == "--blocks":
            blocks = argv[k + 1]; k += 2
        else:
            rest.append(a); k += 1
    return rest, only, exclude, blocks


def main():
    mode = sys.argv[1]
    rest, only, exclude, blocks_out = parse_args(sys.argv[2:])
    repo = os.path.abspath(rest[0])

    if mode == "apply":
        blocks = {b["id"]: b for b in json.load(open(rest[1], encoding="utf-8"))}
        new = open(rest[2], encoding="utf-8-sig").read()  # -sig: a BOM would hide the first "=== id ===" header
        parts = re.split(r"^=== (\d+) ===\n", new, flags=re.M)
        repl = {int(parts[k]): parts[k + 1].rstrip("\n") for k in range(1, len(parts), 2)}
        by_file = {}
        for bid, txt in repl.items():
            by_file.setdefault(blocks[bid]["file"], []).append((blocks[bid], txt))
        for f, items in by_file.items():
            p = os.path.join(repo, f)
            text, bom = read(p)
            for b, txt in sorted(items, key=lambda x: -x[0]["start"]):
                old = text[b["start"]:b["end"]]
                if hashlib.sha1(old.encode()).hexdigest() != b["sha1"]:
                    print(f"CHANGED since report, skipped: {f} block {b['id']}")
                    continue
                if any(ord(c) > 127 for c in txt):
                    print(f"NON-ASCII in replacement, skipped: {f} block {b['id']}")
                    continue
                text = text[:b["start"]] + txt + text[b["end"]:]
            write(p, text, bom)
        print(f"applied {len(repl)} blocks in {len(by_file)} files")
        return

    glyph_lines = 0
    files_hit = set()
    unknown = {}
    blocks = []
    changed_files = 0
    for p, r in files(repo, only, exclude):
        text, bom = read(p)
        us = units(p, text)
        new_text = text
        for s, e in reversed(us):
            ut = text[s:e]
            dl = diagram_lines(ut)
            if dl:
                blocks.append({"id": len(blocks) + 1, "file": r, "start": s, "end": e,
                               "line": text.count("\n", 0, s) + 1,
                               "sha1": hashlib.sha1(ut.encode()).hexdigest(), "text": ut})
            lines = ut.split("\n")
            for k, l in enumerate(lines):
                if any(ord(c) > 127 for c in l):
                    glyph_lines += 1
                    files_hit.add(r)
                    for c in l:
                        if ord(c) > 127 and c not in MAP and not unicodedata.normalize("NFKD", c).encode("ascii", "ignore"):
                            unknown.setdefault(c, []).append(r)
                    if mode == "fix" and k not in dl:
                        lines[k] = ascii_of(l)
            if mode == "fix":
                new_text = new_text[:s] + "\n".join(lines) + new_text[e:]
        if mode == "fix" and new_text != text:
            write(p, new_text, bom)
            changed_files += 1

    blocks.sort(key=lambda b: (b["file"], b["start"]))
    for k, b in enumerate(blocks, 1):
        b["id"] = k
    print(f"comment lines with non-ASCII: {glyph_lines} in {len(files_hit)} files")
    print(f"diagram comments: {len(blocks)} in {len({b['file'] for b in blocks})} files")
    if unknown:
        print("characters with no mapping:")
        for c, fs in sorted(unknown.items(), key=lambda x: -len(x[1])):
            print(f"  U+{ord(c):04X} {unicodedata.name(c, '?')} x{len(fs)} e.g. {fs[0]}")
    if mode == "fix":
        print(f"files changed: {changed_files}")
    if blocks_out:
        with open(blocks_out, "w", encoding="utf-8") as f:
            json.dump(blocks, f, ensure_ascii=False, indent=0)
        txt = os.path.splitext(blocks_out)[0] + ".txt"
        with open(txt, "w", encoding="utf-8") as f:
            for b in blocks:
                f.write(f"=== {b['id']} === {b['file']}:{b['line']}\n{b['text']}\n\n")
        print(f"blocks written: {blocks_out} and {txt}")


if __name__ == "__main__":
    main()
