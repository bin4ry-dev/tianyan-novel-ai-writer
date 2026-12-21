using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace TY.Tests.Services.Modules.Works;

internal sealed class OnnxCorpus
{
    private const int ChapterCount = 32;

    private const int EntityCount = 60;

    private const int ExtraChars = 150;

    private static readonly int[] ChapterTargets = [2600, 3300, 4100, 4800, 3700];

    private static readonly int[] EntityTargets = [180, 420, 800, 1300, 2000];

    private static readonly byte[] Separator = [0];

    private readonly List<string> _paragraphs;

    private OnnxCorpus(List<string> paragraphs)
    {
        _paragraphs = paragraphs;
    }

    public List<string> Chapters { get; } = [];

    public List<string> Extras { get; } = [];

    public List<string> Entities { get; } = [];

    public List<string> Queries { get; } = [];

    public List<string> Edges { get; } = [];

    public static OnnxCorpus Load(string directory)
    {
        List<string> paragraphs = [];

        foreach (string path in Directory
            .EnumerateFiles(directory, "*", SearchOption.AllDirectories)
            .Where(path => path.EndsWith(".md", StringComparison.OrdinalIgnoreCase)
                || path.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
            .OrderBy(path => path, StringComparer.Ordinal))
        {
            foreach (string raw in File.ReadLines(path, Encoding.UTF8))
            {
                string line = raw.Trim().TrimStart('#', '-', '*', '>', '|', ' ', '\t').Trim();

                if (line.Length >= 12 && CountHan(line) * 2 >= line.Length)
                {
                    paragraphs.Add(line);
                }
            }
        }

        OnnxCorpus corpus = new(paragraphs);

        corpus.Shape();

        return corpus;
    }

    private void Shape()
    {
        int cursor = 0;

        for (int index = 0; index < ChapterCount; index++)
        {
            Chapters.Add(Take(ref cursor, ChapterTargets[index % ChapterTargets.Length], "\n"));
            Extras.Add(Take(ref cursor, ExtraChars, string.Empty));
        }

        List<string> bases = [];

        for (int index = 0; index < EntityCount; index++)
        {
            string title = Slice(_paragraphs[cursor % _paragraphs.Count], 0, 8);
            string body = Take(ref cursor, EntityTargets[index % EntityTargets.Length], "\n");

            bases.Add(string.Concat(title, "\n", body));
        }

        for (int index = 0; index < bases.Count; index++)
        {
            Entities.Add(bases[index]);

            if (index % 4 == 0)
            {
                Entities.Add(Twin(bases[index], index / 4));
            }
        }

        foreach (string chapter in Chapters)
        {
            Queries.Add(Slice(chapter, chapter.Length / 3, 40));
            Queries.Add(Slice(chapter, chapter.Length * 2 / 3, 300));
        }

        string han = TakeHan(string.Concat(Chapters[0], Chapters[1], Chapters[2]), 3000);

        Edges.Add(string.Empty);
        Edges.Add("   ");
        Edges.Add("天");
        Edges.Add(han);
        Edges.Add(han[..1020]);
        Edges.Add(han[..1021]);
        Edges.Add(han[..1022]);
        Edges.Add(han[..1023]);
        Edges.Add(han[..1024]);
        Edges.Add(Chapters[3][..Math.Min(400, Chapters[3].Length)]);
        Edges.Add(Chapters[3][..Math.Min(400, Chapters[3].Length)]);
        Edges.Add("第3章 OnnxEmbeddings.EncodeAsync 在 1024 处截断，Cls 池化，768 维；int8 落盘。");
    }

    public JsonObject Describe()
    {
        return new JsonObject
        {
            ["段落"] = _paragraphs.Count,
            ["章数"] = Chapters.Count,
            ["章字数最小"] = Chapters.Min(chapter => chapter.Length),
            ["章字数最大"] = Chapters.Max(chapter => chapter.Length),
            ["章字数合计"] = Chapters.Sum(chapter => chapter.Length),
            ["条目"] = Entities.Count,
            ["查询"] = Queries.Count,
            ["边界样本"] = Edges.Count,
            ["语料指纹"] = Fingerprint()
        };
    }

    private string Fingerprint()
    {
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        foreach (string paragraph in _paragraphs)
        {
            hash.AppendData(Encoding.UTF8.GetBytes(paragraph));
            hash.AppendData(Separator);
        }

        return Convert.ToHexString(hash.GetHashAndReset())[..16];
    }

    private string Take(ref int cursor, int target, string separator)
    {
        StringBuilder text = new(target + 256);

        while (text.Length < target)
        {
            if (text.Length > 0)
            {
                text.Append(separator);
            }

            text.Append(_paragraphs[cursor % _paragraphs.Count]);
            cursor++;
        }

        return text.ToString();
    }

    private static string Twin(string text, int variant)
    {
        return (variant % 3) switch
        {
            0 => text[..(text.Length * 85 / 100)],
            1 => string.Concat(text, "\n", Slice(text, text.Length / 2, 60)),
            _ => text.Replace('的', '之').Replace('是', '乃')
        };
    }

    private static string Slice(string text, int start, int length)
    {
        int from = Math.Clamp(start, 0, Math.Max(0, text.Length - 1));
        int span = Math.Min(length, text.Length - from);

        return text.Substring(from, span).Replace("\n", string.Empty, StringComparison.Ordinal);
    }

    private static string TakeHan(string text, int length)
    {
        StringBuilder han = new(length);

        foreach (char character in text)
        {
            if (IsHan(character))
            {
                han.Append(character);

                if (han.Length == length)
                {
                    break;
                }
            }
        }

        return han.ToString();
    }

    private static int CountHan(string text)
    {
        int count = 0;

        foreach (char character in text)
        {
            if (IsHan(character))
            {
                count++;
            }
        }

        return count;
    }

    private static bool IsHan(char character)
    {
        return character is >= '\u4E00' and <= '\u9FFF';
    }
}
