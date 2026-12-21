using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using global::TY.Framework.UI.Icons;
using global::TY.Modules.Assistant.Models;
using Xunit;

namespace TY.Tests.Modules.Assistant.Models;

public class ModelsProvidersTests
{
    private static readonly string[] IdleLogos =
    [
        "302ai", "360zhinao", "aihubmix", "aiping", "alayanew", "apus", "awsbedrock", "baichuan",
        "bszs", "burncloud", "cephalon", "cerebras", "cohere", "coze", "dmxapi", "doudi",
        "ernie", "fireworks", "githubmodels", "groq", "huggingface", "jimeng", "kunlunwanwei",
        "langengkeji", "meta", "mistral", "naga", "nvidia", "ocoolai", "perplexity", "ph8",
        "qiniuyun", "sambanova", "shangtang", "spark", "stepfun", "tianyiyunxirang", "together",
        "tokenflux", "wuwenxinqiong", "xiaomi-mimo", "yi"
    ];

    [Fact]
    public void EveryProviderPresetPointsAtALogoFileThatExists()
    {
        string root = Logos();

        foreach (ModelProvider provider in ModelProviders.All)
        {
            string file = Path.Combine(root, provider.LogoKey + ".png");

            Assert.True(File.Exists(file), $"端点 {provider.Key} 的 logo 文件不存在：{file}");
        }
    }

    [Fact]
    public void EveryLogoFileIsEitherInUseOrOnTheIdleList()
    {
        HashSet<string> used = new(
            ModelProviders.All.Select(provider => provider.LogoKey),
            StringComparer.Ordinal);

        foreach (EndpointChoice choice in EndpointKinds.Custom)
        {
            used.Add(ModelProviders.CustomLogoKey(choice.Kind));
        }

        HashSet<string> idle = new(IdleLogos, StringComparer.Ordinal);
        List<string> strays = [];

        foreach (string file in Directory.GetFiles(Logos(), "*.png"))
        {
            string key = Path.GetFileNameWithoutExtension(file);

            if (!used.Contains(key) && !idle.Contains(key))
            {
                strays.Add(key);
            }
        }

        Assert.Empty(strays);

        Assert.All(idle, key => Assert.False(
            used.Contains(key),
            $"{key} 已经被端点表用上了，把它从暂未启用清单里删掉"));

        Assert.All(idle, key => Assert.True(
            File.Exists(Path.Combine(Logos(), key + ".png")),
            $"{key} 在暂未启用清单里，但 Providers\\ 下没有这张图"));
    }

    [Fact]
    public void EveryProviderLogoReallyDecodesFromTheAssemblyNotJustFromDisk()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            foreach (ModelProvider provider in ModelProviders.All)
            {
                string path = ModelProviders.LogoPath(provider.LogoKey);

                Assert.NotNull(IconCache.TryLoad(path, 32));
            }

