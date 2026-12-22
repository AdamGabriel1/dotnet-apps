using System.Net;
using FluentAssertions;
using Xunit;

namespace SecretVault.IntegrationTests;

public class AuditTests : VaultApiTests
{
    public AuditTests(SecretVaultApiFactory factory) : base(factory)
    {
    }

    [Fact]
    public async Task Eventos_requeridos_sao_registrados_no_fluxo_completo()
    {
        var projectName = UniqueProjectName("auditoria");
        using var root = CreateRootClient();
        using var created = await CreateProjectAsync(root, projectName);
        created.StatusCode.Should().Be(HttpStatusCode.Created);

        var writer = await CreateTokenSuccessAsync(root, new
        {
            name = "escritor",
            project = projectName,
            environment = "dev",
            readMetadata = true,
            readValue = true,
            write = true,
        });
        using var writerClient = Factory.CreateClient();
        writerClient.DefaultRequestHeaders.Add("X-Vault-Token", writer.Token);

        await PutSecretAsync(writerClient, projectName, "dev", "CHAVE_A", "1");
        await PutSecretAsync(writerClient, projectName, "dev", "CHAVE_A", "2");
        await GetSecretAsync(writerClient, projectName, "dev", "CHAVE_A");
        await GetSecretAsync(writerClient, projectName, "dev", "CHAVE_A", version: 1);
        await writerClient.DeleteAsync($"api/v1/projects/{projectName}/envs/dev/secrets/CHAVE_A");

        var reader = await CreateTokenSuccessAsync(root, new
        {
            name = "negado",
            project = projectName,
            environment = "dev",
            readMetadata = true,
        });
        using var deniedClient = Factory.CreateClient();
        deniedClient.DefaultRequestHeaders.Add("X-Vault-Token", reader.Token);
        await GetSecretAsync(deniedClient, projectName, "dev", "CHAVE_A"); // read:value negado

        using var auditResponse = await QueryAuditAsync(root, $"project={projectName}&pageSize=100");
        var audit = await ReadJsonAsync<AuditPageResponse>(auditResponse);

        var events = audit.Items.Select(entry => entry.Event).ToList();
        events.Should().Contain("PROJECT_CREATED");
        events.Should().Contain("TOKEN_CREATED");
        events.Should().Contain("SECRET_WRITE");
        events.Should().Contain("SECRET_READ");
        events.Should().Contain("SECRET_DELETE");
        events.Should().Contain("ACCESS_DENIED");

        audit.Items.Should().Contain(entry =>
            entry.Event == "ACCESS_DENIED" && entry.SecretKey == "CHAVE_A");
    }

    [Fact]
    public async Task Filtro_por_projeto_isola_os_eventos()
    {
        var firstProject = UniqueProjectName("filtro-a");
        var secondProject = UniqueProjectName("filtro-b");
        using var root = CreateRootClient();
        await CreateProjectAsync(root, firstProject);
        await CreateProjectAsync(root, secondProject);

        var writer = await CreateTokenSuccessAsync(root, new
        {
            name = "escritor-a",
            project = firstProject,
            environment = "dev",
            readMetadata = true,
            readValue = true,
            write = true,
        });
        using var writerClient = Factory.CreateClient();
        writerClient.DefaultRequestHeaders.Add("X-Vault-Token", writer.Token);
        await PutSecretAsync(writerClient, firstProject, "dev", "CHAVE", "x");

        using var firstAudit = await QueryAuditAsync(root, $"project={firstProject}&pageSize=100");
        using var secondAudit = await QueryAuditAsync(root, $"project={secondProject}&pageSize=100");

        var firstEvents = (await ReadJsonAsync<AuditPageResponse>(firstAudit)).Items;
        var secondEvents = (await ReadJsonAsync<AuditPageResponse>(secondAudit)).Items;

        firstEvents.Should().NotBeEmpty();
        firstEvents.All(entry => entry.Project == firstProject).Should().BeTrue();
        secondEvents.Should().OnlyContain(entry => entry.Project == secondProject);
    }

    [Fact]
    public async Task Filtro_por_ator_retorna_apenas_o_token_especifico()
    {
        var projectName = UniqueProjectName("por-ator");
        using var root = CreateRootClient();
        using var created = await CreateProjectAsync(root, projectName);
        created.StatusCode.Should().Be(HttpStatusCode.Created);

        var actor = await CreateTokenSuccessAsync(root, new
        {
            name = "ator-filtrado",
            project = projectName,
            environment = "dev",
            readMetadata = true,
            readValue = true,
            write = true,
        });
        using var actorClient = Factory.CreateClient();
        actorClient.DefaultRequestHeaders.Add("X-Vault-Token", actor.Token);
        await PutSecretAsync(actorClient, projectName, "dev", "CHAVE", "v1");

        // outro ator (root) gera eventos no mesmo projeto: o filtro por ator deve isolá-los
        await PutSecretAsync(root, projectName, "dev", "CHAVE_DO_ROOT", "v1");

        using var response = await QueryAuditAsync(root, $"actor={actor.Id}&pageSize=100");
        var page = await ReadJsonAsync<AuditPageResponse>(response);

        page.Items.Should().NotBeEmpty();
        page.Items.Should().OnlyContain(entry => entry.ActorId == actor.Id.ToString("N"));
    }

    [Fact]
    public async Task Paginacao_retorna_metas_corretas()
    {
        var projectName = UniqueProjectName("paginacao");
        using var root = CreateRootClient();
        using var created = await CreateProjectAsync(root, projectName);
        created.StatusCode.Should().Be(HttpStatusCode.Created);

        var writer = await CreateTokenSuccessAsync(root, new
        {
            name = "escritor-pag",
            project = projectName,
            environment = "dev",
            readMetadata = true,
            readValue = true,
            write = true,
        });
        using var client = Factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Vault-Token", writer.Token);

        for (var i = 0; i < 3; i++)
        {
            await PutSecretAsync(client, projectName, "dev", $"CHAVE_{i}", "v");
        }

        using var response = await QueryAuditAsync(root, $"project={projectName}&page=1&pageSize=2");
        var page = await ReadJsonAsync<AuditPageResponse>(response);

        page.Items.Should().HaveCount(2);
        page.PageSize.Should().Be(2);
        page.Page.Should().Be(1);
        page.Total.Should().BeGreaterThanOrEqualTo(4); // project_created + 3 writes
        page.TotalPages.Should().Be((int)Math.Ceiling(page.Total / 2.0));
    }

    [Fact]
    public async Task Consulta_de_auditoria_sem_admin_e_negada()
    {
        var (client, project) = await CreateProjectWithTokenAsync();

        using var response = await QueryAuditAsync(client);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Detalhes_nunca_contem_valores_de_segredos()
    {
        var (client, project) = await CreateProjectWithTokenAsync();
        const string valorUltraSecreto = "ULTRASECRETO-982f-not-to-be-logged";
        await PutSecretAsync(client, project, "dev", "CHAVE_SECRETA", valorUltraSecreto);
        await GetSecretAsync(client, project, "dev", "CHAVE_SECRETA");

        using var root = CreateRootClient();
        using var response = await QueryAuditAsync(root, $"project={project}&pageSize=100");
        var raw = await response.Content.ReadAsStringAsync();

        raw.Should().NotContain(valorUltraSecreto,
            "a trilha de auditoria carrega metadados, nunca o conteúdo dos segredos");
    }
}
