using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Xunit;

namespace TY.Tests.Structure;

public class MarkupShapeTests
{
    private const string SharedKey = "BooleanToVisibility";

    private static XNamespace Presentation => "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

    private static XNamespace Directive => "http://schemas.microsoft.com/winfx/2006/xaml";

    [Fact]
    public void EveryBooleanToVisibilityConverterAnswersToTheSameKey()
    {
        List<string> offenders = [];

        foreach (string file in Markup())
        {
            foreach (XElement declared in XElement
                .Load(file)
                .DescendantsAndSelf(Presentation + "BooleanToVisibilityConverter"))
            {
                string key = declared.Attribute(Directive + "Key")?.Value ?? string.Empty;

                if (key != SharedKey)
                {
                    offenders.Add(
                        $"{Path.GetFileName(file)} :: 布尔转可见性挂在键 {key} 上，"
                            + $"全仓只认 {SharedKey}，键名各起一个名字就没人找得齐");
                }
            }
        }

        Assert.Empty(offenders);
    }

    private static IReadOnlyList<string> Markup()
    {
        string root = SourceRoot();

        string[] files =
        [
            .. Directory.GetFiles(Path.Combine(root, "Core"), "*.xaml", SearchOption.AllDirectories),
            .. Directory.GetFiles(Path.Combine(root, "Framework"), "*.xaml", SearchOption.AllDirectories),
            .. Directory.GetFiles(Path.Combine(root, "Modules"), "*.xaml", SearchOption.AllDirectories)
        ];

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

        throw new DirectoryNotFoundException("未找到源码根目录，标记扫描无法进行");
    }
}
