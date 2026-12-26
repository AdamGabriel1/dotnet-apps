using DocIndexPipeline.Contracts;
using FluentValidation;

namespace DocIndexPipeline.Validation;

public sealed class SearchQueryValidator : AbstractValidator<SearchQuery>
{
    private static readonly string[] AllowedTypes = ["pdf", "docx", "csv"];

    public SearchQueryValidator()
    {
        RuleFor(x => x.Q).NotEmpty().WithMessage("Parâmetro 'q' é obrigatório.").MaximumLength(512);
        RuleFor(x => x.Page).GreaterThanOrEqualTo(1);
        RuleFor(x => x.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.FileType)
            .Must(f => f is null || AllowedTypes.Contains(f))
            .WithMessage($"fileType deve ser um de: {string.Join(", ", AllowedTypes)}.");
        RuleFor(x => x.From)
            .LessThanOrEqualTo(x => x.To)
            .When(x => !string.IsNullOrWhiteSpace(x.From) && !string.IsNullOrWhiteSpace(x.To))
            .WithMessage("'from' deve ser menor ou igual a 'to'.");
    }
}

public static class ValidationRegistration
{
    public static IServiceCollection AddValidators(this IServiceCollection services)
    {
        services.AddValidatorsFromAssemblyContaining<SearchQueryValidator>();
        return services;
    }
}
