using Serilog.Context;

namespace DocIndexPipeline.Infrastructure.Correlation;

public sealed class CorrelationIdMiddleware(RequestDelegate next)
{
    public const string HeaderName = "X-Correlation-ID";

    public async Task Invoke(HttpContext context)
    {
        var cid = context.Request.Headers.TryGetValue(HeaderName, out var value) && !string.IsNullOrWhiteSpace(value)
            ? value.ToString()
            : Guid.NewGuid().ToString("N");
        context.Response.Headers[HeaderName] = cid;
        using (LogContext.PushProperty("CorrelationId", cid))
            await next(context);
    }
}
