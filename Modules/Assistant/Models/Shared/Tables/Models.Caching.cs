namespace TY.Modules.Assistant.Models;

public enum CacheDialect
{
    None,
    Auto,
    Anthropic,
    Gemini
}

public static class CacheDialects
{
    public static CacheDialect ForProtocol(string? protocol)
    {
        return protocol switch
        {
            ModelProtocols.Anthropic => CacheDialect.Anthropic,
            ModelProtocols.Gemini => CacheDialect.Gemini,
            ModelProtocols.OpenAI or ModelProtocols.Responses => CacheDialect.Auto,
            _ => CacheDialect.None
        };
    }
}
