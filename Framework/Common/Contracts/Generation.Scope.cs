using System;
using System.Threading;

namespace TY.Framework.Common.Contracts;

public sealed class GenerationScope : IGenerationScope
{
    private static readonly AsyncLocal<string?> Ambient = new();

    public string Current => Ambient.Value ?? string.Empty;

    public bool IsInside => Current.Length > 0;

    public IDisposable Begin(string operationId)
    {
        string trimmed = operationId.Trim();

        if (trimmed.Length == 0)
        {
            throw new ArgumentException("操作标识不能为空", nameof(operationId));
        }

        string? previous = Ambient.Value;

        Ambient.Value = trimmed;

        return new Leave(previous);
    }

    private sealed class Leave : IDisposable
    {
        private readonly string? _previous;

        private bool _left;

        public Leave(string? previous)
        {
            _previous = previous;
        }

        public void Dispose()
        {
            if (_left)
            {
                return;
            }

            _left = true;
            Ambient.Value = _previous;
        }
    }
}
