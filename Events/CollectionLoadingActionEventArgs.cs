namespace CollectionLib.Events;

/// <summary>
/// Describes the lifecycle and result of a collection operation.
/// </summary>
public sealed class CollectionLoadingActionEventArgs : EventArgs
{
    /// <summary>
    /// Gets the unique operation identifier.
    /// </summary>
    public long OperationId { get; }

    /// <summary>
    /// Gets the action description shown by loading indicators.
    /// </summary>
    public string Description { get; }

    /// <summary>
    /// Gets whether the operation has completed or been superseded.
    /// </summary>
    public bool IsCompleted { get; }

    /// <summary>
    /// Gets whether the operation was cancelled.
    /// </summary>
    public bool IsCancelled { get; }

    /// <summary>
    /// Gets the exception raised by the operation, if any.
    /// </summary>
    public Exception? Exception { get; }

    /// <summary>
    /// Creates event data for an operation start or completion.
    /// </summary>
    /// <param name="operationId">The unique operation identifier.</param>
    /// <param name="description">The action description.</param>
    /// <param name="isCompleted">Whether this is the completion notification.</param>
    /// <param name="isCancelled">Whether the operation was cancelled.</param>
    /// <param name="exception">An optional operation exception.</param>
    public CollectionLoadingActionEventArgs(long operationId, string description, bool isCompleted, bool isCancelled = false, Exception? exception = null)
    {
        OperationId = operationId;
        Description = description;
        IsCompleted = isCompleted;
        IsCancelled = isCancelled;
        Exception = exception;
    }
}