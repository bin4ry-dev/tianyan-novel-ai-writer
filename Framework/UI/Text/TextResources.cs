using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Resources;
using System.Runtime.CompilerServices;

namespace TY.Framework.UI.Text;

public static class TextResources
{
    private const string ManagerField = "Manager";

    private static IReadOnlyList<ResourceManager>? _tables;

    public static ResourceManager Table(string baseName)
    {
        return new ResourceManager(baseName, Assembly.GetExecutingAssembly());
    }

    public static IReadOnlyList<ResourceManager> Tables()
    {
        return _tables ??= Discover();
    }

    private static List<ResourceManager> Discover()
    {
        List<ResourceManager> found = [];

        foreach (Type type in Assembly.GetExecutingAssembly().GetTypes())
        {
            if (type is not { IsAbstract: true, IsSealed: true })
            {
                continue;
            }

            if (type.GetField(ManagerField, BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null) is ResourceManager manager)
            {
                found.Add(manager);
            }
        }

        return [.. found.OrderBy(manager => manager.BaseName, StringComparer.Ordinal)];
    }

    public static string Text(this ResourceManager manager, [CallerMemberName] string key = "")
    {
        return manager.GetString(key, CultureInfo.CurrentUICulture) ?? key;
    }

    public static string Format(this ResourceManager manager, string key, params object[] values)
    {
        string template = manager.GetString(key, CultureInfo.CurrentUICulture) ?? key;

        return string.Format(CultureInfo.CurrentCulture, template, values);
    }
}
