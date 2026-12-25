using Common.Mediator;

namespace Ordering.Application.Commands;

public class DeleteOrderCommand : IRequest<Unit>, ILogIdentifier
{
    public int Id { get; set; }

    string ILogIdentifier.LogIdentifier => $"OrderId {Id}";
}