using System.Text;
using global::TY.Framework.Common.Helpers.Http;
using Xunit;

namespace TY.Tests.Framework.Common.Helpers.Http;

public class HttpTextTests
{
    private const string Chinese =
        "第一章 苏醒，夜色像潮水一样漫过整座城市，他睁开眼睛，听见自己心跳的声音。";

    static HttpTextTests()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    private static byte[] In(string charset, string text)
    {
        return Encoding.GetEncoding(charset).GetBytes(text);
    }

    [Fact]
    public void EmptyBytesDecodeToEmptyString()
    {
        Assert.Equal(string.Empty, HttpText.Decode([], "utf-8"));
    }

    [Fact]
    public void PlainUtf8DecodesWithoutAnyCharsetHint()
    {
        byte[] bytes = Encoding.UTF8.GetBytes(Chinese);

        Assert.Equal(Chinese, HttpText.Decode(bytes, null));
    }

    [Fact]
    public void HeaderCharsetGbkDecodesChinese()
    {
        byte[] bytes = In("gb18030", Chinese);

        Assert.Equal(Chinese, HttpText.Decode(bytes, "gbk"));
    }

    [Fact]
    public void MetaCharsetGbkIsHonouredWhenTheHeaderIsSilent()
    {
        string page = "<html><head><meta charset=\"gbk\"></head><body>" + Chinese + "</body></html>";
        byte[] bytes = In("gb18030", page);

        string decoded = HttpText.Decode(bytes, null);

        Assert.Contains(Chinese, decoded);
    }

    [Fact]
    public void InvalidUtf8FallsBackToChineseInsteadOfMangling()
    {
        byte[] bytes = In("gb18030", Chinese);

        Assert.Equal(Chinese, HttpText.Decode(bytes, null));
    }

    [Fact]
    public void Utf8ByteOrderMarkIsStripped()
    {
        byte[] body = Encoding.UTF8.GetBytes(Chinese);
        byte[] bytes = [0xEF, 0xBB, 0xBF, .. body];

        string decoded = HttpText.Decode(bytes, null);

        Assert.Equal(Chinese, decoded);
        Assert.DoesNotContain('\uFEFF', decoded);
    }

    [Fact]
    public void AnUnknownCharsetLabelDoesNotThrowAndStillDecodes()
    {
        byte[] bytes = Encoding.UTF8.GetBytes(Chinese);

        Assert.Equal(Chinese, HttpText.Decode(bytes, "x-unknown-label"));
    }
}
