namespace ContextConverter.Core.Presentations;

/// <param name="HiddenSlides">How many slides were left out because they are hidden.</param>
public sealed record DeckOutput(IReadOnlyList<string> Files, int HiddenSlides);

/// <summary>A program that can draw and save presentations.</summary>
public interface ISlideEngine
{
    bool IsPowerPoint { get; }

    /// <summary>One PDF whose text is still text and whose photos are at least as good as a slide picture.</summary>
    Task<DeckOutput> ToPdfAsync(string input, string workFolder, IProgress<double> progress, CancellationToken ct);

    /// <summary>One lossless picture for each slide.</summary>
    Task<DeckOutput> ToPicturesAsync(string input, string workFolder, IProgress<double> progress, CancellationToken ct);

    /// <summary>Saves an editable copy as PPT or PPTX, chosen by the output's extension.</summary>
    Task SaveAsAsync(string input, string output, CancellationToken ct);
}
