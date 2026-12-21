using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace TY.Modules.Works;

public sealed record SheetLink(string EntryId, string Title);

public sealed partial class SheetSection : ObservableObject
{
    public SheetSection(string name, string iconKey, IReadOnlyList<SheetField> fields)
    {
        Name = name;
        IconKey = iconKey;
        Fields = fields;
    }

    public string Name { get; }

    public string IconKey { get; }

    public IReadOnlyList<SheetField> Fields { get; }

    [ObservableProperty]
    private string _status = string.Empty;

    public bool Holds(SheetField field)
    {
        return Fields.Any(owned => Holds(owned, field));
    }

    private static bool Holds(SheetField owner, SheetField sought)
    {
        return ReferenceEquals(owner, sought)
            || owner.Rows.SelectMany(row => row.Fields).Any(cell => Holds(cell, sought));
    }
}

public sealed partial class SheetRow : ObservableObject
{
    public SheetRow(IReadOnlyList<SheetField> fields)
    {
        Fields = fields;

        foreach (SheetField field in fields)
        {
            field.PropertyChanged += OnFieldChanged;
            field.Links.CollectionChanged += OnLinksChanged;
        }
    }

    public IReadOnlyList<SheetField> Fields { get; }

    [ObservableProperty]
    private bool _isExpanded;

    public string Summary
    {
        get
        {
            foreach (SheetField cell in Fields)
            {
                string value = Display(cell);

                if (value.Length > 0)
                {
                    return value;
                }
            }

            return WorksText.NoneRowSummary;
        }
    }

    [RelayCommand]
    private void Toggle()
    {
        IsExpanded = !IsExpanded;
    }

    private static string Display(SheetField field)
    {
        return field.Kind switch
        {
            WorkFieldKind.Choice => field.Choice?.Name ?? string.Empty,
            WorkFieldKind.Reference => field.Links.FirstOrDefault()?.Title ?? string.Empty,
            WorkFieldKind.Table => string.Empty,
            _ => field.Text.Trim()
        };
    }

    private void OnFieldChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(SheetField.Text) or nameof(SheetField.Choice))
        {
            OnPropertyChanged(nameof(Summary));
        }
    }

    private void OnLinksChanged(object? sender, NotifyCollectionChangedEventArgs args)
    {
        OnPropertyChanged(nameof(Summary));
    }
}

public sealed partial class SheetField : ObservableObject
{
    public const int NumberDigits = 9;

    public SheetField(WorkFieldRow row, bool readOnly = false)
    {
        Key = row.Key;
        Name = row.Name;
        Kind = row.Kind;
        Multiple = row.Multiple;
        ReferenceDomainKey = row.ReferenceDomainKey;
        IsReadOnly = readOnly || row.Fill == WorkFieldFill.System;
        Choices = row.Choices;
        Children = row.Children;
        Width = row.Width;
        SingleLine = row.SingleLine;

        Links.CollectionChanged += (_, _) => OnPropertyChanged(nameof(DisplayText));
    }

    public string Key { get; }

    public string Name { get; }

    public WorkFieldKind Kind { get; }

    public bool Multiple { get; }

    public string? ReferenceDomainKey { get; }

    public bool IsReadOnly { get; }

    public WorkFieldWidth Width { get; }

    public bool SingleLine { get; }

    public double WidthFraction => Width switch
    {
        WorkFieldWidth.ThreeQuarters => 0.75,
        WorkFieldWidth.TwoThirds => 2.0 / 3.0,
        WorkFieldWidth.Half => 0.5,
        WorkFieldWidth.Third => 1.0 / 3.0,
        WorkFieldWidth.Quarter => 0.25,
        _ => 1.0
    };

    public IReadOnlyList<WorkFieldChoice> Choices { get; }

    public IReadOnlyList<WorkFieldRow> Children { get; }

    public ObservableCollection<SheetLink> Links { get; } = [];

    public ObservableCollection<SheetRow> Rows { get; } = [];

    public ObservableCollection<SheetLink> Options { get; } = [];

