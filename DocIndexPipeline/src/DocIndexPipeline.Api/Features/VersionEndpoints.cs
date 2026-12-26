using Dapper;
using DocIndexPipeline.Contracts;
using DocIndexPipeline.Infrastructure.Database;
using DocIndexPipeline.Services;
using System.Text;

namespace DocIndexPipeline.Features;

public static class VersionEndpoints
{
    public static IEndpointRouteBuilder MapVersionEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/v1/documents").WithTags("Versions");

        g.MapGet("/diff", async (string fromVersionId, string toVersionId,
            ISqliteConnectionFactory db, CancellationToken ct) =>
        {
            using var con = db.Create();
            con.Open();
            var rows = (await con.QueryAsync<(string Id, string? Text, string Status)>(
                "SELECT Id, ExtractedText, Status FROM DocumentVersions WHERE Id IN (@FromId, @ToId)",
                new { FromId = fromVersionId, ToId = toVersionId })).ToList();

            var from = rows.FirstOrDefault(r => r.Id == fromVersionId);
            var to = rows.FirstOrDefault(r => r.Id == toVersionId);
            if (from.Id is null || to.Id is null)
                return Results.Problem(title: "Versão não encontrada.", statusCode: StatusCodes.Status404NotFound);
            if (from.Status != "Indexed" || to.Status != "Indexed")
                return Results.Problem(title: "Ambas as versões precisam estar com status 'Indexed'.",
                    statusCode: StatusCodes.Status409Conflict);

            var oldLines = SplitLines(from.Text ?? string.Empty);
            var newLines = SplitLines(to.Text ?? string.Empty);
            return Results.Ok(DiffService.Compute(fromVersionId, toVersionId, oldLines, newLines));
        })
        .WithName("DiffVersions")
        .WithSummary("Diff textual estruturado entre duas versões (LCS)");

        return app;
    }

    private static IReadOnlyList<string> SplitLines(string text) =>
        text.Replace("\r\n", "\n").Split('\n', StringSplitOptions.None);
}
