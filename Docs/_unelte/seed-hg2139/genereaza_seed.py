"""Genereaza seed-ul catalogului HG 2139/2004 (02.15 M1 3.4) din forma consolidata publicata pe legislatie.just.ro.

Rulare (din radacina depozitului):
    curl -sSL -A "Mozilla/5.0" -o hg2139.html https://legislatie.just.ro/Public/DetaliiDocument/58613
    python -I Docs/_unelte/seed-hg2139/genereaza_seed.py hg2139.html \
        src/Modules/FixedAssets/Erp.FixedAssets.Infrastructure/Database/Seed/04_AssetClassification.sql

Reguli (decizia M1-15 din specificatie):
- tabelul catalogului e intre titlul „Grupa 1. CONSTRUCTII” si anexa „DICTIONAR”; nota de modificare de la final nu face parte din el;
- un rand cu cod are durata „min-max” la final sau nu are (nod de grupare); un nod cu durata se poate alege pe fisa chiar daca are copii
  (de exemplu 1.1.1 „Cladiri industriale in afara de ...” 40-60, cu exceptiile 1.1.1.1 si 1.1.1.2);
- variantele „a) mediu ...”, „b) ...” de sub un cod fara durata devin coduri copil `<cod>.a`, `<cod>.b`;
- categoria fiscala (3.6): 1 Constructii (grupa 1); 2 echipamente tehnologice (subgrupa 2.1) si calculatoare (clasa 2.2.9);
  3 celelalte. Categoria 4 (neamortizabile) nu apare in catalog.
Verificari: arbore complet (fiecare cod are parinte), coduri unice, min <= max, cel putin o durata pe fiecare ramura.
"""

import html
import re
import sys

SOURCE = "HG 2139/2004, forma consolidată (HG 1.496/2008)"
GROUPS = {
    "1": "Construcții",
    "2": "Instalații tehnice, mijloace de transport, animale și plantații",
    "3": "Mobilier, aparatură birotică, sisteme de protecție a valorilor umane și materiale și alte active corporale",
}


def text_lines(path):
    raw = open(path, encoding="utf-8", errors="replace").read()
    raw = re.sub(r"(?is)<(script|style).*?</\1>", "", raw)
    raw = re.sub(r"(?i)<br\s*/?>|</p>|</tr>|</div>|</li>", "\n", raw)
    raw = re.sub(r"(?i)</td>", "\t", raw)
    raw = re.sub(r"<[^>]+>", "", raw)
    raw = html.unescape(raw)
    lines = [re.sub(r"[  \t]+", " ", line).strip() for line in raw.split("\n")]
    return [line for line in lines if line]


CODE = re.compile(r"^(\d+(?:\.\d+)*)\.?\s+(.*)$")
LIFE = re.compile(r"^(.*?)\s*(\d+)\s*-\s*(\d+)\s*$")
INNER_LIFE = re.compile(r"\s(\d{1,2})-(\d{1,2})\s")
VARIANT = re.compile(r"^([a-z])\)\s*(.*)$")


def parse(lines):
    start = next(i for i, l in enumerate(lines) if l.upper().startswith("GRUPA 1. CONSTRUC"))
    end = next(i for i in range(start, len(lines)) if lines[i].upper().startswith("DICȚIONAR") or lines[i].upper().startswith("DICTIONAR"))
    rows, last = [], None
    for line in lines[start:end]:
        if line.upper().startswith("GRUPA ") or line.startswith("(la ") or line.startswith("Tabelul ") or line in (")", "...", "... ...", "+") or line.startswith("ANEX"):
            continue
        m = CODE.match(line)
        variant = VARIANT.match(line)
        if m:
            code, rest = m.group(1), m.group(2)
        elif variant and last is not None:
            code, rest = f"{last}.{variant.group(1)}", variant.group(2)
        else:
            raise ValueError(f"Rând neinterpretat în catalog: {line!r}")
        life = LIFE.match(rest)
        name, lo, hi = (life.group(1), int(life.group(2)), int(life.group(3))) if life else (rest, None, None)
        inner = None if life else INNER_LIFE.search(rest)
        if inner:
            # Celula duratei e pusa in mijlocul denumirii in pagina (2.5 „... animale 20-30 si plantatii ...”).
            name, lo, hi = rest[:inner.start()] + " " + rest[inner.end():], int(inner.group(1)), int(inner.group(2))
        name = name.strip().rstrip(":;.,").strip()
        name = re.sub(r"^-\s*", "", name)
        if m:
            last = code
        rows.append((code, name, lo, hi))
    return rows


