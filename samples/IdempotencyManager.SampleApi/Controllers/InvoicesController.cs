using IdempotencyManager.AspNetCore.Idempotency;
using IdempotencyManager.Exceptions;
using IdempotencyManager.SampleApi.Application;
using Microsoft.AspNetCore.Mvc;

namespace IdempotencyManager.SampleApi.Controllers;

[ApiController]
[Route("invoices")]
public sealed class InvoicesController(CreateInvoiceHandler handler) : ControllerBase
{
    public sealed record CreateInvoiceBody(Guid OrderId, decimal Amount);

    /// <summary>Controlador marcado con [Idempotent]: el middleware protege la acción completa.</summary>
    [HttpPost]
    [Idempotent(ExpirationMinutes = 60)]
    public IActionResult Create(CreateInvoiceBody body) =>
        Created($"/invoices/{Guid.NewGuid()}", new { body.OrderId, body.Amount, CreatedAt = DateTimeOffset.UtcNow });

    /// <summary>Alternativa: la idempotencia se aplica en la capa Application con IIdempotencyService.</summary>
    [HttpPost("from-application")]
    public async Task<IActionResult> CreateFromApplication(
        [FromHeader(Name = "Idempotency-Key")] string idempotencyKey,
        CreateInvoiceBody body,
        CancellationToken ct)
    {
        try
        {
            var result = await handler.HandleAsync(new CreateInvoiceCommand(idempotencyKey, body.OrderId, body.Amount), ct);
            Response.Headers["Idempotent-Replayed"] = result.WasReplayed ? "true" : "false";
            return Ok(result.Value);
        }
        catch (IdempotencyConflictException ex)
        {
            return Problem(ex.Message, statusCode: StatusCodes.Status409Conflict);
        }
        catch (IdempotencyKeyMismatchException ex)
        {
            return Problem(ex.Message, statusCode: StatusCodes.Status422UnprocessableEntity);
        }
    }
}
