using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace TY.Modules.Assistant.Models;

public enum EndpointKind
{
    Official,
    Relay,
    Reverse
}

public sealed record EndpointChoice(EndpointKind Kind, string Title);

public sealed record ModelProvider(
    string Key,
    string Title,
    EndpointKind Kind,
    string ProtocolKey,
    string BaseUrl,
    string LogoKey);

public static class EndpointKinds
{
    public static IReadOnlyList<EndpointChoice> All { get; } =
    [
        new EndpointChoice(EndpointKind.Official, ModelsText.EndpointOfficial),
        new EndpointChoice(EndpointKind.Relay, ModelsText.EndpointRelay),
        new EndpointChoice(EndpointKind.Reverse, ModelsText.EndpointReverse)
    ];

    public static IReadOnlyList<EndpointChoice> Custom { get; } =
        [.. All.Where(choice => choice.Kind != EndpointKind.Official)];

    public static EndpointChoice Find(EndpointKind kind)
    {
        return All.First(choice => choice.Kind == kind);
    }
}

public static class ModelProviders
{
    public const string CustomPrefix = "Custom-";

    public const string BuiltinKey = "Builtin";

    public const string BuiltinEmbeddingId = "Embedding";

    private const string CustomFormat = "D4";

    private const string RelayLogo = "newapi";

    private const string ReverseLogo = "openai";

    public static IReadOnlyList<ModelProvider> All { get; } =
    [
        new ModelProvider("deepseek", "DeepSeek", EndpointKind.Official, ModelProtocols.OpenAI, "https://api.deepseek.com/v1", "deepseek"),
        new ModelProvider("moonshot", "Moonshot Kimi", EndpointKind.Official, ModelProtocols.OpenAI, "https://api.moonshot.cn/v1", "moonshot"),
        new ModelProvider("zhipu", ModelsText.ProviderZhipu, EndpointKind.Official, ModelProtocols.OpenAI, "https://open.bigmodel.cn/api/paas/v4", "zhipu"),
        new ModelProvider("zai", "Z.AI", EndpointKind.Official, ModelProtocols.OpenAI, "https://api.z.ai/api/paas/v4", "zai"),
        new ModelProvider("qwen", ModelsText.ProviderQwen, EndpointKind.Official, ModelProtocols.OpenAI, "https://dashscope.aliyuncs.com/compatible-mode/v1", "qwen"),
        new ModelProvider("doubao", ModelsText.ProviderDoubao, EndpointKind.Official, ModelProtocols.OpenAI, "https://ark.cn-beijing.volces.com/api/v3", "doubao"),
        new ModelProvider("minimax", "MiniMax", EndpointKind.Official, ModelProtocols.OpenAI, "https://api.minimaxi.com/v1", "minimax"),
        new ModelProvider("hunyuan", ModelsText.ProviderHunyuan, EndpointKind.Official, ModelProtocols.OpenAI, "https://api.hunyuan.cloud.tencent.com/v1", "hunyuan"),
        new ModelProvider("openai", "OpenAI", EndpointKind.Official, ModelProtocols.OpenAI, "https://api.openai.com/v1", "openai"),
        new ModelProvider("anthropic", "Anthropic Claude", EndpointKind.Official, ModelProtocols.Anthropic, "https://api.anthropic.com", "anthropic"),
        new ModelProvider("google", "Google Gemini", EndpointKind.Official, ModelProtocols.OpenAI, "https://generativelanguage.googleapis.com/v1beta/openai", "gemini"),
        new ModelProvider("xai", "xAI Grok", EndpointKind.Official, ModelProtocols.OpenAI, "https://api.x.ai/v1", "grok"),
        new ModelProvider("openrouter", "OpenRouter", EndpointKind.Official, ModelProtocols.OpenAI, "https://openrouter.ai/api/v1", "openrouter"),
        new ModelProvider("siliconflow", ModelsText.ProviderSiliconFlow, EndpointKind.Official, ModelProtocols.OpenAI, "https://api.siliconflow.cn/v1", "siliconflow"),
        new ModelProvider("ollama", "Ollama", EndpointKind.Official, ModelProtocols.OpenAI, "http://localhost:11434/v1", "ollama"),
        new ModelProvider("lmstudio", "LM Studio", EndpointKind.Official, ModelProtocols.OpenAI, "http://localhost:1234/v1", "lmstudio")
    ];

    public static ModelProvider? Find(string key)
    {
        return All.FirstOrDefault(provider => provider.Key == key);
    }

    public static bool IsCustom(string key)
    {
        return key.Length > CustomPrefix.Length
            && key.StartsWith(CustomPrefix, StringComparison.Ordinal);
    }

    public static EndpointKind KindOf(string key, EndpointKind stored)
    {
        if (Find(key) is not null)
        {
            return EndpointKind.Official;
        }

        return Enum.IsDefined(stored) && stored != EndpointKind.Official ? stored : EndpointKind.Relay;
    }

    public static string NextCustomKey(IEnumerable<string> taken)
    {
        HashSet<string> used = new(taken, StringComparer.OrdinalIgnoreCase);

        int number = 1;

        while (true)
        {
            string key = CustomPrefix + number.ToString(CustomFormat, CultureInfo.InvariantCulture);

            if (!used.Contains(key))
            {
                return key;
            }

            number++;
        }
    }

    public static string CustomLogoKey(EndpointKind kind)
    {
        return kind == EndpointKind.Reverse ? ReverseLogo : RelayLogo;
    }

    public static string LogoPath(string logoKey)
    {
        return $"Framework/UI/Controls/Icons/Providers/{logoKey}.png";
    }
}

public static class EndpointHeaders
{
    public const int Maximum = 16;

    private const char Mark = ':';

    private static readonly char[] Breaks = ['\r', '\n'];

    public static IReadOnlyList<ProtocolHeader> Parse(string text)
    {
        List<ProtocolHeader> headers = [];

        foreach (string line in text.Split(Breaks, StringSplitOptions.RemoveEmptyEntries))
        {
            int mark = line.IndexOf(Mark);

            if (mark <= 0)
            {
                continue;
            }

            string name = line[..mark].Trim();
            string value = line[(mark + 1)..].Trim();

            if (name.Length == 0
                || value.Length == 0
                || headers.Any(header => string.Equals(header.Name, name, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            headers.Add(new ProtocolHeader(name, value));

            if (headers.Count == Maximum)
            {
                break;
            }
        }

        return headers;
    }

    public static bool IsValid(IEnumerable<ProtocolHeader?>? headers)
    {
        if (headers is null)
        {
            return true;
        }

        foreach (ProtocolHeader? header in headers)
        {
            if (header is null
                || string.IsNullOrEmpty(header.Name)
                || header.Name.Any(character => !TokenCharacter(character))
                || !IsValidValue(header.Value))
            {
                return false;
            }
        }

        return true;
    }

    public static bool IsValidValue(string? value)
    {
        return value is not null
            && !value.Any(character => char.IsControl(character) && character != '\t');
    }

    public static string Format(IEnumerable<ProtocolHeader> headers)
    {
        return string.Join(Environment.NewLine, headers.Select(header => header.Name + Mark + " " + header.Value));
    }

    private static bool TokenCharacter(char character)
    {
        return char.IsAsciiLetterOrDigit(character) || "!#$%&'*+-.^_`|~".Contains(character);
    }

    public static IReadOnlyList<ProtocolHeader> Normalized(IEnumerable<ProtocolHeader>? headers)
    {
        return headers is null ? [] : Parse(Format(headers));
    }
}
