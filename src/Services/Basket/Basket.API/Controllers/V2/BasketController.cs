using Basket.API.Extensions;
using Asp.Versioning;
using Basket.Application.Commands;
using Basket.Application.Mappers;
using Basket.Application.Queries;
using Basket.Core.Entities;
using EventBus.Messages.Common;
using FluentValidation;
using EventBus.Messages.Events;
using MassTransit;
using Common.Mediator;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using System.Net;

namespace Basket.API.Controllers.V2;

[ApiVersion("2")]
[Route("api/v{version:apiVersion}/[controller]")]
[ApiController]
public class BasketController : ControllerBase
{
    public readonly IMediator _mediator;
    private readonly IPublishEndpoint _publishEndpoint;
    private readonly ILogger<BasketController> _logger;
    private readonly IValidator<BasketCheckoutV2> _checkoutValidator;

    public BasketController(IMediator mediator, IPublishEndpoint publishEndpoint, ILogger<BasketController> logger,
        IValidator<BasketCheckoutV2> checkoutValidator)
    {
        _mediator = mediator;
        _publishEndpoint = publishEndpoint;
        _logger = logger;
        _checkoutValidator = checkoutValidator;
    }

    [EnableRateLimiting(CheckoutLimit.Policy)]
    [Route("[action]")]
    [HttpPost]
    [ProducesResponseType((int)HttpStatusCode.Accepted)]
    [ProducesResponseType((int)HttpStatusCode.BadRequest)]
    [ProducesResponseType((int)HttpStatusCode.Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), (int)HttpStatusCode.Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), (int)HttpStatusCode.TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), (int)HttpStatusCode.ServiceUnavailable)]
    public async Task<IActionResult> Checkout([FromBody] BasketCheckoutV2 basketCheckout)
    {
        var owner = CheckoutOwner.Find(User, basketCheckout.UserName);
        if (owner is null) return Forbid();
        basketCheckout.UserName = owner;

        // Validate before anything is published or deleted (ValidationException -> 400).
        await _checkoutValidator.ValidateAndThrowAsync(basketCheckout);

        // Reads the basket once and compares its prices with Catalog and Discount.
        var basket = await _mediator.Send(new CheckBasketCommand(owner), HttpContext.RequestAborted);
        // A missing and an empty basket are the same: there is nothing to check out.
        if (basket is null)
            return Problem(statusCode: (int)HttpStatusCode.BadRequest, title: "Basket is empty",
                detail: $"No items in the basket for user '{owner}'.");

        var eventMsg = BasketMapper.Instance.ToBasketCheckoutEventV2(basketCheckout);
        // Ordering makes one order for each id, also when two requests check out the same basket.
        eventMsg.CorrelationId = basket.CheckoutId.ToString();
        eventMsg.TotalPrice = basket.TotalPrice;
        await _publishEndpoint.Publish(eventMsg);
        _logger.LogInformation("Basket checkout published with V2 endpoint. CorrelationId: {CorrelationId}", eventMsg.CorrelationId);
        await _mediator.Send(new RemoveOrderedBasketCommand(owner, basket.CheckoutId));
        return Accepted();
    }
}