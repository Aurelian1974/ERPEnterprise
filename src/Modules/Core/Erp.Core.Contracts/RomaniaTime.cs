namespace Erp.Core.Contracts;

/// <summary>
/// Ziua si ora Romaniei (Europe/Bucharest) din ceasul injectat (NET-29). Singurul loc care cauta fusul orar: data implicita a unui document,
/// termenele si comparatiile cu „azi” trec pe aici, nu prin data UTC si nu prin ora locala a serverului.
/// </summary>
public static class RomaniaTime
{
#pragma warning disable RS0030 // NET-29: singurul loc in care se cauta fusul orar
    public static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Bucharest");
#pragma warning restore RS0030

    /// <summary>Ziua de lucru: data calendaristica a Romaniei in acest moment.</summary>
    public static DateOnly Today(TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(time);
        return DateOnly.FromDateTime(Now(time));
    }

    /// <summary>Ora Romaniei in acest moment (Kind nespecificat), pentru afisare si pentru campurile cu ora locala.</summary>
    public static DateTime Now(TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(time);
        return TimeZoneInfo.ConvertTime(time.GetUtcNow(), Zone).DateTime;
    }

    /// <summary>
    /// Ora curenta a Romaniei ca interval inchis (20:00:00-20:59:59), pentru joburile care pornesc la ora din setari: coloana <c>time(0)</c> se
    /// compara direct cu capetele, fara functie pe ea.
    /// </summary>
    public static (TimeSpan From, TimeSpan To) CurrentHour(TimeProvider time)
    {
        var from = TimeSpan.FromHours(Now(time).Hour);
        return (from, from + new TimeSpan(0, 59, 59));
    }
}