    public bool IsEditable => !IsReadOnly;

    public bool TakesOneLink => Kind == WorkFieldKind.Reference && !Multiple;

    public bool IsArticle => Kind == WorkFieldKind.Text && !SingleLine;

    public string DisplayText
    {
        get
        {
            string value = Kind switch
            {
                WorkFieldKind.Choice => Choice?.Name ?? string.Empty,
                WorkFieldKind.Reference => string.Join("、", Links.Select(link => link.Title)),
                WorkFieldKind.Table => string.Empty,
                _ => Text.Trim()
            };

            return value.Length > 0 ? value : "—";
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayText))]
    private string _text = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayText))]
    private WorkFieldChoice? _choice;

    [ObservableProperty]
    private SheetLink? _selected;

    public void Link(SheetLink link)
    {
        if (IsReadOnly)
        {
            return;
        }

        Load(link);
    }

    public void Load(SheetLink link)
    {
        if (Links.Any(taken => taken.EntryId == link.EntryId))
        {
            return;
        }

        if (TakesOneLink)
        {
            Links.Clear();
        }

        Links.Add(link);
    }

    public void Offer(IReadOnlyList<SheetLink> options)
    {
        if (!TakesOneLink)
        {
            return;
        }

        SheetLink? current = Links.FirstOrDefault();

        Options.Clear();

        foreach (SheetLink option in options)
        {
            Options.Add(option);
        }

        if (current is { EntryId.Length: > 0 } && Options.All(option => option.EntryId != current.EntryId))
        {
            Options.Add(current);
        }

        Selected = current is { EntryId.Length: > 0 }
            ? Options.First(option => option.EntryId == current.EntryId)
            : Options.FirstOrDefault(option => option.EntryId.Length == 0);
    }

    [RelayCommand]
    private void Unlink(SheetLink? link)
    {
        if (!IsReadOnly && link is not null)
        {
            Links.Remove(link);
        }
    }

    [RelayCommand]
    private void AddRow()
    {
        if (!IsReadOnly && Kind == WorkFieldKind.Table)
        {
            Rows.Add(new SheetRow([.. Children.Select(child => new SheetField(child))]) { IsExpanded = true });
        }
    }

    [RelayCommand]
    private void RemoveRow(SheetRow? row)
    {
        if (!IsReadOnly && row is not null)
        {
            Rows.Remove(row);
        }
    }

    partial void OnSelectedChanged(SheetLink? value)
    {
        if (!TakesOneLink)
        {
            return;
        }

        Links.Clear();

        if (value is { EntryId.Length: > 0 })
        {
            Links.Add(value);
        }
    }

    partial void OnTextChanged(string value)
    {
        if (Kind != WorkFieldKind.Number || IsReadOnly)
        {
            return;
        }

        string digits = Digits(value);

        if (digits != value)
        {
            Text = digits;
        }
    }

    private static string Digits(string value)
    {
        StringBuilder kept = new(Math.Min(value.Length, NumberDigits));

        foreach (char letter in value)
        {
            if (char.IsAsciiDigit(letter) && kept.Length < NumberDigits)
            {
                kept.Append(letter);
            }
        }

        return kept.ToString();
    }
}

public static class SheetFields
{
    public static IReadOnlyList<SheetSection> Build(
        string domainKey,
        IReadOnlyDictionary<string, JsonElement> values,
        Func<string, string, string> titleOf,
        bool readOnly = false)
    {
        List<SheetSection> sections = [];
        string iconKey = WorkDomains.Find(domainKey)?.IconKey ?? string.Empty;

        foreach (WorkFieldGroup group in WorkFields.Grouped(domainKey))
        {
            List<SheetField> fields = [];

            foreach (WorkFieldRow row in group.Rows)
            {
                SheetField field = new(row, readOnly);

                values.TryGetValue(row.Key, out JsonElement value);

                Fill(field, value, titleOf, readOnly);
                fields.Add(field);
            }

            sections.Add(new SheetSection(group.Name, iconKey, fields));
        }

        return sections;
    }