def fiscal_category(code):
    if code.startswith("1"):
        return 1
    if code == "2.1" or code.startswith("2.1.") or code == "2.2.9" or code.startswith("2.2.9."):
        return 2
    return 3


def check(rows):
    codes = [r[0] for r in rows]
    if len(codes) != len(set(codes)):
        dup = sorted({c for c in codes if codes.count(c) > 1})
        raise ValueError(f"Coduri duble: {dup}")
    known = set(codes) | set(GROUPS)
    for code, name, lo, hi in rows:
        parent = code.rsplit(".", 1)[0]
        if parent not in known:
            raise ValueError(f"Codul {code} nu are părinte ({parent}).")
        if lo is not None and lo > hi:
            raise ValueError(f"Durata inversată la {code}.")
        if not name:
            raise ValueError(f"Denumire lipsă la {code}.")
    with_life = {r[0] for r in rows if r[2] is not None}
    for code in codes:
        children = [c for c in codes if c.startswith(code + ".")]
        if code not in with_life and not any(c in with_life for c in children):
            raise ValueError(f"Ramura {code} nu are nicio durată.")


def sql_text(value):
    return "N'" + value.replace("'", "''") + "'"


def emit(rows, out):
    values = [(g, name, None, None) for g, name in GROUPS.items()] + rows
    body = []
    for code, name, lo, hi in values:
        level = code.count(".") + 1
        lo_sql = "NULL" if lo is None else f"{lo}.00"
        hi_sql = "NULL" if hi is None else f"{hi}.00"
        body.append(f"    ('{code}', {level}, {sql_text(name)}, {lo_sql}, {hi_sql}, {fiscal_category(code)})")
    with open(out, "w", encoding="utf-8", newline="\n") as f:
        f.write(
            "-- Catalogul HG 2139/2004 (02.15 M1 3.4), generat cu Docs/_unelte/seed-hg2139/genereaza_seed.py din forma consolidata publicata pe\n"
            "-- legislatie.just.ro (DetaliiDocument/58613, cu modificarile HG 1.496/2008; verificat la 08.12.2026). Nu se editeaza de mana.\n"
            "-- Doar insereaza (MIG-06): denumirile schimbate de client raman. Parintele se leaga dupa cod; ValidFrom = 01.01.2005.\n"
            "SET NOCOUNT ON;\nSET XACT_ABORT ON;\n\n"
            "DECLARE @Rows fa.AssetClassificationSeedList;\n"
            "INSERT INTO @Rows (Code, [Level], Name, MinLifeYears, MaxLifeYears, FiscalCategory) VALUES\n"
        )
        f.write(",\n".join(body))
        f.write(f";\n\nEXEC fa.usp_AssetClassification_SeedMerge @Rows = @Rows, @ValidFrom = '2005-01-01', @Source = {sql_text(SOURCE)};\n")


def main():
    if len(sys.argv) != 3:
        sys.exit("Folosire: genereaza_seed.py <pagina.html> <seed.sql>")
    rows = parse(text_lines(sys.argv[1]))
    check(rows)
    emit(rows, sys.argv[2])
    print(f"{len(rows) + len(GROUPS)} noduri, {sum(1 for r in rows if r[2] is not None)} cu durata.")


if __name__ == "__main__":
    main()
