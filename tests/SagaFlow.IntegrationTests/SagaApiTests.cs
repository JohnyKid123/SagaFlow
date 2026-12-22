using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace SagaFlow.IntegrationTests;

public sealed class SagaApiTests : IClassFixture<SagaFlowApiFactory>
{
    private readonly HttpClient _client;

    public SagaApiTests(SagaFlowApiFactory factory)
    {
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task Health_returns_healthy()
    {
        var response = await _client.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Healthy", await response.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Definitions_lists_order_fulfillment_graph()
    {
        var response = await _client.GetAsync("/api/definitions");
        response.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var definition = doc.RootElement.EnumerateArray().Single();
        Assert.Equal("OrderFulfillment", definition.GetProperty("name").GetString());
        Assert.Equal(4, definition.GetProperty("steps").GetArrayLength());
        Assert.Equal("ReleaseInventory", definition.GetProperty("steps")[0].GetProperty("compensationHandler").GetString());
    }

    [Fact]
    public async Task Start_happy_path_completes()
    {
        var saga = await StartAsync(HappyOrder("ORD-H1"));
        Assert.Equal("completed", saga.GetProperty("status").GetString());
        Assert.Equal(4, saga.GetProperty("steps").GetArrayLength());
    }

    [Fact]
    public async Task Get_by_id_returns_started_saga()
    {
        var started = await StartAsync(HappyOrder("ORD-H2"));
        var id = started.GetProperty("id").GetGuid();
        var response = await _client.GetAsync($"/api/sagas/{id}");
        response.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(id, doc.RootElement.GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task List_includes_started_saga()
    {
        var started = await StartAsync(HappyOrder("ORD-H3"));
        var id = started.GetProperty("id").GetGuid();
        var response = await _client.GetAsync("/api/sagas");
        response.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Contains(doc.RootElement.EnumerateArray(), e => e.GetProperty("id").GetGuid() == id);
    }

    [Fact]
    public async Task Timeline_contains_forward_steps()
    {
        var started = await StartAsync(HappyOrder("ORD-H4"));
        var id = started.GetProperty("id").GetGuid();
        var response = await _client.GetAsync($"/api/sagas/{id}/timeline");
        response.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var kinds = doc.RootElement.GetProperty("events").EnumerateArray().Select(e => e.GetProperty("kind").GetString()).ToArray();
        Assert.Contains("saga.created", kinds);
        Assert.Contains("step.forward", kinds);
        Assert.Contains("saga.completed", kinds);
    }

    [Fact]
    public async Task Idempotency_key_returns_same_saga()
    {
        using var firstRequest = new HttpRequestMessage(HttpMethod.Post, "/api/sagas")
        {
            Content = JsonContent(HappyOrder("ORD-IDEM"))
        };
        firstRequest.Headers.Add("Idempotency-Key", "http-idem-1");
        var first = await _client.SendAsync(firstRequest);
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        using var firstDoc = JsonDocument.Parse(await first.Content.ReadAsStringAsync());
        var id = firstDoc.RootElement.GetProperty("id").GetGuid();

        using var secondRequest = new HttpRequestMessage(HttpMethod.Post, "/api/sagas")
        {
            Content = JsonContent(HappyOrder("ORD-IDEM"))
        };
        secondRequest.Headers.Add("Idempotency-Key", "http-idem-1");
        var second = await _client.SendAsync(secondRequest);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        using var secondDoc = JsonDocument.Parse(await second.Content.ReadAsStringAsync());
        Assert.Equal(id, secondDoc.RootElement.GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task Payment_failure_compensates()
    {
        var saga = await StartAsync(FaultOrder("ORD-F2", failStep: "ChargePayment"));
        Assert.Equal("compensated", saga.GetProperty("status").GetString());
        Assert.Contains(saga.GetProperty("steps").EnumerateArray(), s =>
            s.GetProperty("stepName").GetString() == "ReserveInventory" &&
            s.GetProperty("direction").GetString() == "compensation");
    }

    [Fact]
    public async Task Shipment_failure_compensates_in_reverse()
    {
        var saga = await StartAsync(FaultOrder("ORD-F3", failStep: "ScheduleShipment"));
        Assert.Equal("compensated", saga.GetProperty("status").GetString());
        var compensations = saga.GetProperty("steps").EnumerateArray()
            .Where(s => s.GetProperty("direction").GetString() == "compensation")
            .Select(s => s.GetProperty("stepName").GetString()!)
            .ToArray();
        Assert.Equal(["ChargePayment", "ReserveInventory"], compensations);
    }

    [Fact]
    public async Task Confirmation_failure_compensates_three_steps()
    {
        var saga = await StartAsync(FaultOrder("ORD-F4", failStep: "SendConfirmation"));
        Assert.Equal("compensated", saga.GetProperty("status").GetString());
        var compensations = saga.GetProperty("steps").EnumerateArray()
            .Where(s => s.GetProperty("direction").GetString() == "compensation")
            .Select(s => s.GetProperty("stepName").GetString()!)
            .ToArray();
        Assert.Equal(["ScheduleShipment", "ChargePayment", "ReserveInventory"], compensations);
    }

    [Fact]
    public async Task Compensation_failure_lands_in_dlq_and_resume_succeeds()
    {
        var saga = await StartAsync("""
            {"definitionName":"OrderFulfillment","input":{"orderId":"ORD-DLQ","customerId":"C1","sku":"SKU-42","quantity":1,"amount":20,"currency":"USD","email":"buyer@example.com","faults":{"failStep":"ScheduleShipment","failCompensationTimes":{"ChargePayment":1}}}}
            """);
        Assert.Equal("faulted", saga.GetProperty("status").GetString());
        var id = saga.GetProperty("id").GetGuid();

        var resume = await _client.PostAsync($"/api/sagas/{id}/resume", JsonContent("{}"));
        resume.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await resume.Content.ReadAsStringAsync());
        Assert.Equal("compensated", doc.RootElement.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Resume_completed_saga_returns_conflict()
    {
        var saga = await StartAsync(HappyOrder("ORD-R1"));
        var id = saga.GetProperty("id").GetGuid();
        var resume = await _client.PostAsync($"/api/sagas/{id}/resume", JsonContent("{}"));
        Assert.Equal(HttpStatusCode.Conflict, resume.StatusCode);
        Assert.Equal("application/problem+json", resume.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Cancel_completed_saga_returns_conflict()
    {
        var saga = await StartAsync(HappyOrder("ORD-C1"));
        var id = saga.GetProperty("id").GetGuid();
        var cancel = await _client.PostAsync($"/api/sagas/{id}/cancel", null);
        Assert.Equal(HttpStatusCode.Conflict, cancel.StatusCode);
    }

    [Fact]
    public async Task Missing_saga_returns_problem_details()
    {
        var response = await _client.GetAsync($"/api/sagas/{Guid.NewGuid()}");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(404, doc.RootElement.GetProperty("status").GetInt32());
    }

    [Fact]
    public async Task Unknown_definition_returns_bad_request()
    {
        var response = await _client.PostAsync("/api/sagas", JsonContent("""{"definitionName":"Nope","input":{}}"""));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Metrics_prometheus_endpoint_exposes_counters()
    {
        await StartAsync(HappyOrder("ORD-M1"));
        var response = await _client.GetAsync("/metrics");
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("sagaflow_sagas_started_total", body);
        Assert.Contains("# TYPE sagaflow_sagas_completed_total counter", body);
    }

    [Fact]
    public async Task Metrics_json_endpoint_returns_snapshot()
    {
        var response = await _client.GetAsync("/metrics/json");
        response.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.True(doc.RootElement.TryGetProperty("sagasStarted", out _));
    }

    [Fact]
    public async Task Swagger_document_is_available()
    {
        var response = await _client.GetAsync("/swagger/v1/swagger.json");
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("SagaFlow", body);
        Assert.Contains("/api/sagas", body);
    }

    [Fact]
    public async Task Transient_payment_failures_still_complete()
    {
        var saga = await StartAsync("""
            {"definitionName":"OrderFulfillment","input":{"orderId":"ORD-T1","customerId":"C1","sku":"SKU-42","quantity":1,"amount":20,"currency":"USD","email":"buyer@example.com","faults":{"transientFailures":{"ChargePayment":2}}}}
            """);
        Assert.Equal("completed", saga.GetProperty("status").GetString());
        var charge = saga.GetProperty("steps").EnumerateArray()
            .Single(s => s.GetProperty("stepName").GetString() == "ChargePayment" && s.GetProperty("direction").GetString() == "forward");
        Assert.Equal(3, charge.GetProperty("attemptCount").GetInt32());
    }

    [Fact]
    public async Task List_can_filter_by_status()
    {
        await StartAsync(HappyOrder("ORD-L1"));
        var response = await _client.GetAsync("/api/sagas?status=completed");
        response.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.All(doc.RootElement.EnumerateArray(), e => Assert.Equal("completed", e.GetProperty("status").GetString()));
    }

    private async Task<JsonElement> StartAsync(string json)
    {
        var response = await _client.PostAsync("/api/sagas", JsonContent(json));
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, body);
        using var doc = JsonDocument.Parse(body);
        return doc.RootElement.Clone();
    }

    private static StringContent JsonContent(string json) =>
        new(json, Encoding.UTF8, "application/json");

    private static string HappyOrder(string orderId) =>
        "{\"definitionName\":\"OrderFulfillment\",\"input\":{\"orderId\":\"" + orderId + "\",\"customerId\":\"C1\",\"sku\":\"SKU-42\",\"quantity\":1,\"amount\":49.99,\"currency\":\"USD\",\"email\":\"buyer@example.com\"}}";

    private static string FaultOrder(string orderId, string failStep) =>
        "{\"definitionName\":\"OrderFulfillment\",\"input\":{\"orderId\":\"" + orderId + "\",\"customerId\":\"C1\",\"sku\":\"SKU-42\",\"quantity\":1,\"amount\":49.99,\"currency\":\"USD\",\"email\":\"buyer@example.com\",\"faults\":{\"failStep\":\"" + failStep + "\"}}}";
}
