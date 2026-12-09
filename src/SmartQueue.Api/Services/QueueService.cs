using Microsoft.EntityFrameworkCore;
using SmartQueue.Api.Contracts;
using SmartQueue.Api.Data;
using SmartQueue.Api.Domain;

namespace SmartQueue.Api.Services;

public class QueueService(AppDbContext db, TimeProvider clock)
{
    public async Task<CustomerResponse> AddAsync(string name, CancellationToken ct)
    {
        var customer = new Customer
        {
            Name = name.Trim(),
            Status = QueueStatus.Waiting,
            CreatedAt = clock.GetUtcNow().UtcDateTime
        };

        db.Customers.Add(customer);
        await db.SaveChangesAsync(ct);

        return CustomerResponse.From(customer, await GetPositionAsync(customer.Id, ct));
    }

    public async Task<IReadOnlyList<CustomerResponse>> ListAsync(QueueStatus status, CancellationToken ct)
    {
        var customers = await db.Customers
            .AsNoTracking()
            .Where(c => c.Status == status)
            .OrderBy(c => c.Id)
            .ToListAsync(ct);

        // The list is already in queue order, so a waiting customer's position is its index + 1.
        return customers
            .Select((c, i) => CustomerResponse.From(c, status == QueueStatus.Waiting ? i + 1 : null))
            .ToList();
    }

    public async Task<CustomerResponse?> GetAsync(int id, CancellationToken ct)
    {
        var customer = await db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id, ct);
        if (customer is null) return null;

        int? position = customer.Status == QueueStatus.Waiting
            ? await GetPositionAsync(customer.Id, ct)
            : null;

        return CustomerResponse.From(customer, position);
    }

    public async Task<bool> RemoveAsync(int id, CancellationToken ct)
    {
        var deleted = await db.Customers.Where(c => c.Id == id).ExecuteDeleteAsync(ct);
        return deleted > 0;
    }

    private async Task<int> GetPositionAsync(int id, CancellationToken ct)
    {
        var ahead = await db.Customers.CountAsync(c => c.Status == QueueStatus.Waiting && c.Id < id, ct);
        return ahead + 1;
    }
}
