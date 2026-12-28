CREATE OR ALTER FUNCTION fin.fn_OpenItem_RefText (@CompanyId int, @SettlementRef nvarchar(100))
RETURNS TABLE
AS
RETURN
    -- Referinta unei linii de plata, aratata omului (02.02, F1 4.1, F2 3.6, 4.4; R251): fiecare „OI:<id partida>” devine numarul facturii (al furnizorului,
    -- daca se stie, altfel cel intern), in ordinea scrisa. Un text amestecat isi pastreaza partile scrise de mana, iar o partida a altei firme ramane cum e
    -- scrisa (SP-25). Fara nicio factura a firmei in el, textul se intoarce neschimbat. Mereu un singur rand.
    -- Id-ul se citeste de la al patrulea caracter, dupa „OI:”, ca in fin.fn_PaymentOrder_DraftedItems.
    SELECT CASE WHEN COUNT(i.Id) = 0 THEN @SettlementRef
                ELSE STRING_AGG(CAST(COALESCE(i.SupplierDocNo, i.DocumentNo, LTRIM(v.value)) AS nvarchar(max)), N', ') WITHIN GROUP (ORDER BY v.ordinal) END AS InvoiceText
    FROM STRING_SPLIT(@SettlementRef, N',', 1) AS v
    LEFT JOIN fin.OpenItem AS i ON LTRIM(v.value) LIKE N'OI:%' AND i.Id = TRY_CAST(SUBSTRING(LTRIM(v.value), 4, 20) AS bigint) AND i.CompanyId = @CompanyId;
