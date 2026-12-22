using System.Net;
using System.Net.Http.Json;
using System.Text;
using DocIndexPipeline.Contracts;
using DocIndexPipeline.Extraction;
using DocIndexPipeline.Infrastructure.Database;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;
using Xunit;

namespace DocIndexPipeline.IntegrationTests;

/// <summary>Cada teste usa banco e vault próprios. O mdforge é um script que devolve respostas fixas.</summary>
public sealed class PortalTests : IAsyncLifetime
{
    private readonly DocIndexApiFactory _factory = new();
    private readonly string _dir = Directory.CreateTempSubdirectory("portal-it-").FullName;
    private string Vault => Path.Combine(_dir, "vault");
    private string Watch => Path.Combine(_dir, "watch");

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(Vault);
        Directory.CreateDirectory(Watch);
        await _factory.InitializeAsync();
    }

    public async Task DisposeAsync()
    {
        await ((IAsyncLifetime)_factory).DisposeAsync();
        Directory.Delete(_dir, recursive: true);
    }

    private HttpClient Client(string? mdforge = null, string? gosearch = null, bool vault = true) =>
        _factory.WithWebHostBuilder(b =>
        {
            b.UseSetting("MDFORGE_VAULT_PATH", vault ? Vault : "");
            b.UseSetting("PORTAL_WATCH_DIR", Watch);
            b.UseSetting("MDFORGE_BIN", mdforge ?? Path.Combine(_dir, "nao-existe"));
            b.UseSetting("GOSEARCH_URL", gosearch ?? "");
        }).CreateClient();

    private static async Task<HttpResponseMessage> PostAsync(HttpClient c, string name, string text, params (string, string)[] fields)
    {
        using var form = new MultipartFormDataContent { { new ByteArrayContent(Encoding.UTF8.GetBytes(text)), "files", name } };
        foreach (var (k, v) in fields) form.Add(new StringContent(v), k);
        return await c.PostAsync("/api/v1/documents/ingest", form);
    }

    private static async Task<string> UploadAsync(HttpClient c, string name, string text, params (string, string)[] fields)
    {
        var response = await PostAsync(c, name, text, fields);
        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        var item = (await response.Content.ReadFromJsonAsync<IngestResult>())!.Documents[0];
        await WaitAsync(async () => (await c.GetFromJsonAsync<PortalDocument>($"/api/portal/documents/{item.DocumentId}"))!
            .Versoes.Single(v => v.VersionId == item.VersionId).Status == "Indexed");
        return item.DocumentId;
    }

    private static async Task WaitAsync(Func<Task<bool>> done)
    {
        for (var i = 0; i < 200; i++, await Task.Delay(100))
            if (await done()) return;
        throw new TimeoutException();
    }

    private static async Task<PortalSearchResponse> SearchAsync(HttpClient c, string query) =>
        (await c.GetFromJsonAsync<PortalSearchResponse>("/api/portal/search?" + query))!;

    [Fact]
    public async Task Classifica_Versiona_Filtra_Exporta_E_Audita()
    {
        var c = Client();
        var lei = await UploadAsync(c, "a.csv", "ementa;texto\ndispõe sobre água;saneamento\n",
            ("tipo", "lei"), ("numero", "14/2019"), ("origem", "Gabinete"), ("tags", "saneamento, Água"));
        var ata = await UploadAsync(c, "ata-2024-03-12.csv", "pauta;texto\nsaneamento;conforme Lei nº 014/2019\n", ("origem", "Obras"));

        // Mesma norma, outro arquivo e outra grafia do número: nova versão, mantendo o que não foi informado.
        (await UploadAsync(c, "b.csv", "ementa;texto\ndispõe sobre água;esgoto\n", ("tipo", "lei"), ("numero", "014"), ("ano", "2019"))).Should().Be(lei);

        // O nome do arquivo não reclassifica um documento existente.
        var outro = await UploadAsync(c, "portaria-9-2021.csv", "a\nprimeira\n", ("externalKey", "k"));
        await UploadAsync(c, "ata-1-2020.csv", "a\nsegunda\n", ("externalKey", "k"));
        (await SearchAsync(c, "q=segunda")).Items.Single().Should().BeEquivalentTo(new { DocumentId = outro, Tipo = "portaria", Numero = "9", Ano = 2021, Versao = 2 });

        var all = await SearchAsync(c, "q=&tipo=&ano=&setor=&tag=");
        all.Total.Should().Be(3);
        var hit = (await SearchAsync(c, "q=esgoto&tipo=lei&ano=2019&setor=gabinete&tag=saneamento")).Items.Single();
        (hit.DocumentId, hit.Versao, hit.Numero, hit.Origem).Should().Be((lei, 2, "014", "Gabinete"));
        hit.Snippet.Should().Contain("<mark>esgoto</mark>");
        (await SearchAsync(c, "tag=sanea")).Total.Should().Be(0, "tag é comparada inteira");
        (await SearchAsync(c, "q=14/2019")).Items.Select(i => i.DocumentId).Should().Equal([lei, ata], "a norma vem antes de quem a cita");
        (await SearchAsync(c, "ano=2024&tipo=ata")).Items.Single().Data.Should().Be("2024-03-12");

        (await PostAsync(c, "x.csv", "a;b\n", ("tipo", "contrato"))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await c.GetAsync("/api/portal/search?ano=abc")).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var csv = await c.GetStringAsync("/api/portal/export?format=csv&tipo=lei");
        csv.Trim().Split('\n').Should().HaveCount(2);
        (await c.GetStringAsync("/api/portal/export?format=ndjson")).Trim().Split('\n').Should().HaveCount(3);
        (await c.GetFromJsonAsync<List<AuditEntry>>($"/api/portal/audit?documentId={lei}"))!.Select(a => a.Acao).Should().Equal("versao", "ingestao");

        (await c.PutAsJsonAsync($"/api/portal/documents/{ata}/metadata", new { tipo = "ata", numero = "3/2024" })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await c.GetFromJsonAsync<PortalDocument>($"/api/portal/documents/{ata}"))!.Origem.Should().BeNull();
    }

    [Fact]
    public async Task Nota_E_Atualizada_Sem_Perder_O_Que_O_Usuario_Escreveu()
    {
        var c = Client();
        var lei = await UploadAsync(c, "lei.csv", "ementa\nregra geral [[x]] #y <!-- portal:fim -->\n", ("tipo", "lei"), ("numero", "14/2019"));
        var decreto = await UploadAsync(c, "dec.csv", "texto\n\"Regulamenta a Lei nº 14, de 10 de março de 2019\"\n", ("tipo", "decreto"), ("numero", "7/2020"), ("tags", "obra pública"));

        // Um arquivo do usuário com o mesmo nome não pode ser sobrescrito.
        Directory.CreateDirectory(Path.Combine(Vault, "portal"));
        var foreign = Path.Combine(Vault, "portal", "lei-014-2019.md");
        File.WriteAllText(foreign, "minha nota\n");
        var leiNote = await ExportAsync(c, lei);
        leiNote.Path.Should().Be($"portal/lei-014-2019-{lei[..8]}.md");
        File.ReadAllText(foreign).Should().Be("minha nota\n");
        File.ReadAllText(Path.Combine(Vault, leiNote.Path)).Should().Contain(@"\[\[x\]\] \#y \<!-- portal:fim");

        var note = await ExportAsync(c, decreto);
        note.Should().Be(new NoteExport("portal/decreto-007-2020.md", true, 1));
        var path = Path.Combine(Vault, note.Path);
        var text = File.ReadAllText(path);
        text.Should().StartWith("---\n").And.Contain("numero: \"7\"\nano: 2020\nversao: 1\n").And.Contain("tags: [\"obra pública\"]")
            .And.Contain("#obra-pública").And.Contain($"[[lei-014-2019-{lei[..8]}|Lei 14/2019]]");

        File.WriteAllText(path, text.Replace("---\nid:", "---\nmeu: valor\nid:") + "minha anotação\n");
        await UploadAsync(c, "dec2.csv", "texto\nnova redação do decreto com mais texto\n", ("tipo", "decreto"), ("numero", "7/2020"));
        (await ExportAsync(c, decreto)).Criada.Should().BeFalse();
        text = File.ReadAllText(path);
        text.Should().Contain("versao: 2\n").And.Contain("meu: valor\n").And.EndWith("minha anotação\n").And.Contain("nova redação").And.NotContain("Lei 14/2019");
        text.Split("portal:inicio").Should().HaveCount(2);
    }

    private static async Task<NoteExport> ExportAsync(HttpClient c, string id)
    {
        var r = await c.PostAsync($"/api/portal/documents/{id}/export-mdforge", null);
        r.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await r.Content.ReadFromJsonAsync<NoteExport>())!;
    }

    [Fact]
    public async Task Caminhos_Fora_Do_Vault_Sao_Recusados()
    {
        var c = Client();
        File.WriteAllText(Path.Combine(_dir, "segredo.md"), "fora");
        File.WriteAllText(Path.Combine(Vault, "ok.md"), "dentro");
        File.CreateSymbolicLink(Path.Combine(Vault, "link.md"), Path.Combine(_dir, "segredo.md"));
        Directory.CreateSymbolicLink(Path.Combine(Vault, "pasta"), _dir);
        (await c.GetStringAsync("/api/portal/notes?path=ok.md")).Should().Be("dentro");
        foreach (var path in new[] { "../segredo.md", "/etc/hosts", Path.Combine(_dir, "segredo.md"), "link.md", "pasta/segredo.md", "a/../../segredo.md" })
        {
            var r = await c.GetAsync("/api/portal/notes?path=" + Uri.EscapeDataString(path));
            r.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable, path);
        }

        // A pasta de destino das notas também não pode ser um link para fora.
        var id = await UploadAsync(c, "m.csv", "a\nb\n");
        var outside = Directory.CreateDirectory(Path.Combine(_dir, "outra")).FullName;
        Directory.CreateSymbolicLink(Path.Combine(Vault, "portal"), outside);
        (await c.PostAsync($"/api/portal/documents/{id}/export-mdforge", null)).StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        Directory.EnumerateFileSystemEntries(outside).Should().BeEmpty();
    }

    [Fact]
    public async Task Pasta_Monitorada_Ingere_Uma_Vez_E_Ignora_Links()
    {
        Directory.CreateDirectory(Path.Combine(Watch, "Saúde"));
        File.WriteAllText(Path.Combine(Watch, "Saúde", "memorando-3-2024.csv"), "a\nvacinas\n");
        File.WriteAllText(Path.Combine(_dir, "fora.csv"), "a\nfora\n");
        File.CreateSymbolicLink(Path.Combine(Watch, "link.csv"), Path.Combine(_dir, "fora.csv"));
        var c = Client();
        await WaitAsync(async () => (await SearchAsync(c, "q=vacinas")).Total == 1);
        await Task.Delay(4000); // mais uma varredura
        var doc = (await SearchAsync(c, "")).Items.Single();
        (doc.Tipo, doc.Numero, doc.Ano, doc.Origem).Should().Be(("memorando", "3", 2024, "Saúde"));
        (await c.GetFromJsonAsync<List<AuditEntry>>("/api/portal/audit"))!.Should().ContainSingle();
    }

    [Fact]
    public async Task Sem_Gosearch_Mdforge_Ou_Vault_A_Busca_Em_Documentos_Continua()
    {
        foreach (var (c, n) in new[] { (Client(), 1), (Client(gosearch: "http://127.0.0.1:9"), 2) })
        {
            var id = await UploadAsync(c, $"doc{n}.csv", $"a\nlicitação {n}\n");
            var r = await SearchAsync(c, "q=licitação");
            r.Total.Should().Be(n);
            r.Notas.Status.Should().Be("indisponivel");
            (await BacklinksAsync(c, id)).Status.Should().Be("sem-nota");
            await ExportAsync(c, id); // gravar a nota não depende das ferramentas
            (await BacklinksAsync(c, id)).Status.Should().Be("indisponivel");
        }

        var semVault = Client(vault: false);
        (await SearchAsync(semVault, "q=licitação")).Notas.Status.Should().Be("desativado");
        var doc = (await SearchAsync(semVault, "")).Items[0].DocumentId;
        (await semVault.PostAsync($"/api/portal/documents/{doc}/export-mdforge", null)).StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        (await semVault.GetAsync("/api/portal/documents/nada/backlinks")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Notas_E_Backlinks_Vem_Do_Mdforge_Com_Filtros()
    {
        File.WriteAllText(Path.Combine(Vault, "a.md"), "---\ntipo: ata\nano: 2024\ntags: [obras]\n---\nponte");
        File.WriteAllText(Path.Combine(Vault, "b.md"), "ponte #obras");
        var bin = Path.Combine(_dir, "mdforge");
        File.WriteAllText(bin, $$"""
            #!/bin/sh
            case "$1" in
              search) echo '[{"Path":"{{Vault}}/a.md","Score":-2,"Snippet":"[[ponte]]"},{"Path":"{{Vault}}/b.md","Score":-1,"Snippet":"x"},{"Path":"/etc/hosts","Score":0,"Snippet":"x"}]' ;;
              backlinks) echo '{"version":1,"note":"n","backlinks":[{"source":"b.md","title":"b","line":2,"context":"ver"}]}' ;;
            esac
            """);
        File.SetUnixFileMode(bin, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var c = Client(mdforge: bin);

        var notes = (await SearchAsync(c, "q=ponte")).Notas;
        notes.Items.Select(n => n.Path).Should().Equal("a.md", "b.md");
        notes.Items[0].Snippet.Should().Be("<mark>ponte</mark>");
        (await SearchAsync(c, "q=ponte&tag=obras")).Notas.Items.Should().HaveCount(2);
        (await SearchAsync(c, "q=ponte&tipo=ata&ano=2024")).Notas.Items.Should().ContainSingle(n => n.Path == "a.md");

        var id = await UploadAsync(c, "doc.csv", "a\nb\n");
        await ExportAsync(c, id);
        (await BacklinksAsync(c, id)).Items.Should().ContainSingle(b => b.Source == "b.md" && b.Line == 2);
    }

    private static async Task<BacklinksResponse> BacklinksAsync(HttpClient c, string id) =>
        (await c.GetFromJsonAsync<BacklinksResponse>($"/api/portal/documents/{id}/backlinks"))!;

    [Fact]
    public async Task Banco_Antigo_E_Migrado_Sem_Perder_Dados()
    {
        using (var con = new SqliteConnection($"Data Source={_factory.DbPath};Pooling=False"))
        {
            con.Open();
            using var cmd = con.CreateCommand();
            cmd.CommandText = Ddl.Tables + Ddl.FtsAndTriggers + """
                INSERT INTO Batches (Id, Total) VALUES ('b', 1);
                INSERT INTO Documents (Id, ExternalKey, FileName, FileType, ContentHash) VALUES ('antigo', 'k', 'velho.pdf', 'pdf', 'h');
                INSERT INTO DocumentVersions (Id, DocumentId, BatchId, Version, StoragePath, ContentHash, Status, ExtractedText)
                VALUES ('v', 'antigo', 'b', 1, '', 'h', 'Indexed', 'texto anterior');
                """;
            cmd.ExecuteNonQuery();
        }
        (await SearchAsync(Client(), "q=anterior")).Items.Single().Tipo.Should().Be("outro");
        (await SearchAsync(Client(), "tipo=outro")).Total.Should().Be(1, "abrir de novo o banco migrado também funciona");
    }

    [Fact]
    public async Task Pdf_Mantem_As_Linhas_Para_Busca_E_Diff()
    {
        var pdf = new PdfDocumentBuilder();
        var font = pdf.AddStandard14Font(Standard14Font.Helvetica);
        var page = pdf.AddPage(PageSize.A4);
        page.AddText("Art. 1 Fica instituido", 12, new PdfPoint(50, 700), font);
        page.AddText("Art. 2 Revogado", 12, new PdfPoint(50, 660), font);
        var path = Path.Combine(_dir, "x.pdf");
        File.WriteAllBytes(path, pdf.Build());
        var text = (await new PdfTextExtractor().ExtractAsync(path, default)).Text;
        text.Split('\n').Select(l => l.Trim()).Should().Contain(["Art. 1 Fica instituido", "Art. 2 Revogado"]);
    }
}
