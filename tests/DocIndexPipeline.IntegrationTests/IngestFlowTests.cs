using System.Net;
using System.Net.Http.Json;
using System.Text;
using DocIndexPipeline.Contracts;
using FluentAssertions;
using Xunit;

namespace DocIndexPipeline.IntegrationTests;

public sealed class IngestFlowTests : IClassFixture<DocIndexApiFactory>, IAsyncLifetime
{
    private readonly DocIndexApiFactory _factory;
    private HttpClient _client = null!;

    public IngestFlowTests(DocIndexApiFactory factory) => _factory = factory;

    public async Task InitializeAsync()
    {
        _client = _factory.CreateClient();
        // aguarda readiness (migrations + worker no ar)
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (DateTime.UtcNow < deadline)
        {
            var ready = await _client.GetAsync("/readyz");
            if (ready.IsSuccessStatusCode) return;
            await Task.Delay(200);
        }
        throw new TimeoutException("API não ficou pronta a tempo.");
    }

    Task IAsyncLifetime.DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Upload_Duplicado_Deve_Retornar_Status_Duplicate_Sem_Reprocessar()
    {
        const string content = "titulo;valor\nrelatorio anual;100\n";
        var first = await UploadAsync("relatorio.csv", content, externalKey: "rel-v1");
        var second = await UploadAsync("relatorio.csv", content, externalKey: "rel-v2");

        var doc1 = await WaitForTerminalAsync(first.DocumentId);

        doc1.Status.Should().Be("Indexed");
        second.Status.Should().Be("Duplicate");
        second.DocumentId.Should().Be(first.DocumentId);
    }

    [Fact]
    public async Task Novo_Conteudo_Mesmo_ExternalKey_Deve_Criar_Versao_2()
    {
        await UploadAsync("contrato.csv", "clausula;valor\na;1\n", externalKey: "contrato-001");
        var second = await UploadAsync("contrato.csv", "clausula;valor\na;1\nb;2\n", externalKey: "contrato-001");

        second.Version.Should().Be(2);

        var doc = await WaitForTerminalAsync(second.DocumentId);
        doc.CurrentVersion.Should().Be(2);
        doc.Versions.Should().HaveCount(2);

        var diff = await _client.GetFromJsonAsync<DiffResponse>(
            $"/api/v1/documents/diff?fromVersionId={doc.Versions[1].VersionId}&toVersionId={doc.Versions[0].VersionId}");
        diff.Should().NotBeNull();
        diff!.Added.Should().Be(1);
        diff.Lines.Should().Contain(l => l.Type == "+" && l.Text == "b;2");
    }

    [Fact]
    public async Task Busca_Fts5_Deve_Retornar_Snippet_E_Score()
    {
        await UploadAsync("ata.csv", "pauta;decisao\ncontratar plataforma de busca;aprovado\n", externalKey: "ata-001");
        await UploadAsync("outro.csv", "pauta;decisao\nreforma do estoque;pendente\n", externalKey: "ata-002");

        // aguarda indexação
        var deadline = DateTime.UtcNow.AddSeconds(30);
        SearchResponse? result = null;
        while (DateTime.UtcNow < deadline)
        {
            var response = await _client.GetFromJsonAsync<SearchResponse>("/api/v1/search?q=plataforma");
            if (response is { Total: >= 1 })
            {
                result = response;
                break;
            }
            await Task.Delay(200);
        }

        result.Should().NotBeNull("a busca FTS5 deveria retornar o documento indexado");
        result!.Total.Should().Be(1);
        var hit = result.Items[0];
        hit.FileType.Should().Be("csv");
        hit.Snippet.Should().Contain("<mark>plataforma</mark>");
    }

    [Fact]
    public async Task Interface_Web_E_Listagem_Devem_Responder()
    {
        var page = await _client.GetAsync("/");
        page.StatusCode.Should().Be(HttpStatusCode.OK);
        (await page.Content.ReadAsStringAsync()).Should().Contain("app.js");

        var sent = await UploadAsync("lista.csv", "a;b\nlistagem;1\n", externalKey: "lista-001");
        await WaitForTerminalAsync(sent.DocumentId);

        var list = await _client.GetFromJsonAsync<DocumentListResponse>("/api/v1/documents?status=Indexed&pageSize=100");
        list!.Items.Should().ContainSingle(d => d.DocumentId == sent.DocumentId && d.Status == "Indexed" && d.Version == 1);
        list.Total.Should().Be(list.Items.Count);

        (await _client.GetAsync("/api/v1/documents?pageSize=0")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    private async Task<IngestResultItem> UploadAsync(string fileName, string content, string externalKey)
    {
        using var form = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(Encoding.UTF8.GetBytes(content));
        form.Add(fileContent, "files", fileName);
        form.Add(new StringContent(externalKey), "externalKey");

        var response = await _client.PostAsync("/api/v1/documents/ingest", form);
        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        var result = await response.Content.ReadFromJsonAsync<IngestResult>();
        result.Should().NotBeNull();
        result!.Documents.Should().ContainSingle();
        return result.Documents[0];
    }

    private async Task<DocumentStatusResponse> WaitForTerminalAsync(string documentId)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (DateTime.UtcNow < deadline)
        {
            var doc = await _client.GetFromJsonAsync<DocumentStatusResponse>($"/api/v1/documents/{documentId}");
            if (doc is not null && doc.Status is "Indexed" or "Failed" or "Duplicate")
                return doc;
            await Task.Delay(150);
        }
        throw new TimeoutException($"Documento {documentId} não atingiu estado terminal a tempo.");
    }
}
