namespace Erp.Core.Contracts;

/// <summary>
/// Un contor din capul unei liste: cate documente sunt intr-o vedere a ei si valoarea lor, intr-o moneda (o suma intre monede diferite nu are sens). Se numara pe
/// server, din toate documentele, nu din pagina sau din primele randuri aduse in ecran. Vederile goale lipsesc. Numarul vederii e cel al listei modulului.
/// </summary>
public sealed record ListCounter(byte View, string CurrencyCode, int Count, decimal Amount);
