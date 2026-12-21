using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Common.Helpers.Numerics;
using global::TY.Modules.Works;

namespace TY.Tests.Modules.Works;

public sealed class FixedEmbeddings : IWorkEmbeddings
{
    public const string DefaultModel = "Fixed";

    public FixedEmbeddings(string modelKey = DefaultModel, int dimension = 256)
    {
        Stamp = new WorkEmbeddingStamp(modelKey, dimension);
    }

    public event Action? Changed;

    public WorkEmbeddingStamp Stamp { get; set; }

    public long Revision { get; private set; }

    public Action<int>? AfterEncode { get; set; }

    public int Calls { get; private set; }

    public int Texts { get; private set; }

    public ConcurrentQueue<(string Text, WorkEmbeddingKind Kind)> Encoded { get; } = new();

    public void Reroute(WorkEmbeddingStamp stamp)
    {
        Stamp = stamp;
        Revision++;

        Changed?.Invoke();
    }

    public bool Fail { get; set; }

    public bool Empty { get; set; }

    public ValueTask<IReadOnlyList<float[]>> EncodeAsync(
        IReadOnlyList<string> texts,
        WorkEmbeddingKind kind,
        CancellationToken token)
    {
        Calls++;
        Texts += texts.Count;

        if (Fail)
        {
            throw new InvalidOperationException("嵌入模型这一次没答上来");
        }

        if (Empty)
        {
            return ValueTask.FromResult<IReadOnlyList<float[]>>([]);
        }

        List<float[]> vectors = new(texts.Count);

        foreach (string text in texts)
        {
            token.ThrowIfCancellationRequested();

            Encoded.Enqueue((text, kind));
            vectors.Add(Encode(text, Stamp.Dimension));
        }

        AfterEncode?.Invoke(Calls);

        return ValueTask.FromResult<IReadOnlyList<float[]>>(vectors);
    }

    public float[] Encode(string text)
    {
        return Encode(text, Stamp.Dimension);
    }

    private static float[] Encode(string text, int dimension)
    {
        float[] vector = new float[Math.Max(1, dimension)];

        foreach (char letter in text)
        {
            if (char.IsWhiteSpace(letter))
            {
                continue;
            }

            vector[letter % vector.Length] += 1f;
        }

        if (!VectorMath.Normalize(vector))
        {
            vector[0] = 1f;
        }

        return vector;
    }
}
