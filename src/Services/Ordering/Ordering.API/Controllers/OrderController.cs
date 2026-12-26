using EventBus.Messages.Events;
using MassTransit;
using Common.Api;
using Common.Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Ordering.Application.Commands;
using Ordering.Application.Queries;
using Ordering.Application.Responses;
using System.Net;

namespace Ordering.API.Controllers;

/// <summary>
/// A customer gets 403 for everything that is not theirs. The rule is checked before the database
/// is read, so the answer does not show whether an order exists.
/// </summary>
public class OrderController : ApiController
{
    private readonly IMediator _mediator;
    private readonly ILogger<OrderController> _logger;
    private readonly IPublishEndpoint _publishEndpoint;
    private readonly IAuthorizationService _authorization;

    public OrderController(
        IMediator mediator, 
        ILogger<OrderController> logger,
        IPublishEndpoint publishEndpoint,
        IAuthorizationService authorization)
    {
        _mediator = mediator;
        _logger = logger;
        _publishEndpoint = publishEndpoint;
        _authorization = authorization;
    }

    /// <summary>Orders of all customers, newest first. <paramref name="pageIndex"/> is 0-based.</summary>
    [HttpGet(Name = "GetAllOrders")]
    [Authorize(Policy = ApiAuthentication.AdminPolicy)]
    [ProducesResponseType(typeof(PagedResult<OrderResponse>), (int)HttpStatusCode.OK)]
    public async Task<ActionResult<PagedResult<OrderResponse>>> GetAllOrders(
        [FromQuery] int pageIndex = 0,
        [FromQuery] int pageSize = 10)
    {
        return Ok(await _mediator.Send(new GetAllOrdersQuery(pageIndex, pageSize)));
    }

    [HttpGet("{userName}", Name = "GetOrdersByUserName")]
    [ProducesResponseType(typeof(IEnumerable<OrderResponse>), (int)HttpStatusCode.OK)]
    [ProducesResponseType((int)HttpStatusCode.Forbidden)]
    public async Task<ActionResult<IEnumerable<OrderResponse>>> GetOrdersByUserName(string userName)
    {
        if (!await _authorization.IsOwnerOrAdminAsync(User, userName)) return Forbid();
        var query = new GetOrderListQuery(userName);
        var orders = await _mediator.Send(query);
        return Ok(orders);
    }

    //Just for testing 
    [HttpPost(Name = "CheckoutOrder")]
    [Authorize(Policy = ApiAuthentication.AdminPolicy)]
    [ProducesResponseType((int)HttpStatusCode.OK)]
    public async Task<ActionResult<int>> CheckoutOrder([FromBody] CheckoutOrderCommand command)
    {
        var result = await _mediator.Send(command);
        
        // Publish OrderActivityEvent after successful order creation
        if (result > 0)
        {
            var eventMessage = new OrderActivityEvent
            {
                ActivityType = OrderActivityType.Created,
                OrderId = result,
                // The admin who made the order. The owner is in the order itself.
                Actor = User.OwnerId(),
                TotalPrice = command.TotalPrice,
                OccurredAt = DateTime.UtcNow
            };
            
            await _publishEndpoint.Publish(eventMessage);
            _logger.LogInformation("OrderActivityEvent published for OrderId: {OrderId}", result);
        }
        
        return Ok(result);
    }

    [HttpPut(Name = "UpdateOrder")]
    [Authorize(Policy = ApiAuthentication.AdminPolicy)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<int>> UpdateOrder([FromBody] UpdateOrderCommand command)
    {
        var result = await _mediator.Send(command);
        return NoContent();
    }

    [HttpDelete("{id}", Name = "DeleteOrder")]
    [Authorize(Policy = ApiAuthentication.AdminPolicy)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> DeleteOrder(int id)
    {
        var cmd = new DeleteOrderCommand() { Id = id };
        await _mediator.Send(cmd);
        return NoContent();
    }
}