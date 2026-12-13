"""Seed-urile nomenclatoarelor e-Factura ale Nucleului (02.03 Vanzari V5 3.8, pasul V5.5):

- 09_UneceUnits.sql (inaintea UM, pentru FK_UnitOfMeasure_UneceUnit): codurile de unitate de masura acceptate de EN 16931 (UN/ECE Rec. 20 cu extensia Rec. 21), luate din regula BR-CL-23 a
  schematronului oficial (ConnectingEurope/eInvoicing-EN16931, ubl/schematron/codelist/EN16931-UBL-codes.sch); denumirile romanesti doar pentru
  subsetul uzual (IsCommon), restul raman fara denumire.
- 49_CpvCode_2008.sql: vocabularul comun al achizitiilor publice (Regulamentul (CE) 213/2008), din fisierul oficial cpv_2008_ver_2013.xlsx
  (ted.europa.eu), cu denumirile in romana si engleza.
- 50_PublicHolidays.sql: sarbatorile legale din Romania (Codul muncii art. 139) pe anii ceruti; Pastele si Rusaliile ortodoxe se calculeaza
  (algoritmul Meeus pe calendarul iulian, +13 zile intre 1900 si 2099).

Seed-urile adauga doar randurile lipsa (MIG-06): dupa instalare, nomenclatoarele se intretin din aplicatie.

Folosire (doar la livrarea unui seed nou; fara pachete externe):
    python build/einvoice-nomenclatoare-seed.py <EN16931-UBL-codes.sch> <cpv_2008_ver_2013.xlsx> <an_de_la> <an_pana_la> <folder_seed>
"""
import datetime
import re
import sys
import xml.etree.ElementTree as ET
import zipfile

MAIN = "{http://schemas.openxmlformats.org/spreadsheetml/2006/main}"

# Subsetul uzual (V5 3.8, ~40 de coduri), cu denumirea romaneasca afisata in liste.
COMMON = {
    "H87": "Bucată", "C62": "Unitate", "KGM": "Kilogram", "GRM": "Gram", "TNE": "Tonă", "LTR": "Litru", "MLT": "Mililitru", "MTR": "Metru",
    "CMT": "Centimetru", "MMT": "Milimetru", "KMT": "Kilometru", "MTK": "Metru pătrat", "MTQ": "Metru cub", "KWH": "Kilowatt-oră",
    "MWH": "Megawatt-oră", "HUR": "Oră", "MIN": "Minut", "DAY": "Zi", "WEE": "Săptămână", "MON": "Lună", "ANN": "An", "SET": "Set",
    "PR": "Pereche", "NAR": "Număr de articole", "XBX": "Cutie", "XCT": "Carton", "XCR": "Ladă", "XPX": "Palet", "XPK": "Pachet",
    "XSA": "Sac", "XRO": "Rolă", "XBO": "Sticlă", "XBA": "Butoi", "XBG": "Pungă", "XCN": "Container", "XTU": "Tub", "XBE": "Mănunchi",
    "LS": "Serviciu (sumă forfetară)", "E48": "Unitate de serviciu",
}


def sql(text):
    return "N'" + text.replace("'", "''") + "'" if text is not None else "NULL"


def units(schematron):
    text = open(schematron, encoding="utf-8").read()
    i = text.index('id="BR-CL-23"')
    test = text[text.rindex('test="', 0, i):i]
    codes = re.search(r"contains\('( [^']+ )'", test).group(1).split()
    missing = [c for c in COMMON if c not in codes]
    if missing:
        raise SystemExit(f"Coduri uzuale absente din BR-CL-23: {missing}")
    return codes


def xlsx_rows(path):
    with zipfile.ZipFile(path) as z:
        shared = [("".join(t.text or "" for t in si.iter(MAIN + "t"))) for si in ET.fromstring(z.read("xl/sharedStrings.xml")).iter(MAIN + "si")]
        sheet = ET.fromstring(z.read("xl/worksheets/sheet1.xml"))
        for row in sheet.iter(MAIN + "row"):
            cells = {}
            for c in row.iter(MAIN + "c"):
                col = re.match(r"[A-Z]+", c.get("r")).group(0)
                v = c.find(MAIN + "v")
                if v is None:
                    continue
                cells[col] = shared[int(v.text)] if c.get("t") == "s" else v.text
            yield cells


