using System;
using System.Text;
using System.Text.RegularExpressions;

namespace TY.Framework.Common.Helpers.Http;

public static class HttpText
{
    public const int SniffLimit = 4096;

    public const string ChineseFallback = "gb18030";

    private static readonly UTF8Encoding Utf8Strict = new(false, true);

    private static readonly Regex CharsetMark = new(
        "charset\\s*=\\s*[\"']?\\s*([a-zA-Z0-9_:.\\-]+)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    static HttpText()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    public static string Decode(ReadOnlySpan<byte> bytes, string? headerCharset)
    {
        if (bytes.Length == 0)
        {
            return string.Empty;
        }

        if (Bom(bytes, out Encoding? marked, out int skip))
        {
            return marked!.GetString(bytes[skip..]);
        }

        if (Resolve(headerCharset) is { } declared)
        {
            return declared.GetString(bytes);
        }

        if (Resolve(Sniff(bytes)) is { } embedded)
        {
            return embedded.GetString(bytes);
        }

        return Guess(bytes);
    }

    private static bool Bom(ReadOnlySpan<byte> bytes, out Encoding? encoding, out int skip)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            encoding = Encoding.UTF8;
            skip = 3;

            return true;
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            encoding = Encoding.Unicode;
            skip = 2;

            return true;
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            encoding = Encoding.BigEndianUnicode;
            skip = 2;

            return true;
        }

        encoding = null;
        skip = 0;

        return false;
    }

    private static string? Sniff(ReadOnlySpan<byte> bytes)
    {
        int take = Math.Min(bytes.Length, SniffLimit);
        string head = Encoding.Latin1.GetString(bytes[..take]);
        Match match = CharsetMark.Match(head);

        return match.Success ? match.Groups[1].Value : null;
    }

    private static Encoding? Resolve(string? label)
    {
        if (string.IsNullOrWhiteSpace(label))
        {
            return null;
        }

        string name = label.Trim().Trim('"', '\'').ToLowerInvariant();

        name = name switch
        {
            "gb2312" or "gbk" or "gb_2312" or "gb_2312-80" or "csgb2312" or "chinese" => ChineseFallback,
            "utf8" => "utf-8",
            _ => name
        };

        try
        {
            return Encoding.GetEncoding(name);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static string Guess(ReadOnlySpan<byte> bytes)
    {
        try
        {
            return Utf8Strict.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            try
            {
                return Encoding.GetEncoding(ChineseFallback).GetString(bytes);
            }
            catch (ArgumentException)
            {
                return Encoding.UTF8.GetString(bytes);
            }
        }
    }
}
