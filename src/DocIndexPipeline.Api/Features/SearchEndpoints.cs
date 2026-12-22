using DocIndexPipeline.Contracts;
using DocIndexPipeline.Services;
using DocIndexPipeline.Validation;
using FluentValidation;

namespace DocIndexPipeline.Features;

public static class SearchEndpoints
{
    public static IEndpointRouteBuilder MapSearchEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/search", async ([AsParameters] SearchQuery query,
            IValidator<SearchQuery> validator, SearchService svc, CancellationToken ct) =>
        {
            var validation = await validator.ValidateAsync(query, ct);
            if (!validation.IsValid)
                return Results.ValidationProblem(validation.ToDictionary());

            var result = await svc.SearchAsync(query, ct);
            return Results.Ok(result);
        })
        .WithTags("Search")
        .WithName("SearchDocuments")
        .WithSummary("Busca full-text (SQLite FTS5) com filtros, snippets e relevância").WithDescription("Query string: tokens com prefixo implícito. Filtros: fileType (pdf|docx|csv), from/to (datas), tag (metadados), page/pageSize.");

        return app;
    }
}
