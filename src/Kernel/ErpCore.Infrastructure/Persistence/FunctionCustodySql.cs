namespace ErpCore.Infrastructure.Persistence;

/// <summary>
/// Hands <c>SECURITY DEFINER</c> functions to a NOLOGIN custodian role, the same way for a superuser and for a database owner that
/// is not one, and checks the result inside the migration.
/// <list type="bullet">
/// <item><c>ALTER FUNCTION ... OWNER TO</c> needs <c>SET</c> on the new owner. An owner that holds only <c>ADMIN</c> on the
/// custodian (what <c>CREATEROLE</c> receives for a role it creates) gets <c>SET</c> for the transaction and gives it back before
/// commit; an owner with neither fails with the <c>GRANT</c> it needs.</item>
/// <item>A grant or revoke on a function the migration role no longer owns would only warn, so everything is granted or revoked
/// while it still owns the function, or under <c>SET ROLE</c> to the custodian. The migration role is named by
/// <c>SESSION_USER</c>, which <c>SET ROLE</c> does not change.</item>
/// <item>The end state is checked (<see cref="Problems"/>) and any problem raises, rolling the migration back: the custodian owns
/// every function, <c>PUBLIC</c> executes none, <c>erpcore_app</c> executes exactly the intended ones and is no member of the
/// custodian, and the migration role holds its own EXECUTE grant on its entry points.</item>
/// </list>
/// </summary>
public static class FunctionCustodySql
{
    public const string AppRole = "erpcore_app";

    /// <summary>Changes the owner of functions the migration role created in this transaction, then checks the result.</summary>
    public static string Hand(
        string role,
        string schema,
        IReadOnlyList<string> functions,
        IReadOnlyList<string> ownerExecutes,
        IReadOnlyList<string> appExecutes) =>
        $"""
        {Begin(role)}
        {Each(functions, function => $"REVOKE ALL ON FUNCTION {function} FROM PUBLIC;")}
        {Each(appExecutes, function => $"GRANT EXECUTE ON FUNCTION {function} TO {AppRole};")}
        GRANT CREATE ON SCHEMA {schema} TO {role};
        {Each(functions, function => $"ALTER FUNCTION {function} OWNER TO {role};")}
        REVOKE CREATE ON SCHEMA {schema} FROM {role};
        {AsCustodian(role, Each(ownerExecutes, function => $"GRANT EXECUTE ON FUNCTION {function} TO SESSION_USER;"))}
        {End(role)}
        {Verify(role, functions, ownerExecutes, appExecutes)}
        """;

    /// <summary>
    /// For functions the custodian already owns: nothing when the state is right (whatever the migration role's memberships),
    /// otherwise the grants <see cref="Hand"/> leaves, then the check. A role that cannot act as the custodian gets the SQL it needs.
    /// </summary>
    public static string Repair(
        string role,
        IReadOnlyList<string> functions,
        IReadOnlyList<string> ownerExecutes,
        IReadOnlyList<string> appExecutes) =>
        $$"""
        DO $repair$
        DECLARE
          migrator name := session_user;
          granted boolean := false;
          f regprocedure;
        BEGIN
          IF NOT EXISTS ({{Problems(role, functions, ownerExecutes, appExecutes)}}) THEN
            RETURN;
          END IF;
          IF NOT pg_catalog.pg_has_role(migrator, '{{role}}', 'SET') THEN
            IF NOT pg_catalog.pg_has_role(migrator, '{{role}}', 'MEMBER WITH ADMIN OPTION') THEN
              RAISE EXCEPTION 'the grants of the functions owned by {{role}} need repair, and the migration role % can neither SET ROLE {{role}} nor grant it', migrator
                USING HINT = 'As a superuser: GRANT {{role}} TO ' || quote_ident(migrator) || ' WITH SET TRUE, INHERIT FALSE; then run the migration again (docs/self-hosting.md, "A database owner that is not a superuser").';
            END IF;
            EXECUTE format('GRANT %I TO %I WITH SET TRUE, INHERIT FALSE', '{{role}}', migrator);
            granted := true;
          END IF;
          SET LOCAL ROLE {{role}};
          FOREACH f IN ARRAY ARRAY[{{List(functions)}}]::regprocedure[] LOOP
            EXECUTE format('REVOKE ALL ON FUNCTION %s FROM PUBLIC, {{AppRole}}', f);
          END LOOP;
          FOREACH f IN ARRAY ARRAY[{{List(appExecutes)}}]::regprocedure[] LOOP
            EXECUTE format('GRANT EXECUTE ON FUNCTION %s TO {{AppRole}}', f);
          END LOOP;
          FOREACH f IN ARRAY ARRAY[{{List(ownerExecutes)}}]::regprocedure[] LOOP
            EXECUTE format('GRANT EXECUTE ON FUNCTION %s TO %I', f, migrator);
          END LOOP;
          RESET ROLE;
          IF granted THEN
            EXECUTE format('REVOKE %I FROM %I', '{{role}}', migrator);
          END IF;
        END $repair$;
        {{Verify(role, functions, ownerExecutes, appExecutes)}}
        """;

