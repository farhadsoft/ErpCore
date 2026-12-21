using System.Diagnostics;
using ErpCore.ServiceDefaults;

namespace ErpCore.IntegrationTests.Logging;

/// <summary>
/// The rules of <see cref="TraceExportFilter"/> one by one, without a host or a database: which spans lose their recorded flag, which
/// tags stay, and what free text is cleared. <see cref="OtlpExportTests"/> and <see cref="HandlerFailureExportTests"/> prove the same
/// rules end to end at a stand-in collector.
/// </summary>
public sealed class TraceExportFilterTests : IDisposable
{
    private const string Prefix = "erp-filter-test-";

    private readonly ActivityListener _listener = new()
    {
        ShouldListenTo = _ => true,

        // Only the spans this class starts are sampled, so the listener changes nothing for other tests in the process.
        Sample = (ref ActivityCreationOptions<ActivityContext> options) =>
            options.Name.StartsWith(Prefix, StringComparison.Ordinal) ? ActivitySamplingResult.AllDataAndRecorded : ActivitySamplingResult.None,
    };

    public TraceExportFilterTests() => ActivitySource.AddActivityListener(_listener);

    public void Dispose() => _listener.Dispose();

    [Theory]
    [InlineData("Npgsql")]
    [InlineData("System.Net.Http")]
    public void A_database_or_http_client_span_is_not_recorded(string source)
    {
        using var activity = Start(source);

        Filter(activity);

        Assert.False(activity.Recorded);
    }

    [Fact]
    public void A_message_span_with_an_exception_event_is_not_recorded()
    {
        using var activity = Start("Wolverine");
        activity.AddException(new InvalidOperationException("failure"));

        Filter(activity);

        Assert.False(activity.Recorded);
    }

    [Fact]
    public void A_message_span_with_a_tagged_event_is_not_recorded()
    {
        using var activity = Start("Wolverine");
        activity.AddEvent(new ActivityEvent("note", tags: new ActivityTagsCollection { ["detail"] = "text" }));

        Filter(activity);

        Assert.False(activity.Recorded);
    }

    [Fact]
    public void A_message_span_with_an_untagged_event_is_kept()
    {
        using var activity = Start("Wolverine");
        activity.AddEvent(new ActivityEvent("note"));

        Filter(activity);

        Assert.True(activity.Recorded);
    }

    [Fact]
    public void Tags_off_the_list_are_removed_and_listed_tags_stay()
    {
        using var activity = Start("Microsoft.AspNetCore");
        activity.SetTag("http.route", "/api/things/{id}");
        activity.SetTag("http.response.status_code", 200);
        activity.SetTag("url.path", "/api/things/secret");
        activity.SetTag("user_agent.original", "agent");

        Filter(activity);

        Assert.True(activity.Recorded);
        Assert.Equal(
            ["http.response.status_code", "http.route"],
            activity.TagObjects.Select(tag => tag.Key).Order(StringComparer.Ordinal));
        Assert.Equal("/api/things/{id}", activity.GetTagItem("http.route"));
    }

    [Fact]
    public void The_status_description_and_the_tracestate_are_cleared()
    {
        using var activity = Start("ErpCore");
        activity.SetStatus(ActivityStatusCode.Error, "failure text");
        activity.TraceStateString = "erp=client-text";

        Filter(activity);

        Assert.True(activity.Recorded);
        Assert.Equal(ActivityStatusCode.Error, activity.Status);
        Assert.Null(activity.StatusDescription);
        Assert.Null(activity.TraceStateString);
    }

    [Fact]
    public void The_allowed_tags_are_exactly_the_documented_list()
    {
        string[] expected =
        [
            "error.type",
            "handler.type",
            "http.request.method",
            "http.response.status_code",
            "http.route",
            "message.handler",
            "messaging.conversation_id",
            "messaging.destination",
            "messaging.destination_kind",
            "messaging.message_id",
            "messaging.message_payload_size_bytes",
            "messaging.message_type",
            "messaging.system",
            "network.protocol.version",
            "url.scheme",
        ];

        Assert.Equal(expected, TraceExportFilter.AllowedTags.Order(StringComparer.Ordinal));
    }

    private static Activity Start(string sourceName)
    {
        using var source = new ActivitySource(sourceName);
        var activity = source.StartActivity(Prefix + sourceName);
        Assert.NotNull(activity);
        Assert.True(activity.Recorded);
        return activity;
    }

    private static void Filter(Activity activity)
    {
        activity.Stop();
        using var filter = new TraceExportFilter();
        filter.OnEnd(activity);
    }
}
