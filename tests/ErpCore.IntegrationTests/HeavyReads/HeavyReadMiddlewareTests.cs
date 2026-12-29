using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.Infrastructure.HeavyReads;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace ErpCore.IntegrationTests.HeavyReads;

/// <summary>
/// The guard around one marked route (ERPCO-738): the second caller waits, a full line or a late turn is a plain 503, the turn is
/// given back after success, error and cancel and before the answer is sent, and a read that does not fit in memory is refused.
/// </summary>
public sealed class HeavyReadMiddlewareTests
{
    private static readonly TenantId Acme = new(Guid.CreateVersion7());
    private static readonly TenantId Beta = new(Guid.CreateVersion7());

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_second_caller_waits_until_the_first_is_done()
    {
        var release = new TaskCompletionSource();
        var running = 0;
        var most = 0;
        await using var app = await AppAsync(new HeavyReadLimits(), async context =>
        {
            most = Math.Max(most, Interlocked.Increment(ref running));
            await release.Task;
            Interlocked.Decrement(ref running);
            await context.Response.WriteAsync("figures", context.RequestAborted);
        });
        var client = app.GetTestClient();
        var gate = app.Services.GetRequiredService<HeavyReadGate>();

        var first = client.GetAsync("/report", Ct);
        var second = client.GetAsync("/report", Ct);
        await WaitingAsync(gate, 1);
        release.SetResult();

        foreach (var response in await Task.WhenAll(first, second))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("figures", await response.Content.ReadAsStringAsync(Ct));
        }

