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

    /// <summary>
    /// Calls the next waiting customer. The customer currently being served (if any) is marked Completed.
    /// Returns null when nobody is waiting; in that case nothing changes.
    /// </summary>
    /// <remarks>
    /// Safe under concurrent calls, see README ("/next and concurrency"):
    /// 1. The whole operation runs in one write transaction (SQLite: BEGIN IMMEDIATE),
    ///    so two /next requests cannot interleave.
    /// 2. The customer is claimed with a conditional UPDATE ... WHERE Id = @id AND Status = 'Waiting'.
    ///    Only one caller can change that row from Waiting to Serving; a caller that gets 0 affected
    ///    rows lost the race and simply tries the next waiting customer.
    /// </remarks>
    public async Task<CustomerResponse?> CallNextAsync(CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var now = clock.GetUtcNow().UtcDateTime;

        while (true)
        {
            var nextId = await db.Customers
                .Where(c => c.Status == QueueStatus.Waiting)
                .OrderBy(c => c.Id)
                .Select(c => (int?)c.Id)
                .FirstOrDefaultAsync(ct);

            if (nextId is null)
            {
                await tx.RollbackAsync(ct);
                return null;
            }

            var claimed = await db.Customers
                .Where(c => c.Id == nextId && c.Status == QueueStatus.Waiting)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(c => c.Status, QueueStatus.Serving)
                    .SetProperty(c => c.CalledAt, now), ct);

            if (claimed == 0)
                continue; // someone else took this customer first; try the next one

            await db.Customers
                .Where(c => c.Status == QueueStatus.Serving && c.Id != nextId)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(c => c.Status, QueueStatus.Completed)
                    .SetProperty(c => c.CompletedAt, now), ct);

            await tx.CommitAsync(ct);

            var served = await db.Customers.AsNoTracking().FirstAsync(c => c.Id == nextId, ct);
            return CustomerResponse.From(served);
        }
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
