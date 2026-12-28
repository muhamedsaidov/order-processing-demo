namespace Orders.Api.Domain;

public abstract class DomainException(string message) : Exception(message);

/// <summary>The order would be created in an invalid state.</summary>
public sealed class InvalidOrderException(string message) : DomainException(message);

/// <summary>The order exists, but its current status does not allow the requested change.</summary>
public sealed class InvalidOrderTransitionException(OrderStatus from, OrderStatus to)
    : DomainException($"An order in status '{from}' cannot be changed to '{to}'.");
