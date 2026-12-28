using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Http.HttpResults;
using Orders.Api.Domain;

namespace Orders.Api.Features;

public static class OrderEndpoints
{
    public static void MapOrderEndpoints(this IEndpointRouteBuilder app)
    {
        var orders = app.MapGroup("/api/orders").WithTags("Orders");

        orders.MapPost("/", CreateAsync)
            .WithName("CreateOrder")
            .WithSummary("Create an order. Payment is processed asynchronously.")
            .ProducesValidationProblem();

        orders.MapGet("/{id:guid}", GetAsync)
            .WithName("GetOrder")
            .WithSummary("Get an order with its current status.")
            .ProducesProblem(StatusCodes.Status404NotFound);

        orders.MapGet("/", ListAsync)
            .WithName("ListOrders")
            .WithSummary("List orders, newest first.")
            .ProducesValidationProblem();

        orders.MapPost("/{id:guid}/cancel", CancelAsync)
            .WithName("CancelOrder")
            .WithSummary("Cancel an order that is still waiting for payment.")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    private static async Task<Created<OrderResponse>> CreateAsync(
        CreateOrderRequest request,
        CreateOrderHandler createOrder,
        GetOrderHandler getOrder,
        CancellationToken cancellationToken)
    {
        var id = await createOrder.HandleAsync(
            new CreateOrderCommand(request.CustomerId, request.Currency, request.Items), cancellationToken);

        var order = await getOrder.HandleAsync(new GetOrderQuery(id), cancellationToken);
        return TypedResults.Created($"/api/orders/{id}", order);
    }

    private static async Task<Results<Ok<OrderResponse>, NotFound>> GetAsync(
        Guid id,
        GetOrderHandler handler,
        CancellationToken cancellationToken) =>
        await handler.HandleAsync(new GetOrderQuery(id), cancellationToken) is { } order
            ? TypedResults.Ok(order)
            : TypedResults.NotFound();

    private static async Task<Ok<PagedResponse<OrderSummary>>> ListAsync(
        ListOrdersHandler handler,
        CancellationToken cancellationToken,
        [Range(1, 100_000)] int page = 1,
        [Range(1, 100)] int pageSize = 20,
        OrderStatus? status = null) =>
        TypedResults.Ok(await handler.HandleAsync(new ListOrdersQuery(page, pageSize, status), cancellationToken));

    private static async Task<Results<NoContent, NotFound>> CancelAsync(
        Guid id,
        CancelOrderHandler handler,
        CancellationToken cancellationToken) =>
        await handler.HandleAsync(new CancelOrderCommand(id), cancellationToken)
            ? TypedResults.NoContent()
            : TypedResults.NotFound();
}
