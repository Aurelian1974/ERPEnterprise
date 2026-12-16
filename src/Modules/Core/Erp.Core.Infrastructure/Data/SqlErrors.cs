using Erp.Core.Application.Abstractions;
using Erp.Core.Contracts;
using Microsoft.Data.SqlClient;

namespace Erp.Core.Infrastructure.Data;

/// <summary>Codurile 50000–50999 ale Nucleului (02.01, 7). 50009 si 50016 raman erori neprevazute (500).</summary>
public sealed class CoreSqlErrors : ISqlErrorMap
{
    public IReadOnlyDictionary<int, (ErpErrorKind Kind, string Code)> Errors { get; } = new Dictionary<int, (ErpErrorKind, string)>
    {
        [50001] = (ErpErrorKind.Conflict, "CORE_NUMBER_SERIES_NOT_FOUND"),
        [50002] = (ErpErrorKind.Conflict, "CORE_PARTNER_DUPLICATE_FISCAL_CODE"),
        [50003] = (ErpErrorKind.Validation, "CORE_PARTNER_INVALID_FISCAL_CODE"),
        [50004] = (ErpErrorKind.Conflict, "CORE_ITEM_DUPLICATE_CODE"),
        [50005] = (ErpErrorKind.Conflict, "CORE_ITEM_DUPLICATE_BARCODE"),
        [50006] = (ErpErrorKind.Conflict, CoreErrorCodes.ConcurrencyConflict),
        [50007] = (ErpErrorKind.Conflict, "CORE_EXCHANGE_RATE_NOT_FOUND"),
        [50008] = (ErpErrorKind.Conflict, "CORE_BNR_RATE_READONLY"),
        [50010] = (ErpErrorKind.Conflict, "CORE_ENTITY_IN_USE"),
        [50011] = (ErpErrorKind.Conflict, "CORE_UOM_FACTOR_LOCKED"),
        [50012] = (ErpErrorKind.Conflict, "CORE_EMPLOYEE_ALREADY_LINKED"),
        [50013] = (ErpErrorKind.Validation, "CORE_EXTERNAL_USER_INCOMPLETE"),
        [50014] = (ErpErrorKind.Conflict, "CORE_INITIAL_ADMIN_EXISTS"),
        [50015] = (ErpErrorKind.Conflict, "CORE_LAST_ADMINISTRATOR"),
        [50017] = (ErpErrorKind.Validation, "CORE_LICENSE_INVALID_DATES"),
        [50018] = (ErpErrorKind.Conflict, "CORE_DUPLICATE_CODE"),
        [50019] = (ErpErrorKind.Conflict, "CORE_COMPANY_DUPLICATE_FISCAL_CODE"),
        [50020] = (ErpErrorKind.Conflict, "CORE_NODE_HAS_ACTIVE_CHILDREN"),
        [50021] = (ErpErrorKind.Validation, "CORE_INVALID_REFERENCE"),
        [50022] = (ErpErrorKind.Validation, "CORE_INVALID_ADDRESS"),
        [50023] = (ErpErrorKind.Conflict, "CORE_BANK_ACCOUNT_DUPLICATE_IBAN"),
        [50024] = (ErpErrorKind.Conflict, "CORE_NUMBER_SERIES_LOCKED"),
        [50025] = (ErpErrorKind.Conflict, "CORE_NUMBER_SERIES_CLOSED"),
        [50026] = (ErpErrorKind.Conflict, "CORE_NUMBER_SERIES_DUPLICATE"),
        [50027] = (ErpErrorKind.NotFound, "CORE_ENTITY_NOT_FOUND"),
        [50029] = (ErpErrorKind.Conflict, "CORE_ADDRESS_TYPE_DUPLICATE"),
        [50049] = (ErpErrorKind.Validation, Application.Items.TradeNomenclatureCodes.FileInvalid),
        [50050] = (ErpErrorKind.Conflict, Application.Items.TradeNomenclatureCodes.ReplacementRequired),
        [50051] = (ErpErrorKind.Conflict, Application.Items.TradeNomenclatureCodes.ItemCnInvalid),
        [50052] = (ErpErrorKind.Validation, "CORE_BRANCH_PARENT_INVALID"),
        [50053] = (ErpErrorKind.Conflict, "CORE_BRANCH_DUPLICATE_FISCAL_CODE"),
        [50054] = (ErpErrorKind.Conflict, "CORE_BRANCH_HAS_WORK_POINTS"),
        [50055] = (ErpErrorKind.Conflict, "CORE_DESIGNATED_SEAT_DUPLICATE"),
        [50056] = (ErpErrorKind.Validation, "CORE_SHAREHOLDING_OVER_100"),
        [50057] = (ErpErrorKind.Validation, "CORE_SHAREHOLDING_CIRCULAR_CONTROL"),
        [50058] = (ErpErrorKind.Conflict, "CORE_SHAREHOLDING_DUPLICATE"),
        [50059] = (ErpErrorKind.Validation, Application.Items.EInvoiceNomenclatureCodes.UneceUnitInvalid),
        [50060] = (ErpErrorKind.Validation, Application.Items.EInvoiceNomenclatureCodes.CpvInvalid),
        [50061] = (ErpErrorKind.NotFound, "CORE_REPORT_VIEW_NOT_FOUND"),
        [50062] = (ErpErrorKind.Conflict, "CORE_REPORT_VIEW_DUPLICATE"),
        [50063] = (ErpErrorKind.Conflict, "CORE_REPORT_VIEW_STALE"),
        [50064] = (ErpErrorKind.Validation, "CORE_REPORT_SCHEDULE_RECIPIENT_INVALID"),
        [50065] = (ErpErrorKind.NotFound, "CORE_REPORT_SCHEDULE_NOT_FOUND"),
        [50066] = (ErpErrorKind.Conflict, "CORE_REPORT_SCHEDULE_STALE"),
        [50067] = (ErpErrorKind.Validation, "CORE_APPROVER_SUBSTITUTE_INVALID"),
        [50068] = (ErpErrorKind.Conflict, "CORE_APPROVER_SUBSTITUTE_OVERLAP"),
        [50069] = (ErpErrorKind.NotFound, "CORE_APPROVER_SUBSTITUTE_NOT_FOUND"),
        [50070] = (ErpErrorKind.Conflict, "CORE_APPROVER_SUBSTITUTE_STALE"),
        [50071] = (ErpErrorKind.Conflict, "CORE_ITEM_FAMILY_DUPLICATE"),
        [50072] = (ErpErrorKind.NotFound, "CORE_ITEM_FAMILY_NOT_FOUND"),
        [50073] = (ErpErrorKind.Conflict, "CORE_ITEM_FAMILY_STALE"),
        [50074] = (ErpErrorKind.Conflict, "CORE_ITEM_FAMILY_HAS_ITEMS"),
        [50075] = (ErpErrorKind.Conflict, "CORE_ITEM_TRADE_INFO_STALE"),
        [50076] = (ErpErrorKind.Conflict, "CORE_VALUE_LIST_DUPLICATE"),
        [50077] = (ErpErrorKind.Conflict, "CORE_VALUE_LIST_STALE"),
        [50078] = (ErpErrorKind.Validation, "CORE_VALUE_GROUP_DEPTH"),
        [50079] = (ErpErrorKind.Conflict, "CORE_ATTRIBUTE_IN_USE"),
        [50080] = (ErpErrorKind.Conflict, "CORE_ITEM_FAMILY_LOCKED"),
        [50081] = (ErpErrorKind.Validation, "CORE_ITEM_TEMPLATE_INVALID"),
        [50082] = (ErpErrorKind.Conflict, "CORE_ITEM_FAMILY_CHANGE_BLOCKED"),
        [50083] = (ErpErrorKind.Validation, "CORE_VARIANT_VALUE_NOT_ALLOWED"),
        [50084] = (ErpErrorKind.Conflict, "CORE_ITEM_ALLOWED_VALUE_IN_USE"),
        [50085] = (ErpErrorKind.Conflict, "CORE_ITEM_MODEL_LOCKED"),
        [50086] = (ErpErrorKind.Validation, "CORE_ITEM_ATTRIBUTE_REQUIRED"),
        [50087] = (ErpErrorKind.Validation, "CORE_ROLE_EXCLUSIVE"),
        [50088] = (ErpErrorKind.Conflict, "CORE_PARTNER_DUPLICATE_CODE"),
        [50089] = (ErpErrorKind.Validation, "CORE_CITY_REQUIRED"),
        [50090] = (ErpErrorKind.Conflict, "CORE_OUTBOX_NOT_FAILED"),
        [50030] = (ErpErrorKind.Validation, "CORE_ADDRESS_TYPE_PROTECTED"),
        [50031] = (ErpErrorKind.Conflict, "CORE_USER_DUPLICATE_USERNAME"),
        [50032] = (ErpErrorKind.Conflict, "CORE_USER_LICENSE_LIMIT"),
        [50033] = (ErpErrorKind.Conflict, "CORE_SYSTEM_USER_PROTECTED"),
        [50034] = (ErpErrorKind.Validation, "CORE_ROLE_SCOPE_INVALID"),
        [50035] = (ErpErrorKind.Conflict, "CORE_ROLE_PROTECTED"),
        [50036] = (ErpErrorKind.Validation, "CORE_PERMISSION_OVERRIDE_INVALID"),
        [50037] = (ErpErrorKind.Forbidden, "CORE_OWNER_ACCESS_DENIED"),
        [50038] = (ErpErrorKind.Forbidden, "CORE_USER_OUT_OF_SCOPE"),
        [50039] = (ErpErrorKind.Forbidden, "CORE_COMPANY_OUT_OF_SCOPE"),
        [50040] = (ErpErrorKind.NotFound, "CORE_ATTACHMENT_NOT_FOUND"),
        [50041] = (ErpErrorKind.Conflict, DocumentLinkErrorCodes.TransactionTypeInactive),
        [50042] = (ErpErrorKind.Forbidden, DocumentLinkErrorCodes.TransactionNotAllowed),
        [50043] = (ErpErrorKind.Conflict, DocumentLinkErrorCodes.SourceTypeNotAllowed),
        [50044] = (ErpErrorKind.Conflict, DocumentLinkErrorCodes.SourceStatusInvalid),
        [50045] = (ErpErrorKind.Conflict, DocumentLinkErrorCodes.LinkQtyExceeded),
        [50046] = (ErpErrorKind.Conflict, DocumentLinkErrorCodes.SourceLineLocked),
        [50047] = (ErpErrorKind.Conflict, DocumentLinkErrorCodes.TransactionBehaviorLocked),
        [50048] = (ErpErrorKind.Conflict, DocumentLinkErrorCodes.TransactionDefaultDuplicate),
    };
}