            foreach (EndpointChoice choice in EndpointKinds.Custom)
            {
                string path = ModelProviders.LogoPath(ModelProviders.CustomLogoKey(choice.Kind));

                Assert.NotNull(IconCache.TryLoad(path, 32));
            }
        });
    }

    [Fact]
    public void TheConcurrencyDropdownStartsAtOffAndThenCoversTheWholeAllowedRange()
    {
        Assert.Equal(ModelsOptions.NoConcurrency, ConcurrencyLevels.All[0].Value);
        Assert.Equal(ModelsText.LabelConcurrencyOff, ConcurrencyLevels.All[0].Name);
        Assert.Equal(ModelsOptions.MinimumConcurrency, ConcurrencyLevels.All[1].Value);
        Assert.Equal(ModelsOptions.MaximumConcurrency, ConcurrencyLevels.All[^1].Value);
        Assert.Equal(
            ModelsOptions.MaximumConcurrency - ModelsOptions.MinimumConcurrency + 2,
            ConcurrencyLevels.All.Count);
        Assert.Same(ConcurrencyLevels.All[0], ConcurrencyLevels.Find(ModelsOptions.NoConcurrency));
        Assert.Same(ConcurrencyLevels.All[0], ConcurrencyLevels.Find(9_999));
        Assert.Equal(8, ConcurrencyLevels.Find(8).Value);
    }

    [Fact]
    public void BothCustomEndpointKindsAlsoHaveALogoToShow()
    {
        string root = Logos();

        foreach (EndpointChoice choice in EndpointKinds.Custom)
        {
            string file = Path.Combine(root, ModelProviders.CustomLogoKey(choice.Kind) + ".png");

            Assert.True(File.Exists(file), $"自定义端点 {choice.Kind} 的 logo 文件不存在：{file}");
        }
    }

    [Fact]
    public void EveryLogoFileNameIsLowercaseAsciiWithoutSpaces()
    {
        foreach (string file in Directory.GetFiles(Logos(), "*.png"))
        {
            string name = Path.GetFileName(file);

            Assert.DoesNotContain(" ", name, StringComparison.Ordinal);
            Assert.Equal(name.ToLowerInvariant(), name);
            Assert.All(name, character => Assert.True(char.IsAscii(character)));
        }
    }

    [Fact]
    public void ThePresetTableHoldsOfficialEndpointsOnlyAndEachCarriesAnAbsoluteAddress()
    {
        string[] keys = [.. ModelProviders.All.Select(provider => provider.Key)];

        Assert.Equal(keys.Length, keys.Distinct(StringComparer.Ordinal).Count());
        Assert.True(keys.Length > 1);

        foreach (ModelProvider provider in ModelProviders.All)
        {
            Assert.Equal(EndpointKind.Official, provider.Kind);
            Assert.False(ModelProviders.IsCustom(provider.Key));
            Assert.True(
                Uri.TryCreate(provider.BaseUrl, UriKind.Absolute, out Uri? url)
                    && (url.Scheme == Uri.UriSchemeHttp || url.Scheme == Uri.UriSchemeHttps),
                $"端点 {provider.Key} 的地址不是绝对地址：{provider.BaseUrl}");
            Assert.NotNull(ModelProtocols.Find(provider.ProtocolKey));
        }
    }

    [Fact]
    public void TheKindDropdownCoversEveryKindAndTheCustomOnesAreTheKindsWithoutAPreset()
    {
        Assert.Equal(Enum.GetValues<EndpointKind>().Length, EndpointKinds.All.Count);

        foreach (EndpointKind kind in Enum.GetValues<EndpointKind>())
        {
            Assert.Equal(kind, EndpointKinds.Find(kind).Kind);
        }

        Assert.Equal(EndpointKinds.All.Count - 1, EndpointKinds.Custom.Count);
        Assert.DoesNotContain(
            EndpointKind.Official,
            EndpointKinds.Custom.Select(choice => choice.Kind).ToArray());
    }

    [Fact]
    public void CustomEndpointKeysAreHandedOutInOrderAndNeverReuseATakenOne()
    {
        Assert.Equal("Custom-0001", ModelProviders.NextCustomKey([]));
        Assert.Equal("Custom-0002", ModelProviders.NextCustomKey(["Custom-0001", "deepseek"]));
        Assert.Equal("Custom-0002", ModelProviders.NextCustomKey(["custom-0001"]));
        Assert.Equal("Custom-0003", ModelProviders.NextCustomKey(["Custom-0001", "Custom-0002"]));
    }

    [Fact]
    public void OnlyThePrefixedKeysCountAsCustomSoAStrayKeyStillGetsDropped()
    {
        Assert.True(ModelProviders.IsCustom("Custom-0001"));
        Assert.False(ModelProviders.IsCustom("Custom-"));
        Assert.False(ModelProviders.IsCustom("relay"));
        Assert.False(ModelProviders.IsCustom("deepseek"));
    }

    [Fact]
    public void AnEndpointWithoutAPresetIsNeverOfficialNoMatterWhatWasStored()
    {
        Assert.Equal(EndpointKind.Official, ModelProviders.KindOf("deepseek", EndpointKind.Relay));
        Assert.Equal(EndpointKind.Relay, ModelProviders.KindOf("Custom-0001", EndpointKind.Official));
        Assert.Equal(EndpointKind.Reverse, ModelProviders.KindOf("Custom-0001", EndpointKind.Reverse));
    }

    [Fact]
    public void HeadersAreOneLineEachAndSurviveARoundTripThroughTheTextBox()
    {
        IReadOnlyList<ProtocolHeader> headers = EndpointHeaders.Parse(
            "X-Gateway: alpha\r\nX-Trace : beta \n\nbroken line\n: novalue\nX-Empty:");

        Assert.Equal(2, headers.Count);
        Assert.Equal("X-Gateway", headers[0].Name);
        Assert.Equal("alpha", headers[0].Value);
        Assert.Equal("X-Trace", headers[1].Name);
        Assert.Equal("beta", headers[1].Value);

        Assert.Equal(headers, EndpointHeaders.Parse(EndpointHeaders.Format(headers)));
    }

    [Fact]
    public void ARepeatedHeaderNameIsKeptOnceAndTheListIsCapped()
    {
        IReadOnlyList<ProtocolHeader> repeated = EndpointHeaders.Parse("A: one\na: two");

        Assert.Equal("one", Assert.Single(repeated).Value);

        string many = string.Join(
            Environment.NewLine,
            Enumerable.Range(1, EndpointHeaders.Maximum + 5).Select(number => $"H{number}: {number}"));

        Assert.Equal(EndpointHeaders.Maximum, EndpointHeaders.Parse(many).Count);
    }

    private static string Logos()
    {
        return Path.Combine(SourceRoot(), "Framework", "UI", "Controls", "Icons", "Providers");
    }

    private static string SourceRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);

        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Core", "App", "天衍.csproj")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("找不到仓库根目录");
    }
}