    public static IReadOnlyDictionary<string, JsonElement> Collect(IEnumerable<SheetSection> sections)
    {
        Dictionary<string, JsonElement> values = new(StringComparer.Ordinal);

        foreach (SheetField field in sections.SelectMany(section => section.Fields))
        {
            if (field.IsReadOnly)
            {
                continue;
            }

            values[field.Key] = Pack(field);
        }

        return values;
    }

    private static void Fill(
        SheetField field,
        JsonElement value,
        Func<string, string, string> titleOf,
        bool readOnly = false)
    {
        switch (field.Kind)
        {
            case WorkFieldKind.Choice:
                string? chosen = Word(value);

                field.Choice = field.Choices.FirstOrDefault(choice => choice.Key == chosen);

                break;

            case WorkFieldKind.Reference:
                foreach (string entryId in Words(value))
                {
                    field.Load(new SheetLink(entryId, titleOf(field.ReferenceDomainKey ?? string.Empty, entryId)));
                }

                break;

            case WorkFieldKind.Table:
                foreach (JsonElement item in Items(value))
                {
                    SheetRow row = new([.. field.Children.Select(child => new SheetField(child, readOnly))]);

                    foreach (SheetField cell in row.Fields)
                    {
                        Fill(
                            cell,
                            item.ValueKind == JsonValueKind.Object
                                && item.TryGetProperty(cell.Key, out JsonElement inner)
                                    ? inner
                                    : default,
                            titleOf,
                            readOnly);
                    }

                    field.Rows.Add(row);
                }

                break;

            default:
                field.Text = Word(value) ?? Scalar(value);

                break;
        }
    }

    private static JsonElement Pack(SheetField field)
    {
        switch (field.Kind)
        {
            case WorkFieldKind.Number:
                return WorkPlaceholders.Number(
                    int.TryParse(field.Text.Trim(), out int number) ? number : 0);

            case WorkFieldKind.Choice:
                return WorkPlaceholders.Word(field.Choice?.Key ?? string.Empty);

            case WorkFieldKind.Reference when field.Multiple:
                return Write(writer =>
                {
                    writer.WriteStartArray();

                    foreach (SheetLink link in field.Links)
                    {
                        writer.WriteStringValue(link.EntryId);
                    }

                    writer.WriteEndArray();
                });

            case WorkFieldKind.Reference:
                return WorkPlaceholders.Word(field.Links.FirstOrDefault()?.EntryId ?? string.Empty);

            case WorkFieldKind.Table:
                return Write(writer =>
                {
                    writer.WriteStartArray();

                    foreach (SheetRow row in field.Rows)
                    {
                        writer.WriteStartObject();

                        foreach (SheetField cell in row.Fields)
                        {
                            writer.WritePropertyName(cell.Key);

                            Pack(cell).WriteTo(writer);
                        }

                        writer.WriteEndObject();
                    }

                    writer.WriteEndArray();
                });

            default:
                return WorkPlaceholders.Word(field.Text.Trim());
        }
    }

    private static JsonElement Write(Action<Utf8JsonWriter> body)
    {
        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            body(writer);
        }

        using JsonDocument document = JsonDocument.Parse(buffer.ToArray());

        return document.RootElement.Clone();
    }

    private static string? Word(JsonElement value)
    {
        return value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }

    private static string Scalar(JsonElement value)
    {
        return value.ValueKind == JsonValueKind.Number ? value.ToString() : string.Empty;
    }

    private static IReadOnlyList<string> Words(JsonElement value)
    {
        if (Word(value) is { Length: > 0 } single)
        {
            return [single];
        }

        List<string> words = [];

        foreach (JsonElement item in Items(value))
        {
            if (Word(item) is { Length: > 0 } text)
            {
                words.Add(text);
            }
        }

        return words;
    }

    private static IReadOnlyList<JsonElement> Items(JsonElement value)
    {
        return value.ValueKind == JsonValueKind.Array ? [.. value.EnumerateArray()] : [];
    }
}