public sealed class SqlErrorTranslator(IEnumerable<ISqlErrorMap> maps) : ISqlErrorTranslator
{
    private readonly Dictionary<int, (ErpErrorKind Kind, string Code)> errors = maps
        .SelectMany(m => m.Errors)
        .ToDictionary(e => e.Key, e => e.Value);

    public ErpException? Translate(Exception exception) =>
        exception is SqlException sql && errors.TryGetValue(sql.Number, out var error)
            ? new ErpException(error.Kind, error.Code, sql.Message, exception)
            : null;

    /// <summary>
    /// 8115 = depasire aritmetica (coloane, variabile, OPENJSON). 8114 = conversie esuata: la parametrii procedurilor serverul o da si pentru o zecimala
    /// prea mare („numeric to decimal”); conversiile din text raman erori neprevazute, ca si epuizarea unui IDENTITY (tot 8115). Numele tipurilor nu se traduc in mesajele serverului.
    /// </summary>
    public bool IsNumericOverflow(Exception exception) => exception is SqlException sql
        && ((sql.Number == 8115 && !sql.Message.Contains("IDENTITY", StringComparison.Ordinal)) || (sql.Number == 8114 && sql.Message.Contains("numeric", StringComparison.Ordinal) && !sql.Message.Contains("char", StringComparison.Ordinal)));
}
