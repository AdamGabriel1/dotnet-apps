using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DocIndexPipeline.Contracts;
using DocIndexPipeline.Infrastructure.Queue;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DocIndexPipeline.IntegrationTests;

public sealed class GopulseQueueTests(DocIndexApiFactory factory) : IClassFixture<DocIndexApiFactory>
{
    private sealed class FakeGopulse : HttpMessageHandler
    {
        public HttpStatusCode Status = HttpStatusCode.Created;
        public JsonElement Job;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Job = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct)).RootElement.Clone();
            return new HttpResponseMessage(Status);
        }
    }

    [Fact]
    public async Task Job_Do_Gopulse_Processa_E_Fila_Local_Assume_Se_Ele_Cair()
    {
        var gopulse = new FakeGopulse();
        using var app = factory.WithWebHostBuilder(b =>
        {
            b.UseSetting("Gopulse:Url", "http://gopulse.test");
            b.UseSetting("Gopulse:CallbackUrl", "http://docindex.test");
            b.UseSetting("Gopulse:Secret", "segredo-de-teste-123");
            b.ConfigureServices(s => s.AddHttpClient<GopulseJobQueue>().ConfigurePrimaryHttpMessageHandler(() => gopulse));
        });
        var client = app.CreateClient();

        var id = await UploadAsync(client, "fila.csv", "a;b\nfila;1\n");
        (await StatusAsync(client, id)).Should().Be("Pending", "só o gopulse deve disparar o processamento");

        var payload = gopulse.Job.GetProperty("payload");
        payload.GetProperty("url").GetString().Should().Be("http://docindex.test/internal/process");
        gopulse.Job.ToString().Should().NotContain("segredo-de-teste-123");
        var signature = payload.GetProperty("headers").GetProperty(GopulseJobQueue.SignatureHeader).GetString()!;

        (await ProcessAsync(client, payload.GetProperty("body"), "FF")).Should().Be(HttpStatusCode.Unauthorized);
        (await ProcessAsync(client, payload.GetProperty("body"), signature)).Should().Be(HttpStatusCode.OK);
        (await StatusAsync(client, id)).Should().Be("Indexed");

        gopulse.Status = HttpStatusCode.ServiceUnavailable;
        var second = await UploadAsync(client, "local.csv", "a;b\nlocal;2\n");
        for (var i = 0; i < 100 && await StatusAsync(client, second) != "Indexed"; i++) await Task.Delay(100);
        (await StatusAsync(client, second)).Should().Be("Indexed");
    }

    private static async Task<HttpStatusCode> ProcessAsync(HttpClient client, JsonElement body, string signature)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/internal/process") { Content = JsonContent.Create(body) };
        request.Headers.Add(GopulseJobQueue.SignatureHeader, signature);
        return (await client.SendAsync(request)).StatusCode;
    }

    private static async Task<string> UploadAsync(HttpClient client, string name, string content)
    {
        using var form = new MultipartFormDataContent { { new StringContent(content), "files", name } };
        var response = await client.PostAsync("/api/v1/documents/ingest", form);
        return (await response.Content.ReadFromJsonAsync<IngestResult>())!.Documents[0].DocumentId;
    }

    private static async Task<string> StatusAsync(HttpClient client, string id) =>
        (await client.GetFromJsonAsync<DocumentStatusResponse>($"/api/v1/documents/{id}"))!.Status;
}
