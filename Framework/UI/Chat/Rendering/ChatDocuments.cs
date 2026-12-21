using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Threading;

namespace TY.Framework.UI.Chat;

public static class ChatDocuments
{
    private static readonly MdXaml.Markdown Engine = new();

    private static int _warmed;

    public static void Warm(Dispatcher dispatcher)
    {
        if (Interlocked.Exchange(ref _warmed, 1) == 1)
        {
            return;
        }

        _ = dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
        {
            Render("# warm");
            ChatThinkingText.Warm();
        }));
    }

    public static FlowDocument? Render(string markdown)
    {
        FlowDocument? document = Transform(markdown);

        if (document is not null)
        {
            Flatten(document);
        }

        return document;
    }

    public static FlowDocument? Transform(string markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown))
        {
            return null;
        }

        try
        {
            FlowDocument document = Engine.Transform(markdown);
            document.PagePadding = new Thickness(0);

            return document;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    public static IReadOnlyList<Run> Mentions(string body, IReadOnlyList<string>? mentions)
    {
        if (body.Length == 0)
        {
            return [];
        }

        if (mentions is null || mentions.Count == 0 || body.IndexOf(ComposerPills.Marker) < 0)
        {
            return [new Run(body)];
        }

        List<Run> runs = [];
        string[] tokens = [.. mentions.Where(title => title.Length > 0).Distinct().OrderByDescending(title => title.Length)];

        int cursor = 0;

        while (cursor < body.Length)
        {
            int at = body.IndexOf(ComposerPills.Marker, cursor);

            if (at < 0)
            {
                runs.Add(new Run(body[cursor..]));

                break;
            }

            string? hit = tokens.FirstOrDefault(title =>
                string.CompareOrdinal(body, at + 1, title, 0, title.Length) == 0);

            if (hit is null)
            {
                runs.Add(new Run(body[cursor..(at + 1)]));
                cursor = at + 1;

                continue;
            }

            if (at > cursor)
            {
                runs.Add(new Run(body[cursor..at]));
            }

            Run mention = new(string.Concat(ComposerPills.Marker.ToString(), hit));
            mention.SetResourceReference(TextElement.ForegroundProperty, "ShellAccentBrush");
            runs.Add(mention);
            cursor = at + 1 + hit.Length;
        }

        return runs;
    }

    public static bool Heads(Paragraph paragraph, double body)
    {
        return paragraph.FontSize > body;
    }

    public static void Accent(FlowDocument document, double body)
    {
        foreach (Block block in document.Blocks)
        {
            Emphasize(block, body);
        }
    }

    public static void Accent(Block block, double body)
    {
        Emphasize(block, body);
    }

    private static void Emphasize(Block block, double body)
    {
        if (block is Section section)
        {
            foreach (Block nested in section.Blocks)
            {
                Emphasize(nested, body);
            }

            return;
        }

        if (block is Paragraph paragraph && Heads(paragraph, body))
        {
            paragraph.SetResourceReference(TextElement.ForegroundProperty, "ShellAccentBrush");
        }
    }

    public static void Flatten(FlowDocument document)
    {
        if (document.Blocks.FirstBlock is { } first)
        {
            Thickness top = first.Margin;
            first.Margin = new Thickness(top.Left, 0, top.Right, top.Bottom);
        }

        if (document.Blocks.LastBlock is { } last)
        {
            Thickness bottom = last.Margin;
            last.Margin = new Thickness(bottom.Left, bottom.Top, bottom.Right, 0);
        }
    }
}
