namespace SecretVault.Core.Exceptions;

/// <summary>
/// Exceção de domínio com mapeamento direto para ProblemDetails (RFC 7807).
/// Regra de ouro: mensagens NUNCA carregam valores de segredos, tokens ou
/// chaves criptográficas — apenas nomes de recursos e escopos.
/// </summary>
public abstract class SecretVaultException : Exception
{
    protected SecretVaultException(string message) : base(message)
    {
    }

    /// <summary>Status HTTP associado (RFC 7807).</summary>
    public abstract int StatusCode { get; }

    /// <summary>Código de erro estável para consumidores da API (extension "errorCode").</summary>
    public abstract string ErrorCode { get; }
}

/// <summary>401 — token ausente, inválido, revogado ou expirado.</summary>
public sealed class UnauthorizedException(string message) : SecretVaultException(message)
{
    public override int StatusCode => 401;
    public override string ErrorCode => "unauthorized";
}

/// <summary>403 — token válido, mas sem escopo/permissão para a operação.</summary>
public sealed class ForbiddenException(string message) : SecretVaultException(message)
{
    public override int StatusCode => 403;
    public override string ErrorCode => "forbidden";
}

/// <summary>404 — recurso inexistente.</summary>
public sealed class NotFoundException(string message) : SecretVaultException(message)
{
    public override int StatusCode => 404;
    public override string ErrorCode => "not_found";
}

/// <summary>409 — conflito (projeto duplicado, corrida de versão etc.).</summary>
public sealed class ConflictException(string message) : SecretVaultException(message)
{
    public override int StatusCode => 409;
    public override string ErrorCode => "conflict";
}

/// <summary>400 — violação de regra de negócio não coberta pela validação de contrato.</summary>
public sealed class DomainValidationException(string message) : SecretVaultException(message)
{
    public override int StatusCode => 400;
    public override string ErrorCode => "validation_failed";
}

/// <summary>
/// 500 — falha de decifragem (tag inválida ou chave incompatível). Mensagem
/// deliberadamente genérica para não vazar qual componente falhou nem por quê.
/// </summary>
public sealed class DecryptionFailedException(string message) : SecretVaultException(message)
{
    public override int StatusCode => 500;
    public override string ErrorCode => "decryption_failed";
}
