using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SmartQueue.Api.Tests;

public class QueueApiTests : IDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly QueueApiFactory _factory = new();
    private readonly HttpClient _client;

    public QueueApiTests() => _client = _factory.CreateClient();

    public void Dispose() => _factory.Dispose();

    private record Customer(int Id, string Name, string Status, DateTime CreatedAt, DateTime? CalledAt, DateTime? CompletedAt, int? Position);
    private record ErrorEnvelope(ErrorBody Error);
    private record ErrorBody(string Code, string Message, Dictionary<string, string[]>? Fields);

    private async Task<Customer> AddAsync(string name)
    {
        var response = await _client.PostAsJsonAsync("/api/queue", new { name });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<Customer>(Json))!;
    }

    [Fact]
    public async Task Add_creates_waiting_customer_with_position()
    {
        var first = await AddAsync("Ali");
        var second = await AddAsync("Leyla");

        Assert.Equal("Waiting", first.Status);
        Assert.Equal(1, first.Position);
        Assert.Equal(2, second.Position);
    }

    [Fact]
    public async Task Add_rejects_empty_name()
    {
        var response = await _client.PostAsJsonAsync("/api/queue", new { name = "  " });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<ErrorEnvelope>(Json);
        Assert.Equal("VALIDATION_FAILED", error!.Error.Code);
        Assert.True(error.Error.Fields!.ContainsKey("name"));
    }

    [Fact]
    public async Task List_returns_waiting_customers_in_order()
    {
        await AddAsync("A");
        await AddAsync("B");
        await AddAsync("C");
        await _client.PostAsync("/api/queue/next", null); // A is now Serving

        var waiting = await _client.GetFromJsonAsync<List<Customer>>("/api/queue", Json);

        Assert.Equal(["B", "C"], waiting!.Select(c => c.Name));
        Assert.Equal([1, 2], waiting.Select(c => c.Position!.Value));
    }

    [Fact]
    public async Task Get_returns_position_that_moves_up()
    {
        await AddAsync("A");
        var b = await AddAsync("B");

        Assert.Equal(2, (await _client.GetFromJsonAsync<Customer>($"/api/queue/{b.Id}", Json))!.Position);

        await _client.PostAsync("/api/queue/next", null);

        Assert.Equal(1, (await _client.GetFromJsonAsync<Customer>($"/api/queue/{b.Id}", Json))!.Position);
    }

    [Fact]
    public async Task Get_unknown_customer_returns_404()
    {
        var response = await _client.GetAsync("/api/queue/999");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("CUSTOMER_NOT_FOUND", (await response.Content.ReadFromJsonAsync<ErrorEnvelope>(Json))!.Error.Code);
    }

    [Fact]
    public async Task Next_serves_first_waiting_and_completes_previous()
    {
        var a = await AddAsync("A");
        var b = await AddAsync("B");

        var first = await (await _client.PostAsync("/api/queue/next", null)).Content.ReadFromJsonAsync<Customer>(Json);
        var second = await (await _client.PostAsync("/api/queue/next", null)).Content.ReadFromJsonAsync<Customer>(Json);

        Assert.Equal(a.Id, first!.Id);
        Assert.Equal("Serving", first.Status);
        Assert.Equal(b.Id, second!.Id);
        Assert.Equal(DateTimeKind.Utc, second.CreatedAt.Kind); // read back from the DB with "Z"

        var aNow = await _client.GetFromJsonAsync<Customer>($"/api/queue/{a.Id}", Json);
        Assert.Equal("Completed", aNow!.Status);
        Assert.NotNull(aNow.CompletedAt);
        Assert.Null(aNow.Position);
    }

    [Fact]
    public async Task Next_on_empty_queue_returns_404()
    {
        var response = await _client.PostAsync("/api/queue/next", null);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("QUEUE_EMPTY", (await response.Content.ReadFromJsonAsync<ErrorEnvelope>(Json))!.Error.Code);
    }

    [Fact]
    public async Task Delete_removes_customer()
    {
        var a = await AddAsync("A");
        var b = await AddAsync("B");

        Assert.Equal(HttpStatusCode.NoContent, (await _client.DeleteAsync($"/api/queue/{a.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"/api/queue/{a.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.DeleteAsync($"/api/queue/{a.Id}")).StatusCode);
        Assert.Equal(1, (await _client.GetFromJsonAsync<Customer>($"/api/queue/{b.Id}", Json))!.Position);
    }

    [Fact]
    public async Task Concurrent_next_calls_never_serve_the_same_customer_twice()
    {
        const int customers = 30;
        for (var i = 0; i < customers; i++) await AddAsync($"Customer {i}");

        // 40 simultaneous /next calls for 30 customers: 30 must succeed with distinct ids, 10 must get QUEUE_EMPTY.
        var responses = await Task.WhenAll(
            Enumerable.Range(0, customers + 10).Select(_ => _client.PostAsync("/api/queue/next", null)));

        var served = new List<int>();
        foreach (var r in responses.Where(r => r.StatusCode == HttpStatusCode.OK))
            served.Add((await r.Content.ReadFromJsonAsync<Customer>(Json))!.Id);

        Assert.Equal(customers, served.Count);
        Assert.Equal(customers, served.Distinct().Count());
        Assert.Equal(10, responses.Count(r => r.StatusCode == HttpStatusCode.NotFound));

        // Exactly one customer is being served at the end.
        Assert.Single((await _client.GetFromJsonAsync<List<Customer>>("/api/queue?status=Serving", Json))!);
        Assert.Equal(customers - 1, (await _client.GetFromJsonAsync<List<Customer>>("/api/queue?status=Completed", Json))!.Count);
    }
}
