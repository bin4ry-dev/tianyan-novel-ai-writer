using System.Collections.Generic;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using TY.Framework.Common.Contracts;

namespace TY.Framework.UI.Chat;

public static class ComposerPills
{
    public const char Marker = '@';

    public static Border Chrome(GenerationReference reference)
    {
        TextBlock label = new()
        {
            Text = string.Concat(Marker.ToString(), reference.Title),
            VerticalAlignment = VerticalAlignment.Center
        };

        label.SetResourceReference(TextBlock.ForegroundProperty, "ShellAccentBrush");

        Border chrome = new()
        {
            Padding = new Thickness(4, 0, 4, 0),
            CornerRadius = new CornerRadius(4),
            Child = label,
            Tag = reference
        };

        chrome.SetResourceReference(Border.BackgroundProperty, "ShellSelectionBrush");

        return chrome;
    }

    public static InlineUIContainer Pill(GenerationReference reference)
    {
        return new InlineUIContainer(Chrome(reference))
        {
            BaselineAlignment = BaselineAlignment.Center,
            Tag = reference
        };
    }

    public static InlineUIContainer Pill(GenerationReference reference, TextPointer at)
    {
        return new InlineUIContainer(Chrome(reference), at)
        {
            BaselineAlignment = BaselineAlignment.Center,
            Tag = reference
        };
    }

    public static GenerationReference? ReferenceOf(Inline inline)
    {
        return inline is InlineUIContainer { Tag: GenerationReference reference } ? reference : null;
    }

    public static string? MentionKeyword(string before)
    {
        int at = before.LastIndexOf(Marker);

        if (at < 0)
        {
            return null;
        }

        string keyword = before[(at + 1)..];

        foreach (char letter in keyword)
        {
            if (char.IsWhiteSpace(letter))
            {
                return null;
            }
        }

        return keyword;
    }

    public static string Flatten(FlowDocument document)
    {
        StringBuilder builder = new();
        bool firstBlock = true;

        foreach (Block block in document.Blocks)
        {
            if (!firstBlock)
            {
                builder.Append('\n');
            }

            firstBlock = false;

            if (block is Paragraph paragraph)
            {
                Flatten(paragraph.Inlines, builder);
            }
        }

        return builder.ToString();
    }

    public static IReadOnlyList<GenerationReference> References(FlowDocument document)
    {
        List<GenerationReference> references = [];

        foreach (Block block in document.Blocks)
        {
            if (block is not Paragraph paragraph)
            {
                continue;
            }

            foreach (Inline inline in paragraph.Inlines)
            {
                if (ReferenceOf(inline) is { } reference)
                {
                    references.Add(reference);
                }
            }
        }

        return references;
    }

    private static void Flatten(InlineCollection inlines, StringBuilder builder)
    {
        foreach (Inline inline in inlines)
        {
            switch (inline)
            {
                case Run run:
                    builder.Append(run.Text);

                    break;

                case InlineUIContainer { Tag: GenerationReference reference }:
                    builder.Append(Marker);
                    builder.Append(reference.Title);

                    break;

                case LineBreak:
                    builder.Append('\n');

                    break;

                case Span span:
                    Flatten(span.Inlines, builder);

                    break;
            }
        }
    }
}