    /// <summary>Raises, listing every problem, unless the custody is as intended.</summary>
    public static string Verify(
        string role,
        IReadOnlyList<string> functions,
        IReadOnlyList<string> ownerExecutes,
        IReadOnlyList<string> appExecutes) =>
        $$"""
        DO $verify$
        DECLARE
          found text;
        BEGIN
          SELECT string_agg(problem, '; ') INTO found FROM ({{Problems(role, functions, ownerExecutes, appExecutes)}}) AS problems (problem);
          IF found IS NOT NULL THEN
            RAISE EXCEPTION 'function custody of {{role}} is not as intended: %', found;
          END IF;
        END $verify$;
        """;

    /// <summary>One row per problem: a query, so the check and the repair read the same rules.</summary>
    public static string Problems(
        string role,
        IReadOnlyList<string> functions,
        IReadOnlyList<string> ownerExecutes,
        IReadOnlyList<string> appExecutes) =>
        $"""
        SELECT '{AppRole} is a member of {role}' WHERE pg_catalog.pg_has_role('{AppRole}', '{role}', 'MEMBER')
        UNION ALL
        SELECT fn::text || ' is not owned by {role}'
          FROM unnest(ARRAY[{List(functions)}]::regprocedure[]) AS fn JOIN pg_catalog.pg_proc p ON p.oid = fn
         WHERE p.proowner <> '{role}'::regrole
        UNION ALL
        SELECT fn::text || ' is executable by PUBLIC'
          FROM unnest(ARRAY[{List(functions)}]::regprocedure[]) AS fn JOIN pg_catalog.pg_proc p ON p.oid = fn
         WHERE p.proacl IS NULL OR EXISTS (SELECT FROM pg_catalog.aclexplode(p.proacl) a WHERE a.grantee = 0)
        UNION ALL
        SELECT fn::text || ' is not executable as intended by {AppRole}'
          FROM unnest(ARRAY[{List(functions)}]::regprocedure[]) AS fn
         WHERE pg_catalog.has_function_privilege('{AppRole}', fn, 'EXECUTE')
               <> (fn::oid = ANY (ARRAY[{List(appExecutes)}]::regprocedure[]::oid[]))
        UNION ALL
        SELECT fn::text || ' has no EXECUTE grant of its own for the migration role'
          FROM unnest(ARRAY[{List(ownerExecutes)}]::regprocedure[]) AS fn JOIN pg_catalog.pg_proc p ON p.oid = fn
         WHERE NOT EXISTS (SELECT FROM pg_catalog.aclexplode(p.proacl) a
                           WHERE a.grantee = (SELECT r.oid FROM pg_catalog.pg_roles r WHERE r.rolname = session_user)
                             AND a.privilege_type = 'EXECUTE')
        """;

    private static string Begin(string role) =>
        $$"""
        DO $custody$
        BEGIN
          IF NOT pg_catalog.pg_has_role(session_user, '{{role}}', 'SET') THEN
            IF NOT pg_catalog.pg_has_role(session_user, '{{role}}', 'MEMBER WITH ADMIN OPTION') THEN
              RAISE EXCEPTION 'the migration role % can neither SET ROLE {{role}} nor grant it', session_user
                USING HINT = 'As a superuser: GRANT {{role}} TO ' || quote_ident(session_user) || ' WITH SET TRUE, INHERIT FALSE; then run the migration again (docs/self-hosting.md, "A database owner that is not a superuser").';
            END IF;
            EXECUTE format('GRANT %I TO %I WITH SET TRUE, INHERIT FALSE', '{{role}}', session_user);
            PERFORM pg_catalog.set_config('erpcore.custody_{{role}}', 'granted', true);
          END IF;
        END $custody$;
        """;

    private static string End(string role) =>
        $$"""
        DO $custody$
        BEGIN
          IF pg_catalog.current_setting('erpcore.custody_{{role}}', true) = 'granted' THEN
            EXECUTE format('REVOKE %I FROM %I', '{{role}}', session_user);
            PERFORM pg_catalog.set_config('erpcore.custody_{{role}}', '', true);
          END IF;
        END $custody$;
        """;

    private static string AsCustodian(string role, string statements) =>
        string.IsNullOrWhiteSpace(statements) ? string.Empty : $"""
            SET LOCAL ROLE {role};
            {statements}
            RESET ROLE;
            """;

    private static string Each(IReadOnlyList<string> functions, Func<string, string> statement) =>
        string.Join('\n', functions.Select(statement));

    private static string List(IReadOnlyList<string> functions) =>
        string.Join(", ", functions.Select(function => $"'{function}'"));
}
