using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Notification.Core;

namespace TY.Tests.Framework.General.Notifications;

public sealed class RecordingNotifications : INotificationService
{
    public List<NotificationRequest> Requests { get; } = new();

    public int DismissAllCalls { get; private set; }

    public List<Guid> Dismissed { get; } = new();

    public Guid Show(NotificationRequest request)
    {
        Requests.Add(request);

        return request.Id;
    }

    public void Dismiss(Guid id)
    {
        Dismissed.Add(id);
    }

    public void DismissAll()
    {
        DismissAllCalls++;
    }

    public Task<NotificationCloseResult> ShowAsync(NotificationRequest request, CancellationToken cancellationToken = default)
    {
        Requests.Add(request);

        return Task.FromResult(new NotificationCloseResult { NotificationId = request.Id });
    }

    public Task<NotificationCloseResult> ShowDialogAsync(
        NotificationRequest request,
        NotificationDialogFallback fallback = NotificationDialogFallback.SkipSilently,
        CancellationToken cancellationToken = default)
    {
        Requests.Add(request);

        return Task.FromResult(new NotificationCloseResult { NotificationId = request.Id });
    }
}
