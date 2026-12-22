using System.Data;
using Dapper;

namespace Erp.Data;

/// <summary>
/// Tipurile pe care Dapper nu le potriveste singur. <see cref="DateOnly"/>: parametrul pleaca drept <c>date</c>, iar o coloana
/// <c>date</c> (sau <c>datetime2</c>, fara ora) se citeste direct in <see cref="DateOnly"/>, inclusiv in constructorul unui record
/// (Dapper potriveste constructorul numai dupa tipul exact al coloanei sau dupa un tip cu handler). Inregistrarea se face o data,
/// la prima comanda construita cu <see cref="DbCommands"/>; <see cref="Register"/> ramane public pentru codul care nu trece pe acolo.
/// </summary>
public static class DapperTypes
{
    private static readonly Lazy<bool> Registered = new(() =>
    {
        SqlMapper.AddTypeHandler(new DateOnlyHandler());
        return true;
    });

    /// <summary>Inregistreaza handler-ele o singura data (si cu fire paralele); apelurile urmatoare nu fac nimic.</summary>
    public static void Register() => _ = Registered.Value;

    private sealed class DateOnlyHandler : SqlMapper.TypeHandler<DateOnly>
    {
        public override void SetValue(IDbDataParameter parameter, DateOnly value)
        {
            parameter.DbType = DbType.Date;
            parameter.Value = value.ToDateTime(TimeOnly.MinValue);
        }

        public override DateOnly Parse(object value) => value switch
        {
            DateOnly day => day,
            DateTime moment => DateOnly.FromDateTime(moment),
            _ => throw new DataException($"Valoarea de tip {value.GetType().Name} nu se poate citi ca DateOnly."),
        };
    }
}
