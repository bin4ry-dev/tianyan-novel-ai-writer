using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace TY.Modules.Works;

public enum WorkEmbeddingKind
{
    Passage,
    Query
}

public sealed record WorkEmbeddingStamp(string ModelKey, int Dimension)
{
    private const char Mark = '@';

    public static WorkEmbeddingStamp None { get; } = new(string.Empty, 0);

    public static WorkEmbeddingStamp Measured(string modelKey)
    {
        return new WorkEmbeddingStamp(modelKey, 0);
    }

    public int Stored { get; init; }

    public int Width => Stored > 0 && Stored < Dimension ? Stored : Dimension;

    public bool IsKnown => ModelKey.Length > 0;

    public bool IsMeasured => IsKnown && Width == 0;

    public string Text
    {
        get
        {
            if (!IsKnown)
            {
                return string.Empty;
            }

            return Width > 0
                ? string.Concat(ModelKey, Mark, Width.ToString(System.Globalization.CultureInfo.InvariantCulture))
                : ModelKey;
        }
    }

    public static bool Same(WorkEmbeddingStamp left, string? text)
    {
        string stored = text ?? string.Empty;

        if (string.Equals(left.Text, stored, StringComparison.Ordinal))
        {
            return true;
        }

        return left.IsMeasured && Widened(left.ModelKey, stored);
    }

    private static bool Widened(string modelKey, string stored)
    {
        if (stored.Length <= modelKey.Length + 1
            || !stored.StartsWith(modelKey, StringComparison.Ordinal)
            || stored[modelKey.Length] != Mark)
        {
            return false;
        }

        for (int index = modelKey.Length + 1; index < stored.Length; index++)
        {
            if (!char.IsAsciiDigit(stored[index]))
            {
                return false;
            }
        }

        return true;
    }
}

public interface IWorkEmbeddings
{
    event Action? Changed;

    WorkEmbeddingStamp Stamp { get; }

    long Revision => 0;

    ValueTask<IReadOnlyList<float[]>> EncodeAsync(
        IReadOnlyList<string> texts,
        WorkEmbeddingKind kind,
        CancellationToken token);
}

public sealed class WorkEmbeddingsAbsent : IWorkEmbeddings
{
    public event Action? Changed
    {
        add
        {
        }
        remove
        {
        }
    }

    public WorkEmbeddingStamp Stamp => WorkEmbeddingStamp.None;

    public ValueTask<IReadOnlyList<float[]>> EncodeAsync(
        IReadOnlyList<string> texts,
        WorkEmbeddingKind kind,
        CancellationToken token)
    {
        _ = texts;
        _ = kind;
        _ = token;

        return ValueTask.FromResult<IReadOnlyList<float[]>>([]);
    }
}
