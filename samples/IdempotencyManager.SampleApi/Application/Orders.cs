using System.Collections.Concurrent;

namespace IdempotencyManager.SampleApi.Application;

public sealed record CreateOrderRequest(string Customer, decimal Total);

public sealed record CreatePaymentRequest(Guid OrderId, decimal Amount);

public sealed record Order(Guid Id, string Customer, decimal Total, DateTimeOffset CreatedAt);

public sealed class OrderRepository
{
    private readonly ConcurrentDictionary<Guid, Order> _orders = new();

    public int Count => _orders.Count;

    public Order Create(CreateOrderRequest request)
    {
        var order = new Order(Guid.NewGuid(), request.Customer, request.Total, DateTimeOffset.UtcNow);
        _orders[order.Id] = order;
        return order;
    }

    public Order? Find(Guid id) => _orders.GetValueOrDefault(id);
}
