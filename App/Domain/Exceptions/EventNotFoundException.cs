namespace App.Domain.Exceptions;

public sealed class EventNotFoundException(long eventId) : Exception("予定が見つかりません。") {
    public long EventId { get; } = eventId;
}
