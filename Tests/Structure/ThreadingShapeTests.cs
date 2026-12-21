using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace TY.Tests.Structure;

public class ThreadingShapeTests
{
    [Fact]
    public void WhateverAViewModelSendsToTheThreadPoolHandsItsResultBack()
    {
        List<string> offenders = [];

        foreach (string file in ViewModels())
        {
            string text = File.ReadAllText(file);

            foreach (Match call in Regex.Matches(text, @"Task\.Run\(\s*([A-Za-z_]\w*)\s*[,)]"))
            {
                string name = call.Groups[1].Value;

                Match declared = Regex.Match(
                    text,
                    @"(?:private|internal|public|protected)\s+(?:static\s+)?([\w<>,.\[\]?]+)\s+"
                        + Regex.Escape(name)
                        + @"\s*\(");

                if (declared.Success && declared.Groups[1].Value == "void")
                {
                    offenders.Add(
                        $"{Path.GetFileName(file)} :: Task.Run({name}) 交出去的方法没有返回值，"
                            + "它只能靠改状态生效，而绑定的集合不许在别的线程上改");
                }
            }
        }

        Assert.Empty(offenders);
    }

    [Fact]
    public void NoDisposableServiceAnswersToTwoNamesThroughAForwardingFactory()
    {
        List<string> offenders = [];

        foreach (string file in Directory.GetFiles(
            Path.Combine(SourceRoot(), "Core", "Bootstrap", "DependencyInjection"),
            "*.cs",
            SearchOption.AllDirectories))
        {
            foreach (Match forward in Regex.Matches(
                File.ReadAllText(file),
                @"GetRequiredService<(\w+)>\(\)\)"))
            {
                string name = forward.Groups[1].Value;

                if (Implementation(name) is { } type && typeof(IDisposable).IsAssignableFrom(type))
                {
                    offenders.Add(
                        $"{Path.GetFileName(file)} :: {name} 会被容器登记两次，"
                            + "退出时处置两次；只注册接口，或让它的 Dispose 幂等");
                }
            }
        }

        Assert.Empty(offenders);
    }

    private static Type? Implementation(string name)
    {
        return typeof(global::TY.Modules.Works.WorkScope).Assembly
            .GetTypes()
            .FirstOrDefault(type => type.Name == name);
    }

    private static IReadOnlyList<string> ViewModels()
    {
        string root = SourceRoot();

        string[] files =
        [
            .. Directory.GetFiles(Path.Combine(root, "Framework"), "*ViewModel*.cs", SearchOption.AllDirectories),
            .. Directory.GetFiles(Path.Combine(root, "Modules"), "*ViewModel*.cs", SearchOption.AllDirectories)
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

        throw new DirectoryNotFoundException("未找到源码根目录，视图模型扫描无法进行");
    }
}
