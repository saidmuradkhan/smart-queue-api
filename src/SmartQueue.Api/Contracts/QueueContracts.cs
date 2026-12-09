using System.ComponentModel.DataAnnotations;
using SmartQueue.Api.Domain;

namespace SmartQueue.Api.Contracts;

public record CreateCustomerRequest(
    [Required(ErrorMessage = "Name is required.")]
    [StringLength(100, MinimumLength = 1, ErrorMessage = "Name must be 1-100 characters.")]
    string? Name);

/// <param name="Position">1-based place in the queue. Only set while the customer is Waiting.</param>
public record CustomerResponse(
    int Id,
    string Name,
    QueueStatus Status,
    DateTime CreatedAt,
    DateTime? CalledAt,
    DateTime? CompletedAt,
    int? Position)
{
    public static CustomerResponse From(Customer c, int? position = null) =>
        new(c.Id, c.Name, c.Status, c.CreatedAt, c.CalledAt, c.CompletedAt, position);
}

public record ErrorBody(string Code, string Message, IDictionary<string, string[]>? Fields = null);

public record ErrorResponse(ErrorBody Error)
{
    public static ErrorResponse Of(string code, string message, IDictionary<string, string[]>? fields = null) =>
        new(new ErrorBody(code, message, fields));
}
