using Basket.API.Extensions;
using Asp.Versioning;
using Basket.Application.Commands;
using Basket.Application.GrpcService;
using Basket.Application.Mappers;
using Basket.Application.Queries;
using Basket.Application.Responses;
using Basket.Core.Entities;
using EventBus.Messages.Common;
using FluentValidation;
using MassTransit;
using Common.Api;
using Common.Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Net;

namespace Basket.API.Controllers;

[ApiVersion("1")]
public class BasketController : ApiController
{
    public readonly IMediator _mediator;
    private readonly IPublishEndpoint _publishEndpoint;
    private readonly ILogger<BasketController> _logger;
    private readonly IValidator<BasketCheckout> _checkoutValidator;
    private readonly IAuthorizationService _authorization;

    public BasketController(IMediator mediator, IPublishEndpoint publishEndpoint, ILogger<BasketController> logger,
        IValidator<BasketCheckout> checkoutValidator, IAuthorizationService authorization)
    {
        _mediator = mediator;
        _publishEndpoint = publishEndpoint;
        _logger = logger;
        _checkoutValidator = checkoutValidator;
        _authorization = authorization;
    }

    [HttpGet]
    [Route("[action]/{userName}", Name = "GetBasketByUserName")]
    [ProducesResponseType(typeof(ShoppingCartResponse), (int)HttpStatusCode.OK)]
    [ProducesResponseType((int)HttpStatusCode.Forbidden)]
    public async Task<ActionResult<ShoppingCartResponse>> GetBasket(string userName)
    {
        if (!await _authorization.IsOwnerOrAdminAsync(User, userName)) return Forbid();
        var query = new GetBasketByUserNameQuery(userName);
        var basket = await _mediator.Send(query);
        return Ok(basket);
    }

    [HttpPost("CreateBasket")]
    [ProducesResponseType(typeof(ShoppingCartResponse), (int)HttpStatusCode.OK)]
    [ProducesResponseType((int)HttpStatusCode.Forbidden)]
    public async Task<ActionResult<ShoppingCartResponse>> UpdateBasket(
        [FromBody] CreateShoppingCartCommand createShoppingCartCommand)
    {
        if (!await _authorization.IsOwnerOrAdminAsync(User, createShoppingCartCommand.UserName)) return Forbid();
        var basket = await _mediator.Send(createShoppingCartCommand);
        return Ok(basket);
    }

    [HttpDelete]
    [Route("[action]/{userName}", Name = "DeleteBasketByUserName")]
    [ProducesResponseType((int)HttpStatusCode.OK)]
    [ProducesResponseType((int)HttpStatusCode.Forbidden)]
    public async Task<ActionResult> DeleteBasket(string userName)
    {
        if (!await _authorization.IsOwnerOrAdminAsync(User, userName)) return Forbid();
        var cmd = new DeleteBasketByUserNameCommand(userName);
        return Ok(await _mediator.Send(cmd));
    }

    [Route("[action]")]
    [HttpPost]
    [ProducesResponseType((int)HttpStatusCode.Accepted)]
    [ProducesResponseType((int)HttpStatusCode.BadRequest)]
    [ProducesResponseType((int)HttpStatusCode.Forbidden)]
    public async Task<IActionResult> Checkout([FromBody] BasketCheckout basketCheckout)
    {
        var owner = CheckoutOwner.Find(User, basketCheckout.UserName);
        if (owner is null) return Forbid();
        basketCheckout.UserName = owner;

        // Validate before anything is published or deleted (ValidationException -> 400).
        await _checkoutValidator.ValidateAndThrowAsync(basketCheckout);

        //Get the existing basket with username
        var query = new GetBasketByUserNameQuery(owner);
        var basket = await _mediator.Send(query);
        // Missing and empty baskets look the same (GetBasket returns an empty basket):
        // either way there is nothing to check out.
        if (basket.Items.Count == 0)
            return Problem(statusCode: (int)HttpStatusCode.BadRequest, title: "Basket is empty",
                detail: $"No items in the basket for user '{owner}'.");

        // When a checkout happens in BasketController, it publishes an event using MassTransit:

        var eventMsg = BasketMapper.Instance.ToBasketCheckoutEvent(basketCheckout);
        eventMsg.TotalPrice = basket.TotalPrice;
        await _publishEndpoint.Publish(eventMsg);
        _logger.LogInformation("Basket checkout published. CorrelationId: {CorrelationId}", eventMsg.CorrelationId);
        //remove the basket
        var deleteCmd = new DeleteBasketByUserNameCommand(owner);
        await _mediator.Send(deleteCmd);
        return Accepted();
    }
}