def cpv(path):
    rows = list(xlsx_rows(path))
    header = rows[0]
    col = {v: k for k, v in header.items()}
    result = []
    for r in rows[1:]:
        code = (r.get(col["CODE"]) or "").strip()
        if not re.fullmatch(r"\d{8}-\d", code):
            raise SystemExit(f"Cod CPV neasteptat: {code!r}")
        digits = code[:8].rstrip("0")
        level = max(1, len(digits) - 1)  # 1 diviziune (XX000000), 2 grupa, 3 clasa, 4 categorie, 5+ subdiviziuni
        result.append((code, level, " ".join(r[col["RO"]].split()), " ".join(r[col["EN"]].split())))
    return result


def orthodox_easter(year):
    a, b, c = year % 4, year % 7, year % 19
    d = (19 * c + 15) % 30
    e = (2 * a + 4 * b - d + 34) % 7
    month, day = divmod(d + e + 114, 31)
    return datetime.date(year, month, day + 1) + datetime.timedelta(days=13)


def holidays(first, last):
    for y in range(first, last + 1):
        easter = orthodox_easter(y)
        pentecost = easter + datetime.timedelta(days=49)
        days = [
            (datetime.date(y, 1, 1), "Anul Nou"), (datetime.date(y, 1, 2), "Anul Nou (a doua zi)"), (datetime.date(y, 1, 6), "Botezul Domnului (Boboteaza)"),
            (datetime.date(y, 1, 7), "Sfântul Ioan Botezătorul"), (datetime.date(y, 1, 24), "Ziua Unirii Principatelor Române"),
            (easter - datetime.timedelta(days=2), "Vinerea Mare"), (easter, "Paștele"), (easter + datetime.timedelta(days=1), "Paștele (a doua zi)"),
            (datetime.date(y, 5, 1), "Ziua Muncii"), (datetime.date(y, 6, 1), "Ziua Copilului"), (pentecost, "Rusaliile"),
            (pentecost + datetime.timedelta(days=1), "Rusaliile (a doua zi)"), (datetime.date(y, 8, 15), "Adormirea Maicii Domnului"),
            (datetime.date(y, 11, 30), "Sfântul Andrei"), (datetime.date(y, 12, 1), "Ziua Națională a României"), (datetime.date(y, 12, 25), "Crăciunul"),
            (datetime.date(y, 12, 26), "Crăciunul (a doua zi)"),
        ]
        merged = {}
        for day, name in days:  # 1 iunie poate cadea a doua zi de Rusalii: o singura zi, cu ambele denumiri
            merged[day] = merged[day] + " · " + name if day in merged else name
        yield from sorted(merged.items())


def write_units(codes, out):
    with open(out, "w", encoding="utf-8", newline="\r\n") as f:
        f.write("-- Codurile de unitate de masura ale EN 16931 (UN/ECE Rec. 20 cu Rec. 21; 02.03 V5 3.8): " + str(len(codes)) + " de coduri din regula BR-CL-23\n")
        f.write("-- a schematronului oficial EN16931-UBL-codes.sch. Generat cu build/einvoice-nomenclatoare-seed.py; nu se editeaza de mana.\n")
        f.write("-- Doar randurile lipsa se adauga (MIG-06); subsetul uzual are denumirea romaneasca si IsCommon = 1.\n")
        f.write("SET NOCOUNT ON;\nSET XACT_ABORT ON;\n\n")
        f.write("CREATE TABLE #UneceUnit (Code varchar(3) COLLATE DATABASE_DEFAULT NOT NULL PRIMARY KEY, Name nvarchar(100) COLLATE DATABASE_DEFAULT NULL, IsCommon bit NOT NULL);\n\n")
        for start in range(0, len(codes), 1000):
            chunk = codes[start:start + 1000]
            f.write("INSERT INTO #UneceUnit (Code, Name, IsCommon) VALUES\n")
            f.write(",\n".join(f"('{c}',{sql(COMMON.get(c))},{1 if c in COMMON else 0})" for c in chunk))
            f.write(";\n\n")
        f.write("INSERT INTO core.UneceUnit (Code, Name, IsCommon)\nSELECT s.Code, s.Name, s.IsCommon FROM #UneceUnit AS s\n")
        f.write("WHERE NOT EXISTS (SELECT 1 FROM core.UneceUnit AS u WHERE u.Code = s.Code);\n\n")
        f.write("-- Codurile folosite deja de unitatile de masura raman acceptate (o UM veche cu un cod scos din lista se vede in verificarea locala).\n")
        f.write("INSERT INTO core.UneceUnit (Code, Name, IsCommon)\nSELECT DISTINCT m.UneceCode, NULL, 0 FROM core.UnitOfMeasure AS m\n")
        f.write("WHERE m.UneceCode IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.UneceUnit AS u WHERE u.Code = m.UneceCode);\n\nDROP TABLE #UneceUnit;\n")


