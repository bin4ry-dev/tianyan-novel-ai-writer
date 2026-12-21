using System;
using System.Windows.Media.Imaging;
using global::TY.Framework.UI.Icons;
using Xunit;

namespace TY.Tests.Framework.UI.Icons;

public class IconCacheTests
{
    [Theory]
    [InlineData(16, 16)]
    [InlineData(20, 20)]
    [InlineData(22, 24)]
    [InlineData(24, 24)]
    [InlineData(28, 32)]
    [InlineData(44, 48)]
    [InlineData(200, 256)]
    public void FrameClosestToTheRequestedSizeIsUsedInsteadOfScalingAtRenderTime(int requested, int expected)
    {
        UIThread.Run(() =>
        {
            BitmapSource frame = IconCache.LoadFrame(IconKeys.AppIcon, requested);

            Assert.Equal(expected, frame.PixelWidth);
            Assert.Equal(expected, frame.PixelHeight);
        });
    }

    [Fact]
    public void LoadedFramesAreFrozenSoTheyCanBeSharedWithoutCopying()
    {
        UIThread.Run(() =>
        {
            Assert.True(IconCache.LoadFrame(IconKeys.AppIcon, 24).IsFrozen);
        });
    }

    [Fact]
    public void SameRequestReturnsTheSameInstanceInsteadOfDecodingAgain()
    {
        UIThread.Run(() =>
        {
            BitmapSource first = IconCache.LoadFrame(IconKeys.AppIcon, 24);
            BitmapSource second = IconCache.LoadFrame(IconKeys.AppIcon, 24);

            Assert.Same(first, second);
        });
    }

    [Fact]
    public void DifferentSizesDoNotShareOneEntry()
    {
        UIThread.Run(() =>
        {
            BitmapSource small = IconCache.LoadFrame(IconKeys.AppIcon, 16);
            BitmapSource large = IconCache.LoadFrame(IconKeys.AppIcon, 256);

            Assert.NotSame(small, large);
            Assert.True(small.PixelWidth < large.PixelWidth);
        });
    }

    [Fact]
    public void MissingResourceReturnsNothingInsteadOfThrowing()
    {
        UIThread.Run(() =>
        {
            Assert.Null(IconCache.TryLoadFrame("pack://application:,,,/天衍;component/Framework/UI/Controls/Icons/App/不存在.ico", 24));
            Assert.Null(IconCache.TryLoad("pack://application:,,,/天衍;component/Framework/UI/Controls/Icons/App/不存在.png"));
        });
    }
}
