using System;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Contracts;
using TY.Framework.UI.Chat;

namespace TY.Modules.Works;

public sealed partial class ConversationGates : ObservableObject
{
    private readonly WorkWordGateStore _store;

    private readonly IPromptCatalog _prompts;

    private readonly ILogger _logger;

    private readonly Action<string> _report;

    private bool _filling;

    public ConversationGates(
        WorkWordGateStore store,
        IPromptCatalog prompts,
        ILogger logger,
        Action<string> report)
    {
        _store = store;
        _prompts = prompts;
        _logger = logger;
        _report = report;

        Adopt(store.Current);
    }

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditPolish))]
    private bool _proseChecked;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditPolish))]
    private bool _polishChecked;

    [ObservableProperty]
    private string _proseFloor = string.Empty;

    [ObservableProperty]
    private string _proseCeiling = string.Empty;

    [ObservableProperty]
    private string _polishFloor = string.Empty;

    [ObservableProperty]
    private string _polishCeiling = string.Empty;

    [ObservableProperty]
    private string _validation = string.Empty;

    [ObservableProperty]
    private string _proseRange = string.Empty;

    [ObservableProperty]
    private string _polishRange = string.Empty;

    public bool CanEditPolish => ProseChecked && PolishChecked;

    public int Target => _prompts.TargetWords(WorkDomains.ManuscriptKey);

    partial void OnIsOpenChanged(bool value)
    {
        if (value)
        {
            Adopt(_store.Current);
            Describe(_store.Current);

            return;
        }

        if (Typed() is { } typed && typed != _store.Current)
        {
            TrySave(typed);
        }
    }

    partial void OnProseCheckedChanged(bool value)
    {
        Flip(gates => gates with { ProseChecked = value });
    }

    partial void OnPolishCheckedChanged(bool value)
    {
        Flip(gates => gates with { PolishChecked = value });
    }

    partial void OnProseFloorChanged(string value)
    {
        Preview();
    }

    partial void OnProseCeilingChanged(string value)
    {
        Preview();
    }

    partial void OnPolishFloorChanged(string value)
    {
        Preview();
    }

    partial void OnPolishCeilingChanged(string value)
    {
        Preview();
    }

    private void Flip(Func<WorkWordGates, WorkWordGates> change)
    {
        if (_filling)
        {
            return;
        }

        if (TrySave(change(_store.Current)))
        {
            Describe(Typed() ?? _store.Current);

            return;
        }

        Revert();
    }

    private void Preview()
    {
        if (_filling)
        {
            return;
        }

        Describe(Typed() ?? _store.Current);
    }

    private WorkWordGates? Typed()
    {
        if (!Read(ProseFloor, out int proseFloor)
            || !Read(ProseCeiling, out int proseCeiling)
            || !Read(PolishFloor, out int polishFloor)
            || !Read(PolishCeiling, out int polishCeiling))
        {
            Validation = ChatText.ValidationGateRange(WorkWordGates.MinimumPercent, WorkWordGates.MaximumPercent);

            return null;
        }

        if (proseFloor > proseCeiling || polishFloor > polishCeiling)
        {
            Validation = ChatText.ValidationGateOrder;

            return null;
        }

        Validation = string.Empty;

        return _store.Current with
        {
            ProseFloor = proseFloor,
            ProseCeiling = proseCeiling,
            PolishFloor = polishFloor,
            PolishCeiling = polishCeiling
        };
    }

    private bool TrySave(WorkWordGates gates)
    {
        try
        {
            _store.Save(gates);

            return true;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or AggregateException)
        {
            _logger.LogWarning(failure, "生成参数没能写盘，字数闸继续按上一份判：{Path}", _store.FilePath);

            Validation = ChatText.StatusGateSaveFailed;

            _report(ChatText.StatusGateSaveFailed);

            return false;
        }
    }

    private void Revert()
    {
        _filling = true;

        try
        {
            ProseChecked = _store.Current.ProseChecked;
            PolishChecked = _store.Current.PolishChecked;
        }
        finally
        {
            _filling = false;
        }
    }

    private void Adopt(WorkWordGates gates)
    {
        _filling = true;

        try
        {
            ProseChecked = gates.ProseChecked;
            PolishChecked = gates.PolishChecked;
            ProseFloor = Said(gates.ProseFloor);
            ProseCeiling = Said(gates.ProseCeiling);
            PolishFloor = Said(gates.PolishFloor);
            PolishCeiling = Said(gates.PolishCeiling);
            Validation = string.Empty;
        }
        finally
        {
            _filling = false;
        }
    }

    private void Describe(WorkWordGates gates)
    {
        int target = Target;

        ProseRange = target > 0
            ? ChatText.SummaryGateProse(
                WorkAllocation.Count(target),
                WorkAllocation.Count(gates.Floor(target)),
                WorkAllocation.Count(gates.Ceiling(target)))
            : ChatText.NoneGateTarget;

        PolishRange = ChatText.SummaryGatePolish(gates.PolishFloor, gates.PolishCeiling);
    }

    private static bool Read(string text, out int value)
    {
        return int.TryParse(text.Trim(), out value)
            && value >= WorkWordGates.MinimumPercent
            && value <= WorkWordGates.MaximumPercent;
    }

    private static string Said(int value)
    {
        return value.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }
}
