namespace ErpCore.Infrastructure.Persistence;

/// <summary>
/// The privileges <see cref="RlsSql.GrantApp"/> gives the runtime role on one table. A migration always names its set, so a
/// table never receives more than its author wrote down. <see cref="AppendOnly"/> is the zero value on purpose: an
/// uninitialised value is the narrowest set.
/// </summary>
public enum TablePrivileges
{
    /// <summary>
    /// <c>SELECT, INSERT</c>. For tables whose rows are never changed, such as the Ledger journal. Pair it with
    /// <see cref="RlsSql.PreventMutation"/>: the grant binds the runtime role, the trigger binds everyone else.
    /// </summary>
    AppendOnly,

    /// <summary>
    /// <c>SELECT, INSERT, UPDATE</c>. For tables whose rows are deactivated, never deleted, such as memberships. It is not a
    /// substitute for <see cref="RlsSql.PreventMutation"/>: the grant binds only the runtime role.
    /// </summary>
    NoDelete,

    /// <summary><c>SELECT, INSERT, UPDATE, DELETE</c>. For ordinary mutable tables.</summary>
    ReadWrite,
}
