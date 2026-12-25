using ErpCore.Infrastructure.Logging;
using ErpCore.Infrastructure.Modules;
using ErpCore.Infrastructure.Persistence;
using ErpCore.SharedKernel;
using Npgsql;
using JasperFx.CodeGeneration;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using System.Reflection;
using Microsoft.Extensions.Hosting;
using Wolverine;
using Wolverine.ErrorHandling;
using Wolverine.EntityFrameworkCore;
using Wolverine.Postgresql;

namespace ErpCore.Infrastructure.Messaging;

public static class WolverineExtensions
{
    /// <summary>
    /// Wolverine with the transactional inbox/outbox in PostgreSQL (schema <c>wolverine</c>, runtime connection) and
    /// EF Core transactions. Cross-module events travel through it (architecture rule 3).
    /// </summary>
    /// <param name="handlerAssembly">
    /// A module assembly whose handlers are not in the host's own assembly, so Wolverine has to be told to scan it.
    /// </param>
    /// <param name="configure">
    /// Host-side additions to the Wolverine options, applied last: the host is where a module's <c>.Contracts</c> types are nameable,
    /// so the service-location allow-list lives there rather than here.
    /// </param>
    public static WebApplicationBuilder UseErpWolverine(
        this WebApplicationBuilder builder,
        Assembly handlerAssembly,
        Action<WolverineOptions>? configure = null)
    {
        var connectionString = (builder.Configuration.GetConnectionString(ConnectionStringNames.Runtime)
            ?? throw new InvalidOperationException("ConnectionStrings:erpcore is required"))
            .WithMaximumPoolSize(builder.Configuration);

        builder.UseWolverine(options =>
        {
            // Dynamic compiles handlers with Roslyn in Development; every other environment loads the types the Docker build
            // pre-generated with `codegen write`, so the image does not compile at startup. A test host that simulates Production has
            // no pre-generated types, so it sets Wolverine:CodeGeneration:TypeLoadMode=Dynamic and compiles like a development host.
            options.CodeGeneration.TypeLoadMode = builder.Configuration["Wolverine:CodeGeneration:TypeLoadMode"] is { Length: > 0 } mode
                ? Enum.Parse<TypeLoadMode>(mode)
                : builder.Environment.IsDevelopment() ? TypeLoadMode.Dynamic : TypeLoadMode.Static;
            options.PersistMessagesWithPostgresql(connectionString, "wolverine");
            options.UseEntityFrameworkCoreTransactions();
            options.Policies.AutoApplyTransactions();
            options.Policies.UseDurableLocalQueues();

            // A durable message is read back from the store after a restart, on a replay, or under a very large load, so every type in an
            // event must survive the trip: MessageRoundTripTests sends each event through this serializer.
            options.UseSystemTextJsonForSerialization(json => json.Converters.Add(new CurrencyMessageConverter()));

            // A handler runs in the company of its message: the middleware reads the tenant and the actor from the event, before the
            // handler opens a connection, because a background listener has no request to copy them from.
            options.Policies.AddMiddleware<MessageTenantMiddleware>(
                chain => typeof(ICompanyEvent).IsAssignableFrom(chain.MessageType));

            // Every line the handler writes carries the company and the user of its event (docs/self-hosting.md, Application logs).
            options.Policies.AddMiddleware<MessageLogScopeMiddleware>(
                chain => typeof(ICompanyEvent).IsAssignableFrom(chain.MessageType));

            // A failed handler's span would otherwise carry the exception's message and stack as an event, and an event cannot be
            // removed before export. The log line has the exception's type and frames, with the same trace id.
            options.Tracking.RecordExceptionsOnSpans = false;

            // The module assembly is scanned, and its handler types are found there by convention: public types named *Handler or
            // marked [WolverineHandler]. See docs/architecture.md, Layout: rule 4's second exception.
            options.Discovery.IncludeAssembly(handlerAssembly);

            // A database fault is usually transient (a dropped connection, a lock timeout): retry it briefly, then park it. Any other
            // exception is parked at once, because retrying a bug loops forever. A parked message lands in
            // wolverine.wolverine_dead_letters, a global table an operator drains (see docs/self-hosting.md).
            // The rule is for every handler of every module, so a handler has to bear a second run of the same message.
            options.OnException<Exception>(HasDatabaseCause, "a database fault anywhere in the chain")
                .RetryWithCooldown(TimeSpan.FromMilliseconds(100), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5));
            options.OnException<Exception>().MoveToErrorQueue();

            configure?.Invoke(options);
        });

        return builder;
    }

    // The whole chain, not the outer type or the first inner one: EF Core wraps a transient fault of a query in an
    // InvalidOperationException, and one of SaveChanges in an InvalidOperationException around a DbUpdateException.
    // Every database error counts, a refused write (a constraint) too, on purpose: it costs about six seconds before it is
    // parked, and a list of the transient error codes would miss one sooner or later.
    private static bool HasDatabaseCause(Exception exception)
    {
        for (Exception? cause = exception; cause is not null; cause = cause.InnerException)
        {
            if (cause is NpgsqlException)
            {
                return true;
            }
        }

        return false;
    }
}
