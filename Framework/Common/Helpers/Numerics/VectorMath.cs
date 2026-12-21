using System;
using System.Numerics;

namespace TY.Framework.Common.Helpers.Numerics;

public static class VectorMath
{
    public const int Ceiling = 127;

    public static float Dot(ReadOnlySpan<float> left, ReadOnlySpan<float> right)
    {
        if (left.Length != right.Length || left.Length == 0)
        {
            return 0f;
        }

        int width = Vector<float>.Count;
        int index = 0;
        Vector<float> sums = Vector<float>.Zero;

        for (; index <= left.Length - width; index += width)
        {
            sums += new Vector<float>(left.Slice(index, width)) * new Vector<float>(right.Slice(index, width));
        }

        float total = Vector.Dot(sums, Vector<float>.One);

        for (; index < left.Length; index++)
        {
            total += left[index] * right[index];
        }

        return total;
    }

    public static bool Normalize(Span<float> values)
    {
        float length = MathF.Sqrt(Dot(values, values));

        if (length <= 1e-12f)
        {
            return false;
        }

        float scale = 1f / length;

        for (int index = 0; index < values.Length; index++)
        {
            values[index] *= scale;
        }

        return true;
    }

    public static float[] Shrink(ReadOnlySpan<float> values, int dimension)
    {
        if (dimension <= 0 || dimension >= values.Length)
        {
            float[] whole = values.ToArray();

            Normalize(whole);

            return whole;
        }

        float[] cut = values[..dimension].ToArray();

        Normalize(cut);

        return cut;
    }

    public static (sbyte[] Quantized, float Scale) Quantize(ReadOnlySpan<float> values)
    {
        sbyte[] quantized = new sbyte[values.Length];
        float widest = 0f;

        foreach (float value in values)
        {
            float size = MathF.Abs(value);

            if (size > widest)
            {
                widest = size;
            }
        }

        if (widest <= 1e-12f)
        {
            return (quantized, 0f);
        }

        float scale = widest / Ceiling;
        float inverse = 1f / scale;

        for (int index = 0; index < values.Length; index++)
        {
            int rounded = (int)MathF.Round(values[index] * inverse);

            quantized[index] = (sbyte)Math.Clamp(rounded, -Ceiling, Ceiling);
        }

        return (quantized, scale);
    }

    public static float[] Restore(ReadOnlySpan<sbyte> quantized, float scale)
    {
        float[] values = new float[quantized.Length];

        for (int index = 0; index < quantized.Length; index++)
        {
            values[index] = quantized[index] * scale;
        }

        Normalize(values);

        return values;
    }
}
