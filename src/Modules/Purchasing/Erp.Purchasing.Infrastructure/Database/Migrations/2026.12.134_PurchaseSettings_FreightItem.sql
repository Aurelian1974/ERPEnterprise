-- Articolul de serviciu „Transport” al firmei (02.04, A3 „Din oferta acceptata”): costul de transport al ofertei acceptate devine o linie separata pe comanda CF-OF
-- pe acest articol. Gol = transportul nu se pune pe comanda (ramane notat in observatiile interne).
ALTER TABLE purch.PurchaseSettings ADD FreightItemVariantId int NULL CONSTRAINT FK_PurchaseSettings_FreightVariant REFERENCES core.ItemVariant (Id);
GO
