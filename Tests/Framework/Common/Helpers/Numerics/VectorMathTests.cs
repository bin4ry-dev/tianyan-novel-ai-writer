using System;
using System.Linq;
using global::TY.Framework.Common.Helpers.Numerics;
using Xunit;

namespace TY.Tests.Framework.Common.Helpers.Numerics;

public class VectorMathTests
{
    [Fact]
    public void TheDotProductAgreesWithTheSlowLoopAcrossLengthsThatStraddleTheSimdWidth()
    {
        foreach (int length in new[] { 1, 3, 8, 15, 256, 257 })
        {
            float[] left = Ramp(length, 0.5f);
            float[] right = Ramp(length, -0.25f);

            float slow = 0f;

            for (int index = 0; index < length; index++)
            {
                slow += left[index] * right[index];
            }

            float fast = VectorMath.Dot(left, right);

            Assert.True(
                MathF.Abs(slow - fast) <= MathF.Max(1e-4f, MathF.Abs(slow) * 1e-5f),
                $"length={length} slow={slow} fast={fast}");
        }

        Assert.Equal(0f, VectorMath.Dot([1f, 2f], [1f]));
        Assert.Equal(0f, VectorMath.Dot([], []));
    }

    [Fact]
    public void NormalizingLeavesAUnitVectorAndRefusesAZeroOne()
    {
        float[] values = [3f, 4f];

        Assert.True(VectorMath.Normalize(values));
        Assert.Equal(1f, MathF.Sqrt(VectorMath.Dot(values, values)), 4);

        float[] empty = [0f, 0f];

        Assert.False(VectorMath.Normalize(empty));
    }

    [Fact]
    public void ShrinkingKeepsTheLeadingDimensionsAndRenormalizes()
    {
        float[] values = Ramp(64, 1f);

        float[] cut = VectorMath.Shrink(values, 16);

        Assert.Equal(16, cut.Length);
        Assert.Equal(1f, MathF.Sqrt(VectorMath.Dot(cut, cut)), 4);

        Assert.Equal(64, VectorMath.Shrink(values, 128).Length);
        Assert.Equal(64, VectorMath.Shrink(values, 0).Length);
    }

    [Fact]
    public void TheEightBitRoundTripKeepsTheDirectionAlmostExactly()
    {
        float[] values = Ramp(256, 0.37f);

        VectorMath.Normalize(values);

        (sbyte[] quantized, float scale) = VectorMath.Quantize(values);

        Assert.Equal(256, quantized.Length);
        Assert.True(scale > 0f);
        Assert.Contains(quantized, value => value is VectorMath.Ceiling or (-VectorMath.Ceiling));

        float[] restored = VectorMath.Restore(quantized, scale);

        Assert.True(VectorMath.Dot(values, restored) > 0.999f);
    }

    [Fact]
    public void AFlatZeroVectorQuantizesToNothingSoCallersCanRefuseIt()
    {
        (sbyte[] quantized, float scale) = VectorMath.Quantize(new float[8]);

        Assert.Equal(0f, scale);
        Assert.All(quantized, value => Assert.Equal(0, value));
    }

    private static float[] Ramp(int length, float step)
    {
        float[] values = new float[length];

        for (int index = 0; index < length; index++)
        {
            values[index] = MathF.Sin(index * step) + (step * index * 0.01f);
        }

        return values;
    }
}
