/** Cifra de control GS1: ponderi 3 și 1 de la dreapta (fără cifra de control), suma completată la multiplu de 10; ca `Barcodes.Gs1CheckDigit` pe server. */
function hasGs1CheckDigit(code: string): boolean {
  const digits = Array.from(code, Number);
  const control = digits.pop();
  const sum = digits.reverse().reduce((total, digit, i) => total + digit * (i % 2 === 0 ? 3 : 1), 0);
  return (10 - (sum % 10)) % 10 === control;
}

const isGs1Length = (code: string) => /^(\d{8}|\d{13}|\d{14})$/.test(code);

/** EAN-8, EAN-13 sau GTIN-14 cu cifra de control corectă. */
export const isGtin = (code: string) => isGs1Length(code) && hasGs1CheckDigit(code);

/** Regula serverului (`Barcodes.TypeOf`, `Barcodes.IsValid`): 8, 13 sau 14 cifre cer cifra de control, orice alt cod e intern. */
export const isBarcode = (code: string) => (isGs1Length(code) ? hasGs1CheckDigit(code) : /^[A-Za-z0-9._/-]{1,50}$/.test(code));
