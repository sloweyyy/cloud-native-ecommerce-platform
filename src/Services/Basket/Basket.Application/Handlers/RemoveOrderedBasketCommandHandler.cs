using Basket.Application.Commands;
using Basket.Core.Repositories;
using Common.Mediator;

namespace Basket.Application.Handlers;

public class RemoveOrderedBasketCommandHandler(IBasketRepository repository)
    : IRequestHandler<RemoveOrderedBasketCommand, Unit>
{
    public async Task<Unit> Handle(RemoveOrderedBasketCommand request, CancellationToken cancellationToken)
    {
        await repository.DeleteBasket(request.UserName, request.CheckoutId);
        return Unit.Value;
    }
}
