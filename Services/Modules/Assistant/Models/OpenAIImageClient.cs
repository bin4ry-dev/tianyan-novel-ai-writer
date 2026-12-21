using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using OpenAI.Images;
using TY.Modules.Assistant.Models;

namespace TY.Services.Modules.Assistant.Models;

internal sealed class OpenAIImageClient : IImageClient
{
    private const string DefaultMedia = "image/png";

    private readonly ImageClient _images;

    public OpenAIImageClient(ImageClient images)
    {
        _images = images;
    }

    public async Task<IReadOnlyList<ImageResult>> DrawAsync(
        ImageRequest request,
        CancellationToken cancellationToken)
    {
        ImageGenerationOptions options = new();

        if (request.Width > 0 && request.Height > 0)
        {
            options.Size = new GeneratedImageSize(request.Width, request.Height);
        }

        GeneratedImageCollection images = await _images.GenerateImagesAsync(
            request.Prompt,
            Math.Max(1, request.Count),
            options,
            cancellationToken);

        List<ImageResult> results = [];

        foreach (GeneratedImage image in images)
        {
            results.Add(new ImageResult(
                DefaultMedia,
                image.ImageBytes is null ? ReadOnlyMemory<byte>.Empty : image.ImageBytes.ToMemory(),
                image.ImageUri?.ToString() ?? string.Empty));
        }

        return results;
    }
}
