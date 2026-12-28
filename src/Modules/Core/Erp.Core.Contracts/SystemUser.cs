namespace Erp.Core.Contracts;

/// <summary>
/// Utilizatorul „system” al instalarii (core.[User], Id 1), autorul modificarilor facute fara om, de joburi (NET-23). Se foloseste numai unde
/// nu exista context; consumatorii si comenzile iau utilizatorul din <c>ICurrentContext</c>, care in Worker e tot el.
/// </summary>
public static class SystemUser
{
    public const int Id = 1;
}
