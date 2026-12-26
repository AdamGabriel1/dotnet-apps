using FluentValidation;
using SecretVault.Core.Contracts;
using SecretVault.Core.Domain;

namespace SecretVault.Core.Validation;

/// <summary>Contratos validados com FluentValidation antes de tocar o domínio.</summary>

public sealed class CreateProjectRequestValidator : AbstractValidator<CreateProjectRequest>
{
    public CreateProjectRequestValidator()
    {
        RuleFor(x => x.Name)
            .NotEmpty()
            .Matches("^[a-z][a-z0-9-]{1,62}$")
            .WithMessage("o nome do projeto deve ser um slug minúsculo (a-z, 0-9 e '-'), iniciando por letra, com 2 a 63 caracteres");

        RuleFor(x => x.Description)
            .MaximumLength(500);
    }
}

public sealed class SetSecretRequestValidator : AbstractValidator<SetSecretRequest>
{
    public const int MaxValueBytes = 256 * 1024;

    public SetSecretRequestValidator()
    {
        RuleFor(x => x.Value)
            .NotNull()
            .Must(v => System.Text.Encoding.UTF8.GetByteCount(v) <= MaxValueBytes)
            .WithMessage($"o valor do segredo não pode exceder {MaxValueBytes / 1024} KiB");
    }
}

public sealed class CreateTokenRequestValidator : AbstractValidator<CreateTokenRequest>
{
    private static readonly System.Text.RegularExpressions.Regex ProjectSlug =
        new("^[a-z][a-z0-9-]{1,62}$", System.Text.RegularExpressions.RegexOptions.Compiled);

    private static readonly System.Text.RegularExpressions.Regex SecretKeyPattern =
        new("^[A-Za-z_][A-Za-z0-9_.-]{0,255}$", System.Text.RegularExpressions.RegexOptions.Compiled);

    public CreateTokenRequestValidator(TimeProvider timeProvider)
    {
        RuleFor(x => x.Name)
            .MaximumLength(128);

        RuleFor(x => x.Project)
            .Must(p => p is null || ProjectSlug.IsMatch(p))
            .WithMessage("nome de projeto inválido (esperado slug minúsculo: a-z, 0-9 e '-')");

        RuleFor(x => x.Environment)
            .Must(e => e is null || WellKnownEnvironments.Contains(e))
            .WithMessage("ambiente inválido: use um entre 'dev', 'staging' ou 'prod'");

        RuleFor(x => x)
            .Must(x => x.ReadMetadata || x.ReadValue || x.Write || x.Admin)
            .WithMessage("o token precisa de ao menos uma permissão (read:metadata, read:value, write ou admin)");

        RuleFor(x => x)
            .Must(x => !x.Admin || (x.Project is null && x.Environment is null))
            .WithMessage("tokens admin são globais: não podem ser escopados a projeto/ambiente");

        RuleFor(x => x.ExpiresAtUtc)
            .Must(expiry => expiry is null || expiry > timeProvider.GetUtcNow().UtcDateTime)
            .WithMessage("a data de expiração deve estar no futuro");
    }

    public static bool IsValidSecretKey(string? key) =>
        key is not null && SecretKeyPattern.IsMatch(key);
}
