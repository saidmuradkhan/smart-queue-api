namespace SmartQueue.Api.Domain;

public enum QueueStatus
{
    Waiting,
    Serving,
    Completed
}

public class Customer
{
    public int Id { get; set; }
    public required string Name { get; set; }
    public QueueStatus Status { get; set; } = QueueStatus.Waiting;
    public DateTime CreatedAt { get; set; }
    public DateTime? CalledAt { get; set; }
    public DateTime? CompletedAt { get; set; }
}
