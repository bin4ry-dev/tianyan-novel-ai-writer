using System;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TY.Framework.UI.Chat;

namespace TY.Modules.Works;

public sealed partial class ConversationPlanBar : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPlan))]
    private ChatBubble? _card;

    [ObservableProperty]
    private string _count = string.Empty;

    [ObservableProperty]
    private string _caption = string.Empty;

    [ObservableProperty]
    private ConversationPlanTone _tone;

    [ObservableProperty]
    private bool _isOpen;

    public bool HasPlan => Card is not null;

    public event Action<ChatBubble>? LocateRequested;

    public void Show(ChatBubble? card)
    {
        Card = card;

        if (card is null)
        {
            Count = string.Empty;
            Caption = string.Empty;
            Tone = ConversationPlanTone.Running;
            IsOpen = false;

            return;
        }

        Count = WorksPlanText.SummaryPlanCount(ConversationPlan.Ordinal(card), card.Todos.Count);
        Caption = card.Standing is { } standing
            ? WorksPlanText.SummaryPlanCaption(card.Header, standing.Title)
            : card.Header;
        Tone = ConversationPlan.Tone(card);
    }

    [RelayCommand]
    private void Locate()
    {
        if (Card is not { } card)
        {
            return;
        }

        IsOpen = false;

        LocateRequested?.Invoke(card);
    }
}
