"""Seed-ul nomenclaturii combinate (02.04 A6 3.6): genereaza 43_CnCode_<an>.sql din registrul INS (nomenclatoare.xls) si verifica rezultatul cu
fisierul XML INS al anului (CN_<an>.xml): aceleasi randuri, aceleasi chei si acelasi parinte pentru toate.

Folosire (o data pe an, doar la livrarea unui seed nou; dupa instalare nomenclatorul se actualizeaza din ecranul de import):
    pip install xlrd
    python build/ins-nomenclatoare-seed.py <nomenclatoare.xls> <CN_an.xml> <an> <iesire.sql>

Regulile (cheia gruparilor „@” + CNKEY, parintele din ordinea randurilor si numarul de liniute) sunt aceleasi ca in cititorul aplicatiei,
Erp.Core.Infrastructure/Items/InsNomenclatureReader.cs; testul InsNomenclatureReaderTests compara seed-ul generat cu cititorul.
Termenii de livrare, natura tranzactiei si modurile de transport sunt in migratia 2026.12.122 (le cer cheile straine din Achizitii).
"""
import re
import sys
import xml.etree.ElementTree as ET

import xlrd

NS = {"n": "http://www.intrastat.ro/xml/NomenclaturesSchema"}


def kind(code):
    if not code:
        return 9
    if re.fullmatch("[IVX]+", code):
        return 1
    return {2: 2, 4: 3, 6: 4, 8: 5}[len(code)]


def clean(text):
    return " ".join(str(text).replace("\xa0", " ").split())


def uom(text):
    text = clean(text)
    return None if text in ("", "-") else text


def read_xls(path, year):
    sheet = xlrd.open_workbook(path).sheet_by_name(f"NC8_{year}")
    rows, section, chapter, chapter_group, stack = [], None, None, None, {}
    for r in range(2, sheet.nrows):
        v = sheet.row_values(r)
        cnkey, code = str(v[0]).strip(), str(v[1]).strip()
        if not cnkey:
            continue
        dash = None if v[2] == "" else int(float(v[2]))
        k = kind(code)
        key = code if code else "@" + cnkey
        if k == 1:
            parent, section, chapter, chapter_group = None, key, None, None
        elif k == 2:
            parent, chapter, chapter_group = section, key, None
        elif dash is None:
            parent, chapter_group = chapter, key
        elif dash == 0:
            parent, stack = chapter_group or chapter, {0: key}
        else:
            parent = stack[dash - 1]
            stack = {d: s for d, s in stack.items() if d < dash}
            stack[dash] = key
        rows.append(dict(key=key, code=code or None, kind=k, parent=parent, dash=dash, ro=clean(v[4]), en=clean(v[5]), su=uom(v[6])))
    return rows


def xml_parents(path):
    items = [(i.findtext("n:Code", namespaces=NS), i.findtext("n:parentCode", namespaces=NS)) for i in ET.parse(path).getroot().findall("n:Item", NS)]
    keys, pending = {}, []
    for code, _ in items:
        if code.startswith("@"):
            pending.append(code)
            continue
        for i, g in enumerate(pending):
            keys[g] = "@" + code.ljust(10, "0") + "%02d" % (10 * (i + 1))
        pending = []
    return {keys.get(c, c): (keys.get(p, p) if p else None) for c, p in items}


def q(value):
    return "NULL" if value is None else "N'" + value.replace("'", "''") + "'"


def main(xls_path, xml_path, year, out_path):
    rows = read_xls(xls_path, year)
    parents = xml_parents(xml_path)
    xls_parents = {r["key"]: r["parent"] for r in rows}
    if xls_parents != parents:
        raise SystemExit("XLS si XML difera ca randuri sau parinti")
    nc8 = sum(1 for r in rows if r["kind"] == 5)
    with open(out_path, "w", encoding="utf-8", newline="\n") as f:
        f.write(f"""-- Nomenclatura combinata {year} (02.04 A6 3.6): {len(rows)} de randuri, dintre care {nc8} coduri NC8, din registrul INS, verificata cu
-- CN_{year}.xml. Generat cu build/ins-nomenclatoare-seed.py; nu se editeaza de mana. Doar randurile lipsa se adauga (MIG-06): dupa
-- instalare, nomenclatorul se actualizeaza din ecranul de import INS, iar seed-ul nu suprascrie ce a schimbat importul.
SET NOCOUNT ON;
SET XACT_ABORT ON;

CREATE TABLE #CnCode (
    [Key]            varchar(16)    COLLATE DATABASE_DEFAULT NOT NULL PRIMARY KEY,
    Code             varchar(10)    COLLATE DATABASE_DEFAULT NULL,
    Kind             tinyint        NOT NULL,
    ParentKey        varchar(16)    COLLATE DATABASE_DEFAULT NULL,
    DashLevel        tinyint        NULL,
    SortOrder        int            NOT NULL,
    NameRo           nvarchar(1000) COLLATE DATABASE_DEFAULT NOT NULL,
    NameEn           nvarchar(1000) COLLATE DATABASE_DEFAULT NOT NULL,
    SupplementaryUom nvarchar(20)   COLLATE DATABASE_DEFAULT NULL
);
""")
        for start in range(0, len(rows), 1000):
            f.write("\nINSERT INTO #CnCode ([Key], Code, Kind, ParentKey, DashLevel, SortOrder, NameRo, NameEn, SupplementaryUom) VALUES\n")
            chunk = rows[start:start + 1000]
            lines = []
            for i, r in enumerate(chunk, start + 1):
                code = "NULL" if r["code"] is None else f"'{r['code']}'"
                parent = "NULL" if r["parent"] is None else f"'{r['parent']}'"
                dash = "NULL" if r["dash"] is None else str(r["dash"])
                lines.append(f"('{r['key']}',{code},{r['kind']},{parent},{dash},{i},{q(r['ro'])},{q(r['en'])},{q(r['su'])})")
            f.write(",\n".join(lines) + ";\n")
        f.write(f"""
INSERT INTO core.CnCode ([Key], Code, Kind, ParentKey, DashLevel, SortOrder, NameRo, NameEn, SupplementaryUom, ValidFrom, SourceVersion)
SELECT s.[Key], s.Code, s.Kind, s.ParentKey, s.DashLevel, s.SortOrder, s.NameRo, s.NameEn, s.SupplementaryUom, '{year}-01-01', {year}
FROM #CnCode AS s
WHERE NOT EXISTS (SELECT 1 FROM core.CnCode AS c WHERE c.[Key] = s.[Key])
  AND NOT EXISTS (SELECT 1 FROM core.CnCode AS c WHERE c.Code = s.Code);

DROP TABLE #CnCode;
""")
    print(f"{len(rows)} randuri, {nc8} coduri NC8 -> {out_path}")


if __name__ == "__main__":
    main(sys.argv[1], sys.argv[2], int(sys.argv[3]), sys.argv[4])
