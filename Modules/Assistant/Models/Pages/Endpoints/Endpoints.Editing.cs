using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using TY.Framework.UI.Dialogs;
using TY.Framework.UI.Text;

namespace TY.Modules.Assistant.Models;

public sealed class EndpointsEditing
{
    private readonly ModelsSession _session;

    private readonly ModelListing _listing;

    private readonly IInput _input;

    private readonly IConfirm _confirm;

    private readonly ILogger _logger;

    private readonly Dictionary<EndpointKind, ProviderItem> _drafts;

    private readonly Action<string> _report;

    private readonly Action<bool> _busy;

    private readonly Action<ProviderItem?> _follow;

    public EndpointsEditing(
        ModelsSession session,
        ModelListing listing,
        IInput input,
        IConfirm confirm,
        ILogger logger,
        Dictionary<EndpointKind, ProviderItem> drafts,
        Action<string> report,
        Action<bool> busy,
        Action<ProviderItem?> follow)
    {
        _session = session;
        _listing = listing;
        _input = input;
        _confirm = confirm;
        _logger = logger;
        _drafts = drafts;
        _report = report;
        _busy = busy;
        _follow = follow;
    }

    public void SaveFailed(Exception failure, string subject)
    {
        _logger.LogError(failure, "模型配置没能落盘，磁盘上还是上一次保存的内容：{Subject}", subject);

        _report(ModelsText.StatusSaveFailed);
    }

    public Task RemoveEndpointAsync()
    {
        return _listing.IsEvery ? RemoveEveryAsync() : RemoveCurrentAsync();
    }

    private async Task RemoveCurrentAsync()
    {
        ProviderItem? endpoint = _session.CurrentEndpoint;

        if (endpoint is null)
        {
            _report(ModelsText.StatusNoEndpoint);

            return;
        }

        if (!_confirm.Ask(new ConfirmRequest(
            ModelsText.ButtonRemoveEndpoint,
            ModelsText.ConfirmRemoveEndpoint(endpoint.Title),
            FormText.Confirm)))
        {
            return;
        }

        _busy(true);

        try
        {
            await _session.RemoveEndpointAsync(endpoint);

            _follow(_session.CurrentEndpoint);

            _listing.Refresh();

            _report(ModelsText.StatusEndpointRemoved(endpoint.Title));
        }
        catch (Exception failure) when (ModelsOptionsStore.IsWriteFailure(failure))
        {
            SaveFailed(failure, endpoint.Key);
        }
        finally
        {
            _busy(false);
        }
    }

    private async Task RemoveEveryAsync()
    {
        int configured = _session.Configured.Count;

        if (configured == 0)
        {
            _report(ModelsText.StatusNoEndpoint);

            return;
        }

        if (!_confirm.Ask(new ConfirmRequest(
            ModelsText.ButtonRemoveEvery,
            ModelsText.ConfirmRemoveEvery(configured),
            FormText.Confirm)))
        {
            return;
        }

        _busy(true);

        try
        {
            int removed = await _session.RemoveEveryAsync();

            _drafts.Clear();

            _follow(_session.CurrentEndpoint);

            _listing.Refresh();

            _report(ModelsText.StatusEveryRemoved(removed));
        }
        catch (Exception failure) when (ModelsOptionsStore.IsWriteFailure(failure))
        {
            SaveFailed(failure, ModelsText.ButtonRemoveEvery);
        }
        finally
        {
            _busy(false);
        }
    }

    public async Task AddModelAsync()
    {
        ProviderItem? endpoint = _session.CurrentEndpoint;

        if (endpoint is null)
        {
            return;
        }

        string? id = _input.Ask(new InputRequest(
            ModelsText.ButtonAddModel,
            ModelsText.FieldModelId,
            string.Empty,
            FormText.Confirm));

        if (string.IsNullOrWhiteSpace(id))
        {
            return;
        }

        _busy(true);

        try
        {
            if (await _session.AddModelAsync(endpoint, id))
            {
                _listing.Refresh();

                _report(ModelsText.StatusModelAdded(id.Trim()));

                return;
            }

            _logger.LogWarning("手填的模型没能加进清单：{Endpoint}", endpoint.Key);

            _report(ModelsText.StatusModelExists);
        }
        catch (Exception failure) when (ModelsOptionsStore.IsWriteFailure(failure))
        {
            SaveFailed(failure, id.Trim());
        }
        finally
        {
            _busy(false);
        }
    }

    public async Task ToggleModelAsync(ModelItem? model)
    {
        if (model is null)
        {
            return;
        }

        try
        {
            await _session.SaveModelStateAsync(model);

            _report(string.Empty);
        }
        catch (Exception failure) when (ModelsOptionsStore.IsWriteFailure(failure))
        {
            SaveFailed(failure, model.Id);
        }

        _listing.RefreshAfterToggle();
    }

    public async Task ApplyAssignmentAsync(AssignmentItem? assignment)
    {
        if (assignment is null)
        {
            return;
        }

        try
        {
            await _session.SaveAssignmentAsync(assignment);

            _report(string.Empty);
        }
        catch (Exception failure) when (ModelsOptionsStore.IsWriteFailure(failure))
        {
            SaveFailed(failure, ModelPurposes.Describe(assignment.Purpose));
        }
    }

    public async Task RemoveModelAsync(ModelItem? model)
    {
        if (model is null)
        {
            return;
        }

        if (!_confirm.Ask(new ConfirmRequest(
            ModelsText.ButtonRemoveModel,
            ModelsText.ConfirmRemoveModel(model.Title),
            FormText.Confirm)))
        {
            return;
        }

        _busy(true);

        try
        {
            if (await _session.RemoveModelAsync(model))
            {
                _listing.Refresh();

                _report(ModelsText.StatusModelRemoved(model.Title));

                return;
            }

            _logger.LogWarning("要删的模型行已经不在清单里：{Model}", model.Id);

            _report(ModelsText.StatusNoModel);
        }
        catch (Exception failure) when (ModelsOptionsStore.IsWriteFailure(failure))
        {
            SaveFailed(failure, model.Id);
        }
        finally
        {
            _busy(false);
        }
    }

    public async Task BulkAsync(bool enabled)
    {
        ProviderItem? endpoint = _session.CurrentEndpoint;

        if (endpoint is null)
        {
            _report(ModelsText.StatusNoEndpoint);

            return;
        }

        if (!enabled && _listing.IsEvery && !AskDisableEvery())
        {
            return;
        }

        _busy(true);

        try
        {
            int changed = await _session.SetEnabledAsync(_listing.Targets(), enabled);

            _report(ModelsText.StatusBulk(changed));
        }
        catch (Exception failure) when (ModelsOptionsStore.IsWriteFailure(failure))
        {
            SaveFailed(failure, endpoint.Key);
        }
        finally
        {
            _listing.RefreshAfterToggle();

            _busy(false);
        }
    }

    private bool AskDisableEvery()
    {
        return _confirm.Ask(new ConfirmRequest(
            ModelsText.ButtonDisableEvery,
            ModelsText.ConfirmDisableEvery(_session.Configured.Count),
            FormText.Confirm));
    }
}
