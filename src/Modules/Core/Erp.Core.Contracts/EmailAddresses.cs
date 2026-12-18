using System.Net.Mail;

namespace Erp.Core.Contracts;

/// <summary>
/// Regula unica pentru adresele de email (R133): numai adresa, fara nume in fata („Ion &lt;ion@exemplu.ro&gt;” e refuzata), aceeasi la salvarea fiselor
/// si la trimitere (coada de emailuri, setarile SMTP, recuperarea parolei), ca o adresa primita la salvare sa poata fi folosita la trimitere.
/// </summary>
public static class EmailAddresses
{
    public static bool IsValid(string? value) =>
        !string.IsNullOrWhiteSpace(value) && MailAddress.TryCreate(value.Trim(), out var address) && address.Address == value.Trim();
}
