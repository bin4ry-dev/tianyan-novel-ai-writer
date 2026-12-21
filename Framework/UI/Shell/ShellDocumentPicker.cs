using System;
using System.IO;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using TY.Framework.Common.Contracts;
using TY.Framework.UI.Dialogs;

namespace TY.Framework.UI.Shell;

public sealed class ShellDocumentPicker : IDocumentPicker
{
    private const int MaxKilobytes = 120;

    private const int MaxBytes = MaxKilobytes * 1024;

    private const string Filter = "Text Documents (*.txt;*.md;*.markdown)|*.txt;*.md;*.markdown";

    private readonly ILogger<ShellDocumentPicker> _logger;

    private readonly IConfirm _confirm;

    public ShellDocumentPicker(ILogger<ShellDocumentPicker> logger, IConfirm confirm)
    {
        _logger = logger;
        _confirm = confirm;
    }

    public bool TryPick(out PickedDocument? document)
    {
        document = null;

        OpenFileDialog dialog = new()
        {
            Filter = Filter,
            CheckFileExists = true,
            Multiselect = false
        };

        if (dialog.ShowDialog() != true)
        {
            return false;
        }

        try
        {
            if (new FileInfo(dialog.FileName).Length > MaxBytes)
            {
                ShowOversized();

                return false;
            }

            using FileStream stream = new(dialog.FileName, FileMode.Open, FileAccess.Read, FileShare.Read);
            byte[] bytes = new byte[MaxBytes + 1];
            int length = 0;

            while (length < bytes.Length)
            {
                int read = stream.Read(bytes, length, bytes.Length - length);

                if (read == 0)
                {
                    break;
                }

                length += read;
            }

            if (length > MaxBytes)
            {
                ShowOversized();

                return false;
            }

            using MemoryStream content = new(bytes, 0, length);
            using StreamReader reader = new(content);
            string text = reader.ReadToEnd();
            document = new PickedDocument(Path.GetFileName(dialog.FileName), text);

            return true;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(failure, "Failed to read document attachment: {FileName}", dialog.FileName);

            return false;
        }
    }

    private void ShowOversized()
    {
        _confirm.Ask(new ConfirmRequest(
            ShellText.AttachmentTooLargeTitle,
            ShellText.AttachmentTooLargeMessage(MaxKilobytes),
            ShellText.Confirm)
        {
            ShowsCancelButton = false
        });
    }
}
