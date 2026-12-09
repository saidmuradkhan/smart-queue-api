using Microsoft.AspNetCore.Mvc;
using SmartQueue.Api.Contracts;
using SmartQueue.Api.Domain;
using SmartQueue.Api.Services;

namespace SmartQueue.Api.Controllers;

[ApiController]
[Route("api/queue")]
[Produces("application/json")]
public class QueueController(QueueService queue) : ControllerBase
{
    /// <summary>Adds a new customer to the end of the queue.</summary>
    [HttpPost]
    [ProducesResponseType<CustomerResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Add(CreateCustomerRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
        {
            return BadRequest(ErrorResponse.Of("VALIDATION_FAILED", "Request is invalid.",
                new Dictionary<string, string[]> { ["name"] = ["Name is required."] }));
        }

        var created = await queue.AddAsync(request.Name, ct);
        return CreatedAtAction(nameof(Get), new { id = created.Id }, created);
    }

    /// <summary>Lists customers in queue order. Defaults to waiting customers.</summary>
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<CustomerResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List([FromQuery] QueueStatus status = QueueStatus.Waiting, CancellationToken ct = default)
        => Ok(await queue.ListAsync(status, ct));

    /// <summary>Gets one customer and, while waiting, their position in the queue.</summary>
    [HttpGet("{id:int}")]
    [ProducesResponseType<CustomerResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(int id, CancellationToken ct)
    {
        var customer = await queue.GetAsync(id, ct);
        return customer is null ? CustomerNotFound(id) : Ok(customer);
    }

    /// <summary>Calls the next waiting customer; the one currently being served becomes Completed.</summary>
    [HttpPost("next")]
    [ProducesResponseType<CustomerResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Next(CancellationToken ct)
    {
        var customer = await queue.CallNextAsync(ct);
        return customer is null
            ? NotFound(ErrorResponse.Of("QUEUE_EMPTY", "There are no waiting customers."))
            : Ok(customer);
    }

    /// <summary>Removes a customer from the queue.</summary>
    [HttpDelete("{id:int}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ErrorResponse>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Remove(int id, CancellationToken ct)
        => await queue.RemoveAsync(id, ct) ? NoContent() : CustomerNotFound(id);

    private NotFoundObjectResult CustomerNotFound(int id) =>
        NotFound(ErrorResponse.Of("CUSTOMER_NOT_FOUND", $"Customer {id} was not found."));
}