        Assert.Equal(1, most);
    }

    [Fact]
    public async Task A_turn_that_does_not_come_is_a_503_that_says_what_to_do()
    {
        await using var app = await AppAsync(new HeavyReadLimits(WaitSeconds: 0), Figures);
        using var turn = await app.Services.GetRequiredService<HeavyReadGate>().EnterBackgroundAsync(Ct);

        var response = await app.GetTestClient().GetAsync("/report", Ct);

        await AssertRefusedAsync(response, HeavyReadMiddleware.Busy);
        Assert.Equal("10", response.Headers.RetryAfter?.ToString());
    }

    [Fact]
    public async Task A_route_without_the_mark_and_a_request_for_one_thing_do_not_wait()
    {
        await using var app = await AppAsync(new HeavyReadLimits(WaitSeconds: 0), Figures);
        using var turn = await app.Services.GetRequiredService<HeavyReadGate>().EnterBackgroundAsync(Ct);
        var client = app.GetTestClient();

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/page", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/report?one=7", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/report?from=2026-12-27&to=2026-12-27", Ct)).StatusCode);
    }

    [Theory]
    [InlineData("?from=2026-12-01&to=2026-12-27")]
    [InlineData("?from=2026-12-27")]
    [InlineData("?to=2026-12-27")]
    public async Task A_period_longer_than_one_day_waits(string period)
    {
        await using var app = await AppAsync(new HeavyReadLimits(WaitSeconds: 0), Figures);
        using var turn = await app.Services.GetRequiredService<HeavyReadGate>().EnterBackgroundAsync(Ct);

        await AssertRefusedAsync(await app.GetTestClient().GetAsync("/report" + period, Ct), HeavyReadMiddleware.Busy);
    }

    [Theory]
    [InlineData("?from=2026-12-01&to=2026-12-31", true)]
    [InlineData("?from=2026-12-01&to=2027-01-01", true)]
    [InlineData("?from=2026-12-01&to=2027-01-02", false)]
    [InlineData("?from=2026-12-31&to=2026-12-01", false)]
    [InlineData("?from=2026-12-01", false)]
    [InlineData("?to=2026-12-31", false)]
    [InlineData("?from=2026-12-01&to=never", false)]
    public async Task A_list_that_is_small_in_a_month_waits_only_for_a_longer_period(string period, bool small)
    {
        await using var app = await AppAsync(new HeavyReadLimits(WaitSeconds: 0), Figures);
        using var turn = await app.Services.GetRequiredService<HeavyReadGate>().EnterBackgroundAsync(Ct);

        var response = await app.GetTestClient().GetAsync("/month" + period, Ct);

        Assert.Equal(small ? HttpStatusCode.OK : HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    [Fact]
    public async Task A_download_that_accepts_only_its_file_is_still_told_why()
    {
        await using var app = await AppAsync(new HeavyReadLimits(WaitSeconds: 0), Figures);
        using var turn = await app.Services.GetRequiredService<HeavyReadGate>().EnterBackgroundAsync(Ct);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/report");
        request.Headers.Add("Accept", "text/csv");

        await AssertRefusedAsync(await app.GetTestClient().SendAsync(request, Ct), HeavyReadMiddleware.Busy);
    }

    [Fact]
    public async Task The_company_of_the_caller_holds_three_places_and_another_company_still_gets_in()
    {
        await using var app = await AppAsync(new HeavyReadLimits(), Figures);
        var gate = app.Services.GetRequiredService<HeavyReadGate>();
        var turn = await gate.EnterBackgroundAsync(Ct);
        var client = app.GetTestClient();

        var waiting = Enumerable.Range(0, 3).Select(_ => GetAsync(client, Acme)).ToList();
        await WaitingAsync(gate, 3);
        await AssertRefusedAsync(await GetAsync(client, Acme), HeavyReadMiddleware.Busy);
        var other = GetAsync(client, Beta);
        await WaitingAsync(gate, 4);
        turn.Dispose();

        Assert.All(await Task.WhenAll([.. waiting, other]), response => Assert.Equal(HttpStatusCode.OK, response.StatusCode));
    }

    [Theory]
    [InlineData("success")]
    [InlineData("error")]
    [InlineData("cancel")]
    public async Task The_turn_is_given_back_whatever_the_route_does(string outcome)
    {
        await using var app = await AppAsync(new HeavyReadLimits(), context => outcome switch
        {
            "error" => throw new InvalidOperationException("broken"),
            "cancel" => throw new OperationCanceledException(),
            _ => Figures(context),
        });
        var client = app.GetTestClient();

        var exception = await Record.ExceptionAsync(() => client.GetAsync("/report", Ct));
        Assert.Equal(outcome != "success", exception is not null);

        var turn = app.Services.GetRequiredService<HeavyReadGate>().TryEnterAsync(Acme, Ct);
        Assert.True(turn.IsCompletedSuccessfully);
    }

    [Fact]
    public async Task The_turn_is_given_back_before_the_answer_is_sent()
    {
        bool? freeWhileSending = null;
        await using var app = await AppAsync(
            new HeavyReadLimits(),
            Figures,
            (context, next) =>
            {
                var gate = context.RequestServices.GetRequiredService<HeavyReadGate>();
                context.Response.OnStarting(async () =>
                {
                    var probe = gate.TryEnterAsync(Beta, CancellationToken.None);
                    freeWhileSending = probe.IsCompleted;
                    if (probe.IsCompleted)
                    {
                        (await probe)?.Dispose();
                    }
                });
                return next(context);
            });

        var response = await app.GetTestClient().GetAsync("/report", Ct);

        Assert.Equal("figures", await response.Content.ReadAsStringAsync(Ct));
        Assert.True(freeWhileSending);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_read_that_does_not_fit_in_memory_is_refused_and_nothing_of_it_is_sent(bool wrapped)
    {
        await using var app = await AppAsync(new HeavyReadLimits(), async context =>
        {
            context.Response.Headers.ContentDisposition = "attachment; filename=half.csv";
            context.Response.ContentType = "text/csv";
            await context.Response.WriteAsync(new string('x', 3 * 1024 * 1024), context.RequestAborted);
            // The subclass user code may throw; the runtime's own exception is caught the same way.
            var full = new InsufficientMemoryException();
            throw wrapped ? new InvalidOperationException("wrapped", full) : (Exception)full;
        });

        var response = await app.GetTestClient().GetAsync("/report", Ct);

        await AssertRefusedAsync(response, HeavyReadMiddleware.TooLarge);
        Assert.Null(response.Content.Headers.ContentDisposition);
        Assert.True(app.Services.GetRequiredService<HeavyReadGate>().TryEnterAsync(Acme, Ct).IsCompletedSuccessfully);
    }

    [Fact]
    public async Task A_large_answer_arrives_whole()
    {
        var content = string.Concat(Enumerable.Range(0, 500_000).Select(number => $"{number};"));
        await using var app = await AppAsync(new HeavyReadLimits(), context => context.Response.WriteAsync(content, context.RequestAborted));

        var response = await app.GetTestClient().GetAsync("/report", Ct);

        Assert.Equal(content, await response.Content.ReadAsStringAsync(Ct));
    }

    private static Task Figures(HttpContext context) => context.Response.WriteAsync("figures", context.RequestAborted);

    private static Task<HttpResponseMessage> GetAsync(HttpClient client, TenantId company)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/report");
        request.Headers.Add("X-Company", company.Value.ToString());
        return client.SendAsync(request, Ct);
    }

    private static Task<int> WaitingAsync(HeavyReadGate gate, int count) => Eventually.UntilAsync(
        _ => Task.FromResult(gate.Waiting), waiting => waiting == count, $"{count} waiting", Ct);

    private static async Task AssertRefusedAsync(HttpResponseMessage response, string code)
    {
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(code, problem.GetProperty("code").GetString());
        Assert.NotEmpty(problem.GetProperty("title").GetString()!);
    }

    private static async Task<WebApplication> AppAsync(
        HeavyReadLimits limits, RequestDelegate route, Func<HttpContext, RequestDelegate, Task>? before = null)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddProblemDetails();
        builder.Services.AddSingleton(new HeavyReadGate(limits));
        builder.Services.AddScoped<TenantContext>();
        builder.Services.AddScoped<ITenantContext>(provider => provider.GetRequiredService<TenantContext>());

        var app = builder.Build();
        app.Use((context, next) =>
        {
            context.RequestServices.GetRequiredService<TenantContext>().Current =
                Guid.TryParse(context.Request.Headers["X-Company"], out var company) ? new TenantId(company) : null;
            return next(context);
        });
        if (before is not null)
        {
            app.Use(next => context => before(context, next));
        }

        app.UseMiddleware<HeavyReadMiddleware>();
        app.MapGet("/report", route).HeavyRead(request => request.NamesOne("one") || request.AsksOneDay());
        app.MapGet("/month", route).HeavyRead(request => request.AsksOneMonth());
        app.MapGet("/page", route);
        await app.StartAsync(Ct);
        return app;
    }
}
