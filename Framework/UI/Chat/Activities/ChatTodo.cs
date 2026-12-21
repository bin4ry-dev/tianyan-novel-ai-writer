using System;
using System.Globalization;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using TY.Framework.Common.Contracts;

namespace TY.Framework.UI.Chat;

public sealed partial class ChatTodo : ObservableObject
{
    public ChatTodo(string domainKey, string title, AgentPlanLineState state, string detail = "")
    {
        DomainKey = domainKey;
        _title = title;
        _state = state;
        _detail = detail;
    }

    public string DomainKey { get; }

    [ObservableProperty]
    private string _title;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSettled))]
    [NotifyPropertyChangedFor(nameof(HasDetail))]
    private AgentPlanLineState _state;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDetail))]
    private string _detail;

    public bool HasDetail => State == AgentPlanLineState.Stopped && Detail.Length > 0;

    public bool IsSettled => State is AgentPlanLineState.Done
        or AgentPlanLineState.Partial
        or AgentPlanLineState.Stopped
        or AgentPlanLineState.Skipped;

    public static ChatTodo From(AgentPlanLine line)
    {
        return new ChatTodo(line.DomainKey, line.Label, line.State, line.Detail);
    }

    public bool Matches(AgentPlanLine line)
    {
        return string.Equals(DomainKey, line.DomainKey, StringComparison.Ordinal);
    }

    public void Absorb(AgentPlanLine line)
    {
        Title = line.Label;
        State = line.State;
        Detail = line.Detail;
    }
}

public sealed class ChatTodoStatusConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is AgentPlanLineState state ? Spoken(state) : string.Empty;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return Binding.DoNothing;
    }

    public static string Spoken(AgentPlanLineState state)
    {
        return state switch
        {
            AgentPlanLineState.Running => ChatText.StatusTodoRunning,
            AgentPlanLineState.Done => ChatText.StatusTodoDone,
            AgentPlanLineState.Partial => ChatText.StatusTodoPartial,
            AgentPlanLineState.Stopped => ChatText.StatusTodoStopped,
            AgentPlanLineState.Skipped => ChatText.StatusTodoSkipped,
            _ => ChatText.StatusTodoPending
        };
    }
}
