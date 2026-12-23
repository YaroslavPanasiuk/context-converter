namespace ContextConverter.Core;

/// <summary>A failure whose message is written for the person using the app.</summary>
public sealed class ConversionException(string userMessage, Exception? inner = null) : Exception(userMessage, inner);

public sealed record ConversionResult(string? OutputPath, IReadOnlyList<string> Notes, bool Skipped = false);

public interface IConverter
{
    bool Handles(ActionId id);

    /// <summary>How many of this converter's jobs may run at once, within the queue's own limit.</summary>
    int MaxParallel => int.MaxValue;

    Task<ConversionResult> ConvertAsync(string input, ActionId id, IProgress<double> progress, CancellationToken ct);
}
