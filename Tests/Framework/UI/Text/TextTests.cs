using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Resources;
using System.Text.RegularExpressions;
using global::TY.Framework.UI.Text;
using Xunit;

namespace TY.Tests.Framework.UI.Text;

public class TextTests
{
    private const string Chinese = @"[\u4e00-\u9fff]";

    private static readonly string[] SourceAreas = ["Core", "Framework", "Modules", "Services"];

    private static readonly string[] IdentityFiles =
    [
        Path.Combine("Core", "App", "SingleInstance.cs"),
        Path.Combine("Framework", "Common", "Helpers", "Storage", "StoragePathHelper.cs"),
        Path.Combine("Framework", "UI", "Controls", "Icons", "IconKeys.cs"),
        Path.Combine("Framework", "Platform", "Logging", "Shared", "Host", "Logging.Writer.cs"),
        Path.Combine("Framework", "Platform", "Logging", "Shared", "Host", "Logging.Privacy.cs"),
        Path.Combine("Framework", "Platform", "Logging", "Shared", "Host", "Logging.Guard.cs"),
        Path.Combine("Framework", "General", "Windowing", "Shared", "Host", "Windowing.Startup.cs"),
        Path.Combine("Modules", "Assistant", "Prompts", "Shared", "Tables", "Prompts.Specs.cs")
    ];

    [Fact]
    public void NoXamlAttributeCarriesChineseText()
    {
        List<string> offenders = [];

        foreach (string path in Files("*.xaml"))
        {
            string[] lines = File.ReadAllLines(path);

            for (int index = 0; index < lines.Length; index++)
            {
                if (Regex.IsMatch(lines[index], "=\"[^\"{]*" + Chinese))
                {
                    offenders.Add($"{Relative(path)}:{index + 1}  {lines[index].Trim()}");
                }
            }
        }

        Assert.Empty(offenders);
    }

    [Fact]
    public void OnlyTextTablesLogsAndIdentifiersCarryChineseStrings()
    {
        List<string> offenders = [];

        foreach (string path in Files("*.cs"))
        {
            if (Path.GetFileName(path).EndsWith("Text.cs", StringComparison.Ordinal))
            {
                continue;
            }

            if (IdentityFiles.Any(suffix => path.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            foreach (string statement in File.ReadAllText(path).Split(';'))
            {
                if (!Regex.IsMatch(statement, "\"[^\"]*" + Chinese))
                {
                    continue;
                }

                if (Regex.IsMatch(statement, @"Log(Information|Warning|Error|Debug|Trace|Critical)")
                    || statement.Contains("throw new", StringComparison.Ordinal)
                    || Regex.IsMatch(statement, @"(FileName|FolderName|FileNamePattern|FileSearchPattern)\s*="))
                {
                    continue;
                }

                offenders.Add($"{Relative(path)}  {Condense(statement)}");
            }
        }

        Assert.Empty(offenders);
    }

    [Fact]
    public void EveryTextTableLivesBesideTheCodeItServes()
    {
        string[] tables = Files("*.cs")
            .Where(path => Path.GetFileName(path).EndsWith("Text.cs", StringComparison.Ordinal))
            .Select(Relative)
            .ToArray();

        Assert.Contains(Path.Combine("Framework", "UI", "Text", "FormText.cs"), tables);
        Assert.Contains(Path.Combine("Framework", "UI", "Text", "AppText.cs"), tables);
        Assert.True(tables.Length >= 9, $"文案表只找到 {tables.Length} 份");

        foreach (string table in tables)
        {
            Assert.DoesNotContain(Path.Combine("Core", "Bootstrap"), table);
        }
    }

    [Fact]
    public void ResourceBackedTablesAndTheirResxAgreeInBothLanguages()
    {
        List<string> mismatches = [];

        foreach (Type table in typeof(FormText).Assembly.GetTypes()
            .Where(type => type is { IsAbstract: true, IsSealed: true } && type.Name.EndsWith("Text", StringComparison.Ordinal))
            .OrderBy(type => type.FullName, StringComparer.Ordinal))
        {
            if (table.GetField("Manager", BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null) is not ResourceManager manager)
            {
                continue;
            }

            string[] exposed =
            [
                .. table.GetProperties(BindingFlags.Public | BindingFlags.Static)
                    .Where(property => property.PropertyType == typeof(string))
                    .Select(property => property.Name),
                .. table.GetMethods(BindingFlags.Public | BindingFlags.Static)
                    .Where(method => method.ReturnType == typeof(string) && !method.IsSpecialName)
                    .Select(method => method.Name)
            ];

            Assert.NotEmpty(exposed);

            foreach ((string language, ResourceSet set) in Sets(manager))
            {
                foreach (string name in exposed)
                {
                    if (set.GetString(name) is null)
                    {
                        mismatches.Add($"{table.Name}.{name} 在 {language} 里没有对应键");
                    }
                }

                foreach (string key in set.Cast<DictionaryEntry>().Select(entry => (string)entry.Key))
                {
                    if (!exposed.Contains(key))
                    {
                        mismatches.Add($"{table.Name} 的 {language} 资源里有没人用的键 {key}");
                    }
                }
            }
        }

        Assert.Empty(mismatches);
    }

    [Fact]
    public void TheChineseResourcesCarryNoEnglishOnlyProse()
    {
        HashSet<string> allowed = new(StringComparer.Ordinal)
        {
            "HTTP",
            "HTTPS",
            "OpenAI Responses",
            "Top P",
            "Top K",
            "Fast",
            "AUTO"
        };

        Regex english = new("^[A-Za-z][A-Za-z ]*$");
        List<string> offenders = [];

        foreach (string path in Files("*.resx"))
        {
            if (path.EndsWith(".en.resx", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            foreach (Match match in Regex.Matches(File.ReadAllText(path), "<value>([^<]*)</value>"))
            {
                string value = match.Groups[1].Value.Trim();

                if (value.Length > 0 && english.IsMatch(value) && !allowed.Contains(value))
                {
                    offenders.Add($"{Relative(path)}  {value}");
                }
            }
        }

        Assert.Empty(offenders);
    }

    private static IEnumerable<(string Language, ResourceSet Set)> Sets(ResourceManager manager)
    {
        yield return ("简体中文", Set(manager, CultureInfo.InvariantCulture));
        yield return ("English", Set(manager, CultureInfo.GetCultureInfo("en")));
    }

    private static ResourceSet Set(ResourceManager manager, CultureInfo culture)
    {
        return manager.GetResourceSet(culture, true, false)
            ?? throw new InvalidOperationException($"{manager.BaseName} 缺少 {culture.Name} 的资源集");
    }

    private static string Condense(string statement)
    {
        string collapsed = Regex.Replace(statement.Trim(), @"\s+", " ");

        return collapsed.Length <= 120 ? collapsed : collapsed[..120];
    }

    private static string Relative(string path)
    {
        return path.Replace(SourceRoot() + Path.DirectorySeparatorChar, string.Empty);
    }

    private static IReadOnlyList<string> Files(string pattern)
    {
        string root = SourceRoot();

        List<string> files = [];

        foreach (string area in SourceAreas)
        {
            string directory = Path.Combine(root, area);

            if (!Directory.Exists(directory))
            {
                continue;
            }

            files.AddRange(Directory
                .GetFiles(directory, pattern, SearchOption.AllDirectories)
                .Where(path => !path.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                .Where(path => !path.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal)));
        }

        Assert.NotEmpty(files);

        return files;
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

        throw new DirectoryNotFoundException("未找到源码根目录，文案扫描无法进行");
    }
}