def write_cpv(rows, out):
    with open(out, "w", encoding="utf-8", newline="\r\n") as f:
        f.write(f"-- Vocabularul comun al achizitiilor publice CPV 2008 (Regulamentul (CE) 213/2008; 02.03 V5 3.8): {len(rows)} de coduri din fisierul oficial\n")
        f.write("-- cpv_2008_ver_2013.xlsx (ted.europa.eu), denumirile RO si EN. Generat cu build/einvoice-nomenclatoare-seed.py; nu se editeaza de mana.\n")
        f.write("-- Doar randurile lipsa se adauga (MIG-06).\nSET NOCOUNT ON;\nSET XACT_ABORT ON;\n\n")
        f.write("CREATE TABLE #CpvCode (Code varchar(10) COLLATE DATABASE_DEFAULT NOT NULL PRIMARY KEY, [Level] tinyint NOT NULL,\n")
        f.write("    NameRo nvarchar(400) COLLATE DATABASE_DEFAULT NOT NULL, NameEn nvarchar(400) COLLATE DATABASE_DEFAULT NOT NULL);\n\n")
        for start in range(0, len(rows), 1000):
            chunk = rows[start:start + 1000]
            f.write("INSERT INTO #CpvCode (Code, [Level], NameRo, NameEn) VALUES\n")
            f.write(",\n".join(f"('{c}',{lvl},{sql(ro)},{sql(en)})" for c, lvl, ro, en in chunk))
            f.write(";\n\n")
        f.write("INSERT INTO core.CpvCode (Code, [Level], NameRo, NameEn)\nSELECT s.Code, s.[Level], s.NameRo, s.NameEn FROM #CpvCode AS s\n")
        f.write("WHERE NOT EXISTS (SELECT 1 FROM core.CpvCode AS c WHERE c.Code = s.Code);\n\nDROP TABLE #CpvCode;\n")


def write_holidays(days, first, last, out):
    with open(out, "w", encoding="utf-8", newline="\r\n") as f:
        f.write(f"-- Sarbatorile legale din Romania {first}–{last} (Codul muncii art. 139; Nucleu, calendarul zilelor lucratoare, 02.03 V5 3.7). Pastele si\n")
        f.write("-- Rusaliile ortodoxe sunt calculate. Generat cu build/einvoice-nomenclatoare-seed.py; doar zilele lipsa se adauga (MIG-06), iar anii urmatori\n")
        f.write("-- si zilele declarate libere prin hotarare se introduc din Configurare › Sărbători legale.\nSET NOCOUNT ON;\n\n")
        f.write("INSERT INTO core.PublicHoliday (HolidayDate, Name, CreatedBy)\nSELECT s.HolidayDate, s.Name, 1\nFROM (VALUES\n")
        f.write(",\n".join(f"    ('{d.isoformat()}', {sql(n)})" for d, n in days))
        f.write("\n) AS s (HolidayDate, Name)\nWHERE NOT EXISTS (SELECT 1 FROM core.PublicHoliday AS h WHERE h.HolidayDate = s.HolidayDate);\n")


if __name__ == "__main__":
    sch, xlsx, first, last, folder = sys.argv[1:6]
    first, last = int(first), int(last)
    write_units(units(sch), f"{folder}/09_UneceUnits.sql")
    write_cpv(cpv(xlsx), f"{folder}/49_CpvCode_2008.sql")
    write_holidays(list(holidays(first, last)), first, last, f"{folder}/50_PublicHolidays.sql")
